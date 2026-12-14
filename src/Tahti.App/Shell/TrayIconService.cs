using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace Tahti.App.Shell;

/// <summary>
/// タスクトレイのアイコンと、そのメニューを持つ（要件2.1）。
/// </summary>
/// <remarks>
/// <para>
/// 小窓を前面に出す方法は、アイコンの左クリックを必須とする。右クリックのメニューから「開く」「設定」「終了」を選べる。
/// ×ボタンは小窓を隠すだけなので、アプリの終了は、このメニューの「終了」から行う。
/// 全画面のアプリが前面にあって、小窓を出せないときも、トレイから呼び出せる導線を残す。
/// </para>
/// <para>
/// ツールチップは、アプリの名前だけにする。タスクの本文や件数を出すと、画面を人に見せたときに、情報が伝わるためである（要件2.6）。
/// 通知（バルーン）は出さない（要件5章）。
/// </para>
/// </remarks>
internal sealed class TrayIconService : IDisposable
{
    private readonly Forms.NotifyIcon notifyIcon;
    private readonly Forms.ContextMenuStrip menu;
    private readonly Drawing.Icon icon;

    /// <summary>
    /// タスクトレイにアイコンを出す。
    /// </summary>
    /// <param name="onShowRequested">小窓を前面に出す操作（左クリック、メニューの「開く」）があったときの処理。</param>
    /// <param name="onSettingsRequested">ショートカットの設定を開く処理。</param>
    /// <param name="onExitRequested">アプリを終了する操作（メニューの「終了」）があったときの処理。</param>
    public TrayIconService(Action onShowRequested, Action onSettingsRequested, Action onExitRequested)
    {
        menu = new Forms.ContextMenuStrip();
        menu.Items.Add("開く", image: null, (_, _) => onShowRequested());
        menu.Items.Add("設定", image: null, (_, _) => onSettingsRequested());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("終了", image: null, (_, _) => onExitRequested());

        // 表示の拡大率に合った大きさで描く
        Drawing.Size small = Forms.SystemInformation.SmallIconSize;
        icon = TrayIconImage.Create(Math.Clamp(Math.Max(small.Width, small.Height), 16, 256));

        notifyIcon = new Forms.NotifyIcon
        {
            Icon = icon,
            Text = "Tahti",
            ContextMenuStrip = menu,
            Visible = true,
        };

        // 左クリックだけ。右クリックは、メニュー（ContextMenuStrip）が自動で開く
        notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                onShowRequested();
            }
        };
    }

    /// <summary>
    /// アイコンをトレイから消して、資源を解放する。消さないと、終了後もアイコンが残ることがある。
    /// </summary>
    public void Dispose()
    {
        notifyIcon.Visible = false;
        notifyIcon.Dispose();
        menu.Dispose();
        icon.Dispose();
    }
}
