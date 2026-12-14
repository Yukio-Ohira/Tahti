using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Tahti.App.Shell;
using Tahti.Core.Tasks;
using Tahti.Storage;

namespace Tahti.App;

/// <summary>
/// 小窓（一覧の画面）。
/// </summary>
/// <remarks>
/// <para>
/// この画面は、表示と操作の呼び出しだけを行う。並び、件数、次の操作、期限の文字は <see cref="ListScreenModel"/> が作る。
/// 操作は <see cref="ListSession"/> を通し、操作のたびに保存する。
/// </para>
/// <para>
/// ×ボタンは小窓を隠すだけにする（要件2.1）。小窓を閉じるのは、アプリを終了するときだけで、
/// そのときは <see cref="PrepareToExitAsync"/> を先に呼ぶ。
/// </para>
/// </remarks>
public partial class MainWindow : Window
{
    private readonly ListSession session;
    private readonly WindowPlacementService placement;
    private readonly DispatcherTimer dayTimer;
    private DateOnly lastDay;

    // アプリを終了するとき true。×ボタンで隠す動作を止め、小窓を実際に閉じる
    private bool exiting;

    // 保存中も窓は操作できる。更新とその再描画だけを直列化し、後から始めた操作で先の更新を上書きしない。
    private Task operationTail = Task.CompletedTask;
    private readonly HashSet<Guid> operatingIds = new();
    private bool registering;
    private long inputRevision;
    private bool preparingToExit;
    private bool mustExit;
    private Task<bool>? exitPreparation;

    // 結合の更新や再描画で起きた欄のイベントを、利用者による新しい入力として保存しない。
    private bool updatingFields;

    // 詳細を展開している行の識別子。描き直しをまたいで保つ（要件8章: 行の中で展開する）
    private readonly HashSet<Guid> expandedIds = new();
    private ListViewMode view = ListViewMode.Priority;

    /// <summary>
    /// 小窓を作り、一覧を表示する。
    /// </summary>
    /// <param name="session">一覧の窓口（読み込み済み）。</param>
    /// <param name="placementStore">小窓の位置と大きさの保存先。</param>
    public MainWindow(ListSession session, WindowPlacementStore placementStore)
    {
        this.session = session;
        placement = new WindowPlacementService(this, placementStore);
        InitializeComponent();

        // 拡大率が確定したあと、表示される前に、前回の位置と大きさを復元する（収まらないときは既定の位置と大きさ）
        SourceInitialized += (_, _) => placement.Restore();

        // 履歴の面。一覧へ戻る操作と、タスクを一覧へ戻したことの通知を受ける
        HistoryPanel.Attach(session);
        HistoryPanel.ReturnRequested += (_, _) => ShowList();
        HistoryPanel.TaskRestored += (_, _) => Refresh();
        HistoryPanel.MemoRequested += (_, id) => ShowMemo(id);

        // 秘密のメモの面。戻る操作（「一覧へ戻る」ボタン、Esc）と、フォーカスを失ったときの扱い（要件2.5）
        MemoPanelHost.BackRequested += (_, _) => ShowList();
        Deactivated += OnWindowDeactivated;

        Refresh();

        // 日付の切り替わり（週をまたぐ、深夜の0時など）を検出して描き直す（レビュー R-006）。
        // 隠れている間も動かす。隠れている間に日付が変わっても、前面に出したときに、正しい件数を見せるため
        lastDay = session.Today;
        dayTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        dayTimer.Tick += OnDayTimerTick;
        dayTimer.Start();
    }

    /// <summary>
    /// 小窓を前面に出す（トレイのアイコンのクリック、2つ目の起動からの合図）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 隠れていれば表示し、最小化していれば元に戻して、前面に出す。常に最前面にはしない（Topmost は使わない）。
    /// </para>
    /// <para>
    /// 一覧の描き直しは、隠れている間に日付が変わっていたときだけ行う。件数（今週の完了）と期限の文字が、日付で変わるためである。
    /// 無条件に描き直すと、案件や期限を入力している途中に、2つ目の起動などで再表示されたとき、
    /// 入力した文字が保存済みの値で上書きされて消える（レビュー R-001）。
    /// </para>
    /// </remarks>
    public void ShowFromTray()
    {
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        RefreshIfDayChanged();

        // Activate だけでは、他のアプリが前面にあるとき、タスクバーが点滅するだけのことがある。
        // 一瞬だけ最前面にしてすぐ戻すと、確実に前面へ出る。常に最前面にはならない
        Topmost = true;
        Topmost = false;
        Activate();
    }

    /// <summary>
    /// アプリを終了する前の準備。編集中のメモを、下書きとして保存先へ書く。
    /// </summary>
    /// <remarks>
    /// 保存に失敗したときの扱いは、終了を止められるかで分ける（レビュー R-006）。
    /// 止められる（トレイの「終了」など）ときは、終了を確定せず、<c>false</c> を返す。呼び出し側は、終了を取りやめ、利用者に伝える。
    /// 止められない（Windows のサインアウト、シャットダウン）ときは、OS の操作を妨げないため、そのまま終了する。
    /// 保存に失敗した編集内容は、その時点で保存先に残せない（この限界は、要件上の制約として記録する）。
    /// </remarks>
    /// <param name="canCancel">終了を取りやめられるか。</param>
    /// <returns>終了してよいなら true。保存に失敗したまま終了を止めるときは false。</returns>
    public Task<bool> PrepareToExitAsync(bool canCancel)
    {
        // 終了待ちの途中で OS から終了要求が来た場合は、先行する通常終了より優先する。
        mustExit |= !canCancel;
        if (exitPreparation is not null)
        {
            return exitPreparation;
        }

        if (exiting)
        {
            return Task.FromResult(true);
        }

        // 完了が同期的に返る場合も含め、重ねて来た終了要求には、同じ処理の結果を返す。
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        exitPreparation = completion.Task;
        _ = CompleteExitPreparationAsync(canCancel, completion);
        return completion.Task;
    }

