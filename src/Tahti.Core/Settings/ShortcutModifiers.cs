namespace Tahti.Core.Settings;

/// <summary>
/// 小窓を呼び出すキーと組み合わせる修飾キー。Windows キーは OS の予約なので含めない。
/// </summary>
[Flags]
public enum ShortcutModifiers
{
    /// <summary>修飾キーなし。</summary>
    None = 0,

    /// <summary>Alt キー。</summary>
    Alt = 1,

    /// <summary>Ctrl キー。</summary>
    Control = 2,

    /// <summary>Shift キー。</summary>
    Shift = 4,
}
