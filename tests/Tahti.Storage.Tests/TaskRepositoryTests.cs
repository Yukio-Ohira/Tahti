using Tahti.Core.Tasks;

namespace Tahti.Storage.Tests;

/// <summary>
/// <see cref="TaskRepository"/> の保存と読み込みを、実際の SQLite のファイルで確かめる（要件4章）。
/// </summary>
public sealed class TaskRepositoryTests : IDisposable
{
    private static readonly DateTimeOffset StartTime = new(2026, 12, 2, 9, 0, 0, TimeSpan.FromHours(9));

    private readonly TestClock clock = new(StartTime);
    private readonly TempDatabase database = new();

    /// <summary>
    /// 一時的なデータベースのファイルを消す。
    /// </summary>
    public void Dispose()
    {
        database.Dispose();
    }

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
    /// 保存したデータがなければ、空の内容が読み込まれ、ファイルが作られることを確かめる。
    /// </summary>
    [Fact]
    public void 保存したデータがなければ_空の内容が読み込まれる()
    {
        var repository = new TaskRepository(database.FilePath);

        StoredTasks stored = repository.Load(clock);

        Assert.Empty(stored.Tasks);
        Assert.Empty(stored.Order.Items);
        Assert.True(File.Exists(database.FilePath));
    }

    /// <summary>
    /// 保存して読み込むと、タスクの値と優先順が、そのまま戻ることを確かめる。
    /// 着手前、着手中、保留、完了、中止の5つの状態と、案件、日時、戻り先を含む。
    /// </summary>
    [Fact]
    public void 保存して読み込むと_値と優先順がそのまま戻る()
    {
        TaskItem notStarted = NewTask("案件A");
        TaskItem inProgress = NewTask("案件B");
        inProgress.Start();
        TaskItem onHold = NewTask();
        onHold.Start();
        onHold.Hold();
        TaskItem completed = NewTask("案件A");
        clock.Advance(TimeSpan.FromHours(1));
        completed.Start();
        clock.Advance(TimeSpan.FromHours(2));
        completed.Complete();
        TaskItem cancelled = NewTask("案件C");
        cancelled.Cancel();

        PriorityOrder order = PriorityOrder.FromItems([inProgress, notStarted, onHold]);
        TaskItem[] all = [notStarted, inProgress, onHold, completed, cancelled];
        var repository = new TaskRepository(database.FilePath);

        repository.Save(all, order);
        StoredTasks stored = repository.Load(clock);

        Assert.Equal(5, stored.Tasks.Count);
        foreach (TaskItem original in all)
        {
            TaskItem restored = stored.Tasks.Single(task => task.Id == original.Id);
            Assert.Equal(original.ToSnapshot(), restored.ToSnapshot());
        }

        Assert.Equal(order.Items.Select(task => task.Id), stored.Order.Items.Select(task => task.Id));
    }

    /// <summary>
    /// 日時は、時刻のずれ（オフセット）も含めて、そのまま戻ることを確かめる。
    /// </summary>
    [Fact]
    public void 日時は_時刻のずれも含めてそのまま戻る()
    {
        TaskItem task = NewTask();
        task.Start();
        PriorityOrder order = PriorityOrder.FromItems([task]);
        var repository = new TaskRepository(database.FilePath);

        repository.Save([task], order);
        TaskItem restored = repository.Load(clock).Tasks.Single();

        Assert.Equal(task.StartedAt, restored.StartedAt);
        Assert.Equal(task.StartedAt!.Value.Offset, restored.StartedAt!.Value.Offset);
    }

    /// <summary>
    /// 要件4章の受け入れ条件を確かめる。
    /// 「着手中のタスクを保留にし、中止にする。アプリを再起動する。履歴から戻すと保留に戻り、再開すると着手中に戻る。」
    /// 再起動は、新しい <see cref="TaskRepository"/> と、読み込み直したタスクで表す。
    /// </summary>
    [Fact]
    public void 着手中から保留して中止し_再起動しても_戻すと保留に戻り_再開すると着手中に戻る()
    {
        TaskItem task = NewTask("案件A");
        TaskItem other = NewTask("案件B");
        PriorityOrder order = PriorityOrder.FromItems([task, other]);
        task.Start();
        task.Hold();
        order.Cancel(task);
        new TaskRepository(database.FilePath).Save([task, other], order);

        // 再起動: 新しい TaskRepository で、保存した内容だけから読み込む
        StoredTasks reloaded = new TaskRepository(database.FilePath).Load(clock);
        TaskItem restored = reloaded.Tasks.Single(item => item.Id == task.Id);
        Assert.Equal(TaskState.Cancelled, restored.State);
        Assert.DoesNotContain(restored, reloaded.Order.Items);

        reloaded.Order.RestoreToEnd(restored);
        Assert.Equal(TaskState.OnHold, restored.State);
        Assert.Equal(other.Id, reloaded.Order.Items[0].Id);
        Assert.Equal(task.Id, reloaded.Order.Items[1].Id);

        restored.Resume();
        Assert.Equal(TaskState.InProgress, restored.State);
        Assert.NotNull(restored.StartedAt);
    }

