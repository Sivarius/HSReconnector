using System.Windows.Interop;
using HSReconnector.Native;

namespace HSReconnector.Core;

/// <summary>
/// Registers one global hotkey (default <c>Ctrl+Alt+R</c>) on a message-only window and
/// raises <see cref="Pressed"/> on the UI thread when WM_HOTKEY arrives. Hotkey strings
/// look like <c>Ctrl+Alt+R</c> (modifiers: Ctrl/Alt/Shift/Win; key: A-Z, 0-9, F1-F24).
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private const int HotkeyId = 1;

    private readonly HwndSource _messageWindow;
    private bool _registered;
    private uint _currentModifiers;
    private uint _currentVirtualKey;
    private string _currentHotkey = string.Empty;

    /// <summary>Raised on the UI thread when the registered combination is pressed.</summary>
    public event Action? Pressed;

    public HotkeyManager()
    {
        _messageWindow = new HwndSource(new HwndSourceParameters("HSReconnectorHotkey")
        {
            ParentWindow = Win32.HWND_MESSAGE // message-only window
        });
        _messageWindow.AddHook(HandleMessage);
    }

    public string CurrentHotkey => _currentHotkey;

    /// <summary>
    /// Parses and registers a hotkey string. Re-registers atomically when the combination
    /// changed. Returns false (and keeps the old registration) when the parse fails or
    /// RegisterHotKey reports the combination as taken.
    /// </summary>
    public bool Register(string? hotkeyString)
    {
        if (!TryParseHotkey(hotkeyString, out var modifiers, out var virtualKey))
        {
            AppLog.Warn($"не удалось разобрать горячую клавишу: '{hotkeyString}'");
            return false;
        }

        if (_registered && modifiers == _currentModifiers && virtualKey == _currentVirtualKey)
        {
            return true;
        }

        var previousModifiers = _currentModifiers;
        var previousVirtualKey = _currentVirtualKey;
        var hadPrevious = _registered;

        Unregister();

        var ok = Win32.RegisterHotKey(_messageWindow.Handle, HotkeyId, modifiers | Win32.MOD_NOREPEAT, virtualKey);
        if (ok)
        {
            _registered = true;
            _currentModifiers = modifiers;
            _currentVirtualKey = virtualKey;
            _currentHotkey = hotkeyString!.Trim();
            AppLog.Info($"горячая клавиша зарегистрирована: {_currentHotkey}");
            return true;
        }

        AppLog.Warn($"RegisterHotKey не сработал для '{hotkeyString}' — комбинация занята");
        if (hadPrevious)
        {
            // Best effort: restore the previous registration so the app keeps working.
            if (Win32.RegisterHotKey(_messageWindow.Handle, HotkeyId, previousModifiers | Win32.MOD_NOREPEAT, previousVirtualKey))
            {
                _registered = true;
                _currentModifiers = previousModifiers;
                _currentVirtualKey = previousVirtualKey;
            }
        }

        return false;
    }

    public void Unregister()
    {
        if (!_registered)
        {
            return;
        }

        _ = Win32.UnregisterHotKey(_messageWindow.Handle, HotkeyId);
        _registered = false;
        _currentModifiers = 0;
        _currentVirtualKey = 0;
        _currentHotkey = string.Empty;
    }

    /// <summary>
    /// Parses strings like <c>Ctrl+Alt+R</c>. At least one modifier is required — a bare key
    /// would swallow normal typing. Key part: A-Z, 0-9, F1-F24.
    /// </summary>
    public static bool TryParseHotkey(string? hotkeyString, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;

        if (string.IsNullOrWhiteSpace(hotkeyString))
        {
            return false;
        }

        var parts = hotkeyString.Split('+');
        var sawModifier = false;
        var sawKey = false;

        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i].Trim();
            if (part.Length == 0)
            {
                return false;
            }

            switch (part.ToUpperInvariant())
            {
                case "CTRL" or "CONTROL":
                    modifiers |= Win32.MOD_CONTROL;
                    sawModifier = true;
                    continue;
                case "ALT":
                    modifiers |= Win32.MOD_ALT;
                    sawModifier = true;
                    continue;
                case "SHIFT":
                    modifiers |= Win32.MOD_SHIFT;
                    sawModifier = true;
                    continue;
                case "WIN" or "WINDOWS":
                    modifiers |= Win32.MOD_WIN;
                    sawModifier = true;
                    continue;
            }

            // Must be the key part and the last one.
            if (sawKey || i != parts.Length - 1)
            {
                return false;
            }

            if (!TryParseKey(part, out virtualKey))
            {
                return false;
            }

            sawKey = true;
        }

        return sawModifier && sawKey;
    }

    private static bool TryParseKey(string part, out uint virtualKey)
    {
        virtualKey = 0;

        if (part.Length == 1)
        {
            var c = char.ToUpperInvariant(part[0]);
            if (c is >= 'A' and <= 'Z')
            {
                virtualKey = 0x41 + (uint)(c - 'A');
                return true;
            }

            if (c is >= '0' and <= '9')
            {
                virtualKey = 0x30 + (uint)(c - '0');
                return true;
            }

            return false;
        }

        if (part.Length is >= 2 and <= 3
            && (part[0] == 'F' || part[0] == 'f')
            && int.TryParse(part[1..], out var functionKey)
            && functionKey is >= 1 and <= 24)
        {
            virtualKey = 0x70 + (uint)(functionKey - 1); // VK_F1 = 0x70
            return true;
        }

        return false;
    }

    private IntPtr HandleMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmHotkey = Win32.WM_HOTKEY;
        if (_registered && message == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke();
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _messageWindow.Dispose();
    }
}
