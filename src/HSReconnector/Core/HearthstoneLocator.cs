using System.Diagnostics;
using System.IO;
using HSReconnector.Native;
using Microsoft.Win32;

namespace HSReconnector.Core;

/// <summary>
/// Discovers the Hearthstone install directory and the newest per-session log folder
/// (<c>&lt;install&gt;\Logs\Hearthstone_YYYY_MM_DD_HH_MM_SS\</c>). The game is fully
/// passive to us: we only read its logs, never write anything into its directory.
/// </summary>
public static class HearthstoneLocator
{
    public const string HearthstoneProcessName = "Hearthstone";
    public const string LogsFolderName = "Logs";
    public const string SessionPrefix = "Hearthstone_";
    public const string HearthstoneLogFileName = "Hearthstone.log";
    public const string LoadingScreenLogFileName = "LoadingScreen.log";

    /// <summary>A candidate install directory is valid iff <c>&lt;candidate&gt;\Logs</c> exists.</summary>
    public static bool IsValidInstallDirectory(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        try
        {
            return Directory.Exists(Path.Combine(candidate.Trim(), LogsFolderName));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Install directory detection order:
    /// 1. explicit settings override, 2. path of the running Hearthstone process (same session),
    /// 3. registry uninstall entry, 4. common paths. Returns null if nothing valid is found.
    /// </summary>
    public static string? FindInstallDirectory(string? settingsOverride = null)
    {
        if (IsValidInstallDirectory(settingsOverride))
        {
            return settingsOverride!.Trim();
        }

        var fromProcess = TryFindFromRunningProcess();
        if (fromProcess is not null)
        {
            return fromProcess;
        }

        var fromRegistry = TryFindFromRegistry();
        if (fromRegistry is not null)
        {
            return fromRegistry;
        }

        foreach (var candidate in GetCommonInstallPaths())
        {
            if (IsValidInstallDirectory(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Newest <c>Logs\Hearthstone_*</c> session directory (by CreationTimeUtc), or null.</summary>
    public static string? FindNewestSessionDirectory(string? installDirectory)
    {
        if (string.IsNullOrWhiteSpace(installDirectory))
        {
            return null;
        }

        DirectoryInfo logsRoot;
        try
        {
            logsRoot = new DirectoryInfo(Path.Combine(installDirectory.Trim(), LogsFolderName));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return null;
        }

        DirectoryInfo[] sessions;
        try
        {
            sessions = logsRoot.GetDirectories();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }

        DirectoryInfo? newest = null;
        foreach (var session in sessions)
        {
            if (!session.Name.StartsWith(SessionPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            if (newest is null || session.CreationTimeUtc > newest.CreationTimeUtc)
            {
                newest = session;
            }
        }

        return newest?.FullName;
    }

    /// <summary>Full path of a log file inside a session directory, or null if the file does not exist.</summary>
    public static string? FindSessionLogFile(string? sessionDirectory, string fileName)
    {
        if (string.IsNullOrWhiteSpace(sessionDirectory))
        {
            return null;
        }

        try
        {
            var path = Path.Combine(sessionDirectory.Trim(), fileName);
            return File.Exists(path) ? path : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Running Hearthstone processes in our terminal session (caller disposes the results).</summary>
    public static IReadOnlyList<Process> GetHearthstoneProcesses()
    {
        int currentSessionId;
        using (var current = Process.GetCurrentProcess())
        {
            currentSessionId = current.SessionId;
        }

        var result = new List<Process>();
        foreach (var process in Process.GetProcessesByName(HearthstoneProcessName))
        {
            try
            {
                if (!process.HasExited && process.SessionId == currentSessionId)
                {
                    result.Add(process);
                    continue;
                }
            }
            catch
            {
                // Process exited during inspection.
            }

            process.Dispose();
        }

        return result;
    }

    /// <summary>Process ids of the running Hearthstone processes in our session.</summary>
    public static HashSet<uint> GetHearthstoneProcessIds()
    {
        var pids = new HashSet<uint>();
        var processes = GetHearthstoneProcesses();
        try
        {
            foreach (var process in processes)
            {
                pids.Add((uint)process.Id);
            }
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        return pids;
    }

    private static string? TryFindFromRunningProcess()
    {
        var processes = GetHearthstoneProcesses();
        try
        {
            foreach (var process in processes)
            {
                var exePath = Win32.TryGetProcessPath(process.Id);
                if (string.IsNullOrEmpty(exePath))
                {
                    continue;
                }

                try
                {
                    var directory = Path.GetDirectoryName(exePath);
                    if (IsValidInstallDirectory(directory))
                    {
                        return directory;
                    }
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
                {
                    // Malformed path from the OS; try the next process.
                }
            }

            return null;
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    private static string? TryFindFromRegistry()
    {
        var (hives, subkeys) = (new[]
        {
            RegistryHive.LocalMachine,
            RegistryHive.LocalMachine,
            RegistryHive.CurrentUser
        }, new[]
        {
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Hearthstone",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Hearthstone",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Hearthstone"
        });

        for (var i = 0; i < subkeys.Length; i++)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hives[i], Environment.Is64BitProcess ? RegistryView.Registry64 : RegistryView.Registry32);
                using var key = baseKey.OpenSubKey(subkeys[i]);
                if (key?.GetValue("InstallLocation") is string location && IsValidInstallDirectory(location))
                {
                    return location.Trim();
                }
            }
            catch
            {
                // Registry permission errors; try the next entry.
            }
        }

        return null;
    }

    private static IEnumerable<string> GetCommonInstallPaths()
    {
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Hearthstone");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Hearthstone");

        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch (IOException)
        {
            yield break;
        }

        foreach (var drive in drives)
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
            {
                continue;
            }

            yield return Path.Combine(drive.Name, "Hearthstone");
            yield return Path.Combine(drive.Name, "Games", "Hearthstone");
        }
    }
}
