using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using Tahti.Core.Settings;
using Tahti.Storage;

namespace Tahti.App;

/// <summary>小窓を呼び出すキーを変更する画面。保存に失敗したときも、入力と元のキーを保つ。</summary>
public partial class SettingsWindow : Window
{
    private readonly ShortcutSettingsSession session;
    private Task saveCompletion = Task.CompletedTask;

    /// <summary>現在の設定と登録状態を表示する。</summary>
    /// <param name="session">設定の保存と、キー登録の切り替えの窓口。</param>
    public SettingsWindow(ShortcutSettingsSession session)
    {
        this.session = session;
        InitializeComponent();
        ShortcutKey.ItemsSource = Enumerable.Range(0x41, 26)
            .Concat(Enumerable.Range(0x30, 10))
            .Concat(Enumerable.Range(0x70, 11))
            .Select(key => new KeyChoice(key, key >= 0x70 ? "F" + (key - 0x6F).ToString(CultureInfo.InvariantCulture) : ((char)key).ToString()))
            .ToArray();
        SetFields(session.Current);
        UpdateRegistrationStatus();
    }

    /// <summary>終了のとき、進行中の設定保存があれば、その完了まで待つ。</summary>
    public Task WaitForSaveAsync() => saveCompletion;

    /// <summary>保存の途中で窓を閉じ、結果の確認や再試行ができなくなることを防ぐ。</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel |= session.IsBusy;
        base.OnClosing(e);
    }

    private void SetFields(ShortcutGesture shortcut)
    {
        ControlModifier.IsChecked = shortcut.Modifiers.HasFlag(ShortcutModifiers.Control);
        AltModifier.IsChecked = shortcut.Modifiers.HasFlag(ShortcutModifiers.Alt);
        ShiftModifier.IsChecked = shortcut.Modifiers.HasFlag(ShortcutModifiers.Shift);
        ShortcutKey.SelectedValue = shortcut.VirtualKey;
    }

    private void UpdateRegistrationStatus()
    {
        RegistrationStatus.Text = session.IsRegistered
            ? "使用中: " + session.Current.DisplayText
            : session.Current.DisplayText + " を登録できませんでした。他のアプリで使用中の可能性があります。キーを変えて保存してください。小窓はトレイから開けます。";
    }

    private void OnDefaultClick(object sender, RoutedEventArgs e)
    {
        SetFields(ShortcutGesture.Default);
        SaveStatus.Text = "既定のキーを選びました。「保存」で適用します。";
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        saveCompletion = SaveAsync();
        await saveCompletion;
    }

    private async Task SaveAsync()
    {
        ShortcutModifiers modifiers = ShortcutModifiers.None;
        if (ControlModifier.IsChecked == true)
        {
            modifiers |= ShortcutModifiers.Control;
        }
        if (AltModifier.IsChecked == true)
        {
            modifiers |= ShortcutModifiers.Alt;
        }
        if (ShiftModifier.IsChecked == true)
        {
            modifiers |= ShortcutModifiers.Shift;
        }

        var shortcut = new ShortcutGesture(modifiers, ShortcutKey.SelectedValue is int key ? key : 0);
        if (!shortcut.IsValid)
        {
            SaveStatus.Text = "Ctrl または Alt と、呼び出しに使うキーを選んでください。";
            return;
        }

        SetSaving(true);
        SaveStatus.Text = "保存しています…";
        try
        {
            bool saved = await session.ApplyAsync(shortcut);
            SaveStatus.Text = saved
                ? "保存しました。次回の起動時も、このキーを使います。"
                : "このキーを登録できませんでした。ほかの組み合わせで試してください。設定は変更していません。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 入力欄は戻さない。保存先の状態を直したあとに、同じ内容を再試行できる。
            SaveStatus.Text = "設定を保存できませんでした。保存先の状態を確かめて、もう一度「保存」を押してください。設定は変更していません。";
        }
        finally
        {
            SetSaving(false);
            UpdateRegistrationStatus();
        }
    }

    private void SetSaving(bool saving)
    {
        ShortcutFields.IsEnabled = !saving;
        SaveButton.IsEnabled = !saving;
        DefaultButton.IsEnabled = !saving;
        CloseButton.IsEnabled = !saving;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private sealed record KeyChoice(int VirtualKey, string Text);
}
