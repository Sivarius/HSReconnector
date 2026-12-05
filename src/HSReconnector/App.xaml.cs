using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using HSReconnector.Core;
using HSReconnector.UI;
using Localization = HSReconnector.Core.Localization;

namespace HSReconnector;

/// <summary>
/// WPF application bootstrap: single-instance gate, settings, log watcher, reconnect
/// controller, global hotkey, tray icon, overlay button and the (lazy) settings window.
/// The tray owns the lifetime (ShutdownMode=OnExplicitShutdown).
/// </summary>
public partial class App : Application
{
    private const string SingleInstanceMutexName = "HSReconnector_SingleInstance_7B6E5A31-9D0C-4E21-8C4F-2A17D53B90E2";

    private Mutex? _singleInstanceMutex;
    private AppSettings _settings = null!;
    private LogWatcher _logWatcher = null!;
    private ReconnectController _controller = null!;
    private HotkeyManager _hotkey = null!;
    private TrayController _tray = null!;
    private UpdateService _updateService = null!;
    private OverlayWindow? _overlay;
    private SettingsWindow? _settingsWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        // Language must be applied before any UI (also before the "already running" box).
        _settings = AppSettings.Load();
        Localization.Set(Localization.Parse(_settings.Language));

        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            AppLog.Warn("приложение уже запущено — выходим");
            MessageBox.Show(Localization.AlreadyRunning, "HSReconnector",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(1);
            return;
        }

        // The controller is thread-safe (internal gate) and consumes watcher events
        // directly; everything UI-facing is marshalled through the dispatcher.
        _controller = new ReconnectController(_settings);
        _controller.StateChanged += ControllerOnStateChanged;
        _controller.ReconnectAttempted += ControllerOnReconnectAttempted;

        _logWatcher = new LogWatcher(() => HearthstoneLocator.FindInstallDirectory(_settings.HsDirectory));
        _logWatcher.ServerEndpointChanged += _controller.OnServerEndpoint;
        _logWatcher.SceneModeChanged += _controller.OnSceneMode;
        _logWatcher.SessionDirectoryChanged += _ => _controller.SetInstallDirectory(_logWatcher.CurrentInstallDirectory);
        _controller.SetInstallDirectory(HearthstoneLocator.FindInstallDirectory(_settings.HsDirectory));
        _logWatcher.Start();

        _hotkey = new HotkeyManager();
        _hotkey.Pressed += TriggerReconnect;
        if (!_hotkey.Register(_settings.Hotkey))
        {
            AppLog.Warn($"не удалось зарегистрировать '{_settings.Hotkey}' — комбинация занята другим приложением");
        }

        _tray = new TrayController();
        _tray.ReconnectRequested += TriggerReconnect;
        _tray.ShowSettingsRequested += ShowSettings;
        _tray.OpenGameLogRequested += OpenGameLog;
        _tray.ExitRequested += ExitApp;

        if (_settings.AutoStart)
        {
            // Repair the Run key (e.g. after the exe was moved).
            SetAutoStart(true);
        }

        _overlay = new OverlayWindow(_settings);
        _overlay.ReconnectRequested += TriggerReconnect;

        // Update check: first try ~10 s after startup, then every 12 h. Failures are silent.
        _updateService = new UpdateService();
        _updateService.CheckCompleted += OnUpdateCheckCompleted;
        _updateService.StartAutomaticChecks(TimeSpan.FromSeconds(10), TimeSpan.FromHours(12));