    /// <summary>
    /// 完了したタスクを、保存と読み込みをはさんで一覧へ戻すと、完了日時だけが消え、着手日時は残ることを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 完了したタスクを保存と読み込みをはさんで戻すと_完了日時だけが消える()
    {
        TaskItem task = NewTask();
        task.Start();
        PriorityOrder order = PriorityOrder.FromItems([task]);
        order.Complete(task);
        new TaskRepository(database.FilePath).Save([task], order);

        StoredTasks reloaded = new TaskRepository(database.FilePath).Load(clock);
        TaskItem restored = reloaded.Tasks.Single();
        reloaded.Order.RestoreToEnd(restored);

        Assert.Equal(TaskState.InProgress, restored.State);
        Assert.NotNull(restored.StartedAt);
        Assert.Null(restored.CompletedAt);
    }

    /// <summary>
    /// 優先順は、識別子の並びとも、作った順とも関係なく、保存した順序のまま戻ることを確かめる（要件4章）。
    /// 識別子は乱数なので、識別子が昇順に並ぶタスクを作り、優先順は、その逆順にする。
    /// 読み込みが識別子の順で並べてしまう誤りを、確実に検出するため。
    /// </summary>
    [Fact]
    public void 優先順は_識別子の順とは無関係に_保存した順序のまま戻る()
    {
        // 識別子が昇順になるタスクを、5件作る
        Guid[] ascendingIds = Enumerable.Range(1, 5)
            .Select(n => new Guid($"00000000-0000-0000-0000-{n:D12}"))
            .ToArray();
        TaskItem[] tasks = ascendingIds
            .Select(id => TaskItem.FromSnapshot(new TaskSnapshot(id, TaskState.NotStarted, null, null, null, null, null), clock))
            .ToArray();

        // 優先順は、識別子の逆順にする。先頭が最優先
        PriorityOrder order = PriorityOrder.FromItems(tasks.Reverse());
        var repository = new TaskRepository(database.FilePath);

        repository.Save(tasks, order);
        StoredTasks stored = repository.Load(clock);

        Assert.Equal<Guid>(ascendingIds.Reverse(), stored.Order.Items.Select(task => task.Id));
    }

    /// <summary>
    /// 優先順の並びが、動かした結果のまま保存されることを確かめる（要件2.2、4章）。
    /// </summary>
    [Fact]
    public void 動かした優先順が_そのまま保存される()
    {
        TaskItem a = NewTask("案件A");
        TaskItem b = NewTask("案件B");
        TaskItem c = NewTask("案件A");
        PriorityOrder order = PriorityOrder.FromItems([a, b, c]);
        order.MoveBeforeInProject(c, a);
        var repository = new TaskRepository(database.FilePath);

        repository.Save([a, b, c], order);
        StoredTasks stored = repository.Load(clock);

        Assert.Equal<Guid>([c.Id, b.Id, a.Id], stored.Order.Items.Select(task => task.Id));
        Assert.Equal<string?>(["案件A", "案件B"], stored.Order.GroupByProject().Select(group => group.Project));
    }

    /// <summary>
    /// 保存し直すと、保存済みの内容が置き換わり、古いタスクが残らないことを確かめる。
    /// </summary>
    [Fact]
    public void 保存し直すと_古いタスクは残らない()
    {
        TaskItem first = NewTask();
        TaskItem second = NewTask();
        var repository = new TaskRepository(database.FilePath);
        repository.Save([first, second], PriorityOrder.FromItems([first, second]));

        repository.Save([second], PriorityOrder.FromItems([second]));
        StoredTasks stored = repository.Load(clock);

        Assert.Equal<Guid>([second.Id], stored.Tasks.Select(task => task.Id));
    }

