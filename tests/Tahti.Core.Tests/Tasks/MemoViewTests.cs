using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// 秘密のメモの画面の表示の値（<see cref="MemoView"/>）を確かめる。要件2.5、モック（memo.html）。
/// </summary>
public sealed class MemoViewTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.FromHours(9));

    private readonly FixedTimeProvider clock = new(Now);

    /// <summary>
    /// 下書きがないとき、保存済みの本文と、「保存済みの内容です」の注記を出すことを確かめる（モック: 下書きなし）。
    /// </summary>
    [Fact]
    public void 下書きがないとき_保存済みの本文と保存済みの注記を出す()
    {
        var board = new TaskBoard(clock);
        TaskItem task = board.AddTask("設計レビューの指摘を取りまとめる", "案件B");
        task.Memo.Edit("保存済みのメモ");
        task.Memo.Commit();

        MemoView view = MemoView.Create(task);

        Assert.Equal("保存済みのメモ", view.Text);
        Assert.False(view.HasDraft);
        Assert.Equal(MemoView.SavedNote, view.Note);
        Assert.Equal("設計レビューの指摘を取りまとめる", view.TaskTitle);
        Assert.Equal("着手前", view.StateName);
        Assert.Equal("案件B", view.ProjectName);
    }

    /// <summary>
    /// 下書きがあるとき、下書きを出し、「「保存」で確定します」の注記を出すことを確かめる（モック: 下書きあり）。
    /// </summary>
    [Fact]
    public void 下書きがあるとき_下書きと下書きの注記を出す()
    {
        var board = new TaskBoard(clock);
        TaskItem task = board.AddTask("設計レビュー");
        task.Memo.Edit("保存済み");
        task.Memo.Commit();
        task.Memo.Edit("編集中");

        MemoView view = MemoView.Create(task);

        Assert.Equal("編集中", view.Text);
        Assert.True(view.HasDraft);
        Assert.Equal(MemoView.DraftNote, view.Note);
    }

    /// <summary>
    /// 保存に失敗したとき、編集内容を出し続け、失敗の注記に切り替えることを確かめる（モック: 保存に失敗、要件10章）。
    /// </summary>
    [Fact]
    public void 保存に失敗したとき_編集内容と失敗の注記を出す()
    {
        var board = new TaskBoard(clock);
        TaskItem task = board.AddTask("設計レビュー");
        task.Memo.Edit("保存できなかった内容");

        MemoView view = MemoView.Create(task, saveFailed: true);

        Assert.Equal("保存できなかった内容", view.Text);
        Assert.True(view.HasDraft);
        Assert.Equal(MemoView.FailedNote, view.Note);
    }

    /// <summary>
    /// 完了・中止したタスクのメモの画面も作れることを確かめる（要件2.5: 履歴から開ける）。
    /// 状態の名前は、履歴と同じ字面（完了、中止）になる。
    /// </summary>
    [Theory]
    [InlineData(true, "完了")]
    [InlineData(false, "中止")]
    public void 完了と中止したタスクでも_メモの画面を作れる(bool complete, string expectedStateName)
    {
        var board = new TaskBoard(clock);
        TaskItem task = board.AddTask("履歴のタスク", "案件C");
        task.Memo.Edit("残したメモ");
        task.Memo.Commit();
        if (complete)
        {
            board.Complete(task);
        }
        else
        {
            board.Cancel(task);
        }

        MemoView view = MemoView.Create(task);

        Assert.Equal(expectedStateName, view.StateName);
        Assert.Equal("残したメモ", view.Text);
    }

    /// <summary>
    /// 案件が未設定のタスクは、案件名に「未分類」を出すことを確かめる（一覧と同じ規則）。
    /// </summary>
    [Fact]
    public void 案件が未設定のとき_案件名は未分類になる()
    {
        var board = new TaskBoard(clock);
        TaskItem task = board.AddTask("案件のないタスク");

        Assert.Equal("未分類", MemoView.Create(task).ProjectName);
    }
    /// <summary>
    /// 「保存」「下書きを破棄」を出すかの規則を確かめる（要件2.5、レビュー R-003）。
    /// 欄の文字が、確定済みの本文と違うときだけ出す。保存先に下書きがあるかどうかは、基準にしない。
    /// </summary>
    /// <param name="saved">確定済みの本文。</param>
    /// <param name="draft">保存先にある下書き。なければ null。</param>
    /// <param name="editing">いま欄にある文字。</param>
    /// <param name="expected">ボタンを出すか。</param>
    [Theory]
    // 下書きがなく、確定済みと同じ文: 変更がないので出さない
    [InlineData("確定済み", null, "確定済み", false)]
    // 下書きがなく、確定済みと違う文を入力した: 出す
    [InlineData("確定済み", null, "編集した", true)]
    // 下書きがあり、欄がその下書きのまま: 保存・破棄できる下書きがあるので出す
    [InlineData("確定済み", "下書き", "下書き", true)]
    // 下書きがあり、欄が別の文: 出す
    [InlineData("確定済み", "下書き", "さらに編集", true)]
    // 下書きがあり、欄を確定済みの本文に戻した: 保存する変更はないので出さない（保存先の下書きは、画面を離れるときに消える。R-003 の逆の場合）
    [InlineData("確定済み", "下書き", "確定済み", false)]
    // メモがなく、空のまま: 出さない
    [InlineData("", null, "", false)]
    public void 保存と破棄のボタンは_欄が確定済みの本文と違うときだけ出す(string saved, string? draft, string editing, bool expected)
    {
        var board = new TaskBoard(clock);
        TaskItem task = board.AddTask("タスク");
        task.Memo.Edit(saved);
        task.Memo.Commit();
        if (draft is not null)
        {
            task.Memo.Edit(draft);
        }

        MemoView view = MemoView.Create(task);

        Assert.Equal(expected, view.ShouldShowButtons(editing));
    }

    /// <summary>
    /// 既存の下書きを開き、1文字足してから消して元の下書きへ戻したとき、ボタンが出続けることを確かめる（レビュー R-003 の再現条件）。
    /// 以前は、下書きを優先した値と比べていたため、元の下書きへ戻すとボタンが消えた。
    /// </summary>
    [Fact]
    public void 既存の下書きへ戻しても_保存と破棄のボタンは消えない()
    {
        var board = new TaskBoard(clock);
        TaskItem task = board.AddTask("タスク");
        task.Memo.Edit("確定済み");
        task.Memo.Commit();
        task.Memo.Edit("下書き");

        MemoView view = MemoView.Create(task);

        Assert.True(view.ShouldShowButtons("下書き"));
        Assert.True(view.ShouldShowButtons("下書きx"));
        Assert.True(view.ShouldShowButtons("下書き"));
    }
    /// <summary>
    /// 開いた直後（まだ何も出していない）は、欄が空でも、利用者の入力とは見なさず、書き換えてよいことを確かめる。
    /// 以前の判定は、欄が空で窓口の値と違うことを、利用者の入力と取り違えて、開いた直後に確定済みの本文を出せなかった。
    /// </summary>
    /// <param name="fieldText">いま欄にある文字。</param>
    [Theory]
    [InlineData("")]
    [InlineData("何か書いてある")]
    public void 開いた直後は_欄の文字によらず_書き換えてよい(string fieldText)
    {
        Assert.True(MemoView.CanOverwriteField(fieldText, lastShownText: null));
    }

    /// <summary>
    /// 欄の文字が、最後に出した文字のままなら、利用者は触っていないので、書き換えてよいことを確かめる。
    /// </summary>
    [Fact]
    public void 最後に出した文字のままなら_書き換えてよい()
    {
        Assert.True(MemoView.CanOverwriteField("出した文字", lastShownText: "出した文字"));
    }

    /// <summary>
    /// 欄の文字が、最後に出した文字から変わっていれば、利用者が編集したので、書き換えてはならないことを確かめる。
    /// 古い保存の完了後の再描画が、開き直したあとの新しい入力を消す回帰（レビュー R-002 の再回帰）の再現条件。
    /// </summary>
    [Theory]
    [InlineData("A typed after reopen", "A captured before reopen")]
    [InlineData("", "出した文字")]
    public void 最後に出した文字から変わっていれば_書き換えてはならない(string fieldText, string lastShown)
    {
        Assert.False(MemoView.CanOverwriteField(fieldText, lastShown));
    }
}
