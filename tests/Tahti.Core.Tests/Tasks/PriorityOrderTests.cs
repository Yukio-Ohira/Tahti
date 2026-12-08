using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// <see cref="PriorityOrder"/> の並び順の規則を、要件2.2、2.3、3章、4章に沿って確かめる。
/// </summary>
public sealed class PriorityOrderTests
{
    private static readonly DateTimeOffset StartTime = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    private readonly FixedTimeProvider clock = new(StartTime);

    /// <summary>
    /// 案件を指定して、着手前のタスクを作る。
    /// </summary>
    private TaskItem NewTask(string? project = null)
    {
        var task = new TaskItem(clock);
        task.AssignProject(project);
        return task;
    }

    /// <summary>
    /// 与えた順に、タスクを優先順の末尾へ加えた並びを作る。
    /// </summary>
    private static PriorityOrder OrderOf(params TaskItem[] tasks)
    {
        var order = new PriorityOrder();
        foreach (TaskItem task in tasks)
        {
            order.AddToEnd(task);
        }

        return order;
    }

    /// <summary>
    /// 与えた要素の、すべての並び（順列）を返す。
    /// </summary>
    private static IEnumerable<TaskItem[]> Permutations(IReadOnlyList<TaskItem> source)
    {
        if (source.Count == 0)
        {
            yield return [];
            yield break;
        }

        for (int i = 0; i < source.Count; i++)
        {
            int head = i;
            List<TaskItem> rest = source.Where((_, j) => j != head).ToList();
            foreach (TaskItem[] tail in Permutations(rest))
            {
                yield return [source[head], .. tail];
            }
        }
    }

    /// <summary>
    /// 新しく入力したタスクは、優先順の末尾に加わることを確かめる（要件2.3）。
    /// </summary>
    [Fact]
    public void 新しいタスクは優先順の末尾に加わる()
    {
        TaskItem first = NewTask();
        TaskItem second = NewTask();
        TaskItem third = NewTask();

        PriorityOrder order = OrderOf(first, second, third);

        Assert.Equal<TaskItem>(new[] { first, second, third }, order.Items);
    }

    /// <summary>
    /// 一覧に出ない状態のタスクと、すでに並びにあるタスクは、加えられないことを確かめる。
    /// </summary>
    [Fact]
    public void 一覧に出ないタスクと_同じタスクは加えられない()
    {
        TaskItem completed = NewTask();
        completed.Complete();
        var order = new PriorityOrder();

        Assert.Throws<ArgumentException>(() => order.AddToEnd(completed));
        Assert.Empty(order.Items);

        TaskItem listed = NewTask();
        order.AddToEnd(listed);
        Assert.Throws<ArgumentException>(() => order.AddToEnd(listed));
        Assert.Single(order.Items);
    }

    /// <summary>
    /// 完了すると優先順から外れ、ほかのタスクの順は変わらないことを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 完了したタスクは優先順から外れ_他の順は変わらない()
    {
        TaskItem first = NewTask();
        TaskItem second = NewTask();
        TaskItem third = NewTask();
        PriorityOrder order = OrderOf(first, second, third);

        order.Complete(second);

        Assert.Equal<TaskItem>(new[] { first, third }, order.Items);
        Assert.Equal(TaskState.Completed, second.State);
    }

    /// <summary>
    /// 保留中のタスクも、中止すると優先順から外れることを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 保留中に中止したタスクも優先順から外れる()
    {
        TaskItem first = NewTask();
        TaskItem second = NewTask();
        TaskItem third = NewTask();
        PriorityOrder order = OrderOf(first, second, third);
        second.Hold();

        order.Cancel(second);

        Assert.Equal<TaskItem>(new[] { first, third }, order.Items);
        Assert.Equal(TaskState.Cancelled, second.State);
    }

    /// <summary>
    /// 保留のタスクは直接完了できず、完了の操作が失敗しても優先順は変わらないことを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 保留からは直接完了できず_優先順は変わらない()
    {
        TaskItem first = NewTask();
        TaskItem second = NewTask();
        PriorityOrder order = OrderOf(first, second);
        second.Hold();

        Assert.Throws<InvalidTaskTransitionException>(() => order.Complete(second));

        Assert.Equal<TaskItem>(new[] { first, second }, order.Items);
        Assert.Equal(TaskState.OnHold, second.State);
    }

