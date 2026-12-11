using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tahti.Core.Tasks;
using Tahti.Storage;

namespace Tahti.App;

/// <summary>
/// 履歴の画面（要件2.4）。完了と中止のタスクを新しい順に出し、本文と案件名で検索でき、完了・中止で絞り込める。
/// 「一覧へ戻す」で、タスクを一覧へ戻す。
/// </summary>
/// <remarks>
/// <para>
/// この画面は、表示と操作の呼び出しだけを行う。並び、検索、絞り込み、日付の文字は <see cref="HistoryModel"/> が作る。
/// 操作は <see cref="ListSession"/> を通し、操作のたびに保存する。
/// </para>
/// <para>
/// 一覧への切り替えは、この画面では行わない。「一覧へ戻る」ボタンと Esc で <see cref="ReturnRequested"/> を起こし、
/// 切り替えは、この画面を置いている側（<see cref="MainWindow"/>）が行う。
/// </para>
/// </remarks>
public partial class HistoryView : UserControl
{
    private ListSession? session;
    private HistoryFilter filter = HistoryFilter.All;
    private readonly HashSet<Guid> restoringIds = new();

    /// <summary>
    /// 履歴の画面を作る。窓口は <see cref="Attach"/> で渡す。
    /// </summary>
    public HistoryView()
    {
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    /// <summary>
    /// 一覧へ戻る操作（「一覧へ戻る」ボタン、Esc）があったときの通知。
    /// </summary>
    public event EventHandler? ReturnRequested;

    /// <summary>
    /// 履歴の行の「メモ」が押されたときの通知。メモの画面を開くのは、この画面を置いている側が行う（要件2.5）。
    /// </summary>
    public event EventHandler<Guid>? MemoRequested;

    /// <summary>
    /// 履歴から一覧へタスクを戻したときの通知。一覧は、描き直す必要がある。
    /// </summary>
    public event EventHandler? TaskRestored;

    /// <summary>
    /// 窓口を渡す。画面を作ったあと、表示する前に呼ぶ。
    /// </summary>
    /// <param name="session">一覧の窓口（読み込み済み）。</param>
    public void Attach(ListSession session)
    {
        this.session = session;
    }

    /// <summary>
    /// 履歴を開くときの初期化。検索語と絞り込みを初期の状態へ戻し、履歴を描き直して、検索欄へフォーカスを置く。
    /// </summary>
    /// <remarks>
    /// 検索語と絞り込みは、開くたびに初期の状態へ戻す。前回の検索が残ると、履歴が空に見えて、
    /// 開いた直後に、履歴が消えたように誤解するため。
    /// </remarks>
    public void Open()
    {
        SearchBox.Clear();
        filter = HistoryFilter.All;
        Refresh();

        // 表示を切り替えた直後は、検索欄がまだフォーカスを受けられない（レイアウトが済んでいない）。
        // フォーカスが窓に残ると、Esc が、この画面まで届かず、一覧へ戻れない。
        // レイアウトが済んでから、検索欄へフォーカスを置く
        UpdateLayout();
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
    }

    /// <summary>
    /// 履歴を、現在の検索語と絞り込みで描き直す。
    /// </summary>
    public void Refresh()
    {
        if (session is null)
        {
            return;
        }

        // 再描画で行が作り直されると、フォーカスを持っていた要素（「一覧へ戻す」ボタンなど）が消える。
        // そのとき、フォーカスは窓へ飛び、Esc がこの画面まで届かなくなる（レビュー R-001）。
        // 消えたあとに戻そうとしても、WPF は、消えた直後もしばらく、その要素がフォーカスを持つと報告するため、
        // 失われたことを検出できない。そのため、作り直す前に、フォーカスを検索欄へ移しておく
        MoveFocusToSearchBoxIfInside();

        HistoryModel model = session.History(SearchBox.Text, filter);
        Rows.ItemsSource = model.Rows.Select(row => new HistoryRowView(row)).ToList();

        // 該当がないときの案内。履歴がそもそも空なのか、検索や絞り込みの結果が空なのかを、見分けて伝える
        EmptyText.Text = model.Rows.Count > 0
            ? string.Empty
            : session.History(string.Empty, HistoryFilter.All).Rows.Count == 0
                ? "完了・中止したタスクは、ここに出ます。"
                : "該当するタスクはありません。";

        ShowFilter();
    }

    /// <summary>
    /// フォーカスが、この画面の中（行のボタンなど）にあるとき、検索欄へ移す。画面の外（窓など）にあるときは、動かさない。
    /// </summary>
    /// <remarks>
    /// 移し先は、履歴を開いたときにフォーカスを置く場所（検索欄）と同じにする。
    /// すでに検索欄にあるとき（検索語の入力中）は、何も変わらない。
    /// </remarks>
    private void MoveFocusToSearchBoxIfInside()
    {
        if (IsKeyboardFocusWithin && !SearchBox.IsKeyboardFocused)
        {
            SearchBox.Focus();
            Keyboard.Focus(SearchBox);
        }
    }

    /// <summary>
    /// 絞り込みの切り替えの、選択中の見た目を更新する（選択中は濃い緑の塗り。モックの .seg button.on）。
    /// </summary>
    private void ShowFilter()
    {
        SetSelected(AllFilterButton, filter == HistoryFilter.All);
        SetSelected(CompletedFilterButton, filter == HistoryFilter.Completed);
        SetSelected(CancelledFilterButton, filter == HistoryFilter.Cancelled);
    }

    private static void SetSelected(Button button, bool selected)
    {
        button.Background = selected ? (System.Windows.Media.Brush)Application.Current.FindResource("SoftFore") : System.Windows.Media.Brushes.White;
        button.Foreground = selected ? System.Windows.Media.Brushes.White : (System.Windows.Media.Brush)Application.Current.FindResource("InkBrush");
        button.BorderBrush = selected
            ? (System.Windows.Media.Brush)Application.Current.FindResource("SoftFore")
            : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8C, 0x83, 0x78));
    }

    /// <summary>
    /// 検索欄の文字が変わったとき、案内の表示を切り替え、履歴を描き直す。
    /// </summary>
    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
    }

    private void OnAllFilterClick(object sender, RoutedEventArgs e) => SetFilter(HistoryFilter.All);

    private void OnCompletedFilterClick(object sender, RoutedEventArgs e) => SetFilter(HistoryFilter.Completed);

    private void OnCancelledFilterClick(object sender, RoutedEventArgs e) => SetFilter(HistoryFilter.Cancelled);

    /// <summary>
    /// 絞り込みを切り替えて、描き直す。
    /// </summary>
    private void SetFilter(HistoryFilter newFilter)
    {
        filter = newFilter;
        Refresh();
    }

    /// <summary>
    /// 「一覧へ戻す」。窓口を通して保存し、履歴を描き直して、一覧の描き直しを知らせる。
    /// </summary>
    private async void OnRestoreClick(object sender, RoutedEventArgs e)
    {
        if (session is null || sender is not Button { Tag: Guid id } button || !restoringIds.Add(id))
        {
            return;
        }

        button.IsEnabled = false;
        try
        {
            Window? owner = Window.GetWindow(this);
            if (owner is not null && await OperationRunner.RunAsync(owner, () => session.RestoreToListAsync(id)))
            {
                TaskRestored?.Invoke(this, EventArgs.Empty);
            }

            // 成功しても失敗しても、履歴は保存済みの状態に合わせて描き直す
            Refresh();
        }
        finally
        {
            restoringIds.Remove(id);
            button.IsEnabled = true;
        }
    }

    /// <summary>
    /// 履歴の行の「メモ」。メモの画面を開く通知を出す。
    /// </summary>
    private void OnMemoClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id })
        {
            MemoRequested?.Invoke(this, id);
        }
    }

    /// <summary>
    /// 「一覧へ戻る」ボタン。
    /// </summary>
    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        ReturnRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 履歴の画面のキーを受ける。Esc で一覧へ戻る。日本語入力の変換中の Esc では戻らない（要件2.4、10章）。
    /// </summary>
    /// <remarks>
    /// 何をするかの判定は <see cref="HistoryKeyRule"/> が行う。ここでは、キーの状態を渡し、結果に従うだけにする。
    /// 変換中のキーは Key.ImeProcessed として届くので、実際のキーは ImeProcessedKey から取る（入力欄の処理と同じ方法）。
    /// </remarks>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool imeProcessing = e.Key == Key.ImeProcessed;
        Key realKey = imeProcessing ? e.ImeProcessedKey : e.Key;
        HistoryKey key = realKey == Key.Escape ? HistoryKey.Escape : HistoryKey.Other;

        if (HistoryKeyRule.ShouldReturnToList(key, imeProcessing))
        {
            e.Handled = true;
            ReturnRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
