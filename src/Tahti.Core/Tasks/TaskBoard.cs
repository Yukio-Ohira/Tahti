namespace Tahti.Core.Tasks;

/// <summary>
/// 一覧の操作を束ねる。すべてのタスクと、一覧に出るタスクの優先順を、1つの整合した状態で持つ。
/// </summary>
/// <remarks>
/// <para>
/// 画面は、このクラスの操作を呼ぶだけにする。並び順、状態の遷移、件数などの規則は、ここと、それが使う型に置く。
/// </para>
/// <para>
/// 整合の規則は次のとおり。
/// </para>
/// <list type="bullet">
/// <item>すべてのタスクは、識別子が重複しない。</item>
/// <item>一覧に出るタスク（着手前・着手中・保留）は、すべて優先順にある。</item>
/// <item>完了・中止のタスクは、優先順にない。</item>
/// </list>
/// <para>
/// 状態を変える操作は、状態の遷移（<see cref="TaskItem"/>）と、優先順の更新（<see cref="PriorityOrder"/>）を、
/// 必ず組にして行う。片方だけが変わることはない。
/// </para>
/// </remarks>
public sealed class TaskBoard
{
    private readonly TimeProvider timeProvider;

    // すべてのタスク（一覧に出るものと、履歴のもの）。順序は持たない。順序は order が持つ
    private readonly List<TaskItem> tasks;

    // 一覧に出るタスクの優先順。先頭が最優先
    private readonly PriorityOrder order;

    private TaskBoard(TimeProvider timeProvider, List<TaskItem> tasks, PriorityOrder order)
    {
        this.timeProvider = timeProvider;
        this.tasks = tasks;
        this.order = order;
    }

    /// <summary>
    /// 空の一覧を作る。
    /// </summary>
    /// <param name="timeProvider">着手日時と完了日時を記録するときの、現在時刻の取得先。</param>
    public TaskBoard(TimeProvider timeProvider)
        : this(timeProvider ?? throw new ArgumentNullException(nameof(timeProvider)), [], new PriorityOrder())
    {
    }

    /// <summary>
    /// 保存したタスクと優先順から、一覧を作り直す。整合の規則に合わなければ拒否する。
    /// </summary>
    /// <param name="allTasks">すべてのタスク。</param>
    /// <param name="orderedItems">一覧に出るタスクの優先順。先頭が最優先。</param>
    /// <param name="timeProvider">この後の操作で、日時を記録するときの現在時刻の取得先。</param>
    /// <returns>整合した一覧。</returns>
    /// <exception cref="ArgumentException">識別子が重複する（全タスク、優先順のどちらでも）、優先順のタスクが全タスクの中の同じインスタンスでない、一覧に出るタスクが優先順にない、または、一覧に出ないタスクが優先順にあるとき。</exception>
    public static TaskBoard From(IEnumerable<TaskItem> allTasks, IEnumerable<TaskItem> orderedItems, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(allTasks);
        ArgumentNullException.ThrowIfNull(orderedItems);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var tasks = allTasks.ToList();

        // 識別子の重複と、同じインスタンスの重複を、どちらも拒否する。
        // 以降の操作は、インスタンス（参照）で照合する。識別子が同じでも、別のインスタンスは別のタスクとして扱われてしまうため
        if (tasks.Select(task => task.Id).Distinct().Count() != tasks.Count)
        {
            throw new ArgumentException("同じ識別子のタスクが、重複しています。", nameof(allTasks));
        }

        var ordered = orderedItems.ToList();
        if (ordered.Select(task => task.Id).Distinct().Count() != ordered.Count)
        {
            throw new ArgumentException("優先順に、同じ識別子のタスクが、重複しています。", nameof(orderedItems));
        }

        // 優先順の各要素は、すべてのタスクの中の、同じインスタンスでなければならない。
        // 識別子が同じでも、別のインスタンスだと、表示した行への操作が「この一覧にない」で失敗する
        var members = new HashSet<TaskItem>(tasks, ReferenceEqualityComparer.Instance);
        foreach (TaskItem item in ordered)
        {
            ArgumentNullException.ThrowIfNull(item);
            if (!members.Contains(item))
            {
                throw new ArgumentException("優先順のタスクが、すべてのタスクの中の同じインスタンスではありません（含まれていない、または、識別子が同じ別のインスタンス）。", nameof(orderedItems));
            }
        }

        var order = PriorityOrder.FromItems(ordered);
        var inOrder = new HashSet<TaskItem>(order.Items, ReferenceEqualityComparer.Instance);
        foreach (TaskItem task in tasks)
        {
            bool shownInList = task.State.IsShownInList();
            bool listed = inOrder.Contains(task);
            if (shownInList && !listed)
            {
                throw new ArgumentException("一覧に出るタスクが、優先順にありません。", nameof(orderedItems));
            }

            if (!shownInList && listed)
            {
                throw new ArgumentException("一覧に出ないタスク（完了・中止）が、優先順にあります。", nameof(orderedItems));
            }
        }

        return new TaskBoard(timeProvider, tasks, order);
    }

