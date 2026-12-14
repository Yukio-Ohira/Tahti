using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>ドラッグによる移動の可否と、表示ごとの並び替えの規則を確かめる。</summary>
public sealed class RelativeMoveTests
{
    /// <summary>前・後への挿入を上向き・下向きの両方で行い、ほかのタスクの前後を保つ。</summary>
    [Theory]
    [InlineData(3, 1, true, "A,D,B,C")]
    [InlineData(0, 2, true, "B,A,C,D")]
    [InlineData(3, 1, false, "A,B,D,C")]
    [InlineData(0, 2, false, "B,C,A,D")]
    public void 優先順では動かしたタスクだけを指定した前後へ入れる(int from, int target, bool before, string expected)
    {
        var board = new TaskBoard(TimeProvider.System);
        TaskItem[] tasks = [board.AddTask("A", "案件A"), board.AddTask("B", "案件B"), board.AddTask("C"), board.AddTask("D")];

        Assert.True(board.CanMoveRelative(tasks[from], tasks[target], ListViewMode.Priority));
        Assert.True(board.MoveRelative(tasks[from], tasks[target], ListViewMode.Priority, before));

        Assert.Equal(expected.Split(','), board.OrderedItems.Select(task => task.Title));
        Assert.Equal("案件A", tasks[0].Project);
        Assert.Equal("案件B", tasks[1].Project);
    }

    /// <summary>未分類も同じ案件として扱い、保留を含めて案件の枠内でだけ動かす。</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("案件A")]
    public void 案件ごとでは他案件の位置と見出し順を保ち_保留も動かせる(string? project)
    {
        var board = new TaskBoard(TimeProvider.System);
        TaskItem a = board.AddTask("A", project);
        TaskItem x = board.AddTask("X", "案件B");
        TaskItem b = board.AddTask("B", project);
        TaskItem y = board.AddTask("Y", "案件B");
        TaskItem c = board.AddTask("C", project);
        board.Hold(c);

        Assert.True(board.MoveRelative(c, a, ListViewMode.ByProject, before: true));
        Assert.Equal<TaskItem>([c, x, a, y, b], board.OrderedItems);
        Assert.Equal([project, "案件B"], board.GroupByProject().Select(group => group.Project));
        Assert.Equal(TaskState.OnHold, c.State);

        Assert.True(board.MoveRelative(c, b, ListViewMode.ByProject, before: false));
        Assert.Equal<TaskItem>([a, x, b, y, c], board.OrderedItems);
        Assert.Equal([project, "案件B"], board.GroupByProject().Select(group => group.Project));
    }

    /// <summary>自分自身、履歴、別の一覧、別案件、不明な表示は移動先にできない。</summary>
    [Fact]
    public void 移動できない組み合わせは判定と更新の両方で拒否し_一覧を変えない()
    {
        var board = new TaskBoard(TimeProvider.System);
        TaskItem a = board.AddTask("A", "案件A");
        TaskItem b = board.AddTask("B", "案件B");
        TaskItem completed = board.AddTask("完了");
        TaskItem cancelled = board.AddTask("中止");
        board.Complete(completed);
        board.Cancel(cancelled);
        var otherBoard = new TaskBoard(TimeProvider.System);
        TaskItem outsider = otherBoard.AddTask("別の一覧");

        (TaskItem Moved, TaskItem Target, ListViewMode View)[] rejected =
        [
            (a, a, ListViewMode.Priority),
            (a, completed, ListViewMode.Priority),
            (completed, a, ListViewMode.Priority),
            (a, cancelled, ListViewMode.Priority),
            (cancelled, a, ListViewMode.Priority),
            (a, outsider, ListViewMode.Priority),
            (outsider, a, ListViewMode.Priority),
            (a, b, ListViewMode.ByProject),
            (a, b, (ListViewMode)999),
        ];
        foreach ((TaskItem moved, TaskItem target, ListViewMode view) in rejected)
        {
            Assert.False(board.CanMoveRelative(moved, target, view));
            Assert.False(board.MoveRelative(moved, target, view, before: true));
            Assert.False(board.MoveRelative(moved, target, view, before: false));
        }

        Assert.Equal<TaskItem>([a, b], board.OrderedItems);
    }

    /// <summary>表示の中で、すでに対象のすぐ前後にある場合は変更なしとする。</summary>
    [Theory]
    [InlineData(ListViewMode.Priority)]
    [InlineData(ListViewMode.ByProject)]
    public void 表示内ですでに隣接した位置への移動は変更なしになる(ListViewMode view)
    {
        var board = new TaskBoard(TimeProvider.System);
        TaskItem a = board.AddTask("A", "案件A");
        if (view == ListViewMode.ByProject)
        {
            board.AddTask("間にある別案件", "案件B");
        }

        TaskItem b = board.AddTask("B", "案件A");
        TaskItem[] original = board.OrderedItems.ToArray();

        Assert.False(board.MoveRelative(a, b, view, before: true));
        Assert.False(board.MoveRelative(b, a, view, before: false));
        Assert.Equal<TaskItem>(original, board.OrderedItems);
    }
}