    /// <summary>
    /// 優先順と、保存するタスクが食い違うときは、保存せず、保存済みの内容が残ることを確かめる。
    /// </summary>
    [Fact]
    public void 優先順とタスクが食い違うと_保存せず_保存済みの内容が残る()
    {
        TaskItem saved = NewTask();
        var repository = new TaskRepository(database.FilePath);
        repository.Save([saved], PriorityOrder.FromItems([saved]));

        TaskItem listed = NewTask();
        TaskItem missing = NewTask();
        Assert.Throws<ArgumentException>(() => repository.Save([listed], PriorityOrder.FromItems([listed, missing])));
        Assert.Throws<ArgumentException>(() => repository.Save([listed, missing], PriorityOrder.FromItems([listed])));

        StoredTasks stored = repository.Load(clock);
        Assert.Equal<Guid>([saved.Id], stored.Tasks.Select(task => task.Id));
    }

    /// <summary>
    /// 履歴のタスク（完了・中止）が優先順に含まれる食い違いは、保存せずに拒否し、保存済みの内容が残ることを確かめる（要件4章）。
    /// 保存すると、次の読み込みが失敗する、壊れたデータになってしまう。
    /// </summary>
    [Fact]
    public void 履歴のタスクが優先順に含まれていると_保存せず_保存済みの内容が残る()
    {
        TaskItem saved = NewTask("保存済み");
        var repository = new TaskRepository(database.FilePath);
        repository.Save([saved], PriorityOrder.FromItems([saved]));

        // 優先順には着手前のタスクを入れ、保存するのは、同じ識別子の完了のタスク。優先順と、保存するタスクの状態が食い違う
        TaskItem listed = NewTask("優先順のタスク");
        PriorityOrder order = PriorityOrder.FromItems([listed]);
        TaskItem completedCopy = TaskItem.FromSnapshot(listed.ToSnapshot(), clock);
        completedCopy.Complete();

        Assert.Throws<ArgumentException>(() => repository.Save([completedCopy], order));

        StoredTasks stored = repository.Load(clock);
        Assert.Equal<Guid>([saved.Id], stored.Tasks.Select(task => task.Id));
        Assert.Equal<Guid>([saved.Id], stored.Order.Items.Select(task => task.Id));
    }

    /// <summary>
    /// 書き込みの途中（古い内容を消し、1件目を書いたあと）で失敗しても、保存前の内容がそのまま残ることを確かめる（要件4章）。
    /// 特定の案件名の書き込みだけを拒否するトリガーを、テスト用のデータベースに足し、2件目で失敗させる。
    /// 保存の全体が1つのトランザクションであれば、消した内容も、書いた1件目も、巻き戻る。
    /// </summary>
    [Fact]
    public void 書き込みの途中で失敗しても_保存前の内容がそのまま残る()
    {
        TaskItem saved1 = NewTask("保存済みA");
        TaskItem saved2 = NewTask("保存済みB");
        var repository = new TaskRepository(database.FilePath);
        repository.Save([saved1, saved2], PriorityOrder.FromItems([saved1, saved2]));

        // 案件名が「失敗させる」のタスクの書き込みを、拒否する
        database.Execute("""
            CREATE TRIGGER fail_on_insert BEFORE INSERT ON tasks
            WHEN NEW.project = '失敗させる'
            BEGIN
                SELECT RAISE(ABORT, 'テスト用の失敗');
            END;
            """);

        TaskItem new1 = NewTask("新しい1件目");
        TaskItem new2 = NewTask("失敗させる");
        Assert.ThrowsAny<Exception>(() => repository.Save([new1, new2], PriorityOrder.FromItems([new1, new2])));

        // 保存前の2件が、そのまま残っている。消えていない。新しい1件目も入っていない
        StoredTasks stored = repository.Load(clock);
        Assert.Equal<Guid>([saved1.Id, saved2.Id], stored.Order.Items.Select(task => task.Id));
        Assert.Equal<string?>(["保存済みA", "保存済みB"], stored.Order.Items.Select(task => task.Project));
    }

