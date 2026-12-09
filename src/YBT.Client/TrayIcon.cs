using System.Windows;
using Forms = System.Windows.Forms;

namespace Ybt.Client;

/// <summary>Revizyon 62: Windows bildirim alanı simgesi (YBT simgesi). Menü: YBT Client'ı Aç, Durumu Yenile, Çıkış.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;

    public TrayIcon(Action open, Action refresh, Action exit)
    {
        var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/YBT.ico"))!.Stream;
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream),
            Text = "YBT Client",
            Visible = true,
            ContextMenuStrip = new Forms.ContextMenuStrip(),
        };
        _icon.ContextMenuStrip.Items.Add("YBT Client'ı Aç", null, (_, _) => open());
        _icon.ContextMenuStrip.Items.Add("Durumu Yenile", null, (_, _) => refresh());
        _icon.ContextMenuStrip.Items.Add(new Forms.ToolStripSeparator());
        _icon.ContextMenuStrip.Items.Add("Çıkış (Agent servisi çalışmaya devam eder)", null, (_, _) => exit());
        _icon.DoubleClick += (_, _) => open();
    }

    public void Balloon(string text)
    {
        _icon.BalloonTipTitle = "YBT Client";
        _icon.BalloonTipText = text;
        _icon.ShowBalloonTip(3000);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
