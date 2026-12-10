using Tahti.Core.Placement;

namespace Tahti.Core.Tests.Placement;

/// <summary>
/// 小窓を開く位置と大きさの規則（<see cref="WindowPlacementRule"/>）を確かめる。要件2.1、10章（ディスプレイの構成が変わっても、小窓が画面の外に出ない）。
/// </summary>
public sealed class WindowPlacementRuleTests
{
    // 主ディスプレイ: 1920x1040 の作業領域（タスクバーを除いた高さ）。原点は左上
    private static readonly WindowBounds Primary = new(0, 0, 1920, 1040);

    // 副ディスプレイ: 主ディスプレイの右に並ぶ
    private static readonly WindowBounds Secondary = new(1920, 0, 1280, 984);

    private static readonly IReadOnlyList<WindowBounds> OneScreen = [Primary];
    private static readonly IReadOnlyList<WindowBounds> TwoScreens = [Primary, Secondary];

    /// <summary>
    /// 保存がない（初回の起動）とき、主ディスプレイの作業領域の右端の上に、既定の大きさで置くことを確かめる。
    /// </summary>
    [Fact]
    public void 保存がないとき_主ディスプレイの右端の上に既定の大きさで置く()
    {
        WindowBounds result = WindowPlacementRule.Resolve(null, Primary, OneScreen);

        Assert.Equal(new WindowBounds(1920 - 400, 0, 400, 720), result);
    }

    /// <summary>
    /// 保存した位置と大きさが画面に収まるとき、そのまま使うことを確かめる。
    /// </summary>
    [Fact]
    public void 保存した位置が画面に収まるとき_そのまま使う()
    {
        var saved = new WindowBounds(100, 50, 420, 600);

        WindowBounds result = WindowPlacementRule.Resolve(saved, Primary, OneScreen);

        Assert.Equal(saved, result);
    }

    /// <summary>
    /// 副ディスプレイに保存した位置は、そのディスプレイが接続されているとき、そのまま使うことを確かめる。
    /// </summary>
    [Fact]
    public void 副ディスプレイに保存した位置は_接続しているときそのまま使う()
    {
        var saved = new WindowBounds(2000, 100, 400, 700);

        WindowBounds result = WindowPlacementRule.Resolve(saved, Primary, TwoScreens);

        Assert.Equal(saved, result);
    }

    /// <summary>
    /// 副ディスプレイを外したとき、その上に保存した位置は、画面の外になるので、既定に戻すことを確かめる。
    /// </summary>
    [Fact]
    public void 副ディスプレイを外したとき_その上に保存した位置は既定に戻す()
    {
        var saved = new WindowBounds(2000, 100, 400, 700);

        WindowBounds result = WindowPlacementRule.Resolve(saved, Primary, OneScreen);

        Assert.Equal(WindowPlacementRule.Default(Primary), result);
    }

    /// <summary>
    /// 保存した大きさが、いまの画面より大きいとき（解像度の高いディスプレイで広げた大きさなど）、既定に戻すことを確かめる。
    /// </summary>
    [Fact]
    public void 保存した大きさが画面より大きいとき_既定に戻す()
    {
        var saved = new WindowBounds(0, 0, 2400, 1300);

        WindowBounds result = WindowPlacementRule.Resolve(saved, Primary, OneScreen);

        Assert.Equal(WindowPlacementRule.Default(Primary), result);
    }

    /// <summary>
    /// 2つのディスプレイにまたがる位置は、どちらの作業領域にも収まらないので、既定に戻すことを確かめる。
    /// </summary>
    [Fact]
    public void 二つのディスプレイにまたがる位置は_既定に戻す()
    {
        var saved = new WindowBounds(1700, 100, 400, 700);

        WindowBounds result = WindowPlacementRule.Resolve(saved, Primary, TwoScreens);

        Assert.Equal(WindowPlacementRule.Default(Primary), result);
    }

