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
}
