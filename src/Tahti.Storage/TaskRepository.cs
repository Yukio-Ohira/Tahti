using System.Globalization;
using Microsoft.Data.Sqlite;
using Tahti.Core.Tasks;

namespace Tahti.Storage;

/// <summary>
/// タスクと優先順を、SQLite のファイルに保存し、読み込む。
/// </summary>
/// <remarks>
/// <para>
/// 保存は、全タスクと優先順を、1つのトランザクションで書き込む（要件4章）。途中で失敗したときは、保存前の内容が残る。
/// 状態、復帰先、完了日時と、並び順が、食い違った形で保存されることはない。
/// </para>
/// <para>
/// 読み込みでは、保存した値が状態の遷移の規則に合うかを確かめる（<see cref="TaskSnapshot.EnsureConsistent"/>）。
/// 合わない値があれば、壊れたデータとして <see cref="InvalidTaskSnapshotException"/> を投げる。
/// </para>
/// <para>
/// 保存するのは、タスクの識別子、状態、案件、着手日時、完了日時、再開先、復帰先、並び順。
/// 版 2 で、本文（title）と期限（due_date）を足した。秘密のメモ、下書きは、それぞれの機能を作るときに足す。足すときは、<see cref="CurrentSchemaVersion"/> を上げる。
/// </para>
/// </remarks>
public sealed class TaskRepository
{
    /// <summary>
    /// スキーマの版。保存する項目を足したり変えたりするときに上げる。
    /// </summary>
    public const int CurrentSchemaVersion = 4;

    private readonly string connectionString;

