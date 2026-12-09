using Tahti.Core.Tasks;

namespace Tahti.Storage.Tests;

/// <summary>
/// 一覧の操作の窓口（<see cref="ListSession"/>）が、操作のたびに保存し、保存に失敗したときも一覧を壊さないことを、
/// 実際の SQLite のファイルで確かめる（要件4章、レビュー R-001）。
/// </summary>
/// <remarks>
/// 保存に失敗したときは、表示している一覧は操作前のまま残る。そのため、保存先を読み直せない条件でも、
/// 同じ操作を再試行して二重に適用されることはない。
/// </remarks>
public sealed class ListSessionTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.FromHours(9));

    // 日本時間（+09:00）。実行する環境のタイムゾーンに左右されないよう、固定のオフセットで作る
    private static readonly TimeZoneInfo Jst = TimeZoneInfo.CreateCustomTimeZone("JST", TimeSpan.FromHours(9), "JST", "JST");

    private readonly TestClock clock = new(Now);
    private readonly TempDatabase database = new();

    /// <summary>
    /// 一時的なデータベースのファイルを消す。
    /// </summary>
    public void Dispose()
    {
        database.Dispose();
    }

    private ListSession Open() => new(database.FilePath, clock, Jst);

    /// <summary>
    /// 操作のたびに保存し、新しい窓口（再起動）で読み直しても、状態と並びが保たれることを確かめる。
    /// </summary>
    [Fact]
    public void 操作は保存され_作り直した窓口でも同じ状態になる()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        session.AddTask("二件目");
        session.AddTask("三件目");
        Guid third = session.Board.OrderedItems[2].Id;
        session.AdvanceNext(third);
        session.MoveUp(third);

        ListSession reopened = Open();

        Assert.Equal(session.Board.OrderedItems.Select(task => task.Id), reopened.Board.OrderedItems.Select(task => task.Id));
        Assert.Equal(TaskState.InProgress, reopened.Board.OrderedItems[1].State);
        Assert.Equal("三件目", reopened.Board.OrderedItems[1].Title);
    }

    /// <summary>
    /// 動かせない操作（先頭を上へ、など）は、何も変えず、保存もしないことを確かめる。
    /// </summary>
    [Fact]
    public void 動かせない操作は一覧を変えない()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        session.AddTask("二件目");
        Guid first = session.Board.OrderedItems[0].Id;
        TaskBoard before = session.Board;

        session.MoveUp(first);

        Assert.Same(before, session.Board);
        Assert.Equal(first, Open().Board.OrderedItems[0].Id);
    }

    /// <summary>
    /// 保存に失敗したとき、保存の失敗として伝わり、表示している一覧は操作前のまま残ることを確かめる（R-001）。
    /// 一覧に操作後の状態が残ると、保存先と食い違う。
    /// </summary>
    [Fact]
    public void 保存に失敗したら_一覧は操作前のまま残る()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        database.Execute("CREATE TRIGGER fail_insert BEFORE INSERT ON tasks BEGIN SELECT RAISE(ABORT, 'テスト用の保存失敗'); END;");

        Assert.Throws<SaveFailedException>(() => session.AddTask("保存に失敗する本文"));

        Assert.Single(session.Board.Tasks);
        Assert.Equal("一件目", session.Board.Tasks[0].Title);
    }

    /// <summary>
    /// 保存に失敗したあと、原因を解消して同じ操作を再試行すると、一度だけ適用されることを確かめる（R-001）。
    /// 二重に適用されると、同じ本文が2件になる。
    /// </summary>
    [Fact]
    public void 保存の失敗後に再試行しても_二重に適用されない()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        database.Execute("CREATE TRIGGER fail_insert BEFORE INSERT ON tasks BEGIN SELECT RAISE(ABORT, 'テスト用の保存失敗'); END;");
        Assert.Throws<SaveFailedException>(() => session.AddTask("再試行する本文"));
        database.Execute("DROP TRIGGER fail_insert;");

        session.AddTask("再試行する本文");

        Assert.Equal(2, session.Board.Tasks.Count);
        Assert.Equal(2, Open().Board.Tasks.Count);
    }

    /// <summary>
    /// 状態を変える操作が保存に失敗したときも、状態は操作前のまま残ることを確かめる。
    /// 着手の保存に失敗したのに、画面だけ着手中になると、保存先と食い違う。
    /// </summary>
    [Fact]
    public void 状態を変える操作の保存に失敗しても_状態は変わらない()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        Guid id = session.Board.OrderedItems[0].Id;
        database.Execute("CREATE TRIGGER fail_insert BEFORE INSERT ON tasks BEGIN SELECT RAISE(ABORT, 'テスト用の保存失敗'); END;");

        Assert.Throws<SaveFailedException>(() => session.AdvanceNext(id));

        Assert.Equal(TaskState.NotStarted, session.Board.OrderedItems[0].State);
        database.Execute("DROP TRIGGER fail_insert;");
        session.AdvanceNext(id);
        Assert.Equal(TaskState.InProgress, Open().Board.OrderedItems[0].State);
    }

    /// <summary>
    /// 保存先のファイルを他が排他で開いていて、保存も読み込みもできない間も、保存の失敗として伝わり、
    /// 一覧は操作前のまま残り、解除後の再試行が二重にならないことを確かめる（R-001。保存先を読み直せない条件）。
    /// </summary>
    [Fact]
    public void 保存先を読み直せない間の失敗でも_一覧は操作前のまま残り_再試行は二重にならない()
    {
        ListSession session = Open();
        session.AddTask("一件目");

        using (var locker = new FileStream(database.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Throws<SaveFailedException>(() => session.AddTask("ロック中の本文"));
            Assert.Single(session.Board.Tasks);
        }

        session.AddTask("ロック中の本文");

        Assert.Equal(2, session.Board.Tasks.Count);
        Assert.Equal(2, Open().Board.Tasks.Count);
    }

    /// <summary>
    /// 入力の不備（本文が空）は保存に進まず、一覧を変えないことを確かめる。
    /// </summary>
    [Fact]
    public void 本文が空の入力は拒否し_一覧を変えない()
    {
        ListSession session = Open();
        session.AddTask("一件目");

        Assert.Throws<ArgumentException>(() => session.AddTask("   "));

        Assert.Single(session.Board.Tasks);
        Assert.Single(Open().Board.Tasks);
    }

    /// <summary>
    /// 読み込みに失敗する保存先では、窓口を作れず、保存先は変わらないことを確かめる（上書きしない）。
    /// </summary>
    [Fact]
    public void 読み込めない保存先では窓口を作れず_保存先は変わらない()
    {
        database.Execute(
            "CREATE TABLE schema_info (version INTEGER NOT NULL);" +
            "INSERT INTO schema_info VALUES (99);" +
            "CREATE TABLE tasks (id TEXT PRIMARY KEY, marker TEXT);" +
            "INSERT INTO tasks VALUES ('x', 'そのまま');");

        Assert.Throws<InvalidDataException>(Open);

        Assert.Equal("99", database.ScalarText("SELECT version FROM schema_info;"));
        Assert.Equal("そのまま", database.ScalarText("SELECT marker FROM tasks;"));
    }

    /// <summary>
    /// 今日の日付は、渡した時刻の取得先とタイムゾーンで決まることを確かめる（日付が変わったときの描き直しに使う）。
    /// </summary>
    [Fact]
    public void 今日の日付は渡した時刻とタイムゾーンで決まる()
    {
        ListSession session = Open();
        Assert.Equal(new DateOnly(2026, 12, 2), session.Today);

        // 日本時間の 12-02 09:00 から 15 時間 30 分進めると、日本時間の 12-03 00:30。
        // UTC では 12-02 15:30 で、UTC の日付のままなら 12-02 になってしまう。日本時間の日付で数える
        clock.Advance(TimeSpan.FromHours(15.5));

        Assert.Equal(new DateOnly(2026, 12, 3), session.Today);
    }

    /// <summary>
    /// 詳細の「保留」は状態を保留にし、保存すること、優先順の位置は変えないことを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 保留は状態を保留にして保存し_優先順の位置は変えない()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        session.AddTask("二件目");
        Guid second = session.Board.OrderedItems[1].Id;

        session.Hold(second);

        Assert.Equal(TaskState.OnHold, session.Board.OrderedItems[1].State);
        Assert.Equal(second, session.Board.OrderedItems[1].Id);
        Assert.Equal(TaskState.OnHold, Open().Board.OrderedItems[1].State);
    }

    /// <summary>
    /// 保留から「再開」すると、保留にする前の状態（着手中）に戻り、保存されることを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 再開は保留にする前の状態に戻り_保存される()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        Guid id = session.Board.OrderedItems[0].Id;
        session.AdvanceNext(id);
        session.Hold(id);

        session.Resume(id);

        Assert.Equal(TaskState.InProgress, session.Board.OrderedItems[0].State);
        Assert.Equal(TaskState.InProgress, Open().Board.OrderedItems[0].State);
    }

    /// <summary>
    /// 詳細の「中止」は、一覧から外して履歴へ移し、保存されることを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 中止は優先順から外れ_保存される()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        session.AddTask("二件目");
        Guid first = session.Board.OrderedItems[0].Id;

        session.Cancel(first);

        Assert.Single(session.Board.OrderedItems);
        Assert.Single(Open().Board.OrderedItems);
        Assert.Equal(TaskState.Cancelled, session.Board.Tasks.Single(task => task.Id == first).State);
    }

    /// <summary>
    /// 案件を割り当てると、優先順の位置は変わらず、保存されることを確かめる（要件2.3）。
    /// </summary>
    [Fact]
    public void 案件の割り当ては優先順の位置を変えず_保存される()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        session.AddTask("二件目");
        Guid second = session.Board.OrderedItems[1].Id;

        session.AssignProject(second, "案件B");

        Assert.Equal(second, session.Board.OrderedItems[1].Id);
        Assert.Equal("案件B", Open().Board.OrderedItems[1].Project);
    }

    /// <summary>
    /// 案件の割り当てで、空白だけの名前は未分類（null）になることを確かめる（要件2.3、TaskItem の規則）。
    /// </summary>
    [Fact]
    public void 案件を空にすると未分類になり_保存される()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        Guid id = session.Board.OrderedItems[0].Id;
        session.AssignProject(id, "案件A");

        session.AssignProject(id, "   ");

        Assert.Null(Open().Board.OrderedItems[0].Project);
    }

    /// <summary>
    /// 期限を設定し、解除すると、どちらも保存されることを確かめる（要件2.3）。
    /// </summary>
    [Fact]
    public void 期限の設定と解除は保存される()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        Guid id = session.Board.OrderedItems[0].Id;

        session.SetDueDate(id, new DateOnly(2026, 12, 10));
        Assert.Equal(new DateOnly(2026, 12, 10), Open().Board.OrderedItems[0].DueDate);

        session.SetDueDate(id, null);
        Assert.Null(Open().Board.OrderedItems[0].DueDate);
    }

    /// <summary>
    /// 詳細の操作が保存に失敗したときは、状態も案件も期限も操作前のまま残ることを確かめる（R-001 と同じ扱い）。
    /// </summary>
    [Fact]
    public void 詳細の操作の保存に失敗しても_一覧は操作前のまま残る()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        Guid id = session.Board.OrderedItems[0].Id;
        session.AssignProject(id, "案件A");
        // 保存は「DELETE してから INSERT」で行うため（TaskRepository.Save）、保存の最初の DELETE を失敗させる
        database.Execute("CREATE TRIGGER fail_delete BEFORE DELETE ON tasks BEGIN SELECT RAISE(ABORT, 'テスト用の保存失敗'); END;");

        Assert.Throws<SaveFailedException>(() => session.Hold(id));
        Assert.Throws<SaveFailedException>(() => session.AssignProject(id, "案件B"));
        Assert.Throws<SaveFailedException>(() => session.SetDueDate(id, new DateOnly(2026, 12, 10)));

        TaskItem task = session.Board.OrderedItems[0];
        Assert.Equal(TaskState.NotStarted, task.State);
        Assert.Equal("案件A", task.Project);
        Assert.Null(task.DueDate);
    }

    /// <summary>
    /// 詳細の「完了」は、着手前のタスクを、着手中を経ずに直接完了にすることを確かめる（要件3章）。
    /// 着手日時は空のまま、一覧から外れ、保存先を読み直しても同じになる（レビュー R-001）。
    /// </summary>
    [Fact]
    public void 着手前のタスクを詳細から完了すると_着手日時は空のまま一覧から外れ_保存される()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        session.AddTask("二件目");
        Guid first = session.Board.OrderedItems[0].Id;

        session.CompleteDirectly(first);

        Assert.Equal(TaskState.Completed, session.Board.Tasks.Single(task => task.Id == first).State);
        Assert.Single(session.Board.OrderedItems);
        TaskItem reread = Open().Board.Tasks.Single(task => task.Id == first);
        Assert.Equal(TaskState.Completed, reread.State);
        Assert.Null(reread.StartedAt);
        Assert.NotNull(reread.CompletedAt);
        Assert.Single(Open().Board.OrderedItems);
    }

    /// <summary>
    /// 着手中のタスクを詳細から完了すると、着手日時を残したまま完了になることを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 着手中のタスクを詳細から完了すると_着手日時は残る()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        Guid id = session.Board.OrderedItems[0].Id;
        session.AdvanceNext(id);

        session.CompleteDirectly(id);

        TaskItem reread = Open().Board.Tasks.Single(task => task.Id == id);
        Assert.Equal(TaskState.Completed, reread.State);
        Assert.NotNull(reread.StartedAt);
    }

    /// <summary>
    /// 保留のタスクは、詳細から直接完了できないことを確かめる（要件3章。保留からは「再開」を経る）。
    /// </summary>
    [Fact]
    public void 保留のタスクは詳細から直接完了できない()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        Guid id = session.Board.OrderedItems[0].Id;
        session.Hold(id);

        Assert.Throws<InvalidTaskTransitionException>(() => session.CompleteDirectly(id));
        Assert.Equal(TaskState.OnHold, Open().Board.Tasks.Single(task => task.Id == id).State);
    }
}
