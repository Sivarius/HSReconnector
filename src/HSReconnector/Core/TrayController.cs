using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using HSReconnector.Native;

namespace HSReconnector.Core;

/// <summary>
/// Tray icon (WinForms NotifyIcon): programmatic dark icon with a "↻" glyph, RU context
/// menu, status tooltip and balloon messages. Created on and driven from the UI thread.
/// </summary>
public sealed class TrayController : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _reconnectItem;
    private readonly ToolStripMenuItem _settingsItem;
    private readonly ToolStripMenuItem _openLogItem;
    private readonly ToolStripMenuItem _exitItem;
    private readonly Icon _waitingIcon;
    private readonly Icon _readyIcon;
    private readonly Icon _disconnectedIcon;
    private readonly Icon _errorIcon;
    private string? _pendingUpdateUrl;
    private bool _disposed;

    /// <summary>Tray menu: "Реконнект сейчас".</summary>
    public event Action? ReconnectRequested;

    /// <summary>Tray menu: "Настройки" / double-click.</summary>
    public event Action? ShowSettingsRequested;

    /// <summary>Tray menu: "Открыть лог игры".</summary>
    public event Action? OpenGameLogRequested;

    /// <summary>Tray menu: "Выход".</summary>
    public event Action? ExitRequested;

    public TrayController()
    {
        _waitingIcon = CreateStateIcon(Color.FromArgb(0x8B, 0x91, 0x99));
        _readyIcon = CreateStateIcon(Color.FromArgb(0x3F, 0xB6, 0x8B));
        _disconnectedIcon = CreateStateIcon(Color.FromArgb(0x6E, 0x8B, 0xFF));
        _errorIcon = CreateStateIcon(Color.FromArgb(0xE5, 0x48, 0x4D));

        var menu = new ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            ShowImageMargin = false,
            BackColor = Color.FromArgb(0xFF, 0x16, 0x19, 0x1F),
            ForeColor = Color.FromArgb(0xFF, 0xE6, 0xE8, 0xEB)
        };

        _reconnectItem = new ToolStripMenuItem(Localization.TrayReconnectNow) { Enabled = false };
        _reconnectItem.Click += (_, _) => ReconnectRequested?.Invoke();

        _settingsItem = new ToolStripMenuItem(Localization.TraySettings);
        _settingsItem.Click += (_, _) => ShowSettingsRequested?.Invoke();

        _openLogItem = new ToolStripMenuItem(Localization.TrayOpenGameLog);
        _openLogItem.Click += (_, _) => OpenGameLogRequested?.Invoke();

        _exitItem = new ToolStripMenuItem(Localization.TrayExit);
        _exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(_reconnectItem);
        menu.Items.Add(_settingsItem);
        menu.Items.Add(_openLogItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _waitingIcon,
            Text = Localization.TrayTooltipWaiting,
            ContextMenuStrip = menu,
            Visible = true
        };
        _notifyIcon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ShowSettingsRequested?.Invoke();
            }
        };

        // "A new version is available" balloon: click opens the release page.
        _notifyIcon.BalloonTipClicked += (_, _) =>
        {
            if (_pendingUpdateUrl is { } url)
            {
                _pendingUpdateUrl = null;
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = url,
                        UseShellExecute = true
                    });
                }
                catch (Exception ex)
                {
                    AppLog.Error($"не удалось открыть '{url}'", ex);
                }
            }
        };
    }

    /// <summary>Live language switch: relabels the context menu (tooltip refreshes on the next poll).</summary>
    public void ApplyLanguage()
    {
        if (_disposed)
        {
            return;
        }

        _reconnectItem.Text = Localization.TrayReconnectNow;
        _settingsItem.Text = Localization.TraySettings;
        _openLogItem.Text = Localization.TrayOpenGameLog;
        _exitItem.Text = Localization.TrayExit;
    }

    /// <summary>2 s poll: tooltip, menu availability and status icon follow the controller snapshot.</summary>
    public void UpdateSnapshot(ControllerSnapshot snapshot)
    {
        if (_disposed || snapshot is null)
        {
            return;
        }

        _reconnectItem.Enabled = snapshot.IsReconnectAvailable;
        _openLogItem.Enabled = snapshot.InstallDirectory is not null;

        string tooltip;
        Icon icon;
        if (snapshot.HasLastError)
        {
            icon = _errorIcon;
            tooltip = Localization.TrayTooltipWaiting;
        }
        else if (snapshot.Status == ReconnectStatus.Disconnected)
        {
            icon = _disconnectedIcon;
            tooltip = Localization.TrayTooltipReconnecting;
        }
        else if (snapshot.Endpoint is { } endpoint)
        {
            icon = _readyIcon;
            tooltip = Localization.TrayTooltipServer($"{endpoint.Address}:{endpoint.Port}");
        }
        else
        {
            icon = _waitingIcon;
            tooltip = Localization.TrayTooltipWaiting;
        }

        if (!ReferenceEquals(_notifyIcon.Icon, icon))
        {
            _notifyIcon.Icon = icon;
        }

        // NotifyIcon.Text is limited to 63 characters.
        _notifyIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
    }

    /// <summary>Shows a tray balloon (RU message from the controller).</summary>
    public void ShowBalloon(string title, string message)
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.ShowBalloonTip(3000, title, message, ToolTipIcon.Warning);
    }

    /// <summary>"New version available" balloon; clicking it opens the release page.</summary>
    public void ShowUpdateAvailable(Version latestVersion, string releaseUrl)
    {
        if (_disposed)
        {
            return;
        }

        _pendingUpdateUrl = releaseUrl;
        _notifyIcon.ShowBalloonTip(6000,
            Localization.BalloonUpdateTitle,
            $"{Localization.UiUpdateAvailable(latestVersion)} {Localization.BalloonUpdateBody}",
            ToolTipIcon.Info);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
        _waitingIcon.Dispose();
        _readyIcon.Dispose();
        _disconnectedIcon.Dispose();
        _errorIcon.Dispose();
    }

    /// <summary>32x32 dark rounded square, white "↻" glyph, status-colored dot. No .ico file needed.</summary>
    private static Icon CreateStateIcon(Color badgeColor)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;

            using var path = new GraphicsPath();
            const float radius = 8;
            var rect = new RectangleF(1, 1, 30, 30);
            path.AddArc(rect.X, rect.Y, radius, radius, 180, 90);
            path.AddArc(rect.Right - radius, rect.Y, radius, radius, 270, 90);
            path.AddArc(rect.Right - radius, rect.Bottom - radius, radius, radius, 0, 90);
            path.AddArc(rect.X, rect.Bottom - radius, radius, radius, 90, 90);
            path.CloseFigure();

            using (var borderPen = new Pen(Color.FromArgb(0xFF, 0x23, 0x27, 0x2F), 1.5f))
            {
                graphics.DrawPath(borderPen, path);
            }

            using (var fillBrush = new SolidBrush(Color.FromArgb(0xFF, 0x16, 0x19, 0x1F)))
            {
                graphics.FillPath(fillBrush, path);
            }

            using (var textBrush = new SolidBrush(Color.FromArgb(0xFF, 0xE6, 0xE8, 0xEB)))
            using (var font = new Font("Segoe UI", 15f, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                var glyphSize = graphics.MeasureString("↻", font);
                graphics.DrawString("↻", font, textBrush, (32 - glyphSize.Width) / 2f, (32 - glyphSize.Height) / 2f);
            }

            using (var outlineBrush = new SolidBrush(Color.FromArgb(0xFF, 0x0F, 0x11, 0x15)))
            {
                graphics.FillEllipse(outlineBrush, 32 - 12, 32 - 12, 11, 11);
            }

            using (var dotBrush = new SolidBrush(badgeColor))
            {
                graphics.FillEllipse(dotBrush, 32 - 11, 32 - 11, 9, 9);
            }
        }

        var handle = bitmap.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(handle).Clone();
        }
        finally
        {
            _ = Win32.DestroyIcon(handle);
        }
    }

    /// <summary>Dark context menu, matching the app palette.</summary>
    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable())
        {
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled
                ? Color.FromArgb(0xFF, 0xE6, 0xE8, 0xEB)
                : Color.FromArgb(0xFF, 0x8B, 0x91, 0x99);
            base.OnRenderItemText(e);
        }
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Color.FromArgb(0xFF, 0x16, 0x19, 0x1F);
        public override Color MenuBorder => Color.FromArgb(0xFF, 0x23, 0x27, 0x2F);
        public override Color MenuItemBorder => Color.FromArgb(0xFF, 0x6E, 0x8B, 0xFF);
        public override Color MenuItemSelected => Color.FromArgb(0xFF, 0x23, 0x27, 0x2F);
        public override Color SeparatorDark => Color.FromArgb(0xFF, 0x23, 0x27, 0x2F);
        public override Color SeparatorLight => Color.FromArgb(0xFF, 0x23, 0x27, 0x2F);
    }
}
