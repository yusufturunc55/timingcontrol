using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO;
using System.Text;
using System.Windows;
using Timing.App;
using Timing.App.Speaker;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r33): Canlı Spiker Ekranı. Yalnızca --demo SİMÜLASYON yarışında çalışır; gerçek veri kullanılmaz.
    /// Bağımsız pencere, canlı finişler (mükerrersiz, geçiş zamanı sırasıyla, en yeni turuncu), farklı süzgeçli ikinci pencere, durdurma sayacı,
    /// geçmiş inceleme, göğüs no arama, Gun / Mat seçimi, yazı boyutu, tam ekran, ikinci monitör (varsa), çevrimdışı dosyanın canlı akışa
    /// düşmemesi, yalnızca görüntüleme (sonuç ve ham kayıt değişmez) ve işleme süresi.
    /// </summary>
    public async Task<string> RunRevision33DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        void Skip(string text) => report.AppendLine("[--] " + text);
        var engine = rt.Engine;

        await WaitFor(() => Vm.Races.Any(c => c.IsRace), 15000);
        var finishedBefore = engine.Athletes.Where(a => engine.GetResult(a.Id)?.Status == AthleteStatus.Finished).Select(a => a.Id).ToHashSet();

        // ---- 1) Bağımsız pencere
        var w1 = OpsWindows.ShowSpeaker(this) ?? throw new InvalidOperationException("Spiker ekranı açılamadı.");
        Pump();
        Ok(w1.Owner is null && w1.ShowInTaskbar && w1.ResizeMode == ResizeMode.CanResize && IsEnabled,
            "Spiker Ekranı bağımsız pencere (sahipsiz, görev çubuğunda, boyutlandırılabilir); ana pencere kullanılabilir durumda.");
        Ok(w1.Filter == SpeakerFilter.Default, "Varsayılan süzgeç: Tüm mesafeler + Tüm Finish noktaları.");
        await WaitFor(() => w1.FeedForDiagnostics is not null, 5000);
        w1.TickForDiagnostics();
        Ok(w1.Shown.All(e => e.Live), $"Açılışta var olan {finishedBefore.Count} finiş canlı akışta yeni olarak gösterilmedi (ekranda {w1.Shown.Count}).");

        // ---- 2) Canlı finişler
        bool got = await WaitFor(() => w1.Shown.Count >= 3, 40000);
        if (!got)
        {
            Skip($"40 sn içinde yeterli canlı finiş gelmedi (ekranda {w1.Shown.Count}); canlı akış denetimleri sınırlı.");
        }
        var shown = w1.Shown.ToList();
        Ok(shown.Count <= 10, $"En çok 10 kutucuk ({shown.Count}).");
        Ok(shown.Select(e => e.AthleteId).Distinct().Count() == shown.Count, "Aynı sporcu birden fazla kutucukta değil (tekrar okumalar mükerrer üretmedi).");
        Ok(shown.Zip(shown.Skip(1)).All(p => p.First.PassTime >= p.Second.PassTime), "Sıra gerçek geçiş zamanına göre (en yeni sol üstte).");
        Ok(shown.All(e => !finishedBefore.Contains(e.AthleteId)), "Gösterilen finişlerin hiçbiri pencere açılmadan önce bitirmiş sporcu değil.");
        Ok(shown.All(e => engine.GetResult(e.AthleteId) is { Status: AthleteStatus.Finished }), "Gösterilen her finiş sonuç motorunda geçerli finiş.");
        var tiles = w1.Tiles;
        Ok(shown.Count == 0 || (tiles[0].IsNewest && tiles.Skip(1).All(t => !t.IsNewest)), "Yalnızca en yeni kutucuk turuncu çerçeveli.");
        if (shown.Count > 0)
        {
            var a0 = engine.GetAthlete(shown[0].AthleteId)!;
            var r0 = engine.GetResult(a0.Id)!;
            Ok(tiles[0].Bib == a0.Bib && tiles[0].Name == a0.DisplayName, $"Kutucuk: göğüs no {tiles[0].Bib}, ad {tiles[0].Name}.");
            string expected = r0.MatTime is { } m ? TimeFormat.Mat(m) : r0.GunTime is { } g ? TimeFormat.Gun(g) : "—";
            Ok(tiles[0].PrimaryText == expected, $"Büyük süre ({tiles[0].PrimaryLabel}) = {tiles[0].PrimaryText}; sonuç motoru {expected}.");
        }
        MainWindow.SaveWindowImage(w1, Path.Combine(outDir, "spiker1-canli.png"));

        // ---- 3) İkinci pencere, bağımsız süzgeç (kontrol noktası)
        var w2 = OpsWindows.ShowSpeaker(this)!;
        Pump();
        await WaitFor(() => w2.FeedForDiagnostics is not null, 5000);
        // Canlı akışta en çok geçişi olan kontrol noktası (simülasyonda öndeki sporcular baştaki noktaları çoktan geçmiş olabilir).
        var cpOption = w2.FeedForDiagnostics!.PointOptions().Where(o => o.Mode == SpeakerPointMode.Checkpoint)
            .Select(o => (Option: o, Count: w1.FeedForDiagnostics!.Live(new SpeakerFilter(0, SpeakerPointMode.Checkpoint, o.PointId)).Count))
            .OrderByDescending(x => x.Count).Select(x => x.Option).FirstOrDefault();
        if (cpOption is null)
        {
            Skip("Simülasyonda kontrol noktası yok; kontrol noktası süzgeci denetlenmedi.");
        }
        else
        {
            Ok(w2.SelectFilter(0, SpeakerPointMode.Checkpoint, cpOption.PointId), $"İkinci pencere: süzgeç \"{cpOption.PointName}\" seçildi.");
            Ok(w1.Filter == SpeakerFilter.Default, "Birinci pencerenin süzgeci değişmedi (pencereler bağımsız).");
            await WaitFor(() => w2.Shown.Count >= 2, 20000);
            w2.TickForDiagnostics();
            if (w2.Shown.Count == 0) Skip($"{cpOption.PointName}: pencere açıkken canlı geçiş gelmedi; kontrol noktası kutucukları denetlenmedi.");
            else Ok(w2.Shown.All(e => e.Role == PointKind.Checkpoint && e.PointId == cpOption.PointId),
                $"İkinci pencerede yalnızca {cpOption.PointName} geçişleri ({w2.Shown.Count}).");
            if (w2.Shown.Count > 0)
            {
                var e = w2.Shown[0];
                var tile = w2.FeedForDiagnostics.BuildTile(e)!;
                var gun = engine.GetOfficialStart(e.AthleteId);
                Ok(tile.GunTime == (gun is DateTime g && e.PassTime >= g ? e.PassTime - g : null), "Kontrol noktası kutucuğu o noktanın süresini gösteriyor (Finish süresi değil).");
            }
            MainWindow.SaveWindowImage(w2, Path.Combine(outDir, "spiker2-kontrol.png"));
        }

        // ---- İşleme süresi (canlı akış sürerken; iki pencere açık)
        var tickTimes = new List<double>();
        for (int i = 0; i < 12; i++)
        {
            var sw = Stopwatch.StartNew();
            w1.TickForDiagnostics();
            w2.TickForDiagnostics();
            tickTimes.Add(sw.Elapsed.TotalMilliseconds);
            await Task.Delay(250);
        }
        Ok(tickTimes.Average() < 100,
            $"İki spiker penceresinin güncelleme turu canlı akış sırasında ortalama {tickTimes.Average():0.00} ms, en çok {tickTimes.Max():0.00} ms ({engine.AthleteCount:N0} sporcu; reader akışı ayrı iş parçacığında, kuyrukla beslenir).");

        // ---- 4) Durdur / devam
        w1.TogglePause();
        w1.TickForDiagnostics();
        var frozen = w1.Shown.Select(e => e.Seq).ToList();
        await Task.Delay(TimeSpan.FromSeconds(4));
        w1.TickForDiagnostics();
        Ok(w1.Mode == SpeakerWindow.ViewMode.Paused && w1.Shown.Select(e => e.Seq).SequenceEqual(frozen), "Durdurulmuşken ekran sabit kaldı.");
        if (w1.NewCount > 0) Ok(true, $"Durdurulmuşken {w1.NewCount} yeni geçiş sayıldı (kaybolmadı).");
        else Skip("Durdurma süresince yeni finiş gelmedi; sayaç denetlenmedi.");
        int pendingNew = w1.NewCount;
        MainWindow.SaveWindowImage(w1, Path.Combine(outDir, "spiker1-durduruldu.png"));
        w1.TogglePause();
        w1.TickForDiagnostics();
        var newestLive = w1.FeedForDiagnostics!.Live(w1.Filter, 0, 10);
        Ok(w1.Mode == SpeakerWindow.ViewMode.Live && w1.Shown.Select(e => e.Seq).SequenceEqual(newestLive.Select(e => e.Seq)),
            $"Devam: ekran son 10 canlı geçişe döndü (bekleyen {pendingNew} geçiş eklendi).");

        // ---- 5) Geçmiş inceleme, arama, süre seçimi, yazı boyutu
        w1.Older();
        w1.TickForDiagnostics();
        Ok(w1.Mode == SpeakerWindow.ViewMode.History && w1.Shown.All(e => !e.Live) && !w1.Tiles.Any(t => t.IsNewest),
            $"Önceki: geçmiş inceleme ({w1.Shown.Count} kutucuk, turuncu 'yeni' işareti yok).");
        w1.BackToLive();
        w1.TickForDiagnostics();
        Ok(w1.Mode == SpeakerWindow.ViewMode.Live, "Son 10 (canlı) düğmesi canlı akışa döndürdü.");
        var anyFinisher = engine.Athletes.FirstOrDefault(a => engine.GetResult(a.Id)?.Status == AthleteStatus.Finished);
        if (anyFinisher is not null)
        {
            Ok(w1.SearchBib(anyFinisher.Bib), $"Göğüs no {anyFinisher.Bib} arandı.");
            w1.TickForDiagnostics();
            Ok(w1.Mode == SpeakerWindow.ViewMode.Search && w1.Tiles[0].Bib == anyFinisher.Bib, "Arama sonucu kutucukta.");
            w1.BackToLive();
            w1.TickForDiagnostics();
        }
        string labelBefore = w1.Tiles[0].PrimaryLabel;
        w1.ToggleTimeForDiagnostics();
        w1.TickForDiagnostics();
        Ok(w1.GunPrimary && (w1.Shown.Count == 0 || w1.Tiles[0].PrimaryLabel.StartsWith("GUN", StringComparison.Ordinal) || w1.Tiles[0].SecondaryText.Length == 0),
            $"Büyük süre Gun Time'a çevrildi ({labelBefore} → {w1.Tiles[0].PrimaryLabel}).");
        w1.ToggleTimeForDiagnostics();
        w1.ZoomForDiagnostics(+0.2);
        Pump();
        Ok(Math.Abs(w1.Scale - 1.2) < 0.001, "Yazı boyutu büyütüldü (×1,2).");
        w1.ZoomForDiagnostics(-0.2);

        // ---- 6) Tam ekran ve ikinci monitör
        w1.ToggleFullScreen();
        Pump();
        Ok(w1.IsFullScreen && w1.WindowStyle == WindowStyle.None && w1.WindowState == WindowState.Maximized, "Tam ekran: çerçevesiz, ekranı kaplıyor.");
        w1.TickForDiagnostics();
        Pump();
        MainWindow.SaveWindowImage(w1, Path.Combine(outDir, "spiker1-tamekran.png"));
        w1.ToggleFullScreen();
        Pump();
        Ok(!w1.IsFullScreen && w1.WindowStyle == WindowStyle.SingleBorderWindow && w1.ResizeMode == ResizeMode.CanResize, "Tam ekrandan çıkış: pencere eski haline döndü.");
        // İkinci monitör: Windows'un monitör bilgisiyle doğrulanır (koordinat değil, pencerenin gerçekten bulunduğu monitör).
        var monitors = R33Monitors();
        var mainHwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        var mainMonitor = R33MonitorFromWindow(mainHwnd, 2);
        string mainName = monitors.FirstOrDefault(m => m.Handle == mainMonitor).Name ?? "?";
        var second = monitors.FirstOrDefault(m => m.Handle != mainMonitor); // ana pencerenin OLMADIĞI monitör
        if (monitors.Count < 2 || second.Handle == IntPtr.Zero)
        {
            Skip($"Bu bilgisayarda {monitors.Count} monitör algılandı: ikinci monitöre taşıma DENETLENMEDİ (gerçek ortamda elle sınanmalı).");
        }
        else
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(w1).Handle;
            var toDip = PresentationSource.FromVisual(w1)!.CompositionTarget!.TransformFromDevice;
            var target = toDip.Transform(new Point(second.Work.Left + 60, second.Work.Top + 60));
            w1.WindowState = WindowState.Normal;
            w1.Left = target.X;
            w1.Top = target.Y;
            Pump();
            Ok(R33MonitorFromWindow(hwnd, 2) == second.Handle,
                $"Spiker penceresi ana pencereden farklı monitöre taşındı (Windows: spiker {second.Name}{(second.Primary ? " (birincil)" : "")}, ana pencere {mainName}; ekran {second.Bounds.Right - second.Bounds.Left} × {second.Bounds.Bottom - second.Bounds.Top}).");
            Ok(R33MonitorFromWindow(mainHwnd, 2) == mainMonitor && IsEnabled && WindowState != WindowState.Minimized,
                "Ana pencere kendi monitöründe kaldı ve kullanılabilir (iki ekran aynı anda).");
            w1.ToggleFullScreen();
            Pump();
            await Task.Delay(300);
            Pump();
            R33GetWindowRect(hwnd, out var rect);
            bool covers = rect.Left <= second.Bounds.Left && rect.Top <= second.Bounds.Top && rect.Right >= second.Bounds.Right && rect.Bottom >= second.Bounds.Bottom;
            Ok(R33MonitorFromWindow(hwnd, 2) == second.Handle && covers,
                $"İkinci monitörde tam ekran: pencere {rect.Left},{rect.Top} – {rect.Right},{rect.Bottom}; monitör {second.Bounds.Left},{second.Bounds.Top} – {second.Bounds.Right},{second.Bounds.Bottom}.");
            w1.TickForDiagnostics();
            Pump();
            MainWindow.SaveWindowImage(w1, Path.Combine(outDir, "spiker1-ikinci-monitor-tamekran.png"));
            w1.ToggleFullScreen();
            Pump();
            Ok(R33MonitorFromWindow(hwnd, 2) == second.Handle && w1.WindowStyle == WindowStyle.SingleBorderWindow, "Tam ekrandan çıkınca pencere ikinci monitörde, normal halinde.");
        }

        // ---- 7) Yalnızca görüntüleme ve çevrimdışı dosya
        await rt.DisconnectAllAsync();
        await rt.FlushAsync(TimeSpan.FromSeconds(10));
        rt.RecalculateNow();
        await Task.Delay(800);
        w1.TickForDiagnostics();
        long raw = rt.Db.RawCount;
        var results = engine.Athletes.Select(a => engine.GetResult(a.Id)).ToList();
        w1.Older();
        w1.TickForDiagnostics();
        w1.BackToLive();
        w1.SelectFilter(engine.Races.First().Id, SpeakerPointMode.AllFinish, 0);
        w1.TickForDiagnostics();
        w1.SelectFilter(0, SpeakerPointMode.AllFinish, 0);
        w1.TickForDiagnostics();
        rt.RecalculateNow();
        Ok(rt.Db.RawCount == raw && engine.Athletes.Select(a => engine.GetResult(a.Id)).SequenceEqual(results),
            "Spiker işlemleri ham kayıtları ve sonuçları değiştirmedi (yalnızca görüntüleme).");

        var finishReader = rt.Readers.FirstOrDefault(r => engine.Points.FirstOrDefault(p => p.Id == r.Config.PointId)?.Kind == PointKind.Finish);
        var gunTime = engine.Races.Select(r => r.GunTime).FirstOrDefault(g => g is not null);
        var notFinished = engine.Athletes.Where(a => engine.GetResult(a.Id)?.Status != AthleteStatus.Finished && engine.GetOfficialStart(a.Id) is not null)
            .Take(5).ToList();
        if (finishReader is null || gunTime is null || notFinished.Count == 0)
        {
            Skip("Çevrimdışı dosya denetimi için uygun Finish reader / sporcu yok.");
        }
        else
        {
            string file = Path.Combine(outDir, "usb-finish.txt");
            var lines = notFinished.Select((a, i) => IpicoLineBuilder.BuildTagLine(0, a.ChipId, 0, 1, engine.GetOfficialStart(a.Id)!.Value.AddHours(3).AddSeconds(i))).ToList();
            File.WriteAllLines(file, lines);
            var before = w1.FeedForDiagnostics!.Live(SpeakerFilter.Default).Count;
            var imp = rt.ImportPassFile(file, finishReader.Config.Id);
            rt.RecalculateNow();
            await Task.Delay(500);
            w1.TickForDiagnostics();
            var ids = notFinished.Select(a => a.Id).ToHashSet();
            int nowFinished = notFinished.Count(a => engine.GetResult(a.Id)?.Status == AthleteStatus.Finished);
            var live = w1.FeedForDiagnostics.Live(SpeakerFilter.Default);
            Ok(imp.Added == lines.Count && live.Count == before && !live.Any(e => ids.Contains(e.AthleteId)),
                $"Çevrimdışı dosyadan {imp.Added} Finish okuması içe aktarıldı ({nowFinished} sporcu sonuçta bitirdi) ama canlı spiker akışına düşmedi.");
        }

        w2.Close();
        w1.Close();
        Pump();
        Ok(!OpsWindows.OpenWindows.OfType<SpeakerWindow>().Any(), "Spiker pencereleri kapatıldı; olay abonelikleri kaldırıldı.");
        return report.ToString();
    }

    // ---- Tanılama: monitör bilgisi (Win32; yalnızca okur)
    [StructLayout(LayoutKind.Sequential)]
    private struct R33Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct R33MonitorInfoEx
    {
        public int Size;
        public R33Rect Monitor;
        public R33Rect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    private delegate bool R33MonitorEnum(IntPtr monitor, IntPtr hdc, ref R33Rect rect, IntPtr data);

    [DllImport("user32.dll", EntryPoint = "EnumDisplayMonitors")] private static extern bool R33EnumDisplayMonitors(IntPtr hdc, IntPtr clip, R33MonitorEnum proc, IntPtr data);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)] private static extern bool R33GetMonitorInfo(IntPtr monitor, ref R33MonitorInfoEx info);
    [DllImport("user32.dll", EntryPoint = "MonitorFromWindow")] private static extern IntPtr R33MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowRect")] private static extern bool R33GetWindowRect(IntPtr hwnd, out R33Rect rect);

    private static List<(IntPtr Handle, bool Primary, string Name, R33Rect Bounds, R33Rect Work)> R33Monitors()
    {
        var list = new List<(IntPtr, bool, string, R33Rect, R33Rect)>();
        R33EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr _, ref R33Rect _, IntPtr _) =>
        {
            var info = new R33MonitorInfoEx { Size = Marshal.SizeOf<R33MonitorInfoEx>() };
            if (R33GetMonitorInfo(m, ref info)) list.Add((m, (info.Flags & 1) != 0, info.Device, info.Monitor, info.Work));
            return true;
        }, IntPtr.Zero);
        return list;
    }
}