        AppLog.Info($"HSReconnector запущен (hotkey: {_hotkey.CurrentHotkey})");
    }

    /// <summary>Hotkey / overlay / tray trigger. Always called on the UI thread.</summary>
    private void TriggerReconnect()
    {
        _ = _controller.TriggerReconnect();
    }

    private void ControllerOnStateChanged(ControllerSnapshot snapshot)
    {
        // Raised from watcher/timer threads — marshal to the UI thread.
        Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            _tray.UpdateSnapshot(snapshot);
            _overlay?.UpdateSnapshot(snapshot);
            _settingsWindow?.UpdateSnapshot(snapshot);
        });
    }

    private void ControllerOnReconnectAttempted(ReconnectAttemptResult result)
    {
        if (result.UserMessage is null)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Normal,
            () => _tray.ShowBalloon("HSReconnector", result.UserMessage));
    }

    private void ShowSettings()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_settings, _hotkey, _controller, _logWatcher, OnHsDirectoryChanged, OnLanguageChanged, _updateService);
        }

        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    /// <summary>Language switched in the settings window: propagate to tray + overlay immediately.</summary>
    private void OnLanguageChanged()
    {
        _tray.ApplyLanguage();
        _controller.PollNow(); // forces a snapshot -> the overlay re-renders with new texts
    }

    /// <summary>Update check finished (background thread): balloon on a newer release.</summary>
    private void OnUpdateCheckCompleted(UpdateCheckResult result)
    {
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, () =>
        {
            if (result is { Succeeded: true, IsNewerAvailable: true, Info: { } info })
            {
                AppLog.Info($"доступна новая версия: {info.Latest} ({info.ReleaseUrl})");
                _tray.ShowUpdateAvailable(info.Latest, info.ReleaseUrl);
            }
            else if (result.Succeeded)
            {
                AppLog.Info($"проверка обновлений: актуально (latest на GitHub = {result.Info?.Latest.ToString() ?? "?"})");
            }
            // Network failures are logged inside UpdateService — no UI noise.
        });
    }

    /// <summary>HS directory override changed in the settings window: retarget the watcher.</summary>
    private void OnHsDirectoryChanged()
    {
        _logWatcher.Refresh();
        _controller.SetInstallDirectory(HearthstoneLocator.FindInstallDirectory(_settings.HsDirectory));
        _controller.PollNow();
    }

    private void OpenGameLog()
    {
        var path = _logWatcher.TryGetHearthstoneLogPath();
        if (path is null && _logWatcher.CurrentSessionDirectory is { } sessionDirectory)
        {
            path = sessionDirectory;
        }

        if (path is null && _logWatcher.CurrentInstallDirectory is { } installDirectory)
        {
            path = Path.Combine(installDirectory, HearthstoneLocator.LogsFolderName);
        }

        if (path is not null && (File.Exists(path) || Directory.Exists(path)))
        {
            OpenInShell(path);
        }
        else
        {
            _tray.ShowBalloon("HSReconnector", Localization.BalloonGameLogNotFound);
        }
    }

    private static void OpenInShell(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error($"не удалось открыть '{path}'", ex);
        }
    }

    internal static void SetAutoStart(bool enabled)
    {
        try
        {
            using var runKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (runKey is null)
            {
                return;
            }

            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (exePath is not null)
                {
                    runKey.SetValue("HSReconnector", $"\"{exePath}\"");
                    AppLog.Info("автозапуск включён");
                }
            }
            else
            {
                runKey.DeleteValue("HSReconnector", throwOnMissingValue: false);
                AppLog.Info("автозапуск выключен");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("не удалось обновить автозапуск в реестре", ex);
        }
    }

    private void ExitApp()
    {
        AppLog.Info("выход по запросу из трея");

        _settingsWindow?.CloseForReal();
        _settingsWindow = null;

        _overlay?.Hide();
        _tray.Dispose();
        _hotkey.Dispose();
        _logWatcher.Dispose();
        _controller.Dispose();
        _updateService.Dispose();

        try
        {
            _singleInstanceMutex?.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // We never owned it — nothing to release.
        }

        _singleInstanceMutex?.Dispose();
        Shutdown(0);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Error("необработанное исключение в UI-потоке", e.Exception);
        e.Handled = true; // A tray tool must survive anything the UI can throw at it.
    }
}
