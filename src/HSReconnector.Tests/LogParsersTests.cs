using HSReconnector.Core;

namespace HSReconnector.Tests;

/// <summary>
/// Parser tests against REAL log lines captured from this machine (2026-12-05,
/// post-Unity-migration Hearthstone) plus the legacy pre-migration format.
/// </summary>
public class LogParsersTests
{
    private static string FixturePath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    [Fact]
    public void TryParseServerEndpoint_CurrentFormat_ExtractsEverything()
    {
        const string line = "I 18:45:38.8481863 [GameNetLogger] Network.GotoGameServe() - address= 5.42.177.91:3724, game=1459, client=143698698, spectateKey=CDDiGL reconnecting=False";

        var ok = LogParsers.TryParseServerEndpoint(line, out var endpoint);

        Assert.True(ok);
        Assert.Equal("5.42.177.91", endpoint.Address);
        Assert.Equal((ushort)3724, endpoint.Port);
        Assert.Equal(1459u, endpoint.GameId);
        Assert.False(endpoint.Reconnecting);
    }

    [Fact]
    public void TryParseServerEndpoint_LegacyFormat_WithTrailingR_Works()
    {
        const string line = "D 21:12:34.567890 Network.GotoGameServer() - address=24.105.29.1:3724";

        var ok = LogParsers.TryParseServerEndpoint(line, out var endpoint);

        Assert.True(ok);
        Assert.Equal("24.105.29.1", endpoint.Address);
        Assert.Equal((ushort)3724, endpoint.Port);
        Assert.Null(endpoint.GameId);
        Assert.Null(endpoint.Reconnecting);
    }

    [Fact]
    public void TryParseServerEndpoint_ReconnectingFlag_IsParsedCaseInsensitively()
    {
        const string line = "I 18:57:14.7787416 [GameNetLogger] Network.GotoGameServe() - address= 5.42.177.101:3724, game=1512, client=143698698, spectateKey=KHBDcg reconnecting=True";

        var ok = LogParsers.TryParseServerEndpoint(line, out var endpoint);

        Assert.True(ok);
        Assert.Equal("5.42.177.101", endpoint.Address);
        Assert.Equal((ushort)3724, endpoint.Port);
        Assert.Equal(1512u, endpoint.GameId);
        Assert.True(endpoint.Reconnecting);
    }

    [Theory]
    [InlineData("I 18:45:38.8481863 TcpConnection - possible ip address: 5.42.177.91")]
    [InlineData("I 18:45:40.5916010 [LuckyDraw] LuckyDrawManager status: Requested lucky draw data from Hearthstone server. Waiting for a response...")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParseServerEndpoint_NoiseLines_ReturnsFalse(string? line)
    {
        Assert.False(LogParsers.TryParseServerEndpoint(line, out _));
    }

    [Fact]
    public void TryParseServerEndpoint_FullRealFixture_LastLineWins()
    {
        ServerEndpoint? last = null;

        foreach (var line in File.ReadLines(FixturePath("Hearthstone.log")))
        {
            if (LogParsers.TryParseServerEndpoint(line, out var endpoint))
            {
                last = endpoint;
            }
        }

        Assert.NotNull(last);
        Assert.Equal("5.42.177.101", last!.Value.Address);
        Assert.Equal((ushort)3724, last.Value.Port);
        Assert.Equal(1512u, last.Value.GameId);
        Assert.True(last.Value.Reconnecting);
    }

    [Fact]
    public void TryParseSceneMode_ExtractsPreUnloadAndLoadedModes()
    {
        Assert.True(LogParsers.TryParseSceneMode(
            "D 18:44:38.5094682 LoadingScreen.OnScenePreUnload() - prevMode=HUB nextMode=BACON m_phase=INVALID", out var preUnload));
        Assert.Equal("BACON", preUnload);

        Assert.True(LogParsers.TryParseSceneMode(
            "D 18:44:42.6101048 LoadingScreen.OnSceneLoaded() - prevMode=HUB currMode=BACON", out var loaded));
        Assert.Equal("BACON", loaded);
    }

    [Fact]
    public void TryParseSceneMode_NoiseAndPhaseLines_ReturnFalse()
    {
        Assert.False(LogParsers.TryParseSceneMode(
            "D 18:44:42.6101048 LoadingScreen.OnSceneLoaded() - END - INVALID != Phase.WAITING_FOR_SCENE_LOAD", out _));
        Assert.False(LogParsers.TryParseSceneMode(
            "D 18:45:47.0383805 LoadingScreen.FinishPreviousScene()", out _));
    }

    [Fact]
    public void TryParseSceneMode_FullRealFixture_LastModeIsGameplay()
    {
        var lastMode = string.Empty;

        foreach (var line in File.ReadLines(FixturePath("LoadingScreen.log")))
        {
            if (LogParsers.TryParseSceneMode(line, out var mode))
            {
                lastMode = mode;
            }
        }

        Assert.Equal("GAMEPLAY", lastMode);
    }
}
