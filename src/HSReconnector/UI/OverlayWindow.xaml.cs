using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using HSReconnector.Core;
using HSReconnector.Native;

namespace HSReconnector.UI;

/// <summary>
/// The in-game reconnect button: borderless, transparent, topmost and non-activating
/// (WS_EX_NOACTIVATE) so clicking it never steals focus from the game. Left-click triggers
/// the reconnect; left-drag moves the button (manual mouse capture, never DragMove) and
/// persists the position into settings.
/// </summary>
public partial class OverlayWindow : Window
{
    private const string ReadyText = "⟳ РЕКОННЕКТ";
    private const string DisconnectedText = "ОТКЛЮЧЕНО…";

    private static readonly Brush PanelBrush = Frozen("#16191F");
    private static readonly Brush BorderBrushNormal = Frozen("#23272F");
    private static readonly Brush BorderBrushHover = Frozen("#6E8BFF");
    private static readonly Brush BorderBrushDisconnected = Frozen("#E5484D");
    private static readonly Brush TextBrush = Frozen("#E6E8EB");

    private readonly AppSettings _settings;

    private bool _isHovered;
    private bool _isDragging;
    private bool _isDisconnected;
    private bool _mouseDown;
    private Point _dragStartCursor;
    private double _dragOriginLeft;
    private double _dragOriginTop;

    /// <summary>Raised on click (not drag).</summary>
    public event Action? ReconnectRequested;

    public OverlayWindow(AppSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;

        // Force HWND creation now (still hidden): the DPI transform from
        // PresentationSource must exist before ApplyPositionFromSettings computes
        // the default spot — otherwise scaled displays (125-150%) get raw physical
        // pixels and the button lands off-target/off-screen.
        _ = new WindowInteropHelper(this).EnsureHandle();
    }

