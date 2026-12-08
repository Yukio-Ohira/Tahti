namespace Tahti.Storage.Tests;

/// <summary>
/// テスト用の、現在時刻を自由に決められる <see cref="TimeProvider"/>。
/// </summary>
public sealed class TestClock : TimeProvider
{
    private DateTimeOffset now;

    /// <summary>
    /// 現在時刻を指定して作る。
    /// </summary>
    /// <param name="now">最初の現在時刻。</param>
    public TestClock(DateTimeOffset now)
    {
        this.now = now;
    }

    /// <summary>
    /// 現在時刻を返す。
    /// </summary>
    public override DateTimeOffset GetUtcNow() => now;

    /// <summary>
    /// 現在時刻を進める。
    /// </summary>
    /// <param name="duration">進める時間。</param>
    public void Advance(TimeSpan duration) => now = now.Add(duration);
}