    /// <summary>
    /// 一覧の複製を作る。複製は、元と同じ内容を持ち、元とは別のタスクのインスタンスで構成される。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 保存を伴う操作を、まず複製に行い、保存に成功したときだけ複製を採用するために使う。
    /// 保存に失敗したときは、元の一覧がそのまま残るため、保存先を読み直さずに、安全に再試行できる。
    /// </para>
    /// <para>
    /// タスクは、保存用の値（<see cref="TaskItem.ToSnapshot"/>）から作り直す。識別子と優先順の並びは、元と同じである。
    /// </para>
    /// </remarks>
    /// <returns>元と同じ内容の、独立した一覧。</returns>
    public TaskBoard Clone()
    {
        // 識別子ごとに、複製したタスクを引けるようにする。優先順は、複製したタスクを同じ並びで並べ直す
        Dictionary<Guid, TaskItem> copies = tasks.ToDictionary(
            task => task.Id,
            task => TaskItem.FromSnapshot(task.ToSnapshot(), timeProvider));
        IEnumerable<TaskItem> ordered = order.Items.Select(task => copies[task.Id]);
        return From(tasks.Select(task => copies[task.Id]), ordered, timeProvider);
    }

    /// <summary>
    /// すべてのタスク（一覧に出るものと、履歴のもの）。読み取り専用。
    /// </summary>
    public IReadOnlyList<TaskItem> Tasks => tasks.AsReadOnly();

    /// <summary>
    /// 一覧に出るタスクの優先順。先頭が最優先。読み取り専用。
    /// </summary>
    public IReadOnlyList<TaskItem> OrderedItems => order.Items;

    /// <summary>
    /// 案件ごとのまとまり。案件の並びは、その案件で最も優先順が上のタスクの位置で決まる（要件2.2）。
    /// </summary>
    public IReadOnlyList<ProjectGroup> GroupByProject() => order.GroupByProject();

    /// <summary>
    /// 新しいタスクを、本文と案件（任意）で作り、優先順の末尾に加える（要件2.3）。
    /// </summary>
    /// <param name="title">本文。前後の空白を除いて空になるときは拒否する。</param>
    /// <param name="project">案件名。省略すると未分類。</param>
    /// <returns>作ったタスク。</returns>
    /// <exception cref="ArgumentException">本文が空のとき。</exception>
    public TaskItem AddTask(string title, string? project = null)
    {
        var task = new TaskItem(timeProvider);
        task.ChangeTitle(title);
        task.AssignProject(project);
        tasks.Add(task);
        order.AddToEnd(task);
        return task;
    }

    /// <summary>
    /// タスクに着手する（着手前 → 着手中）。
    /// </summary>
    public void Start(TaskItem task)
    {
        RequireMember(task);
        task.Start();
    }

    /// <summary>
    /// 次へ進める操作（行のボタン）を実行する。着手前は着手、着手中は完了、保留は再開。
    /// </summary>
    /// <param name="task">タスク。</param>
    /// <exception cref="InvalidOperationException">一覧の行に、次の操作がない状態のとき（完了・中止）。</exception>
    public void AdvanceNext(TaskItem task)
    {
        RequireMember(task);
        TaskTransition? next = NextAction.For(task.State);
        switch (next)
        {
            case TaskTransition.Start:
                Start(task);
                break;
            case TaskTransition.Complete:
                Complete(task);
                break;
            case TaskTransition.Resume:
                Resume(task);
                break;
            default:
                throw new InvalidOperationException("この状態のタスクには、一覧から進める操作がありません。");
        }
    }

