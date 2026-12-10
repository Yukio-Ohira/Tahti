namespace Tahti.Core.Tasks;

/// <summary>
/// 履歴の絞り込み（要件2.4）。履歴の上部で、すべて・完了・中止を切り替える。
/// </summary>
public enum HistoryFilter
{
    /// <summary>完了と中止の両方を出す。</summary>
    All,

    /// <summary>完了だけを出す。</summary>
    Completed,

    /// <summary>中止だけを出す。</summary>
    Cancelled,
}
