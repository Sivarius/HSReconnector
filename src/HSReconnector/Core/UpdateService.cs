using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace HSReconnector.Core;

/// <summary>Latest-release info fetched from the GitHub API.</summary>
public sealed record UpdateInfo(Version Latest, string ReleaseUrl);

/// <summary>Outcome of one update check; Succeeded=false means network/API failure.</summary>
public sealed record UpdateCheckResult(UpdateInfo? Info, bool IsNewerAvailable, bool Succeeded)
{
    public static UpdateCheckResult Failed { get; } = new(null, false, false);
}

/// <summary>
/// Checks github.com/Sivarius/HSReconnector/releases/latest for a newer tagged release.
/// Automatic check ~10 s after startup, then every 12 h; the settings window can also
/// trigger one manually. All failures are silent (network down, API changed) — an
/// update check must never disturb the game session.
/// </summary>
public sealed class UpdateService : IDisposable
{
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/Sivarius/HSReconnector/releases/latest";

    private readonly HttpClient _http;
    private readonly Version _currentVersion;
    private System.Threading.Timer? _autoCheckTimer;
    private bool _disposed;

    /// <summary>Raised from a background thread after every check (manual or automatic).</summary>
    public event Action<UpdateCheckResult>? CheckCompleted;

    public UpdateCheckResult? LastResult { get; private set; }

    public Version CurrentVersion => _currentVersion;

    public UpdateService(Version? currentVersion = null)
    {
        _currentVersion = currentVersion
            ?? Assembly.GetExecutingAssembly().GetName().Version
            ?? new Version(1, 0, 0);
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        // api.github.com rejects requests without a User-Agent.
        _http.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("HSReconnector", _currentVersion.ToString()));
    }

    /// <summary>Automatic checks: first one after <paramref name="initialDelay"/>, then every interval.</summary>
    public void StartAutomaticChecks(TimeSpan initialDelay, TimeSpan interval)
    {
        _autoCheckTimer?.Dispose();
        _autoCheckTimer = new System.Threading.Timer(
            _ => _ = CheckAsync(),
            null,
            initialDelay,
            interval);
    }

    /// <summary>Performs one check; returns the result and also raises <see cref="CheckCompleted"/>.</summary>
    public async Task<UpdateCheckResult> CheckAsync()
    {
        var result = await TryFetchLatestAsync().ConfigureAwait(false);
        LastResult = result;
        CheckCompleted?.Invoke(result);
        return result;
    }

    public void OpenReleasePage(string releaseUrl)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = releaseUrl, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error($"не удалось открыть '{releaseUrl}'", ex);
        }
    }

    private async Task<UpdateCheckResult> TryFetchLatestAsync()
    {
        if (_disposed)
        {
            return UpdateCheckResult.Failed;
        }

        try
        {
            var text = await _http.GetStringAsync(LatestReleaseApiUrl).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;
            var url = root.TryGetProperty("html_url", out var urlElement) ? urlElement.GetString() : null;
            if (TryParseTag(tag) is not { } latest || string.IsNullOrEmpty(url))
            {
                return UpdateCheckResult.Failed;
            }

            var info = new UpdateInfo(latest, url);
            return new UpdateCheckResult(info, IsNewer(_currentVersion, latest), true);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            AppLog.Warn($"проверка обновлений не удалась: {ex.GetType().Name}");
            return UpdateCheckResult.Failed;
        }
    }

    /// <summary>Parses a release tag like "v1.0.2" (with or without the leading "v").</summary>
    public static Version? TryParseTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return null;
        }

        var text = tag.Trim();
        if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            text = text[1..];
        }

        return Version.TryParse(text, out var version) ? version : null;
    }

    public static bool IsNewer(Version current, Version latest) => latest > current;

    public void Dispose()
    {
        _disposed = true;
        _autoCheckTimer?.Dispose();
        _http.Dispose();
    }
}