    /// <summary>
    /// タスクを完了にし、優先順から外す（要件3章）。保留からは直接完了できない。
    /// </summary>
    public void Complete(TaskItem task)
    {
        RequireMember(task);
        // 優先順にあるタスクは、PriorityOrder が、遷移と並びの更新を組で行う
        order.Complete(task);
    }

    /// <summary>
    /// タスクを保留にする（優先順の位置は変えない）。
    /// </summary>
    public void Hold(TaskItem task)
    {
        RequireMember(task);
        task.Hold();
    }

    /// <summary>
    /// 保留から再開する（保留にする前の状態へ戻す）。
    /// </summary>
    public void Resume(TaskItem task)
    {
        RequireMember(task);
        task.Resume();
    }

    /// <summary>
    /// タスクを中止にし、優先順から外す（要件3章）。
    /// </summary>
    public void Cancel(TaskItem task)
    {
        RequireMember(task);
        // 優先順にあるタスクは、PriorityOrder が、遷移と並びの更新を組で行う
        order.Cancel(task);
    }

    /// <summary>
    /// 履歴から一覧へ戻し、優先順の末尾に加える（要件3章）。
    /// </summary>
    /// <exception cref="InvalidTaskTransitionException">完了でも中止でもないとき。</exception>
    public void Restore(TaskItem task)
    {
        RequireMember(task);
        order.RestoreToEnd(task);
    }

    /// <summary>
    /// 案件を割り当てる、または変える。優先順の位置は変えない（要件2.3）。
    /// </summary>
    public void AssignProject(TaskItem task, string? project)
    {
        RequireMember(task);
        task.AssignProject(project);
    }

    /// <summary>
    /// 本文を変える（要件2.3）。
    /// </summary>
    public void ChangeTitle(TaskItem task, string title)
    {
        RequireMember(task);
        task.ChangeTitle(title);
    }

    /// <summary>
    /// 期限を設定する、または解除する（null）（要件2.3）。
    /// </summary>
    public void SetDueDate(TaskItem task, DateOnly? dueDate)
    {
        RequireMember(task);
        task.SetDueDate(dueDate);
    }

    /// <summary>
    /// 優先順の表示で、1つ上へ動かせるかを返す。動かさない（副作用はない）。画面の行メニューの有効・無効に使う。
    /// </summary>
    /// <param name="task">確かめるタスク。この一覧にあること。</param>
    public bool CanMoveUp(TaskItem task)
    {
        RequireMember(task);
        return order.CanMoveUp(task);
    }

    /// <summary>
    /// 優先順の表示で、1つ下へ動かせるかを返す。動かさない（副作用はない）。
    /// </summary>
    /// <param name="task">確かめるタスク。この一覧にあること。</param>
    public bool CanMoveDown(TaskItem task)
    {
        RequireMember(task);
        return order.CanMoveDown(task);
    }

    /// <summary>
    /// 案件ごとの表示で、同じ案件の中で1つ上へ動かせるかを返す。動かさない（副作用はない）。
    /// </summary>
    /// <param name="task">確かめるタスク。この一覧にあること。</param>
    public bool CanMoveUpInProject(TaskItem task)
    {
        RequireMember(task);
        return order.CanMoveUpInProject(task);
    }

    /// <summary>
    /// 案件ごとの表示で、同じ案件の中で1つ下へ動かせるかを返す。動かさない（副作用はない）。
    /// </summary>
    /// <param name="task">確かめるタスク。この一覧にあること。</param>
    public bool CanMoveDownInProject(TaskItem task)
    {
        RequireMember(task);
        return order.CanMoveDownInProject(task);
    }

    /// <summary>
    /// 優先順の表示で、1つ上へ動かす（行メニューの「上へ」）。動かしたら true。
    /// </summary>
    public bool MoveUp(TaskItem task)
    {
        RequireMember(task);
        return order.MoveUp(task);
    }

    /// <summary>
    /// 優先順の表示で、1つ下へ動かす（行メニューの「下へ」）。動かしたら true。
    /// </summary>
    public bool MoveDown(TaskItem task)
    {
        RequireMember(task);
        return order.MoveDown(task);
    }

    /// <summary>
    /// 案件ごとの表示で、同じ案件の中で1つ上へ動かす。動かしたら true。
    /// </summary>
    public bool MoveUpInProject(TaskItem task)
    {
        RequireMember(task);
        return order.MoveUpInProject(task);
    }

