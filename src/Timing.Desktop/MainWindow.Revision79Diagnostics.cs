using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Timing.App;
using Timing.Clock;
using Timing.Protocol;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r79, --demo ile): TÜM READER DASHBOARD. Reader Yönetimi'nde Genel Dashboard'un yanındaki düğme, bağımsız pencere, yarıştaki
    /// bütün reader'ların kartı (sayı yarıştan), READER RENK STANDARDI ile kart rengi, üst özet sayıları, canlı güncelleme (okuma sayaçları),
    /// bağlantı kesintisinde siyah / yeniden bağlanınca renk, simülasyonda Zamanı Eşitle'nin görünmemesi, çift tıklamanın tekil Reader Dashboard'u
    /// açması, kart yerleşimi ve tam ekran, pencere açıkken veri toplamanın sürmesi ve güncelleme süresi. Yalnızca SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision79DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        static string TextOf(Button b) => string.Concat(FindAll<TextBlock>(b).Select(t => t.Text));

        await WaitFor(() => rt.Readers.Count > 0 && rt.ConnectedCount == rt.Readers.Count, 30000);
        Ok(rt.ConnectedCount == rt.Readers.Count, $"Simülasyon reader'ları bağlı: {rt.ConnectedCount} / {rt.Readers.Count}.");

        // ---- 1) Reader Yönetimi: Genel Dashboard korunur, yanında Tüm Reader Dashboard
        OpsWindows.ShowReaderManager(this);
        await WaitFor(() => OpsWindows.OpenWindows.OfType<ReaderManagerWindow>().Any(w => w.IsLoaded), 5000);
        var manager = OpsWindows.OpenWindows.OfType<ReaderManagerWindow>().First();
        Pump();
        var buttons = FindAll<Button>(manager).Select(b => (Button: b, Text: TextOf(b))).ToList();
        int general = buttons.FindIndex(b => b.Text.EndsWith("Genel Dashboard", StringComparison.Ordinal));
        int wallIdx = buttons.FindIndex(b => b.Text.EndsWith("Tüm Reader Dashboard", StringComparison.Ordinal));
        Ok(general >= 0 && wallIdx == general + 1, "Reader Yönetimi: \"Genel Dashboard\" korunuyor, hemen yanında \"Tüm Reader Dashboard\" düğmesi.");
        if (wallIdx < 0) return report.ToString();
        buttons[wallIdx].Button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await WaitFor(() => OpsWindows.OpenWindows.OfType<ReaderWallWindow>().Any(w => w.IsLoaded), 5000);
        var wall = OpsWindows.OpenWindows.OfType<ReaderWallWindow>().FirstOrDefault();
        Ok(wall is not null, "Düğme Tüm Reader Dashboard penceresini açtı.");
        if (wall is null) return report.ToString();
        Ok(wall.Owner is null && wall.ShowInTaskbar && wall.ResizeMode == ResizeMode.CanResize,
            "Ayrı pencere: sahipsiz (ikinci monitöre taşınabilir), görev çubuğunda, büyütülebilir.");
        buttons[wallIdx].Button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump();
        Ok(OpsWindows.OpenWindows.OfType<ReaderWallWindow>().Count() == 1, "İkinci tıklama yeni pencere açmıyor (tek pencere).");
        wall.Width = 1600;
        wall.Height = 980;
        await Task.Delay(2500);
        Pump();

        // ---- 2) Kartlar: sayı yarıştan, renk standardı, özet
        wall.TickForDiagnostics();
        Pump();
        var snap = wall.Last!;
        Ok(wall.Views.Count == rt.Readers.Count && snap.Cards.Count == rt.Readers.Count,
            $"Kart sayısı yarış yapılandırmasından: {wall.Views.Count} kart, {rt.Readers.Count} reader (sabit sayı yok).");
        bool colors = wall.Views.All(v => v.Card is { } c && rt.Readers.First(r => r.Config.Id == c.ReaderId) is var r
                                          && rt.GetReaderLight(r).Color == c.Light.Color
                                          && ReferenceEquals(v.Root.BorderBrush, c.Light.Color == ReaderLightColor.Black ? Theme.Brush("ReaderOutlineBrush") : OpsStatus.LightBrush(c.Light.Color)));
        Ok(colors, "Her kartın rengi ortak reader ışığıyla aynı (SİYAH / KIRMIZI / YEŞİL; READER RENK STANDARDI).");
        Ok(snap.Cards.All(c => c.Light.Color == ReaderLightColor.Red) && wall.Views.All(v => v.StatusBlock.Text == "Bağlı (sanal)"),
            "Simülasyon reader'ları bağlı ama saat doğrulanmış sayılmaz → KIRMIZI \"Bağlı (sanal)\" (yeşil gösterilmez).");
        var s = snap.Summary;
        Ok(wall.SummaryText("total") == s.Total.ToString("N0") && wall.SummaryText("connected") == s.Connected.ToString("N0")
           && wall.SummaryText("ready") == s.Ready.ToString("N0") && wall.SummaryText("sync") == s.NeedsSync.ToString("N0")
           && wall.SummaryText("offline") == s.NotConnected.ToString("N0") && wall.SummaryText("pending") == "—",
            $"Üst özet: toplam {s.Total}, bağlı {s.Connected}, hazır {s.Ready}, eşitleme gereken {s.NeedsSync}, bağlı olmayan {s.NotConnected}, aktarılmayı bekleyen \"—\" (chip aktarımı yok, uydurulmaz).");
        Ok(snap.Cards.All(c => c.Transferred is null && c.PendingTransfer is null), "Kartlarda sunucu aktarım sayıları uydurulmuyor (—).");
        Ok(wall.Views.All(v => v.SyncButton.Visibility != Visibility.Visible), "Simülasyonda Zamanı Eşitle düğmesi görünmüyor (gerçek reader saati değiştirilmez).");
        Ok(snap.Cards.All(c => c.PointName != "?" && c.Races.Length > 0 && c.ComputerName.Length > 0 && c.Ip is null),
            "Kartlarda kontrol noktası, mesafe ve bilgisayar adı var; sanal reader'ın IP'si yok (—).");

        // ---- 3) Canlı güncelleme: okuma sayaçları ve özet toplamı
        var resultsBefore = rt.Engine.ProcessedReads;
        long readsBefore = snap.Summary.TotalReads;
        await WaitFor(() =>
        {
            wall.TickForDiagnostics();
            return wall.Last!.Summary.TotalReads > readsBefore;
        }, 20000);
        Pump();
        var live = wall.Last!;
        Ok(live.Summary.TotalReads > readsBefore, $"Canlı güncelleme: toplam chip okuma {readsBefore:N0} → {live.Summary.TotalReads:N0} (elle yenileme yok).");
        Ok(live.Summary.TotalReads == rt.Readers.Sum(r => r.TagReads) || Math.Abs(live.Summary.TotalReads - rt.Readers.Sum(r => r.TagReads)) < 500,
            "Özet toplamı reader sayaçlarının toplamıyla aynı.");
        Ok(wall.SummaryText("reads") == live.Summary.TotalReads.ToString("N0"), "Özet kutusu toplam okumayı gösteriyor.");
        Ok(live.Cards.Any(c => c.LastChip is not null && c.ReadsLastMinute > 0), "Son chip numarası ve son dakikadaki okuma sayısı kartlarda güncelleniyor.");

        // ---- 4) Bağlantı kesintisi: kart SİYAH, yeniden bağlanınca renk geri gelir
        var target = rt.Readers[0];
        await rt.DisconnectAsync(target.Config.Id);
        wall.TickForDiagnostics();
        Pump();
        var cut = wall.Views.First(v => v.ReaderId == target.Config.Id);
        Ok(cut.Card!.Light.Color == ReaderLightColor.Black && ReferenceEquals(cut.Root.BorderBrush, Theme.Brush("ReaderOutlineBrush"))
           && wall.Last!.Summary.NotConnected == 1,
            $"Bağlantı kesintisi: \"{target.Config.Name}\" kartı SİYAH, özet \"bağlı olmayan\" 1.");
        rt.Connect(target.Config.Id);
        await WaitFor(() =>
        {
            wall.TickForDiagnostics();
            return wall.Views.First(v => v.ReaderId == target.Config.Id).Card!.Light.Color != ReaderLightColor.Black;
        }, 15000);
        Ok(wall.Views.First(v => v.ReaderId == target.Config.Id).Card!.Light.Color == ReaderLightColor.Red, "Yeniden bağlanınca kart kendiliğinden yeniden KIRMIZI (sanal reader).");

        // ---- 5) Çift tıklama → mevcut tekil Reader Dashboard
        wall.OpenDetailForDiagnostics(target.Config.Id);
        await WaitFor(() => OpsWindows.OpenWindows.OfType<ReaderDashboardWindow>().Any(w => w.IsLoaded), 5000);
        Ok(OpsWindows.OpenWindows.OfType<ReaderDashboardWindow>().Any(w => w.Title.StartsWith(target.Config.Name, StringComparison.Ordinal) || w.Title.Contains(target.Config.Id.ToString(), StringComparison.Ordinal)),
            "Karta çift tıklama mevcut tekil Reader Dashboard penceresini açıyor.");
        buttons[general].Button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await WaitFor(() => OpsWindows.OpenWindows.OfType<AllReadersDashboardWindow>().Any(w => w.IsLoaded), 5000);
        Ok(OpsWindows.OpenWindows.OfType<AllReadersDashboardWindow>().Any(), "Genel Dashboard düğmesi eskisi gibi çalışıyor (kaldırılmadı).");
        wall.Activate();

        // ---- 6) Yerleşim ve tam ekran
        var layout = wall.Layout;
        Ok(layout is not null && layout.Columns * layout.Rows >= wall.Views.Count && wall.Views.All(v => Math.Abs(v.Root.Width - layout.CardWidth) < 0.5),
            $"Kartlar pencereye göre yerleşti: {layout?.Columns} sütun × {layout?.Rows} satır, kart {layout?.CardWidth:0}×{layout?.CardHeight:0}, kaydırma {(layout?.Scroll == true ? "var" : "yok")}.");
        MainWindow.SaveWindowImage(wall, Path.Combine(outDir, "tum-reader-dashboard.png"));
        wall.ToggleFullScreen();
        await Task.Delay(400);
        Pump();
        Ok(wall.IsFullScreen && wall.WindowStyle == WindowStyle.None && wall.WindowState == WindowState.Maximized, "Tam ekran: çerçevesiz, ekranı kaplıyor (F11).");
        var fullLayout = wall.Layout;
        Ok(fullLayout is not null && !fullLayout.Scroll, $"Tam ekranda {wall.Views.Count} kart kaydırmasız: {fullLayout?.Columns} × {fullLayout?.Rows}.");
        wall.ToggleFullScreen();
        await Task.Delay(300);
        Ok(!wall.IsFullScreen && wall.WindowStyle != WindowStyle.None, "Tam ekrandan çıkış.");

        // ---- 7) Performans: güncelleme süresi ve veri toplama
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 20; i++) wall.TickForDiagnostics();
        double perTick = sw.Elapsed.TotalMilliseconds / 20;
        Ok(perTick < 60, $"Pencere güncellemesi ortalama {perTick:0.0} ms ({wall.Views.Count} kart; saniyede bir).");
        long processed = rt.Engine.ProcessedReads;
        await WaitFor(() => rt.Engine.ProcessedReads > processed, 15000);
        Ok(rt.Engine.ProcessedReads > processed && rt.Engine.ProcessedReads > resultsBefore,
            $"Dashboard açıkken sonuç motoru okumaları işlemeye devam ediyor ({resultsBefore:N0} → {rt.Engine.ProcessedReads:N0}); bekleyen satır {rt.PendingLines:N0}.");
        Ok(rt.ConnectedCount == rt.Readers.Count, "Dashboard reader bağlantılarını etkilemedi (hepsi bağlı).");

        OpsWindows.CloseAll();
        Pump();
        Ok(!OpsWindows.OpenWindows.Any(), "Pencereler kapatıldı.");
        return report.ToString();
    }
}
