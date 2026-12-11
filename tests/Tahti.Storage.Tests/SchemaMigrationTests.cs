using Tahti.Core.Tasks;

namespace Tahti.Storage.Tests;

/// <summary>
/// 古い版（版 1、版 2、版 3）のデータベースから、現行の版への移行を、実際の SQLite のファイルで確かめる。
/// </summary>
/// <remarks>
/// 版 1 の定義は、本文と期限の列を持たない時点のもの、版 2 の定義は、中止日時の列を持たない時点のもの、
/// 版 3 の定義は、秘密のメモの列を持たない時点のものを、テストの中で再現する。
/// 既存の利用者のデータは、この移行で読めなくなってはならない。
/// 移行は、版 N から版 N+1 の手順を、現行の版まで続けて実行する。
/// </remarks>
public sealed class SchemaMigrationTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.FromHours(9));

    private readonly TestClock clock = new(Now);
    private readonly TempDatabase database = new();

    /// <summary>
    /// 一時的なデータベースのファイルを消す。
    /// </summary>
    public void Dispose()
    {
        database.Dispose();
    }

    /// <summary>
    /// 版 1 の定義（本文と期限の列がない）でデータベースを作り、1件のタスクを入れる。
    /// </summary>
    /// <param name="stateValue">状態の値（0 は着手前）。</param>
    /// <param name="id">タスクの識別子。</param>
    private void CreateVersion1(int stateValue, Guid id)
    {
        database.Execute(
            "CREATE TABLE schema_info (version INTEGER NOT NULL);" +
            "INSERT INTO schema_info VALUES (1);" +
            "CREATE TABLE tasks (" +
            "  id TEXT PRIMARY KEY, state INTEGER NOT NULL, project TEXT NULL," +
            "  started_at TEXT NULL, completed_at TEXT NULL, resume_state INTEGER NULL," +
            "  restore_state INTEGER NULL, sort_order INTEGER NULL);" +
            $"INSERT INTO tasks (id, state, project, started_at, completed_at, resume_state, restore_state, sort_order)" +
            $" VALUES ('{id:D}', {stateValue}, '案件A', NULL, NULL, NULL, NULL, 0);");
    }

    /// <summary>
    /// 版 1 のデータベースを読み込めて、本文は空、期限は NULL になり、版が現行の版まで上がることを確かめる。
    /// 版 2 を経て現行の版（中止日時の列まで）へ、続けて移行する。
    /// </summary>
    [Fact]
    public void 版1のデータは読めて_本文は空_期限はNULLになり_版は現行まで上がる()
    {
        var id = Guid.NewGuid();
        CreateVersion1(stateValue: 0, id);
        var repository = new TaskRepository(database.FilePath);

        StoredTasks stored = repository.Load(clock);

        TaskItem task = Assert.Single(stored.Tasks);
        Assert.Equal(id, task.Id);
        Assert.Equal(TaskState.NotStarted, task.State);
        Assert.Equal("案件A", task.Project);
        Assert.Equal(string.Empty, task.Title);
        Assert.Null(task.DueDate);
        Assert.Equal(id, Assert.Single(stored.Order.Items).Id);
        Assert.Equal(TaskRepository.CurrentSchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), database.ScalarText("SELECT version FROM schema_info;"));
        // 版 1 から版 3 まで続けて移行するので、版 2 の列（本文、期限）と版 3 の列（中止日時）の、どちらも足されている
        string columns = database.ScalarText("SELECT group_concat(name) FROM pragma_table_info('tasks');");
        Assert.Contains("title", columns);
        Assert.Contains("due_date", columns);
        Assert.Contains("cancelled_at", columns);
    }

    /// <summary>
    /// 移行のあとに保存すると、本文と期限が保存され、次の読み込みで戻ることを確かめる。
    /// </summary>
    [Fact]
    public void 移行のあとに保存すると_本文と期限が残る()
    {
        var id = Guid.NewGuid();
        CreateVersion1(stateValue: 0, id);
        var repository = new TaskRepository(database.FilePath);
        StoredTasks stored = repository.Load(clock);
        TaskItem task = stored.Tasks.Single();
        task.ChangeTitle("見積書の金額を最終確認する");
        task.SetDueDate(new DateOnly(2026, 12, 1));

        repository.Save(stored.Tasks, stored.Order);
        TaskItem reloaded = new TaskRepository(database.FilePath).Load(clock).Tasks.Single();

        Assert.Equal("見積書の金額を最終確認する", reloaded.Title);
        Assert.Equal(new DateOnly(2026, 12, 1), reloaded.DueDate);
    }

    /// <summary>
    /// 版 1 の、履歴のタスク（完了）も、移行で読めることを確かめる。
    /// </summary>
    [Fact]
    public void 版1の完了したタスクも_移行後に読める()
    {
        var id = Guid.NewGuid();
        database.Execute(
            "CREATE TABLE schema_info (version INTEGER NOT NULL);" +
            "INSERT INTO schema_info VALUES (1);" +
            "CREATE TABLE tasks (" +
            "  id TEXT PRIMARY KEY, state INTEGER NOT NULL, project TEXT NULL," +
            "  started_at TEXT NULL, completed_at TEXT NULL, resume_state INTEGER NULL," +
            "  restore_state INTEGER NULL, sort_order INTEGER NULL);" +
            $"INSERT INTO tasks (id, state, project, started_at, completed_at, resume_state, restore_state, sort_order)" +
            $" VALUES ('{id:D}', 3, NULL, NULL, '2026-11-30T09:00:00.0000000+09:00', NULL, 0, NULL);");

        StoredTasks stored = new TaskRepository(database.FilePath).Load(clock);

        TaskItem task = Assert.Single(stored.Tasks);
        Assert.Equal(TaskState.Completed, task.State);
        Assert.Empty(stored.Order.Items);
        Assert.Equal(string.Empty, task.Title);
    }

    /// <summary>
    /// 移行の途中で失敗したとき、版は 1 のまま残り、列も増えていないことを確かめる（トランザクション）。
    /// 失敗は、移行の途中の版の更新で起こす。版の更新の前に、列が増えていれば、部分的な移行になる。
    /// </summary>
    [Fact]
    public void 移行が途中で失敗すると_版1のまま列も増えていない()
    {
        var id = Guid.NewGuid();
        CreateVersion1(stateValue: 0, id);
        // 版の更新（UPDATE schema_info）を、必ず失敗させるトリガー
        database.Execute("CREATE TRIGGER fail_version BEFORE UPDATE ON schema_info BEGIN SELECT RAISE(ABORT, 'テスト用の失敗'); END;");
        var repository = new TaskRepository(database.FilePath);

        Assert.ThrowsAny<Exception>(() => repository.Load(clock));

        Assert.Equal("1", database.ScalarText("SELECT version FROM schema_info;"));
        string columns = database.ScalarText("SELECT group_concat(name) FROM pragma_table_info('tasks');");
        Assert.DoesNotContain("title", columns);
        Assert.DoesNotContain("due_date", columns);
        Assert.DoesNotContain("cancelled_at", columns);
    }

    /// <summary>
    /// 版 2 のデータベース（中止日時の列がない）を作り、指定の状態のタスクを1件入れる。
    /// </summary>
    /// <param name="stateValue">状態の値（4 は中止）。</param>
    /// <param name="restoreStateValue">復帰先の状態の値。</param>
    /// <param name="id">タスクの識別子。</param>
    private void CreateVersion2(int stateValue, int restoreStateValue, Guid id)
    {
        database.Execute(
            "CREATE TABLE schema_info (version INTEGER NOT NULL);" +
            "INSERT INTO schema_info VALUES (2);" +
            "CREATE TABLE tasks (" +
            "  id TEXT PRIMARY KEY, state INTEGER NOT NULL, project TEXT NULL," +
            "  started_at TEXT NULL, completed_at TEXT NULL, resume_state INTEGER NULL," +
            "  restore_state INTEGER NULL, sort_order INTEGER NULL," +
            "  title TEXT NOT NULL DEFAULT '', due_date TEXT NULL);" +
            "INSERT INTO tasks (id, state, project, started_at, completed_at, resume_state, restore_state, sort_order, title, due_date)" +
            $" VALUES ('{id:D}', {stateValue}, '案件C', NULL, NULL, NULL, {restoreStateValue}, NULL, '旧システムの移行を検討する', NULL);");
    }

    /// <summary>
    /// 版 2 のデータベースの、中止のタスクが読め、中止日時は空（NULL）になり、版が 3 に上がることを確かめる。
    /// 中止日時は、いつ中止したかを保存していなかったため復元できない。起動が止まらず、データが失われないことが大事。
    /// </summary>
    [Fact]
    public void 版2の中止したタスクは読めて_中止日時は空になり_版は現行まで上がる()
    {
        var id = Guid.NewGuid();
        CreateVersion2(stateValue: 4, restoreStateValue: 0, id);

        StoredTasks stored = new TaskRepository(database.FilePath).Load(clock);

        TaskItem task = Assert.Single(stored.Tasks);
        Assert.Equal(id, task.Id);
        Assert.Equal(TaskState.Cancelled, task.State);
        Assert.Equal("旧システムの移行を検討する", task.Title);
        Assert.Null(task.CancelledAt);
        // 版 2 から現行の版（秘密のメモの列を足した版）まで、続けて移行する
        Assert.Equal(TaskRepository.CurrentSchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), database.ScalarText("SELECT version FROM schema_info;"));
    }

    /// <summary>
    /// 版 2 から移行したあとの保存で、新しく中止したタスクの中止日時が保存され、次の読み込みで戻ることを確かめる。
    /// </summary>
    [Fact]
    public void 移行のあとに中止して保存すると_中止日時が残る()
    {
        var id = Guid.NewGuid();
        database.Execute(
            "CREATE TABLE schema_info (version INTEGER NOT NULL);" +
            "INSERT INTO schema_info VALUES (2);" +
            "CREATE TABLE tasks (" +
            "  id TEXT PRIMARY KEY, state INTEGER NOT NULL, project TEXT NULL," +
            "  started_at TEXT NULL, completed_at TEXT NULL, resume_state INTEGER NULL," +
            "  restore_state INTEGER NULL, sort_order INTEGER NULL," +
            "  title TEXT NOT NULL DEFAULT '', due_date TEXT NULL);" +
            "INSERT INTO tasks (id, state, project, started_at, completed_at, resume_state, restore_state, sort_order, title, due_date)" +
            $" VALUES ('{id:D}', 0, NULL, NULL, NULL, NULL, NULL, 0, '確認用', NULL);");
        var repository = new TaskRepository(database.FilePath);
        TaskBoard board = repository.LoadBoard(clock);

        board.Cancel(board.Tasks.Single());
        repository.Save(board);
        TaskItem reloaded = new TaskRepository(database.FilePath).Load(clock).Tasks.Single();

        Assert.Equal(TaskState.Cancelled, reloaded.State);
        Assert.Equal(Now, reloaded.CancelledAt);
    }

    /// <summary>
    /// 版 2 から版 3 への移行が途中で失敗したとき、版は 2 のまま残り、列も増えていないことを確かめる（トランザクション）。
    /// </summary>
    [Fact]
    public void 版2からの移行が失敗すると_版2のまま中止日時の列も増えていない()
    {
        var id = Guid.NewGuid();
        CreateVersion2(stateValue: 4, restoreStateValue: 0, id);
        database.Execute("CREATE TRIGGER fail_version BEFORE UPDATE ON schema_info BEGIN SELECT RAISE(ABORT, 'テスト用の失敗'); END;");

        Assert.ThrowsAny<Exception>(() => new TaskRepository(database.FilePath).Load(clock));

        Assert.Equal("2", database.ScalarText("SELECT version FROM schema_info;"));
        string columns = database.ScalarText("SELECT group_concat(name) FROM pragma_table_info('tasks');");
        Assert.DoesNotContain("cancelled_at", columns);
    }
    /// <summary>
    /// 版 3 のデータベース（秘密のメモの列がない）を作り、指定の状態のタスクを1件入れる。
    /// </summary>
    private void CreateVersion3(int stateValue, Guid id)
    {
        database.Execute(
            "CREATE TABLE schema_info (version INTEGER NOT NULL);" +
            "INSERT INTO schema_info VALUES (3);" +
            "CREATE TABLE tasks (" +
            "  id TEXT PRIMARY KEY, state INTEGER NOT NULL, project TEXT NULL," +
            "  started_at TEXT NULL, completed_at TEXT NULL, resume_state INTEGER NULL," +
            "  restore_state INTEGER NULL, sort_order INTEGER NULL," +
            "  title TEXT NOT NULL DEFAULT '', due_date TEXT NULL, cancelled_at TEXT NULL);" +
            "INSERT INTO tasks (id, state, project, started_at, completed_at, resume_state, restore_state, sort_order, title, due_date, cancelled_at)" +
            $" VALUES ('{id:D}', {stateValue}, '案件A', NULL, NULL, NULL, NULL, 0, '移行するタスク', NULL, NULL);");
    }

    /// <summary>
    /// 版 3 のデータベースが読め、メモも下書きも空（メモなし）になり、版が現行まで上がることを確かめる。
    /// 秘密のメモの列を足す移行で、既存のタスクが読めなくなってはならない。
    /// </summary>
    [Fact]
    public void 版3のデータは読めて_メモも下書きも空になり_版は現行まで上がる()
    {
        var id = Guid.NewGuid();
        CreateVersion3(stateValue: 0, id);

        StoredTasks stored = new TaskRepository(database.FilePath).Load(clock);

        TaskItem task = Assert.Single(stored.Tasks);
        Assert.Equal(id, task.Id);
        Assert.Equal("移行するタスク", task.Title);
        Assert.Equal(string.Empty, task.Memo.SavedText);
        Assert.False(task.Memo.HasDraft);
        Assert.Equal(TaskRepository.CurrentSchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), database.ScalarText("SELECT version FROM schema_info;"));
        string columns = database.ScalarText("SELECT group_concat(name) FROM pragma_table_info('tasks');");
        Assert.Contains("memo_text", columns);
        Assert.Contains("memo_draft", columns);
    }

    /// <summary>
    /// 版 3 から移行したあとの保存で、メモと下書きが保存され、次の読み込みで戻ることを確かめる。
    /// </summary>
    [Fact]
    public void 版3から移行したあとにメモを書いて保存すると_メモと下書きが残る()
    {
        var id = Guid.NewGuid();
        CreateVersion3(stateValue: 0, id);
        var repository = new TaskRepository(database.FilePath);
        TaskBoard board = repository.LoadBoard(clock);
        TaskItem task = board.Tasks.Single();
        task.Memo.Edit("保存済みにする内容");
        task.Memo.Commit();
        task.Memo.Edit("下書きの内容");

        repository.Save(board);
        TaskItem reloaded = new TaskRepository(database.FilePath).Load(clock).Tasks.Single();

        Assert.Equal("保存済みにする内容", reloaded.Memo.SavedText);
        Assert.Equal("下書きの内容", reloaded.Memo.DraftText);
    }

    /// <summary>
    /// 版 3 から版 4 への移行が途中で失敗したとき、版は 3 のまま残り、メモの列も増えていないことを確かめる（トランザクション）。
    /// </summary>
    [Fact]
    public void 版3からの移行が失敗すると_版3のままメモの列も増えていない()
    {
        var id = Guid.NewGuid();
        CreateVersion3(stateValue: 0, id);
        database.Execute("CREATE TRIGGER fail_version BEFORE UPDATE ON schema_info BEGIN SELECT RAISE(ABORT, 'テスト用の失敗'); END;");

        Assert.ThrowsAny<Exception>(() => new TaskRepository(database.FilePath).Load(clock));

        Assert.Equal("3", database.ScalarText("SELECT version FROM schema_info;"));
        string columns = database.ScalarText("SELECT group_concat(name) FROM pragma_table_info('tasks');");
        Assert.DoesNotContain("memo_text", columns);
        Assert.DoesNotContain("memo_draft", columns);
    }
}
