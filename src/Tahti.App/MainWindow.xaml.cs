using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Tahti.Core.Tasks;
using Tahti.Storage;

namespace Tahti.App;

/// <summary>
/// 小窓（一覧の画面）。
/// </summary>
/// <remarks>
/// この画面は、表示と操作の呼び出しだけを行う。並び、件数、次の操作、期限の文字は <see cref="ListScreenModel"/> が作る。
/// 操作は <see cref="ListSession"/> を通し、操作のたびに保存する。
/// </remarks>
public partial class MainWindow : Window
{
    private readonly ListSession session;
    private readonly DispatcherTimer dayTimer;
    private DateOnly lastDay;
    private ListViewMode view = ListViewMode.Priority;

    /// <summary>
    /// 小窓を作り、一覧を表示する。
    /// </summary>
    /// <param name="session">一覧の窓口（読み込み済み）。</param>
    public MainWindow(ListSession session)
    {
        this.session = session;
        InitializeComponent();
        Refresh();

        // 日付の切り替わり（週をまたぐ、深夜の0時など）を検出して描き直す（レビュー R-006）
        lastDay = session.Today;
        dayTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        dayTimer.Tick += OnDayTimerTick;
        dayTimer.Start();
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
    /// 今日の日付が、前回の描き直しのときと変わったかを確かめ、変わっていれば描き直す。
    /// </summary>
    private void OnDayTimerTick(object? sender, EventArgs e)
    {
        DateOnly today = session.Today;
        if (today != lastDay)
        {
            lastDay = today;
            Refresh();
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
    private void OnInputKeyDown(object sender, KeyEventArgs e)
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
                RegisterInput();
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
    private void RegisterInput()
    {
        if (InputBox.Text.Trim().Length == 0)
        {
            return;
        }

        string title = InputBox.Text;
        if (RunOperation(() => session.AddTask(title)))
        {
            InputBox.Clear();
        }
    }

    /// <summary>
    /// 行の次の操作（着手、完了、再開）を行う。
    /// </summary>
    private void OnNextClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id })
        {
            RunOperation(() => session.AdvanceNext(id));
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
    /// <returns>操作が成功したら true。</returns>
    private bool RunOperation(Action operation)
    {
        try
        {
            operation();
            Refresh();
            return true;
        }
        catch (ArgumentException ex)
        {
            // 入力の不備（本文が空など）。保存には進んでいない
            MessageBox.Show(this, ex.Message, "Tahti", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (SaveFailedException ex)
        {
            // 保存に失敗した。表示している一覧は操作前のまま残っているので、理由を出す
            MessageBox.Show(
                this,
                ex.Message + "\n\n操作は取り消されました。もう一度お試しください。",
                "Tahti",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        Refresh();
        return false;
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
    private void OnMoveMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: Guid id } item)
        {
            return;
        }

        bool up = (string)item.Header == "上へ";
        if (view == ListViewMode.Priority)
        {
            RunOperation(() => { if (up) { session.MoveUp(id); } else { session.MoveDown(id); } });
        }
        else
        {
            RunOperation(() => { if (up) { session.MoveUpInProject(id); } else { session.MoveDownInProject(id); } });
        }
    }

    /// <summary>
    /// 一覧を、表示の値から描き直す。操作のたびに呼ぶ。
    /// </summary>
    private void Refresh()
    {
        ListScreenModel model = session.Model(view);
        bool byOrder = model.View == ListViewMode.Priority;

        PriorityViewButton.FontWeight = byOrder ? FontWeights.Bold : FontWeights.Normal;
        ByProjectViewButton.FontWeight = byOrder ? FontWeights.Normal : FontWeights.Bold;

        // 優先順は1列。案件名を行に出す
        PriorityRows.ItemsSource = byOrder ? model.Rows.Select(row => new RowView(row, showProject: true)).ToList() : null;
        PriorityRows.Visibility = byOrder ? Visibility.Visible : Visibility.Collapsed;

        // 案件ごとは見出しの下に並べる。行には案件名を出さない
        GroupedRows.ItemsSource = byOrder
            ? null
            : model.Groups.Select(group => new GroupView(
                group.Title,
                group.Rows.Select(row => new RowView(row, showProject: false)).ToList())).ToList();
        GroupedRows.Visibility = byOrder ? Visibility.Collapsed : Visibility.Visible;

        InProgressText.Text = $"{ListScreenModel.StateName(TaskState.InProgress)} {model.Footer.InProgressCount}件";
        CompletedText.Text = $"今週の完了 {model.Footer.CompletedThisWeekCount}件";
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
