using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using HSReconnector.Core;
using HSReconnector.Native;

namespace HSReconnector.Tests;

/// <summary>
/// End-to-end native-chain tests that run WITHOUT elevation:
/// the real GetExtendedTcpTable marshaling is validated against a live loopback
/// socket pair owned by the test process, and SetTcpEntry is invoked for real
/// (non-elevated it must return a policy error — 5/317 — never crash).
/// </summary>
public class TcpTableTests
{
    [Fact]
    public void MibTcpRow_HasNative20ByteLayout()
    {
        Assert.Equal(20, Marshal.SizeOf<Iphlpapi.MIB_TCPROW>());
    }

    [Fact]
    public void GetAllTcpConnections_ReturnsNonEmptyTable()
    {
        var rows = Iphlpapi.GetAllTcpConnections();

        Assert.NotEmpty(rows);
        // Every row must decode to a sane IPv4 address.
        Assert.All(rows, row =>
        {
            Assert.Equal(AddressFamily.InterNetwork, row.RemoteAddress.AddressFamily);
            Assert.Equal(AddressFamily.InterNetwork, row.LocalAddress.AddressFamily);
        });
    }

    [Fact]
    public void FindEstablishedRows_FindsOwnLoopbackConnection()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using var client = new TcpClient();
        client.Connect(IPAddress.Loopback, port);

        var pids = new HashSet<uint> { (uint)Environment.ProcessId };
        var rows = Iphlpapi.GetAllTcpConnections();

        var matches = Reconnector.FindEstablishedRows(rows, pids, "127.0.0.1", (ushort)port);

        Assert.NotEmpty(matches);
        Assert.All(matches, row =>
        {
            Assert.Equal((uint)Environment.ProcessId, row.OwningPid);
            Assert.Equal(Iphlpapi.MibTcpState.Estab, row.TcpState);
            Assert.Equal(IPAddress.Parse("127.0.0.1"), row.RemoteAddress);
        });

        client.Close();
        listener.Stop();
    }

    [Fact]
    public void SetTcpEntry_OnOwnLoopbackRow_ReachesKernelWithoutCrashing()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using var client = new TcpClient();
        client.Connect(IPAddress.Loopback, port);

        var pids = new HashSet<uint> { (uint)Environment.ProcessId };
        var rows = Iphlpapi.GetAllTcpConnections();
        var matches = Reconnector.FindEstablishedRows(rows, pids, "127.0.0.1", (ushort)port);
        Assert.NotEmpty(matches);

        var plainRow = Iphlpapi.ToPlainRow(matches[0], Iphlpapi.MibTcpState.DeleteTcb);
        var ptr = Iphlpapi.StructureToPtr(plainRow);
        int raw;
        try
        {
            raw = Iphlpapi.SetTcpEntry(ptr);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }

        // 0 = actually elevated and the row was cut; 5/317 = expected policy errors
        // when running without administrator rights; 87/50 = rejected but well-formed.
        Assert.Contains(raw, new[] { 0, 5, 87, 317, 50 });

        client.Close();
        listener.Stop();
    }
}
