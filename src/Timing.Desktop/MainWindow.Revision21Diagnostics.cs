using System.IO;
using System.Text;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r21, --demo OLMADAN, ayrı --data-root zorunlu): Revizyon 21 yarış klasörü mimarisi gerçek ana pencereyle. Yeni yarış
    /// &lt;data-root&gt;\YBT\&lt;ad&gt; klasörüyle oluşur (yarış arşivinde başka dosya yok); ReaderData alt klasörüne kopyalanan USB dosyası elle
    /// yenilemeden işlenir ve ana tablo (Gun / Mat / Geçiş Süreleri, sıralama) güncellenir; Yarış Aç listesi fiziksel klasörlerden gelir
    /// (dışarı taşınan kaybolur, geri gelen görünür); açık yarışın ReaderData klasörü kaybolursa yeniden oluşturulmaz, uyarılır, onarılır.
    /// Tüm veriler sentetiktir.
    /// </summary>
    public async Task<string> RunRevision21DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        SuppressReaderDataPrompts = true;
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        var gun = new DateTime(2026, 11, 1, 9, 0, 0);
        string L(string chip, DateTime t, string point) => IpicoLineBuilder.BuildTagLine(1, chip, 0, 1, t) + ";" + point;
        string racesRoot = Vm.Paths.RacesRoot;

        // ---- 1) Yeni yarış: kendi klasörü, standart yapı, arşivde sistem dosyası yok
        await Vm.NewEventAsync("R21 Deneme Koşusu", DataClass.Real, 0);
        await WaitFor(() => Rt is not null, 15000);
        var rt = Rt!;
        string folder = rt.RaceFolderPath ?? "";
        await WaitFor(() => RaceFolder.MissingParts(folder).Count == 0, 10000);
        Ok(string.Equals(Path.GetDirectoryName(folder), racesRoot, StringComparison.OrdinalIgnoreCase) && RaceFolder.MissingParts(folder).Count == 0,
            $"Yeni yarış klasörü oluştu: {folder} (Export, Import, ReaderData, Backup, metin dosyaları, YBT.db). Eksik: {string.Join(", ", RaceFolder.MissingParts(folder).DefaultIfEmpty("yok"))}");
        Ok(Directory.GetFiles(racesRoot).Length == 0 && Directory.GetDirectories(racesRoot).All(RaceFolder.IsRaceFolder),
            $"Yarış arşivinde yalnızca yarış klasörleri var ({string.Join(", ", Directory.GetFileSystemEntries(racesRoot).Select(Path.GetFileName))}).");
        Ok(rt.Db.EventId.Length >= 32, "Yarışın benzersiz kimliği: " + rt.Db.EventId);

        // ---- 2) Mesafe / parkur / sporcular; USB dosyası ReaderData alt klasörüne kopyalanır → elle yenileme yok
        var finishPoint = rt.MainFinish!;
        var k10 = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        rt.SaveCourse(k10.Id, [new(0, "Start", PointKind.Start, 0), new(0, "5K", PointKind.Checkpoint, 5000), new(finishPoint.Id, finishPoint.Name, PointKind.Finish, 10000)]);
        string[] chips = ["058000000b01", "058000000b02", "058000000b03"];
        for (int i = 0; i < chips.Length; i++) rt.SaveAthlete(new Athlete(0, (i + 1).ToString(), chips[i], "Sporcu" + (i + 1), "Deneme", k10.Id, "TUR", "", i % 2 == 0 ? "K" : "E", "30-34", null));
        rt.SetGun(k10.Id, gun, "tanılama");
        string usb = Path.Combine(folder, RaceFolder.ReaderDataDir, "USB-1");
        Directory.CreateDirectory(usb);
        var lines = new List<string>();
        for (int i = 0; i < chips.Length; i++)
        {
            lines.Add(L(chips[i], gun.AddSeconds(10 + i), "Start"));
            if (i != 2) lines.Add(L(chips[i], gun.AddMinutes(22 + i), "5K"));          // #3 TP'den geçmedi → --:--:--
            lines.Add(L(chips[i], gun.AddMinutes(45 + i * 2), "Finish"));
        }
        lines.Add("ab0100020304ff");                                                         // geçiş sayılmayan paket
        File.WriteAllLines(Path.Combine(usb, "karisik-reader.txt"), lines);
        await WaitFor(() => Vm.Rows.Count(r => r.R.GunTime is not null) == 3, 30000);
        Pump();
        var rows = Vm.Rows.OrderBy(r => r.Bib).ToList();
        Ok(rows.Count == 3 && rows.All(r => r.R.GunTime is not null && r.R.MatTime is not null),
            $"USB dosyası kendiliğinden işlendi, ana tablo güncellendi: Gun {string.Join(" / ", rows.Select(r => r.GunTime))} ({rt.ReaderDataStatus}).");
        Ok(rows.Count == 3 && rows[0].R.GunTime == TimeSpan.FromMinutes(45) && rows[0].R.MatTime == TimeSpan.FromMinutes(45) - TimeSpan.FromSeconds(10),
            "Gun Time = Finish − resmi start; Mat Time = Finish − start halısı.");
        Ok(rows.Count == 3 && !rows[0].PassesText.Contains("--:--:--") && rows[2].PassesText.Contains("--:--:--"),
            $"Geçiş Süreleri tek hücrede; geçilmeyen TP --:--:-- (#1: {rows.FirstOrDefault()?.PassesText} | #3: {rows.LastOrDefault()?.PassesText}).");
        Ok(rows.Any(r => r.R.OverallRank == 1) && rows.Any(r => r.R.CategoryRank == 1), "Genel ve kategori sıralaması hesaplandı.");
        Ok(rt.Db.RawCount == 8, $"Ham okuma sayısı {rt.Db.RawCount} (8 geçiş; 'ab' paketi geçiş sayılmadı).");
        SaveWindowImage(this, Path.Combine(outDir, "r21-01-usb-readerdata-islendi.png"));

        // Aynı dosyanın başka adla yeniden kopyalanması: mükerrer yok.
        File.Copy(Path.Combine(usb, "karisik-reader.txt"), Path.Combine(folder, RaceFolder.ReaderDataDir, "kopya.txt"));
        await Task.Delay(6000);
        await rt.WaitReaderDataIdleAsync(TimeSpan.FromSeconds(15));
        Ok(rt.Db.RawCount == 8, $"Yeniden adlandırılmış kopya mükerrer oluşturmadı ({rt.Db.RawCount} ham kayıt).");

        // ---- 3) Yarış Aç listesi fiziksel klasörlerden
        string otherDb = Vm.Paths.NewRaceFolderDb("R21 Taşınacak Test", DataClass.Real);
        await using (EventRuntime.CreateNew(otherDb, "R21 Taşınacak Test", DataClass.Real, Vm.Log, Vm.Options))
        {
        }
        string other = Path.GetDirectoryName(otherDb)!;
        bool Listed() => OpenChoices().Any(c => c.EventPath is { } p && p.StartsWith(other + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        bool listed1 = Listed();
        string outside = Path.Combine(Path.GetDirectoryName(racesRoot)!, "arsiv-disi", Path.GetFileName(other));
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        Directory.Move(other, outside);
        bool listed2 = Listed();
        Directory.Move(outside, other);
        bool listed3 = Listed();
        Ok(listed1 && !listed2 && listed3, $"Yarış Aç: arşiv dışına taşınan klasör listeden kalktı, geri getirilince yeniden göründü (hayalet yarış yok). [{listed1}/{listed2}/{listed3}] {other} | {string.Join(" ; ", OpenChoices().Select(c => c.EventPath))}");

        // ---- 4) Açık yarışın ReaderData klasörü kayboldu → uyarı, yeniden oluşturulmaz, onarım
        string readerData = Path.Combine(folder, RaceFolder.ReaderDataDir);
        string aside = Path.Combine(Path.GetDirectoryName(racesRoot)!, "kenara-alinan-ReaderData");
        Directory.Move(readerData, aside);
        await WaitFor(() => rt.FolderProblem is not null, 10000);
        await Task.Delay(2500);
        Ok(rt.FolderProblem is not null && !Directory.Exists(readerData) && rt.FolderTempPath is { } tmp && !tmp.StartsWith(racesRoot, StringComparison.OrdinalIgnoreCase),
            $"ReaderData kaybolunca uyarıldı, klasör kendiliğinden oluşturulmadı; geçici kayıt yeri arşiv dışında: {rt.FolderTempPath}");
        Pump();
        SaveWindowImage(this, Path.Combine(outDir, "r21-02-klasor-sorunu.png"));
        rt.RepairRaceFolder();
        Ok(rt.FolderProblem is null && Directory.Exists(readerData), "Kullanıcı onayıyla onarıldı (ReaderData yeniden kuruldu; kenara alınan dosyalar silinmedi).");
        Ok(Directory.GetFiles(aside, "*", SearchOption.AllDirectories).Length == 2, "Kenara alınan ham dosyalar (USB dosyası ve kopyası) yerinde duruyor.");

        await Vm.CloseEventAsync();
        Ok(Directory.GetFiles(racesRoot).Length == 0, "Kapanıştan sonra yarış arşivinde yarış klasörü dışında dosya yok.");
        SuppressReaderDataPrompts = false;
        return report.ToString();
    }
}
