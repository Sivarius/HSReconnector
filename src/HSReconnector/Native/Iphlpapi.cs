using System.Net;
using System.Runtime.InteropServices;
using FILETIME = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace HSReconnector.Native;

/// <summary>
/// iphlpapi.dll interop: the IPv4 TCP table (owner-module flavor) and <c>SetTcpEntry</c>.
/// Struct layouts follow the verified layouts of the original HDT-Reconnector plugin
/// (haoruan, Apache-2.0): ports are 4 network-order bytes, addresses are network-order
/// <c>uint</c>s, and the row struct is 20 bytes.
/// </summary>
public static class Iphlpapi
{
    public const int AF_INET = 2;

    public enum MibTcpState : uint
    {
        Closed = 1,
        Listen = 2,
        SynSent = 3,
        SynRcvd = 4,
        Estab = 5,
        FinWait1 = 6,
        FinWait2 = 7,
        CloseWait = 8,
        Closing = 9,
        LastAck = 10,
        TimeWait = 11,
        DeleteTcb = 12
    }

    public enum TcpTableClass
    {
        BasicListener = 0,
        BasicConnections = 1,
        BasicAll = 2,
        OwnerPidListener = 3,
        OwnerPidConnections = 4,
        OwnerPidAll = 5,
        OwnerModuleListener = 6,
        OwnerModuleConnections = 7,
        OwnerModuleAll = 8
    }

    public enum SetTcpErrorCode
    {
        NoError = 0,
        ErrorAccessDenied = 5,
        ErrorInvalidParameter = 87,
        ErrorNotSupported = 50,
        ErrorNotElevated = 317
    }

    /// <summary>Plain TCP row: 20 bytes, used by SetTcpEntry.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct MIB_TCPROW
    {
        public uint State;
        public uint LocalAddr;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] LocalPort;
        public uint RemoteAddr;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] RemotePort;
    }

    /// <summary>Owner-module TCP row: state/addresses/ports + owning PID + create timestamp + module info.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct MIB_TCPROW_OWNER_MODULE
    {
        public uint State;
        public uint LocalAddr;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] LocalPort;
        public uint RemoteAddr;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] RemotePort;
        public uint OwningPid;
        public FILETIME CreateTimestamp;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public ulong[] OwningModuleInfo;

        public readonly uint ProcessId => OwningPid;

        /// <summary>Address is stored as a network-order uint; IPAddress(uint) interprets it big-endian.</summary>
        public readonly IPAddress LocalAddress => new(LocalAddr);

        public readonly IPAddress RemoteAddress => new(RemoteAddr);

        /// <summary>Ports are 4 network-order bytes: byte 0 is the high byte.</summary>
        public readonly ushort LocalPortNumber => DecodePort(LocalPort);

        public readonly ushort RemotePortNumber => DecodePort(RemotePort);

        public readonly MibTcpState TcpState => (MibTcpState)State;

        public readonly DateTime CreatedUtc => FileTimeToDateTime(CreateTimestamp);
    }

    /// <summary>Table header: entry count + a 1-element array that we marshal manually row by row.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct MIB_TCPTABLE_OWNER_MODULE
    {
        public uint DwNumEntries;
        [MarshalAs(UnmanagedType.ByValArray, ArraySubType = UnmanagedType.Struct, SizeConst = 1)]
        public MIB_TCPROW_OWNER_MODULE[] Table;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(
        IntPtr pTcpTable, ref int dwOutBufLen, bool sort, int ipVersion, TcpTableClass tableClass, uint reserved);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    public static extern int SetTcpEntry(IntPtr tcpRow);

    /// <summary>All IPv4 TCP rows with owner information (TCP_TABLE_OWNER_MODULE_ALL).</summary>
    public static List<MIB_TCPROW_OWNER_MODULE> GetAllTcpConnections()
    {
        var bufferSize = 0;
        _ = GetExtendedTcpTable(IntPtr.Zero, ref bufferSize, false, AF_INET, TcpTableClass.OwnerModuleAll, 0);
        if (bufferSize <= 0)
        {
            return new List<MIB_TCPROW_OWNER_MODULE>();
        }

        var tablePtr = Marshal.AllocHGlobal(bufferSize);
        try
        {
            var result = GetExtendedTcpTable(tablePtr, ref bufferSize, false, AF_INET, TcpTableClass.OwnerModuleAll, 0);
            if (result != 0)
            {
                HSReconnector.Core.AppLog.Warn($"GetExtendedTcpTable вернула ошибку {result}");
                return new List<MIB_TCPROW_OWNER_MODULE>();
            }

            var table = Marshal.PtrToStructure<MIB_TCPTABLE_OWNER_MODULE>(tablePtr);
            var rowCount = checked((int)table.DwNumEntries);
            var rows = new List<MIB_TCPROW_OWNER_MODULE>(rowCount);

            long rowOffset = Marshal.OffsetOf<MIB_TCPTABLE_OWNER_MODULE>(nameof(MIB_TCPTABLE_OWNER_MODULE.Table)).ToInt64();
            var rowSize = Marshal.SizeOf<MIB_TCPROW_OWNER_MODULE>();
            var rowPtr = IntPtr.Add(tablePtr, (int)rowOffset);

            for (var i = 0; i < rowCount; i++)
            {
                rows.Add(Marshal.PtrToStructure<MIB_TCPROW_OWNER_MODULE>(rowPtr));
                rowPtr = IntPtr.Add(rowPtr, rowSize);
            }

            return rows;
        }
        finally
        {
            Marshal.FreeHGlobal(tablePtr);
        }
    }

    /// <summary>Builds a SetTcpEntry-compatible copy of an owner-module row.</summary>
    public static MIB_TCPROW ToPlainRow(in MIB_TCPROW_OWNER_MODULE row, MibTcpState state)
    {
        return new MIB_TCPROW
        {
            State = (uint)state,
            LocalAddr = row.LocalAddr,
            LocalPort = (byte[])row.LocalPort.Clone(),
            RemoteAddr = row.RemoteAddr,
            RemotePort = (byte[])row.RemotePort.Clone()
        };
    }

    /// <summary>Marshals a row into unmanaged memory; caller must free. Only use with short-lived pointers.</summary>
    public static IntPtr StructureToPtr(in MIB_TCPROW row)
    {
        var ptr = Marshal.AllocHGlobal(Marshal.SizeOf<MIB_TCPROW>());
        Marshal.StructureToPtr(row, ptr, fDeleteOld: false);
        return ptr;
    }

    private static ushort DecodePort(byte[] networkOrderPort)
    {
        return (ushort)((networkOrderPort[0] << 8) | networkOrderPort[1]);
    }

    private static DateTime FileTimeToDateTime(FILETIME fileTime)
    {
        var raw = ((long)(ulong)(uint)fileTime.dwHighDateTime << 32) | (uint)fileTime.dwLowDateTime;
        try
        {
            return DateTime.FromFileTimeUtc(raw);
        }
        catch (ArgumentOutOfRangeException)
        {
            // Row created before connection tracking started; treat as unknown.
            return DateTime.MinValue;
        }
    }
}