    /// <summary>
    /// 一覧へ戻したタスクは、優先順の末尾に加わることを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 一覧へ戻したタスクは優先順の末尾に加わる()
    {
        TaskItem first = NewTask();
        TaskItem second = NewTask();
        PriorityOrder order = OrderOf(first, second);
        order.Complete(first);
        TaskItem third = NewTask();
        order.AddToEnd(third);

        order.RestoreToEnd(first);

        Assert.Equal<TaskItem>(new[] { second, third, first }, order.Items);
        Assert.Equal(TaskState.NotStarted, first.State);
    }

    /// <summary>
    /// 保留中に中止したタスクは、一覧へ戻すと保留のまま末尾に加わり、再開すると着手中に戻ることを確かめる（要件4章の受け入れ条件）。
    /// 再起動をはさむ確認は、保存の機能を作るときに行う。
    /// </summary>
    [Fact]
    public void 保留中に中止したタスクは_戻すと保留で末尾に加わり_再開すると着手中に戻る()
    {
        TaskItem first = NewTask();
        TaskItem second = NewTask();
        PriorityOrder order = OrderOf(first, second);
        second.Start();
        second.Hold();
        order.Cancel(second);

        order.RestoreToEnd(second);

        Assert.Equal<TaskItem>(new[] { first, second }, order.Items);
        Assert.Equal(TaskState.OnHold, second.State);

        second.Resume();
        Assert.Equal(TaskState.InProgress, second.State);
    }

    /// <summary>
    /// 案件を割り当てても、優先順の中の位置は変わらないことを確かめる（要件2.3）。
    /// </summary>
    [Fact]
    public void 案件を割り当てても優先順の位置は変わらない()
    {
        TaskItem first = NewTask("案件A");
        TaskItem second = NewTask();
        TaskItem third = NewTask("案件B");
        PriorityOrder order = OrderOf(first, second, third);

        second.AssignProject("案件B");
        first.AssignProject("案件B");

        Assert.Equal<TaskItem>(new[] { first, second, third }, order.Items);
    }

    /// <summary>
    /// 優先順の表示で動かすと、動かしたタスクだけが移動先に入ることを確かめる（要件2.2）。
    /// </summary>
    [Fact]
    public void 優先順の表示で動かすと_動かしたタスクだけが移動先に入る()
    {
        TaskItem a = NewTask();
        TaskItem b = NewTask();
        TaskItem c = NewTask();
        TaskItem d = NewTask();
        PriorityOrder order = OrderOf(a, b, c, d);

        order.MoveBefore(d, b);
        Assert.Equal<TaskItem>(new[] { a, d, b, c }, order.Items);

        order.MoveAfter(a, c);
        Assert.Equal<TaskItem>(new[] { d, b, c, a }, order.Items);
    }

    /// <summary>
    /// 行メニューの「上へ」「下へ」は、1つだけ動かし、先頭と末尾では動かさないことを確かめる。
    /// </summary>
    [Fact]
    public void 上へと下へは1つ動き_先頭と末尾では動かない()
    {
        TaskItem a = NewTask();
        TaskItem b = NewTask();
        TaskItem c = NewTask();
        PriorityOrder order = OrderOf(a, b, c);

        Assert.False(order.MoveUp(a));
        Assert.Equal<TaskItem>(new[] { a, b, c }, order.Items);

        Assert.True(order.MoveUp(b));
        Assert.Equal<TaskItem>(new[] { b, a, c }, order.Items);

        Assert.False(order.MoveDown(c));
        Assert.True(order.MoveDown(b));
        Assert.Equal<TaskItem>(new[] { a, b, c }, order.Items);
    }

    /// <summary>
    /// 優先順にないタスクや、同じタスクの前後へは動かせないことを確かめる。
    /// </summary>
    [Fact]
    public void 優先順にないタスクと_同じタスクの前後へは動かせない()
    {
        TaskItem a = NewTask();
        TaskItem b = NewTask();
        TaskItem other = NewTask();
        PriorityOrder order = OrderOf(a, b);

        Assert.Throws<ArgumentException>(() => order.MoveBefore(a, a));
        Assert.Throws<ArgumentException>(() => order.MoveAfter(a, a));
        Assert.Throws<ArgumentException>(() => order.MoveBefore(other, b));
        Assert.Throws<ArgumentException>(() => order.MoveAfter(a, other));
        Assert.Equal<TaskItem>(new[] { a, b }, order.Items);
    }

