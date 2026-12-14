using System.IO;
using System.Windows;
using System.Windows.Threading;
using Tahti.App.Shell;
using Tahti.Core.Tasks;
using Tahti.Storage;

namespace Tahti.App;

/// <summary>
/// アプリケーションの入口。保存先を読み込み、一覧の小窓とタスクトレイのアイコンを出す。
/// </summary>
/// <remarks>
/// <para>
/// 読み込みに失敗したときは、保存先に何も書かずに、理由を画面に出して終了する（上書きしないため）。
/// </para>
/// <para>
/// ×ボタンは小窓を隠すだけで、アプリはタスクトレイに残る（要件2.1）。終了は、トレイのメニューの「終了」から行う。
/// 同じ保存先を使うアプリは、同時に1つしか動かさない。2つ目を起動したときは、動いているほうの小窓を前面に出して、2つ目は終了する。
/// </para>
/// </remarks>
public partial class App : Application, IDisposable
{
    private SingleInstance? singleInstance;
    private TrayIconService? tray;
    private MainWindow? window;
    private ShortcutRegistrar? shortcutRegistrar;
    private ShortcutSettingsSession? shortcutSettings;
    private SettingsWindow? settingsWindow;
    private bool preparingToExit;

    /// <summary>
    /// 起動時の処理。同時起動を確かめ、保存先を読み込み、失敗したら理由を出して終了する。
    /// </summary>
    /// <param name="e">起動の引数。</param>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        string databasePath = DatabasePath.Resolve();

        // すでに動いているアプリがあるときは、その小窓を前面に出す合図を送って、自分は終了する
        singleInstance = SingleInstance.TryAcquire(databasePath);
        if (singleInstance is null)
        {
            Shutdown(0);
            return;
        }

