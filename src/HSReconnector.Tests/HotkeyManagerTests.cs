using HSReconnector.Core;
using HSReconnector.Native;

namespace HSReconnector.Tests;

public class HotkeyManagerTests
{
    [Theory]
    [InlineData("Ctrl+Alt+R", Win32.MOD_CONTROL | Win32.MOD_ALT, 0x52)]
    [InlineData("ctrl+alt+r", Win32.MOD_CONTROL | Win32.MOD_ALT, 0x52)]
    [InlineData("Ctrl+Shift+F10", Win32.MOD_CONTROL | Win32.MOD_SHIFT, 0x79)]
    [InlineData("Alt+9", Win32.MOD_ALT, 0x39)]
    [InlineData("Win+B", Win32.MOD_WIN, 0x42)]
    public void TryParseHotkey_ValidCombinations(string candidate, uint expectedModifiers, uint expectedKey)
    {
        Assert.True(HotkeyManager.TryParseHotkey(candidate, out var modifiers, out var vk));
        Assert.Equal(expectedModifiers, modifiers);
        Assert.Equal(expectedKey, vk);
    }

    [Theory]
    [InlineData("R")]                       // no modifier
    [InlineData("Ctrl")]                    // no key
    [InlineData("Ctrl+Alt+")]               // empty key
    [InlineData("Ctrl+R+Alt")]              // key not last
    [InlineData("Ctrl+Alt+F25")]            // F-key out of range
    [InlineData("Ctrl+Alt+Home")]           // unsupported key name
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Ctrl+Ctrl")]
    public void TryParseHotkey_InvalidCombinations(string? candidate)
    {
        Assert.False(HotkeyManager.TryParseHotkey(candidate, out _, out _));
    }
}