    /// <summary>
    /// 案件の並びは、その案件で最も優先順が上のタスクの位置で決まり、案件の中は優先順のまま並ぶことを確かめる（要件2.2）。
    /// </summary>
    [Fact]
    public void 案件の並びは_最も優先順が上のタスクの位置で決まる()
    {
        TaskItem a = NewTask("案件A");
        TaskItem b = NewTask("案件B");
        TaskItem c = NewTask("案件A");
        TaskItem d = NewTask(null);
        TaskItem e = NewTask("案件B");
        PriorityOrder order = OrderOf(a, b, c, d, e);

        IReadOnlyList<ProjectGroup> groups = order.GroupByProject();

        Assert.Equal<string?>(["案件A", "案件B", null], groups.Select(g => g.Project));
        Assert.Equal<TaskItem>(new[] { a, c }, groups[0].Tasks);
        Assert.Equal<TaskItem>(new[] { b, e }, groups[1].Tasks);
        Assert.Equal<TaskItem>(new[] { d }, groups[2].Tasks);
    }

    /// <summary>
    /// 未分類も、ほかの案件と同じ規則で並ぶことを確かめる（要件2.2）。
    /// </summary>
    [Fact]
    public void 未分類も_ほかの案件と同じ規則で並ぶ()
    {
        TaskItem d = NewTask(null);
        TaskItem a = NewTask("案件A");
        TaskItem b = NewTask(null);
        PriorityOrder order = OrderOf(d, a, b);

        IReadOnlyList<ProjectGroup> groups = order.GroupByProject();

        Assert.Equal<string?>([null, "案件A"], groups.Select(g => g.Project));
        Assert.Equal<TaskItem>(new[] { d, b }, groups[0].Tasks);
        Assert.Equal<TaskItem>(new[] { a }, groups[1].Tasks);
    }

    /// <summary>
    /// 要件2.2の例を確かめる。案件ごとの表示で動かしても、見出しの順と、ほかの案件のタスクの位置は変わらない。
    /// 優先順は「契約書、設計レビュー、見積書」になる。
    /// </summary>
    [Fact]
    public void 案件の中で動かしても_見出しの順と他の案件の位置は変わらない()
    {
        TaskItem estimate = NewTask("案件A");
        TaskItem review = NewTask("案件B");
        TaskItem contract = NewTask("案件A");
        PriorityOrder order = OrderOf(estimate, review, contract);

        order.MoveBeforeInProject(contract, estimate);

        Assert.Equal<TaskItem>(new[] { contract, review, estimate }, order.Items);
        Assert.Equal<string?>(["案件A", "案件B"], order.GroupByProject().Select(g => g.Project));
    }

    /// <summary>
    /// 案件が違うタスクの間では、案件の中の入れ替えはできないことを確かめる。
    /// </summary>
    [Fact]
    public void 案件が違うタスクの間では_案件の中で動かせない()
    {
        TaskItem a = NewTask("案件A");
        TaskItem b = NewTask("案件B");
        PriorityOrder order = OrderOf(a, b);

        Assert.Throws<ArgumentException>(() => order.MoveBeforeInProject(a, b));
        Assert.Throws<ArgumentException>(() => order.MoveAfterInProject(a, b));
        Assert.Equal<TaskItem>(new[] { a, b }, order.Items);
    }

    /// <summary>
    /// 案件の中の「上へ」「下へ」は、同じ案件の隣のタスクと入れ替わり、案件の先頭と末尾では動かないことを確かめる。
    /// </summary>
    [Fact]
    public void 案件の中の上へと下へは_同じ案件のタスクと入れ替わる()
    {
        TaskItem a = NewTask("案件A");
        TaskItem b = NewTask("案件B");
        TaskItem c = NewTask("案件A");
        PriorityOrder order = OrderOf(a, b, c);

        Assert.True(order.MoveUpInProject(c));
        Assert.Equal<TaskItem>(new[] { c, b, a }, order.Items);

        Assert.False(order.MoveUpInProject(c));

        Assert.True(order.MoveDownInProject(c));
        Assert.Equal<TaskItem>(new[] { a, b, c }, order.Items);

        Assert.False(order.MoveDownInProject(c));
    }

    /// <summary>
    /// 同じ案件のタスクが隣り合っているときも、「上へ」「下へ」は直前・直後の同じ案件のタスクと入れ替わることを確かめる。
    /// 同じ案件の遠くのタスクと入れ替わったり、直前のタスクを飛び越したりしない。
    /// </summary>
    [Fact]
    public void 同じ案件が隣り合っているときも_上へと下へは直前と直後の同じ案件と入れ替わる()
    {
        TaskItem a = NewTask("案件A");
        TaskItem b = NewTask("案件A");
        TaskItem c = NewTask("案件A");
        PriorityOrder order = OrderOf(a, b, c);

        Assert.True(order.MoveUpInProject(c));
        Assert.Equal<TaskItem>(new[] { a, c, b }, order.Items);

        Assert.True(order.MoveDownInProject(a));
        Assert.Equal<TaskItem>(new[] { c, a, b }, order.Items);
    }

