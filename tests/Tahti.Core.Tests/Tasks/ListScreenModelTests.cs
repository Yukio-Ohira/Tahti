using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// 一覧の画面に渡す表示モデル（<see cref="ListScreenModel"/>）が、要件2.2、2.3に沿って作られることを確かめる。
/// 画面は、このモデルを表示して操作を呼ぶだけにし、並びや件数を自分で計算しないことを前提にする。
/// </summary>
public sealed class ListScreenModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.FromHours(9));
    private static readonly DateOnly Today = new(2026, 12, 2);

    // 日本時間（+09:00）。実行する環境のタイムゾーンに左右されないよう、固定のオフセットで作る
    private static readonly TimeZoneInfo Jst = TimeZoneInfo.CreateCustomTimeZone("JST", TimeSpan.FromHours(9), "JST", "JST");

    private readonly FixedTimeProvider clock = new(Now);

    /// <summary>
    /// 優先順の表示は、一覧に出るタスクを、優先順のまま1列で並べ、各行に案件名を持つことを確かめる（要件2.2）。
    /// </summary>
    [Fact]
    public void 優先順の表示は_案件をまたいだ1列で_行に案件名を持つ()
    {
        var board = new TaskBoard(clock);
        TaskItem estimate = board.AddTask("見積書の金額を最終確認する", "案件A");
        TaskItem review = board.AddTask("設計レビューの指摘を取りまとめる", "案件B");
        TaskItem contract = board.AddTask("契約書のドラフトを送る", "案件A");

        ListScreenModel model = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);

        Assert.Equal(ListViewMode.Priority, model.View);
        Assert.Equal([estimate.Id, review.Id, contract.Id], model.Rows.Select(row => row.Id));
        Assert.Equal(["案件A", "案件B", "案件A"], model.Rows.Select(row => row.ProjectName));
        Assert.Empty(model.Groups);
    }

    /// <summary>
    /// 案件ごとの表示は、案件の見出しの下に、その案件のタスクを優先順で並べることを確かめる（要件2.2）。
    /// 案件の並びは、その案件で最も上のタスクの位置で決まる。行には案件名を持たない。
    /// </summary>
    [Fact]
    public void 案件ごとの表示は_見出しの下に優先順で並び_行に案件名を持たない()
    {
        var board = new TaskBoard(clock);
        TaskItem estimate = board.AddTask("見積書", "案件A");
        TaskItem review = board.AddTask("設計レビュー", "案件B");
        TaskItem contract = board.AddTask("契約書", "案件A");

        ListScreenModel model = ListScreenModel.Create(board, ListViewMode.ByProject, Today, Jst);

        Assert.Equal(["案件A", "案件B"], model.Groups.Select(group => group.Title));
        Assert.Equal([estimate.Id, contract.Id], model.Groups[0].Rows.Select(row => row.Id));
        Assert.Equal([review.Id], model.Groups[1].Rows.Select(row => row.Id));
        Assert.Equal(2, model.Groups[0].Count);
        Assert.Equal(1, model.Groups[1].Count);
        Assert.Empty(model.Rows);
    }

    /// <summary>
    /// 未分類のタスクは「未分類」の見出しにまとめ、ほかの案件と同じ規則で並ぶことを確かめる（要件2.2）。
    /// 行の案件名の欄には「未分類」と出す（要件2.2）。
    /// </summary>
    [Fact]
    public void 未分類は_未分類の見出しにまとめ_行の案件名にも未分類と出す()
    {
        var board = new TaskBoard(clock);
        TaskItem unclassified = board.AddTask("経費精算を出す");
        TaskItem estimate = board.AddTask("見積書", "案件A");

        ListScreenModel byProject = ListScreenModel.Create(board, ListViewMode.ByProject, Today, Jst);
        ListScreenModel byOrder = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);

        Assert.Equal(["未分類", "案件A"], byProject.Groups.Select(group => group.Title));
        Assert.Equal([unclassified.Id], byProject.Groups[0].Rows.Select(row => row.Id));
        Assert.Equal(["未分類", "案件A"], byOrder.Rows.Select(row => row.ProjectName));
        Assert.Equal(estimate.Id, byOrder.Rows[1].Id);
    }

    /// <summary>
    /// 行の状態は、状態の名前（着手前・着手中・保留）と、次へ進める操作を持つことを確かめる（要件2.2、3章）。
    /// 次の操作は、着手前は着手、着手中は完了、保留は再開。
    /// </summary>
    [Fact]
    public void 行は状態名と次の操作を持つ()
    {
        var board = new TaskBoard(clock);
        TaskItem notStarted = board.AddTask("着手前");
        TaskItem inProgress = board.AddTask("着手中");
        TaskItem onHold = board.AddTask("保留");
        board.Start(inProgress);
        board.Hold(onHold);

        ListScreenModel model = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);

        Assert.Equal(["着手前", "着手中", "保留"], model.Rows.Select(row => row.StateName));
        Assert.Equal([TaskTransition.Start, TaskTransition.Complete, TaskTransition.Resume], model.Rows.Select(row => row.NextAction));
        Assert.Equal(notStarted.Id, model.Rows[0].Id);
    }

    /// <summary>
    /// 期限は、設定したときだけ表示の文字列を持ち、設定していなければ null であることを確かめる（要件2.2）。
    /// 切れたかどうかの言葉は付けない（B1）。
    /// </summary>
    [Fact]
    public void 期限は設定したときだけ表示する()
    {
        var board = new TaskBoard(clock);
        TaskItem withDue = board.AddTask("期限のある本文");
        board.SetDueDate(withDue, new DateOnly(2026, 12, 1));
        TaskItem withoutDue = board.AddTask("期限のない本文");

        ListScreenModel model = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);

        Assert.Equal("12/01", model.Rows[0].DueText);
        Assert.Null(model.Rows[1].DueText);
        Assert.Equal(withoutDue.Id, model.Rows[1].Id);
    }

    /// <summary>
    /// 行の本文と、件数（着手中、今週の完了）を、画面に渡す値として持つことを確かめる（要件2.2）。
    /// 完了したタスクは一覧に出ない。今週の完了は下端の件数に数える。
    /// </summary>
    [Fact]
    public void 本文と下端の件数を持ち_完了は一覧に出ない()
    {
        var board = new TaskBoard(clock);
        TaskItem first = board.AddTask("見積書の金額を最終確認する");
        TaskItem done = board.AddTask("完了したもの");
        board.Start(first);
        board.Complete(done);

        ListScreenModel model = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);

        Assert.Equal("見積書の金額を最終確認する", model.Rows[0].Title);
        Assert.Single(model.Rows);
        Assert.Equal(new ListFooter(InProgressCount: 1, CompletedThisWeekCount: 1), model.Footer);
    }

    /// <summary>
    /// 行の上へ・下へ（優先順全体、案件内）の可否を、一覧の中の位置で持つことを確かめる（要件2.2）。
    /// 先頭の行は「上へ」を持たず、末尾の行は「下へ」を持たない。
    /// </summary>
    [Fact]
    public void 上へ下への可否は_一覧の中の位置で決まる()
    {
        var board = new TaskBoard(clock);
        TaskItem a = board.AddTask("A", "案件A");
        TaskItem b = board.AddTask("B", "案件B");
        TaskItem c = board.AddTask("C", "案件A");

        ListScreenModel model = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);

        Assert.False(model.Rows[0].CanMoveUp);
        Assert.True(model.Rows[0].CanMoveDown);
        Assert.True(model.Rows[1].CanMoveUp);
        Assert.True(model.Rows[1].CanMoveDown);
        Assert.True(model.Rows[2].CanMoveUp);
        Assert.False(model.Rows[2].CanMoveDown);

        // 案件ごとの表示では、同じ案件の中で上下が決まる。案件Aの先頭 A は上へ動かせない
        ListScreenModel byProject = ListScreenModel.Create(board, ListViewMode.ByProject, Today, Jst);
        ListRow projectA = byProject.Groups[0].Rows[0];
        ListRow projectC = byProject.Groups[0].Rows[1];
        Assert.Equal(a.Id, projectA.Id);
        Assert.False(projectA.CanMoveUpInProject);
        Assert.True(projectA.CanMoveDownInProject);
        Assert.True(projectC.CanMoveUpInProject);
        Assert.False(projectC.CanMoveDownInProject);
        Assert.Equal(b.Id, byProject.Groups[1].Rows[0].Id);
    }

    /// <summary>
    /// 表示モデルは、その時点の一覧の写しであり、後から変えても既存のモデルは変わらないことを確かめる。
    /// 画面は、操作のあとに、作り直して描き直す前提である。
    /// </summary>
    [Fact]
    public void 表示モデルは作った時点の写しで_後の操作で変わらない()
    {
        var board = new TaskBoard(clock);
        TaskItem a = board.AddTask("A");
        ListScreenModel before = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);

        board.Start(a);

        Assert.Equal(TaskTransition.Start, before.Rows[0].NextAction);
        Assert.Equal(TaskTransition.Complete, ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst).Rows[0].NextAction);
    }

    /// <summary>
    /// 一覧が空のとき、行も見出しも件数も空（0）になることを確かめる（初回の起動）。
    /// </summary>
    [Fact]
    public void 空の一覧は行も見出しもなく_件数は0()
    {
        var board = new TaskBoard(clock);

        ListScreenModel priority = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);
        ListScreenModel byProject = ListScreenModel.Create(board, ListViewMode.ByProject, Today, Jst);

        Assert.Empty(priority.Rows);
        Assert.Empty(byProject.Groups);
        Assert.Equal(new ListFooter(0, 0), priority.Footer);
    }
}
