using Tahti.Core.Settings;

namespace Tahti.Storage.Tests;

/// <summary>キーの登録と保存が、成功したときだけ一緒に切り替わることを確かめる。</summary>
public sealed class ShortcutSettingsSessionTests : IDisposable
{
    private readonly TempDatabase temp = new();
    private string SettingsPath => Path.Combine(Path.GetDirectoryName(temp.FilePath)!, "settings.json");

    /// <summary>テストに使った一時フォルダーを消す。</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>初回起動では既定キーを有効にし、終了ではその登録を解除する。</summary>
    [Fact]
    public void 既定のキーを登録し_終了で解除する()
    {
        var registrar = new RecordingRegistrar();
        var session = new ShortcutSettingsSession(new ShortcutSettingsStore(SettingsPath), registrar);
        Registration registration = Assert.Single(registrar.Registrations);

        Assert.Equal(ShortcutGesture.Default, session.Current);
        Assert.True(session.IsRegistered);
        Assert.True(registration.IsActive);
        Assert.False(session.IsBusy);
        session.Dispose();
        session.Dispose();

        Assert.True(registration.IsDisposed);
        Assert.False(session.IsRegistered);
    }

    /// <summary>起動時の衝突は、登録できなかった状態として扱い、あとで同じキーを再試行できる。</summary>
    [Fact]
    public async Task 起動時に登録できなくても_同じキーで再試行できる()
    {
        var registrar = new RecordingRegistrar { Reject = true };
        using var session = new ShortcutSettingsSession(new ShortcutSettingsStore(SettingsPath), registrar);
        Assert.False(session.IsRegistered);
        Assert.Equal(ShortcutGesture.Default, session.Current);

        registrar.Reject = false;
        Assert.True(await session.ApplyAsync(session.Current));

        Assert.True(session.IsRegistered);
        Assert.True(Assert.Single(registrar.Registrations).IsActive);
        Assert.Equal(2, registrar.Attempts);
    }

    /// <summary>保存が終わってから候補を有効にし、旧登録を解除する。再起動後も変更したキーを使う。</summary>
    [Fact]
    public async Task 保存が成功してから登録を切り替え_再起動後も新しいキーを使う()
    {
        var store = new ShortcutSettingsStore(SettingsPath);
        var registrar = new RecordingRegistrar();
        using var session = new ShortcutSettingsSession(store, registrar);
        Registration old = Assert.Single(registrar.Registrations);
        var changed = new ShortcutGesture(ShortcutModifiers.Control | ShortcutModifiers.Shift, 0x41);
        registrar.Activating = candidate =>
        {
            Assert.Equal(changed, store.Load());
            Assert.Equal(changed, candidate.Shortcut);
            Assert.False(old.IsDisposed);
        };

        Assert.True(await session.ApplyAsync(changed));

        Assert.Equal(changed, session.Current);
        Assert.True(old.IsDisposed);
        Assert.True(registrar.Registrations[1].IsActive);
        using var reopened = new ShortcutSettingsSession(new ShortcutSettingsStore(SettingsPath), new RecordingRegistrar());
        Assert.Equal(changed, reopened.Current);
        Assert.True(reopened.IsRegistered);
    }

    /// <summary>候補が衝突したら、保存せず、元のキーを有効なまま残す。</summary>
    [Fact]
    public async Task 変更先が衝突したら_元の登録と保存を維持する()
    {
        var store = new ShortcutSettingsStore(SettingsPath);
        store.Save(ShortcutGesture.Default);
        var registrar = new RecordingRegistrar();
        using var session = new ShortcutSettingsSession(store, registrar);
        Registration old = Assert.Single(registrar.Registrations);
        registrar.Reject = true;

        Assert.False(await session.ApplyAsync(new ShortcutGesture(ShortcutModifiers.Alt, 0x41)));

        Assert.Equal(ShortcutGesture.Default, session.Current);
        Assert.Equal(ShortcutGesture.Default, store.Load());
        Assert.True(session.IsRegistered);
        Assert.True(old.IsActive);
        Assert.False(old.IsDisposed);
        Assert.False(session.IsBusy);
    }

    /// <summary>保存が失敗した候補は有効にせず解除し、元の登録と保存を残して再試行できる。</summary>
    [Fact]
    public async Task 保存に失敗したら_候補だけ解除して元の設定を保ち_再試行できる()
    {
        var store = new ShortcutSettingsStore(SettingsPath);
        store.Save(ShortcutGesture.Default);
        var registrar = new RecordingRegistrar();
        using var session = new ShortcutSettingsSession(store, registrar);
        var changed = new ShortcutGesture(ShortcutModifiers.Alt, 0x41);
        using (var locked = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Exception? error = await Record.ExceptionAsync(() => session.ApplyAsync(changed));
            Assert.True(error is IOException or UnauthorizedAccessException);
        }

        Assert.Equal(ShortcutGesture.Default, session.Current);
        Assert.Equal(ShortcutGesture.Default, store.Load());
        Assert.False(registrar.Registrations[0].IsDisposed);
        Assert.False(registrar.Registrations[1].IsActive);
        Assert.True(registrar.Registrations[1].IsDisposed);
        Assert.False(session.IsBusy);
        Assert.True(await session.ApplyAsync(changed));
        Assert.Equal(changed, session.Current);
    }

