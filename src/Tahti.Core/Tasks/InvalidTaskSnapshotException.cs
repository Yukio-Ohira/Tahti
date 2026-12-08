namespace Tahti.Core.Tasks;

/// <summary>
/// 保存した値が、状態の遷移の規則に合わないときの例外。保存したデータが壊れていることを意味する。
/// </summary>
public sealed class InvalidTaskSnapshotException : Exception
{
    /// <summary>
    /// メッセージを指定して作る。
    /// </summary>
    /// <param name="message">矛盾の内容。</param>
    public InvalidTaskSnapshotException(string message)
        : base(message)
    {
    }
}
