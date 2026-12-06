using System.IO;
using System.Security.Cryptography;
using System.Text;
using Timing.Protocol;
using Timing.Storage;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r19): Veri menüsündeki "Çevrimdışı Klasör İçe Aktar" ve klasör aktarımı. Simülasyon yarışının parkur noktaları için
    /// örnek FSLS dosyaları (nokta adı satırda) ve parkurda olmayan bir nokta yazılır; aktarım sonrası nokta oluşturulmadığı, okumaların
    /// eklendiği, ikinci aktarımın mükerrer eklemediği ve dosyaların değişmediği denetlenir. Yalnızca --demo SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision19DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => Vm.Races.Any(c => c.IsRace), 15000);
        Ok(Title == "YBT", $"Program adı: \"{Title}\".");
        Ok(DataMenuItems().Any(m => m.Text.StartsWith("Çevrimdışı Klasör İçe Aktar", StringComparison.Ordinal) && m.Action is not null),
            "Veri menüsünde \"Çevrimdışı Klasör İçe Aktar — FSLS dosyaları\" var.");
        Ok(Vm.Paths.OfflineDir.EndsWith("Offline", StringComparison.Ordinal), $"Varsayılan çevrimdışı klasör: {Vm.Paths.OfflineDir}");

        // Örnek klasör: parkurdaki her noktanın adıyla bir dosya (ilk 20 sporcunun chip'i), parkurda olmayan "YOK-TP" ve FSLS olmayan dosya.
        string folder = Path.Combine(outDir, "Offline");
        Directory.CreateDirectory(folder);
        var race = rt.Engine.Races.First(r => r.DistanceM > 0 && rt.Engine.Athletes.Any(a => a.RaceId == r.Id && a.ChipId.Length > 0));
        var chips = rt.Engine.Athletes.Where(a => a.RaceId == race.Id && a.ChipId.Length > 0).Take(20).Select(a => a.ChipId).ToList();
        var gun = race.GunTime ?? DateTime.Today.AddHours(9);
        var points = rt.GetCourse(race.Id).Points.Select(e => e.Point).ToList();
        for (int i = 0; i < points.Count; i++)
        {
            var lines = chips.Select((c, k) => IpicoLineBuilder.BuildTagLine(1, c, 0, 1, gun.AddMinutes(i * 10 + 1).AddSeconds(k)) + ";" + points[i].Name).ToList();
            File.WriteAllLines(Path.Combine(folder, $"{i:00}-{DataPaths.SafeFileName(points[i].Name)}-FSLS.txt"), lines);
        }
        File.WriteAllLines(Path.Combine(folder, "YOK-TP-FSLS.txt"), [IpicoLineBuilder.BuildTagLine(1, chips[0], 0, 1, gun) + ";YOK-TP"]);
        File.WriteAllText(Path.Combine(folder, "okubeni.txt"), "FSLS değil");
        string Hash() => string.Join("|", Directory.GetFiles(folder).Order().Select(f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))));
        string before = Hash();
        int pointCount = rt.Engine.Points.Count;
        long raw = rt.Db.RawCount;

        var result = await OperationProgressWindow.RunAsync(this, "Çevrimdışı Klasör İçe Aktar", folder, (p, _) => rt.ImportFslsFolder(folder, p));
        Vm.SetStatus(FslsSummary(result, oneLine: true));
        string summary = FslsSummary(result, oneLine: false);
        File.WriteAllText(Path.Combine(outDir, "r19-ozet.txt"), summary, Encoding.UTF8);
        Pump();
        Ok(result.Files.Count(f => f.Problem is null) >= 1 && result.Added > 0 && rt.Db.RawCount >= raw + result.Added,
            $"Aktarıldı: {FslsSummary(result, oneLine: true)}");
        Ok(rt.Engine.Points.Count == pointCount && rt.Engine.Points.All(p => p.Name != "YOK-TP") && result.UnmatchedPoints.Any(u => u.StartsWith("YOK-TP", StringComparison.Ordinal)),
            "Parkurda olmayan \"YOK-TP\" oluşturulmadı, raporlandı.");
        Ok(result.Unsupported.SequenceEqual(["okubeni.txt"]), "FSLS olmayan dosya okunmadı, raporlandı.");
        var again = rt.ImportFslsFolder(folder);
        Ok(again.Added == 0 && again.Duplicates == result.Added + result.Duplicates, $"Aynı klasör ikinci kez: {again.Added} eklendi, {again.Duplicates} mükerrer atlandı.");
        Ok(Hash() == before, "Özgün dosyalar değişmedi.");
        SaveWindowImage(this, Path.Combine(outDir, "r19-01-ana-ekran.png"));
        return report.ToString();
    }
}
