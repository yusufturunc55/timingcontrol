using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Timing.App;
using Timing.App.Manual;
using Timing.App.Tracking;
using Timing.Protocol;
using Timing.Racing;
using RecordScope = Timing.App.Tracking.RecordScope;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r83, --demo ile): PARKUR TAKİBİ. Sol menüde turuncu simgeli "Parkur Takibi", ayrı pencere, mesafe listesi yarıştan, START
    /// ile kendiliğinden başlayan kronometre, ilk üç işaretçi + WR (mavi) + CR (mor) = beş işaretçi, etiketlerin çakışmaması, üç sporcu kartı,
    /// Erkek / Kadın değişimi, GPX yükleme (şematik → gerçek geometri), yeniden oynatmada gelecek verinin görünmemesi ve mor uyarı şeridi,
    /// hesabın arka planda sürmesi ve ana pencerenin yanıt vermesi, ham okuma / sonuçların değişmemesi. Yalnızca SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision83DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        // Simülasyon yarışı başlasın ve ara geçişler gelsin.
        await WaitFor(() => rt.Engine.Races.Any(r => r.GunTime is not null), 30000);
        await WaitFor(() => rt.TrackingSnapshot(force: true).Athletes.Count(a => a.Passes.Count > 0) >= 6, 60000);
        long raw = rt.Db.StreamTagReads((_, _, _) => { });

        // ---- 1) sol menü
        var item = FindAll<ListBoxItem>(this).FirstOrDefault(i => Equals(i.Tag, "tracking"));
        Ok(item is not null, "Sol menüde \"Parkur Takibi\" öğesi var.");
        var icon = item is null ? null : FindAll<TextBlock>(item).FirstOrDefault();
        Ok(icon?.Foreground is SolidColorBrush b && b.Color == ((SolidColorBrush)Theme.Brush("AccentBrush")).Color, "Menü simgesi turuncu (vurgu rengi).");
        if (item is null) return report.ToString();
        NavList.SelectedItem = item;
        await WaitFor(() => OpsWindows.OpenWindows.OfType<CourseTrackingWindow>().Any(w => w.IsLoaded), 5000);
        var win = OpsWindows.OpenWindows.OfType<CourseTrackingWindow>().FirstOrDefault();
        Ok(win is not null, "Parkur Takibi ayrı pencerede açıldı.");
        if (win is null) return report.ToString();
        Ok(win.Owner is null && win.ShowInTaskbar && win.ResizeMode == ResizeMode.CanResize, "Ayrı pencere: sahipsiz (ikinci monitör), görev çubuğunda, büyütülebilir.");
        win.Width = 1600;
        win.Height = 960;

        var raceBox = FindAll<ComboBox>(win).First(c => Equals(c.Tag, "track:race"));
        var names = raceBox.Items.OfType<ComboBoxItem>().Select(i => (string)i.Content).ToList();
        var expected = rt.Engine.Races.Where(r => r.DistanceM > 0).Select(r => r.Name).ToList();
        Ok(names.SequenceEqual(expected), $"Mesafe listesi yarış ayarlarından: {string.Join(", ", names)}.");
        // En çok gerçek geçişli mesafe seçilir.
        var data = rt.TrackingSnapshot(force: true);
        var busiest = data.Races.Where(r => r.Meters > 0).OrderByDescending(r => data.Athletes.Count(a => a.RaceId == r.Id && a.Passes.Count > 0)).First();
        raceBox.SelectedItem = raceBox.Items.OfType<ComboBoxItem>().First(i => (int)i.Tag == busiest.Id);
        var genderBox = FindAll<ComboBox>(win).First(c => Equals(c.Tag, "track:gender"));
        var g = data.Athletes.Where(a => a.RaceId == busiest.Id && a.Passes.Count > 0).GroupBy(a => a.Gender).OrderByDescending(x => x.Count()).First().Key;
        genderBox.SelectedIndex = g == GenderClass.Female ? 1 : 0;

        // ---- 2) rekorlar: CR yarışa, WR uygulama verisine (kaynaklı; tanılama değerleri yalnızca bu geçici veri klasöründe)
        double leaderFinish = data.Athletes.Where(a => a.RaceId == busiest.Id && a.Passes.Count > 0 && a.OfficialStart is not null)
            .Select(a => a.Passes.Max(p => p.Meters) / (a.Passes.Max(p => p.Time) - a.OfficialStart!.Value).TotalSeconds).DefaultIfEmpty(3).Max();
        double finishEst = busiest.Meters / Math.Max(0.5, leaderFinish);
        rt.SaveCourseRecord(new RecordInfo(RecordScope.Course, busiest.Meters, g, Math.Round(finishEst * 1.05), "Tanılama CR", "TUR", "2025", "Tanılama (simülasyon)", "", [], Distance: busiest.Name));
        RecordStore.SaveWorld(Vm.Paths.Root, [new RecordInfo(RecordScope.World, busiest.Meters, g, Math.Round(finishEst * 0.9), "Tanılama WR", "KEN", "2025", "Tanılama (simülasyon)", "", [new RecordSplit(busiest.Meters / 2, Math.Round(finishEst * 0.44))])]);
        RecordStore.InvalidateWorldCache();
        await WaitFor(() => win.LastSnapshot is { Top.Count: 3, World: not null, Course: not null }, 15000);
        Pump();
        var s = win.LastSnapshot;
        Ok(s is { Start: not null } && s.ElapsedSeconds > 0, $"Kronometre resmi START'tan kendiliğinden çalışıyor: {CourseTrackingWindow.Deg(s?.ElapsedSeconds)}.");
        Ok(s is { Top.Count: 3 }, $"İlk üç hesaplandı ({s?.Tracked} sporcu izleniyor): {string.Join(", ", s?.Top.Select(t => t.Athlete.Bib) ?? [])}.");
        Ok(s?.World is not null && s.Course is not null, "WR ve CR sanal koşucuları hesaplandı.");
        await Task.Delay(600);
        Pump();
        var labels = win.Canvas.LastLabels;
        Ok(labels.Count(l => l.Key.StartsWith("a:", StringComparison.Ordinal)) == 3 && labels.Any(l => l.Key == "r:wr") && labels.Any(l => l.Key == "r:cr"),
            $"Parkurda beş işaretçi: 3 sporcu + WR + CR (çizilen {labels.Count}).");
        bool overlap = labels.SelectMany((a, i) => labels.Skip(i + 1).Select(c => a.Label.IntersectsWith(c.Label))).Any(x => x);
        Ok(!overlap, "İşaretçi etiketleri birbirinin üstüne binmiyor.");
        Ok(win.CardCount == 3, $"Sağda üç sporcu kartı ({win.CardCount}).");
        Ok(s is not null && s.Top.All(t => s.Gaps.ContainsKey(t.Athlete.Id) && s.Gaps[t.Athlete.Id].FinishVsCr is not null),
            "Her kartta CR / WR farkı (anlık ve tahmini bitiriş ayrı) hesaplandı.");
        Ok(win.Canvas.IsSchematic, "GPX yokken şematik parkur (koordinat uydurulmadı).");
        SaveImage((FrameworkElement)win.Content, Theme.DarkBrush("BgBrush"), Path.Combine(outDir, "parkur-takibi.png"));

        // ---- 3) Erkek / Kadın
        int before = win.ComputeCount;
        genderBox.SelectedIndex = genderBox.SelectedIndex == 0 ? 1 : 0;
        await WaitFor(() => win.ComputeCount > before + 1 && win.LastSnapshot?.Gender != g, 5000);
        var other = win.LastSnapshot;
        Ok(other is not null && other.Gender != g && other.Top.All(t => t.Athlete.Gender == other.Gender), "Klasman değişince yalnızca o klasmanın ilk üçü.");
        genderBox.SelectedIndex = g == GenderClass.Female ? 1 : 0;

        // ---- 4) GPX
        string gpx = Path.Combine(outDir, "parkur.gpx");
        double deg = busiest.Meters / 111320.0 / 2;
        File.WriteAllText(gpx, FormattableString.Invariant($"<?xml version=\"1.0\"?><gpx version=\"1.1\" xmlns=\"http://www.topografix.com/GPX/1/1\"><trk><trkseg><trkpt lat=\"0\" lon=\"0\"/><trkpt lat=\"0\" lon=\"{deg}\"/><trkpt lat=\"0.002\" lon=\"{deg}\"/><trkpt lat=\"0.002\" lon=\"0\"/></trkseg></trk></gpx>"));
        var fit = rt.SaveCourseGpx(busiest.Id, gpx);
        await WaitFor(() => !win.Canvas.IsSchematic, 5000);
        Ok(!win.Canvas.IsSchematic, $"GPX yüklendi, gerçek geometri çiziliyor ({fit.Text}).");
        await Task.Delay(500);
        Pump();
        SaveImage((FrameworkElement)win.Content, Theme.DarkBrush("BgBrush"), Path.Combine(outDir, "parkur-takibi-gpx.png"));

        // ---- 5) arka plan hesabı, ana pencere yanıt veriyor
        int c0 = win.ComputeCount;
        var lat = new List<double>();
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 3000)
        {
            var t = Stopwatch.StartNew();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input);
            lat.Add(t.Elapsed.TotalMilliseconds);
            await Task.Delay(100);
        }
        Ok(win.ComputeCount - c0 >= 3, $"Saniyede en az bir güncelleme ({win.ComputeCount - c0} hesap / 3 sn).");
        Ok(lat.Max() < 500, $"Ana pencere yanıt veriyor (en uzun bekleme {lat.Max():0} ms).");

        // ---- 6) yeniden oynatma: gelecek veri yok, mor şerit
        var range = ReplayPlayer.RangeFor(rt.TrackingSnapshot(), win.SelectedRaceId)!.Value;
        var mid = range.From + TimeSpan.FromSeconds((range.To - range.From).TotalSeconds / 2);
        win.ReplayAt(mid);
        await WaitFor(() => win.LastSnapshot?.Now == mid, 5000);
        var rs = win.LastSnapshot;
        Ok(win.ReplayMode && rs?.Now == mid, $"Geçmiş yarış simülasyonu: saat {mid:HH:mm:ss}.");
        Ok(rs is not null && rs.Top.All(t => t.Athlete.Passes.All(p => p.Time <= mid) && (t.Athlete.FinishTime is null || t.Athlete.FinishTime <= mid)),
            "Oynatmada o andan sonraki geçiş / FINISH görünmüyor (gelecek veri sızmıyor).");
        var banner = FindAll<TextBlock>(win).FirstOrDefault(t => t.Text.StartsWith("GEÇMİŞ YARIŞ SİMÜLASYONU", StringComparison.Ordinal));
        Ok(banner is not null && banner.IsVisible, "Oynatma kipi mor şeritle görsel olarak ayrılıyor.");
        Pump();
        SaveImage((FrameworkElement)win.Content, Theme.DarkBrush("BgBrush"), Path.Combine(outDir, "parkur-takibi-oynatma.png"));
        FindAll<Button>(win).First(x => Equals(x.Tag, "track:mode:live")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Pump();
        Ok(!win.ReplayMode, "Canlı takibe dönüldü.");

        // ---- 7) veri güvenliği
        Ok(rt.Db.StreamTagReads((_, _, _) => { }) >= raw, "Ham okumalar korunuyor (simülasyon akışı sürüyor; takip okuma silmez / yazmaz).");
        Ok(rt.Engine.Athletes.All(a => a.StatusOverride is null or AthleteStatus.Dns or AthleteStatus.Dnf or AthleteStatus.Dsq), "Takip hiçbir sporcuya durum yazmadı.");
        win.Close();
        return report.ToString();
    }
}