    /// <summary>
    /// 案件ごとの表示で、同じ案件の中で1つ下へ動かす。動かしたら true。
    /// </summary>
    public bool MoveDownInProject(TaskItem task)
    {
        RequireMember(task);
        return order.MoveDownInProject(task);
    }

    /// <summary>
    /// ドラッグで、対象のタスクの前後へ移動できるかを返す（要件2.2）。
    /// 自分自身、一覧に出ないタスク、別の一覧のタスクには移動できない。
    /// 案件ごとの表示では、未分類を含め、同じ案件の中だけで移動できる。
    /// </summary>
    /// <param name="moved">動かすタスク。</param>
    /// <param name="target">移動先の基準になるタスク。</param>
    /// <param name="view">ドラッグを始めた一覧の表示。</param>
    /// <returns>指定の表示で、対象の前後へ移動できれば true。不明な表示の場合も false。</returns>
    public bool CanMoveRelative(TaskItem moved, TaskItem target, ListViewMode view)
    {
        ArgumentNullException.ThrowIfNull(moved);
        ArgumentNullException.ThrowIfNull(target);
        if (ReferenceEquals(moved, target) || !order.Items.Contains(moved) || !order.Items.Contains(target))
        {
            return false;
        }

        return view switch
        {
            ListViewMode.Priority => true,
            ListViewMode.ByProject => moved.Project == target.Project,
            _ => false,
        };
    }

    /// <summary>
    /// 対象のタスクの前または後ろへ移動する（要件2.2）。案件ごとの表示では、同じ案件が占める位置の中で動かす。
    /// ドラッグ中に対象が完了した場合など、移動できなくなっていたら何も変えない。
    /// </summary>
    /// <param name="moved">動かすタスク。</param>
    /// <param name="target">移動先の基準になるタスク。</param>
    /// <param name="view">ドラッグを始めた一覧の表示。</param>
    /// <param name="before">対象の前へ入れるなら true、後ろへ入れるなら false。</param>
    /// <returns>並び順を変更したら true。移動できないときや、同じ位置に戻るときは false。</returns>
    public bool MoveRelative(TaskItem moved, TaskItem target, ListViewMode view, bool before)
    {
        if (!CanMoveRelative(moved, target, view))
        {
            return false;
        }

        // 表示している範囲で移動後の位置を数える。同じ位置なら、不要な保存をしない。
        List<TaskItem> visible = order.Items
            .Where(task => view == ListViewMode.Priority || task.Project == moved.Project)
            .ToList();
        int from = visible.IndexOf(moved);
        int to = visible.IndexOf(target) + (before ? 0 : 1);
        if (from < to)
        {
            to--;
        }

        if (from == to)
        {
            return false;
        }

        if (view == ListViewMode.Priority)
        {
            if (before)
            {
                order.MoveBefore(moved, target);
            }
            else
            {
                order.MoveAfter(moved, target);
            }
        }
        else if (before)
        {
            order.MoveBeforeInProject(moved, target);
        }
        else
        {
            order.MoveAfterInProject(moved, target);
        }

        return true;
    }

    /// <summary>
    /// 一覧の下端の件数（着手中の件数と、今週の完了件数）を数える（要件2.2、3章）。
    /// </summary>
    /// <param name="today">今日の日付（<paramref name="timeZone"/> での日付）。今週の範囲を決める。</param>
    /// <param name="timeZone">今日と完了日時の日付を決めるタイムゾーン。通常は <see cref="TimeZoneInfo.Local"/>。</param>
    public ListFooter Footer(DateOnly today, TimeZoneInfo timeZone) => ListFooter.Count(tasks, today, timeZone);

    /// <summary>
    /// タスクの期限を、表示する文字列にする（要件2.2）。期限がなければ null。
    /// </summary>
    /// <param name="task">タスク。</param>
    /// <param name="today">今日の日付。</param>
    public string? DueText(TaskItem task, DateOnly today)
    {
        RequireMember(task);
        return DueDateFormatter.Format(task.DueDate, today);
    }

    /// <summary>
    /// タスクが、この一覧に含まれることを確かめる。
    /// </summary>
    private void RequireMember(TaskItem task)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (!tasks.Contains(task))
        {
            throw new ArgumentException("この一覧にないタスクです。", nameof(task));
        }
    }
}