    private async Task CompleteExitPreparationAsync(bool canCancel, TaskCompletionSource<bool> completion)
    {
        preparingToExit = true;
        try
        {
            // メモ本文は保存を待たず先に隠す。保存を待つ間に、新しい編集は受け付けない。
            if (MemoPanelHost.Visibility == Visibility.Visible)
            {
                MemoPanelHost.TakePendingEdit();
            }

            MemoPanelHost.Visibility = Visibility.Collapsed;
            HistoryPanel.Visibility = Visibility.Collapsed;
            ListPanel.Visibility = Visibility.Visible;
            ListPanel.IsEnabled = false;
            HistoryPanel.IsEnabled = false;
            MemoPanelHost.IsEnabled = false;

            (Task previous, TaskCompletionSource turn) = ReserveOperation();
            await previous;
            try
            {
                bool saved = await MemoPanelHost.FlushAllPendingEditsAsync();
                await session.WaitForPendingOperationsAsync();
                if (!saved && canCancel && !mustExit)
                {
                    completion.SetResult(false);
                    return;
                }

                placement.Save();
                exiting = true;
                completion.SetResult(true);
            }
            finally
            {
                turn.SetResult();
            }
        }
        catch (Exception ex)
        {
            completion.SetException(ex);
        }
        finally
        {
            preparingToExit = false;
            if (!exiting)
            {
                ListPanel.IsEnabled = true;
                HistoryPanel.IsEnabled = true;
                MemoPanelHost.IsEnabled = true;
                mustExit = false;
                exitPreparation = null;
            }
        }
    }

    /// <summary>
    /// ×ボタン（閉じる操作）を、隠す操作に変える（要件2.1）。終了するときだけ、実際に閉じる。
    /// </summary>
    /// <param name="e">閉じる操作の情報。</param>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!exiting)
        {
            // 隠すことを最優先にする（要件2.5、レビュー R-007）。メモの編集は取り出して、面を閉じ、保存は後回しにする。
            // 保存先が遅くても、本文は先に隠れる。失敗しても隠す（×は隠すだけの操作）。失敗した編集は、メモの面が保持し、次に開いたときに出す（要件10章）
            Guid? takenId = MemoPanelHost.Visibility == Visibility.Visible ? MemoPanelHost.TakePendingEdit() : null;
            MemoPanelHost.Visibility = Visibility.Collapsed;
            HistoryPanel.Visibility = Visibility.Collapsed;
            ListPanel.Visibility = Visibility.Visible;
            if (takenId is { } id)
            {
                MemoPanelHost.ScheduleFlush(id);
            }

            // 位置と大きさの保存は、ファイルへの小さな書き込みなので、隠した後に行う。次に前面に出したときも、同じ場所に出る
            placement.Save();
            e.Cancel = true;
            Hide();
        }