    /// <summary>初回の既定キーも保存し、再登録して自分のキーと衝突しない。</summary>
    [Fact]
    public async Task 登録済みと同じキーでも_再登録をせず設定は保存する()
    {
        var registrar = new RecordingRegistrar();
        using var session = new ShortcutSettingsSession(new ShortcutSettingsStore(SettingsPath), registrar);

        Assert.True(await session.ApplyAsync(ShortcutGesture.Default));

        Assert.Single(registrar.Registrations);
        Assert.Equal(1, registrar.Attempts);
        Assert.Equal(ShortcutGesture.Default, new ShortcutSettingsStore(SettingsPath).Load());
    }

    /// <summary>現在のキーの保存に失敗しても成功扱いにせず、登録は維持する。</summary>
    [Fact]
    public async Task 同じキーの保存失敗も呼び出し元へ伝え_登録は維持する()
    {
        var store = new ShortcutSettingsStore(SettingsPath);
        store.Save(ShortcutGesture.Default);
        var registrar = new RecordingRegistrar();
        using var session = new ShortcutSettingsSession(store, registrar);
        using var locked = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read);

        Exception? error = await Record.ExceptionAsync(() => session.ApplyAsync(session.Current));
        Assert.True(error is IOException or UnauthorizedAccessException);

        Assert.Equal(1, registrar.Attempts);
        Assert.False(Assert.Single(registrar.Registrations).IsDisposed);
        Assert.True(session.IsRegistered);
        Assert.False(session.IsBusy);
        Assert.Equal(ShortcutGesture.Default, store.Load());
    }

    /// <summary>変更中の要求や破棄を拒否し、先に始めた設定だけを採用する。</summary>
    [Fact]
    public async Task 変更中の重複要求を拒否して_先の設定だけを保存する()
    {
        var store = new ShortcutSettingsStore(SettingsPath);
        var registrar = new RecordingRegistrar();
        using var session = new ShortcutSettingsSession(store, registrar);
        var changed = new ShortcutGesture(ShortcutModifiers.Alt, 0x41);
        Task<bool>? overlapping = null;
        // 登録の途中で再入させ、ディスクの速度に左右されず変更中の呼び出しを確かめる。
        registrar.BeforeRegister = () =>
        {
            Assert.True(session.IsBusy);
            overlapping = session.ApplyAsync(new ShortcutGesture(ShortcutModifiers.Control, 0x42));
            Assert.Throws<InvalidOperationException>(() => session.Dispose());
        };

        Assert.True(await session.ApplyAsync(changed));

        Assert.NotNull(overlapping);
        await Assert.ThrowsAsync<InvalidOperationException>(() => overlapping);
        Assert.Equal(changed, session.Current);
        Assert.Equal(changed, store.Load());
        Assert.Equal(2, registrar.Attempts);
        Assert.False(session.IsBusy);
    }

    /// <summary>不正なキーや、終了後の要求を登録の窓口へ渡さない。</summary>
    [Fact]
    public async Task 不正なキーと終了後の変更を拒否する()
    {
        var registrar = new RecordingRegistrar();
        using var session = new ShortcutSettingsSession(new ShortcutSettingsStore(SettingsPath), registrar);

        await Assert.ThrowsAsync<ArgumentException>(() => session.ApplyAsync(new ShortcutGesture(ShortcutModifiers.None, 0x41)));
        session.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.ApplyAsync(ShortcutGesture.Default));

        Assert.Equal(1, registrar.Attempts);
        Assert.False(File.Exists(SettingsPath));
    }

    private sealed class RecordingRegistrar : IShortcutRegistrar
    {
        public List<Registration> Registrations { get; } = new();
        public bool Reject { get; set; }
        public int Attempts { get; private set; }
        public Action? BeforeRegister { get; set; }
        public Action<Registration>? Activating { get; set; }

        public IShortcutRegistration? TryRegister(ShortcutGesture shortcut)
        {
            Attempts++;
            BeforeRegister?.Invoke();
            if (Reject)
            {
                return null;
            }

            var registration = new Registration(shortcut, candidate => Activating?.Invoke(candidate));
            Registrations.Add(registration);
            return registration;
        }
    }

    private sealed class Registration(ShortcutGesture shortcut, Action<Registration> activating) : IShortcutRegistration
    {
        public ShortcutGesture Shortcut { get; } = shortcut;
        public bool IsActive { get; private set; }
        public bool IsDisposed { get; private set; }

        public void Activate()
        {
            activating(this);
            IsActive = true;
        }

        public void Dispose() => IsDisposed = true;
    }
}
