namespace Tahti.Core.Settings;

/// <summary>
/// 画面に依存しない設定処理から、OS へのキー登録を依頼する窓口。
/// </summary>
public interface IShortcutRegistrar
{
    /// <summary>
    /// 指定したキーを確保する。呼び出しの通知は、返した登録の Activate を呼ぶまで無効にする。
    /// </summary>
    /// <param name="shortcut">確保するキー。</param>
    /// <returns>確保した登録。ほかのアプリとの衝突などで確保できなければ null。</returns>
    IShortcutRegistration? TryRegister(ShortcutGesture shortcut);
}
