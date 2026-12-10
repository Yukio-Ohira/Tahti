namespace Tahti.Core.Placement;

/// <summary>
/// 小窓の位置と大きさ（または、ディスプレイの作業領域）を表す四角形。
/// </summary>
/// <remarks>
/// 単位は WPF の論理単位（DIP）。座標は、複数のディスプレイを通した仮想画面の座標で、
/// 主ディスプレイの左上が原点になる（副ディスプレイが左や上にあると、負の値になる）。
/// </remarks>
/// <param name="Left">左端。</param>
/// <param name="Top">上端。</param>
/// <param name="Width">幅。</param>
/// <param name="Height">高さ。</param>
public readonly record struct WindowBounds(double Left, double Top, double Width, double Height)
{
    /// <summary>右端（左端 + 幅）。</summary>
    public double Right => Left + Width;

    /// <summary>下端（上端 + 高さ）。</summary>
    public double Bottom => Top + Height;

    /// <summary>
    /// 値として使えるか。すべてが有限の数で、幅と高さが正のとき true。
    /// 保存ファイルの手編集や、読み込みの失敗で、不正な値が入る場合に備える。
    /// </summary>
    public bool IsValid =>
        double.IsFinite(Left) && double.IsFinite(Top) && double.IsFinite(Width) && double.IsFinite(Height)
        && Width > 0 && Height > 0;
}
