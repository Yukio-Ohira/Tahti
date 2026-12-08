namespace Tahti.Core.Tasks;

/// <summary>
/// 一覧に出るタスクの優先順。全体を通した1つの並びで、先頭が最も優先順が高い。
/// </summary>
/// <remarks>
/// <para>
/// 要件2.2、2.3、3章、4章の並び順の規則を、ここに集める。規則は次のとおり。
/// </para>
/// <list type="bullet">
/// <item>この並びに入るのは、一覧に出る状態（着手前・着手中・保留）のタスクだけ。</item>
/// <item>新しく入力したタスクと、一覧へ戻したタスクは、末尾に加わる。</item>
/// <item>完了・中止のタスクは、この並びから外れる。他のタスクの順は変わらない。</item>
/// <item>案件を割り当てても、並びの中の位置は変わらない。</item>
/// <item>優先順の表示で動かすときは、動かしたタスクだけが移動先に入る。</item>
/// <item>案件ごとの表示で動かすときは、その案件のタスクが占める位置の中で入れ替える。ほかの案件のタスクの位置と、案件の並びは変わらない。</item>
/// </list>
/// <para>
/// 案件ごとの表示は、この並びから導く（<see cref="GroupByProject"/>）。案件ごとの並びは、別に持たない（4章）。
/// 状態を完了、中止、一覧へ戻すときは、<see cref="Complete"/>、<see cref="Cancel"/>、<see cref="RestoreToEnd"/> を使う。
/// <see cref="TaskItem"/> の状態を直接変えると、この並びとずれるため、避ける。
/// </para>
/// </remarks>
public sealed class PriorityOrder
{
    // 優先順のタスク。先頭が最優先。変更は、このクラスの操作だけで行う。
    private readonly List<TaskItem> items = [];

    /// <summary>
    /// 優先順のタスク。先頭が最も優先順が高い。読み取り専用で、変えるときは、このクラスの操作を使う。
    /// </summary>
    public IReadOnlyList<TaskItem> Items => items.AsReadOnly();

    /// <summary>
    /// 保存した順序のまま、優先順を作り直す。
    /// </summary>
    /// <param name="orderedItems">優先順に並んだタスク。先頭が最優先。一覧に出る状態のタスクだけで、重複がないこと。</param>
    /// <returns>与えた順序の優先順。</returns>
    /// <exception cref="ArgumentException">一覧に出ない状態のタスク、または、重複したタスクがあるとき。</exception>
    public static PriorityOrder FromItems(IEnumerable<TaskItem> orderedItems)
    {
        ArgumentNullException.ThrowIfNull(orderedItems);
        var order = new PriorityOrder();
        foreach (TaskItem task in orderedItems)
        {
            order.AddToEnd(task);
        }

        return order;
    }

    /// <summary>
    /// タスクを優先順の末尾に加える。新しく入力したタスク（要件2.3）に使う。
    /// </summary>
    /// <param name="task">加えるタスク。一覧に出る状態であること。</param>
    /// <exception cref="ArgumentException">一覧に出ない状態のタスク、または、すでに優先順にあるタスクのとき。</exception>
    public void AddToEnd(TaskItem task)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (!task.State.IsShownInList())
        {
            throw new ArgumentException("一覧に出ない状態のタスクは、優先順に加えられません。", nameof(task));
        }

        if (items.Contains(task))
        {
            throw new ArgumentException("すでに優先順にあるタスクです。", nameof(task));
        }

