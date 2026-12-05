using System.Text.RegularExpressions;

namespace HSReconnector.Core;

/// <summary>A game-server endpoint captured from the Hearthstone log.</summary>
/// <param name="Address">IPv4 address of the match server.</param>
/// <param name="Port">TCP port of the match server.</param>
/// <param name="GameId">Game id from the same log line, if present.</param>
/// <param name="Reconnecting">Reconnect flag from the same log line, if present.</param>
public readonly record struct ServerEndpoint(string Address, ushort Port, uint? GameId, bool? Reconnecting)
{
    public override string ToString() => $"{Address}:{Port}";
}

/// <summary>
/// Pure, stateless parsers for the two Hearthstone log formats this app cares about:
/// the game-server endpoint line in <c>Hearthstone.log</c> and the scene-mode lines in
/// <c>LoadingScreen.log</c>. Verified against real logs (2026-12-05, post-Unity migration).
/// </summary>
public static class LogParsers
{
    /// <summary>
    /// Current (post-Unity migration) line writes the tag as <c>GotoGameServe</c> (no trailing "r"):
    /// <c>I 18:45:38.8481863 [GameNetLogger] Network.GotoGameServe() - address= 5.42.177.91:3724, game=1459, ... reconnecting=False</c>
    /// Legacy lines wrote <c>GotoGameServer</c> — the trailing "r" is optional, and the space
    /// after <c>address=</c> is tolerated by the <c>\s*</c>.
    /// </summary>
    private static readonly Regex GotoGameServerRegex = new(
        @"Network\.GotoGameServe(?:r)?\(\)\s*-\s*address=\s*(\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}):(\d{1,5})",
        RegexOptions.Compiled);

    private static readonly Regex GameIdRegex = new(@"\bgame=(\d+)", RegexOptions.Compiled);

    private static readonly Regex ReconnectingRegex = new(
        @"\breconnecting=(True|False)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex SceneLoadedModeRegex = new(
        @"OnSceneLoaded\(\).*?currMode=(\w+)", RegexOptions.Compiled);

    private static readonly Regex ScenePreUnloadModeRegex = new(
        @"OnScenePreUnload\(\).*?nextMode=(\w+)", RegexOptions.Compiled);

    /// <summary>
    /// Parses a <c>Network.GotoGameServe(r)</c> line. Optional <c>game=</c>/<c>reconnecting=</c>
    /// groups are extracted when present and silently omitted otherwise.
    /// </summary>
    public static bool TryParseServerEndpoint(string? line, out ServerEndpoint endpoint)
    {
        endpoint = default;
        if (string.IsNullOrEmpty(line))
        {
            return false;
        }

        var match = GotoGameServerRegex.Match(line);
        if (!match.Success)
        {
            return false;
        }

        if (!ushort.TryParse(match.Groups[2].Value, out var port))
        {
            return false;
        }

        uint? gameId = null;
        var gameIdMatch = GameIdRegex.Match(line);
        if (gameIdMatch.Success && uint.TryParse(gameIdMatch.Groups[1].Value, out var gameIdValue))
        {
            gameId = gameIdValue;
        }

        bool? reconnecting = null;
        var reconnectingMatch = ReconnectingRegex.Match(line);
        if (reconnectingMatch.Success)
        {
            reconnecting = string.Equals(reconnectingMatch.Groups[1].Value, "True", StringComparison.OrdinalIgnoreCase);
        }

        endpoint = new ServerEndpoint(match.Groups[1].Value, port, gameId, reconnecting);
        return true;
    }

    /// <summary>
    /// Parses a LoadingScreen scene-mode line. <c>OnSceneLoaded ... currMode=X</c> is authoritative;
    /// <c>OnScenePreUnload ... nextMode=X</c> is the transition into the upcoming mode.
    /// </summary>
    public static bool TryParseSceneMode(string? line, out string mode)
    {
        mode = string.Empty;
        if (string.IsNullOrEmpty(line))
        {
            return false;
        }

        var loaded = SceneLoadedModeRegex.Match(line);
        if (loaded.Success)
        {
            mode = loaded.Groups[1].Value;
            return true;
        }

        var preUnload = ScenePreUnloadModeRegex.Match(line);
        if (preUnload.Success)
        {
            mode = preUnload.Groups[1].Value;
            return true;
        }

        return false;
    }
}
