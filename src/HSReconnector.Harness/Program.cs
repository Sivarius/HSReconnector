// Non-elevated smoke harness: exercises the real discovery + parsers + native chain
// against the machine's actual Hearthstone logs. Run:
//   dotnet run --project src/HSReconnector.Harness -c Release
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using HSReconnector.Core;
using HSReconnector.Native;

Console.WriteLine("== HSReconnector smoke harness ==");

var install = HearthstoneLocator.FindInstallDirectory(null);
Console.WriteLine($"install dir : {install ?? "<not found>"}");

var session = install is null ? null : HearthstoneLocator.FindNewestSessionDirectory(install);
Console.WriteLine($"session dir : {session ?? "<none>"}");

if (session is not null)
{
    ServerEndpoint? lastEndpoint = null;
    foreach (var line in TailLines(HearthstoneLocator.FindSessionLogFile(session, HearthstoneLocator.HearthstoneLogFileName)))
    {
        if (LogParsers.TryParseServerEndpoint(line, out var endpoint))
        {
            lastEndpoint = endpoint;
        }
    }

    Console.WriteLine($"  endpoint   : {lastEndpoint?.ToString() ?? "—"}  game={lastEndpoint?.GameId}  reconnecting={lastEndpoint?.Reconnecting}");

    string? lastMode = null;
    foreach (var line in TailLines(HearthstoneLocator.FindSessionLogFile(session, HearthstoneLocator.LoadingScreenLogFileName)))
    {
        if (LogParsers.TryParseSceneMode(line, out var mode))
        {
            lastMode = mode;
        }
    }

    Console.WriteLine($"  last mode  : {lastMode ?? "—"}");
}

Console.WriteLine("== TCP chain probe (own loopback connection) ==");
using (var listener = new TcpListener(IPAddress.Loopback, 0))
{
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;

    using var client = new TcpClient();
    client.Connect(IPAddress.Loopback, port);

    var pids = new HashSet<uint> { (uint)Environment.ProcessId };
    var rows = Iphlpapi.GetAllTcpConnections();
    var matches = Reconnector.FindEstablishedRows(rows, pids, "127.0.0.1", (ushort)port);
    Console.WriteLine($"  tcp rows={rows.Count}, own loopback matches={matches.Count}");

    if (matches.Count > 0)
    {
        var plain = Iphlpapi.ToPlainRow(matches[0], Iphlpapi.MibTcpState.DeleteTcb);
        var ptr = Iphlpapi.StructureToPtr(plain);
        int raw;
        try
        {
            raw = Iphlpapi.SetTcpEntry(ptr);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }

        Console.WriteLine($"  SetTcpEntry raw={raw}  (0 = сработало/повышенные права; 5/317 = ожидаемо без админа)");
    }

    client.Close();
    listener.Stop();
}

Console.WriteLine("== harness done ==");

static IEnumerable<string> TailLines(string? path, int tailBytes = 4 * 1024 * 1024)
{
    if (path is null || !File.Exists(path))
    {
        Console.WriteLine($"-- {Path.GetFileName(path ?? "?")} <missing>");
        yield break;
    }

    Console.WriteLine($"-- {path}");
    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
    stream.Seek(Math.Max(0, stream.Length - tailBytes), SeekOrigin.Begin);
    using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
    while (reader.ReadLine() is { } line)
    {
        yield return line;
    }
}
