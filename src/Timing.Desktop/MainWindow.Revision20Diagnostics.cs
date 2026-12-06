using System.IO;
using System.Security.Cryptography;
using System.Text;
using Timing.App;
using Timing.Protocol;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r20, --demo OLMADAN, ayrı --data-root zorunlu): Yarış Aç ile eski program yarış klasörünün tek işlemle açılması.
    /// &lt;data-root&gt;\yarislar altına örnek eski yarış klasörü yazılır; listede "[Eski program]" görünmesi, ilk açılışta aktarım, ana ekranın
    /// dolması, sonraki açılışta YBT dosyasının kullanılması, sonradan eklenen dosyanın algılanması ve eski dosyaların değişmemesi denetlenir.
    /// <paramref name="realFolder"/> verilirse o eski yarış klasörü de (yalnızca okunarak) açılır ve ekran görüntüsü alınır.
    /// </summary>
    public async Task<string> RunRevision20DiagnosticsAsync(string outDir, string? realFolder)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        var gun = new DateTime(2026, 11, 1, 9, 0, 0);
        string L(string chip, DateTime t, string point) => IpicoLineBuilder.BuildTagLine(1, chip, 0, 1, t) + ";" + point;

        // ---- örnek eski yarış klasörü (C:\YBT\Yarislar yerine <data-root>\yarislar)
        string folder = Path.Combine(Vm.Paths.RacesRoot, "Ornek Eski Yaris");
        Directory.CreateDirectory(Path.Combine(folder, "ReaderData", "Archief"));
        Directory.CreateDirectory(Path.Combine(folder, "Export"));
        File.WriteAllLines(Path.Combine(folder, "EventData.txt"),
            ["'Distance;Status;Mintime,Maxtime,Lapdistance;StartMats;NoLaps;LapTimeType;StartTimeInTicks;CheckPoints",
             $"10K;1;0,0,0;True;2;Cumulative;{gun.Ticks};Start#5K^5000#Finish^10000",
             $"5K;1;0,0,0;True;1;Cumulative;{gun.AddMinutes(30).Ticks};Start#Finish^5000"]);
        var lines = new List<string> { "'Firstname;Middlename;Lastname;Bibnumber;Lapcorrection;Affiliation;Category;Distance;Email;Phone;ExtraInfo;State" };
        var tags = new List<string> { "Num,Tag" };
        var start = new List<string>();
        var k5 = new List<string>();
        var finish = new List<string>();
        for (int i = 1; i <= 40; i++)
        {
            string chip = $"0580000{i:00000}";
            bool ten = i <= 25;
            lines.Add($"Sporcu{i};;Örnek;{i};0;TUR;{(i % 2 == 0 ? "FEMALE" : "MALE")}18-34;{(ten ? "10K" : "5K")};;;Gender#{(i % 2 == 0 ? "Female" : "Male")};{(i == 7 ? "DNF" : i == 8 ? "DNS" : "Normal")}");
            tags.Add($"{i},{chip}");
            if (i == 8) continue;
            var g = ten ? gun : gun.AddMinutes(30);
            start.Add(L(chip, g.AddSeconds(5 + i), "Start"));
            if (ten) k5.Add(L(chip, g.AddMinutes(20).AddSeconds(i * 7), "5K"));
            if (i != 7) finish.Add(L(chip, g.AddMinutes(ten ? 42 : 21).AddSeconds(i * 11), "Finish"));
        }
        File.WriteAllLines(Path.Combine(folder, "Contestants.txt"), lines);
        File.WriteAllLines(Path.Combine(folder, "TagMap.txt"), tags);
        File.WriteAllLines(Path.Combine(folder, "ReaderData", "Start-FSLS.txt"), start);
        File.WriteAllLines(Path.Combine(folder, "ReaderData", "5K-FSLS.txt"), k5);
        File.WriteAllLines(Path.Combine(folder, "ReaderData", "Archief", "Finish-FSLS.txt"), finish);
        File.WriteAllLines(Path.Combine(folder, "Export", "eski-sonuc.txt"), [L("058000000001", gun, "Finish")]);
        foreach (string f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(-10));   // kopyalama tamamlanmış (gerçek eski klasör)
        var originals = Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order().ToList();
        // Revizyon 21 (yerinde dönüştürme): kök metin dosyaları YBT tarafından veritabanından yeniden yazılır; özgünleri Import\Eski program
        // klasöründe birebir saklanır. Ham veri (ReaderData) ve diğer dosyalar yerinde, değişmeden kalır.
        string Original(string f) => Path.GetDirectoryName(f) == folder && Path.GetExtension(f).Equals(".txt", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(folder, "Import", "Eski program", Path.GetFileName(f)) : f;
        string Hash() => string.Join("|", originals
            .Select(f => Path.GetRelativePath(folder, f) + ":" + (File.Exists(Original(f)) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Original(f)))) : "YOK")));
        string before = string.Join("|", originals.Select(f => Path.GetRelativePath(folder, f) + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))));

        // ---- 1) Yarış Aç listesi
        var choices = OpenChoices();
        Ok(choices.Any(c => c.LegacyFolder is { } f && string.Equals(Path.GetFullPath(f), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase) && c.Text.StartsWith("[Eski program]", StringComparison.Ordinal)),
            $"Yarış Aç listesinde eski program yarışı görünüyor ({choices.Count} seçenek); biçim seçimi sorulmuyor.");

        // ---- 2) Tek işlemle açılış
        var r = await OpenLegacyFolderAsync(folder, showSummary: false);
        await WaitFor(() => Vm.Races.Any(c => c.IsRace), 15000);
        Pump();
        File.WriteAllText(Path.Combine(outDir, "r20-ozet.txt"), r is null ? "(özet yok)" : LegacySummary(r), Encoding.UTF8);
        var rt = Rt;
        Ok(r is not null && rt is not null && string.Equals(rt.RaceFolderPath, Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(folder, "YBT.db")),
            $"İlk açılışta klasör YERİNDE YBT yarış klasörüne dönüştürüldü ve açıldı: {(r is null ? "-" : $"{r.Races} mesafe, {r.Athletes} sporcu, {r.Chips} chip, {r.Passes?.Added} geçiş")}.");
        Ok(r is not null && r.Missing.All(m => m is "EventSettings.txt" or "QuickExport.csv") && r.Skipped.Any(s => s.StartsWith("Export", StringComparison.Ordinal)) && r.Passes?.Reads == start.Count + k5.Count + finish.Count,
            $"Dosyalar kendiliğinden tanındı (ReaderData alt klasörü dahil, Export işlenmedi): {r?.Passes?.Reads} okuma.");
        var rows = rt?.Engine.Athletes.Select(a => rt.Engine.GetResult(a.Id)!).ToList() ?? [];
        Ok(rows.Count(x => x.GunTime is not null) == 38 && rows.Count(x => x.MatTime is not null) == 38 && rows.Count(x => x.FirstLap is not null) == 39,
            $"Gun / Mat / F.Lap hesaplandı: Gun {rows.Count(x => x.GunTime is not null)}, Mat {rows.Count(x => x.MatTime is not null)}, F.Lap {rows.Count(x => x.FirstLap is not null)} (10K Start → 5K: 24 — DNF #7 dahil; 5K Start → Finish: 15); DNF #7 ve DNS #8 sonuçsuz (sahte sonuç yok).");
        Ok(Vm.Races.Where(c => c.IsRace).Select(c => c.Name).OrderBy(n => n).SequenceEqual(["10K", "5K"]) && rows.Any(x => x.OverallRank == 1) && rows.Any(x => x.CategoryRank == 1),
            "Mesafe kartları, genel ve kategori sıralaması ana ekranda.");
        SaveWindowImage(this, Path.Combine(outDir, "r20-01-eski-yaris-acildi.png"));

        // ---- 3) Sonraki açılış YBT dosyasını kullanır; liste artık eski klasörü ayrıca göstermez
        int events = Vm.Paths.ListEvents().Count;
        long rawBefore = Rt?.Db.RawCount ?? -1;
        choices = OpenChoices();
        var own = choices.FirstOrDefault(c => c.EventPath is { } p && string.Equals(Path.GetDirectoryName(Path.GetFullPath(p)), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase));
        Ok(choices.All(c => c.LegacyFolder is null) && own is not null, "Dönüştürülen klasör listede YBT yarışı olarak görünüyor (yeniden aktarılmaz).");
        if (own is not null) await OpenChoiceAsync(own);
        await WaitFor(() => Rt is not null, 15000);
        await Task.Delay(3000);
        if (Rt is { } rt2) await rt2.WaitReaderDataIdleAsync(TimeSpan.FromSeconds(15));
        Ok(Vm.Paths.ListEvents().Count == events && Rt?.Db.RawCount == rawBefore,
            $"Yeniden açılışta aynı YBT.db açıldı, yeni yarış oluşmadı, ReaderData yeniden eklenmedi ({Rt?.Db.RawCount} ham kayıt).");
        Ok(Hash() == before, "Eski program dosyaları değişmedi (özgün kopyaları Import\\Eski program klasöründe).");

        // ---- 4) Sonradan eklenen dosya: izleme kendiliğinden işler (elle yenileme yok)
        string extra = Path.Combine(folder, "ReaderData", "Finish-ek.txt");
        File.WriteAllLines(extra, [L("058000000007", gun.AddMinutes(48), "Finish"), finish[0]]);
        long rawNow = Rt?.Db.RawCount ?? 0;
        await WaitFor(() => Rt?.Db.RawCount == rawNow + 1, 30000);
        Ok(Rt?.Db.RawCount == rawNow + 1, $"ReaderData'ya eklenen dosya kendiliğinden algılandı: 1 yeni geçiş, mükerrer satır eklenmedi ({Rt?.ReaderDataStatus}).");

        // ---- 5) Gerçek eski yarış klasörü (verildiyse; yalnızca okunur)
        if (realFolder is not null && Directory.Exists(realFolder))
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var real = await OpenLegacyFolderAsync(realFolder, showSummary: false);
            await WaitFor(() => Vm.Races.Count(c => c.IsRace) >= 2, 30000);
            Pump();
            if (real is not null) File.WriteAllText(Path.Combine(outDir, "r20-gercek-ozet.txt"), LegacySummary(real), Encoding.UTF8);
            Ok(real is not null && real.Athletes > 0 && Rt?.RaceFolderPath is { } rf && rf.StartsWith(Vm.Paths.RacesRoot, StringComparison.OrdinalIgnoreCase),
                $"Gerçek eski yarış klasörü {watch.Elapsed.TotalSeconds:0} sn'de açıldı: {real?.Athletes:N0} sporcu, {real?.Passes?.Added:N0} geçiş" +
                (real?.Comparison is { } c ? $"; QuickExport Gun Time {c.GunSame:N0}/{c.Compared:N0} aynı." : "."));
            SaveWindowImage(this, Path.Combine(outDir, "r20-02-gercek-yaris.png"));
        }
        return report.ToString();
    }
}