    private static Brush Frozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var exStyle = Win32.GetWindowLong(hwnd, Win32.GWL_EXSTYLE);
        _ = Win32.SetWindowLong(hwnd, Win32.GWL_EXSTYLE,
            exStyle | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_TOPMOST);
        _ = Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0,
            Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
    }

    /// <summary>
    /// 2 s poll. Visibility per spec: OverlayEnabled AND endpoint known AND (GAMEPLAY or live
    /// ESTAB &gt; 0); during the 20 s disconnect window the button stays visible, locked,
    /// showing "ОТКЛЮЧЕНО…" with a danger border. Hidden otherwise (game closed included).
    /// </summary>
    public void UpdateSnapshot(ControllerSnapshot snapshot)
    {
        _isDisconnected = snapshot.Status == ReconnectStatus.Disconnected;

        var visible = _settings.OverlayEnabled
            && (_isDisconnected
                || (snapshot.Endpoint is not null && snapshot.IsReconnectAvailable));

        if (visible)
        {
            ApplyVisuals(_isDisconnected);
            if (!IsVisible)
            {
                ApplyPositionFromSettings();
                Show();
                AppLog.Info($"оверлей показан: {Left:0.#},{Top:0.#} (сервер={snapshot.Endpoint}, " +
                            $"est={snapshot.EstablishedConnections}, режим={snapshot.SceneMode})");
            }

            ReassertTopmost();
        }
        else if (IsVisible)
        {
            Hide();
            AppLog.Info($"оверлей скрыт (сервер={snapshot.Endpoint?.ToString() ?? "—"}, " +
                        $"est={snapshot.EstablishedConnections}, режим={snapshot.SceneMode})");
        }
    }

    /// <summary>
    /// Borderless-topmost games re-assert their own topmost on focus/resize and can
    /// cover us; re-assert ours on every 2 s poll (idempotent, no activation).
    /// </summary>
    private void ReassertTopmost()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            _ = Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0,
                Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
        }
    }

    private void ApplyVisuals(bool disconnected)
    {
        OverlayText.Text = disconnected ? DisconnectedText : ReadyText;
        RootBorder.Background = PanelBrush;
        RootBorder.BorderBrush = disconnected
            ? BorderBrushDisconnected
            : _isHovered ? BorderBrushHover : BorderBrushNormal;
        RootBorder.Cursor = disconnected ? Cursors.Arrow : Cursors.Hand;
        RootBorder.IsHitTestVisible = !disconnected;
    }

    /// <summary>Persisted position wins; otherwise the default spot next to the Hearthstone window.</summary>
    public void ApplyPositionFromSettings()
    {
        if (_settings.OverlayX is { } x && _settings.OverlayY is { } y)
        {
            Left = x;
            Top = y;
        }
        else
        {
            var (left, top) = ComputeDefaultPosition();
            Left = left;
            Top = top;
        }

        ClampToScreen();
    }

    /// <summary>Keeps the button on a visible monitor (settings could be stale after unplugging one).</summary>
    private void ClampToScreen()
    {
        const double margin = 4;
        var minX = SystemParameters.VirtualScreenLeft + margin;
        var minY = SystemParameters.VirtualScreenTop + margin;
        var maxX = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width - margin;
        var maxY = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height - margin;

        if (Left < minX)
        {
            Left = minX;
        }
        else if (Left > maxX)
        {
            Left = Math.Max(minX, maxX);
        }

        if (Top < minY)
        {
            Top = minY;
        }
        else if (Top > maxY)
        {
            Top = Math.Max(minY, maxY);
        }
    }

    /// <summary>
    /// Hearthstone window rect (class UnityWndClass, physical px) converted to DIPs; fallback:
    /// primary work area. Default: bottom-LEFT of the game window — the spot the user marked
    /// on the screenshot (square at ~15% width, ~75% height, over the left play-history panel).
    /// Button center lands at ~(200+84, bottom-290+20) = (284, 810) on a 1920x1080 window.
    /// </summary>
    private (double Left, double Top) ComputeDefaultPosition()
    {
        const double leftMarginDip = 200;
        const double bottomGapDip = 290; // button height (40) + ~250 gap above the window bottom

        var hwnd = Win32.FindWindow(Win32.HearthstoneWindowClassName, null);
        if (hwnd != IntPtr.Zero && Win32.GetWindowRect(hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
        {
            var source = PresentationSource.FromVisual(this);
            var fromDevice = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var leftDip = rect.Left * fromDevice.M11;
            var bottomDip = rect.Bottom * fromDevice.M22;
            return (leftDip + leftMarginDip, bottomDip - bottomGapDip);
        }

        var workArea = SystemParameters.WorkArea;
        return (workArea.Left + leftMarginDip, workArea.Bottom - bottomGapDip);
    }

    private void OnRootMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isDisconnected)
        {
            return;
        }

        _mouseDown = true;
        _isDragging = false;
        // Anchor on the GLOBAL cursor position: window-relative coordinates move with
        // the window itself, which turns the drag into a feedback loop (jerky, half-speed).
        _dragStartCursor = GetCursorDip();
        _dragOriginLeft = Left;
        _dragOriginTop = Top;
        RootBorder.CaptureMouse();
        e.Handled = true;
    }

    private void OnRootMouseMove(object sender, MouseEventArgs e)
    {
        if (!_mouseDown || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var cursor = GetCursorDip();
        var dx = cursor.X - _dragStartCursor.X;
        var dy = cursor.Y - _dragStartCursor.Y;

        if (!_isDragging
            && Math.Abs(dx) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(dy) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _isDragging = true;
        Left = _dragOriginLeft + dx;
        Top = _dragOriginTop + dy;
        e.Handled = true;
    }

    private void OnRootMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_mouseDown)
        {
            return;
        }

        _mouseDown = false;
        // Capture the flag BEFORE releasing: ReleaseMouseCapture synchronously raises
        // LostMouseCapture, whose handler resets _isDragging — reading it after would
        // treat every drag as a click.
        var wasDragging = _isDragging;
        if (RootBorder.IsMouseCaptured)
        {
            RootBorder.ReleaseMouseCapture();
        }

        e.Handled = true;

        if (wasDragging)
        {
            // Drag end: persist the new position.
            _settings.OverlayX = Left;
            _settings.OverlayY = Top;
            _settings.Save();
            AppLog.Info($"позиция оверлея сохранена: {Left:0.#}, {Top:0.#}");
            return;
        }

        if (!_isDisconnected)
        {
            ReconnectRequested?.Invoke();
        }
    }

    /// <summary>Global cursor position converted to DIPs via this window's DPI transform.</summary>
    private Point GetCursorDip()
    {
        if (!Win32.GetCursorPos(out var pt))
        {
            return new Point(Left, Top);
        }

        var fromDevice = (PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice)
            ?? Matrix.Identity;
        return new Point(pt.X * fromDevice.M11, pt.Y * fromDevice.M22);
    }

    private void OnRootLostMouseCapture(object sender, MouseEventArgs e)
    {
        _mouseDown = false;
        _isDragging = false;
    }

    private void OnRootMouseEnter(object sender, MouseEventArgs e)
    {
        _isHovered = true;
        if (!_isDisconnected)
        {
            RootBorder.BorderBrush = BorderBrushHover;
        }
    }

    private void OnRootMouseLeave(object sender, MouseEventArgs e)
    {
        _isHovered = false;
        if (!_isDisconnected)
        {
            RootBorder.BorderBrush = BorderBrushNormal;
        }
    }
}
