using Tahti.Core.Settings;

namespace Tahti.Storage;

/// <summary>
/// キーの候補の確保、保存、登録の切り替えを管理する。失敗した変更では、現在の登録を手放さない。
/// </summary>
/// <remarks>
/// UI スレッドから使う。ファイルの保存だけを作業スレッドへ移し、登録の操作は呼び出し元のスレッドで行う。
/// アプリは保存の完了を待ってから破棄すること。保存中の破棄と、重ねて行う変更は拒否する。
/// </remarks>
public sealed class ShortcutSettingsSession : IDisposable
{
    private readonly ShortcutSettingsStore store;
    private readonly IShortcutRegistrar registrar;
    private IShortcutRegistration? registration;
    private bool disposed;

    /// <summary>
    /// 設定を読み込み、登録する。保存がなければ Ctrl+Alt+T を使う。登録できなくても起動は続けられる。
    /// </summary>
    /// <param name="store">設定の保存先。</param>
    /// <param name="registrar">OS の登録の窓口。</param>
    public ShortcutSettingsSession(ShortcutSettingsStore store, IShortcutRegistrar registrar)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(registrar);
        this.store = store;
        this.registrar = registrar;
        Current = store.Load() ?? ShortcutGesture.Default;
        registration = registrar.TryRegister(Current);
        registration?.Activate();
    }

    /// <summary>現在の設定。登録が失敗していても、設定した値は保持する。</summary>
    public ShortcutGesture Current { get; private set; }

    /// <summary>現在のキーを OS に登録できているか。</summary>
    public bool IsRegistered => registration is not null;

    /// <summary>設定の変更中か。変更中は、次の変更や破棄を始めない。</summary>
    public bool IsBusy { get; private set; }

    /// <summary>
    /// 候補を確保してから保存し、成功したときだけ有効にして現在の登録を切り替える。
    /// </summary>
    /// <param name="shortcut">変更先のキー。</param>
    /// <returns>変更できたら true。キーを確保できなければ false。</returns>
    /// <exception cref="ArgumentException">キーの組み合わせが不正。</exception>
    /// <exception cref="InvalidOperationException">先の変更が終わっていない。</exception>
    /// <exception cref="IOException">保存できなかった。現在のキーは維持する。</exception>
    public async Task<bool> ApplyAsync(ShortcutGesture shortcut)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(shortcut);
        if (!shortcut.IsValid)
        {
            throw new ArgumentException("使用できないショートカットキーです。", nameof(shortcut));
        }
        if (IsBusy)
        {
            throw new InvalidOperationException("ショートカットキーの変更が終わっていません。");
        }
        bool alreadyRegistered = shortcut == Current && IsRegistered;
        IsBusy = true;
        IShortcutRegistration? candidate = null;
        try
        {
            // 同じキーは登録し直すと自分と衝突するので、その登録を保つ。
            // 保存は省略しない。初回や壊れた設定からの復旧でも、「保存」が実際の保存になるようにする。
            candidate = alreadyRegistered ? null : registrar.TryRegister(shortcut);
            if (!alreadyRegistered && candidate is null)
            {
                return false;
            }

            // この await は UI のコンテキストを保つ。OS の登録の有効化と解除を、画面のスレッドへ戻すため。
            await Task.Run(() => store.Save(shortcut));
            if (candidate is not null)
            {
                candidate.Activate();
                registration?.Dispose();
                registration = candidate;
                candidate = null;
            }
            Current = shortcut;
            return true;
        }
        finally
        {
            // 保存に失敗した候補だけを解除する。元の登録と設定は採用し直す必要がない。
            candidate?.Dispose();
            IsBusy = false;
        }
    }

    /// <summary>
    /// 現在のキーを解除する。アプリは設定の保存が終わってから呼ぶこと。
    /// </summary>
    /// <exception cref="InvalidOperationException">変更中のため、まだ破棄できない。</exception>
    public void Dispose()
    {
        if (IsBusy)
        {
            throw new InvalidOperationException("ショートカットキーの変更が終わるまで破棄できません。");
        }
        if (disposed)
        {
            return;
        }

        registration?.Dispose();
        registration = null;
        disposed = true;
        GC.SuppressFinalize(this);
    }
}
