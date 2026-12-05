using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HSReconnector.Core;

/// <summary>
/// Persisted settings, stored as JSON at <c>%LocalAppData%\HSReconnector\settings.json</c>.
/// Deserialization is tolerant: missing fields keep their defaults, a corrupt file is
/// backed up (to <c>settings.json.bak</c>) and replaced with defaults.
/// </summary>
public sealed class AppSettings
{
    public string Hotkey { get; set; } = "Ctrl+Alt+R";

    public bool OverlayEnabled { get; set; } = true;

    public double? OverlayX { get; set; }

    public double? OverlayY { get; set; }

    /// <summary>
    /// Emergency mode: when the match-server address is unknown (or has no live connection),
    /// cut the newest established Hearthstone TCP connection instead. Default off.
    /// </summary>
    public bool FallbackKill { get; set; }

    public bool AutoStart { get; set; }

    /// <summary>UI language code: "en" (default) or "ru".</summary>
    public string Language { get; set; } = "en";

    /// <summary>Explicit Hearthstone install directory override; null = auto-detect.</summary>
    public string? HsDirectory { get; set; }

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HSReconnector");

    public static string GetSettingsPath(string? directory = null) =>
        Path.Combine(directory ?? DefaultDirectory, "settings.json");

    private static JsonSerializerOptions JsonOptions => new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>Loads settings; never throws. A corrupt file is backed up and defaults are returned.</summary>
    public static AppSettings Load(string? directory = null)
    {
        var path = GetSettingsPath(directory);
        try
        {
            if (!File.Exists(path))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(path);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (settings is null)
            {
                AppLog.Warn("settings.json распарсился в null — использую значения по умолчанию");
                return new AppSettings();
            }

            if (string.IsNullOrWhiteSpace(settings.Hotkey))
            {
                settings.Hotkey = "Ctrl+Alt+R";
            }

            if (string.IsNullOrWhiteSpace(settings.Language))
            {
                settings.Language = "en";
            }

            return settings;
        }
        catch (JsonException ex)
        {
            AppLog.Error($"settings.json повреждён ({ex.Message}) — бэкап и значения по умолчанию");
            BackupCorruptFile(path);
            return new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("не удалось прочитать settings.json — значения по умолчанию", ex);
            return new AppSettings();
        }
    }

    public void Save(string? directory = null)
    {
        var path = GetSettingsPath(directory);
        try
        {
            var targetDir = directory ?? DefaultDirectory;
            Directory.CreateDirectory(targetDir);
            var json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(path, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("не удалось записать settings.json", ex);
        }
    }

    private static void BackupCorruptFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Copy(path, path + ".bak", overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("не удалось сохранить бэкап повреждённого settings.json", ex);
        }
    }
}