        base.OnClosing(e);
    }

    /// <summary>
    /// 小窓を閉じるとき、日付を確かめるタイマーを止める。
    /// </summary>
    protected override void OnClosed(EventArgs e)
    {
        dayTimer.Stop();
        base.OnClosed(e);
    }

    /// <summary>
    /// 日付を確かめるタイマーの1回分。日付が変わっていれば描き直す。
    /// </summary>
    private void OnDayTimerTick(object? sender, EventArgs e)
    {
        RefreshIfDayChanged();
    }

    /// <summary>
    /// 今日の日付が、前回の確認のときと変わったかを確かめ、変わっていれば表示を更新する。変わっていなければ何もしない。
    /// </summary>
    /// <remarks>
    /// <para>
    /// タイマーと、小窓を前面に出すとき（<see cref="ShowFromTray"/>）の、両方から呼ぶ。
    /// </para>
    /// <para>
    /// 日付で変わる表示は、期限の文字と、下端の件数（今週の完了）だけである。並びと行の数は変わらない。
    /// 一覧を作り直すと、入力途中の欄（案件、期限）の文字が、保存済みの値で上書きされて消える（レビュー R-001）。
    /// そのため、日付が変わったときは、一覧を作り直さず、変わる表示だけを更新する。
    /// </para>
    /// </remarks>
    private void RefreshIfDayChanged()
    {
        DateOnly today = session.Today;
        if (today == lastDay)
        {
            return;
        }

        lastDay = today;

        // 行ごとに、期限の文字だけを新しい日付で更新する。入力欄の値には触れない
        foreach (RowView rowView in AllRowViews())
        {
            ListRow? row = FindRow(rowView.Id);
            if (row is not null)
            {
                rowView.UpdateForNewDay(row, MakeDetail(rowView.Id));
            }
        }

        ShowFooter(session.Model(view).Footer);

        // 履歴の面を開いているときは、履歴の日付の書式（同じ年かで変わる）も、新しい日付で描き直す。
        // 履歴の入力欄は検索欄だけで、描き直しても、検索欄の文字は残る
        if (HistoryPanel.Visibility == Visibility.Visible)
        {
            HistoryPanel.Refresh();
        }
    }

    /// <summary>
    /// 表示中のすべての行の表示（RowView）。優先順の表示と、案件ごとの表示の、どちらでも同じように取り出す。
    /// </summary>
    private IEnumerable<RowView> AllRowViews()
    {
        return (PriorityRows.ItemsSource as IEnumerable<RowView> ?? Array.Empty<RowView>())
            .Concat((GroupedRows.ItemsSource as IEnumerable<GroupView> ?? Array.Empty<GroupView>()).SelectMany(group => group.Rows));
    }

    /// <summary>
    /// 「履歴」ボタン。一覧の面を隠し、履歴の面を出す（要件2.4）。
    /// </summary>
    private void OnHistoryClick(object sender, RoutedEventArgs e)
    {
        ShowHistory();
    }

    /// <summary>
    /// 履歴の面を出す。履歴は、開くたびに、検索語と絞り込みを初期の状態へ戻して描く。
    /// </summary>
    private void ShowHistory()
    {
        ListPanel.Visibility = Visibility.Collapsed;
        HistoryPanel.Visibility = Visibility.Visible;
        HistoryPanel.Open();
    }

    /// <summary>
    /// 「メモ」ボタン（一覧の詳細）。対象のタスクのメモを開く（要件2.5）。
    /// </summary>
    private void OnMemoClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id })
        {
            ShowMemo(id);
        }
    }

    /// <summary>
    /// メモの面を出す。対象のタスクが一覧（履歴を含む）にないときは、何もしない。
    /// </summary>
    private void ShowMemo(Guid id)
    {
        // 面を表示してから開く。表示される前の部品には、フォーカスを置けないため（履歴の面と同じ順序）
        ListPanel.Visibility = Visibility.Collapsed;
        HistoryPanel.Visibility = Visibility.Collapsed;
        MemoPanelHost.Visibility = Visibility.Visible;

        if (!MemoPanelHost.Open(session, id))
        {
            // 対象のタスクがない（一覧にも履歴にもない）ときは、一覧へ戻す
            ShowList();
        }
    }

    /// <summary>
    /// 小窓がフォーカスを失ったとき（別のアプリや窓が前面になったとき）。
    /// メモの画面が出ているときは、本文を隠して一覧へ戻す（要件2.5）。
    /// </summary>
    /// <remarks>
    /// 人に画面を見せている最中に、開いたままのメモが見えるのを防ぐためである。
    /// 編集中の内容はメモリに保持してあり、隠した後に非同期で下書きとして保存する。
    /// 検知は、窓の Deactivated（別の窓が前面になった直後に発火することを、実機で確かめた）を使う。
    /// </remarks>
    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (MemoPanelHost.Visibility == Visibility.Visible)
        {
            ShowList();
        }
    }

    /// <summary>
    /// 一覧の面へ戻す（「一覧へ戻る」ボタン、Esc）。履歴の面を隠し、一覧の面を出す。
    /// </summary>
    /// <remarks>
    /// 戻ったときに、入力欄へフォーカスは置かない。起動したときや、小窓を前面に出したときも、入力欄へは置いておらず、
    /// 一覧の画面の振る舞いをそろえるため。
    /// </remarks>
    private void ShowList()
    {
        // メモの面が出ていたら、編集中の内容を、未保存の編集として取り出す（速い。ディスクには触れない）。
        // メモの面を閉じる経路は、Esc、「一覧へ戻る」、別の窓が前面になる、小窓を隠す、終了と、いくつもある。
        // 面を隠しても論理フォーカスは変わらず、欄の LostFocus は起きない。そのため、特定のイベントには頼らず、
        // 面を閉じるこの関数の中で、必ず取り出す。どの経路でも、ここを通る（要件2.5、レビュー R-001）
        bool memoWasOpen = MemoPanelHost.Visibility == Visibility.Visible;
        Guid? takenId = memoWasOpen ? MemoPanelHost.TakePendingEdit() : null;

        // 本文を隠すのが最優先（要件2.5）。保存より先に、面を切り替える
        HistoryPanel.Visibility = Visibility.Collapsed;
        MemoPanelHost.Visibility = Visibility.Collapsed;
        ListPanel.Visibility = Visibility.Visible;

        // 保存は、画面を隠したあとに行う。保存先がロックされているときなど、保存が遅いあいだ、本文が出たままになるのを防ぐ
        // （レビュー R-001 の回帰）。実際のディスク書き込みは別スレッドで行い、非アクティブ化や描画を妨げない
        // 書く対象は、取り出したタスクの識別子で決める。書くときに表示しているタスクには頼らない（レビュー R-001 の再回帰）
        if (takenId is { } id)
        {
            MemoPanelHost.ScheduleFlush(id);
        }
    }

    /// <summary>
    /// 表示の切り替え（優先順）。
    /// </summary>
    private void OnPriorityViewClick(object sender, RoutedEventArgs e)
    {
        view = ListViewMode.Priority;
        Refresh();
    }

    /// <summary>
    /// 表示の切り替え（案件ごと）。
    /// </summary>
    private void OnByProjectViewClick(object sender, RoutedEventArgs e)
    {
        view = ListViewMode.ByProject;
        Refresh();
    }

    /// <summary>
    /// 入力欄の文字が変わったとき、案内（「タスクを入れて Enter で追加」）の表示を切り替える。空のときだけ出す。
    /// </summary>
    private void OnInputTextChanged(object sender, TextChangedEventArgs e)
    {
        inputRevision++;
        InputHint.Visibility = InputBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// 入力欄のキーを受ける。Enter で登録し、Shift+Enter で改行する。日本語入力の変換中の Enter は登録しない（要件2.3、8章、10章）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// このハンドラーは、通常の KeyDown ではなく PreviewKeyDown で受ける。複数行を入力できる設定（AcceptsReturn）の入力欄は、
    /// Enter を自分で処理して KeyDown に届けないため、KeyDown では通常の Enter で登録できない（レビュー R-005）。
    /// </para>
    /// <para>
    /// 何をするかの判定は <see cref="InputKeyRule"/> が行う。ここでは、キーの状態を渡し、結果に従うだけにする。
    /// </para>
    /// </remarks>
    private async void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        // 日本語入力（IME）が処理中のキーは、Key.ImeProcessed として届く
        bool imeProcessing = e.Key == Key.ImeProcessed;
        Key realKey = imeProcessing ? e.ImeProcessedKey : e.Key;
        InputKey key = realKey == Key.Enter ? InputKey.Enter : InputKey.Other;
        bool shiftPressed = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

        switch (InputKeyRule.Decide(key, shiftPressed, imeProcessing))
        {
            case InputKeyAction.Register:
                // 既定の改行は止める（AcceptsReturn が true のため、止めないと改行される）
                e.Handled = true;
                await RegisterInputAsync();
                break;

            case InputKeyAction.InsertNewLine:
            case InputKeyAction.None:
                // 入力欄の既定の動作に任せる（Shift+Enter は改行、変換中のキーは変換の処理）
                break;
        }
    }

    /// <summary>
    /// 入力欄の本文を、タスクとして登録する。本文が空なら何もしない。登録できたら入力欄を空にする。
    /// </summary>
    private async Task RegisterInputAsync()
    {
        if (registering || preparingToExit || InputBox.Text.Trim().Length == 0)
        {
            return;
        }

        string title = InputBox.Text;
        long submittedRevision = inputRevision;
        registering = true;
        try
        {
            if (await RunOperationAsync(() => session.AddTaskAsync(title)) && inputRevision == submittedRevision)
            {
                // 保存を待つ間に入力された、次のタスクの本文は消さない。
                InputBox.Clear();
            }
        }
        finally
        {
            registering = false;
        }
    }

    /// <summary>
    /// 行の次の操作（着手、完了、再開）を行う。
    /// </summary>
    private async void OnNextClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id } button)
        {
            await RunOperationAsync(() => session.AdvanceNextAsync(id), id, button);
        }
    }

    /// <summary>
    /// 一覧の操作を実行し、描き直す。保存に失敗したときは、理由を出す（レビュー R-001）。
    /// </summary>
    /// <remarks>
    /// 窓口（<see cref="ListSession"/>）は、操作を一覧の複製に行い、保存に成功したときだけ採用する。
    /// 保存に失敗したときは、表示している一覧は操作前のまま残っている。画面は、理由を出すだけでよい（保存先を読み直す必要はない）。
    /// 入力の不備（本文が空など）も、理由を出して止める。どちらの場合も、プロセスは落とさない。
    /// </remarks>
    /// <param name="operation">実行する操作。</param>
    /// <param name="id">操作する行。保存中の同じ行への重複操作を防ぐ。</param>
    /// <param name="source">保存中だけ無効にする、操作元の部品。</param>
    /// <returns>操作が成功したら true。</returns>
    private async Task<bool> RunOperationAsync(Func<Task> operation, Guid? id = null, Control? source = null)
    {
        if (preparingToExit || (id is { } taskId && !operatingIds.Add(taskId)))
        {
            return false;
        }

        if (source is not null)
        {
            source.IsEnabled = false;
        }

        (Task previous, TaskCompletionSource turn) = ReserveOperation();
        await previous;
        try
        {
            bool succeeded = await OperationRunner.RunAsync(this, operation);
            // 保存中に別の欄へ入力した文字も、再描画をまたいで残す。
            Refresh();
            return succeeded;
        }
        finally
        {
            turn.SetResult();
            if (id is { } finishedId)
            {
                operatingIds.Remove(finishedId);
            }

            if (source is not null)
            {
                source.IsEnabled = true;
            }
        }
    }

    /// <summary>
    /// UI スレッドから来た更新を、呼び出し順に予約する。失敗しても次の操作へ進めるため、完了通知は成功だけを返す。
    /// </summary>
    private (Task Previous, TaskCompletionSource Completion) ReserveOperation()
    {
        Task previous = operationTail;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        operationTail = completion.Task;
        return (previous, completion);
    }

    /// <summary>
    /// 行メニュー（…）を開く。優先順の表示では「上へ」「下へ」、案件ごとの表示では同じ案件の中で動かす。
    /// 動かせない向きの項目は無効にする。
    /// </summary>
    private void OnMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid id } button)
        {
            return;
        }

        ListRow? row = FindRow(id);
        if (row is null)
        {
            return;
        }

        bool canUp = view == ListViewMode.Priority ? row.CanMoveUp : row.CanMoveUpInProject;
        bool canDown = view == ListViewMode.Priority ? row.CanMoveDown : row.CanMoveDownInProject;

        var menu = new ContextMenu { PlacementTarget = button };
        menu.Items.Add(CreateMoveItem("上へ", id, canUp));
        menu.Items.Add(CreateMoveItem("下へ", id, canDown));
        menu.IsOpen = true;
    }

    /// <summary>
    /// 行メニューの1項目（「上へ」または「下へ」）を作る。
    /// </summary>
    private MenuItem CreateMoveItem(string header, Guid id, bool enabled)
    {
        var item = new MenuItem { Header = header, Tag = id, IsEnabled = enabled };
        item.Click += OnMoveMenuClick;
        return item;
    }

    /// <summary>
    /// 行メニューの「上へ」「下へ」を、現在の表示に合わせて実行する。
    /// </summary>
    private async void OnMoveMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: Guid id } item)
        {
            return;
        }

        bool up = (string)item.Header == "上へ";
        if (view == ListViewMode.Priority)
        {
            await RunOperationAsync(() => up ? session.MoveUpAsync(id) : session.MoveDownAsync(id), id, item);
        }
        else
        {
            await RunOperationAsync(() => up ? session.MoveUpInProjectAsync(id) : session.MoveDownInProjectAsync(id), id, item);
        }
    }

    /// <summary>
    /// 一覧を、表示の値から描き直す。操作のたびに呼ぶ。
    /// </summary>
    private void Refresh(IReadOnlyList<EditorSnapshot>? fieldsToRestore = null)
    {
        // 作り直すと、フォーカスを持つ欄も作り直されて、フォーカスが画面の先頭へ飛ぶ。
        // 作り直す前に、いまフォーカスを持つ欄（行と欄の名前）を覚え、作り直したあとに、同じ欄へ戻す（レビュー R-005）
        (Guid Id, string Name)? focused = CaptureFocusedField();
        IReadOnlyList<EditorSnapshot> fields = fieldsToRestore ?? CaptureEditableFields();
        updatingFields = true;
        try
        {
            RebuildRows();
            UpdateLayout();
            if (focused is { } target)
            {
                // 描き直した部品が使えるようになってから、フォーカスを戻す
                FindNamedElement(this, target.Id, target.Name)?.Focus();
            }

            RestoreEditableFields(fields);
        }
        finally
        {
            updatingFields = false;
        }
    }

    /// <summary>
    /// いまフォーカスを持つ欄が、行の欄（Tag が行の識別子で、名前を持つ）なら、その行と欄の名前を返す。
    /// 案件の欄（ComboBox）は、フォーカスを持つのが内部の編集欄のため、親をたどって ComboBox を見つける。
    /// </summary>
    private static (Guid Id, string Name)? CaptureFocusedField()
    {
        DependencyObject? element = Keyboard.FocusedElement as DependencyObject;
        while (element is not null)
        {
            if (element is FrameworkElement { Tag: Guid id, Name.Length: > 0 } field)
            {
                return (id, field.Name);
            }

            element = System.Windows.Media.VisualTreeHelper.GetParent(element);
        }

        return null;
    }

    /// <summary>
    /// 指定の行（Tag が識別子）と、指定の名前を持つ要素を、表示の木から探す。
    /// </summary>
    /// <param name="root">探し始める要素。</param>
    /// <param name="id">行の識別子。</param>
    /// <param name="name">欄の名前（x:Name）。</param>
    private static FrameworkElement? FindNamedElement(DependencyObject root, Guid id, string name)
    {
        if (root is FrameworkElement { Tag: Guid tagged } element && tagged == id && element.Name == name)
        {
            return element;
        }

        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            FrameworkElement? found = FindNamedElement(System.Windows.Media.VisualTreeHelper.GetChild(root, i), id, name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// 一覧の編集欄の文字と選択範囲を取り出す。ディスク書き込みを待つ間の入力を、描き直しで失わないために使う。
    /// </summary>
    private List<EditorSnapshot> CaptureEditableFields()
    {
        var fields = new List<EditorSnapshot>();
        Capture(this);
        return fields;

        void Capture(DependencyObject root)
        {
            if (root is FrameworkElement { Tag: Guid id } element && element.Name is "ProjectBox" or "DueBox")
            {
                TextBox? editor = FindTextEditor(element);
                string text = element is ComboBox project ? project.Text : ((TextBox)element).Text;
                fields.Add(new EditorSnapshot(id, element.Name, text, editor?.SelectionStart ?? 0, editor?.SelectionLength ?? 0));
                return;
            }

            int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                Capture(System.Windows.Media.VisualTreeHelper.GetChild(root, i));
            }
        }
    }

    /// <summary>
    /// 編集欄を取り出した文字へ戻す。SetCurrentValue で、保存済みの値への結合も維持する。
    /// </summary>
    private void RestoreEditableFields(IEnumerable<EditorSnapshot> fields)
    {
        foreach (EditorSnapshot field in fields)
        {
            FrameworkElement? element = FindNamedElement(this, field.Id, field.Name);
            if (element is ComboBox project)
            {
                project.SetCurrentValue(ComboBox.TextProperty, field.Text);
            }
            else if (element is TextBox due)
            {
                due.SetCurrentValue(TextBox.TextProperty, field.Text);
            }

            TextBox? editor = element is not null ? FindTextEditor(element) : null;
            if (editor is not null)
            {
                int start = Math.Min(field.SelectionStart, editor.Text.Length);
                editor.Select(start, Math.Min(field.SelectionLength, editor.Text.Length - start));
            }
        }
    }

    private static TextBox? FindTextEditor(DependencyObject root)
    {
        if (root is TextBox editor)
        {
            return editor;
        }

        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            TextBox? found = FindTextEditor(System.Windows.Media.VisualTreeHelper.GetChild(root, i));
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private sealed record EditorSnapshot(Guid Id, string Name, string Text, int SelectionStart, int SelectionLength);

    /// <summary>
    /// 一覧の行を、表示の値から作り直す。
    /// </summary>
    private void RebuildRows()
    {
        ClearDropIndicator();
        ListScreenModel model = session.Model(view);
        bool byOrder = model.View == ListViewMode.Priority;

        PriorityViewButton.FontWeight = byOrder ? FontWeights.Bold : FontWeights.Normal;
        ByProjectViewButton.FontWeight = byOrder ? FontWeights.Normal : FontWeights.Bold;

        // 優先順は1列。案件名を行に出す
        PriorityRows.ItemsSource = byOrder ? model.Rows.Select(row => MakeRowView(row, showProject: true)).ToList() : null;
        PriorityRows.Visibility = byOrder ? Visibility.Visible : Visibility.Collapsed;

        // 案件ごとは見出しの下に並べる。行には案件名を出さない
        GroupedRows.ItemsSource = byOrder
            ? null
            : model.Groups.Select(group => new GroupView(
                group.Title,
                group.Rows.Select(row => MakeRowView(row, showProject: false)).ToList())).ToList();
        GroupedRows.Visibility = byOrder ? Visibility.Collapsed : Visibility.Visible;

        ShowFooter(model.Footer);
    }

    /// <summary>
    /// 下端の件数（着手中、今週の完了）を表示する。一覧を作り直すときと、日付が変わったときに使う。
    /// </summary>
    /// <param name="footer">表示する件数。</param>
    private void ShowFooter(ListFooter footer)
    {
        InProgressText.Text = $"{ListScreenModel.StateName(TaskState.InProgress)} {footer.InProgressCount}件";
        CompletedText.Text = $"今週の完了 {footer.CompletedThisWeekCount}件";
    }

    /// <summary>
    /// 行の値を、画面に描く値にする。展開している行には、詳細の値（DetailView）を渡す。
    /// </summary>
    /// <remarks>
    /// 展開の状態は、画面が識別子の集合で持つ（描き直しで変わらない）。詳細の値は、描き直すたびに Core から作り直す。
    /// </remarks>
    private RowView MakeRowView(ListRow row, bool showProject)
    {
        DetailView? detail = expandedIds.Contains(row.Id)
            ? DetailView.Create(session.Board, row.Id, session.Today, TimeZoneInfo.Local)
            : null;
        return new RowView(row, showProject, detail);
    }

    /// <summary>
    /// 行の本文をタップしたとき、その行の詳細を開く（開いていれば閉じる）。
    /// </summary>
    private void OnRowToggleClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: Guid id })
        {
            return;
        }

        if (!expandedIds.Remove(id))
        {
            expandedIds.Add(id);
        }

        Refresh();
    }

    /// <summary>
    /// 詳細の「保留」。窓口を通して保存し、描き直す。
    /// </summary>
    private async void OnHoldClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id } button)
        {
            await RunOperationAsync(() => session.HoldAsync(id), id, button);
        }
    }

    /// <summary>
    /// 詳細の「再開」。窓口を通して保存し、描き直す。
    /// </summary>
    private async void OnResumeClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id } button)
        {
            await RunOperationAsync(() => session.ResumeAsync(id), id, button);
        }
    }

    /// <summary>
    /// 詳細の「完了」（直接完了）。窓口を通して保存し、描き直す。完了したタスクは一覧から外れる。
    /// </summary>
    private async void OnCompleteClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id } button)
        {
            // 詳細の「完了」は、着手前からでも直接完了する（要件3章、8章）。行の次の操作（AdvanceNext）とは別の入口
            await RunOperationAsync(() => session.CompleteDirectlyAsync(id), id, button);
        }
    }

    /// <summary>
    /// 詳細の「中止」。窓口を通して保存し、描き直す。中止したタスクは一覧から外れる。
    /// </summary>
    private async void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id } button)
        {
            await RunOperationAsync(() => session.CancelAsync(id), id, button);
        }
    }

    /// <summary>
    /// 詳細の案件の選択（既存の案件を選んだとき）。窓口を通して保存し、描き直す。優先順の位置は変えない（要件2.3）。
    /// </summary>
    private async void OnProjectSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updatingFields || preparingToExit || sender is not ComboBox { Tag: Guid id } box || box.SelectedItem is not string selected)
        {
            return;
        }

        // 文字を入力している途中の、自動補完による選択変更は、確定として扱わない（レビュー R-005）。
        // 補完で候補が選ばれるたびに保存して一覧を作り直すと、入力途中の文字と選択範囲が壊れ、
        // 次の文字が補完された文字を置き換えて、入力が欠ける（「案」→「案件A」→「件」が全文を置換）。
        // 確定するのは、ドロップダウンから候補を選んだとき、Enter、欄から離れたときだけにする。
        // ドロップダウンから選んだかは、IsDropDownOpen では判別できない（選択の時点で閉じていることがある）。
        // 代わりに、直前に文字を入力していたか（typingProjectId）で、自動補完かを見分ける
        if (typingProjectId == id)
        {
            return;
        }

        // ドロップダウンから候補を選んだ。その案件名を保存する。編集欄の文字は、選んだ値に揃える
        box.Text = selected;
        await CommitProjectAsync(box, id);
    }

    /// <summary>
    /// 文字を入力している行の識別子。入力の途中は、自動補完による選択変更を確定として扱わないために使う。
    /// 欄から離れたとき、Enter を押したとき、ドロップダウンを開いたときに、解除する。
    /// </summary>
    private Guid? typingProjectId;

    /// <summary>
    /// 案件欄に、文字が入力されたとき。入力の途中として覚える（レビュー R-005）。
    /// </summary>
    private void OnProjectTextInput(object sender, TextCompositionEventArgs e)
    {
        if (sender is ComboBox { Tag: Guid id })
        {
            typingProjectId = id;
        }
    }

    /// <summary>
    /// 案件欄のドロップダウンを開いたとき。候補を選ぶ操作なので、入力の途中ではなくなる。
    /// </summary>
    private void OnProjectDropDownOpened(object? sender, EventArgs e)
    {
        typingProjectId = null;
    }

    /// <summary>
    /// 案件の編集欄で Enter を押したとき、入力した文字を案件として保存する（レビュー R-003）。
    /// </summary>
    private async void OnProjectKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is ComboBox { Tag: Guid id } box)
        {
            e.Handled = true;
            await CommitProjectAsync(box, id);
        }
    }

    /// <summary>
    /// 案件の編集欄から、フォーカスが離れたとき、入力した文字を案件として保存する（レビュー R-003）。
    /// </summary>
    private void OnProjectLostFocus(object sender, RoutedEventArgs e)
    {
        if (!updatingFields && !preparingToExit && sender is ComboBox { Tag: Guid id })
        {
            // LostFocus の最中は、フォーカスがまだ移動の途中である。ここで保存して一覧を作り直すと、移動先の欄が消え、
            // フォーカスが画面の先頭へ飛ぶ（Tab の実機で確認。レビュー R-005）。移動が終わってから、保存する。
            // 遅らせる間に、一覧が作り直されて、この欄（box）が破棄されることがある。破棄された欄の古い文字を保存しないよう、
            // 遅らせた処理では、いまの画面にある同じ行の案件欄を探し直して、その文字を使う（レビュー R-005 の回帰）
            Dispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Input,
                new Action(async () => await CommitCurrentProjectAsync(id)));
        }
    }

    /// <summary>
    /// 遅らせた確定。いまの画面にある同じ行の案件欄を探し、その文字を保存する。見つからなければ何もしない。
    /// </summary>
    /// <remarks>
    /// 遅らせる間に一覧が作り直されると、LostFocus を起こした欄は破棄される。その欄の文字（自動補完の途中の「案」など）を
    /// 読むと、古い値を保存して、再描画と保存を繰り返してしまう（レビュー R-005 の回帰）。そのため、欄は探し直す。
    /// </remarks>
    /// <param name="id">行の識別子。</param>
    private async Task CommitCurrentProjectAsync(Guid id)
    {
        if (FindNamedElement(this, id, "ProjectBox") is not ComboBox current)
        {
            // この行の案件欄が、いまの画面にない（行が消えた、展開を閉じたなど）。保存しない
            return;
        }

        if (current.IsKeyboardFocusWithin)
        {
            // 欄がまだフォーカスを持っている。再描画で作り直された欄に、フォーカスが戻って、入力を続けている途中である。
            // 入力の途中の文字（自動補完の「案」など）は保存しない。欄から離れたときに、改めて確定する
            return;
        }

        await CommitProjectAsync(current, id);
    }

    /// <summary>
    /// 案件の編集欄の文字を、窓口を通して保存する。空や空白だけは未分類になる（TaskItem の規則）。
    /// 前回保存した値と同じなら、保存しない（同じ操作を重ねないため）。
    /// </summary>
    /// <param name="box">案件の編集欄。</param>
    /// <param name="id">タスクの識別子。</param>
    private async Task CommitProjectAsync(ComboBox box, Guid id)
    {
        if (updatingFields || preparingToExit)
        {
            return;
        }

        // 確定する操作（Enter、欄から離れる、候補を選ぶ）なので、入力の途中ではなくなる
        if (typingProjectId == id)
        {
            typingProjectId = null;
        }

        // 編集欄の文字は前後の空白を除いて渡す。空なら未分類（null）になる
        string submittedText = box.Text;
        string? text = submittedText.Trim();
        string? project = string.IsNullOrEmpty(text) ? null : text;

        TaskItem? current = session.Board.Tasks.FirstOrDefault(task => task.Id == id);
        if (current is null)
        {
            // 一覧にないときは保存しない。同じ値かどうかは、先行する保存が済んでから判定する。
            return;
        }

        // 案件の変更は、並びを変えない（優先順の位置のまま入る）。一覧全体を作り直さず、その行だけ更新する（レビュー R-005）。
        // 見出しが変わる場合（案件ごとの表示で見出しの名前や順が変わる）だけ、一覧を作り直す
        await ApplyWithoutRebuildAsync(
            () => session.Board.Tasks.FirstOrDefault(task => task.Id == id)?.Project == project
                ? Task.CompletedTask
                : session.AssignProjectAsync(id, project),
            id,
            "ProjectBox",
            submittedText);
    }

    /// <summary>
    /// 詳細の期限の入力欄から、フォーカスが離れたとき。入力を yyyy-MM-dd として読み、窓口を通して保存する。
    /// 空なら期限を解除する。読めない形式は、理由を出して元に戻す。
    /// </summary>
    private async void OnDueLostFocus(object sender, RoutedEventArgs e)
    {
        if (updatingFields || preparingToExit || sender is not TextBox { Tag: Guid id } box)
        {
            return;
        }

        // 読み方の規則は Core（DueDateInput）が決める。画面は結果に従うだけ
        string submittedText = box.Text;
        DueDateInputResult result = DueDateInput.Parse(submittedText);
        if (!result.IsValid)
        {
            MessageBox.Show(this, "期限は yyyy-MM-dd の形（例: 2026-12-10）で入力してください。", "Tahti", MessageBoxButton.OK, MessageBoxImage.Warning);
            List<EditorSnapshot> fields = CaptureEditableFields()
                .Where(field => field.Id != id || field.Name != "DueBox")
                .ToList();
            updatingFields = true;
            try
            {
                RestoreRow(id);
                RestoreEditableFields(fields);
            }
            finally
            {
                updatingFields = false;
            }

            return;
        }

        // 期限は並びを変えない。一覧全体を作り直さず、この行だけを更新する（レビュー R-004）。
        // 作り直すと、次の欄へ移ろうとしたフォーカスが失われるため
        await ApplyWithoutRebuildAsync(() => session.SetDueDateAsync(id, result.Date), id, "DueBox", submittedText);
    }

    /// <summary>
    /// 並びを変えない操作を、窓口で行い、その行の表示だけを更新する（一覧は作り直さない）。
    /// </summary>
    /// <param name="operation">窓口の操作。</param>
    /// <param name="id">更新する行の識別子。</param>
    /// <param name="fieldName">保存する欄の名前。</param>
    /// <param name="submittedText">保存を始めたときの欄の文字。</param>
    private async Task ApplyWithoutRebuildAsync(Func<Task> operation, Guid id, string fieldName, string submittedText)
    {
        if (preparingToExit)
        {
            return;
        }

        (Task previous, TaskCompletionSource turn) = ReserveOperation();
        await previous;
        try
        {
            ListScreenModel before = session.Model(view);
            bool failed = false;
            try
            {
                await operation();
            }
            catch (SaveFailedException)
            {
                failed = true;
            }

            // 送信した文字が今もそのままなら、保存結果を表示する。保存中に書き換えた文字は残す。
            List<EditorSnapshot> fields = CaptureEditableFields()
                .Where(field => field.Id != id || field.Name != fieldName || field.Text != submittedText)
                .ToList();
            ListScreenModel after = session.Model(view);
            RowChange change = RowChangeRule.Between(before, after);
            if (change.RebuildList || FindRowView(id) is null || FindRow(id) is null)
            {
                Refresh(fields);
            }
            else
            {
                updatingFields = true;
                try
                {
                    RestoreRow(id);
                    RestoreEditableFields(fields);
                }
                finally
                {
                    updatingFields = false;
                }
            }

            if (failed)
            {
                MessageBox.Show(this, "一覧を保存できませんでした。操作は取り消されました。もう一度お試しください。", "Tahti", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            turn.SetResult();
        }
    }

    /// <summary>
    /// 描き直しをせずに、表示中の行の表示（RowView）を、識別子で探す。
    /// </summary>
    private RowView? FindRowView(Guid id)
    {
        return AllRowViews().FirstOrDefault(row => row.Id == id);
    }

    /// <summary>
    /// 保存に失敗したあと、その行の表示を、窓口が持つ保存済みの値に戻す。
    /// </summary>
    /// <remarks>
    /// 失敗時の窓口の一覧は操作前のままなので、そこから作った値は、保存済みの期限と案件になる。
    /// 一覧全体は作り直さない（移動先のフォーカスを残すため）。
    /// </remarks>
    /// <param name="id">戻す行の識別子。</param>
    private void RestoreRow(Guid id)
    {
        RowView? target = FindRowView(id);
        ListRow? row = FindRow(id);
        if (target is not null && row is not null)
        {
            target.Update(row, MakeDetail(id));
        }

        // 期限の編集欄は、結合で値が戻らない場合があるため（確認で結合が無いことを確かめた）、欄の文字を保存済みの値に直接揃える
        TextBox? dueBox = FindDueBox(this, id);
        if (dueBox is not null && target is not null)
        {
            dueBox.SetCurrentValue(TextBox.TextProperty, target.DueInput);
        }
    }

    /// <summary>
    /// 指定の行の期限の編集欄（DueBox）を、表示の木から探す。
    /// </summary>
    /// <param name="root">探し始める要素。</param>
    /// <param name="id">行の識別子（欄の Tag に入っている）。</param>
    private static TextBox? FindDueBox(DependencyObject root, Guid id)
    {
        if (root is TextBox { Tag: Guid tagged } box && tagged == id && box.Name == "DueBox")
        {
            return box;
        }

        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            TextBox? found = FindDueBox(System.Windows.Media.VisualTreeHelper.GetChild(root, i), id);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// 展開している行なら詳細の値を作る。閉じていれば null。
    /// </summary>
    private DetailView? MakeDetail(Guid id)
    {
        return expandedIds.Contains(id)
            ? DetailView.Create(session.Board, id, session.Today, TimeZoneInfo.Local)
            : null;
    }

    /// <summary>
    /// 識別子から、現在の表示の行を探す。
    /// </summary>
    private ListRow? FindRow(Guid id)
    {
        ListScreenModel model = session.Model(view);
        return model.Rows.Concat(model.Groups.SelectMany(group => group.Rows)).FirstOrDefault(row => row.Id == id);
    }
}
