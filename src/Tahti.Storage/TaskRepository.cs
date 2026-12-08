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
/// 本文、期限、秘密のメモ、下書きは、それぞれの機能を作るときに足す。足すときは、<see cref="CurrentSchemaVersion"/> を上げる。
/// </para>
/// </remarks>
public sealed class TaskRepository
{
    /// <summary>
    /// スキーマの版。保存する項目を足したり変えたりするときに上げる。
    /// </summary>
    public const int CurrentSchemaVersion = 1;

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
                INSERT INTO tasks (id, state, project, started_at, completed_at, resume_state, restore_state, sort_order)
                VALUES ($id, $state, $project, $startedAt, $completedAt, $resumeState, $restoreState, $sortOrder);
                """;
            insert.Parameters.AddWithValue("$id", task.Id.ToString("D"));
            insert.Parameters.AddWithValue("$state", (int)task.State);
            insert.Parameters.AddWithValue("$project", (object?)task.Project ?? DBNull.Value);
            insert.Parameters.AddWithValue("$startedAt", ToText(task.StartedAt));
            insert.Parameters.AddWithValue("$completedAt", ToText(task.CompletedAt));
            insert.Parameters.AddWithValue("$resumeState", ToValue(task.ResumeState));
            insert.Parameters.AddWithValue("$restoreState", ToValue(task.RestoreState));
            insert.Parameters.AddWithValue("$sortOrder", positions.TryGetValue(task.Id, out int position) ? position : DBNull.Value);
            insert.ExecuteNonQuery();
        }

        transaction.Commit();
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

        using SqliteConnection connection = OpenConnection();
        EnsureSchema(connection);

        var tasks = new List<TaskItem>();
        var listed = new List<TaskItem>();

        using SqliteCommand select = connection.CreateCommand();
        select.CommandText = """
            SELECT id, state, project, started_at, completed_at, resume_state, restore_state, sort_order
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
                    ReadState(reader, 6, "restore_state"));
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
        EnsureOrderMatches(tasks, order);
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
    private static void EnsureSchema(SqliteConnection connection)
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
                throw new InvalidDataException($"保存したデータの版（{version}）が、このアプリが扱える版（{CurrentSchemaVersion}）より古く、移行の手順がありません。");
            }

            return;
        }

        if (HasAnyTable(connection))
        {
            throw new InvalidDataException("版の記録（schema_info）がなく、ほかのテーブルがあります。Tahti のデータベースとして扱えません。");
        }

        // 何もないデータベース。新しいデータベースとして初期化する。テーブルの作成と版の記録は、1つのトランザクションにする
        using SqliteTransaction transaction = connection.BeginTransaction();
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
                    sort_order INTEGER NULL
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

        transaction.Commit();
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
