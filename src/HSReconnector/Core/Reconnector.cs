using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
using HSReconnector.Native;

namespace HSReconnector.Core;

/// <summary>Why a reconnect trigger did not produce a SetTcpEntry call.</summary>
public enum DisconnectFailureReason
{
    None,
    /// <summary>No ESTAB row matched the captured endpoint (and fallback did not apply).</summary>
    MatchNotFound,
    /// <summary>SetTcpEntry returned ERROR_ACCESS_DENIED.</summary>
    AccessDenied,
    /// <summary>SetTcpEntry returned ERROR_NOT_ELEVATED.</summary>
    NotElevated,
    /// <summary>SetTcpEntry returned ERROR_INVALID_PARAMETER.</summary>
    InvalidParameter,
    /// <summary>SetTcpEntry returned ERROR_NOT_SUPPORTED.</summary>
    NotSupported,
    /// <summary>Any other SetTcpEntry error code.</summary>
    OtherError
}

/// <summary>Result of one disconnect attempt.</summary>
/// <param name="Success">True iff SetTcpEntry returned NO_ERROR.</param>
/// <param name="Reason">Failure reason, <see cref="DisconnectFailureReason.None"/> on success.</param>
/// <param name="RawResult">Raw SetTcpEntry return code (-1 when SetTcpEntry was never called).</param>
/// <param name="UsedFallback">True iff the newest-connection fallback was used instead of the exact endpoint match.</param>
/// <param name="Target">The endpoint that was cut (remote address:port), for logging/UI.</param>
public sealed record DisconnectOutcome(
    bool Success,
    DisconnectFailureReason Reason,
    int RawResult,
    bool UsedFallback,
    string? Target);

/// <summary>
/// Finds and kills the game's TCP connection to the match server via
/// <c>SetTcpEntry(MIB_TCP_STATE_DELETE_TCB)</c>. Requires an elevated process
/// (the app manifest guarantees it).
/// </summary>
public sealed class Reconnector
{
    /// <summary>Battle.net/web ports that the fallback must never cut.</summary>
    private static readonly ushort[] FallbackExcludedRemotePorts = { 443, 80, 1119 };

    public const string GameMode = "GAMEPLAY";

    /// <summary>All IPv4 TCP rows with owner information.</summary>
    public static IReadOnlyList<Iphlpapi.MIB_TCPROW_OWNER_MODULE> GetAllTcpConnections() =>
        Iphlpapi.GetAllTcpConnections();

    /// <summary>ESTAB rows owned by a Hearthstone process and pointing at the given remote endpoint.</summary>
    public static List<Iphlpapi.MIB_TCPROW_OWNER_MODULE> FindEstablishedRows(
        IReadOnlyList<Iphlpapi.MIB_TCPROW_OWNER_MODULE> rows,
        IReadOnlyCollection<uint> owningPids,
        string remoteAddress,
        ushort remotePort)
    {
        var matches = new List<Iphlpapi.MIB_TCPROW_OWNER_MODULE>();
        IPAddress target;
        try
        {
            target = IPAddress.Parse(remoteAddress);
        }
        catch (FormatException)
        {
            return matches;
        }

        foreach (var row in rows)
        {
            if (row.TcpState != Iphlpapi.MibTcpState.Estab
                || !owningPids.Contains(row.OwningPid)
                || row.RemotePortNumber != remotePort
                || !row.RemoteAddress.Equals(target))
            {
                continue;
            }

            matches.Add(row);
        }

        return matches;
    }

    /// <summary>How many ESTAB rows currently match the captured endpoint (availability poller).</summary>
    public int CountEstablished(string remoteAddress, ushort remotePort)
    {
        try
        {
            var rows = GetAllTcpConnections();
            var pids = HearthstoneLocator.GetHearthstoneProcessIds();
            return FindEstablishedRows(rows, pids, remoteAddress, remotePort).Count;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            AppLog.Error("не удалось получить TCP-таблицу для подсчёта соединений", ex);
            return 0;
        }
    }

