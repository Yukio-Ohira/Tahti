using System.IO;
using System.Windows;
using Tahti.Core.Tasks;
using Tahti.Storage;

namespace Tahti.App;

/// <summary>
/// アプリケーションの入口。保存先を読み込み、一覧の小窓を開く。
/// </summary>
/// <remarks>
/// 読み込みに失敗したときは、保存先に何も書かずに、理由を画面に出して終了する（上書きしないため）。
/// </remarks>
public partial class App : Application
{
    /// <summary>
    /// 起動時の処理。保存先を読み込み、失敗したら理由を出して終了する。
    /// </summary>
    /// <param name="e">起動の引数。</param>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ListSession session;
        try
        {
            session = new ListSession(DatabasePath.Resolve(), TimeProvider.System, TimeZoneInfo.Local);
        }
        catch (Exception ex) when (IsStartupFailure(ex))
        {
            // 読み込めないときは、保存先を変更せずに終了する。データを空の一覧で上書きしないため
            MessageBox.Show(
                "保存したデータを読み込めなかったため、起動を中止しました。データは変更していません。\n\n" + ex.Message,
                "Tahti",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var window = new MainWindow(session);
        MainWindow = window;
        window.Show();
    }

    /// <summary>
    /// 起動で読み込めなかった原因が、想定内（保存データの不整合や、保存先へのアクセス）かを判定する。
    /// </summary>
    /// <remarks>
    /// 想定内の失敗は、理由を出して起動を中止する。それ以外（プログラムの誤りなど）は、そのまま例外として扱う。
    /// 保存データ由来の順序不整合（<see cref="ArgumentException"/>）と、保存先へのアクセス拒否（<see cref="UnauthorizedAccessException"/>）も含める（レビュー R-003）。
    /// </remarks>
    /// <param name="ex">起きた例外。</param>
    /// <returns>想定内の失敗なら true。</returns>
    private static bool IsStartupFailure(Exception ex)
    {
        return ex is InvalidDataException
            or InvalidTaskSnapshotException
            or ArgumentException
            or IOException
            or UnauthorizedAccessException
            or Microsoft.Data.Sqlite.SqliteException;
    }
}
