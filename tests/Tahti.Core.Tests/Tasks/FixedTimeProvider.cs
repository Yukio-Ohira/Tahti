namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// テスト用の、現在時刻を自由に決められる <see cref="TimeProvider"/>。
/// </summary>
/// <remarks>
/// 時刻を進めるには <see cref="Advance"/> を呼ぶ。着手日時と完了日時を、決まった値で確かめるために使う。
/// </remarks>
public sealed class FixedTimeProvider : TimeProvider
{
    private DateTimeOffset now;

    /// <summary>
    /// 現在時刻を指定して作る。
    /// </summary>
    /// <param name="now">最初の現在時刻。</param>
    public FixedTimeProvider(DateTimeOffset now)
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
