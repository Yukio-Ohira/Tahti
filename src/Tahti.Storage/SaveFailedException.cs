namespace Tahti.Storage;

/// <summary>
/// 一覧の保存に失敗したことを表す例外。保存先は、保存前の内容のまま残っている。
/// </summary>
/// <remarks>
/// 保存は、1つのトランザクションで全体を書き込む（要件4章）。途中で失敗したときは、保存先は変わらない。
/// そのため、画面は、この例外のあとに保存先から読み直して、一覧を保存前の状態に戻せる。
/// </remarks>
public sealed class SaveFailedException : Exception
{
    /// <summary>
    /// 保存に失敗したことを表す例外を作る。
    /// </summary>
    /// <param name="message">理由を表す文言（画面に出す）。</param>
    /// <param name="innerException">元になった例外（SQLite などの例外）。</param>
    public SaveFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
