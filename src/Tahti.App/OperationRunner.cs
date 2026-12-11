using System.Windows;
using Tahti.Storage;

namespace Tahti.App;

/// <summary>
/// 画面の操作を実行し、失敗したときに理由を出す。一覧の画面と、履歴の画面で共有する（レビュー R-001）。
/// </summary>
/// <remarks>
/// 窓口（<see cref="ListSession"/>）は、操作を一覧の複製に行い、保存に成功したときだけ採用する。
/// 保存に失敗したときは、表示している一覧は操作前のまま残っている。画面は、理由を出すだけでよい（保存先を読み直す必要はない）。
/// 入力の不備（本文が空など）も、理由を出して止める。どちらの場合も、プロセスは落とさない。
/// </remarks>
internal static class OperationRunner
{
    /// <summary>
    /// 操作を実行する。失敗したときは、理由を出す。
    /// </summary>
    /// <param name="owner">メッセージを出す窓。</param>
    /// <param name="operation">実行する操作。</param>
    /// <returns>操作が成功したら true。失敗して理由を出したら false。</returns>
    public static async Task<bool> RunAsync(Window owner, Func<Task> operation)
    {
        try
        {
            await operation();
            return true;
        }
        catch (ArgumentException ex)
        {
            // 入力の不備（本文が空など）。保存には進んでいない
            MessageBox.Show(owner, ex.Message, "Tahti", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (SaveFailedException ex)
        {
            // 保存に失敗した。表示している一覧は操作前のまま残っているので、理由を出す
            MessageBox.Show(
                owner,
                ex.Message + "\n\n操作は取り消されました。もう一度お試しください。",
                "Tahti",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        return false;
    }
}