    /// <summary>
    /// 保存の開始前に、識別子の重複が見つかったときも、保存前の内容が残ることを確かめる。
    /// </summary>
    [Fact]
    public void 保存の途中で失敗しても_保存前の内容が残る()
    {
        TaskItem saved = NewTask("案件A");
        var repository = new TaskRepository(database.FilePath);
        repository.Save([saved], PriorityOrder.FromItems([saved]));

        // 識別子が同じタスクを2件渡す。重複の確認で拒否される前に、書き込みが始まらないことと、
        // 拒否されたあとも、保存前の内容が残ることの両方を確かめる
        TaskItem copy1 = NewTask();
        TaskItem copy2 = TaskItem.FromSnapshot(copy1.ToSnapshot(), clock);
        Assert.Throws<ArgumentException>(() => repository.Save([copy1, copy2], PriorityOrder.FromItems([copy1])));

        StoredTasks stored = repository.Load(clock);
        Assert.Equal<Guid>([saved.Id], stored.Tasks.Select(task => task.Id));
        Assert.Equal("案件A", stored.Tasks.Single().Project);
    }

    /// <summary>
    /// 保存したデータが、状態の遷移の規則に合わないとき、読み込みを拒否することを確かめる。
    /// 保留なのに再開先がない、のような壊れたデータを、そのまま受け入れない。
    /// </summary>
    [Fact]
    public void 状態の遷移の規則に合わないデータは_読み込みを拒否する()
    {
        var repository = new TaskRepository(database.FilePath);
        repository.Load(clock);
        // 保留（2）で、再開先がない
        database.Execute($"INSERT INTO tasks (id, state, project, started_at, completed_at, resume_state, restore_state, sort_order) VALUES ('{Guid.NewGuid():D}', 2, NULL, NULL, NULL, NULL, NULL, 0);");

        Assert.Throws<InvalidTaskSnapshotException>(() => repository.Load(clock));
    }

    /// <summary>
    /// 列に、想定と違う型の値（文字列、小数、BLOB）や、範囲外の値が入っているとき、壊れたデータとして拒否することを確かめる。
    /// SQLite は、列の宣言型を強制しない。INTEGER の列には、文字列や小数が、そのまま入りうる。
    /// 暗黙の変換で、0 などの正しい値として受理してはならない。例外は、壊れたデータを表す <see cref="InvalidDataException"/> に揃える。
    /// なお、TEXT の列に整数を入れると、SQLite が文字列に変換して格納するため、整数のケースは作れない。TEXT の列は、BLOB で確かめる。
    /// </summary>
    /// <param name="values">tasks の1行として挿入する値（id を除く）。</param>
    [Theory]
    [InlineData("'garbage', NULL, NULL, NULL, NULL, NULL, 0")]                         // state が文字列
    [InlineData("0.5, NULL, NULL, NULL, NULL, NULL, 0")]                                 // state が小数
    [InlineData("4294967296, NULL, NULL, NULL, NULL, NULL, 0")]                          // state が int の範囲外
    [InlineData("-1, NULL, NULL, NULL, NULL, NULL, 0")]                                  // state が負
    [InlineData("99, NULL, NULL, NULL, NULL, NULL, 0")]                                  // state が定義にない値
    [InlineData("0, NULL, NULL, NULL, NULL, NULL, 'garbage'")]                         // sort_order が文字列
    [InlineData("0, NULL, NULL, NULL, NULL, NULL, 0.5")]                                 // sort_order が小数
    [InlineData("0, NULL, NULL, NULL, NULL, NULL, -1")]                                  // sort_order が負
    [InlineData("0, NULL, NULL, NULL, NULL, NULL, 4294967296")]                          // sort_order が int の範囲外
    [InlineData("2, NULL, NULL, NULL, 'garbage', NULL, 0")]                            // resume_state が文字列（restore_state の位置は別の入力で確かめる）
    [InlineData("3, NULL, NULL, NULL, NULL, 'garbage', NULL")]                         // restore_state が文字列
    [InlineData("3, NULL, NULL, NULL, NULL, 0.5, NULL")]                                 // restore_state が小数
    [InlineData("1, NULL, '日付ではない', NULL, NULL, NULL, 0")]                       // started_at が日付でない
    [InlineData("1, NULL, X'AABB', NULL, NULL, NULL, 0")]                              // started_at が BLOB（TEXT 列でも、BLOB は変換されずに格納される）
    [InlineData("0, X'AABB', NULL, NULL, NULL, NULL, 0")]                              // project が BLOB
    public void 読み取れない値は_壊れたデータとして拒否する(string values)
    {
        var repository = new TaskRepository(database.FilePath);
        repository.Load(clock);
        database.Execute($"INSERT INTO tasks (id, state, project, started_at, completed_at, resume_state, restore_state, sort_order) VALUES ('{Guid.NewGuid():D}', {values});");

        // 拒否は、壊れたデータを表す InvalidDataException に揃える。FormatException などの下位の例外は、そのまま出さない
        Assert.Throws<InvalidDataException>(() => repository.Load(clock));
    }

