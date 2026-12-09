using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// 操作のあとに、一覧の行をどう更新するか（<see cref="RowChangeRule"/>）を確かめる（レビュー R-004）。
/// 期限や案件の変更は、その行だけを更新し、一覧全体の並びを作り直さないことを確かめる。
/// </summary>
public sealed class RowChangeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 9, 0, 0, TimeSpan.FromHours(9));
    private static readonly DateOnly Today = new(2026, 12, 9);

    // 日本時間（+09:00）。実行する環境のタイムゾーンに左右されないよう、固定のオフセットで作る
    private static readonly TimeZoneInfo Jst = TimeZoneInfo.CreateCustomTimeZone("JST", TimeSpan.FromHours(9), "JST", "JST");

    private readonly FixedTimeProvider clock = new(Now);

    /// <summary>
    /// 期限だけが変わったとき、並びは変わらず、その行だけが更新されることを確かめる（R-004）。
    /// </summary>
    [Fact]
    public void 期限だけが変わったときは_並びを変えずにその行だけ更新する()
    {
        var board = new TaskBoard(clock);
        TaskItem a = board.AddTask("一件目");
        TaskItem b = board.AddTask("二件目");
        ListScreenModel before = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);

        board.SetDueDate(a, new DateOnly(2026, 12, 20));
        ListScreenModel after = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);

        RowChange change = RowChangeRule.Between(before, after);

        Assert.False(change.RebuildList);
        Assert.Equal([a.Id], change.UpdatedIds);
        Assert.Equal(new[] { a.Id, b.Id }, after.Rows.Select(row => row.Id));
    }

    /// <summary>
    /// 並びが変わる操作（上へ、など）は、一覧を作り直す判断になることを確かめる。
    /// </summary>
    [Fact]
    public void 並びが変わるときは_一覧を作り直す()
    {
        var board = new TaskBoard(clock);
        TaskItem a = board.AddTask("一件目");
        TaskItem b = board.AddTask("二件目");
        ListScreenModel before = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);

        board.MoveUp(b);
        ListScreenModel after = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);

        Assert.True(RowChangeRule.Between(before, after).RebuildList);
        Assert.Equal(new[] { b.Id, a.Id }, after.Rows.Select(row => row.Id));
    }

    /// <summary>
    /// 行が増えたり減ったりする操作（入力、完了、中止）は、一覧を作り直すことを確かめる。
    /// </summary>
    [Fact]
    public void 行が増減するときは_一覧を作り直す()
    {
        var board = new TaskBoard(clock);
        TaskItem a = board.AddTask("一件目");
        ListScreenModel before = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);

        board.Complete(a);
        ListScreenModel after = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);

        Assert.True(RowChangeRule.Between(before, after).RebuildList);
    }

    /// <summary>
    /// 何も変わらなかったときは、更新する行がないことを確かめる。
    /// </summary>
    [Fact]
    public void 何も変わらなければ更新する行はない()
    {
        var board = new TaskBoard(clock);
        board.AddTask("一件目");
        ListScreenModel before = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);
        ListScreenModel after = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);

        RowChange change = RowChangeRule.Between(before, after);

        Assert.False(change.RebuildList);
        Assert.Empty(change.UpdatedIds);
    }

    /// <summary>
    /// 案件だけが変わったときは、その行を更新することを確かめる（案件ごとの表示では見出しが変わるため、作り直しになる）。
    /// </summary>
    [Fact]
    public void 優先順の表示で案件だけが変わったときは_その行だけ更新する()
    {
        var board = new TaskBoard(clock);
        TaskItem a = board.AddTask("一件目");
        ListScreenModel before = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);

        board.AssignProject(a, "案件A");
        ListScreenModel after = ListScreenModel.Create(board, ListViewMode.Priority, Today, Jst);

        RowChange change = RowChangeRule.Between(before, after);

        Assert.False(change.RebuildList);
        Assert.Equal([a.Id], change.UpdatedIds);
    }

    /// <summary>
    /// 案件ごとの表示で、同じ案件の中の並びが変わったときは、一覧を作り直すことを確かめる（レビュー R-006）。
    /// 見出しの数が同じでも、行の順が変われば作り直す。
    /// </summary>
    [Fact]
    public void 案件ごとの表示で_同じ案件の中の並びが変わったら_作り直す()
    {
        var board = new TaskBoard(clock);
        TaskItem first = board.AddTask("一件目", "案件A");
        TaskItem second = board.AddTask("二件目", "案件A");
        ListScreenModel before = ListScreenModel.Create(board, ListViewMode.ByProject, Today, Jst);

        board.MoveUpInProject(second);
        ListScreenModel after = ListScreenModel.Create(board, ListViewMode.ByProject, Today, Jst);

        Assert.True(RowChangeRule.Between(before, after).RebuildList);
        Assert.Equal(new[] { second.Id, first.Id }, after.Groups[0].Rows.Select(row => row.Id));
    }

    /// <summary>
    /// 案件ごとの表示で、見出しの中の行が減ったときは、一覧を作り直すことを確かめる（レビュー R-006）。
    /// 見出しの数は同じでも、行の数が変わる。
    /// </summary>
    [Fact]
    public void 案件ごとの表示で_見出しの中の行が減ったら_作り直す()
    {
        var board = new TaskBoard(clock);
        TaskItem first = board.AddTask("一件目", "案件A");
        board.AddTask("二件目", "案件A");
        ListScreenModel before = ListScreenModel.Create(board, ListViewMode.ByProject, Today, Jst);

        board.Complete(first);
        ListScreenModel after = ListScreenModel.Create(board, ListViewMode.ByProject, Today, Jst);

        Assert.True(RowChangeRule.Between(before, after).RebuildList);
    }

    /// <summary>
    /// 案件ごとの表示で、見出しの名前が変わったときは、一覧を作り直すことを確かめる（レビュー R-006）。
    /// 行の識別子と数は同じでも、見出しが変わる。
    /// </summary>
    [Fact]
    public void 案件ごとの表示で_見出しの名前が変わったら_作り直す()
    {
        var board = new TaskBoard(clock);
        TaskItem a = board.AddTask("一件目", "案件A");
        ListScreenModel before = ListScreenModel.Create(board, ListViewMode.ByProject, Today, Jst);

        board.AssignProject(a, "案件B");
        ListScreenModel after = ListScreenModel.Create(board, ListViewMode.ByProject, Today, Jst);

        Assert.True(RowChangeRule.Between(before, after).RebuildList);
    }

    /// <summary>
    /// 案件ごとの表示で、期限だけが変わったときは、その行だけ更新することを確かめる（見出しと並びは変わらない）。
    /// </summary>
    [Fact]
    public void 案件ごとの表示で_期限だけが変わったら_その行だけ更新する()
    {
        var board = new TaskBoard(clock);
        TaskItem a = board.AddTask("一件目", "案件A");
        TaskItem b = board.AddTask("二件目", "案件A");
        ListScreenModel before = ListScreenModel.Create(board, ListViewMode.ByProject, Today, Jst);

        board.SetDueDate(b, new DateOnly(2026, 12, 20));
        ListScreenModel after = ListScreenModel.Create(board, ListViewMode.ByProject, Today, Jst);

        RowChange change = RowChangeRule.Between(before, after);

        Assert.False(change.RebuildList);
        Assert.Equal([b.Id], change.UpdatedIds);
    }
}
