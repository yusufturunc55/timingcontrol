using System.Text;
using Timing.App;
using Timing.App.Processing;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 29: GERÇEK yarış klasörlerinin KOPYASI üzerinde kalıcı regresyon testi. Gerçek veri depoda değildir:
/// <c>YBT_R29_REAL</c> ortam değişkeni bir ya da daha çok yarış klasörünü (";" ile ayrılmış) gösterir. <c>derle.ps1</c> EXE üretmeden önce
/// C:\YBT altındaki eski program yarış klasörlerini bu değişkene kendiliğinden yazar. Değişken yoksa test HİÇBİR ŞEY DENETLEMEDEN geçer ve bunu
/// çıktıya yazar ("denetlenmedi") — gerçek dosya erişilemiyorsa test yapılmış sayılmaz. Özgün klasörlere yazılmaz; her şey geçici kopyada yapılır.
/// <c>YBT_R29_OUT</c> verilirse her yarışın raporu o klasöre yazılır (depoya konmaz).
/// Denetlenen (yarışa özel olmayan) kurallar:
/// <list type="bullet">
/// <item>Önceki sürümün oluşturduğu YBT.db kopyası açılınca işleme motoru güncellenir; ham kayıt sayısı azalmaz; yedek alınır.</item>
/// <item>TagMap okunabiliyorsa chip bağlı sporcu &gt; 0.</item>
/// <item>Öz denetim: sporcu ve Finish okuması varken "hiç derece yok" (KRİTİK) bulgusu kalmaz.</item>
/// <item>Sıfırdan aktarımda satır sayıları tutarlı (satır = eklenen + mükerrer + atanamayan + okunmayan).</item>
/// </list>
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon29GercekYarisTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Folders()
    {
        string? env = Environment.GetEnvironmentVariable("YBT_R29_REAL");
        var list = (env ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(Directory.Exists).ToList();
        if (list.Count == 0) yield return [""];
        foreach (string f in list) yield return [f];
    }

    [Theory]
    [MemberData(nameof(Folders))]
    public async Task Gercek_yaris_kopyasi_acilinca_dereceler_hesaplanir(string real)
    {
        if (real.Length == 0)
        {
            output.WriteLine("YBT_R29_REAL tanımlı değil ya da klasör yok: gerçek yarış kopyası DENETLENMEDİ.");
            return;
        }
        using var dir = new TempDir();
        var sb = new StringBuilder();
        void W(string s)
        {
            sb.AppendLine(s);
            output.WriteLine(s);
        }
        W($"=== {Path.GetFileName(real)} ===");

        // 1) Önceki sürümün oluşturduğu veritabanıyla açılış (kurtarma / yeniden işleme)
        if (File.Exists(Path.Combine(real, RaceFolder.DbFileName)))
        {
            string copy = dir.File("Kopya\\" + Path.GetFileName(real));
            CopyWithoutBackups(real, copy);
            long rawBefore;
            using (var db = EventDatabase.Open(Path.Combine(copy, RaceFolder.DbFileName))) rawBefore = db.RawCount;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await using var rt = EventRuntime.Open(Path.Combine(copy, RaceFolder.DbFileName), new AppLog(dir.File("kopya.log")), new RuntimeOptions { FolderServices = false });
            W($"[ÖNCEKİ SÜRÜM VERİTABANI] açılış {sw.Elapsed.TotalSeconds:0.0} sn");
            var report = RaceIntegrity.Run(rt);
            W(report.ToText());
            Assert.True(rt.Db.RawCount >= rawBefore, "ham kayıt azaldı");
            if (!rt.ResultsFinal) Assert.Equal(EventRuntime.ProcessingVersion, rt.StoredProcessingVersion);
            if (rt.LastProcessing is { Pending: false, BackupPath: { } b }) Assert.True(File.Exists(Path.Combine(copy, b)), "yedek yok");
            Check(rt, report);
        }

        // 2) Özgün eski program dosyalarından sıfırdan aktarım
        string originals = Path.Combine(real, RaceFolder.ImportDir, "Eski program");
        string fresh = dir.File("Taze\\" + Path.GetFileName(real));
        Directory.CreateDirectory(fresh);
        foreach (string n in new[] { RaceFolder.EventDataFile, RaceFolder.EventSettingsFile, RaceFolder.ContestantsFile, RaceFolder.TagMapFile, RaceFolder.QuickExportFile })
        {
            string src = File.Exists(Path.Combine(originals, n)) ? Path.Combine(originals, n) : Path.Combine(real, n);
            if (File.Exists(src)) File.Copy(src, Path.Combine(fresh, n));
        }
        if (!File.Exists(Path.Combine(fresh, RaceFolder.EventDataFile)))
        {
            W("EventData.txt yok: eski program klasörü değil, sıfırdan aktarım denetlenmedi.");
        }
        else
        {
            RaceFolder.CopyTree(Path.Combine(real, RaceFolder.ReaderDataDir), Path.Combine(fresh, RaceFolder.ReaderDataDir));
            foreach (string f in Directory.GetFiles(fresh, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(-5));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string freshDb = Path.Combine(fresh, RaceFolder.DbFileName);
            var imp = EventRuntime.CreateFromLegacyFolder(fresh, freshDb, new AppLog(dir.File("taze.log")), new RuntimeOptions { FolderServices = false });
            W($"[SIFIRDAN AKTARIM] {sw.Elapsed.TotalSeconds:0.0} sn; mesafe {imp.Races}, sporcu {imp.Athletes:N0}, chip {imp.Chips:N0}");
            if (imp.Scan is { } s)
            {
                W($"Satır {s.Lines:N0}; eklenen {s.Added:N0}; mükerrer {s.Duplicates:N0}; atanamayan {s.Unassigned:N0}; okunmayan {s.Skipped:N0}; tutarlı {s.Consistent}");
                Assert.True(s.Consistent, "satır sayıları tutarsız");
            }
            foreach (string n in imp.Notes) W("  not: " + n);
            await using var rt = EventRuntime.Open(freshDb, new AppLog(dir.File("taze-ac.log")), new RuntimeOptions { FolderServices = false });
            var report = RaceIntegrity.Run(rt);
            W(report.ToText());
            Assert.Equal(EventRuntime.ProcessingVersion, rt.StoredProcessingVersion);
            Check(rt, report);
        }
        if (Environment.GetEnvironmentVariable("YBT_R29_OUT") is { Length: > 0 } outDir)
        {
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, Path.GetFileName(real) + ".txt"), sb.ToString(), Encoding.UTF8);
        }
    }

    private static void Check(EventRuntime rt, IntegrityReport report)
    {
        var tag = rt.Db.GetTagListFiles().LastOrDefault();
        if (tag is not null && TagListFormatDetector.ReadLegacy(rt.Db.GetTagListContent(tag.Id)).Detection.Mapping is not null)
        {
            Assert.True(report.Counters.AthletesWithChip > 0, "TagMap okunabildiği halde chip bağlı sporcu yok");
        }
        Assert.DoesNotContain(report.Findings, f => f.Title.StartsWith("KRİTİK", StringComparison.Ordinal));
        // Revizyon 32: her sporcunun ara süre dizileri kendi mesafesinin parkur uzunluğunda; parkuru kaydedilmemiş eski yarış mesafesi kalmadı
        // (açılıştaki yeniden işleme özgün EventData'ya göre kaydeder; özgün nokta yarışta yoksa Problem olarak raporlanır, uydurulmaz).
        foreach (var race in rt.Engine.Races)
        {
            int n = rt.Engine.GetCourseSlots(race.Id).Count;
            Assert.All(rt.Engine.Athletes.Where(a => a.RaceId == race.Id).Select(a => rt.Engine.GetResult(a.Id)),
                r => Assert.True(r?.CourseSplits is null || (r.CourseSplits.Length == n && r.CoursePasses!.Length == n), $"{race.Name}: ara süre dizisi parkur uzunluğunda değil"));
        }
        if (!rt.ResultsFinal) Assert.DoesNotContain(rt.AuditLegacyCourses(), f => f.IsDefault && f.Repair is not null);
    }

    /// <summary>Yarış klasörünü kopyalar (Backup ve Export hariç: büyük yedekler gerekmez). Dosya tarihleri korunur (kullanıcının açılışı gibi).</summary>
    private static void CopyWithoutBackups(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string f in Directory.EnumerateFiles(from).Where(f => !f.EndsWith(RaceLock.Extension, StringComparison.OrdinalIgnoreCase))) // açık yarışın kilidi kopyalanmaz
        {
            File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        }
        foreach (string d in Directory.EnumerateDirectories(from))
        {
            string name = Path.GetFileName(d);
            if (name.Equals(RaceFolder.BackupDir, StringComparison.OrdinalIgnoreCase) || name.Equals(RaceFolder.ExportDir, StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(Path.Combine(to, name));
                continue;
            }
            RaceFolder.CopyTree(d, Path.Combine(to, name));
        }
    }
}
