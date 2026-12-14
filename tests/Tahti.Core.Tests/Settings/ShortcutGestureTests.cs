using Tahti.Core.Settings;

namespace Tahti.Core.Tests.Settings;

/// <summary>小窓を呼び出すキーの範囲と表示を、画面なしで確かめる。</summary>
public sealed class ShortcutGestureTests
{
    /// <summary>既定は、要件2.1の Ctrl+Alt+T とする。</summary>
    [Fact]
    public void 既定はCtrlとAltとT()
    {
        Assert.Equal(new ShortcutGesture(ShortcutModifiers.Control | ShortcutModifiers.Alt, 0x54), ShortcutGesture.Default);
        Assert.True(ShortcutGesture.Default.IsValid);
        Assert.Equal("Ctrl+Alt+T", ShortcutGesture.Default.DisplayText);
    }

    /// <summary>Ctrl または Alt を含む数字、英字、F1～F11 を使える。</summary>
    [Theory]
    [InlineData(ShortcutModifiers.Control, 0x30, "Ctrl+0")]
    [InlineData(ShortcutModifiers.Alt, 0x39, "Alt+9")]
    [InlineData(ShortcutModifiers.Control, 0x41, "Ctrl+A")]
    [InlineData(ShortcutModifiers.Alt, 0x5A, "Alt+Z")]
    [InlineData(ShortcutModifiers.Control | ShortcutModifiers.Shift, 0x70, "Ctrl+Shift+F1")]
    [InlineData(ShortcutModifiers.Alt | ShortcutModifiers.Shift, 0x7A, "Alt+Shift+F11")]
    [InlineData(ShortcutModifiers.Control | ShortcutModifiers.Alt | ShortcutModifiers.Shift, 0x54, "Ctrl+Alt+Shift+T")]
    public void 対応する組み合わせを使え_名前を表示できる(ShortcutModifiers modifiers, int key, string display)
    {
        var shortcut = new ShortcutGesture(modifiers, key);

        Assert.True(shortcut.IsValid);
        Assert.Equal(display, shortcut.DisplayText);
    }

    /// <summary>通常の文字入力や OS の予約、未知のキーを奪わない。</summary>
    [Theory]
    [InlineData(ShortcutModifiers.None, 0x54)]
    [InlineData(ShortcutModifiers.Shift, 0x54)]
    [InlineData((ShortcutModifiers)8, 0x54)]
    [InlineData((ShortcutModifiers)10, 0x54)]
    [InlineData((ShortcutModifiers)(-1), 0x54)]
    [InlineData(ShortcutModifiers.Control, 0x7B)]
    [InlineData(ShortcutModifiers.Control, 0x20)]
    [InlineData(ShortcutModifiers.Control, 0x40)]
    [InlineData(ShortcutModifiers.Control, 0x5B)]
    [InlineData(ShortcutModifiers.Control, 0x6F)]
    [InlineData(ShortcutModifiers.Control, 0)]
    [InlineData(ShortcutModifiers.Control, -1)]
    public void 対応しない組み合わせを拒否する(ShortcutModifiers modifiers, int key)
    {
        var shortcut = new ShortcutGesture(modifiers, key);

        Assert.False(shortcut.IsValid);
        Assert.Empty(shortcut.DisplayText);
    }
}
