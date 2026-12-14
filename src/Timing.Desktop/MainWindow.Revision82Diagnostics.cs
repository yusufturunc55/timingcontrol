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
    /// Tanılama (--r82, --demo ile): mesafe seçimli YARIŞ START. Sol panel mesafe kartlarında seçim kutusu (varsayılan seçili değil, çoklu seçim),
    /// seçilince turuncu çerçeve + "START VERMEYE HAZIR", yarış / kronometre başlamaz, sonuç süzgeci değişmez; ışık kırmızıyken uyarı ve kısmi
    /// start yok; YARIŞ START (n) tek Master Clock zamanıyla yalnızca seçili mesafeleri başlatır, kart yeşil, kutu pasif, düğme yeşil "YARIŞ BAŞLADI";
    /// ikinci tıklama etkisiz; sonra başka mesafe farklı zamanda. Simülasyon reader'ı yeşil olamadığından ışık <see cref="EventRuntime.StartPrepLightOverride"/>
    /// ile verilir (yalnızca simülasyonda geçerli). Yalnızca SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision82DiagnosticsAsync(string outDir)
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
            Ok(reader is not null, $"START noktasında reader var: {reader?.Config.Name ?? "YOK"}.");
            if (reader is null) return report.ToString();
            var races = rt.StartRoleRacesAt(reader.Config.PointId).ToList();
            foreach (var race in races.Where(r => r.GunTime is not null)) rt.SetGun(race.Id, null, "r82 tanılama");   // yalnızca sanal veri
            Ok(races.Count >= 2, $"Aynı START / FINISH reader'ını kullanan mesafeler: {string.Join(", ", races.Select(r => r.Name))}.");
            if (races.Count < 2) return report.ToString();

            var light = ReaderLightColor.Green;
            rt.StartPrepLightOverride = _ => new ReaderLight(light, light.ToString(), "tanılama");
            await WaitFor(() => Vm.Races.Count(c => c.IsRace) == rt.Engine.Races.Count, 5000);
            RefreshStartSelection();
            Pump();
            RaceList.UpdateLayout();
            var selectedBefore = Vm.SelectedRace?.Id;
            double panelWidth = RaceList.ActualWidth;
            List<CheckBox> Boxes() => [.. FindAll<CheckBox>(RaceList).Where(b => (b.Tag as string) == "racestart" && b.DataContext is RaceCard { IsRace: true })];
            CheckBox? BoxOf(Race r) => Boxes().FirstOrDefault(b => ((RaceCard)b.DataContext).Id == r.Id);
            RaceCard? CardOf(Race r) => Vm.Races.FirstOrDefault(c => c.Id == r.Id);
            void Click(CheckBox box, bool on)
            {
                box.IsChecked = on;
                box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Pump();
            }

            // Demo START'ı yukarıda temizlendi; kart kronometresi saniyelik zamanlayıcıyla yenilenir — denetimden önce yenilenmesi beklenir
            // (yalnızca tanılama zamanlaması: yük altında denetim kart yenilenmeden çalışabiliyordu).
            await WaitFor(() => races.All(r => CardOf(r)?.ClockText == "--:--:--"), 5000);
            Pump();

            // ---- 1) Varsayılan: kutular seçili değil, düğme pasif
            var boxes = Boxes();
            Ok(boxes.Count == rt.Engine.Races.Count && boxes.All(b => b.IsChecked != true && b.IsEnabled),
                $"Her mesafe kartında seçim kutusu var ({boxes.Count}), hiçbiri seçili değil.");
            Ok(RaceStartButton.Visibility == Visibility.Visible && !RaceStartButton.IsEnabled && (string)RaceStartButton.Content == "YARIŞ START",
                "Üst araç çubuğunda YARIŞ START düğmesi var; seçim yokken pasif.");
            Ok(DockPanel.GetDock(RaceStartButton) == Dock.Right, "YARIŞ START araç çubuğunun sağında.");

            // ---- 2) Tek mesafe seçimi: turuncu çerçeve + START VERMEYE HAZIR, yarış başlamaz, süzgeç değişmez
            var a = races[0];
            var b = races[1];
            Click(BoxOf(a)!, true);
            var ca = CardOf(a)!;
            Ok(rt.IsStartPrepared(new StartPrepTarget(a.Id, 0, a.Name)) && ReferenceEquals(ca.StartFrameBrush, Theme.Brush("AccentBrush"))
               && ca.StartStateText == "START VERMEYE HAZIR" && ca.StartStateVisibility == Visibility.Visible,
                $"{a.Name} seçildi: kart çerçevesi TURUNCU, \"START VERMEYE HAZIR\".");
            Ok((string)RaceStartButton.Content == "YARIŞ START (1)" && RaceStartButton.IsEnabled && ReferenceEquals(RaceStartButton.Background, Theme.Brush("AccentBrush")),
                "Düğme turuncu \"YARIŞ START (1)\", etkin.");
            Ok(rt.Engine.Races.Single(r => r.Id == a.Id).GunTime is null && ca.ClockText == "--:--:--", "Seçim yarışı başlatmadı, kronometre çalışmıyor.");
            Ok(Vm.SelectedRace?.Id == selectedBefore, "Sonuç tablosu mesafe süzgeci değişmedi.");
            Ok(!ReferenceEquals(_cardViews[reader.Config.Id].Card.Background, Theme.Brush("AccentBrush")),
                "Reader kartı (fiziksel cihaz) turuncuya dönmedi — mesafe durumu reader rengine karışmıyor.");

            // ---- 3) İkinci mesafe (aynı S/F reader'ı) → YARIŞ START (2); seçimi kaldırma iptal eder
            Click(BoxOf(b)!, true);
            Ok((string)RaceStartButton.Content == "YARIŞ START (2)", "İkinci mesafe seçildi: \"YARIŞ START (2)\".");
            Click(BoxOf(b)!, false);
            Ok(!rt.IsStartPrepared(new StartPrepTarget(b.Id, 0, b.Name)) && CardOf(b)!.StartStateText.Length == 0 && (string)RaceStartButton.Content == "YARIŞ START (1)",
                "Seçim kaldırıldı: hazırlık iptal, çerçeve normal, sayı 1.");
            Click(BoxOf(b)!, true);
            RaceList.UpdateLayout();
            Ok(Math.Abs(RaceList.ActualWidth - panelWidth) < 0.5, $"Mesafeler paneli genişlemedi ({panelWidth:0} px).");
            SaveWindowImage(this, Path.Combine(outDir, "r82-01-start-vermeye-hazir.png"));

            // ---- 4) Cihaz koşulu bozuk (kırmızı): uyarı, düğme pasif, kısmi start yok
            light = ReaderLightColor.Red;
            RefreshStartSelection();
            Ok(CardOf(a)!.StartStateText.Contains("saati doğrulanmadı", StringComparison.Ordinal) && ReferenceEquals(CardOf(a)!.StartStateBrush, Theme.Brush("RedBrush"))
               && !RaceStartButton.IsEnabled, $"Saat doğrulanmamışken kartta uyarı (\"{CardOf(a)!.StartStateText}\"), YARIŞ START pasif.");
            Ok(GiveRaceStartFromToolbarForced() is null && races.All(r => rt.Engine.Races.Single(x => x.Id == r.Id).GunTime is null)
               && (LastRaceStartError ?? "").Contains(a.Name, StringComparison.Ordinal),
                "Koşul sağlanmadan YARIŞ START hiçbir mesafeyi başlatmadı; sorunlu mesafe bildirildi.");
            SaveWindowImage(this, Path.Combine(outDir, "r82-02-kosul-saglanmadi.png"));

            // ---- 5) Yeşil → YARIŞ START: tek zaman, kartlar yeşil, kutular pasif, düğme yeşil YARIŞ BAŞLADI
            light = ReaderLightColor.Green;
            RefreshStartSelection();
            var before = rt.StartClockNow();
            RaceStartButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var after = rt.StartClockNow();
            await WaitFor(() => Boxes().Count == rt.Engine.Races.Count, 5000);
            Pump();
            var ga = rt.Engine.Races.Single(r => r.Id == a.Id).GunTime;
            var gb = rt.Engine.Races.Single(r => r.Id == b.Id).GunTime;
            Ok(LastRaceStart is { } g && ga == g.GunTime && gb == g.GunTime && g.GunTime >= before && g.GunTime <= after,
                $"YARIŞ START iki mesafeye aynı resmi Gun Start'ı yazdı ({TimeFormat.DateClock(ga)}).");
            var others = races.Skip(2).ToList();
            Ok(others.All(r => rt.Engine.Races.Single(x => x.Id == r.Id).GunTime is null), "Seçilmeyen mesafelerin startına dokunulmadı.");
            Ok(ReferenceEquals(CardOf(a)!.StartFrameBrush, Theme.Brush("GreenBrush")) && ReferenceEquals(CardOf(b)!.StartFrameBrush, Theme.Brush("GreenBrush"))
               && BoxOf(a) is { IsEnabled: false } && BoxOf(b) is { IsEnabled: false }, "Başlayan kartlar YEŞİL çerçeveli, seçim kutuları pasif.");
            Ok((string)RaceStartButton.Content == "YARIŞ BAŞLADI" && !RaceStartButton.IsEnabled && ReferenceEquals(RaceStartButton.Background, Theme.Brush("GreenBrush")),
                "Düğme YEŞİL \"YARIŞ BAŞLADI\", pasif.");
            await Task.Delay(1500);
            Pump();
            Ok(CardOf(a)!.ClockText != "--:--:--" && CardOf(b)!.ClockText != "--:--:--", $"Başlayan mesafelerin kronometresi çalışıyor ({CardOf(a)!.ClockText}).");
            Ok(GiveRaceStartFromToolbar() is null && rt.Engine.Races.Single(r => r.Id == a.Id).GunTime == ga, "İkinci tıklama resmi startı değiştirmedi.");
            Ok(!rt.CanSelectStart(new StartPrepTarget(a.Id, 0, a.Name)), "Başlamış mesafe yeniden seçilemez.");
            SaveWindowImage(this, Path.Combine(outDir, "r82-03-yaris-basladi.png"));

            // ---- 6) Farklı zamanda başka mesafe (öncekiler sürerken)
            if (others.FirstOrDefault() is { } c)
            {
                await Task.Delay(300);
                Click(BoxOf(c)!, true);
                Ok((string)RaceStartButton.Content == "YARIŞ START (1)" && RaceStartButton.IsEnabled, $"Yarış sürerken {c.Name} seçildi: düğme yeniden turuncu \"YARIŞ START (1)\".");
                RaceStartButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await WaitFor(() => Boxes().Count == rt.Engine.Races.Count, 5000);
                Pump();
                var gc = rt.Engine.Races.Single(r => r.Id == c.Id).GunTime;
                Ok(gc > ga && rt.Engine.Races.Single(r => r.Id == a.Id).GunTime == ga && rt.Engine.Races.Single(r => r.Id == b.Id).GunTime == gb,
                    $"{c.Name} farklı zamanda başladı ({TimeFormat.DateClock(gc)}); önceki startlar değişmedi.");
            }
            Ok(rt.OfficialStartRunning, "Resmi start kaydı mevcut yoldan (merkezi sunucu bildirim koşulu sağlandı).");
        }
        finally
        {
            rt.StartPrepLightOverride = null;
            _skipReaderQuestions = false;
        }
        return report.ToString();
    }

    /// <summary>Tanılama: düğme pasifken de servis yolunun kısmi start vermediğini sınar (gerçek kullanıcı pasif düğmeye basamaz).</summary>
    private StartGiven? GiveRaceStartFromToolbarForced()
    {
        if (Rt is not { } rt) return null;
        try
        {
            var g = rt.GiveRaceStart("tanılama");
            LastRaceStart = g;
            return g;
        }
        catch (InvalidOperationException ex)
        {
            LastRaceStartError = ex.Message;
            return null;
        }
    }
}