        items.Add(task);
    }

    /// <summary>
    /// タスクを完了にし、優先順から外す。他のタスクの順は変わらない（要件3章）。
    /// </summary>
    /// <param name="task">完了にするタスク。優先順にあること。</param>
    /// <exception cref="ArgumentException">優先順にないタスクのとき。</exception>
    /// <exception cref="InvalidTaskTransitionException">着手前でも着手中でもないとき。保留からは直接完了できない。このとき、優先順は変わらない。</exception>
    public void Complete(TaskItem task)
    {
        int index = RequireListed(task, nameof(task));
        task.Complete();
        items.RemoveAt(index);
    }

    /// <summary>
    /// タスクを中止にし、優先順から外す。他のタスクの順は変わらない（要件3章）。
    /// </summary>
    /// <param name="task">中止にするタスク。優先順にあること。</param>
    /// <exception cref="ArgumentException">優先順にないタスクのとき。</exception>
    /// <exception cref="InvalidTaskTransitionException">着手前、着手中、保留のいずれでもないとき。このとき、優先順は変わらない。</exception>
    public void Cancel(TaskItem task)
    {
        int index = RequireListed(task, nameof(task));
        task.Cancel();
        items.RemoveAt(index);
    }

    /// <summary>
    /// 履歴から一覧へ戻し、優先順の末尾に加える（要件3章）。
    /// </summary>
    /// <param name="task">一覧へ戻すタスク。完了または中止であること。</param>
    /// <exception cref="InvalidTaskTransitionException">完了でも中止でもないとき。このとき、優先順は変わらない。</exception>
    public void RestoreToEnd(TaskItem task)
    {
        ArgumentNullException.ThrowIfNull(task);
        task.Restore();
        AddToEnd(task);
    }

    /// <summary>
    /// 優先順の表示で、動かしたタスクを、移動先のタスクの前に入れる（要件2.2）。
    /// ほかのタスクの前後関係は変わらない。
    /// </summary>
    /// <param name="moved">動かすタスク。優先順にあること。</param>
    /// <param name="target">移動先の基準になるタスク。優先順にあり、動かすタスクと同じではないこと。</param>
    /// <exception cref="ArgumentException">優先順にないタスク、または、同じタスクを指定したとき。</exception>
    public void MoveBefore(TaskItem moved, TaskItem target)
    {
        MoveInOrder(moved, target, before: true);
    }

    /// <summary>
    /// 優先順の表示で、動かしたタスクを、移動先のタスクの後ろに入れる（要件2.2）。
    /// ほかのタスクの前後関係は変わらない。
    /// </summary>
    /// <param name="moved">動かすタスク。優先順にあること。</param>
    /// <param name="target">移動先の基準になるタスク。優先順にあり、動かすタスクと同じではないこと。</param>
    /// <exception cref="ArgumentException">優先順にないタスク、または、同じタスクを指定したとき。</exception>
    public void MoveAfter(TaskItem moved, TaskItem target)
    {
        MoveInOrder(moved, target, before: false);
    }

    /// <summary>
    /// 優先順の表示で、タスクを1つ上へ動かせるかを返す。動かさない（副作用はない）。
    /// </summary>
    /// <param name="task">確かめるタスク。優先順にあること。</param>
    /// <returns>先頭でなければ true。</returns>
    /// <exception cref="ArgumentException">優先順にないタスクのとき。</exception>
    public bool CanMoveUp(TaskItem task)
    {
        return RequireListed(task, nameof(task)) > 0;
    }

    /// <summary>
    /// 優先順の表示で、タスクを1つ下へ動かせるかを返す。動かさない（副作用はない）。
    /// </summary>
    /// <param name="task">確かめるタスク。優先順にあること。</param>
    /// <returns>末尾でなければ true。</returns>
    /// <exception cref="ArgumentException">優先順にないタスクのとき。</exception>
    public bool CanMoveDown(TaskItem task)
    {
        return RequireListed(task, nameof(task)) < items.Count - 1;
    }

    /// <summary>
    /// 案件ごとの表示で、タスクを同じ案件の中で1つ上へ動かせるかを返す。動かさない（副作用はない）。
    /// </summary>
    /// <param name="task">確かめるタスク。優先順にあること。</param>
    /// <returns>同じ案件の中に、より上のタスクがあれば true。</returns>
    /// <exception cref="ArgumentException">優先順にないタスクのとき。</exception>
    public bool CanMoveUpInProject(TaskItem task)
    {
        int index = RequireListed(task, nameof(task));
        return items.Take(index).Any(item => item.Project == task.Project);
    }

    /// <summary>
    /// 案件ごとの表示で、タスクを同じ案件の中で1つ下へ動かせるかを返す。動かさない（副作用はない）。
    /// </summary>
    /// <param name="task">確かめるタスク。優先順にあること。</param>
    /// <returns>同じ案件の中に、より下のタスクがあれば true。</returns>
    /// <exception cref="ArgumentException">優先順にないタスクのとき。</exception>
    public bool CanMoveDownInProject(TaskItem task)
    {
        int index = RequireListed(task, nameof(task));
        return items.Skip(index + 1).Any(item => item.Project == task.Project);
    }

    /// <summary>
    /// 優先順の表示で、タスクを1つ上へ動かす（行メニューの「上へ」）。
    /// </summary>
    /// <param name="task">動かすタスク。優先順にあること。</param>
    /// <returns>動かしたら true。先頭のタスクは動かさず、false を返す。</returns>
    /// <exception cref="ArgumentException">優先順にないタスクのとき。</exception>
    public bool MoveUp(TaskItem task)
    {
        int index = RequireListed(task, nameof(task));
        if (index == 0)
        {
            return false;
        }

        MoveBefore(task, items[index - 1]);
        return true;
    }

    /// <summary>
    /// 優先順の表示で、タスクを1つ下へ動かす（行メニューの「下へ」）。
    /// </summary>
    /// <param name="task">動かすタスク。優先順にあること。</param>
    /// <returns>動かしたら true。末尾のタスクは動かさず、false を返す。</returns>
    /// <exception cref="ArgumentException">優先順にないタスクのとき。</exception>
    public bool MoveDown(TaskItem task)
    {
        int index = RequireListed(task, nameof(task));
        if (index == items.Count - 1)
        {
            return false;
        }

        MoveAfter(task, items[index + 1]);
        return true;
    }

    /// <summary>
    /// 案件ごとの表示で、動かしたタスクを、同じ案件の移動先のタスクの前に入れる（要件2.2）。
    /// </summary>
    /// <remarks>
    /// その案件のタスクが占める位置の中で、タスクを入れ替える。ほかの案件のタスクの位置と、案件の並びは変わらない。
    /// </remarks>
    /// <param name="moved">動かすタスク。優先順にあること。</param>
    /// <param name="target">移動先の基準になるタスク。動かすタスクと同じ案件で、同じタスクではないこと。</param>
    /// <exception cref="ArgumentException">優先順にないタスク、同じタスク、案件が違うタスクを指定したとき。</exception>
    public void MoveBeforeInProject(TaskItem moved, TaskItem target)
    {
        MoveInProject(moved, target, before: true);
    }

    /// <summary>
    /// 案件ごとの表示で、動かしたタスクを、同じ案件の移動先のタスクの後ろに入れる（要件2.2）。
    /// </summary>
    /// <remarks>
    /// その案件のタスクが占める位置の中で、タスクを入れ替える。ほかの案件のタスクの位置と、案件の並びは変わらない。
    /// </remarks>
    /// <param name="moved">動かすタスク。優先順にあること。</param>
    /// <param name="target">移動先の基準になるタスク。動かすタスクと同じ案件で、同じタスクではないこと。</param>
    /// <exception cref="ArgumentException">優先順にないタスク、同じタスク、案件が違うタスクを指定したとき。</exception>
    public void MoveAfterInProject(TaskItem moved, TaskItem target)
    {
        MoveInProject(moved, target, before: false);
    }

    /// <summary>
    /// 案件ごとの表示で、タスクを同じ案件の中で1つ上へ動かす（行メニューの「上へ」）。
    /// </summary>
    /// <param name="task">動かすタスク。優先順にあること。</param>
    /// <returns>動かしたら true。その案件の先頭のタスクは動かさず、false を返す。</returns>
    /// <exception cref="ArgumentException">優先順にないタスクのとき。</exception>
    public bool MoveUpInProject(TaskItem task)
    {
        int index = RequireListed(task, nameof(task));
        for (int i = index - 1; i >= 0; i--)
        {
            if (items[i].Project == task.Project)
            {
                MoveBeforeInProject(task, items[i]);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 案件ごとの表示で、タスクを同じ案件の中で1つ下へ動かす（行メニューの「下へ」）。
    /// </summary>
    /// <param name="task">動かすタスク。優先順にあること。</param>
    /// <returns>動かしたら true。その案件の末尾のタスクは動かさず、false を返す。</returns>
    /// <exception cref="ArgumentException">優先順にないタスクのとき。</exception>
    public bool MoveDownInProject(TaskItem task)
    {
        int index = RequireListed(task, nameof(task));
        for (int i = index + 1; i < items.Count; i++)
        {
            if (items[i].Project == task.Project)
            {
                MoveAfterInProject(task, items[i]);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 案件ごとの表示のまとまりを作る。案件の並びは、その案件で最も優先順が上のタスクの位置で決まる。
    /// 未分類も、ほかの案件と同じ規則で並ぶ。案件の中のタスクは、優先順のまま並ぶ（要件2.2）。
    /// </summary>
    /// <returns>案件ごとのまとまり。案件の並びの順に並ぶ。</returns>
    public IReadOnlyList<ProjectGroup> GroupByProject()
    {
        var projects = new List<string?>();
        var groupTasks = new List<List<TaskItem>>();
        foreach (TaskItem task in items)
        {
            int group = projects.FindIndex(project => project == task.Project);
            if (group < 0)
            {
                // 案件がこのタスクで初めて現れた。その案件の並びは、ここで決まる
                projects.Add(task.Project);
                groupTasks.Add([task]);
            }
            else
            {
                groupTasks[group].Add(task);
            }
        }

        var result = new List<ProjectGroup>();
        for (int i = 0; i < projects.Count; i++)
        {
            result.Add(new ProjectGroup(projects[i], groupTasks[i].AsReadOnly()));
        }

        return result.AsReadOnly();
    }

    /// <summary>
    /// 優先順の中で、動かしたタスクを移動先の前または後ろへ入れる。
    /// </summary>
    private void MoveInOrder(TaskItem moved, TaskItem target, bool before)
    {
        int from = RequireListed(moved, nameof(moved));
        RequireListed(target, nameof(target));
        RequireDistinct(moved, target);

        // 先に取り除いてから、移動先の位置を数え直す。取り除く前の位置は、ずれるため使わない
        items.RemoveAt(from);
        int to = items.IndexOf(target) + (before ? 0 : 1);
        items.Insert(to, moved);
    }

    /// <summary>
    /// 案件の中で、動かしたタスクを移動先の前または後ろへ入れる。
    /// その案件のタスクが占める位置の中で、タスクを並べ直す。
    /// </summary>
    private void MoveInProject(TaskItem moved, TaskItem target, bool before)
    {
        RequireListed(moved, nameof(moved));
        RequireListed(target, nameof(target));
        RequireDistinct(moved, target);
        if (moved.Project != target.Project)
        {
            throw new ArgumentException("案件が違うタスクの間では、案件の中で動かせません。", nameof(target));
        }

        // その案件のタスクが、優先順の中で占めている位置（添字）を集める
        List<int> slots = IndicesOfProject(moved.Project);

        // 案件の中のタスクだけを並べ直す
        List<TaskItem> members = slots.Select(i => items[i]).ToList();
        members.Remove(moved);
        int to = members.IndexOf(target) + (before ? 0 : 1);
        members.Insert(to, moved);

        // 同じ位置に、並べ直したタスクを戻す。案件の外のタスクの位置は変えない
        for (int k = 0; k < slots.Count; k++)
        {
            items[slots[k]] = members[k];
        }
    }

    /// <summary>
    /// 指定した案件のタスクが、優先順の中で占めている位置（添字の昇順）を返す。
    /// </summary>
    private List<int> IndicesOfProject(string? project)
    {
        var indices = new List<int>();
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Project == project)
            {
                indices.Add(i);
            }
        }

        return indices;
    }

    /// <summary>
    /// タスクが優先順にあることを確かめ、その位置（添字）を返す。
    /// </summary>
    private int RequireListed(TaskItem task, string paramName)
    {
        ArgumentNullException.ThrowIfNull(task, paramName);
        int index = items.IndexOf(task);
        if (index < 0)
        {
            throw new ArgumentException("優先順にないタスクです。", paramName);
        }

        return index;
    }

    /// <summary>
    /// 動かすタスクと移動先が、同じタスクではないことを確かめる。
    /// </summary>
    private static void RequireDistinct(TaskItem moved, TaskItem target)
    {
        if (ReferenceEquals(moved, target))
        {
            throw new ArgumentException("同じタスクの前後には動かせません。", nameof(target));
        }
    }
}