    /// <summary>
    /// 案件ごとの入れ替えは、どの並びでも、案件の外の位置と案件の並びを変えないことを、5件のすべての並びで確かめる。
    /// 案件は、A、B、A、未分類、A の5件で、Aの3件の間で入れ替える。
    /// </summary>
    [Fact]
    public void 案件の中の入れ替えは_全ての並びで_案件の外の位置と案件の並びを変えない()
    {
        string?[] projects = ["案件A", "案件B", "案件A", null, "案件A"];
        TaskItem[] tasks = projects.Select(p => NewTask(p)).ToArray();

        int checkedCases = 0;
        foreach (TaskItem[] permutation in Permutations(tasks))
        {
            foreach (TaskItem moved in tasks)
            {
                foreach (TaskItem target in tasks)
                {
                    if (ReferenceEquals(moved, target) || moved.Project != target.Project)
                    {
                        continue;
                    }

                    foreach (bool before in (ReadOnlySpan<bool>)[true, false])
                    {
                        PriorityOrder order = OrderOf(permutation);
                        List<TaskItem> itemsBefore = order.Items.ToList();
                        List<string?> headingsBefore = order.GroupByProject().Select(g => g.Project).ToList();

                        if (before)
                        {
                            order.MoveBeforeInProject(moved, target);
                        }
                        else
                        {
                            order.MoveAfterInProject(moved, target);
                        }

                        List<TaskItem> itemsAfter = order.Items.ToList();

                        // 1. 各位置の案件は変わらない（同じ案件のタスクが、同じ位置に残る）
                        Assert.Equal(itemsBefore.Select(t => t.Project), itemsAfter.Select(t => t.Project));

                        // 2. 案件の外のタスクは、同じ位置に同じタスクがある
                        for (int i = 0; i < itemsBefore.Count; i++)
                        {
                            if (itemsBefore[i].Project != moved.Project)
                            {
                                Assert.Same(itemsBefore[i], itemsAfter[i]);
                            }
                        }

                        // 3. 案件の並びは変わらない
                        Assert.Equal(headingsBefore, order.GroupByProject().Select(g => g.Project).ToList());

                        // 4. 動かしたタスクは、移動先の前（後ろ）に入る
                        List<TaskItem> group = order.GroupByProject().Single(g => g.Project == moved.Project).Tasks.ToList();
                        int movedAt = group.IndexOf(moved);
                        int targetAt = group.IndexOf(target);
                        Assert.True(before ? movedAt < targetAt : movedAt > targetAt);

                        checkedCases++;
                    }
                }
            }
        }

        // 5件の並び 120 通り × 同じ案件の順序対 6 組 × 前後 2 通り
        Assert.Equal(120 * 6 * 2, checkedCases);
    }

    /// <summary>
    /// 上へ・下への可否（CanMove…）は、実際に動かせるかと一致することを、すべての並びと位置で確かめる。
    /// 可否の問い合わせは動かさず、可否が真のときは実際に動き、偽のときは動かないことを確かめる。
    /// </summary>
    [Fact]
    public void 可否の問い合わせは_実際の操作と一致し_問い合わせ自体は動かさない()
    {
        TaskItem a = NewTask("案件A");
        TaskItem b = NewTask("案件B");
        TaskItem c = NewTask("案件A");
        TaskItem d = NewTask();

        int checkedCases = 0;
        foreach (TaskItem[] permutation in Permutations([a, b, c, d]))
        {
            foreach (TaskItem task in permutation)
            {
                // 可否は、その時点の並びで決まる。操作ごとに、同じ並びを作り直して確かめる
                PriorityOrder probe = OrderOf(permutation);
                List<TaskItem> before = probe.Items.ToList();

                // 問い合わせは、並びを変えない
                bool up = probe.CanMoveUp(task);
                bool down = probe.CanMoveDown(task);
                bool upInProject = probe.CanMoveUpInProject(task);
                bool downInProject = probe.CanMoveDownInProject(task);
                Assert.Equal(before, probe.Items);

                // 可否は、実際の操作の結果と一致する（動かせれば true、動かせなければ false で並びは変わらない）
                Assert.Equal(up, OrderOf(permutation).MoveUp(task));
                Assert.Equal(down, OrderOf(permutation).MoveDown(task));
                Assert.Equal(upInProject, OrderOf(permutation).MoveUpInProject(task));
                Assert.Equal(downInProject, OrderOf(permutation).MoveDownInProject(task));

                checkedCases++;
            }
        }

        // 4件の並び 24 通り × 各タスク 4 件
        Assert.Equal(24 * 4, checkedCases);
    }
}
