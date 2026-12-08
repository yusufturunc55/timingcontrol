using System.IO;
using System.Text;
using Timing.App;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r46, --demo OLMADAN, ayrı --data-root zorunlu): sihirbazın Reader adımında nokta kartları — Bilgisayar açılır listesi (Ana Makine +
    /// envanter), seçilen bilgisayara göre süzülen çoklu reader listesi, özet ve durum. Senaryolar: tek bilgisayar + üç reader, Start ve Finish farklı
    /// bilgisayarda, uzak Finish (ana makine değil), ana makinede Finish, iki mesafede ortak Finish, başka noktada kullanılan reader seçilemez, bilgisayar
    /// değişince reader listesi değişir. Envanterdeki reader → bilgisayar bağları tanılama klasöründeki envanter dosyasına yazılır (sentetik).
    /// Reader'a bağlanılmaz.
    /// </summary>
    public async Task<string> RunRevision46DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        await WaitFor(() => IsVisible, 10000);
        Pump();
        Ok(!string.Equals(Path.GetFullPath(Vm.Paths.RacesRoot).TrimEnd('\\'), DataPaths.DefaultRoot, StringComparison.OrdinalIgnoreCase)
           && !string.Equals(Path.GetFullPath(Vm.Paths.Root).TrimEnd('\\'), DataPaths.DefaultAppRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase),
            $"Yarış kökü ve envanter ayrı tanılama klasöründe: {Vm.Paths.InventoryPath}.");

        // ---- 1) Envanter: iki reader'ın bilgisayar bağı tanımlı (RD10 → PC 05, RD11 → PC 04); diğerleri bağsız
        var inv = Vm.LoadLocalInventory();
        inv.Readers = [.. inv.Readers.Select(r => r.Key == "RD10" ? r with { Computer = "PC05" } : r.Key == "RD11" ? r with { Computer = "PC04" } : r)];
        inv.Save(Vm.Paths.InventoryPath);
        inv = Vm.LoadLocalInventory();
        Ok(!inv.LoadFailed && inv.Reader("RD10")!.Computer == "PC05" && inv.Readers.All(r => r.Ip.Length == 0),
            "Envanter: Reader 10 → PC 05, Reader 11 → PC 04 bağlı; diğer reader'ların bağı boş; IP'ler boş (sahte IP yok).");

        // ---- 2) Yarış: 10K ve 21K, ortak Start ve Finish, mesafeye özel TP
        await Vm.NewSetupRaceAsync("R46 Yaris", new DateTime(2027, 5, 9), "");
        var rt = Rt!;
        string list = Path.Combine(outDir, "r46-startlist.xlsx");
        WriteStartList(list, ["Bib", "Ad", "Soyad", "Cinsiyet", "Kategori", "Mesafe", "Chip"], n => n % 2 == 0 ? "10K" : "21K");
        await LoadStartList(rt, list);
        var k10 = rt.Engine.Races.Single(r => r.Name == "10K");
        var k21 = rt.Engine.Races.Single(r => r.Name == "21K");
        var main = rt.MainFinish!;
        var start = rt.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        rt.SaveCourse(k10.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "CP2", PointKind.Checkpoint, 5000),
            new CourseEditItem(main.Id, main.Name, PointKind.Finish, 10000)]);
        rt.SaveCourse(k21.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "KM5 21K", PointKind.Checkpoint, 5200),
            new CourseEditItem(main.Id, main.Name, PointKind.Finish, 21000)]);
        var cp2 = rt.Engine.Points.Single(p => p.Name == "CP2");
        var km5 = rt.Engine.Points.Single(p => p.Name == "KM5 21K");
        foreach (var r in rt.Engine.Races) rt.SaveAwardRules(new Timing.App.Manual.AwardRules(r.Id, 0, 0, 0, 0, 0, 0));
        Ok(rt.Readers.Count == 0 && rt.GetComputers().All(c => !c.Stored), "Yeni yarış boş cihaz atamasıyla başladı (Finish'e kendiliğinden ana makine bağlanmadı).");

        var w = ShowSetupWizard()!;
        await WaitFor(() => w.IsLoaded, 5000);
        Pump();
        w._skipQuestions = true;
        w.Go(SetupStep.Readers);
        Pump();
        var options = w.PointComputerOptions(cp2.Id);
        Ok(w.Step == SetupStep.Readers && !w.NextEnabled && options.Count == 22 && options[0] == "— seçilmedi —" && options[1] == EventRuntime.MainMachineName
           && options[2] == "PC 01" && options[^1] == "PC 20" && w.PointComputerText(cp2.Id) == "— seçilmedi —",
            $"Her nokta kartında Bilgisayar listesi: \"— seçilmedi —\", Ana Makine, PC 01–PC 20 ({options.Count} seçenek); başta seçim yok, İleri kapalı.");
        Ok(!w.PointReaderEnabled(cp2.Id) && w.PointReaderText(cp2.Id) == "önce bilgisayar seçin"
           && w.PageText().Contains("bilgisayar ve reader seçilmedi", StringComparison.Ordinal),
            "Bilgisayar seçilmeden reader listesi kapalı (\"önce bilgisayar seçin\"); durum: \"bilgisayar ve reader seçilmedi\".");
        Ok(!w.PageButtons().Contains("Bilgisayar Ekle / Seç…") && !w.PageButtons().Contains("Reader Seç…") && w.BottomButtons().SequenceEqual(["◀ Geri", "İleri ▶"]),
            "Ek düğmeler kaldırıldı (Bilgisayar Ekle / Seç, Reader Seç yok); altta yalnızca Geri / İleri.");
        SaveWindowImage(w, Path.Combine(outDir, "r46-01-bos.png"));

        // ---- 3) 10K CP2: PC 04 + Reader 03, 07, 12 — liste PC 04'e göre süzülür (Reader 11 başta, Reader 10 yok)
        w.SelectPointComputer(cp2.Id, "PC04");
        Pump();
        var cpReaders = w.PointReaderOptions(cp2.Id);
        Ok(w.PointComputerText(cp2.Id) == "PC 04" && w.PointReaderEnabled(cp2.Id) && cpReaders.Count == 19 && cpReaders[0].Key == "RD11"
           && cpReaders.All(x => x.Key != "RD10") && cpReaders.All(x => x.Enabled && !x.Checked),
            $"PC 04 seçildi: reader listesi süzüldü ({cpReaders.Count} reader; PC 04'e bağlı Reader 11 başta, PC 05'e bağlı Reader 10 listede yok).");
        Ok(w.SetPointReaders(cp2.Id, "RD03", "RD07", "RD12"), "CP2'de Reader 03, 07, 12 işaretlendi.");
        Pump();
        var cpDev = rt.GetDeviceTree().Races.Single(r => r.Race.Id == k10.Id).Points.Single(p => p.Point.Id == cp2.Id);
        Ok(cpDev.Computers.Count == 1 && cpDev.Computers[0].Computer.Name == "PC 04" && cpDev.Computers[0].Readers.Count == 3 && cpDev.Problems.Count == 0
           && w.PointReaderText(cp2.Id).StartsWith("Reader 03, Reader 07, Reader 12", StringComparison.Ordinal)
           && w.PointSummary(cp2.Id).Contains("PC 04: Reader 03 (IP yok)", StringComparison.Ordinal) && w.PointSummary(cp2.Id).Contains("● Tamam", StringComparison.Ordinal),
            $"CP2 özeti: {w.PointSummary(cp2.Id)}");

        // ---- 4) Start PC 02 + Reader 05; uzak Finish PC 11 + Reader 01, 02 (ana makine değil)
        w.SelectPointComputer(start.Id, "PC02");
        Pump();
        w.SetPointReaders(start.Id, "RD05");
        Pump();
        w.SelectPointComputer(main.Id, "PC11");
        Pump();
        w.SetPointReaders(main.Id, "RD01", "RD02");
        Pump();
        var tree = rt.GetDeviceTree();
        var fin = tree.Races.Single(r => r.Race.Id == k10.Id).Points.Single(p => p.Point.Id == main.Id);
        var st = tree.Races.Single(r => r.Race.Id == k10.Id).Points.Single(p => p.Point.Id == start.Id);
        Ok(st.Computers.Single().Computer.Name == "PC 02" && fin.Computers.Single().Computer.Name == "PC 11" && fin.Problems.Count == 0 && st.Problems.Count == 0
           && fin.Computers.Single().Computer.Role == ComputerRole.Field && rt.Readers.Where(r => r.Config.PointId == main.Id).All(r => r.Config.ComputerName == "PC 11"),
            "Start PC 02'de, Finish uzak bilgisayar PC 11'de (ana makine zorunlu değil); sorun yok.");
        var fin21 = tree.Races.Single(r => r.Race.Id == k21.Id).Points.Single(p => p.Point.Id == main.Id);
        Ok(fin21.Computers.Single().Readers.Count == 2 && fin21.OtherRaces.Contains("10K") && rt.Readers.Count(r => r.Config.PointId == main.Id) == 2,
            "Ortak Finish: 21K'da da aynı PC 11 + 2 reader görünüyor; tek kayıt.");
        SaveWindowImage(w, Path.Combine(outDir, "r46-02-uzak-finish.png"));

        // ---- 5) Finish ana makineye taşındı: PC 11 reader'ları noktadan kaldırılır, Ana Makine + Reader 01, 02
        w.SelectPointComputer(main.Id, DeviceInventory.MainOwnerKey);
        Pump();
        Ok(rt.Readers.All(r => r.Config.PointId != main.Id) && w.PointComputerText(main.Id).StartsWith(EventRuntime.MainMachineName, StringComparison.Ordinal),
            "Finish bilgisayarı Ana Makine yapıldı; PC 11'in Finish reader'ları noktadan kaldırıldı (ham okuması yoktu).");
        w.SetPointReaders(main.Id, "RD01", "RD02");
        Pump();
        fin = rt.GetDeviceTree().Races.Single(r => r.Race.Id == k10.Id).Points.Single(p => p.Point.Id == main.Id);
        Ok(fin.Problems.Count == 0 && fin.Computers.Single().Computer.Role == ComputerRole.Main
           && rt.Readers.Where(r => r.Config.PointId == main.Id).All(r => r.Config.ComputerName.Trim().Length == 0 || r.Config.ComputerName == fin.Computers.Single().Computer.Name),
            "Ana makinede Finish: Reader 01, 02 ana makine reader'ı olarak kaydedildi.");

        // ---- 6) 21K KM5: PC 05 — Reader 10 başta, Reader 11 yok, Reader 03 (CP2'de) seçilemez ve nerede kullanıldığı yazar
        w.SelectPointComputer(km5.Id, "PC05");
        Pump();
        var kmReaders = w.PointReaderOptions(km5.Id);
        var rd03 = kmReaders.Single(x => x.Key == "RD03");
        Ok(kmReaders[0].Key == "RD10" && kmReaders.All(x => x.Key != "RD11") && !rd03.Enabled && rd03.Text.Contains("PC 04 · CP2", StringComparison.Ordinal)
           && !w.SetPointReaders(km5.Id, "RD03"),
            $"Bilgisayar değişince liste değişti (PC 05: Reader 10 başta, Reader 11 yok); başka noktada kullanılan reader seçilemiyor: {rd03.Text}");
        w.SetPointReaders(km5.Id, "RD10");
        Pump();
        Ok(rt.Readers.Any(r => EventRuntime.InventoryKeyOf(r.Config) == "RD10" && r.Config.PointId == km5.Id && r.Config.ComputerName == "PC 05"),
            "KM5 21K: PC 05 + Reader 10 kaydedildi.");

        // ---- 7) KM5 bilgisayarı PC 06 yapıldı: Reader 10 (PC 05'e bağlı) kaldırıldı ve listede yok
        w.SelectPointComputer(km5.Id, "PC06");
        Pump();
        kmReaders = w.PointReaderOptions(km5.Id);
        Ok(rt.Readers.All(r => EventRuntime.InventoryKeyOf(r.Config) != "RD10") && kmReaders.All(x => x.Key != "RD10" && x.Key != "RD11")
           && w.PointComputerText(km5.Id) == "PC 06",
            "PC 06 seçilince Reader 10 noktadan kaldırıldı; PC 06 listesinde başka bilgisayara bağlı reader'lar yok.");
        w.SetPointReaders(km5.Id, "RD13");
        Pump();

        // ---- 8) Tümü tamam: İleri etkin, Online gösterilmiyor
        w.RefreshForDiagnostics();
        Pump();
        string page = w.PageText();
        Ok(rt.GetDeviceTree().AllProblems().Count == 0 && w.NextEnabled && rt.ConnectedCount == 0
           && !page.Contains("Online", StringComparison.OrdinalIgnoreCase) && page.Contains("ortak: 21K", StringComparison.Ordinal),
            "Tüm noktalar tamam, İleri etkin; hiçbir reader bağlı / Online gösterilmiyor; ortak noktalar \"ortak:\" ile belirtiliyor.");
        SaveWindowImage(w, Path.Combine(outDir, "r46-03-tamam.png"));

        // ---- 9) Reader Yönetimi aynı kayıtlar
        OpsWindows.ShowReaderManager(this);
        Pump();
        await Task.Delay(1500);
        Pump();
        if (OpsWindows.OpenWindows.OfType<ReaderManagerWindow>().FirstOrDefault() is { } rm)
        {
            var rows = rm.RowsForDiagnostics;
            Ok(rows.Count == rt.GetReaderGroups().Count && rows.Any(r => r.PcName.Contains("PC 04", StringComparison.Ordinal))
               && rows.Any(r => r.PcName.Contains("PC 06", StringComparison.Ordinal)),
                $"Reader Yönetimi aynı atamaları gösteriyor: {rows.Count} satır, {rt.Readers.Count} reader.");
            report.Append(rm.SelfCheck());
            rm.Close();
        }
        else
        {
            Ok(false, "Reader Yönetimi açılamadı.");
        }

        // ---- 10) Yeniden açılış
        int readers = rt.Readers.Count;
        string db = rt.Db.Path;
        w.Close();
        await Vm.CloseEventAsync();
        await Vm.OpenEventAsync(db);
        await WaitFor(() => Rt is { } x && x.Db.Path == db, 10000);
        Pump();
        Ok(Rt!.Readers.Count == readers && readers == 7 && Rt.GetDeviceTree().AllProblems().Count == 0, $"Yeniden açılışta atamalar korundu ({readers} reader).");
        if (SetupWizard is { } sw) sw.Close();
        await Vm.CloseEventAsync();
        return report.ToString();
    }
}
