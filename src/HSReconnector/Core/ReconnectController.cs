namespace HSReconnector.Core;

/// <summary>App-level reconnect state machine state.</summary>
public enum ReconnectStatus
{
    /// <summary>Endpoint captured (or being watched for) and the connection is alive.</summary>
    Connected,

    /// <summary>Connection was just cut; waiting for the client's own reconnect (max 20 s).</summary>
    Disconnected
}

/// <summary>Immutable view of the reconnect state for the UI (tray, overlay, settings).</summary>
public sealed class ControllerSnapshot
{
    public required ReconnectStatus Status { get; init; }

    /// <summary>Last captured match-server endpoint; null until the first GotoGameServe line.</summary>
    public required ServerEndpoint? Endpoint { get; init; }

    /// <summary>Current scene mode from LoadingScreen.log; "UNKNOWN" until the first hit.</summary>
    public required string SceneMode { get; init; }

    /// <summary>Number of ESTAB rows matching the endpoint right now.</summary>
    public required int EstablishedConnections { get; init; }

    public required string? InstallDirectory { get; init; }

    /// <summary>True iff the last disconnect attempt failed with an elevation/access error.</summary>
    public required bool HasLastError { get; init; }

    /// <summary>
    /// The reconnect trigger is available when the endpoint is captured, the status is Connected,
    /// and we are either in GAMEPLAY mode or a live ESTAB connection to the endpoint exists.
    /// </summary>
    public bool IsReconnectAvailable =>
        Status == ReconnectStatus.Connected
        && Endpoint is not null
        && (string.Equals(SceneMode, Reconnector.GameMode, StringComparison.OrdinalIgnoreCase)
            || EstablishedConnections > 0);

    /// <summary>Overlay visibility rule: enabled AND endpoint known AND (GAMEPLAY or live ESTAB).</summary>
    public bool IsOverlayAvailable(AppSettings settings) =>
        settings.OverlayEnabled
        && Endpoint is not null
        && IsReconnectAvailable;
}

/// <summary>Result of one reconnect trigger, surfaced to the UI (balloon messages are RU).</summary>
/// <param name="Success">True iff the connection was cut.</param>
/// <param name="UsedFallback">True iff the newest-connection fallback was used.</param>
/// <param name="Target">The endpoint that was cut, for logging.</param>
/// <param name="Reason">Failure reason; None on success.</param>
/// <param name="RawSetTcpEntryResult">Raw SetTcpEntry code (-1 if never called).</param>
/// <param name="UserMessage">RU balloon message for the tray; null when nothing should be shown.</param>
public sealed record ReconnectAttemptResult(
    bool Success,
    bool UsedFallback,
    string? Target,
    DisconnectFailureReason Reason,
    int RawSetTcpEntryResult,
    string? UserMessage)
{
    /// <summary>Localized at fetch time (tray balloon when the trigger fires with no live match connection).</summary>
    public static string NoServerMessage => Localization.BalloonNoServer;

    /// <summary>Localized at fetch time (tray balloon when SetTcpEntry lacks elevation).</summary>
    public static string NoAdminMessage => Localization.BalloonNoAdmin;
}

/// <summary>
/// The reconnect state machine: consumes log-watcher events, owns the Connected/Disconnected
/// status, runs the 20 s reconnect timeout (mirroring the original plugin) and the 2 s
/// availability poll, and executes triggers (hotkey / overlay / tray).
/// </summary>
public sealed class ReconnectController : IDisposable
{
    private static readonly TimeSpan ReconnectTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan AvailabilityPollInterval = TimeSpan.FromSeconds(2);

    private readonly AppSettings _settings;
    private readonly Reconnector _reconnector;
    private readonly object _gate = new();
    private readonly System.Threading.Timer _availabilityTimer;

    private System.Threading.Timer? _reconnectTimeoutTimer;

    private ReconnectStatus _status = ReconnectStatus.Connected;
    private ServerEndpoint? _endpoint;
    private string _sceneMode = "UNKNOWN";
    private int _establishedConnections;
    private string? _installDirectory;
    private bool _hasLastError;

    /// <summary>Raised (off the UI thread) whenever the state changes or the poller runs.</summary>
    public event Action<ControllerSnapshot>? StateChanged;

    /// <summary>Raised (off the UI thread) after each explicit trigger attempt.</summary>
    public event Action<ReconnectAttemptResult>? ReconnectAttempted;

    public ReconnectController(AppSettings settings, Reconnector? reconnector = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _reconnector = reconnector ?? new Reconnector();
        _availabilityTimer = new System.Threading.Timer(
            _ => PollAvailability(), null, AvailabilityPollInterval, AvailabilityPollInterval);
    }

    /// <summary>Log watcher hook: the last captured endpoint wins; a new GotoGameServe line means the client is back.</summary>
    public void OnServerEndpoint(ServerEndpoint endpoint)
    {
        ControllerSnapshot? snapshot = null;
        lock (_gate)
        {
            var isNew = _endpoint is null || !_endpoint.Value.Equals(endpoint);
            _endpoint = endpoint;

            if (_status == ReconnectStatus.Disconnected)
            {
                AppLog.Info($"клиент переподключился к {endpoint} — статус Connected");
                StopReconnectTimeout();
                _status = ReconnectStatus.Connected;
                snapshot = BuildSnapshot();
            }
            else if (isNew)
            {
                AppLog.Info($"игровой сервер: {endpoint}"
                    + (endpoint.GameId is { } gameId ? $" (game={gameId}" + (endpoint.Reconnecting is { } r ? $", reconnecting={r})" : ")") : ""));
                snapshot = BuildSnapshot();
            }
        }

        Notify(snapshot);
    }

