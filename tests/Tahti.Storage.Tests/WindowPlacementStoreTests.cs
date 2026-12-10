using Tahti.Core.Placement;

namespace Tahti.Storage.Tests;

/// <summary>
/// 小窓の位置と大きさの保存（<see cref="WindowPlacementStore"/>）を確かめる。実際のファイルを一時フォルダーに作って確かめる。要件2.1。
/// </summary>
public sealed class WindowPlacementStoreTests : IDisposable
{
    private readonly TempDatabase temp = new();

    private string PlacementPath => Path.Combine(Path.GetDirectoryName(temp.FilePath)!, "window.json");

    /// <summary>
    /// 一時フォルダーを消す。
    /// </summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// 保存した位置と大きさを、別のインスタンス（再起動に相当）で読み込めることを確かめる。負の座標や小数も含める。
    /// </summary>
    [Fact]
    public void 保存した位置と大きさを_読み込める()
    {
        var store = new WindowPlacementStore(PlacementPath);
        var bounds = new WindowBounds(-1200.5, 40, 420, 680.25);

        store.Save(bounds);

        Assert.Equal(bounds, new WindowPlacementStore(PlacementPath).Load());
    }

    /// <summary>
    /// 保存がない（初回の起動）とき、null を返すことを確かめる。
    /// </summary>
    [Fact]
    public void 保存がないとき_nullを返す()
    {
        Assert.Null(new WindowPlacementStore(PlacementPath).Load());
    }

    /// <summary>
    /// 保存先のフォルダーがなくても、作って保存できることを確かめる。
    /// </summary>
    [Fact]
    public void 保存先のフォルダーがなくても_保存できる()
    {
        string nested = Path.Combine(Path.GetDirectoryName(temp.FilePath)!, "sub", "window.json");

        new WindowPlacementStore(nested).Save(new WindowBounds(0, 0, 400, 700));

        Assert.True(File.Exists(nested));
    }

    /// <summary>
    /// 上書きして保存すると、新しい値を読み込めることと、置き換えのための一時ファイルを残さないことを確かめる。
    /// </summary>
    [Fact]
    public void 上書きして保存すると_新しい値を読み込み_一時ファイルを残さない()
    {
        var store = new WindowPlacementStore(PlacementPath);
        store.Save(new WindowBounds(0, 0, 400, 700));

        store.Save(new WindowBounds(10, 20, 500, 800));

        Assert.Equal(new WindowBounds(10, 20, 500, 800), store.Load());
        Assert.False(File.Exists(PlacementPath + ".tmp"));
    }

    /// <summary>
    /// ファイルが壊れているとき（空、JSON でない、途中で切れている、期待と違う形）、例外にせず null を返すことを確かめる。
    /// 位置は、失っても既定に戻るだけなので、起動を止めない。
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("これはJSONではない")]
    [InlineData("{ \"left\": ")]
    [InlineData("null")]
    [InlineData("[1, 2, 3]")]
    public void ファイルが壊れているとき_nullを返し_例外にしない(string content)
    {
        File.WriteAllText(PlacementPath, content);

        Assert.Null(new WindowPlacementStore(PlacementPath).Load());
    }

    /// <summary>
    /// 項目が足りないとき、幅や高さが正でないとき、数でない値があるとき、null を返すことを確かめる。
    /// </summary>
    [Theory]
    [InlineData("{ \"left\": 0, \"top\": 0 }")]
    [InlineData("{ \"left\": 0, \"top\": 0, \"width\": 0, \"height\": 700 }")]
    [InlineData("{ \"left\": 0, \"top\": 0, \"width\": -5, \"height\": 700 }")]
    [InlineData("{ \"left\": \"a\", \"top\": 0, \"width\": 400, \"height\": 700 }")]
    public void 項目が足りない_または値が使えないとき_nullを返す(string content)
    {
        File.WriteAllText(PlacementPath, content);

        Assert.Null(new WindowPlacementStore(PlacementPath).Load());
    }

    /// <summary>
    /// 不正な値は、保存せずに例外にし、前回の保存を壊さないことを確かめる。
    /// </summary>
    [Fact]
    public void 不正な値は_保存せず例外にし_前回の保存を壊さない()
    {
        var store = new WindowPlacementStore(PlacementPath);
        var good = new WindowBounds(0, 0, 400, 700);
        store.Save(good);

        Assert.Throws<ArgumentException>(() => store.Save(new WindowBounds(double.NaN, 0, 400, 700)));

        Assert.Equal(good, store.Load());
    }
}