    /// <summary>
    /// 保存先のファイルを指定して作る。ファイルがなければ、最初の保存または読み込みで作る。
    /// </summary>
    /// <param name="databasePath">SQLite のファイルのパス。</param>
    public TaskRepository(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(databasePath),
            Mode = SqliteOpenMode.ReadWriteCreate,
            // 接続は、操作のたびに開いて閉じる。接続を使い回さず、ファイルを開いたままにしない
            Pooling = false,
        }.ToString();
    }

    /// <summary>
    /// 全タスクと優先順を保存する。保存済みの内容は、すべて置き換える。
    /// </summary>
    /// <param name="tasks">保存するすべてのタスク。一覧に出るタスクと、履歴のタスクを含む。</param>
    /// <param name="order">優先順。一覧に出るタスクだけが含まれる。</param>
    /// <exception cref="ArgumentException">優先順のタスクが、保存するタスクに含まれないとき。または、一覧に出るタスクが優先順にないとき。</exception>
    public void Save(IEnumerable<TaskItem> tasks, PriorityOrder order)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(order);
        List<TaskItem> all = tasks.ToList();
        EnsureOrderMatches(all, order);

        // 優先順の位置（0 から）。優先順にないタスク（履歴）は、位置を持たない
        Dictionary<Guid, int> positions = order.Items
            .Select((task, index) => (task.Id, index))
            .ToDictionary(pair => pair.Id, pair => pair.index);

        using SqliteConnection connection = OpenConnection();
        EnsureSchema(connection);
        using SqliteTransaction transaction = connection.BeginTransaction();

        using (SqliteCommand clear = connection.CreateCommand())
        {
            clear.Transaction = transaction;
            clear.CommandText = "DELETE FROM tasks;";
            clear.ExecuteNonQuery();
        }

        foreach (TaskItem task in all)
        {
            using SqliteCommand insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO tasks (id, state, project, started_at, completed_at, resume_state, restore_state, sort_order, title, due_date, cancelled_at, memo_text, memo_draft)
                VALUES ($id, $state, $project, $startedAt, $completedAt, $resumeState, $restoreState, $sortOrder, $title, $dueDate, $cancelledAt, $memoText, $memoDraft);
                """;
            insert.Parameters.AddWithValue("$id", task.Id.ToString("D"));
            insert.Parameters.AddWithValue("$state", (int)task.State);
            insert.Parameters.AddWithValue("$project", (object?)task.Project ?? DBNull.Value);
            insert.Parameters.AddWithValue("$startedAt", ToText(task.StartedAt));
            insert.Parameters.AddWithValue("$completedAt", ToText(task.CompletedAt));
            insert.Parameters.AddWithValue("$cancelledAt", ToText(task.CancelledAt));
            // 秘密のメモ（要件2.5）。保存済みの本文と、下書き。メモがなければ NULL
            insert.Parameters.AddWithValue("$memoText", ToStoredText(task.Memo.SavedText));
            insert.Parameters.AddWithValue("$memoDraft", (object?)task.Memo.DraftText ?? DBNull.Value);
            insert.Parameters.AddWithValue("$resumeState", ToValue(task.ResumeState));
            insert.Parameters.AddWithValue("$restoreState", ToValue(task.RestoreState));
            insert.Parameters.AddWithValue("$sortOrder", positions.TryGetValue(task.Id, out int position) ? position : DBNull.Value);
            insert.Parameters.AddWithValue("$title", task.Title);
            insert.Parameters.AddWithValue("$dueDate", task.DueDate is { } due ? due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : DBNull.Value);
            insert.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    /// <summary>
    /// 一覧（<see cref="TaskBoard"/>）の内容を保存する。画面は、操作のたびに、この入口を使う。
    /// </summary>
    /// <remarks>
    /// 一覧は、状態と優先順が整合した状態でしか作れない（<see cref="TaskBoard.From"/>）。
    /// そのため、ここでは、現在の優先順の並びを、そのまま保存に渡す。
    /// </remarks>
    /// <param name="board">保存する一覧。</param>
    /// <exception cref="SaveFailedException">保存に失敗したとき。保存先は、保存前の内容のまま残る。</exception>
    public void Save(TaskBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        try
        {
            Save(board.Tasks, PriorityOrder.FromItems(board.OrderedItems));
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            // 保存先への書き込みの失敗（SQLite・ファイル・アクセス権）を、保存の失敗として包む（レビュー R-001）
            throw new SaveFailedException("一覧を保存できませんでした。", ex);
        }
    }

    /// <summary>
    /// 保存した内容から、一覧（<see cref="TaskBoard"/>）を作る。保存したデータがなければ、空の一覧を返す。
    /// </summary>
    /// <param name="timeProvider">この後の操作で、日時を記録するときの現在時刻の取得先。</param>
    /// <returns>保存した内容の一覧。</returns>
    /// <exception cref="InvalidTaskSnapshotException">保存した値が、状態の遷移の規則に合わないとき。</exception>
    /// <exception cref="InvalidDataException">保存したデータの形式が、想定と違うとき。一覧の整合が取れないときを含む。</exception>
    public TaskBoard LoadBoard(TimeProvider timeProvider)
    {
        StoredTasks stored = Load(timeProvider);
        try
        {
            return TaskBoard.From(stored.Tasks, stored.Order.Items, timeProvider);
        }
        catch (ArgumentException ex)
        {
            // Load の検証を通ったあとでも、一覧の整合（TaskBoard.From）で拒否されることがある。
            // それは保存データの問題なので、読み込みのエラー（InvalidDataException）として扱う（レビュー R-003）
            throw new InvalidDataException("保存したデータの一覧の整合が取れません。", ex);
        }
    }

    /// <summary>
    /// 保存したすべてのタスクと優先順を読み込む。保存したデータがなければ、空の内容を返す。
    /// </summary>
    /// <param name="timeProvider">読み込んだタスクが、この後の操作で日時を記録するときの、現在時刻の取得先。</param>
    /// <returns>すべてのタスクと、優先順。</returns>
    /// <exception cref="InvalidTaskSnapshotException">保存した値が、状態の遷移の規則に合わないとき。</exception>
    /// <exception cref="InvalidDataException">保存したデータの形式が、想定と違うとき（版が新しい、値が読み取れないなど）。</exception>
    public StoredTasks Load(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        // 読み込み全体を1つのトランザクションにする。版の移行は、中身の検証が通ったときだけ確定する。
        // 検証に失敗して例外になると、移行（列の追加と版の更新）は取り消され、保存先は変わらない（要件4章、レビュー R-002）。
        using SqliteConnection connection = OpenConnection();
        using SqliteTransaction transaction = connection.BeginTransaction();
        EnsureSchema(connection, transaction);

        var tasks = new List<TaskItem>();
        var listed = new List<TaskItem>();

        using SqliteCommand select = connection.CreateCommand();
        select.CommandText = """
            SELECT id, state, project, started_at, completed_at, resume_state, restore_state, sort_order, title, due_date, cancelled_at, memo_text, memo_draft
            FROM tasks
            ORDER BY sort_order IS NULL, sort_order, id;
            """;
        using SqliteDataReader reader = select.ExecuteReader();
        while (reader.Read())
        {
            TaskItem task;
            try
            {
                var snapshot = new TaskSnapshot(
                    Guid.ParseExact(ReadText(reader, 0, "id") ?? throw new InvalidDataException("保存したタスクの識別子（id）が空です。"), "D"),
                    ReadState(reader, 1, "state") ?? throw new InvalidDataException("保存したタスクの状態（state）が空です。"),
                    ReadText(reader, 2, "project"),
                    ReadTime(reader, 3, "started_at"),
                    ReadTime(reader, 4, "completed_at"),
                    ReadState(reader, 5, "resume_state"),
                    ReadState(reader, 6, "restore_state"),
                    ReadText(reader, 8, "title") ?? string.Empty,
                    ReadDate(reader, 9, "due_date"),
                    ReadTime(reader, 10, "cancelled_at"),
                    ReadText(reader, 11, "memo_text"),
                    ReadText(reader, 12, "memo_draft"));
                task = TaskItem.FromSnapshot(snapshot, timeProvider);
            }
            catch (FormatException ex)
            {
                // 識別子や日時の文字列が、決まった形式でないとき
                throw new InvalidDataException("保存したタスクの値が読み取れません。", ex);
            }

            tasks.Add(task);
            int? sortOrder = ReadInteger(reader, 7, "sort_order", minimum: 0, maximum: int.MaxValue);
            if (sortOrder is not null)
            {
                listed.Add(task);
            }
        }

        // 優先順は、SQL の ORDER BY（sort_order の昇順）で決まる。ここでは並べ替えない
        PriorityOrder order = PriorityOrder.FromItems(listed);
        try
        {
            EnsureOrderMatches(tasks, order);
        }
        catch (ArgumentException ex)
        {
            // 保存データの順序の不整合は、読み込みのエラーとして扱う（レビュー R-003）
            throw new InvalidDataException("保存したデータの優先順が、タスクと食い違っています。", ex);
        }

        // ここまで例外がなければ、移行を含めて確定する。例外のときは、using により取り消される
        transaction.Commit();
        return new StoredTasks(tasks.AsReadOnly(), order);
    }

    /// <summary>
    /// 接続を開く。
    /// </summary>
    private SqliteConnection OpenConnection()
    {
        string? directory = Path.GetDirectoryName(new SqliteConnectionStringBuilder(connectionString).DataSource);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    /// <summary>
    /// スキーマの版を確かめ、新しいデータベースならテーブルを作る。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 版の確認は、テーブルを作るより先に行う。保存したデータの版が新しいとき、読み書きを拒否する前に、
    /// そのデータベースを変更しないためである。
    /// </para>
    /// <list type="bullet">
    /// <item>何もないデータベースは、新しいデータベースとして、テーブルを作り、現行の版を記録する。</item>
    /// <item>版の記録（schema_info）があれば、その版を確かめる。現行より新しいときは、何も作らずに拒否する。</item>
    /// <item>版の記録がなく、ほかのテーブルがあるデータベースは、Tahti のものか分からないため、何も作らずに拒否する。</item>
    /// </list>
    /// </remarks>
    /// <exception cref="InvalidDataException">版が新しい、版の値が読み取れない、または Tahti のデータベースと判断できないとき。</exception>
    private static void EnsureSchema(SqliteConnection connection, SqliteTransaction? outer = null)
    {
        bool hasVersionTable = TableExists(connection, "schema_info");
        if (hasVersionTable)
        {
            using SqliteCommand select = connection.CreateCommand();
            select.CommandText = "SELECT version FROM schema_info;";
            using SqliteDataReader reader = select.ExecuteReader();
            if (!reader.Read())
            {
                throw new InvalidDataException("保存したデータの版の記録（schema_info）が空です。");
            }

            int version = ReadInteger(reader, 0, "version", minimum: 0, maximum: int.MaxValue)
                ?? throw new InvalidDataException("保存したデータの版が空です。");
            if (reader.Read())
            {
                throw new InvalidDataException("保存したデータの版の記録（schema_info）が、複数あります。");
            }

            if (version > CurrentSchemaVersion)
            {
                throw new InvalidDataException($"保存したデータの版（{version}）が、このアプリが扱える版（{CurrentSchemaVersion}）より新しいため、読み込めません。");
            }

            if (version < CurrentSchemaVersion)
            {
                MigrateToCurrent(connection, outer, version);
            }

            return;
        }

        if (HasAnyTable(connection))
        {
            throw new InvalidDataException("版の記録（schema_info）がなく、ほかのテーブルがあります。Tahti のデータベースとして扱えません。");
        }

        // 何もないデータベース。新しいデータベースとして初期化する。テーブルの作成と版の記録は、1つのトランザクションにする。
        // 外側（読み込み全体）のトランザクションがあれば、そこに含める（同じ接続で2つ目のトランザクションは開けないため）
        using SqliteTransaction? own = outer is null ? connection.BeginTransaction() : null;
        SqliteTransaction transaction = outer ?? own!;
        using (SqliteCommand create = connection.CreateCommand())
        {
            create.Transaction = transaction;
            create.CommandText = """
                CREATE TABLE schema_info (version INTEGER NOT NULL);

                CREATE TABLE tasks (
                    id TEXT PRIMARY KEY,
                    state INTEGER NOT NULL,
                    project TEXT NULL,
                    started_at TEXT NULL,
                    completed_at TEXT NULL,
                    resume_state INTEGER NULL,
                    restore_state INTEGER NULL,
                    sort_order INTEGER NULL,
                    title TEXT NOT NULL DEFAULT '',
                    due_date TEXT NULL,
                    cancelled_at TEXT NULL,
                    memo_text TEXT NULL,
                    memo_draft TEXT NULL
                );
                """;
            create.ExecuteNonQuery();
        }

        using (SqliteCommand insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = "INSERT INTO schema_info (version) VALUES ($version);";
            insert.Parameters.AddWithValue("$version", CurrentSchemaVersion);
            insert.ExecuteNonQuery();
        }

        if (outer is null)
        {
            transaction.Commit();
        }
    }

    /// <summary>
    /// 古い版のデータベースを、現行の版まで移行する。版 N から版 N+1 の手順を、現行の版になるまで続けて実行する。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 版を1つずつ上げる手順に分けているのは、版 1 のデータも、版 2 を経て現行の版まで移行できるようにするためである。
    /// 現行の版が上がったときは、手順を1つ足すだけでよい。
    /// </para>
    /// <para>
    /// 移行全体を1つのトランザクションで行う。途中で失敗すると、列は足されず、版も元のまま残る。
    /// 読み込み全体のトランザクション（<paramref name="outer"/>）があれば、そこに含め、検証が通ったときだけ確定する。
    /// </para>
    /// </remarks>
    /// <param name="connection">接続。</param>
    /// <param name="outer">読み込み全体のトランザクション。なければ null。</param>
    /// <param name="fromVersion">移行前の版。現行の版より小さいこと。</param>
    /// <exception cref="InvalidDataException">この版からの移行の手順がないとき。</exception>
    private static void MigrateToCurrent(SqliteConnection connection, SqliteTransaction? outer, int fromVersion)
    {
        // 外側のトランザクション（読み込み全体）があれば、そこに含める。無ければ、この移行だけで確定する
        using SqliteTransaction? own = outer is null ? connection.BeginTransaction() : null;
        SqliteTransaction transaction = outer ?? own!;

        for (int version = fromVersion; version < CurrentSchemaVersion; version++)
        {
            switch (version)
            {
                case 1:
                    MigrateFromVersion1(connection, transaction);
                    break;
                case 2:
                    MigrateFromVersion2(connection, transaction);
                    break;
                case 3:
                    MigrateFromVersion3(connection, transaction);
                    break;
                default:
                    throw new InvalidDataException($"保存したデータの版（{version}）が、このアプリが扱える版（{CurrentSchemaVersion}）より古く、移行の手順がありません。");
            }
        }

        using (SqliteCommand update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = "UPDATE schema_info SET version = $version;";
            update.Parameters.AddWithValue("$version", CurrentSchemaVersion);
            update.ExecuteNonQuery();
        }

        // 自分で作ったトランザクションだけ確定する。外側（読み込み全体）があれば、その確定に任せる
        if (own is not null)
        {
            own.Commit();
        }
    }

    /// <summary>
    /// 版 1 から版 2 への移行の手順。本文（title）と期限（due_date）の列を足す。
    /// </summary>
    /// <remarks>既存の行は、本文が空、期限が NULL になる。版の記録の更新は、呼び出し側（<see cref="MigrateToCurrent"/>）が最後に1回行う。</remarks>
    private static void MigrateFromVersion1(SqliteConnection connection, SqliteTransaction transaction)
    {
        // 列ごとに別のコマンドにしている。1つのコマンドに複数の文をまとめても実行できるが、
        // 列の追加を1つずつ読めるようにするため、分けて書く
        AddColumn(connection, transaction, "ALTER TABLE tasks ADD COLUMN title TEXT NOT NULL DEFAULT '';");
        AddColumn(connection, transaction, "ALTER TABLE tasks ADD COLUMN due_date TEXT NULL;");
    }

    /// <summary>
    /// 版 2 から版 3 への移行の手順。中止日時（cancelled_at）の列を足す（要件2.4、4章）。
    /// </summary>
    /// <remarks>
    /// 既存の中止のタスクは、中止日時が NULL になる。いつ中止したかは、保存していなかったため復元できない。
    /// 履歴では、中止日時のない中止のタスクを、新しい順の最後に置く。
    /// </remarks>
    private static void MigrateFromVersion2(SqliteConnection connection, SqliteTransaction transaction)
    {
        AddColumn(connection, transaction, "ALTER TABLE tasks ADD COLUMN cancelled_at TEXT NULL;");
    }

    /// <summary>
    /// 版 3 から版 4 への移行の手順。秘密のメモ（保存済みの本文と下書き）の列を足す（要件2.5）。
    /// </summary>
    /// <remarks>
    /// 既存のタスクは、メモも下書きも NULL（メモなし）になる。版の記録の更新は、呼び出し側が最後に1回行う。
    /// </remarks>
    private static void MigrateFromVersion3(SqliteConnection connection, SqliteTransaction transaction)
    {
        AddColumn(connection, transaction, "ALTER TABLE tasks ADD COLUMN memo_text TEXT NULL;");
        AddColumn(connection, transaction, "ALTER TABLE tasks ADD COLUMN memo_draft TEXT NULL;");
    }

    /// <summary>
    /// 列を足す SQL を、トランザクションの中で実行する。
    /// </summary>
    private static void AddColumn(SqliteConnection connection, SqliteTransaction transaction, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// 指定した名前のテーブルが、データベースにあるかを返す。
    /// </summary>
    private static bool TableExists(SqliteConnection connection, string name)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteScalar() is not null;
    }

    /// <summary>
    /// データベースに、SQLite の内部テーブル以外のテーブルが、1つでもあるかを返す。
    /// </summary>
    private static bool HasAnyTable(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' LIMIT 1;";
        return command.ExecuteScalar() is not null;
    }

    /// <summary>
    /// 優先順と、保存するタスクが、食い違っていないことを確かめる。
    /// </summary>
    /// <remarks>
    /// 次の3つを、すべて確かめる。
    /// <list type="bullet">
    /// <item>保存するタスクの識別子が、重複していない。</item>
    /// <item>優先順にあるタスクは、すべて保存するタスクに含まれる。</item>
    /// <item>保存するタスクが一覧に出る状態であることと、優先順にあることが、一致する。
    /// 一覧に出るタスクは優先順にあり、履歴（完了・中止）のタスクは優先順にない。</item>
    /// </list>
    /// 優先順にあるタスクは、同じ識別子の別のオブジェクトでも、保存する側の状態で判定する。
    /// 優先順に渡したオブジェクトと、保存するオブジェクトが別のとき、状態が食い違うことがあるためである。
    /// </remarks>
    private static void EnsureOrderMatches(List<TaskItem> tasks, PriorityOrder order)
    {
        var ids = tasks.Select(task => task.Id).ToHashSet();
        if (ids.Count != tasks.Count)
        {
            throw new ArgumentException("同じ識別子のタスクが、重複しています。", nameof(tasks));
        }

        var ordered = order.Items.Select(task => task.Id).ToHashSet();
        foreach (Guid id in ordered)
        {
            if (!ids.Contains(id))
            {
                throw new ArgumentException("優先順にあるタスクが、保存するタスクに含まれていません。", nameof(order));
            }
        }

        // 保存する側のタスクの状態で、一覧に出るかと、優先順にあるかを、双方向で突き合わせる
        foreach (TaskItem task in tasks)
        {
            bool shownInList = task.State.IsShownInList();
            bool inOrder = ordered.Contains(task.Id);
            if (shownInList && !inOrder)
            {
                throw new ArgumentException("一覧に出るタスクが、優先順にありません。", nameof(order));
            }

            if (!shownInList && inOrder)
            {
                throw new ArgumentException("一覧に出ないタスク（完了・中止）が、優先順にあります。", nameof(order));
            }
        }
    }

    /// <summary>
    /// 日時を、往復で変わらない文字列にする。値がなければ NULL。
    /// </summary>
    /// <summary>
    /// メモの保存済みの本文を、保存する値にする。空文字は、メモがない（NULL）と同じ扱いで、NULL で保存する。
    /// </summary>
    private static object ToStoredText(string text)
    {
        return text.Length == 0 ? DBNull.Value : text;
    }

    private static object ToText(DateTimeOffset? value)
    {
        return value is null ? DBNull.Value : value.Value.ToString("O", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 状態を、保存する数値にする。値がなければ NULL。
    /// </summary>
    private static object ToValue(TaskState? value)
    {
        return value is null ? DBNull.Value : (int)value.Value;
    }

    /// <summary>
    /// 列の値を、整数として読む。NULL なら null。
    /// </summary>
    /// <remarks>
    /// SQLite は、列の宣言型（INTEGER）を強制しない。文字列や小数が入っていても、GetInt32 は 0 に変換して受理してしまう。
    /// そのため、実際に格納された型が整数であることと、値の範囲を、自分で確認する。
    /// </remarks>
    /// <exception cref="InvalidDataException">整数でない、または、範囲外のとき。</exception>
    private static int? ReadInteger(SqliteDataReader reader, int ordinal, string column, int minimum, int maximum)
    {
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        object value = reader.GetValue(ordinal);
        if (value is not long number)
        {
            throw new InvalidDataException($"保存した値（{column}）が、整数ではありません（{value.GetType().Name}）。");
        }

        if (number < minimum || number > maximum)
        {
            throw new InvalidDataException($"保存した値（{column}）が、範囲外です（{number}）。");
        }

        return (int)number;
    }

    /// <summary>
    /// 列の値を、文字列として読む。NULL なら null。文字列でない値は、変換せずに拒否する。
    /// </summary>
    /// <exception cref="InvalidDataException">文字列でないとき。</exception>
    private static string? ReadText(SqliteDataReader reader, int ordinal, string column)
    {
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        object value = reader.GetValue(ordinal);
        return value as string
            ?? throw new InvalidDataException($"保存した値（{column}）が、文字列ではありません（{value.GetType().Name}）。");
    }

    /// <summary>
    /// 列の値を、状態として読む。NULL なら null。定義にない値は拒否する。
    /// </summary>
    /// <exception cref="InvalidDataException">整数でない、または、定義にない状態の値のとき。</exception>
    private static TaskState? ReadState(SqliteDataReader reader, int ordinal, string column)
    {
        int? number = ReadInteger(reader, ordinal, column, minimum: 0, maximum: int.MaxValue);
        if (number is null)
        {
            return null;
        }

        var state = (TaskState)number.Value;
        if (!Enum.IsDefined(state))
        {
            throw new InvalidDataException($"保存した値（{column}）が、定義にない状態です（{number}）。");
        }

        return state;
    }

    /// <summary>
    /// 列の値を、日付（期限）として読む。NULL なら null。
    /// </summary>
    /// <exception cref="InvalidDataException">文字列でないとき。</exception>
    /// <exception cref="FormatException">日付の形式（yyyy-MM-dd）でないとき。</exception>
    private static DateOnly? ReadDate(SqliteDataReader reader, int ordinal, string column)
    {
        string? text = ReadText(reader, ordinal, column);
        return text is null
            ? null
            : DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 列の値を、日時として読む。NULL なら null。
    /// </summary>
    /// <exception cref="InvalidDataException">文字列でないとき。</exception>
    /// <exception cref="FormatException">日時の形式でないとき。</exception>
    private static DateTimeOffset? ReadTime(SqliteDataReader reader, int ordinal, string column)
    {
        string? text = ReadText(reader, ordinal, column);
        return text is null
            ? null
            : DateTimeOffset.ParseExact(text, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    }
}
