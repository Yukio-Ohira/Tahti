using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tahti.Core.Tasks;
using Tahti.Storage;

namespace Tahti.App;

/// <summary>秘密のメモの表示と操作。表示の規則は Core、入力と保存順序は MemoEditSession に任せる。</summary>
/// <remarks>
/// 離れるときは TakePendingEdit で入力をメモリに保持し、本文を隠してから ScheduleFlush を呼ぶ。
/// SQLite の保存中も UI は動き、非アクティブ化や × による隠蔽を受け付ける（R-007）。
/// </remarks>
public partial class MemoPanel : UserControl
{
    private ListSession? session;
    private MemoEditSession? editor;
    private Guid? taskId;
    private bool suppressTextChanged;
    private readonly HashSet<Guid> changingTasks = [];

    /// <summary>メモ画面を作る。保存の窓口は Open で渡す。</summary>
    public MemoPanel()
    {
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    /// <summary>「一覧へ戻る」または変換中でない Esc が押されたことを通知する。</summary>
    public event EventHandler? BackRequested;

    /// <summary>対象のタスクを開く。保存待ちや保存失敗の入力も復元する。</summary>
    /// <param name="listSession">読み込み済みの一覧。</param>
    /// <param name="id">対象のタスク。</param>
    /// <returns>対象があり、開けたら true。</returns>
    public bool Open(ListSession listSession, Guid id)
    {
        ArgumentNullException.ThrowIfNull(listSession);
        if (session != listSession)
        {
            session = listSession;
            editor = new MemoEditSession(listSession);
        }

        taskId = id;
        bool opened = Refresh();
        if (opened)
        {
            UpdateLayout();
            MemoBox.Focus();
            Keyboard.Focus(MemoBox);
        }

        return opened;
    }

    /// <summary>保存済みの値と最新の入力から描き直す。古い保存の完了で新しい入力は消さない。</summary>
    /// <returns>対象があり、描き直せたら true。</returns>
    public bool Refresh()
    {
        if (taskId is not { } id || editor?.View(id) is not { } view)
        {
            return false;
        }

        TaskTitleText.Text = view.TaskTitle;
        StateChipText.Text = view.StateName;
        ProjectText.Text = view.ProjectName;
        NoteText.Text = view.Note;
        TaskState state = session!.Board.Tasks.First(task => task.Id == id).State;
        StateChipBorder.Background = ListRowStyle.ChipBackground(state);
        StateChipBorder.BorderBrush = ListRowStyle.ChipBackground(state);
        StateChipText.Foreground = ListRowStyle.ChipForeground(state);

        // TextChanged ですでに最新入力を保持しているため、表示値には常に新しい入力が含まれる。
        if (MemoBox.Text != view.Text)
        {
            suppressTextChanged = true;
            try
            {
                MemoBox.Text = view.Text;
            }
            finally
            {
                suppressTextChanged = false;
            }
        }

        ButtonRow.Visibility = view.ShouldShowButtons(MemoBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        ButtonRow.IsEnabled = !changingTasks.Contains(id);
        return true;
    }

    /// <summary>入力を保持する。画面を離れる直前に使い、ディスクには触れない。</summary>
    /// <returns>下書きの保存が必要な識別子。変更がなければ null。</returns>
    // 入力は TextChanged で保持済み。ここで欄を読み直すと、破棄成功後の再描画直前に残る古い文字を復活させてしまう。
    public Guid? TakePendingEdit() => taskId is { } id && editor?.HasPendingEdit(id) == true ? id : null;

    /// <summary>指定したタスクの入力を、UI を止めずに下書きとして保存する。</summary>
    /// <param name="id">TakePendingEdit で取り出した識別子。</param>
    /// <returns>保存に成功、または保存不要なら true。</returns>
    public async Task<bool> FlushPendingEditAsync(Guid id)
    {
        bool succeeded = editor is null || await editor.FlushAsync(id);
        RefreshIfShowing(id);
        return succeeded;
    }

    /// <summary>先行する保存・破棄を待ち、残ったすべての入力を下書きとして保存する。</summary>
    /// <returns>すべて保存できたら true。</returns>
    public async Task<bool> FlushAllPendingEditsAsync()
    {
        if (IsVisible)
        {
            TakePendingEdit();
        }

        return editor is null || await editor.FlushAllAsync();
    }

    /// <summary>イベントから下書き保存を開始する。SQLite の待機中も UI スレッドを占有しない。</summary>
    /// <param name="id">保存するタスク。</param>
    public async void ScheduleFlush(Guid id)
    {
        // 想定内の失敗は editor が入力と失敗状態を保持する。それ以外の例外は通常の UI 例外として扱う。
        await FlushPendingEditAsync(id);
    }

    private void OnMemoTextChanged(object sender, TextChangedEventArgs e)
    {
        if (suppressTextChanged || taskId is not { } id || editor is null)
        {
            return;
        }

        editor.RememberEdit(id, MemoBox.Text);
        MemoView? view = editor.View(id);
        if (view is not null)
        {
            ButtonRow.Visibility = view.ShouldShowButtons(MemoBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void OnMemoLostFocus(object sender, RoutedEventArgs e)
    {
        if (TakePendingEdit() is { } id)
        {
            ScheduleFlush(id);
        }
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        await ChangeMemoAsync(discard: false);
    }

    private async void OnDiscardClick(object sender, RoutedEventArgs e)
    {
        await ChangeMemoAsync(discard: true);
    }

    private async Task ChangeMemoAsync(bool discard)
    {
        if (taskId is not { } id || editor is null || !changingTasks.Add(id))
        {
            return;
        }

        ButtonRow.IsEnabled = false;
        try
        {
            string text = MemoBox.Text;
            bool succeeded = discard ? await editor.DiscardAsync(id, text) : await editor.SaveAsync(id, text);
            RefreshIfShowing(id);
            if (!succeeded)
            {
                ShowSaveFailure();
            }
        }
        finally
        {
            changingTasks.Remove(id);
            RefreshIfShowing(id);
        }
    }

    private void RefreshIfShowing(Guid id)
    {
        if (IsVisible && taskId == id)
        {
            Refresh();
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool imeProcessing = e.Key == Key.ImeProcessed;
        Key realKey = imeProcessing ? e.ImeProcessedKey : e.Key;
        MemoKey key = realKey == Key.Escape ? MemoKey.Escape : MemoKey.Other;
        if (MemoKeyRule.ShouldReturnToList(key, imeProcessing))
        {
            e.Handled = true;
            BackRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnBackClick(object sender, RoutedEventArgs e) => BackRequested?.Invoke(this, EventArgs.Empty);

    private void ShowSaveFailure()
    {
        Window? owner = Window.GetWindow(this);
        if (owner is not null)
        {
            MessageBox.Show(owner, "メモを保存できませんでした。編集内容は残っています。もう一度お試しください。", "Tahti", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