    /// <summary>
    /// 識別子の列が、BLOB だったり、識別子の形式でなかったりするとき、壊れたデータとして拒否することを確かめる。
    /// </summary>
    /// <param name="idValue">id の列に入れる値（SQL の式）。</param>
    [Theory]
    [InlineData("X'AABB'")]
    [InlineData("'識別子ではない'")]
    public void 識別子が読み取れない値は_壊れたデータとして拒否する(string idValue)
    {
        var repository = new TaskRepository(database.FilePath);
        repository.Load(clock);
        database.Execute($"INSERT INTO tasks (id, state, project, started_at, completed_at, resume_state, restore_state, sort_order) VALUES ({idValue}, 0, NULL, NULL, NULL, NULL, NULL, 0);");

        Assert.Throws<InvalidDataException>(() => repository.Load(clock));
    }

    /// <summary>
    /// 壊れた値を拒否しても、保存済みの内容を書き換えないことを確かめる。
    /// 読み込みで受理して、再保存すると、壊れた値が正しい値に上書きされ、破損に気付けなくなる（R-003）。
    /// </summary>
    [Fact]
    public void 壊れた値は_拒否したあとも_書き換えられずに残る()
    {
        var repository = new TaskRepository(database.FilePath);
        repository.Load(clock);
        database.Execute($"INSERT INTO tasks (id, state, project, started_at, completed_at, resume_state, restore_state, sort_order) VALUES ('{Guid.NewGuid():D}', 'garbage', NULL, NULL, NULL, NULL, NULL, 0);");

        Assert.Throws<InvalidDataException>(() => repository.Load(clock));
        Assert.Throws<InvalidDataException>(() => repository.Load(clock));
        Assert.Equal("garbage", database.ScalarText("SELECT state FROM tasks;"));
    }

    /// <summary>
    /// 一覧に出るタスクが、優先順の位置を持たないデータは、読み込みを拒否することを確かめる。
    /// </summary>
    [Fact]
    public void 一覧に出るタスクに並び順がないデータは_読み込みを拒否する()
    {
        var repository = new TaskRepository(database.FilePath);
        repository.Load(clock);
        // 着手前（0）で、並び順が NULL
        database.Execute($"INSERT INTO tasks (id, state, project, started_at, completed_at, resume_state, restore_state, sort_order) VALUES ('{Guid.NewGuid():D}', 0, NULL, NULL, NULL, NULL, NULL, NULL);");

        // 保存データの順序の不整合は、読み込みのエラー（InvalidDataException）として拒否する（レビュー R-003）
        Assert.Throws<InvalidDataException>(() => repository.Load(clock));
    }

    /// <summary>
    /// このアプリが扱える版より新しい版のデータは、読み込まないことを確かめる。
    /// 新しい版で保存したデータを、古い版が壊してしまうことを防ぐ。
    /// </summary>
    [Fact]
    public void 新しい版のデータは_読み込まない()
    {
        var repository = new TaskRepository(database.FilePath);
        repository.Load(clock);
        database.Execute($"UPDATE schema_info SET version = {TaskRepository.CurrentSchemaVersion + 1};");

        Assert.Throws<InvalidDataException>(() => repository.Load(clock));
        Assert.Throws<InvalidDataException>(() => repository.Save([], new PriorityOrder()));
    }

