using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// <see cref="TaskBoard"/> の操作を、要件2.2、2.3、3章、4章に沿って確かめる。
/// 状態と優先順が、操作のたびに整合していることを確かめる。
/// </summary>
public sealed class TaskBoardTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.FromHours(9));

    // 日本時間（+09:00）。実行する環境のタイムゾーンに左右されないよう、固定のオフセットで作る
    private static readonly TimeZoneInfo Jst = TimeZoneInfo.CreateCustomTimeZone("JST", TimeSpan.FromHours(9), "JST", "JST");

    private readonly FixedTimeProvider clock = new(Now);

    /// <summary>
    /// 新しい入力は、本文が必要で、優先順の末尾に加わることを確かめる（要件2.3）。
    /// </summary>
    [Fact]
    public void 新しい入力は本文が必要で_優先順の末尾に加わる()
    {
        var board = new TaskBoard(clock);
        TaskItem first = board.AddTask("見積書の金額を最終確認する", "案件A");
        TaskItem second = board.AddTask("経費精算を出す");

        Assert.Equal<TaskItem>([first, second], board.OrderedItems);
        Assert.Null(second.Project);
        Assert.Throws<ArgumentException>(() => board.AddTask("   "));
        Assert.Equal(2, board.OrderedItems.Count);
    }

    /// <summary>
    /// 次へ進める操作は、状態に応じて、着手、完了、再開になることを確かめる（要件2.2、3章）。
    /// 着手しても、優先順の位置は変わらない。
    /// </summary>
    [Fact]
    public void 次へ進める操作は状態に応じて着手と完了と再開になる()
    {
        var board = new TaskBoard(clock);
        TaskItem task = board.AddTask("設計レビューの指摘を取りまとめる");

        board.AdvanceNext(task);
        Assert.Equal(TaskState.InProgress, task.State);
        Assert.Equal<TaskItem>([task], board.OrderedItems);

        board.AdvanceNext(task);
        Assert.Equal(TaskState.Completed, task.State);
        Assert.Empty(board.OrderedItems);
    }

    /// <summary>
    /// 保留のタスクの次の操作は「再開」で、再開すると保留前の状態に戻ることを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 保留の次の操作は再開で_保留前の状態に戻る()
    {
        var board = new TaskBoard(clock);
        TaskItem task = board.AddTask("先方から回答が来たら、契約書のドラフトを送り返す");
        board.Start(task);
        board.Hold(task);

        board.AdvanceNext(task);

        Assert.Equal(TaskState.InProgress, task.State);
        Assert.Equal<TaskItem>([task], board.OrderedItems);
    }

    /// <summary>
    /// 保留のタスクは、直接完了できず、一覧の次の操作としても完了は出ないことを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 保留からは直接完了できず_優先順も変わらない()
    {
        var board = new TaskBoard(clock);
        TaskItem first = board.AddTask("一件目");
        TaskItem held = board.AddTask("保留");
        board.Hold(held);

        Assert.Throws<InvalidTaskTransitionException>(() => board.Complete(held));
        Assert.Equal<TaskItem>([first, held], board.OrderedItems);
        Assert.Equal(TaskState.OnHold, held.State);
    }

    /// <summary>
    /// 完了と中止は、状態と優先順を組で変え、ほかのタスクの順は変えないことを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 完了と中止は状態と優先順を組で変えて_他の順は変えない()
    {
        var board = new TaskBoard(clock);
        TaskItem a = board.AddTask("A");
        TaskItem b = board.AddTask("B");
        TaskItem c = board.AddTask("C");

        board.Complete(b);
        Assert.Equal<TaskItem>([a, c], board.OrderedItems);
        Assert.Equal(TaskState.Completed, b.State);

        board.Cancel(c);
        Assert.Equal<TaskItem>([a], board.OrderedItems);
        Assert.Equal(TaskState.Cancelled, c.State);
    }

    /// <summary>
    /// 履歴から一覧へ戻すと、優先順の末尾に加わることを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 一覧へ戻すと優先順の末尾に加わる()
    {
        var board = new TaskBoard(clock);
        TaskItem a = board.AddTask("A");
        TaskItem b = board.AddTask("B");
        board.Complete(a);

        board.Restore(a);

        Assert.Equal<TaskItem>([b, a], board.OrderedItems);
        Assert.Equal(TaskState.NotStarted, a.State);
    }

    /// <summary>
    /// 案件を割り当てても、優先順の位置は変わらないことを確かめる（要件2.3）。
    /// </summary>
    [Fact]
    public void 案件を割り当てても優先順の位置は変わらない()
    {
        var board = new TaskBoard(clock);
        TaskItem first = board.AddTask("一件目");
        TaskItem second = board.AddTask("二件目");

        board.AssignProject(second, "案件B");
        board.AssignProject(first, "案件A");

        Assert.Equal<TaskItem>([first, second], board.OrderedItems);
    }

    /// <summary>
    /// 優先順の表示と、案件ごとの表示の両方の操作が、一覧の中で整合していることを確かめる（要件2.2）。
    /// </summary>
    [Fact]
    public void 優先順と案件ごとの並べ替えは一覧の中で整合する()
    {
        var board = new TaskBoard(clock);
        TaskItem estimate = board.AddTask("見積書", "案件A");
        TaskItem review = board.AddTask("設計レビュー", "案件B");
        TaskItem contract = board.AddTask("契約書", "案件A");

        Assert.True(board.MoveUpInProject(contract));
        Assert.Equal<TaskItem>([contract, review, estimate], board.OrderedItems);

        Assert.True(board.MoveDown(contract));
        Assert.Equal<TaskItem>([review, contract, estimate], board.OrderedItems);
    }

    /// <summary>
    /// 一覧の下端の件数が、操作の後も正しいことを確かめる（要件2.2）。
    /// </summary>
    [Fact]
    public void 下端の件数は操作のたびに正しい()
    {
        var board = new TaskBoard(clock);
        TaskItem a = board.AddTask("A");
        TaskItem b = board.AddTask("B");
        board.Start(a);
        Assert.Equal(new ListFooter(1, 0), board.Footer(new DateOnly(2026, 12, 2), Jst));

        board.Complete(a);
        Assert.Equal(new ListFooter(0, 1), board.Footer(new DateOnly(2026, 12, 2), Jst));
        Assert.Single(board.OrderedItems);
        Assert.Equal(b, board.OrderedItems[0]);
    }

    /// <summary>
    /// 期限の表示は、一覧の規則（DueDateFormatter）に従うことを確かめる。
    /// </summary>
    [Fact]
    public void 期限の表示は一覧の規則に従う()
    {
        var board = new TaskBoard(clock);
        TaskItem task = board.AddTask("見積書");

        Assert.Null(board.DueText(task, new DateOnly(2026, 12, 2)));

        board.SetDueDate(task, new DateOnly(2026, 12, 1));
        Assert.Equal("12/01", board.DueText(task, new DateOnly(2026, 12, 2)));
    }

    /// <summary>
    /// 一覧にないタスクへの操作は、拒否することを確かめる。
    /// </summary>
    [Fact]
    public void 一覧にないタスクへの操作は拒否する()
    {
        var board = new TaskBoard(clock);
        var outsider = new TaskItem(clock);

        Assert.Throws<ArgumentException>(() => board.Start(outsider));
        Assert.Throws<ArgumentException>(() => board.AssignProject(outsider, "案件A"));
    }

    /// <summary>
    /// 保存した内容から一覧を作るとき、整合しないものは拒否することを確かめる。
    /// 一覧に出るタスクが優先順にない、履歴のタスクが優先順にある、識別子が重複する、を含む。
    /// </summary>
    [Fact]
    public void 整合しない内容から一覧は作れない()
    {
        var listed = new TaskItem(clock);
        var completed = new TaskItem(clock);
        completed.Complete();

        // 一覧に出るタスクが優先順にない
        Assert.Throws<ArgumentException>(() => TaskBoard.From([listed, completed], [], clock));
        // 履歴のタスクが優先順にある
        Assert.Throws<ArgumentException>(() => TaskBoard.From([listed, completed], [listed, completed], clock));
        // 識別子が重複する
        Assert.Throws<ArgumentException>(() => TaskBoard.From([listed, listed], [listed], clock));
        // 優先順のタスクが、すべてのタスクにない
        var outside = new TaskItem(clock);
        Assert.Throws<ArgumentException>(() => TaskBoard.From([listed], [listed, outside], clock));
    }

    /// <summary>
    /// 優先順のタスクが、識別子は同じでも、全タスクの中のものとは別のインスタンスであるとき、拒否することを確かめる（R-001）。
    /// 受理すると、表示した行への操作が「この一覧にない」で失敗し、一覧が操作できなくなる。
    /// </summary>
    [Fact]
    public void 優先順が識別子の同じ別インスタンスだと_一覧は作れない()
    {
        var task = new TaskItem(clock);
        TaskItem copy = TaskItem.FromSnapshot(task.ToSnapshot(), clock);

        Assert.Equal(task.Id, copy.Id);
        Assert.Throws<ArgumentException>(() => TaskBoard.From([task], [copy], clock));
    }

    /// <summary>
    /// 優先順に、同じ識別子のタスクが2つあるとき、拒否することを確かめる（R-001）。
    /// 受理すると、1つのタスクが2行で表示される。
    /// </summary>
    [Fact]
    public void 優先順に識別子の重複があると_一覧は作れない()
    {
        var task = new TaskItem(clock);
        TaskItem copy = TaskItem.FromSnapshot(task.ToSnapshot(), clock);

        Assert.Throws<ArgumentException>(() => TaskBoard.From([task], [task, copy], clock));
    }

    /// <summary>
    /// 優先順に、同じインスタンスが2回あるとき、拒否することを確かめる。
    /// </summary>
    [Fact]
    public void 優先順に同じインスタンスが2回あると_一覧は作れない()
    {
        var task = new TaskItem(clock);

        Assert.Throws<ArgumentException>(() => TaskBoard.From([task], [task, task], clock));
    }

    /// <summary>
    /// 一覧を作れたとき、優先順のどの行に対しても、操作が成功することを確かめる。
    /// 作れた一覧は、表示した行を操作できなければならない（R-001 の本質）。
    /// </summary>
    [Fact]
    public void 作れた一覧は_表示した行のどれにも操作できる()
    {
        var first = new TaskItem(clock);
        var second = new TaskItem(clock);
        var done = new TaskItem(clock);
        done.Complete();
        TaskBoard board = TaskBoard.From([first, second, done], [first, second], clock);

        foreach (TaskItem row in board.OrderedItems)
        {
            board.AssignProject(row, "案件A");
            board.AdvanceNext(row);
        }

        Assert.All(board.OrderedItems, row => Assert.Equal(TaskState.InProgress, row.State));
        Assert.All(board.OrderedItems, row => Assert.Contains(row, board.Tasks));
    }

    /// <summary>
    /// 整合した内容から一覧を作れ、保存した順序のまま戻ることを確かめる。
    /// </summary>
    [Fact]
    public void 整合した内容から一覧を作れる()
    {
        var first = new TaskItem(clock);
        var second = new TaskItem(clock);
        var done = new TaskItem(clock);
        done.Complete();

        TaskBoard board = TaskBoard.From([first, second, done], [second, first], clock);

        Assert.Equal<TaskItem>([second, first], board.OrderedItems);
        Assert.Equal(3, board.Tasks.Count);
    }

    /// <summary>
    /// 一覧の複製は、元と同じ内容（状態、本文、案件、期限、並び、履歴）を持つことを確かめる。
    /// </summary>
    [Fact]
    public void 複製は元と同じ内容を持つ()
    {
        var board = new TaskBoard(clock);
        TaskItem first = board.AddTask("一件目", "案件A");
        TaskItem second = board.AddTask("二件目");
        TaskItem done = board.AddTask("完了したもの", "案件B");
        board.SetDueDate(first, new DateOnly(2026, 12, 10));
        board.Start(first);
        board.Hold(second);
        board.Complete(done);

        TaskBoard copy = board.Clone();

        Assert.Equal(board.Tasks.Select(task => task.ToSnapshot()), copy.Tasks.Select(task => task.ToSnapshot()));
        Assert.Equal(board.OrderedItems.Select(task => task.Id), copy.OrderedItems.Select(task => task.Id));
        Assert.Equal(3, copy.Tasks.Count);
        Assert.Equal(2, copy.OrderedItems.Count);
    }

    /// <summary>
    /// 一覧の複製は、元とは別のインスタンスで、片方に操作しても、もう片方は変わらないことを確かめる。
    /// 保存を試す操作を複製に行い、保存に失敗したときに、元の一覧をそのまま残すために使う。
    /// </summary>
    [Fact]
    public void 複製への操作は元に影響せず_元への操作も複製に影響しない()
    {
        var board = new TaskBoard(clock);
        TaskItem first = board.AddTask("一件目");
        board.AddTask("二件目");

        TaskBoard copy = board.Clone();
        TaskItem copiedFirst = copy.OrderedItems[0];
        Assert.NotSame(first, copiedFirst);
        Assert.Equal(first.Id, copiedFirst.Id);

        // 複製への操作は、元に影響しない
        copy.Start(copiedFirst);
        copy.AddTask("複製だけの三件目");
        Assert.Equal(TaskState.NotStarted, first.State);
        Assert.Equal(2, board.OrderedItems.Count);

        // 元への操作は、複製に影響しない
        board.Hold(board.OrderedItems[1]);
        Assert.Equal(TaskState.NotStarted, copy.OrderedItems[1].State);
        Assert.Equal(3, copy.OrderedItems.Count);
    }

    /// <summary>
    /// 一覧の複製は、複製の中のタスクで操作でき、優先順の規則を保つことを確かめる。
    /// </summary>
    [Fact]
    public void 複製は整合した一覧として操作できる()
    {
        var board = new TaskBoard(clock);
        board.AddTask("A", "案件A");
        board.AddTask("B", "案件B");
        board.AddTask("C", "案件A");

        TaskBoard copy = board.Clone();
        TaskItem last = copy.OrderedItems[2];

        Assert.True(copy.MoveUp(last));
        copy.AdvanceNext(copy.OrderedItems[0]);
        copy.Complete(copy.OrderedItems[0]);

        Assert.Equal(2, copy.OrderedItems.Count);
        Assert.All(copy.OrderedItems, task => Assert.Contains(task, copy.Tasks));
    }
}
