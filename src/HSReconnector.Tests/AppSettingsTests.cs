using HSReconnector.Core;

namespace HSReconnector.Tests;

public class AppSettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hsreconnector-settings-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void SaveAndLoad_RoundTripsAllFields()
    {
        var original = new AppSettings
        {
            Hotkey = "Ctrl+Alt+F9",
            OverlayEnabled = false,
            OverlayX = 123.5,
            OverlayY = 45.5,
            FallbackKill = true,
            AutoStart = true,
            Language = "ru",
            HsDirectory = @"D:\Games\Hearthstone"
        };
        original.Save(_dir);

        var loaded = AppSettings.Load(_dir);

        Assert.Equal("Ctrl+Alt+F9", loaded.Hotkey);
        Assert.False(loaded.OverlayEnabled);
        Assert.Equal(123.5, loaded.OverlayX);
        Assert.Equal(45.5, loaded.OverlayY);
        Assert.True(loaded.FallbackKill);
        Assert.True(loaded.AutoStart);
        Assert.Equal("ru", loaded.Language);
        Assert.Equal(@"D:\Games\Hearthstone", loaded.HsDirectory);
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        var settings = AppSettings.Load(_dir);

        Assert.Equal("Ctrl+Alt+R", settings.Hotkey);
        Assert.True(settings.OverlayEnabled);
        Assert.False(settings.FallbackKill);
        Assert.False(settings.AutoStart);
        Assert.Null(settings.HsDirectory);
    }

    [Fact]
    public void Load_CorruptJson_BacksUpAndReturnsDefaults()
    {
        Directory.CreateDirectory(_dir);
        var path = AppSettings.GetSettingsPath(_dir);
        File.WriteAllText(path, "{ this is not json !!!");

        var settings = AppSettings.Load(_dir);

        Assert.Equal("Ctrl+Alt+R", settings.Hotkey);
        Assert.True(File.Exists(path + ".bak"));
    }

    [Fact]
    public void Load_BlankHotkey_FallsBackToDefault()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(AppSettings.GetSettingsPath(_dir), @"{ ""Hotkey"": """" }");

        var settings = AppSettings.Load(_dir);

        Assert.Equal("Ctrl+Alt+R", settings.Hotkey);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort temp cleanup.
        }
    }
}
