using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Timing.App;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r50, --demo OLMADAN, ayrı --data-root zorunlu): kurulum sihirbazında "Start / Finish Aynı Yer" onay kutusu ve Reader adımında
    /// tek "Ortak Start / Finish" alanı. Senaryo: StartList'ten 5K / 10K / 21K; üçü işaretlenir → tek alan, Ana Makine varsayılan, üç reader bir kez
    /// seçilir ve bütün mesafelere uygulanır; işaret kaldırılınca yeniden değerlendirme; yeniden açılışta kalıcılık. Onay kutusu tıklaması WPF
    /// yönlendirilmiş olayıyla üretilir (gerçek fare değil). Reader'a bağlanılmaz; envanter adresleri boş.
    /// </summary>
    public async Task<string> RunRevision50DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        await WaitFor(() => IsVisible, 10000);
        Pump();
        Ok(!string.Equals(Path.GetFullPath(Vm.Paths.RacesRoot).TrimEnd('\\'), DataPaths.DefaultRoot, StringComparison.OrdinalIgnoreCase),
            "Yarış kökü ayrı tanılama klasöründe.");

        await Vm.NewSetupRaceAsync("R50 Yaris", new DateTime(2027, 5, 9), "");
        var rt = Rt!;
        string list = Path.Combine(outDir, "r50-startlist.xlsx");
        WriteStartList(list, ["Bib", "Ad", "Soyad", "Cinsiyet", "Kategori", "Mesafe", "Chip"], n => (n % 3) switch { 0 => "5K", 1 => "10K", _ => "21K" });
        await LoadStartList(rt, list);
        foreach (var r in rt.Engine.Races) rt.SaveAwardRules(new Timing.App.Manual.AwardRules(r.Id, 0, 0, 0, 0, 0, 0));
        var main = rt.MainFinish!;
        Ok(rt.Engine.Races.Count == 3 && rt.Engine.Races.All(r => r.Layout == StartFinishLayout.Separate) && rt.Readers.Count == 0,
            "Yeni yarış: 3 mesafe, hepsi ayrı Start / Finish (önceki yarıştan seçim ya da cihaz gelmedi).");

        var w = ShowSetupWizard()!;
        await WaitFor(() => w.IsLoaded, 5000);
        Pump();
        w._skipQuestions = true;
        w.Go(SetupStep.Distances);
        Pump();
        Ok(w.DistanceHeaders().Contains(SetupWizardWindow.SharedColumnHeader), "Mesafeler tablosunda \"Start / Finish Aynı Yer\" sütunu var: " + string.Join(" | ", w.DistanceHeaders()));
        var boxes = SharedBoxes(w);
        Ok(boxes.Count == 3 && boxes.All(b => b.IsChecked != true && b.IsEnabled), $"Her mesafede bağımsız, işaretsiz onay kutusu ({boxes.Count}).");

        // ---- 1) Üç mesafe işaretlenir (WPF tıklama olayı)
        foreach (string name in new[] { "5K", "10K", "21K" }) ClickShared(w, name);
        Pump();
        Ok(rt.Engine.Races.All(r => r.Layout == StartFinishLayout.Shared) && SharedBoxes(w).All(b => b.IsChecked == true),
            "Onay kutuları işaretlendi: üç mesafe ortak Start / Finish olarak kaydedildi.");
        var row5 = w.DistanceGridRows().Single(r => r.Name == "5K");
        Ok(!row5.Ok && row5.Status.Contains("En Kısa Geçerli Derece", StringComparison.Ordinal) && row5.Course.StartsWith("Start (Finish ile aynı yer", StringComparison.Ordinal),
            $"Min Lap girilmeden durum kırmızı: \"{row5.Status}\"; parkur: \"{row5.Course}\".");
        foreach (var r in rt.Engine.Races.ToList()) rt.SaveRace(r with { MinLapSeconds = 600 });
        w.Go(SetupStep.Distances);
        Pump();
        Ok(w.DistanceGridRows().All(r => r.Ok && r.Shared), "En Kısa Geçerli Derece girildi: üç mesafe Tamam, işaretler korundu.");
        SaveWindowImage(w, Path.Combine(outDir, "r50-01-mesafeler.png"));

        // ---- 2) Reader adımı: tek ortak alan, Ana Makine varsayılan
        w.Go(SetupStep.Readers);
        Pump();
        var cards = FindAll<Border>(w).Where(b => b.Tag is string t && t.StartsWith("sharedsf:", StringComparison.Ordinal)).ToList();
        string races = FindAll<TextBlock>(w).FirstOrDefault(t => t.Tag is string s && s == "sharedraces:" + main.Id)?.Text ?? "";
        Ok(w.Step == SetupStep.Readers && cards.Count == 1 && (string)cards[0].Tag == "sharedsf:" + main.Id,
            $"Reader adımında TEK \"Ortak Start / Finish\" alanı ({cards.Count}); üç ayrı Start / Finish yapılandırması yok.");
        Ok(races.Contains("5K", StringComparison.Ordinal) && races.Contains("10K", StringComparison.Ordinal) && races.Contains("21K", StringComparison.Ordinal),
            "Alan kullanan mesafeleri gösteriyor: " + races);
        Ok(w.PointComputerText(main.Id) == EventRuntime.MainMachineName && w.PointReaderEnabled(main.Id) && !w.NextEnabled,
            $"Varsayılan bilgisayar Ana Makine; reader seçilmeden İleri kapalı ({w.GateText}).");

        // ---- 3) Üç reader bir kez seçilir → bütün mesafelere
        Ok(w.SetPointReaders(main.Id, "RD01", "RD02", "RD03"), "Ortak alanda Reader 01, 02, 03 işaretlendi.");
        Pump();
        var tree = rt.GetDeviceTree();
        bool allRaces = tree.Races.All(r => r.Points.Single(p => p.Point.Id == main.Id) is { Problems.Count: 0 } p && p.Computers.Single().Readers.Count == 3);
        Ok(rt.Readers.Count(r => r.Config.PointId == main.Id) == 3 && allRaces,
            $"3 reader kaydı ({rt.Readers.Count}) — üç mesafede de aynı cihazlar; mesafe başına kopya yok.");
        Ok(rt.GetReaderGroups().Count(g => g.Point?.Id == main.Id) == 1, "Reader Yönetimi: ortak nokta tek satır (aynı fiziksel cihaz tekrarlanmıyor).");
        SaveWindowImage(w, Path.Combine(outDir, "r50-02-ortak-alan.png"));

        // ---- 4) 5K işareti kaldırılır: yeniden değerlendirme, ortak cihazlar silinmez
        w.Go(SetupStep.Distances);
        Pump();
        ClickShared(w, "5K");
        Pump();
        var k5 = rt.Engine.Races.Single(r => r.Name == "5K");
        var groups = rt.GetSharedStartFinishGroups();
        Ok(k5.Layout == StartFinishLayout.Separate && groups.Count == 1 && groups[0].Races.Count == 2 && groups[0].FinishOnly.Any(r => r.Id == k5.Id)
           && rt.Readers.Count(r => r.Config.PointId == main.Id) == 3,
            "5K işareti kaldırıldı: 5K ayrı düzende, ortak alan 10K / 21K; cihazlar silinmedi (diğer mesafeler kullanıyor).");

        // ---- 5) Yeniden açılış
        string db = rt.Db.Path;
        w.Close();
        await Vm.CloseEventAsync();
        await Vm.OpenEventAsync(db);
        await WaitFor(() => Rt is { } x && x.Db.Path == db, 10000);
        Pump();
        var again = Rt!;
        Ok(again.Engine.Races.Count(r => r.Layout == StartFinishLayout.Shared) == 2 && again.Readers.Count(r => r.Config.PointId == main.Id) == 3
           && again.Engine.Races.Where(r => r.Layout == StartFinishLayout.Shared).All(r => again.Engine.GetCourseSlots(r.Id)[0].Role == PointKind.Start),
            "Yeniden açılışta ortak seçim ve atamalar korundu; ortak halılı mesafelerde Start yuvası var.");
        if (SetupWizard is { } sw) sw.Close();
        await Vm.CloseEventAsync();
        return report.ToString();
    }

    private static List<CheckBox> SharedBoxes(SetupWizardWindow w) =>
        [.. FindAll<CheckBox>(w).Where(c => c.Tag is "shared" && c.DataContext is SetupWizardWindow.RaceRow)];

    /// <summary>Onay kutusuna tıklama: IsChecked değişir ve Click olayı yönlendirilir (tablonun işleyicisi kaydeder).</summary>
    private void ClickShared(SetupWizardWindow w, string raceName)
    {
        var box = SharedBoxes(w).Single(c => ((SetupWizardWindow.RaceRow)c.DataContext).Name == raceName);
        box.IsChecked = box.IsChecked != true;
        box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, box));
        Pump();
    }
}