        ListSession session;
        try
        {
            session = new ListSession(databasePath, TimeProvider.System, TimeZoneInfo.Local);
        }
        catch (Exception ex) when (IsStartupFailure(ex))
        {
            // 読み込めないときは、保存先を変更せずに終了する。データを空の一覧で上書きしないため
            MessageBox.Show(
                "保存したデータを読み込めなかったため、起動を中止しました。データは変更していません。\n\n" + ex.Message,
                "Tahti",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var placementStore = new WindowPlacementStore(DatabasePath.PlacementFile(databasePath));
        window = new MainWindow(session, placementStore);
        MainWindow = window;
        window.Show();

        // HWND ができてからキーを登録する。隠しても HWND は残るので、呼び出しを受け続けられる。
        shortcutRegistrar = new ShortcutRegistrar(window, ShowWindow);
        var settingsStore = new ShortcutSettingsStore(DatabasePath.SettingsFile(databasePath));
        shortcutSettings = new ShortcutSettingsSession(settingsStore, shortcutRegistrar);

        // 登録に失敗しても、トレイの「開く」と「設定」は必ず使えるようにする。
        tray = new TrayIconService(ShowWindow, ShowSettings, ExitApplication);

        // 2つ目の起動からの合図は、別のスレッドで届く。小窓の操作は、画面のスレッドへ渡す
        singleInstance.StartListening(() => Dispatcher.BeginInvoke(ShowWindow));

        if (!shortcutSettings.IsRegistered)
        {
            MessageBox.Show(
                window,
                shortcutSettings.Current.DisplayText + " をショートカットとして登録できませんでした。他のアプリで使用中の可能性があります。\n\n小窓はトレイから開けます。キーはトレイの「設定」で変更できます。",
                "Tahti",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    // 呼び出しの入口をそろえる。設定中は、その窓も前面に出し、無効になった所有者だけを見せない。
    private void ShowWindow()
    {
        if (preparingToExit)
        {
            return;
        }
        window?.ShowFromTray();
        settingsWindow?.Activate();
    }

    private void ShowSettings()
    {
        if (preparingToExit || window is null || shortcutSettings is null)
        {
            return;
        }
        ShowWindow();
        if (settingsWindow is not null)
        {
            return;
        }

        // 別窓を開くと小窓がフォーカスを失い、開いていた秘密のメモは先に隠れる。
        settingsWindow = new SettingsWindow(shortcutSettings) { Owner = window };
        try
        {
            settingsWindow.ShowDialog();
        }
        finally
        {
            settingsWindow = null;
        }
    }

    /// <summary>
    /// Windows のサインアウトやシャットダウンのとき。小窓を隠すだけの動作で、終了を妨げないように、終了の準備をする。
    /// </summary>
    /// <param name="e">終了の情報。</param>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        // Windows のサインアウト、シャットダウンは、止められない（OS の操作を妨げない）。失敗しても、そのまま終了する
        if (window is not null)
        {
            preparingToExit = true;
            WaitForSessionEnding(PrepareToExitAsync(canCancel: false));
        }
        base.OnSessionEnding(e);
    }

    /// <summary>
    /// 終了のとき、タスクトレイのアイコンを消し、同時起動の目印を手放す。アイコンを消さないと、終了後もトレイに残ることがある。
    /// </summary>
    /// <param name="e">終了の情報。</param>
    protected override void OnExit(ExitEventArgs e)
    {
        Dispose();
        base.OnExit(e);
    }

    /// <summary>
    /// タスクトレイのアイコンと、同時起動の目印を手放す。何度呼んでもよい。
    /// </summary>
    public void Dispose()
    {
        shortcutSettings?.Dispose();
        shortcutSettings = null;
        shortcutRegistrar?.Dispose();
        shortcutRegistrar = null;
        tray?.Dispose();
        tray = null;
        singleInstance?.Dispose();
        singleInstance = null;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// アプリを終了する（トレイのメニューの「終了」）。小窓の位置を保存してから、閉じる。
    /// </summary>
    private async void ExitApplication()
    {
        if (preparingToExit)
        {
            return;
        }
        preparingToExit = true;

        // 保存に失敗した編集があるときは、終了を止める（入力を保持したまま、利用者が再試行できる。レビュー R-006）
        if (!await PrepareToExitAsync(canCancel: true))
        {
            preparingToExit = false;
            MessageBox.Show(
                "メモを保存できなかったため、終了を取りやめました。編集内容は残っています。保存先の状態を確かめてから、もう一度終了してください。",
                "Tahti",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        Shutdown();
    }

    private async Task<bool> PrepareToExitAsync(bool canCancel)
    {
        // 保存が UI スレッドへ戻って登録を切り替えるまで待ち、途中で登録を破棄しない。
        SettingsWindow? settings = settingsWindow;
        if (settings is not null)
        {
            settings.IsEnabled = false;
            await settings.WaitForSaveAsync();
        }

        bool ready = window is null || await window.PrepareToExitAsync(canCancel);
        if (!ready && settings is not null)
        {
            settings.IsEnabled = true;
        }
        return ready;
    }

    // OS の終了通知は同期 API。UI context へ戻る保存処理を .Wait() で止めると相互待ちになる。
    // この境界だけは Dispatcher を処理しながら待つ。通常のトレイ終了では await を使う。
    private static void WaitForSessionEnding(Task<bool> preparation)
    {
        if (!preparation.IsCompleted)
        {
            var frame = new DispatcherFrame();
            _ = StopFrameWhenCompletedAsync();
            Dispatcher.PushFrame(frame);

            async Task StopFrameWhenCompletedAsync()
            {
                // ここでは完了だけを待つ。例外は下の GetResult から1回だけ伝える。
                await Task.WhenAny(preparation);
                frame.Continue = false;
            }
        }

        preparation.GetAwaiter().GetResult();
    }

    /// <summary>
    /// 起動で読み込めなかった原因が、想定内（保存データの不整合や、保存先へのアクセス）かを判定する。
    /// </summary>
    /// <remarks>
    /// 想定内の失敗は、理由を出して起動を中止する。それ以外（プログラムの誤りなど）は、そのまま例外として扱う。
    /// 保存データ由来の順序不整合（<see cref="ArgumentException"/>）と、保存先へのアクセス拒否（<see cref="UnauthorizedAccessException"/>）も含める（レビュー R-003）。
    /// </remarks>
    /// <param name="ex">起きた例外。</param>
    /// <returns>想定内の失敗なら true。</returns>
    private static bool IsStartupFailure(Exception ex)
    {
        return ex is InvalidDataException
            or InvalidTaskSnapshotException
            or ArgumentException
            or IOException
            or UnauthorizedAccessException
            or Microsoft.Data.Sqlite.SqliteException;
    }
}