    /// <summary>
    /// 新しい版のデータベースは、拒否する前後で、テーブルの構成が変わらないことを確かめる（R-004）。
    /// 現行版の tasks テーブルがない、別の構成のデータベースでも、拒否する前に、テーブルを作ってはならない。
    /// </summary>
    [Fact]
    public void 新しい版のデータベースは_拒否してもテーブルの構成が変わらない()
    {
        database.Execute($"CREATE TABLE schema_info (version INTEGER NOT NULL); INSERT INTO schema_info VALUES ({TaskRepository.CurrentSchemaVersion + 1}); CREATE TABLE future_tasks (x TEXT);");
        string before = database.ScalarText("SELECT group_concat(name) FROM (SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name);");
        var repository = new TaskRepository(database.FilePath);

        Assert.Throws<InvalidDataException>(() => repository.Load(clock));
        Assert.Throws<InvalidDataException>(() => repository.Save([], new PriorityOrder()));

        string after = database.ScalarText("SELECT group_concat(name) FROM (SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name);");
        Assert.Equal(before, after);
        Assert.Equal("future_tasks,schema_info", after);
    }

    /// <summary>
    /// 版の値が、整数でない、または、負のとき、壊れたデータとして拒否することを確かめる（R-003）。
    /// </summary>
    /// <param name="versionValue">schema_info の版の列に入れる値（SQL の式）。</param>
    [Theory]
    [InlineData("'garbage'")]
    [InlineData("1.5")]
    [InlineData("-1")]
    [InlineData("4294967296")]
    public void 版の値が読み取れないデータベースは_壊れたデータとして拒否する(string versionValue)
    {
        var repository = new TaskRepository(database.FilePath);
        repository.Load(clock);
        database.Execute($"UPDATE schema_info SET version = {versionValue};");

        Assert.Throws<InvalidDataException>(() => repository.Load(clock));
        Assert.Throws<InvalidDataException>(() => repository.Save([], new PriorityOrder()));
    }

    /// <summary>
    /// 現行より古い版のデータは、移行の手順がないため、読み込まず、書き換えないことを確かめる。
    /// </summary>
    [Fact]
    public void 古い版のデータは_移行の手順がないため_読み込まない()
    {
        var repository = new TaskRepository(database.FilePath);
        repository.Load(clock);
        database.Execute("UPDATE schema_info SET version = 0;");

        Assert.Throws<InvalidDataException>(() => repository.Load(clock));
        Assert.Throws<InvalidDataException>(() => repository.Save([], new PriorityOrder()));
        Assert.Equal("0", database.ScalarText("SELECT version FROM schema_info;"));
    }

    /// <summary>
    /// 版の記録がなく、ほかのテーブルがあるデータベースは、Tahti のものと判断できないため、何も作らずに拒否することを確かめる。
    /// </summary>
    [Fact]
    public void 版の記録がなく_ほかのテーブルがあるデータベースは_何も作らずに拒否する()
    {
        database.Execute("CREATE TABLE other_app_data (x TEXT); INSERT INTO other_app_data VALUES ('他のアプリのデータ');");
        var repository = new TaskRepository(database.FilePath);

        Assert.Throws<InvalidDataException>(() => repository.Load(clock));
        Assert.Throws<InvalidDataException>(() => repository.Save([], new PriorityOrder()));

        Assert.Equal("other_app_data", database.ScalarText("SELECT group_concat(name) FROM (SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name);"));
        Assert.Equal("他のアプリのデータ", database.ScalarText("SELECT x FROM other_app_data;"));
    }

    /// <summary>
    /// 版の記録が、複数あるデータベースは、どれが正しいか分からないため、拒否することを確かめる。
    /// </summary>
    [Fact]
    public void 版の記録が複数あるデータベースは_拒否する()
    {
        var repository = new TaskRepository(database.FilePath);
        repository.Load(clock);
        database.Execute("INSERT INTO schema_info VALUES (1);");

        Assert.Throws<InvalidDataException>(() => repository.Load(clock));
    }

