using Tahti.Core.Settings;

namespace Tahti.Storage.Tests;

/// <summary>ショートカットの保存を、実際の一時ファイルで確かめる。</summary>
public sealed class ShortcutSettingsStoreTests : IDisposable
{
    private readonly TempDatabase temp = new();
    private string SettingsPath => Path.Combine(Path.GetDirectoryName(temp.FilePath)!, "settings.json");

    /// <summary>テストに使った一時フォルダーを消す。</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>初回起動では、設定がないことを返す。</summary>
    [Fact]
    public void ファイルがなければnullを返す()
    {
        Assert.Null(new ShortcutSettingsStore(SettingsPath).Load());
    }

    /// <summary>保存先の作成と上書きができ、再起動後にも同じキーを読み込める。</summary>
    [Fact]
    public void 新しいフォルダーにも保存でき_上書きした設定を再読込できる()
    {
        string path = Path.Combine(Path.GetDirectoryName(temp.FilePath)!, "nested", "settings.json");
        var store = new ShortcutSettingsStore(path);
        var changed = new ShortcutGesture(ShortcutModifiers.Alt | ShortcutModifiers.Shift, 0x71);
        store.Save(ShortcutGesture.Default);

        store.Save(changed);

        Assert.Equal(changed, new ShortcutSettingsStore(path).Load());
        Assert.False(File.Exists(path + ".tmp"));
    }

    /// <summary>壊れたファイルや使えない設定を、起動の失敗にしない。</summary>
    [Theory]
    [InlineData("")]
    [InlineData("JSONではない")]
    [InlineData("{\"modifiers\":")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"modifiers\":6}")]
    [InlineData("{\"modifiers\":0,\"virtualKey\":84}")]
    [InlineData("{\"modifiers\":10,\"virtualKey\":84}")]
    [InlineData("{\"modifiers\":6,\"virtualKey\":123}")]
    [InlineData("{\"modifiers\":\"Ctrl\",\"virtualKey\":84}")]
    public void 読み込んだ値が使えなければnullを返す(string content)
    {
        File.WriteAllText(SettingsPath, content);

        Assert.Null(new ShortcutSettingsStore(SettingsPath).Load());
    }

    /// <summary>ファイルを読めなくても、既定の設定で起動できるようにする。</summary>
    [Fact]
    public void 読めないファイルはnullを返す()
    {
        var store = new ShortcutSettingsStore(SettingsPath);
        store.Save(ShortcutGesture.Default);
        using var locked = new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.Null(store.Load());
    }

    /// <summary>置き換えが失敗しても、前回の設定を壊さず、作った一時ファイルを片付ける。</summary>
    [Fact]
    public void 置き換え失敗時は前回の設定を残し_一時ファイルを消す()
    {
        var store = new ShortcutSettingsStore(SettingsPath);
        store.Save(ShortcutGesture.Default);
        using var locked = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read);

        Exception? error = Record.Exception(() => store.Save(new ShortcutGesture(ShortcutModifiers.Control, 0x41)));
        Assert.True(error is IOException or UnauthorizedAccessException);

        Assert.Equal(ShortcutGesture.Default, store.Load());
        Assert.False(File.Exists(SettingsPath + ".tmp"));
    }

    /// <summary>不正な組み合わせを保存する前に拒否し、前回の設定を残す。</summary>
    [Fact]
    public void 不正なキーは保存せず_前回の設定を残す()
    {
        var store = new ShortcutSettingsStore(SettingsPath);
        store.Save(ShortcutGesture.Default);

        Assert.Throws<ArgumentException>(() => store.Save(new ShortcutGesture(ShortcutModifiers.None, 0x54)));

        Assert.Equal(ShortcutGesture.Default, store.Load());
        Assert.False(File.Exists(SettingsPath + ".tmp"));
    }
}
