namespace Tahti.Core.Tasks;

/// <summary>
/// タスクの状態を変える操作。要件3章の遷移に対応する。
/// </summary>
public enum TaskTransition
{
    /// <summary>着手。着手前から着手中へ進める。</summary>
    Start,

    /// <summary>完了。着手前または着手中から完了へ移す。</summary>
    Complete,

    /// <summary>保留。着手前または着手中から保留へ移す。</summary>
    Hold,

    /// <summary>再開。保留から、保留にする前の状態へ戻す。</summary>
    Resume,

    /// <summary>中止。着手前、着手中、保留から中止へ移す。</summary>
    Cancel,

    /// <summary>一覧へ戻す。完了または中止から、その直前の状態へ戻す。</summary>
    Restore,
}
