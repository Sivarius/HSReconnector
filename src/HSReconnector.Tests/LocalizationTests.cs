using HSReconnector.Core;

namespace HSReconnector.Tests;

public class LocalizationTests
{
    [Fact]
    public void Default_IsEnglish()
    {
        Localization.Set(AppLanguage.English);

        Assert.Equal("Reconnect now", Localization.TrayReconnectNow);
        Assert.Equal("⟳ RECONNECT", Localization.OverlayReady);
        Assert.Equal("HSReconnector — waiting for a game", Localization.TrayTooltipWaiting);
    }

    [Fact]
    public void Russian_SwitchesAllSurfaces()
    {
        Localization.Set(AppLanguage.Russian);

        Assert.Equal("Реконнект сейчас", Localization.TrayReconnectNow);
        Assert.Equal("⟳ РЕКОННЕКТ", Localization.OverlayReady);
        Assert.Equal("ОТКЛЮЧЕНО…", Localization.OverlayDisconnected);
        Assert.Equal("Матч-сервер не найден", Localization.BalloonNoServer);
        Assert.StartsWith("HSReconnector — сервер", Localization.TrayTooltipServer("1.2.3.4:3724"));

        Localization.Set(AppLanguage.English); // don't leak RU into other tests
    }

    [Theory]
    [InlineData("ru", AppLanguage.Russian)]
    [InlineData("RU", AppLanguage.Russian)]
    [InlineData("en", AppLanguage.English)]
    [InlineData("", AppLanguage.English)]
    [InlineData(null, AppLanguage.English)]
    [InlineData("de", AppLanguage.English)] // unknown codes fall back to English
    public void Parse_ResolvesLanguageCodes(string? code, AppLanguage expected)
    {
        Assert.Equal(expected, Localization.Parse(code));
    }

    [Fact]
    public void ToCode_RoundTrips()
    {
        Assert.Equal("en", Localization.ToCode(AppLanguage.English));
        Assert.Equal("ru", Localization.ToCode(AppLanguage.Russian));
        foreach (var language in new[] { AppLanguage.English, AppLanguage.Russian })
        {
            Assert.Equal(language, Localization.Parse(Localization.ToCode(language)));
        }
    }
}