    /// <summary>
    /// Cuts the connection to the match server. With <paramref name="allowFallback"/> and no exact
    /// match while in GAMEPLAY mode, the newest ESTAB row owned by a Hearthstone process is cut
    /// instead (excluding Battle.net/web ports 443/80/1119).
    /// </summary>
    public DisconnectOutcome Disconnect(string? remoteAddress, ushort remotePort, bool allowFallback, string currentSceneMode)
    {
        var rows = GetAllTcpConnections();
        var pids = HearthstoneLocator.GetHearthstoneProcessIds();

        Iphlpapi.MIB_TCPROW? target = null;
        var usedFallback = false;
        string? targetEndpoint = null;

        if (!string.IsNullOrEmpty(remoteAddress))
        {
            var matches = FindEstablishedRows(rows, pids, remoteAddress, remotePort);
            if (matches.Count > 0)
            {
                target = Iphlpapi.ToPlainRow(matches[0], Iphlpapi.MibTcpState.DeleteTcb);
                targetEndpoint = $"{remoteAddress}:{remotePort}";
                AppLog.Info($"найдено соединений с {targetEndpoint}: {matches.Count}");
            }
        }

        if (target is null && allowFallback && string.Equals(currentSceneMode, GameMode, StringComparison.OrdinalIgnoreCase))
        {
            var newest = FindNewestHearthstoneEstablishedRow(rows, pids);
            if (newest is not null)
            {
                target = Iphlpapi.ToPlainRow(newest.Value, Iphlpapi.MibTcpState.DeleteTcb);
                targetEndpoint = $"{newest.Value.RemoteAddress}:{newest.Value.RemotePortNumber}";
                usedFallback = true;
                AppLog.Warn($"АВАРИЙНЫЙ РЕЖИМ: адрес матч-сервера не совпал, режу последнее соединение Hearthstone: {targetEndpoint}");
            }
        }

        if (target is null)
        {
            return new DisconnectOutcome(false, DisconnectFailureReason.MatchNotFound, -1, false, null);
        }

        return InvokeSetTcpEntry(target.Value, targetEndpoint, usedFallback);
    }

    /// <summary>
    /// The newest (max create timestamp) ESTAB row owned by a Hearthstone process,
    /// excluding Battle.net/web remote ports. Null if none qualifies.
    /// </summary>
    private static Iphlpapi.MIB_TCPROW_OWNER_MODULE? FindNewestHearthstoneEstablishedRow(
        IReadOnlyList<Iphlpapi.MIB_TCPROW_OWNER_MODULE> rows, IReadOnlyCollection<uint> owningPids)
    {
        Iphlpapi.MIB_TCPROW_OWNER_MODULE? newest = null;
        var newestTimestamp = DateTime.MinValue;

        foreach (var row in rows)
        {
            if (row.TcpState != Iphlpapi.MibTcpState.Estab
                || !owningPids.Contains(row.OwningPid)
                || FallbackExcludedRemotePorts.Contains(row.RemotePortNumber))
            {
                continue;
            }

            // >= so that ties resolve to the later row in the table (newest scan order).
            if (row.CreatedUtc >= newestTimestamp)
            {
                newest = row;
                newestTimestamp = row.CreatedUtc;
            }
        }

        return newest;
    }

    private static DisconnectOutcome InvokeSetTcpEntry(Iphlpapi.MIB_TCPROW row, string? targetEndpoint, bool usedFallback)
    {
        var ptr = Iphlpapi.StructureToPtr(row);
        try
        {
            var raw = Iphlpapi.SetTcpEntry(ptr);
            var code = (Iphlpapi.SetTcpErrorCode)raw;
            switch (code)
            {
                case Iphlpapi.SetTcpErrorCode.NoError:
                    AppLog.Info($"соединение с {targetEndpoint} разорвано (DELETE_TCB)");
                    return new DisconnectOutcome(true, DisconnectFailureReason.None, raw, usedFallback, targetEndpoint);

                case Iphlpapi.SetTcpErrorCode.ErrorAccessDenied:
                    AppLog.Error("SetTcpEntry: отказано в доступе (ERROR_ACCESS_DENIED)");
                    return new DisconnectOutcome(false, DisconnectFailureReason.AccessDenied, raw, usedFallback, targetEndpoint);

                case Iphlpapi.SetTcpErrorCode.ErrorNotElevated:
                    AppLog.Error("SetTcpEntry: процесс без прав администратора (ERROR_NOT_ELEVATED)");
                    return new DisconnectOutcome(false, DisconnectFailureReason.NotElevated, raw, usedFallback, targetEndpoint);

                case Iphlpapi.SetTcpErrorCode.ErrorInvalidParameter:
                    AppLog.Error("SetTcpEntry: неверный параметр (ERROR_INVALID_PARAMETER)");
                    return new DisconnectOutcome(false, DisconnectFailureReason.InvalidParameter, raw, usedFallback, targetEndpoint);

                case Iphlpapi.SetTcpErrorCode.ErrorNotSupported:
                    AppLog.Error("SetTcpEntry: не поддерживается (ERROR_NOT_SUPPORTED)");
                    return new DisconnectOutcome(false, DisconnectFailureReason.NotSupported, raw, usedFallback, targetEndpoint);

                default:
                    AppLog.Error($"SetTcpEntry: неизвестная ошибка {raw}");
                    return new DisconnectOutcome(false, DisconnectFailureReason.OtherError, raw, usedFallback, targetEndpoint);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }
}
