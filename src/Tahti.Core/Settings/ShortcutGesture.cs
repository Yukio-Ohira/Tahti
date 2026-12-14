using System.Globalization;

namespace Tahti.Core.Settings;

/// <summary>
/// 小窓を呼び出すショートカット。画面の型に依存せず、仮想キーコードを保存する。
/// </summary>
/// <param name="Modifiers">組み合わせる修飾キー。</param>
/// <param name="VirtualKey">Windows の仮想キーコード。</param>
public sealed record ShortcutGesture(ShortcutModifiers Modifiers, int VirtualKey)
{
    /// <summary>初回起動時のキー（Ctrl+Alt+T）。</summary>
    public static ShortcutGesture Default => new(ShortcutModifiers.Control | ShortcutModifiers.Alt, 0x54);

    /// <summary>
    /// Ctrl または Alt を含み、数字、英字、F1～F11 と組み合わせているか。
    /// 文字だけの入力を奪わず、デバッガ予約の F12 や OS 予約の Windows キーを避ける。
    /// </summary>
    public bool IsValid =>
        (Modifiers & ~(ShortcutModifiers.Control | ShortcutModifiers.Alt | ShortcutModifiers.Shift)) == ShortcutModifiers.None
        && (Modifiers & (ShortcutModifiers.Control | ShortcutModifiers.Alt)) != ShortcutModifiers.None
        && VirtualKey is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0x70 and <= 0x7A;

    /// <summary>画面に出すキーの名前。不正な組み合わせには空文字を返す。</summary>
    public string DisplayText
    {
        get
        {
            if (!IsValid)
            {
                return string.Empty;
            }

            var parts = new List<string>(4);
            if ((Modifiers & ShortcutModifiers.Control) != ShortcutModifiers.None)
            {
                parts.Add("Ctrl");
            }
            if ((Modifiers & ShortcutModifiers.Alt) != ShortcutModifiers.None)
            {
                parts.Add("Alt");
            }
            if ((Modifiers & ShortcutModifiers.Shift) != ShortcutModifiers.None)
            {
                parts.Add("Shift");
            }

            parts.Add(VirtualKey >= 0x70
                ? "F" + (VirtualKey - 0x6F).ToString(CultureInfo.InvariantCulture)
                : ((char)VirtualKey).ToString());
            return string.Join("+", parts);
        }
    }
}