    /// <summary>
    /// 画面の端に寄せた窓は、見えない枠の分だけ、作業領域からはみ出す。この程度は、収まっているとみなすことを確かめる。
    /// 端に置いたままにする使い方で、再起動のたびに既定へ戻らないようにするため。
    /// </summary>
    [Fact]
    public void 画面の端に寄せた窓の見えない枠の分のはみ出しは_収まっているとみなす()
    {
        double overhang = 8;
        var saved = new WindowBounds(1920 - 400 + overhang, 0, 400, 720);

        WindowBounds result = WindowPlacementRule.Resolve(saved, Primary, OneScreen);

        Assert.Equal(saved, result);
    }

    /// <summary>
    /// 許容（<see cref="WindowPlacementRule.EdgeTolerance"/>）を超えてはみ出すときは、既定に戻すことを確かめる。
    /// </summary>
    [Fact]
    public void 許容を超えてはみ出すとき_既定に戻す()
    {
        double overhang = WindowPlacementRule.EdgeTolerance + 1;
        var saved = new WindowBounds(1920 - 400 + overhang, 0, 400, 720);

        WindowBounds result = WindowPlacementRule.Resolve(saved, Primary, OneScreen);

        Assert.Equal(WindowPlacementRule.Default(Primary), result);
    }

    /// <summary>
    /// 副ディスプレイが主ディスプレイの左にあると、座標が負になる。負の座標でも、収まりを判定できることを確かめる。
    /// </summary>
    [Fact]
    public void 副ディスプレイが主ディスプレイの左にあるとき_負の座標も収まりを判定できる()
    {
        var left = new WindowBounds(-1280, 0, 1280, 984);
        var saved = new WindowBounds(-500, 100, 400, 700);

        WindowBounds result = WindowPlacementRule.Resolve(saved, Primary, [Primary, left]);

        Assert.Equal(saved, result);
    }

    /// <summary>
    /// 保存した値が不正（数でない、無限、幅や高さが正でない）なとき、既定に戻すことを確かめる。保存ファイルの手編集などに備える。
    /// </summary>
    [Theory]
    [InlineData(double.NaN, 0, 400, 700)]
    [InlineData(0, double.PositiveInfinity, 400, 700)]
    [InlineData(0, 0, 0, 700)]
    [InlineData(0, 0, 400, -1)]
    public void 保存した値が不正なとき_既定に戻す(double left, double top, double width, double height)
    {
        var saved = new WindowBounds(left, top, width, height);

        WindowBounds result = WindowPlacementRule.Resolve(saved, Primary, OneScreen);

        Assert.Equal(WindowPlacementRule.Default(Primary), result);
    }

    /// <summary>
    /// 保存した大きさが、縮められる最小の大きさに満たないとき、既定に戻すことを確かめる。
    /// </summary>
    [Fact]
    public void 保存した大きさが最小に満たないとき_既定に戻す()
    {
        var saved = new WindowBounds(100, 100, WindowPlacementRule.MinimumWidth - 1, 500);

        WindowBounds result = WindowPlacementRule.Resolve(saved, Primary, OneScreen);

        Assert.Equal(WindowPlacementRule.Default(Primary), result);
    }

    /// <summary>
    /// 主ディスプレイの作業領域が原点にないとき（タスクバーが左や上にあるとき）も、その作業領域の右端の上に置くことを確かめる。
    /// </summary>
    [Fact]
    public void 既定の位置は_作業領域が原点にないときも_その右端の上になる()
    {
        var primary = new WindowBounds(48, 40, 1872, 1000);

        WindowBounds result = WindowPlacementRule.Default(primary);

        Assert.Equal(new WindowBounds(1920 - 400, 40, 400, 720), result);
    }

    /// <summary>
    /// 作業領域が既定の大きさより小さいとき、作業領域に収まるまで縮めることを確かめる。
    /// </summary>
    [Fact]
    public void 作業領域が既定の大きさより小さいとき_作業領域に収まるまで縮める()
    {
        var primary = new WindowBounds(0, 0, 360, 600);

        WindowBounds result = WindowPlacementRule.Default(primary);

        Assert.Equal(new WindowBounds(0, 0, 360, 600), result);
    }

    /// <summary>
    /// 通常の作業領域では、最小の大きさが、規定の値（300×300）になることを確かめる。
    /// </summary>
    [Fact]
    public void 最小の大きさは_通常の作業領域では規定の値になる()
    {
        WindowBounds minimum = WindowPlacementRule.MinimumSizeFor(Primary);

        Assert.Equal(WindowPlacementRule.MinimumWidth, minimum.Width);
        Assert.Equal(WindowPlacementRule.MinimumHeight, minimum.Height);
    }

