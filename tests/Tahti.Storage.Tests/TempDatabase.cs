using Microsoft.Data.Sqlite;

namespace Tahti.Storage.Tests;

/// <summary>
/// テスト用の、一時的な SQLite のファイル。破棄すると、ファイルを消す。
/// </summary>
public sealed class TempDatabase : IDisposable
{
    private readonly string directory;

    /// <summary>
    /// 一時フォルダーに、空のデータベースのパスを用意する。ファイルは、最初の保存または読み込みで作られる。
    /// </summary>
    public TempDatabase()
    {
        directory = Path.Combine(Path.GetTempPath(), "tahti-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        FilePath = Path.Combine(directory, "tasks.db");
    }

    /// <summary>データベースのファイルのパス。</summary>
    public string FilePath { get; }

    /// <summary>
    /// SQL を直接実行する。壊れたデータや新しい版のデータを、テストで作るために使う。
    /// </summary>
    /// <param name="sql">実行する SQL。</param>
    public void Execute(string sql)
    {
        var builder = new SqliteConnectionStringBuilder { DataSource = FilePath, Pooling = false };
        using var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// SQL を実行し、1行目1列目の値を文字列で返す。結果がなければ、空の文字列を返す。
    /// 保存済みの内容が書き換わっていないことの確認に使う。
    /// </summary>
    /// <param name="sql">実行する SQL。</param>
    /// <returns>1行目1列目の値の文字列。</returns>
    public string ScalarText(string sql)
    {
        var builder = new SqliteConnectionStringBuilder { DataSource = FilePath, Pooling = false };
        using var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
    }

    /// <summary>
    /// 一時フォルダーごと、ファイルを消す。
    /// </summary>
    public void Dispose()
    {
        // 接続は Pooling = false で、使うたびに閉じている。フォルダーを再帰で消す
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
