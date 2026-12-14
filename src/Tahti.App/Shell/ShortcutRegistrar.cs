using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Tahti.Core.Settings;

namespace Tahti.App.Shell;

/// <summary>
/// Windows に小窓の呼び出しキーを登録する。隠れている間も、同じ HWND で通知を受け取る。
/// </summary>
/// <remarks>
/// 登録、切り替え、解除は、窓を作った UI スレッドで行う。
/// 候補は別の ID で登録し、保存後に Activate する。変更に失敗しても、元の登録は失わない。
/// </remarks>
internal sealed class ShortcutRegistrar : IShortcutRegistrar, IDisposable
{
    private const int HotKeyMessage = 0x0312;
    private const uint NoRepeat = 0x4000;
    private readonly HwndSource source;
    private readonly Action onShowRequested;
    private readonly Dictionary<int, Registration> registrations = new();
    private Registration? active;
    private bool disposed;

    /// <summary>HWND を作成済みの窓で、ショートカットの通知を受け始める。</summary>
    public ShortcutRegistrar(Window window, Action onShowRequested)
    {
        this.onShowRequested = onShowRequested;
        source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)
            ?? throw new InvalidOperationException("ショートカットの登録には、表示済みの小窓が必要です。");
        source.AddHook(OnWindowMessage);
    }

    /// <summary>候補を登録する。まだ有効にはしない。他のアプリと衝突したら null を返す。</summary>
    public IShortcutRegistration? TryRegister(ShortcutGesture shortcut)
    {
        source.Dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(shortcut);
        if (!shortcut.IsValid)
        {
            throw new ArgumentException("登録できないショートカットです。", nameof(shortcut));
        }

        // 現行と候補の最大2つだけを同時に持つ。同じ HWND と ID の再登録は、置換にならない。
        int id = registrations.ContainsKey(1) ? 2 : 1;
        if (registrations.ContainsKey(id))
        {
            throw new InvalidOperationException("ショートカットの変更がすでに進行中です。");
        }

        if (!RegisterHotKey(source.Handle, id, (uint)shortcut.Modifiers | NoRepeat, (uint)shortcut.VirtualKey))
        {
            return null;
        }

        var registration = new Registration(this, id, shortcut);
        registrations.Add(id, registration);
        return registration;
    }

    /// <summary>すべてのキー登録と、窓の通知フックを解除する。</summary>
    public void Dispose()
    {
        source.Dispatcher.VerifyAccess();
        if (disposed)
        {
            return;
        }

        foreach (Registration registration in registrations.Values.ToArray())
        {
            registration.Dispose();
        }

        if (!source.IsDisposed)
        {
            source.RemoveHook(OnWindowMessage);
        }
        disposed = true;
    }

    private nint OnWindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == HotKeyMessage && active is { } current && wParam == current.Id)
        {
            // 切り替え前に届いていた通知を、再利用した ID の新しいキーとして扱わない。
            long keys = lParam.ToInt64();
            if ((keys & 0xFFFF) == (long)current.Shortcut.Modifiers
                && ((keys >> 16) & 0xFFFF) == current.Shortcut.VirtualKey)
            {
                handled = true;
                onShowRequested();
            }
        }
        return 0;
    }

    private void Release(Registration registration)
    {
        source.Dispatcher.VerifyAccess();
        if (!registrations.Remove(registration.Id))
        {
            return;
        }

        if (!source.IsDisposed)
        {
            UnregisterHotKey(source.Handle, registration.Id);
        }
        if (active == registration)
        {
            active = null;
        }
    }

    private sealed class Registration(ShortcutRegistrar owner, int id, ShortcutGesture shortcut) : IShortcutRegistration
    {
        private bool released;
        public int Id { get; } = id;
        public ShortcutGesture Shortcut { get; } = shortcut;

        public void Activate()
        {
            owner.source.Dispatcher.VerifyAccess();
            ObjectDisposedException.ThrowIf(released, this);
            owner.active = this;
        }

        public void Dispose()
        {
            if (!released)
            {
                owner.Release(this);
                released = true;
            }
        }
    }

    // 数値と HWND だけを渡す境界なので、アンセーフの許可が要らない DllImport を使う。
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
}
