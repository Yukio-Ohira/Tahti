namespace Tahti.Core.Tasks;

/// <summary>
/// タスクの状態。要件の3章で決めた5つの状態に対応する。
/// </summary>
/// <remarks>
/// 保存する値として使うため、数値を固定している。並べ替えや追加で、既存の値を変えないこと。
/// </remarks>
public enum TaskState
{
    /// <summary>着手前。一覧に出る。</summary>
    NotStarted = 0,

    /// <summary>着手中。一覧に出る。</summary>
    InProgress = 1,

    /// <summary>保留。一覧に出る。</summary>
    OnHold = 2,

    /// <summary>完了。一覧には出ず、履歴に入る。</summary>
    Completed = 3,

    /// <summary>中止。一覧には出ず、履歴に入る。</summary>
    Cancelled = 4,
}