    /// <summary>Log watcher hook: scene mode changed.</summary>
    public void OnSceneMode(string mode)
    {
        ControllerSnapshot? snapshot;
        lock (_gate)
        {
            if (string.Equals(_sceneMode, mode, StringComparison.Ordinal))
            {
                return;
            }

            _sceneMode = mode;
            AppLog.Info($"режим: {mode}");
            snapshot = BuildSnapshot();
        }

        Notify(snapshot);
    }

    public void SetInstallDirectory(string? installDirectory)
    {
        ControllerSnapshot? snapshot;
        lock (_gate)
        {
            if (string.Equals(_installDirectory, installDirectory, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _installDirectory = installDirectory;
            snapshot = BuildSnapshot();
        }

        Notify(snapshot);
    }

    /// <summary>Forces an immediate poll + notification (e.g. after a settings change).</summary>
    public void PollNow()
    {
        PollAvailability();
    }

    /// <summary>
    /// The reconnect trigger (hotkey / overlay click / tray menu). Thread-safe; may be called
    /// from the UI thread while the TCP work runs inline (it is sub-millisecond).
    /// </summary>
    public ReconnectAttemptResult TriggerReconnect()
    {
        ReconnectAttemptResult result;
        lock (_gate)
        {
            if (_status == ReconnectStatus.Disconnected)
            {
                AppLog.Warn("реконнект уже идёт — триггер проигнорирован");
                return new ReconnectAttemptResult(false, false, null, DisconnectFailureReason.None, -1, null);
            }

            var endpoint = _endpoint;
            var sceneMode = _sceneMode;

            if (endpoint is null && !_settings.FallbackKill)
            {
                AppLog.Warn("адрес матч-сервера неизвестен");
                result = new ReconnectAttemptResult(false, false, null, DisconnectFailureReason.MatchNotFound, -1, ReconnectAttemptResult.NoServerMessage);
                Notify(BuildSnapshot());
                ReconnectAttempted?.Invoke(result);
                return result;
            }

            if (endpoint is not null && !_settings.FallbackKill)
            {
                var count = _reconnector.CountEstablished(endpoint.Value.Address, endpoint.Value.Port);
                if (count == 0)
                {
                    AppLog.Warn($"нет живых соединений с {endpoint}");
                    result = new ReconnectAttemptResult(false, false, null, DisconnectFailureReason.MatchNotFound, -1, ReconnectAttemptResult.NoServerMessage);
                    Notify(BuildSnapshot());
                    ReconnectAttempted?.Invoke(result);
                    return result;
                }
            }

            var outcome = _reconnector.Disconnect(endpoint?.Address, endpoint?.Port ?? 0, _settings.FallbackKill, sceneMode);

            string? userMessage;
            if (outcome.Success)
            {
                _hasLastError = false;
                _status = ReconnectStatus.Disconnected;
                StartReconnectTimeout();
                AppLog.Info("статус: Отключено, ждём переподключения клиента (таймаут 20 с)");
                userMessage = null;
            }
            else
            {
                switch (outcome.Reason)
                {
                    case DisconnectFailureReason.MatchNotFound:
                        userMessage = ReconnectAttemptResult.NoServerMessage;
                        break;
                    case DisconnectFailureReason.AccessDenied:
                    case DisconnectFailureReason.NotElevated:
                        _hasLastError = true;
                        userMessage = ReconnectAttemptResult.NoAdminMessage;
                        break;
                    default:
                        _hasLastError = true;
                        userMessage = null;
                        break;
                }
            }

            result = new ReconnectAttemptResult(outcome.Success, outcome.UsedFallback, outcome.Target, outcome.Reason, outcome.RawResult, userMessage);
            Notify(BuildSnapshot());
        }

        ReconnectAttempted?.Invoke(result);
        return result;
    }

    private void StartReconnectTimeout()
    {
        _reconnectTimeoutTimer?.Dispose();
        _reconnectTimeoutTimer = new System.Threading.Timer(
            _ => OnReconnectTimeout(),
            null,
            ReconnectTimeout,
            Timeout.InfiniteTimeSpan);
    }

    private void StopReconnectTimeout()
    {
        _reconnectTimeoutTimer?.Dispose();
        _reconnectTimeoutTimer = null;
    }

    private void OnReconnectTimeout()
    {
        ControllerSnapshot? snapshot;
        lock (_gate)
        {
            StopReconnectTimeout();
            if (_status != ReconnectStatus.Disconnected)
            {
                return;
            }

            _status = ReconnectStatus.Connected;
            AppLog.Warn("таймаут 20 с истёк — возвращаю статус Connected");
            snapshot = BuildSnapshot();
        }

        Notify(snapshot);
    }

    private void PollAvailability()
    {
        ControllerSnapshot? snapshot;
        lock (_gate)
        {
            if (_endpoint is { } endpoint)
            {
                _establishedConnections = _reconnector.CountEstablished(endpoint.Address, endpoint.Port);
            }

            snapshot = BuildSnapshot();
        }

        Notify(snapshot);
    }

    private ControllerSnapshot BuildSnapshot()
    {
        lock (_gate)
        {
            return new ControllerSnapshot
            {
                Status = _status,
                Endpoint = _endpoint,
                SceneMode = _sceneMode,
                EstablishedConnections = _establishedConnections,
                InstallDirectory = _installDirectory,
                HasLastError = _hasLastError
            };
        }
    }

    private void Notify(ControllerSnapshot? snapshot)
    {
        if (snapshot is not null)
        {
            StateChanged?.Invoke(snapshot);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            StopReconnectTimeout();
        }

        _availabilityTimer.Dispose();
    }
}
