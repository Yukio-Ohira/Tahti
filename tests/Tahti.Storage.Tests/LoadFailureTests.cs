namespace Tahti.Storage.Tests;

/// <summary>
/// 読み込みが失敗したとき、保存先が変わらないこと、保存データの不整合が読み込みのエラーになることを、実際の SQLite のファイルで確かめる（レビュー R-002、R-003）。
/// </summary>
/// <remarks>
/// 読み込みが失敗したときは、版の移行を含めて、保存先を変えない。理由を出して起動を止めるには、この前提が要る（要件4章）。
/// </remarks>
public sealed class LoadFailureTests : IDisposable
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
    /// 版 1 のデータベースに、整合しない値（保留で再開先がない）を置き、読み込みが失敗するとき、版と列が変わらないことを確かめる（R-002）。
    /// 失敗のあとに、保存先を読み直しても、版 1 のまま残っていることを確かめる。
    /// </summary>
    [Fact]
    public void 移行を伴う読み込みが失敗しても_版と列は変わらない()
    {
        var id = Guid.NewGuid();
        database.Execute(
            "CREATE TABLE schema_info (version INTEGER NOT NULL);" +
            "INSERT INTO schema_info VALUES (1);" +
            "CREATE TABLE tasks (id TEXT PRIMARY KEY, state INTEGER NOT NULL, project TEXT NULL," +
            "  started_at TEXT NULL, completed_at TEXT NULL, resume_state INTEGER NULL," +
            "  restore_state INTEGER NULL, sort_order INTEGER NULL);" +
            $"INSERT INTO tasks (id, state, project, started_at, completed_at, resume_state, restore_state, sort_order)" +
            $" VALUES ('{id:D}', 2, '案件A', NULL, NULL, NULL, NULL, 0);");
        string columnsBefore = database.ScalarText("SELECT group_concat(name) FROM pragma_table_info('tasks');");

        var repository = new TaskRepository(database.FilePath);
        Assert.ThrowsAny<Exception>(() => repository.LoadBoard(clock));

        Assert.Equal("1", database.ScalarText("SELECT version FROM schema_info;"));
        Assert.Equal(columnsBefore, database.ScalarText("SELECT group_concat(name) FROM pragma_table_info('tasks');"));
    }

    /// <summary>
    /// 版 2 のデータベースに、一覧に出るのに優先順にない行（着手前で並び順がない）を置くと、読み込みは
    /// 読み込みのエラー（InvalidDataException）として拒否することを確かめる（R-003）。
    /// 起動の処理は、このエラーを想定内として、理由を出して止める。
    /// </summary>
    [Fact]
    public void 保存データの順序の不整合は_読み込みのエラーとして拒否する()
    {
        var id = Guid.NewGuid();
        database.Execute(
            "CREATE TABLE schema_info (version INTEGER NOT NULL);" +
            "INSERT INTO schema_info VALUES (2);" +
            "CREATE TABLE tasks (id TEXT PRIMARY KEY, state INTEGER NOT NULL, project TEXT NULL," +
            "  started_at TEXT NULL, completed_at TEXT NULL, resume_state INTEGER NULL," +
            "  restore_state INTEGER NULL, sort_order INTEGER NULL, title TEXT NOT NULL DEFAULT '', due_date TEXT NULL);" +
            $"INSERT INTO tasks (id, state, project, started_at, completed_at, resume_state, restore_state, sort_order, title, due_date)" +
            $" VALUES ('{id:D}', 0, NULL, NULL, NULL, NULL, NULL, NULL, '本文', NULL);");

        var repository = new TaskRepository(database.FilePath);
        Assert.Throws<InvalidDataException>(() => repository.LoadBoard(clock));
    }
}
