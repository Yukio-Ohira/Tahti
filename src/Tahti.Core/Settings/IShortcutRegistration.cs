namespace Tahti.Core.Settings;

/// <summary>
/// OS に確保したショートカット。破棄すると登録を解除する。
/// </summary>
public interface IShortcutRegistration : IDisposable
{
    /// <summary>
    /// 呼び出しの通知を有効にする。確保しただけの候補は、保存が終わるまで通知しない。
    /// </summary>
    void Activate();
}