    /// <summary>
    /// 一覧（TaskBoard）を保存し、読み込み直した一覧を操作して、また保存できることを確かめる。
    /// 画面が使う流れ（起動で読み込み、操作し、保存する）の確認。読み込んだ一覧は、表示した行のどれにも操作できる。
    /// </summary>
    [Fact]
    public void 一覧を保存して読み込み直し_操作して_また保存できる()
    {
        var repository = new TaskRepository(database.FilePath);
        var board = new TaskBoard(clock);
        TaskItem first = board.AddTask("見積書の金額を最終確認する", "案件A");
        board.AddTask("経費精算を出す");
        board.SetDueDate(first, new DateOnly(2026, 12, 1));
        board.Start(first);
        repository.Save(board);

        // 再起動: 新しい TaskRepository で、保存した内容だけから一覧を作る
        TaskBoard reloaded = new TaskRepository(database.FilePath).LoadBoard(clock);
        Assert.Equal<string>(["見積書の金額を最終確認する", "経費精算を出す"], reloaded.OrderedItems.Select(task => task.Title));
        Assert.Equal(new DateOnly(2026, 12, 1), reloaded.OrderedItems[0].DueDate);
        Assert.Equal(TaskState.InProgress, reloaded.OrderedItems[0].State);

        // 読み込んだ一覧の、表示した行のどれにも操作できる（全タスクと優先順が、同じインスタンスであること）
        foreach (TaskItem row in reloaded.OrderedItems.ToList())
        {
            reloaded.AssignProject(row, "案件B");
        }

        reloaded.AdvanceNext(reloaded.OrderedItems[0]);
        reloaded.AdvanceNext(reloaded.OrderedItems[0]);
        new TaskRepository(database.FilePath).Save(reloaded);

        TaskBoard again = new TaskRepository(database.FilePath).LoadBoard(clock);
        Assert.Single(again.OrderedItems);
        Assert.Equal("経費精算を出す", again.OrderedItems[0].Title);
        Assert.Equal("案件B", again.OrderedItems[0].Project);
        Assert.Equal(TaskState.InProgress, again.OrderedItems[0].State);
        Assert.Single(again.Tasks, task => task.State == TaskState.Completed);
    }

    /// <summary>
    /// 読み込んだ一覧が、その後の操作で日時を記録するとき、渡した時刻の取得先を使うことを確かめる。
    /// 本番では現在時刻、テストでは固定した時刻を渡す。読み込みで、時刻の取得先が別のものに替わってはならない。
    /// 読み込んだタスクへの着手と、読み込んだあとに新しく入力したタスクへの着手の、どちらも確かめる。
    /// 前者はタスクが持つ時刻の取得先、後者は一覧が持つ時刻の取得先を使う。
    /// </summary>
    [Fact]
    public void 読み込んだ一覧は_渡した時刻の取得先で日時を記録する()
    {
        var repository = new TaskRepository(database.FilePath);
        var board = new TaskBoard(clock);
        board.AddTask("見積書の金額を最終確認する");
        repository.Save(board);

        // 保存したときと違う時刻を渡して読み込む
        var later = new TestClock(new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.FromHours(9)));
        TaskBoard reloaded = repository.LoadBoard(later);

        // 読み込んだタスクへの着手: タスクが持つ時刻の取得先
        TaskItem loaded = reloaded.OrderedItems[0];
        reloaded.Start(loaded);
        Assert.Equal(later.GetUtcNow(), loaded.StartedAt);

        // 読み込んだあとに入力した新しいタスクへの着手: 一覧が持つ時刻の取得先
        TaskItem added = reloaded.AddTask("経費精算を出す");
        reloaded.Start(added);
        Assert.Equal(later.GetUtcNow(), added.StartedAt);
    }

    /// <summary>
    /// 空のデータベースから、空の一覧を作れることを確かめる（初回の起動）。
    /// </summary>
    [Fact]
    public void 保存したデータがなければ_空の一覧が作られる()
    {
        TaskBoard board = new TaskRepository(database.FilePath).LoadBoard(clock);

        Assert.Empty(board.Tasks);
        Assert.Empty(board.OrderedItems);
    }

    /// <summary>
    /// 保存先のフォルダーがなくても、保存が作ることを確かめる。
    /// </summary>
    [Fact]
    public void 保存先のフォルダーがなくても_作って保存する()
    {
        string nested = Path.Combine(Path.GetDirectoryName(database.FilePath)!, "a", "b", "tasks.db");
        var repository = new TaskRepository(nested);
        TaskItem task = NewTask();

        repository.Save([task], PriorityOrder.FromItems([task]));

        Assert.True(File.Exists(nested));
        Assert.Single(repository.Load(clock).Tasks);
    }

    /// <summary>
    /// 保存と読み込みが終わったあと、ファイルが開いたままにならないことを確かめる（ファイルを消せる）。
    /// </summary>
    [Fact]
    public void 保存と読み込みのあと_ファイルは開いたままにならない()
    {
        var repository = new TaskRepository(database.FilePath);
        TaskItem task = NewTask();
        repository.Save([task], PriorityOrder.FromItems([task]));
        repository.Load(clock);

        File.Delete(database.FilePath);

        Assert.False(File.Exists(database.FilePath));
    }
}
