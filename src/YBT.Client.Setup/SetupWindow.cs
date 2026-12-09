using System.Drawing;
using System.Windows.Forms;

namespace Ybt.Client.Setup;

/// <summary>
/// Revizyon 67: kurulum ilerleme penceresi. Kurulum paketi artık konsol (CMD) penceresi açmaz ve "Devam edilsin mi? (E/H)" sormaz —
/// yetki onayı Windows'un yönetici izni (UAC) penceresidir; bu atlatılmaz. Pencere yalnızca ilerlemeyi ve sonucu gösterir;
/// başarısızlıkta neden (ör. Windows Uygulama Denetimi engeli) ekranda kalır, kullanıcı "Kapat" ile kapatır.
/// </summary>
internal sealed class SetupWindow : Form
{
    private readonly Label _state = new() { Dock = DockStyle.Top, Height = 44, Font = new Font("Segoe UI", 11f, FontStyle.Bold), Padding = new Padding(12, 12, 12, 0) };
    private readonly ProgressBar _bar = new() { Dock = DockStyle.Top, Height = 8, Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 30 };
    private readonly TextBox _log = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true,
        Font = new Font("Consolas", 9f), BackColor = SystemColors.Window,
    };
    private readonly Button _close = new() { Text = "Kapat", Width = 110, Height = 32, Enabled = false, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
    private bool _done;

    public SetupWindow(string title)
    {
        Text = title;
        Width = 760;
        Height = 480;
        StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); }
        catch (Exception ex) when (ex is ArgumentException or IOException) { Icon = SystemIcons.Application; }   // simge okunamadı: varsayılan simge yeterli
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(12, 10, 12, 10) };
        _close.Location = new Point(bottom.Width - _close.Width - 12, 10);
        _close.Click += (_, _) => Close();
        bottom.Controls.Add(_close);
        bottom.Resize += (_, _) => _close.Left = bottom.ClientSize.Width - _close.Width - 12;
        var logHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 8, 12, 0) };
        logHost.Controls.Add(_log);
        Controls.Add(logHost);
        Controls.Add(bottom);
        Controls.Add(_bar);
        Controls.Add(_state);
        _state.Text = "Kuruluyor…";
        // Kurulum sürerken pencere kapatılamaz (yarım işlem bırakılmaz).
        FormClosing += (_, e) => { if (!_done) e.Cancel = true; };
    }

    /// <summary>Herhangi bir iş parçacığından günlük satırı ekler.</summary>
    public void Append(string line)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(() => Append(line)); return; }
        _log.AppendText(line + Environment.NewLine);
    }

    /// <summary>Kurulum bitti: sonuç başlığı + Kapat etkin.</summary>
    public void Finish(bool ok, string headline)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(() => Finish(ok, headline)); return; }
        _done = true;
        _bar.Style = ProgressBarStyle.Blocks;
        _bar.Value = ok ? 100 : 0;
        _state.Text = headline;
        _state.ForeColor = ok ? Color.FromArgb(0, 110, 40) : Color.FromArgb(180, 0, 0);
        _close.Enabled = true;
        _close.Focus();
    }
}
