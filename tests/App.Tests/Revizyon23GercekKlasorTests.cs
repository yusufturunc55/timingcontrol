using System.Text;
using Timing.App;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 23: gerçek eski yarış klasörünün KOPYASI üzerinde doğrulama. Gerçek veri depoda değildir: YBT_R23_REAL ortam değişkeni bir yarış
/// klasörünü göstermiyorsa test hiçbir şey denetlemeden geçer. Özgün klasöre yazılmaz; her şey geçici kopyada yapılır. Rapora yalnızca
/// sayılar yazılır (ad / göğüs no yok). YBT_R23_OUT verilirse rapor oraya da kaydedilir.
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon23GercekKlasorTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Gercek_eski_yaris_kopyasi_yeni_kurallarla_islenir()
    {
        string? real = Environment.GetEnvironmentVariable("YBT_R23_REAL");
        if (string.IsNullOrWhiteSpace(real) || !Directory.Exists(real)) return;
        using var dir = new TempDir();
        var sb = new StringBuilder();
        void W(string s)
        {
            sb.AppendLine(s);
            output.WriteLine(s);
        }

        // 1) Sıfırdan aktarım: özgün eski program dosyaları (Import\Eski program varsa oradan, yoksa kökten) + ReaderData.
        string fresh = dir.File("Taze\\Eski");
        Directory.CreateDirectory(fresh);
        string originals = Path.Combine(real, RaceFolder.ImportDir, "Eski program");
        foreach (string n in new[] { "EventData.txt", "EventSettings.txt", "Contestants.txt", "TagMap.txt", "QuickExport.csv" })
        {
            string src = File.Exists(Path.Combine(originals, n)) ? Path.Combine(originals, n) : Path.Combine(real, n);
            if (File.Exists(src)) File.Copy(src, Path.Combine(fresh, n));
        }
        RaceFolder.CopyTree(Path.Combine(real, RaceFolder.ReaderDataDir), Path.Combine(fresh, RaceFolder.ReaderDataDir));
        foreach (string f in Directory.GetFiles(fresh, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(-5));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string freshDb = Path.Combine(fresh, RaceFolder.DbFileName);
        var report = EventRuntime.CreateFromLegacyFolder(fresh, freshDb, new AppLog(dir.File("taze.log")), new RuntimeOptions { FolderServices = false });
        var s = report.Scan!;
        W($"[SIFIRDAN AKTARIM] {sw.Elapsed.TotalSeconds:0.0} sn");
        W($"Mesafe {report.Races}, nokta {report.Points}, sporcu {report.Athletes:N0}, chip {report.Chips:N0}");
        W($"Toplam satır {s.Lines:N0}; eklenen {s.Added:N0}; mükerrer {s.Duplicates:N0} (ham kopya {s.Copies:N0}); atanamayan {s.Unassigned:N0} (ManualTags {s.Manual:N0}); " +
          $"okunmayan {s.Skipped:N0}; bilinmeyen chip {s.Unknown:N0}; tutarlı {s.Consistent}");
        W($"Son durum: işlenen {s.FinalProcessed:N0}, mükerrer {s.FinalDuplicates:N0}, atanamayan {s.FinalUnassigned:N0}; tarama sonu yeniden değerlendirme {s.ResolvedRouted:N0} atandı / {s.ResolvedCopies:N0} kopya");
        W("Tanınmayan: " + (report.Other.Count == 0 ? "yok" : string.Join(", ", report.Other)));
        foreach (var f in s.Files) W($"  {f.FileName} → {f.PointName}: {f.Reads:N0} okuma, {f.Added:N0} eklendi, {f.Duplicates:N0} mükerrer, {f.Unknown:N0} bilinmeyen");
        foreach (string n in report.Notes) W("  not: " + n);
        Assert.True(s.Consistent);
        await using (var rt = EventRuntime.Open(freshDb, new AppLog(dir.File("taze-ac.log")), new RuntimeOptions { FolderServices = false }))
        {
            Summary(rt, W);
        }

        // 2) 0.8.2 ile dönüştürülmüş klasörün kopyası açılınca yeniden işleme (önce yedek).
        if (File.Exists(Path.Combine(real, RaceFolder.DbFileName)))
        {
            string copy = dir.File("Kopya\\Donusturulmus");
            RaceFolder.CopyTree(real, copy);
            sw.Restart();
            await using var rt = EventRuntime.Open(Path.Combine(copy, RaceFolder.DbFileName), new AppLog(dir.File("kopya.log")), new RuntimeOptions { FolderServices = false });
            W($"[DAHA ÖNCE DÖNÜŞTÜRÜLMÜŞ KOPYA] {sw.Elapsed.TotalSeconds:0.0} sn");
            if (rt.LastLegacyUpgrade is { } up)
            {
                W($"Atanamayan {up.UnassignedBefore:N0} → {up.UnassignedAfter:N0}; atanan {up.Resolved:N0} (yeni ham {up.Added:N0}); ham kopya {up.Copies:N0}; ham kayıt {up.RawBefore:N0} → {up.RawAfter:N0}; dosya satırı {up.FileLines:N0}");
                foreach (string n in up.Notes) W("  not: " + n);
                Assert.True(File.Exists(up.BackupPath));
            }
            else W("Yeniden işleme yapılmadı (yarışta eski aktarım işareti yok ya da zaten yapılmış).");
            Summary(rt, W);
        }
        if (Environment.GetEnvironmentVariable("YBT_R23_OUT") is { Length: > 0 } outPath) File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);
    }

    private static void Summary(EventRuntime rt, Action<string> w)
    {
        foreach (var race in rt.Engine.Races)
        {
            var list = rt.Engine.Athletes.Where(a => a.RaceId == race.Id).ToList();
            var results = list.Select(a => rt.Engine.GetResult(a.Id)).OfType<AthleteResult>().ToList();
            w($"  {race.Name} ({race.Layout}): sporcu {list.Count:N0}, Gun Time {results.Count(r => r.GunTime is not null):N0}, Mat Time {results.Count(r => r.MatTime is not null):N0}");
        }
        foreach (var race in rt.Engine.Races)
        {
            var guns = rt.Engine.Athletes.Where(a => a.RaceId == race.Id).Select(a => rt.Engine.GetResult(a.Id)?.GunTime).OfType<TimeSpan>().Order().ToList();
            if (guns.Count > 0) w($"  {race.Name} Gun Time en kısa {guns[0]:h\\:mm\\:ss}, ortanca {guns[guns.Count / 2]:h\\:mm\\:ss}, en uzun {guns[^1]:h\\:mm\\:ss}");
            // Finish'i olanlarda parkurdaki ara noktaların geçilip geçilmediği (CoursePasses: Start, TP'ler, Finish).
            var fin = rt.Engine.Athletes.Where(a => a.RaceId == race.Id).Select(a => rt.Engine.GetResult(a.Id)).OfType<AthleteResult>().Where(r => r.GunTime is not null).ToList();
            int allTp = fin.Count(r => r.CoursePasses is { Length: > 2 } cp && cp.Skip(1).Take(cp.Length - 2).All(x => x is not null));
            int noTp = fin.Count(r => r.CoursePasses is { Length: > 2 } cp && cp.Skip(1).Take(cp.Length - 2).All(x => x is null));
            var med = guns.Count > 0 ? guns[guns.Count / 2] : TimeSpan.Zero;
            int fastHalf = fin.Count(r => r.GunTime < med / 2), slowDouble = fin.Count(r => r.GunTime > med * 2);
            int fastNoTp = fin.Count(r => r.GunTime < med / 2 && r.CoursePasses is { Length: > 2 } cp && cp.Skip(1).Take(cp.Length - 2).Any(x => x is null));
            w($"  {race.Name} finish {fin.Count:N0}: tüm ara noktalar geçilmiş {allTp:N0}, hiç ara nokta yok {noTp:N0}, kısmen {fin.Count - allTp - noTp:N0}; " +
              $"ortancanın yarısından kısa {fastHalf:N0} (bunların ara noktası eksik {fastNoTp:N0}), iki katından uzun {slowDouble:N0}; şüpheli etap ⚠ {fin.Count(r => r.LapSuspicious):N0}");
        }
        foreach (var g in rt.GetUnassignedReads().GroupBy(u => (File: Path.GetFileName(u.Source), Day: u.ReaderTime?.Date)).OrderBy(g => g.Key.File).ThenBy(g => g.Key.Day))
        {
            w($"  atanamayan: {g.Key.File} {(g.Key.Day is DateTime d ? d.ToString("yyyy-MM-dd") : "tarihsiz")}: {g.Count():N0}");
        }
        w($"  Mesafesiz sporcu {rt.Engine.Athletes.Count(a => a.RaceId == Race.Unassigned && !a.IsUnregistered):N0}; atanamayan açık {rt.Db.CountUnassigned():N0}; ham kayıt {rt.Db.RawCount:N0}");
        foreach (var r in rt.Readers) w($"  reader: {r.Config.Name} | {r.Config.DeviceId} | kayıtlı {r.TagReads:N0}");
        if (rt.LastLegacyScan is null && rt.Engine.Races.Count == 0) w("  (mesafe yok)");
    }
}
