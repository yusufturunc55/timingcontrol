using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Timing.App;
using Timing.App.Manual;
using Timing.App.Tracking;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r86, --demo ile): PARKUR TAKİBİ GEÇMİŞ YARIŞ OYNATMA. Üstte "Canlı Yarış" / "Geçmiş Yarış" modları; Geçmiş Yarış'ta kronometre
    /// seçili mesafenin resmi START'ında 00:00:00 bekler; Oynat / Duraklat / Durdur / Baştan Başlat, zaman çubuğu ileri / geri, 1x–50x hız;
    /// oynatmada gelecek geçiş görünmez; Kadın klasmanı; resmi start / ham okuma değişmez. Yalnızca SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision86DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        void Click(Window w, string tag) => FindAll<Button>(w).First(x => Equals(x.Tag, tag)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        await WaitFor(() => rt.Engine.Races.Any(r => r.GunTime is not null), 30000);
        await WaitFor(() => rt.TrackingSnapshot(force: true).Athletes.Count(a => a.Passes.Count > 0) >= 20, 90000);
        long raw = rt.Db.StreamTagReads((_, _, _) => { });
        var guns = rt.Engine.Races.ToDictionary(r => r.Id, r => r.GunTime);

        var item = FindAll<ListBoxItem>(this).First(i => Equals(i.Tag, "tracking"));
        NavList.SelectedItem = item;
        await WaitFor(() => OpsWindows.OpenWindows.OfType<CourseTrackingWindow>().Any(w => w.IsLoaded), 5000);
        var win = OpsWindows.OpenWindows.OfType<CourseTrackingWindow>().First();
        win.Width = 1600;
        win.Height = 960;
        Pump();

        // ---- 1) iki mod üstte, görünür
        var live = FindAll<Button>(win).FirstOrDefault(b => Equals(b.Tag, "track:mode:live"));
        var hist = FindAll<Button>(win).FirstOrDefault(b => Equals(b.Tag, "track:mode:history"));
        Ok(live is { IsVisible: true } && hist is { IsVisible: true } && (string)live.Content == "Canlı Yarış" && (string)hist.Content == "Geçmiş Yarış",
            "Üstte iki mod düğmesi: \"Canlı Yarış\" ve \"Geçmiş Yarış\".");
        Ok(!win.ReplayMode && live!.Background is System.Windows.Media.SolidColorBrush, "Açılışta Canlı Yarış modu seçili (turuncu).");

        // Oynatılacak mesafe: en çok gerçek geçişi olan.
        var snap = rt.TrackingSnapshot(force: true);
        var busiest = snap.Races.Where(r => r.GunTime is not null).OrderByDescending(r => snap.Athletes.Count(a => a.RaceId == r.Id && a.Passes.Count > 0)).First();
        var raceBox = FindAll<ComboBox>(win).First(c => Equals(c.Tag, "track:race"));
        raceBox.SelectedItem = raceBox.Items.OfType<ComboBoxItem>().First(i => (int)i.Tag == busiest.Id);
        Pump();

        // ---- 2) Geçmiş Yarış: kontroller görünür, kronometre 00:00:00'da bekliyor
        Click(win, "track:mode:history");
        await WaitFor(() => win.LastSnapshot?.Now == win.Player.From, 5000);
        Pump();
        Ok(win.ReplayMode, "Geçmiş Yarış moduna geçildi.");
        string[] tags = ["track:play", "track:pause", "track:stop", "track:restart"];
        var buttons = tags.Select(t => FindAll<Button>(win).FirstOrDefault(b => Equals(b.Tag, t))).ToList();
        var timeline = FindAll<Slider>(win).FirstOrDefault(s => Equals(s.Tag, "track:timeline"));
        var speed = FindAll<ComboBox>(win).First(c => Equals(c.Tag, "track:speed"));
        var source = FindAll<ComboBox>(win).FirstOrDefault(c => Equals(c.Tag, "track:source"));
        Ok(buttons.All(b => b is { IsVisible: true }) && timeline is { IsVisible: true } && speed.IsVisible,
            "Oynat, Duraklat, Durdur, Baştan Başlat, zaman çubuğu ve hız seçimi görünür (gizli menüde değil).");
        Ok(string.Join(",", speed.Items.OfType<ComboBoxItem>().Select(i => i.Content)) == "1x,2x,5x,10x,20x,50x", "Hızlar: 1x, 2x, 5x, 10x, 20x, 50x.");
        Ok(source is { IsVisible: true } && source.Items.OfType<ComboBoxItem>().First().Content is string s0 && s0.StartsWith("Açık yarış", StringComparison.Ordinal),
            $"Yarış kaynağı seçimi: açık yarış + arşiv ({source?.Items.Count ?? 0} seçenek).");
        Ok(win.Player.From == busiest.GunTime && win.ClockText == "00:00:00" && win.ElapsedText.StartsWith("00:00:00", StringComparison.Ordinal) && !win.Player.Playing,
            $"Kronometre 00:00:00'da bekliyor; oynatma saati = {busiest.Name} resmi START {busiest.GunTime:HH:mm:ss}.");
        Ok(win.LastSnapshot!.Top.All(t => t.LastPass is null), "START anında hiçbir sporcunun gerçek ara geçişi görünmüyor.");
        Ok(!buttons[1]!.IsEnabled && buttons[0]!.IsEnabled, "Oynat etkin, Duraklat pasif.");
        SaveImage((FrameworkElement)win.Content, Theme.DarkBrush("BgBrush"), Path.Combine(outDir, "r86-01-start-bekliyor.png"));

        // ---- 3) Oynat 1x, sonra 50x
        Click(win, "track:play");
        await Task.Delay(1500);
        Pump();
        var e1 = win.Player.Elapsed;
        Ok(win.Player.Playing && e1 > TimeSpan.FromSeconds(0.5) && e1 < TimeSpan.FromSeconds(5), $"Oynat 1x: saat gerçek süreyle ilerliyor ({e1.TotalSeconds:0.0} sn).");
        speed.SelectedIndex = 5;
        var before50 = win.Player.Elapsed;
        await Task.Delay(1500);
        Pump();
        var gained = win.Player.Elapsed - before50;
        Ok(win.Player.Speed == 50 && gained > TimeSpan.FromSeconds(30), $"50x: 1,5 sn'de oynatma saati {gained.TotalSeconds:0} sn ilerledi.");
        await WaitFor(() => win.LastSnapshot is { } ls && ls.Now > busiest.GunTime!.Value.AddSeconds(30), 5000);
        Ok(win.ClockText != "00:00:00" && win.LastSnapshot!.Now - win.Player.From is { TotalSeconds: > 30 }, $"Kronometre aynı saatle ilerliyor: {win.ClockText}.");

        // ---- 4) Duraklat
        Click(win, "track:pause");
        var paused = win.Player.Clock;
        await Task.Delay(800);
        Pump();
        Ok(!win.Player.Playing && win.Player.Clock == paused, "Duraklat: saat durdu.");

        // ---- 5) zaman çubuğu ileri / geri: konumlar seçilen ana göre yeniden hesaplanır
        timeline!.Value = 0.6;
        var at60 = win.Player.Clock;
        await WaitFor(() => win.LastSnapshot?.Now == at60, 5000);
        var s60 = win.LastSnapshot!;
        Ok(s60.Now == at60 && s60.Top.All(t => t.Athlete.Passes.All(p => p.Time <= at60) && (t.Athlete.FinishTime is null || t.Athlete.FinishTime <= at60)),
            $"Zaman çubuğu ileri (%60, {at60:HH:mm:ss}): gelecek geçiş / FINISH görünmüyor.");
        double lead60 = s60.Top.FirstOrDefault()?.Meters ?? 0;
        timeline.Value = 0.25;
        var at25 = win.Player.Clock;
        await WaitFor(() => win.LastSnapshot?.Now == at25, 5000);
        var s25 = win.LastSnapshot!;
        double lead25 = s25.Top.FirstOrDefault()?.Meters ?? 0;
        Ok(at25 < at60 && s25.Now == at25 && lead25 <= lead60, $"Zaman çubuğu geri (%25): lider {lead60:0} m → {lead25:0} m (yeniden hesaplandı).");
        SaveImage((FrameworkElement)win.Content, Theme.DarkBrush("BgBrush"), Path.Combine(outDir, "r86-02-oynatma.png"));

        // ---- 6) Kadın klasmanı oynatmada
        var gender = FindAll<ComboBox>(win).First(c => Equals(c.Tag, "track:gender"));
        gender.SelectedIndex = 1;
        await WaitFor(() => win.LastSnapshot?.Gender == GenderClass.Female, 5000);
        Ok(win.LastSnapshot?.Gender == GenderClass.Female && win.LastSnapshot.Now == at25, "Kadın klasmanı aynı oynatma anında hesaplandı.");
        gender.SelectedIndex = 0;

        // ---- 7) Durdur → 00:00:00; Baştan Başlat → oynuyor
        Click(win, "track:stop");
        await WaitFor(() => win.LastSnapshot?.Now == win.Player.From, 5000);
        Pump();
        Ok(!win.Player.Playing && win.Player.Elapsed == TimeSpan.Zero && win.ClockText == "00:00:00", "Durdur: oynatma durdu, kronometre 00:00:00.");
        Click(win, "track:restart");
        await Task.Delay(700);
        Ok(win.Player.Playing && win.Player.Elapsed > TimeSpan.Zero, "Baştan Başlat: resmi START'tan yeniden oynatılıyor.");

        // ---- 8) sona kadar oynat: kendiliğinden durur
        win.Player.SeekTo(win.Player.To.AddSeconds(-20));
        await WaitFor(() => !win.Player.Playing, 5000);
        Ok(win.Player.AtEnd && !win.Player.Playing, "Sonda oynatma kendiliğinden durdu.");

        // ---- 9) Canlı moda dönüş ve veri güvenliği
        Click(win, "track:mode:live");
        Pump();
        Ok(!win.ReplayMode, "Canlı Yarış moduna dönüldü.");
        Ok(rt.Engine.Races.All(r => guns.TryGetValue(r.Id, out var g) && g == r.GunTime), "Resmi START zamanları değişmedi (oynatma START / FINISH yazmaz).");
        Ok(rt.Db.StreamTagReads((_, _, _) => { }) >= raw, "Ham okumalar korunuyor.");
        win.Close();
        return report.ToString();
    }
}
