using System.IO;
using System.Text;
using Timing.App;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r44, --demo OLMADAN, ayrı --data-root zorunlu): kurulum sihirbazının "Bilgisayarlar ve Reader'lar" adımı gerçek pencereyle.
    /// Senaryolar: önceki yarışın cihazları yeni yarışa gelmez; mesafe kutuları yalnızca parkurlardan; eksik atamada İleri kapalı ve sorun kutuda;
    /// aynı noktada 3 reader; farklı Start ve Finish noktaları (aynı yerel IP farklı bilgisayarda); ortak TP cihazı (yeni kayıt yok);
    /// aynı bilgisayarda aynı IP:port reddi; Reader Yönetimi aynı kayıtları gösterir. Tüm veriler sentetiktir; reader'a bağlanılmaz.
    /// </summary>
    public async Task<string> RunRevision44DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        await WaitFor(() => IsVisible, 10000);
        Pump();
        string root = Vm.Paths.RacesRoot;
        Ok(!string.Equals(Path.GetFullPath(root).TrimEnd('\\'), DataPaths.DefaultRoot, StringComparison.OrdinalIgnoreCase), $"Yarış kökü ayrı tanılama klasörü: {root}.");

        // ---- 1) Önceki yarış: bilgisayar + reader; yeni yarışa gelmemeli
        await Vm.NewSetupRaceAsync("R44 Onceki", new DateTime(2027, 3, 1), "");
        var a = Rt!;
        var oldRace = a.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 0));
        var oldPc = a.AddComputerAtPoint("ESKI-PC", "192.0.2.90", ComputerRole.Main, a.MainFinish!.Id);
        a.AddReaderAt(oldPc.Id, a.MainFinish!.Id, "Eski Finish R01", "192.0.2.190", 10000);
        _ = oldRace;
        await Vm.NewSetupRaceAsync("R44 Yaris", new DateTime(2027, 4, 25), "");
        var rt = Rt!;
        Ok(!ReferenceEquals(a, rt) && rt.Readers.Count == 0 && rt.GetComputers().Count == 0 && rt.GetDeviceTree().Races.Count == 0,
            $"Yeni yarışta önceki yarışın cihazı yok: reader {rt.Readers.Count}, bilgisayar {rt.GetComputers().Count}.");

        // ---- 2) StartList → 10K / 21K; parkurlar: farklı Start ve Finish, iki ayrı TP
        string list = Path.Combine(outDir, "r44-startlist.xlsx");
        WriteStartList(list, ["Bib", "Ad", "Soyad", "Cinsiyet", "Kategori", "Mesafe", "Chip"], n => n % 2 == 0 ? "10K" : "21K");
        await LoadStartList(rt, list);
        var k10 = rt.Engine.Races.Single(r => r.Name == "10K");
        var k21 = rt.Engine.Races.Single(r => r.Name == "21K");
        var main = rt.MainFinish!;
        rt.SaveCourse(k10.Id, [new CourseEditItem(0, "Start A", PointKind.Start, 0), new CourseEditItem(0, "KM5", PointKind.Checkpoint, 5000),
            new CourseEditItem(main.Id, main.Name, PointKind.Finish, 10000)]);
        var finishB = rt.SavePoint(new TimingPoint(0, "Finish B", PointKind.Finish, 99, 0));
        rt.SaveCourse(k21.Id, [new CourseEditItem(0, "Start B", PointKind.Start, 0), new CourseEditItem(0, "KM5 21K", PointKind.Checkpoint, 5200),
            new CourseEditItem(finishB.Id, finishB.Name, PointKind.Finish, 21000)]);
        var startA = rt.Engine.Points.Single(p => p.Name == "Start A");
        var startB = rt.Engine.Points.Single(p => p.Name == "Start B");
        var km5 = rt.Engine.Points.Single(p => p.Name == "KM5");
        var km5b = rt.Engine.Points.Single(p => p.Name == "KM5 21K");
        foreach (var r in rt.Engine.Races) rt.SaveAwardRules(new Timing.App.Manual.AwardRules(r.Id, 0, 0, 0, 0, 0, 0));

        var w = ShowSetupWizard()!;
        await WaitFor(() => w.IsLoaded, 5000);
        Pump();
        w._skipQuestions = true;
        w.Go(SetupStep.Readers);
        Pump();
        var boxes = w.RaceBoxes();
        string page = w.PageText();
        Ok(w.Step == SetupStep.Readers && boxes.Count == 2 && boxes.All(b => b.Expanded)
           && boxes.Select(b => b.Tag).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(new[] { "race:" + k10.Id, "race:" + k21.Id }.OrderBy(x => x, StringComparer.Ordinal)),
            $"Reader adımı: her mesafe ayrı açılır kutu (2), yalnızca parkurlardan (adım {w.Step}).");
        Ok(w.PointComboCount() == 6 && page.Contains("Start · Start A", StringComparison.Ordinal)
           && page.Contains("Start · Start B", StringComparison.Ordinal) && page.Contains("Finish B", StringComparison.Ordinal),
            "Her kutuda yalnızca o mesafenin Start / TP / Finish noktaları; her noktanın kartında Bilgisayar listesi (6).");
        Ok(!w.NextEnabled && page.Contains("bilgisayar ve reader seçilmedi", StringComparison.Ordinal) && w.GateText.Length > 0,
            $"Eksik atamada İleri kapalı; sorun ilgili kutuda: {w.GateText}");
        SaveWindowImage(w, Path.Combine(outDir, "r44-01-bos.png"));

        // ---- 3) Ana Finish: ana makine + 3 reader; Start A: saha bilgisayarı + 3 reader
        var mainPc = rt.AddComputerAtPoint("ANA-PC", "192.0.2.1", ComputerRole.Main, main.Id);
        for (int i = 0; i < 3; i++) rt.AddReaderAt(mainPc.Id, main.Id, rt.SuggestReaderName(main.Id), "192.168.1.10" + i, 10000);
        var startPc = rt.AddComputerAtPoint("START-A-PC", "AnyDesk 111 222 333", ComputerRole.Field, startA.Id);
        for (int i = 0; i < 3; i++) rt.AddReaderAt(startPc.Id, startA.Id, rt.SuggestReaderName(startA.Id), "192.168.1.100", 10000 + i);
        Ok(rt.Readers.Count(r => r.Config.PointId == startA.Id && r.Config.ComputerName == "START-A-PC") == 3
           && rt.Readers.Where(r => r.Config.PointId == startA.Id).Select(r => r.Config.Name).Distinct().Count() == 3,
            "Aynı noktada aynı bilgisayara 3 reader (adlar benzersiz, nokta / bilgisayar kutudan).");
        string? dupError = null;
        try { rt.AddReaderAt(startPc.Id, startA.Id, "Kopya", "192.168.1.100", 10000); }
        catch (ArgumentException ex) { dupError = ex.Message; }
        Ok(dupError is not null && rt.Readers.Count == 6, "Aynı bilgisayarda aynı IP:port ikinci kez eklenemedi: " + dupError);

        // ---- 4) KM5: 10K'da cihaz; 21K "Ortak Cihaz Kullan" (yeni kayıt yok, metre bağımsız)
        var kmPc = rt.AddComputerAtPoint("KM5-PC", "192.0.2.5", ComputerRole.Field, km5.Id);
        rt.AddReaderAt(kmPc.Id, km5.Id, "KM5 R01", "192.168.1.100", 10000);   // aynı yerel IP, başka saha bilgisayarı
        w.RefreshForDiagnostics();
        Pump();
        Ok(w.PageButtons().Contains("Başka mesafenin cihazlarını kullan…"), "21K boş KM5 noktasında \"Başka mesafenin cihazlarını kullan\" seçeneği.");
        int readersBefore = rt.Readers.Count, pcsBefore = rt.GetComputers().Count;
        rt.UseSharedDevices(k21.Id, km5b.Id, km5.Id);
        Ok(rt.Readers.Count == readersBefore && rt.GetComputers().Count == pcsBefore
           && rt.GetCourse(k21.Id).Points.Any(e => e.Point.Id == km5.Id && e.DistanceM == 5200)
           && rt.GetCourse(k10.Id).Points.Any(e => e.Point.Id == km5.Id && e.DistanceM == 5000),
            "21K KM5 artık 10K'nın cihazlarını kullanıyor: yeni reader / bilgisayar kaydı yok; 21K 5.200 m, 10K 5.000 m.");

        // ---- 5) Start B ve Finish B: kendi cihazları (Finish B'de ana Finish ile aynı yerel IP, farklı bilgisayar)
        var startBPc = rt.AddComputerAtPoint("START-B-PC", "192.0.2.6", ComputerRole.Field, startB.Id);
        rt.AddReaderAt(startBPc.Id, startB.Id, "Start B R01", "192.168.1.100", 10000);
        var finBPc = rt.AddComputerAtPoint("FINISHB-PC", "192.0.2.7", ComputerRole.Field, finishB.Id);
        rt.AddReaderAt(finBPc.Id, finishB.Id, "Finish B R01", "192.168.1.100", 10000);
        w.RefreshForDiagnostics();
        Pump();
        page = w.PageText();
        var tree = rt.GetDeviceTree();
        Ok(tree.AllProblems().Count == 0 && w.NextEnabled && w.GateText.Length == 0 && rt.GetSetupSummary().Of(SetupStep.Readers).Status == SetupStatus.Done,
            "Tüm noktalara bilgisayar ve reader atandı: sorun yok, İleri etkin. " + string.Join("; ", tree.AllProblems()));
        Ok(page.Contains("ortak: 21K", StringComparison.Ordinal) && page.Contains("ortak: 10K", StringComparison.Ordinal)
           && page.Contains("START-A-PC", StringComparison.Ordinal) && page.Contains("AnyDesk 111 222 333", StringComparison.Ordinal),
            "Ortak KM5 iki kutuda \"ortak\" etiketiyle; bağlantı kimliği (AnyDesk) bilgisayar satırında.");
        Ok(page.Contains("START-A-PC [AnyDesk 111 222 333]: ", StringComparison.Ordinal) && page.Contains("(192.168.1.100:10000)", StringComparison.Ordinal)
           && !page.Contains("Online", StringComparison.OrdinalIgnoreCase) && rt.ConnectedCount == 0,
            "Nokta özetinde bilgisayar, bağlantı kimliği ve reader adresleri; Online / bağlı yazmıyor, hiçbir reader bağlanmadı.");
        Ok(w.PageButtons().Contains("Bağlantıları Test Et") && w.BottomButtons().SequenceEqual(["◀ Geri", "İleri ▶"]),
            "\"Bağlantıları Test Et\" duruyor; altta yalnızca Geri / İleri: " + string.Join(" | ", w.BottomButtons()));
        SaveWindowImage(w, Path.Combine(outDir, "r44-02-atanmis.png"));

        // ---- 6) Reader Yönetimi aynı kayıtları gösterir (ikinci cihaz sistemi yok)
        OpsWindows.ShowReaderManager(this);
        Pump();
        await Task.Delay(1500);
        Pump();
        if (OpsWindows.OpenWindows.OfType<ReaderManagerWindow>().FirstOrDefault() is { } rm)
        {
            var groups = rt.GetReaderGroups();
            var rows = rm.RowsForDiagnostics;
            Ok(rows.Count == groups.Count && rt.Readers.All(r => groups.Count(g => g.Members.Contains(r)) == 1)
               && rows.Any(r => r.PcName.Contains("START-A-PC", StringComparison.Ordinal)) && rows.Any(r => r.PcName.Contains("FINISHB-PC", StringComparison.Ordinal)),
                $"Reader Yönetimi sihirbaz atamalarını gösteriyor: {rows.Count} satır, {rt.Readers.Count} reader kaydı.");
            Ok(rows.Where(r => r.Point == "Start A").All(r => r.Race == "10K") && rows.Single(r => r.Point == "KM5").Race.Split(", ").OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(["10K", "21K"])
               && rows.Single(r => r.Point == "Finish B").Race == "21K",
                "Reader Yönetimi \"Atanan yarış\": noktanın kullanıldığı mesafeler (Start A → 10K, ortak KM5 → 10K, 21K, Finish B → 21K).");
            report.Append(rm.SelfCheck());
            SaveWindowImage(rm, Path.Combine(outDir, "r44-03-reader-yonetimi.png"));
            rm.Close();
        }
        else
        {
            Ok(false, "Reader Yönetimi açılamadı.");
        }

        // ---- 7) Yeniden açılış: atamalar korunur; önceki yarış kendi cihazlarını korur
        string db = rt.Db.Path, dbA = a.Db.Path;
        w.Close();
        await Vm.OpenEventAsync(dbA);
        Pump();
        Ok(Rt!.Readers.Select(r => r.Config.Name).SequenceEqual(["Eski Finish R01"]) && Rt.GetComputers().All(c => c.Name == "ESKI-PC"),
            "Önceki yarış yalnızca kendi cihazlarıyla açıldı.");
        await Vm.OpenEventAsync(db);
        await WaitFor(() => Rt is { } x && x.Db.Path == db, 10000);
        Pump();
        var again = Rt!.GetDeviceTree();
        Ok(again.AllProblems().Count == 0 && Rt.Readers.Count == readersBefore + 2 && Rt.GetComputers().Count == 5,
            $"Yeniden açılışta atamalar korundu: reader {Rt.Readers.Count}, bilgisayar {Rt.GetComputers().Count}.");
        if (SetupWizard is { } sw) sw.Close();
        await Vm.CloseEventAsync();
        return report.ToString();
    }
}
