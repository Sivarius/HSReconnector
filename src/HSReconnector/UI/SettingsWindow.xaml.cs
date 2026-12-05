using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using HSReconnector.Core;
using Localization = HSReconnector.Core.Localization;

namespace HSReconnector.UI;

/// <summary>
/// The main (only) window of the app: live status, hotkey editor, toggles, the app
/// event journal. Closing hides it back to the tray; the app exits via the tray menu.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly HotkeyManager _hotkey;
    private readonly ReconnectController _controller;
    private readonly LogWatcher _logWatcher;
    private readonly UpdateService _updateService;
    private readonly Action _hsDirectoryChanged;
    private readonly Action _languageChanged;
    private readonly DispatcherTimer _journalFlushingTimer;

    private readonly Queue<string> _pendingJournalLines = new();
    private bool _allowClose;
    private bool _journalSubscribed;
    private bool _suppressLanguageEvents;

    public SettingsWindow(
        AppSettings settings,
        HotkeyManager hotkey,
        ReconnectController controller,
        LogWatcher logWatcher,
        Action hsDirectoryChanged,
        Action languageChanged,
        UpdateService updateService)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _hotkey = hotkey ?? throw new ArgumentNullException(nameof(hotkey));
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _logWatcher = logWatcher ?? throw new ArgumentNullException(nameof(logWatcher));
        _hsDirectoryChanged = hsDirectoryChanged ?? throw new ArgumentNullException(nameof(hsDirectoryChanged));
        _languageChanged = languageChanged ?? throw new ArgumentNullException(nameof(languageChanged));
        _updateService = updateService ?? throw new ArgumentNullException(nameof(updateService));

        InitializeComponent();

        HotkeyBox.Text = _hotkey.CurrentHotkey.Length > 0 ? _hotkey.CurrentHotkey : _settings.Hotkey;
        OverlayToggle.IsChecked = _settings.OverlayEnabled;
        FallbackToggle.IsChecked = _settings.FallbackKill;
        AutoStartToggle.IsChecked = _settings.AutoStart;
        HsDirectoryBox.Text = _settings.HsDirectory ?? string.Empty;

        // Batch journal flushes so a chatty poller cannot flood the UI thread.
        _journalFlushingTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(400)
        };
        _journalFlushingTimer.Tick += (_, _) => FlushJournal();

        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_journalSubscribed)
        {
            _journalSubscribed = true;
            AppLog.LineAppended += OnJournalLine;
            _journalFlushingTimer.Start();
        }

        _suppressLanguageEvents = true;
        if (Localization.Parse(_settings.Language) == AppLanguage.Russian)
        {
            LanguageRussian.IsChecked = true;
        }
        else
        {
            LanguageEnglish.IsChecked = true;
        }
        _suppressLanguageEvents = false;

        ApplyLanguage();

        VersionText.Text = _updateService.CurrentVersion.ToString(3);
        if (_updateService.LastResult is { } lastResult)
        {
            ApplyUpdateState(lastResult);
        }

        _updateService.CheckCompleted += OnUpdateCheckCompleted;
    }

    private void OnUpdateCheckCompleted(UpdateCheckResult result)
    {
        // Raised from a background thread — marshal to the UI thread.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal,
            () => ApplyUpdateState(result));
    }

    /// <summary>Paints the update row: failure / newer version (with a link button) / up to date.</summary>
    private void ApplyUpdateState(UpdateCheckResult result)
    {
        if (!result.Succeeded)
        {
            UpdateStatusText.Text = Localization.UiCheckFailed;
            OpenReleaseButton.Visibility = Visibility.Collapsed;
            return;
        }

        if (result is { IsNewerAvailable: true, Info: { } info })
        {
            UpdateStatusText.Text = Localization.UiUpdateAvailable(info.Latest);
            OpenReleaseButton.Visibility = Visibility.Visible;
        }
        else
        {
            UpdateStatusText.Text = Localization.UiUpToDate;
            OpenReleaseButton.Visibility = Visibility.Collapsed;
        }
    }

    private void OnCheckNow(object sender, RoutedEventArgs e)
    {
        UpdateStatusText.Text = Localization.UiChecking;
        _ = _updateService.CheckAsync(); // result arrives via CheckCompleted
    }

    private void OnOpenRelease(object sender, RoutedEventArgs e)
    {
        if (_updateService.LastResult?.Info is { } info)
        {
            _updateService.OpenReleasePage(info.ReleaseUrl);
        }
    }

    private void OnLanguageRadioChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressLanguageEvents || !IsLoaded)
        {
            return;
        }

        var language = ReferenceEquals(sender, LanguageRussian) ? AppLanguage.Russian : AppLanguage.English;
        _settings.Language = Localization.ToCode(language);
        _settings.Save();

        Localization.Set(language); // this window re-labels itself…
        ApplyLanguage();
        _languageChanged();         // …and App relabels the tray + forces an overlay refresh
        AppLog.Info($"язык интерфейса: {_settings.Language}");
    }

    /// <summary>Relabels every control of this window from the current Localization language.</summary>
    private void ApplyLanguage()
    {
        LanguageLabel.Text = Localization.UiLanguage;
        HsPathLabel.Text = Localization.UiHsPath;
        ServerLabel.Text = Localization.UiServer;
        ModeLabel.Text = Localization.UiMode;
        ConnectionLabel.Text = Localization.UiConnection;

        HotkeyLabel.Text = Localization.UiHotkey;
        ApplyHotkeyButton.Content = Localization.UiApply;
        HotkeyError.Text = Localization.UiHotkeyTaken;

        OverlayToggle.Content = Localization.UiOverlayToggle;
        FallbackToggle.Content = Localization.UiFallbackToggle;
        FallbackHint.Text = Localization.UiFallbackHint;
        AutoStartToggle.Content = Localization.UiAutoStart;
        HsDirectoryLabel.Text = Localization.UiHsDirectory;
        BrowseButton.Content = Localization.UiBrowse;
        ResetDirButton.Content = Localization.UiReset;

        ResetOverlayPosButton.Content = Localization.UiResetOverlayPosition;
        OpenAppLogsButton.Content = Localization.UiOpenAppLogs;
        EventLogLabel.Text = Localization.UiEventLog;

        VersionLabel.Text = Localization.UiVersion;
        CheckNowButton.Content = Localization.UiCheckNow;
        OpenReleaseButton.Content = Localization.UiOpenRelease;
    }

    private void OnJournalLine(string line)
    {
        lock (_pendingJournalLines)
        {
            _pendingJournalLines.Enqueue(line);
            if (_pendingJournalLines.Count > 400)
            {
                _ = _pendingJournalLines.Dequeue();
            }
        }
    }

    private void FlushJournal()
    {
        lock (_pendingJournalLines)
        {
            if (_pendingJournalLines.Count == 0)
            {
                return;
            }

            var appended = new List<string>(_pendingJournalLines.Count);
            while (_pendingJournalLines.TryDequeue(out var line))
            {
                appended.Add(line);
            }

            EventLogBox.AppendText(string.Join(Environment.NewLine, appended) + Environment.NewLine);
        }

        // Keep the tail visible.
        EventLogBox.ScrollToEnd();

        // Cap the box so hours of uptime do not grow it unbounded.
        const int maxChars = 64_000;
        if (EventLogBox.Text.Length > maxChars)
        {
            EventLogBox.Text = EventLogBox.Text[^maxChars..];
        }
    }

    /// <summary>Called by App (already on the UI thread) with every controller snapshot.</summary>
    public void UpdateSnapshot(ControllerSnapshot snapshot)
    {
        if (!IsLoaded)
        {
            return;
        }

        HsPathText.Text = snapshot.InstallDirectory ?? Localization.UiHsNotFound;
        ServerText.Text = snapshot.Endpoint is { } endpoint ? endpoint.ToString() : "—";
        ModeText.Text = snapshot.SceneMode;
        ConnectionText.Text = $"{snapshot.EstablishedConnections} ESTAB";

        if (snapshot.HasLastError)
        {
            StatusDot.Fill = (SolidColorBrush)FindResource("Brush.Danger");
            StatusDot.ToolTip = Localization.UiDotError;
        }
        else if (snapshot.Endpoint is not null && snapshot.IsReconnectAvailable)
        {
            StatusDot.Fill = (SolidColorBrush)FindResource("Brush.Success");
            StatusDot.ToolTip = Localization.UiDotReady;
        }
        else if (snapshot.Endpoint is not null)
        {
            StatusDot.Fill = (SolidColorBrush)FindResource("Brush.Accent");
            StatusDot.ToolTip = Localization.UiDotEndpoint;
        }
        else
        {
            StatusDot.Fill = (SolidColorBrush)FindResource("Brush.Muted");
            StatusDot.ToolTip = Localization.UiDotIdle;
        }
    }

    private void OnApplyHotkey(object sender, RoutedEventArgs e)
    {
        var candidate = HotkeyBox.Text.Trim();
        if (!_hotkey.Register(candidate))
        {
            HotkeyError.Visibility = Visibility.Visible;
            return;
        }

        HotkeyError.Visibility = Visibility.Collapsed;
        _settings.Hotkey = _hotkey.CurrentHotkey;
        _settings.Save();
        AppLog.Info($"горячая клавиша обновлена: {_settings.Hotkey}");
    }

    private void OnOverlayToggleChanged(object sender, RoutedEventArgs e)
    {
        _settings.OverlayEnabled = OverlayToggle.IsChecked == true;
        _settings.Save();
        _controller.PollNow();
    }

    private void OnFallbackToggleChanged(object sender, RoutedEventArgs e)
    {
        _settings.FallbackKill = FallbackToggle.IsChecked == true;
        _settings.Save();
        _controller.PollNow();
    }

    private void OnAutoStartToggleChanged(object sender, RoutedEventArgs e)
    {
        _settings.AutoStart = AutoStartToggle.IsChecked == true;
        _settings.Save();
        App.SetAutoStart(_settings.AutoStart);
    }

    private void OnBrowseHsDirectory(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = Localization.UiPickFolder,
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };

        var current = HsDirectoryBox.Text.Trim();
        if (current.Length > 0 && Directory.Exists(current))
        {
            dialog.SelectedPath = current;
        }

        if (dialog.ShowDialog(Win32WindowOwner) != System.Windows.Forms.DialogResult.OK)
        {
            return;
        }

        var chosen = dialog.SelectedPath;
        if (!HearthstoneLocator.IsValidInstallDirectory(chosen))
        {
            MessageBox.Show(this, Localization.UiInvalidFolder,
                "HSReconnector", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _settings.HsDirectory = chosen;
        _settings.Save();
        HsDirectoryBox.Text = chosen;
        _hsDirectoryChanged();
    }

    private void OnResetHsDirectory(object sender, RoutedEventArgs e)
    {
        _settings.HsDirectory = null;
        _settings.Save();
        HsDirectoryBox.Text = string.Empty;
        _hsDirectoryChanged();
    }

    private void OnResetOverlayPosition(object sender, RoutedEventArgs e)
    {
        _settings.OverlayX = null;
        _settings.OverlayY = null;
        _settings.Save();
        AppLog.Info("позиция оверлея сброшена — при следующем появлении кнопка встанет по умолчанию");
    }

    private void OnOpenAppLogs(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = AppLog.LogDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AppLog.Error("не удалось открыть папку логов", ex);
        }
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose)
        {
            if (_journalSubscribed)
            {
                AppLog.LineAppended -= OnJournalLine;
                _journalSubscribed = false;
            }

            _updateService.CheckCompleted -= OnUpdateCheckCompleted;
            _journalFlushingTimer.Stop();
            return;
        }

        // Hide to tray instead of closing; the app exits via the tray menu.
        e.Cancel = true;
        Hide();
    }

    /// <summary>Real close (only used during app shutdown).</summary>
    public void CloseForReal()
    {
        _allowClose = true;
        Close();
    }

    /// <summary>Adapts this WPF window's HWND for WinForms dialogs that need an owner.</summary>
    private System.Windows.Forms.IWin32Window Win32WindowOwner =>
        new WindowHandleAdapter(new System.Windows.Interop.WindowInteropHelper(this).Handle);

    private sealed record WindowHandleAdapter(IntPtr Handle) : System.Windows.Forms.IWin32Window;
}