    /// <summary>
    /// 作業領域が規定の最小の大きさより小さいとき（高さ1080ピクセルの画面を、拡大率500%で使うと、高さは216になる）、
    /// 最小の大きさを作業領域までに抑えることを確かめる。抑えないと、小窓が作業領域からはみ出す（レビュー R-002）。
    /// </summary>
    [Fact]
    public void 最小の大きさは_作業領域が小さいとき_作業領域までに抑える()
    {
        var small = new WindowBounds(0, 0, 384, 208);

        WindowBounds minimum = WindowPlacementRule.MinimumSizeFor(small);

        Assert.Equal(WindowPlacementRule.MinimumWidth, minimum.Width);
        Assert.Equal(208, minimum.Height);
    }

    /// <summary>
    /// 小さい作業領域で、既定の位置に置いた小窓が、最小の大きさを使っても、作業領域に収まることを確かめる（レビュー R-002 の再現条件）。
    /// 既定の大きさは作業領域まで縮み、最小の大きさもそれを超えないので、どちらも作業領域の高さを超えない。
    /// </summary>
    [Fact]
    public void 小さい作業領域でも_既定の大きさと最小の大きさは作業領域を超えない()
    {
        var small = new WindowBounds(0, 0, 384, 208);

        WindowBounds placed = WindowPlacementRule.Default(small);
        WindowBounds minimum = WindowPlacementRule.MinimumSizeFor(small);

        Assert.True(placed.Height <= small.Height);
        Assert.True(minimum.Height <= small.Height);
        Assert.True(minimum.Height <= placed.Height);
        Assert.True(minimum.Width <= placed.Width);
    }

    /// <summary>
    /// 小さい作業領域で保存した、最小の規定値（300）に満たない高さの位置と大きさは、そのディスプレイでの最小の大きさ以上なら、
    /// そのまま使うことを確かめる。規定の最小の大きさに満たないだけで、既定へ戻さない。
    /// </summary>
    [Fact]
    public void 小さい作業領域に収まる保存値は_規定の最小の大きさに満たなくても使う()
    {
        var small = new WindowBounds(0, 0, 384, 208);
        var saved = new WindowBounds(0, 0, 384, 208);

        WindowBounds result = WindowPlacementRule.Resolve(saved, small, [small]);

        Assert.Equal(saved, result);
    }

    /// <summary>
    /// 小窓を置いたディスプレイの作業領域を、小窓の位置から探すことを確かめる。副ディスプレイにあれば副ディスプレイのものを返す。
    /// 拡大率の異なるディスプレイでは、作業領域の論理単位の大きさが違うため、最小の大きさをそのディスプレイで決める必要がある。
    /// </summary>
    [Fact]
    public void 小窓が置かれたディスプレイの作業領域を_位置から探せる()
    {
        var onSecondary = new WindowBounds(2000, 100, 400, 700);

        WindowBounds area = WindowPlacementRule.WorkAreaOf(onSecondary, Primary, TwoScreens);

        Assert.Equal(Secondary, area);
    }

    /// <summary>
    /// どのディスプレイにも収まらない位置のとき、主ディスプレイの作業領域を返すことを確かめる。
    /// </summary>
    [Fact]
    public void どのディスプレイにも収まらない位置のとき_主ディスプレイの作業領域を返す()
    {
        var outside = new WindowBounds(5000, 100, 400, 700);

        WindowBounds area = WindowPlacementRule.WorkAreaOf(outside, Primary, TwoScreens);

        Assert.Equal(Primary, area);
    }

    /// <summary>
    /// 主ディスプレイの作業領域が不正なとき、例外にすることを確かめる。既定の位置を決められないため。
    /// </summary>
    [Fact]
    public void 主ディスプレイの作業領域が不正なとき_例外にする()
    {
        var broken = new WindowBounds(0, 0, 0, 0);

        Assert.Throws<ArgumentException>(() => WindowPlacementRule.Resolve(null, broken, OneScreen));
    }
}
