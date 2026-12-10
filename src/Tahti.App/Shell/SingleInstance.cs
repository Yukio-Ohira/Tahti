using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Tahti.App.Shell;

/// <summary>
/// 同じ保存先を使うアプリが、同時に2つ動かないようにする。
/// </summary>
/// <remarks>
/// <para>
/// 小窓は、×で隠すだけで、アプリはタスクトレイに残る（要件2.1）。隠れている間に、もう一度起動すると、
/// 2つ目のアプリが同じ保存先を開き、お互いの変更を知らないまま上書きし合う。これを防ぐため、
/// 2つ目の起動は、先に動いているアプリの小窓を前面に出して、自分は終了する。
/// </para>
/// <para>
/// 名前は、保存先のパスから作る。開発や確認で、別の保存先（環境変数 TAHTI_DB_PATH）を指定したときは、
/// 通常のアプリと同時に動かせる。名前は、ログオンしているユーザーごと（Local）に分ける。
/// </para>
/// </remarks>
internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex mutex;
    private readonly EventWaitHandle showEvent;
    private RegisteredWaitHandle? registration;

    private SingleInstance(Mutex mutex, EventWaitHandle showEvent)
    {
        this.mutex = mutex;
        this.showEvent = showEvent;
    }

    /// <summary>
    /// 最初の1つなら、自分を表す値を返す。すでに動いているアプリがあるときは、そのアプリへ「前面に出して」という合図を送り、null を返す。
    /// </summary>
    /// <param name="databasePath">保存先のファイルのパス。同じ保存先を使うアプリを、同じものとして数える。</param>
    /// <returns>最初の1つなら、自分を表す値。2つ目なら null。</returns>
    public static SingleInstance? TryAcquire(string databasePath)
    {
        string key = KeyFor(databasePath);

        // 名前付きの Mutex は、作ったか、すでにあったかを createdNew で見分ける。所有はせず、持っていること自体を目印にする
        var mutex = new Mutex(initiallyOwned: false, $"Local\\Tahti.Instance.{key}", out bool createdNew);
        var showEvent = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, $"Local\\Tahti.Show.{key}");

        if (!createdNew)
        {
            // 先のアプリが、まだ待ち受けを始める前でも、合図は残る（AutoReset は、待つ側が受け取るまで保持する）
            showEvent.Set();
            showEvent.Dispose();
            mutex.Dispose();
            return null;
        }

        return new SingleInstance(mutex, showEvent);
    }

    /// <summary>
    /// 2つ目の起動からの合図の待ち受けを始める。
    /// </summary>
    /// <param name="onShowRequested">合図を受けたときの処理。スレッドプールのスレッドで呼ばれるため、画面の操作は、呼び出し側で画面のスレッドへ渡す。</param>
    public void StartListening(Action onShowRequested)
    {
        registration = ThreadPool.RegisterWaitForSingleObject(
            showEvent,
            (_, _) => onShowRequested(),
            state: null,
            Timeout.Infinite,
            executeOnlyOnce: false);
    }

    /// <summary>
    /// 待ち受けを止め、目印を手放す。
    /// </summary>
    public void Dispose()
    {
        registration?.Unregister(null);
        showEvent.Dispose();
        mutex.Dispose();
    }

    /// <summary>
    /// 保存先のパスから、名前に使う文字列を作る。大文字小文字の違いや、相対パスの書き方の違いを、同じ保存先として扱う。
    /// </summary>
    private static string KeyFor(string databasePath)
    {
        string normalized = Path.GetFullPath(databasePath).ToUpperInvariant();
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash)[..16];
    }
}
