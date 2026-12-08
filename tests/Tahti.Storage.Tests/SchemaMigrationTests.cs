using Tahti.Core.Tasks;

namespace Tahti.Storage.Tests;

/// <summary>
/// 版 1 のデータベースから版 2 への移行を、実際の SQLite のファイルで確かめる。
/// </summary>
/// <remarks>
/// 版 1 の定義は、本文と期限の列を持たない時点のものを、テストの中で再現する。
/// 既存の利用者のデータは、この移行で読めなくなってはならない。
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
    /// 版 1 のデータベースを読み込めて、本文は空、期限は NULL になり、版が 2 に上がることを確かめる。
    /// </summary>
    [Fact]
    public void 版1のデータは読めて_本文は空_期限はNULLになり_版は2に上がる()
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
        Assert.Equal("2", database.ScalarText("SELECT version FROM schema_info;"));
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
    }
}
