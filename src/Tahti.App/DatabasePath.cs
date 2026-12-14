using System.IO;

namespace Tahti.App;

/// <summary>
/// 保存先のファイルの場所を決める（要件4章）。
/// </summary>
/// <remarks>
/// <para>
/// 既定の場所は、利用者のローカルのアプリデータ（%LOCALAPPDATA%\Tahti\tasks.db）。端末内に置き、共有フォルダや同期フォルダには置かない（要件4章）。
/// </para>
/// <para>
/// 開発や確認のときは、環境変数 <c>TAHTI_DB_PATH</c> で別の場所を指定できる。実際の利用データを触らずに、画面を確かめるためである。
/// </para>
/// </remarks>
public static class DatabasePath
{
    /// <summary>
    /// 保存先を上書きする環境変数の名前。
    /// </summary>
    public const string OverrideVariable = "TAHTI_DB_PATH";

    /// <summary>
    /// 保存先のファイルのパスを返す。環境変数があればそれを優先する。
    /// </summary>
    /// <returns>SQLite のファイルの絶対パス。</returns>
    public static string Resolve()
    {
        string? overridden = Environment.GetEnvironmentVariable(OverrideVariable);
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            return Path.GetFullPath(overridden);
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Tahti", "tasks.db");
    }

    /// <summary>
    /// 小窓の位置と大きさを保存するファイルのパスを返す。保存先（tasks.db）と同じフォルダーに置く。
    /// </summary>
    /// <remarks>
    /// 環境変数で保存先を変えたときは、位置のファイルも、その場所に移る。確認用の画面の位置が、通常の利用の位置を書き換えないためである。
    /// </remarks>
    /// <param name="databasePath">保存先のファイルのパス（<see cref="Resolve"/> の結果）。</param>
    /// <returns>位置と大きさのファイルの絶対パス。</returns>
    public static string PlacementFile(string databasePath)
    {
        string directory = Path.GetDirectoryName(databasePath) ?? ".";
        return Path.Combine(directory, "window.json");
    }

    /// <summary>小窓の呼び出しキーの設定を保存する場所。確認用の保存先では、設定も分離する。</summary>
    /// <param name="databasePath">タスクの保存先。</param>
    /// <returns>設定ファイルのパス。</returns>
    public static string SettingsFile(string databasePath)
    {
        string directory = Path.GetDirectoryName(databasePath) ?? ".";
        return Path.Combine(directory, "settings.json");
    }
}
