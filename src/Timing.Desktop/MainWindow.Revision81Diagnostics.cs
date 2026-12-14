using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Timing.App;
using Timing.Clock;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r81, --demo ile): START görevi olan reader kartında manuel start hazırlığı. Sağ tık menüsü (mevcut seçenekler korunur), ışık yeşil
    /// değilken hazırlık pasif, hazırlıkta turuncu kart + "START BEKLENİYOR" + büyük START düğmesi, yarış / kronometre başlamaz, reader bağlantısı ve
    /// okumalar sürer, bağlantı kesilince siyah / saat bozulunca kırmızı ve START pasif, iptal, START ile resmi Gun Start + kronometre + normal kart,
    /// verilmiş starta yeniden hazırlık yok. Simülasyon reader'ı hiçbir zaman yeşil olmadığından ışık <see cref="EventRuntime.StartPrepLightOverride"/>
    /// ile (yalnızca simülasyonda geçerli) sırayla yeşil / kırmızı / siyah verilir. Demo yarışında ana ekranda Start kartı yoksa Start noktasına
    /// "Reader Ekle" yoluyla sanal reader eklenir. Yalnızca SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision81DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        _skipReaderQuestions = true;
        try
        {
            await WaitFor(() => rt.Readers.Count > 0 && rt.ConnectedCount == rt.Readers.Count, 30000);
            var reader = rt.CardReaders().FirstOrDefault(rt.HasStartRole);
            if (reader is null && rt.Engine.Points.FirstOrDefault(p => rt.StartRoleRacesAt(p.Id).Count > 0) is { } startPoint)
            {
                ShowAddReader("simülatör", startPoint.Id, 10000);
                reader = LastAddedReader?.Reader;
                if (reader is not null) await WaitFor(() => reader.State == Timing.Reader.ConnectionState.Connected, 10000);
            }
            _cardShape = "";
            RefreshReaderCards();
            Pump();
            reader = reader is not null && rt.CardReaders().Contains(reader) ? reader : null;
            Ok(reader is not null, $"Ana ekranda START görevi olan reader kartı var: {reader?.Config.Name ?? "YOK"} ({(reader is null ? "—" : CardPointText(rt, reader))}).");
            if (reader is null) return report.ToString();
            int id = reader.Config.Id;
            var other = rt.CardReaders().FirstOrDefault(r => !rt.HasStartRole(r));
            if (other is not null) Ok(!MenuTags(BuildReaderMenu(other)).Any(t => t.StartsWith("startprep", StringComparison.Ordinal)),
                $"START görevi olmayan reader kartında ({other.Config.Name}) hazırlık seçeneği yok.");

            // Simülasyonda başlamış mesafelerin startı kaldırılır (yalnızca sanal veri) — hazırlık başlamamış mesafe ister.
            foreach (var race in rt.StartRoleRacesAt(reader.Config.PointId).Where(r => r.GunTime is not null)) rt.SetGun(race.Id, null, "r81 tanılama");
            var targets = rt.StartPrepCandidates(reader);
            Ok(targets.Count > 0, $"Başlamamış hedefler: {string.Join(", ", targets.Select(t => t.Name))}.");

            var light = ReaderLightColor.Black;
            rt.StartPrepLightOverride = _ => new ReaderLight(light, light.ToString(), "tanılama");
            // ---- 1) Menü: mevcut seçenekler korunur; siyah / kırmızıda hazırlık pasif
            var menu = BuildReaderMenu(reader);
            var tags = MenuTags(menu);
            Ok(new[] { "connect", "settings", "clear", "clock", "delete" }.All(tags.Contains), "Mevcut sağ tık seçenekleri korunuyor (Bağlan / Ayarlar / Temizle / Zamanı Eşitle / Sil).");
            var prepItem = MenuItemOf(menu, "startprep");
            Ok(prepItem is { IsEnabled: false } && (prepItem.ToolTip as string ?? "").Contains("bağlı değil", StringComparison.Ordinal),
                "Reader bağlı değilken (siyah) \"Start Vermeye Hazır\" pasif, nedeni ipucunda.");
            light = ReaderLightColor.Red;
            prepItem = MenuItemOf(BuildReaderMenu(reader), "startprep");
            Ok(prepItem is { IsEnabled: false } && (prepItem.ToolTip as string ?? "").Contains("eşit değil", StringComparison.Ordinal),
                "Saat doğrulanmamışken (kırmızı) \"Start Vermeye Hazır\" pasif — manuel hazırlık güvenlik denetimini geçersiz kılmıyor.");
            bool refused = false;
            try { PrepareStartFromCard(id); } catch (InvalidOperationException) { refused = true; }
            Ok(refused && rt.GetStartPrep(id) is null, "Kırmızıda doğrudan çağrı da reddedildi.");

            // ---- 2) Yeşil → hazırlık: turuncu kart, START BEKLENİYOR, büyük START; yarış başlamaz, bağlantı / okumalar sürer
            light = ReaderLightColor.Green;
            prepItem = MenuItemOf(BuildReaderMenu(reader), "startprep");
            Ok(prepItem is { IsEnabled: true, Header: "Start Vermeye Hazır" }, "Yeşilde \"Start Vermeye Hazır\" etkin.");
            prepItem?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump();
            var v = _cardViews[id];
            Ok(rt.GetStartPrep(id) is { } prep && prep.Targets.Count == targets.Count, "Menü seçeneği hazırlığı başlattı (bütün başlamamış hedefler).");
            Ok(ReferenceEquals(v.Card.Background, Theme.Brush("AccentBrush")) && v.Status.Text == "START BEKLENİYOR" && v.Status.Visibility == Visibility.Visible,
                "Kart TURUNCU, \"START BEKLENİYOR\" yazıyor.");
            Ok(v.StartButton.Visibility == Visibility.Visible && v.StartButton.IsEnabled && v.StartButton.Height >= 50 && v.StartButton.FontSize >= 24 && (string)v.StartButton.Content == "START",
                $"Büyük, okunaklı START düğmesi görünür ve etkin ({v.StartButton.Height:0} px, {v.StartButton.FontSize:0} pt).");
            Ok(rt.StartRoleRacesAt(reader.Config.PointId).All(r => r.GunTime is null), "Hazırlık yarışı başlatmadı (resmi start yok).");
            long raw = rt.Db.RawCount;
            await Task.Delay(2200);
            Pump();
            var raceCards = Vm.Races.Where(c => c.IsRace && targets.Any(t => t.RaceId == c.Id)).ToList();
            Ok(raceCards.Count > 0 && raceCards.All(c => c.ClockText == "--:--:--"), "Kronometre çalışmıyor (--:--:--).");
            Ok(reader.HasSession && reader.State == Timing.Reader.ConnectionState.Connected && rt.Db.RawCount >= raw,
                $"Hazırlıkta reader bağlantısı sürüyor, ham okumalar korunuyor ({raw:N0} → {rt.Db.RawCount:N0}).");
            var tagsPrep = MenuTags(BuildReaderMenu(reader));
            Ok(tagsPrep.Contains("startprep-cancel") && !tagsPrep.Contains("startprep") && tagsPrep.Contains("connect") && tagsPrep.Contains("delete"),
                "Hazırlıkta menüde \"Start Hazırlığını İptal Et\" var, mevcut seçenekler duruyor.");
            ReaderBarHost.UpdateLayout();
            SaveImage(ReaderBarHost, Theme.Brush("BgBrush"), Path.Combine(outDir, "r81-01-start-bekleniyor.png"));

            // ---- 3) Hazırlıkta bağlantı kesildi (siyah) / saat bozuldu (kırmızı): START pasif ve reddedilir
            light = ReaderLightColor.Black;
            RefreshReaderCards();
            Ok(ReferenceEquals(v.Card.Background, OpsStatus.LightBrush(ReaderLightColor.Black)) && !v.StartButton.IsEnabled && v.Status.Text.Contains("BAĞLI DEĞİL", StringComparison.Ordinal),
                "Bağlantı kesilince kart SİYAH, START pasif.");
            GiveStartFromCard(id);
            Ok(rt.StartRoleRacesAt(reader.Config.PointId).All(r => r.GunTime is null) && rt.GetStartPrep(id) is not null, "Siyahta START reddedildi, hazırlık sürüyor.");
            light = ReaderLightColor.Red;
            RefreshReaderCards();
            Ok(ReferenceEquals(v.Card.Background, OpsStatus.LightBrush(ReaderLightColor.Red)) && !v.StartButton.IsEnabled && v.Status.Text.Contains("SAAT", StringComparison.Ordinal),
                "Saat doğruluğu bozulunca kart KIRMIZI, START pasif.");
            ReaderBarHost.UpdateLayout();
            SaveImage(ReaderBarHost, Theme.Brush("BgBrush"), Path.Combine(outDir, "r81-02-saat-bozuldu.png"));

            // ---- 4) İptal
            MenuItemOf(BuildReaderMenu(reader), "startprep-cancel")?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump();
            Ok(rt.GetStartPrep(id) is null && v.StartButton.Visibility != Visibility.Visible && ReferenceEquals(v.Card.Background, Theme.Brush("Panel2Brush"))
               && rt.StartRoleRacesAt(reader.Config.PointId).All(r => r.GunTime is null), "İptal: kart normale döndü, resmi start yazılmadı.");

            // ---- 5) Yeniden hazırlık → START: resmi Gun Start, kronometre, kart normal (ortak ışık)
            light = ReaderLightColor.Green;
            PrepareStartFromCard(id);
            RefreshReaderCards();
            var before = rt.StartClockNow();
            v.StartButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var after = rt.StartClockNow();
            Pump();
            var started = rt.StartRoleRacesAt(reader.Config.PointId).Where(r => targets.Any(t => t.RaceId == r.Id)).ToList();
            Ok(LastStartGiven is { } g && started.Count > 0 && started.All(r => r.GunTime == g.GunTime) && g.GunTime >= before && g.GunTime <= after,
                $"START düğmesi resmi Gun Start'ı bastığı anda yazdı ({(LastStartGiven is { } s ? TimeFormat.DateClock(s.GunTime) : "—")}).");
            Ok(rt.GetStartPrep(id) is null && v.StartButton.Visibility != Visibility.Visible && !ReferenceEquals(v.Card.Background, Theme.Brush("AccentBrush")),
                "START sonrası kart hazırlıktan çıktı (turuncu değil; renk ortak ışıktan — doğrulanmış reader'da yeşil).");
            await Task.Delay(2500);
            Pump();
            // Resmi start yapı değişikliği sayılır; sol paneldeki mesafe kartları yeniden kurulur → güncel kartlar okunur.
            raceCards = [.. Vm.Races.Where(c => c.IsRace && started.Any(r => r.Id == c.Id))];
            Ok(raceCards.Count > 0 && raceCards.All(c => c.ClockText != "--:--:--"), $"Yarış kronometresi çalışıyor ({raceCards.FirstOrDefault()?.ClockText}).");
            Ok(rt.OfficialStartRunning, "Resmi start kaydı mevcut yoldan (merkezi sunucu bildirim koşulu sağlandı).");

            // ---- 6) Aynı mesafelere yeniden hazırlık yok
            prepItem = MenuItemOf(BuildReaderMenu(reader), "startprep");
            Ok(prepItem is { IsEnabled: false } && (prepItem.ToolTip as string ?? "").Contains("START verilmiş", StringComparison.Ordinal),
                "START verildikten sonra aynı mesafeler için \"Start Vermeye Hazır\" pasif.");
            Ok(rt.Db.RawCount >= raw, "Ham okumalar azalmadı.");
        }
        finally
        {
            rt.StartPrepLightOverride = null;
            _skipReaderQuestions = false;
        }
        return report.ToString();
    }

    private static List<string> MenuTags(ContextMenu menu) => [.. menu.Items.OfType<MenuItem>().Select(m => m.Tag as string ?? "")];

    private static MenuItem? MenuItemOf(ContextMenu menu, string tag) => menu.Items.OfType<MenuItem>().FirstOrDefault(m => (m.Tag as string) == tag);
}
