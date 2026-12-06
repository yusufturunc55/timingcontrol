using System.Security.Cryptography;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 19-C: genel FSLS dosya okuma ve klasörden toplu aktarım. Nokta adı satırdan alınır, parkurdaki noktalarla eşleştirilir
/// (parkurda olmayan oluşturulmaz), aynı noktanın birden fazla dosyası birlikte işlenir, yükleme sırası sonucu değiştirmez, aynı dosya
/// ikinci kez mükerrer oluşturmaz, ana makinedeki Finish kayıtları korunur, eksik geçiş uydurulmaz, dosyalar değişmez.
/// </summary>
public class Revizyon19Tests(ITestOutputHelper output)
{
    private static readonly DateTime Gun = new(2026, 11, 1, 9, 0, 0);
    private const string ChipA = "058000000a01", ChipB = "058000000b02";

    private static string L(string chip, DateTime t, string point, byte reader = 1) => IpicoLineBuilder.BuildTagLine(reader, chip, 0, 1, t) + ";" + point;

    private sealed record Setup(EventRuntime Rt, int RaceId, int A, int B, int FinishReader);

    private static Setup Create(TempDir dir, string name, bool tpReader = true)
    {
        var rt = TestEvents.CreateNew(dir.File(name + ".tcc"), name, DataClass.Real, new AppLog(dir.File(name + ".log")), new RuntimeOptions());
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        var finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish);
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        rt.SaveCourse(race.Id, [new(start.Id, "Start", PointKind.Start, 0), new(0, "5K", PointKind.Checkpoint, 5000), new(finish.Id, "Finish", PointKind.Finish, 10000)]);
        var k5 = rt.Engine.Points.Single(p => p.Name == "5K");
        rt.SaveReader(new ReaderConfig(0, "Start-Saha", "10.0.0.50", 10000, start.Id, false));
        if (tpReader) rt.SaveReader(new ReaderConfig(0, "5K-1", "10.0.0.51", 10000, k5.Id, false));
        int f = rt.SaveReader(new ReaderConfig(0, "Finish-1", "127.0.0.1", 10002, finish.Id, false)).Config.Id;
        rt.SaveAthlete(new Athlete(0, "1", ChipA, "Ada", "Koş", race.Id, "TUR", "", "K", "30-34", null));
        rt.SaveAthlete(new Athlete(0, "2", ChipB, "Can", "Koş", race.Id, "TUR", "", "E", "30-34", null));
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { GunTime = Gun });
        int Id(string bib) => rt.Engine.Athletes.Single(a => a.Bib == bib).Id;
        return new Setup(rt, race.Id, Id("1"), Id("2"), f);
    }

    /// <summary>Örnek klasör: Start, iki 5K dosyası (aynı nokta; biri diğerindeki bir satırı da içerir), Finish, parkurda olmayan HM, FSLS olmayan dosya.</summary>
    private static Dictionary<string, string[]> Files() => new()
    {
        ["Start-FSLS.txt"] = [L(ChipA, Gun.AddSeconds(20), "Start"), L(ChipB, Gun.AddSeconds(30), "Start")],
        ["5K-FSLS.txt"] = [L(ChipA, Gun.AddMinutes(25), "5K"), L(ChipA, Gun.AddMinutes(25).AddSeconds(1), "5K")],
        ["5K-01-FSLS.txt"] = [L(ChipB, Gun.AddMinutes(26), "5K", 2), L(ChipA, Gun.AddMinutes(25), "5K")],
        ["Finish-FSLS.txt"] = [L(ChipA, Gun.AddMinutes(50), "Finish"), L(ChipA, Gun.AddMinutes(50), "Finish")],
        ["HM-FSLS.txt"] = [L(ChipA, Gun.AddMinutes(40), "HM")],
        // Üçüncü alan mesafe adı: "Finish;10K" yalnızca 10K parkurundaki Finish ile eşleşir; olmayan mesafe ("99K") aktarılmaz.
        ["Z-Finish-10K.txt"] = [L(ChipA, Gun.AddMinutes(50), "Finish;10K")],
        ["Z-99K.txt"] = [L(ChipB, Gun.AddMinutes(51), "Finish;99K")],
        ["notlar.txt"] = ["bu bir FSLS dosyası değil"],
    };

    private static string WriteFolder(TempDir dir, string name, Dictionary<string, string[]> files, Func<string, bool>? which = null)
    {
        string folder = dir.File(name);
        Directory.CreateDirectory(folder);
        foreach (var (file, lines) in files.Where(f => which?.Invoke(f.Key) ?? true)) File.WriteAllLines(Path.Combine(folder, file), lines);
        return folder;
    }

    private static string Hash(string folder) =>
        string.Join("|", Directory.GetFiles(folder).Order().Select(f => Path.GetFileName(f) + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))));

    private static string Snapshot(EventRuntime rt) => string.Join("\n", rt.Engine.Athletes.OrderBy(a => a.Bib).Select(a => rt.Engine.GetResult(a.Id)!)
        .Select(r => $"{r.GunTime}|{r.MatTime}|{r.FirstLap}|{r.FinishTime}|{string.Join(",", r.CoursePasses ?? [])}"));

    [Fact]
    public async Task Klasor_aktarimi_noktalari_adla_eslestirir_parkurda_olmayani_olusturmaz_sureleri_hesaplar()
    {
        using var dir = new TempDir();
        var x = Create(dir, "r19");
        await using var rt = x.Rt;
        string folder = WriteFolder(dir, "Offline", Files());
        string before = Hash(folder);
        int points = rt.Engine.Points.Count;

        var r = rt.ImportFslsFolder(folder);

        Assert.Equal(before, Hash(folder));                                  // dosyalar değişmedi
        Assert.Equal(points, rt.Engine.Points.Count);                        // HM noktası oluşturulmadı
        Assert.DoesNotContain(rt.Engine.Points, p => p.Name == "HM");
        Assert.Contains(r.UnmatchedPoints, u => u.StartsWith("HM", StringComparison.Ordinal));
        Assert.Equal(["notlar.txt"], r.Unsupported);
        Assert.Equal(11, r.Reads);
        // 5K: iki dosya aynı noktaya (ad sırasıyla 5K-01 önce); 5K-FSLS içindeki aynı ham satır mükerrer. Finish dosyasındaki birebir tekrar mükerrer.
        Assert.Equal((1, 1), (r.Files.Single(f => f.FileName == "5K-FSLS.txt").Added, r.Files.Single(f => f.FileName == "5K-FSLS.txt").Duplicates));
        Assert.Equal((0, 1), (r.Files.Single(f => f.FileName == "Z-Finish-10K.txt").Added, r.Files.Single(f => f.FileName == "Z-Finish-10K.txt").Duplicates));
        Assert.Contains(r.UnmatchedPoints, u => u.StartsWith("Finish (99K)", StringComparison.Ordinal) && u.Contains("mesafe yok", StringComparison.Ordinal));
        Assert.Equal((2, 0), (r.Files.Single(f => f.FileName == "5K-01-FSLS.txt").Added, r.Files.Single(f => f.FileName == "5K-01-FSLS.txt").Duplicates));
        Assert.Equal((1, 1), (r.Files.Single(f => f.FileName == "Finish-FSLS.txt").Added, r.Files.Single(f => f.FileName == "Finish-FSLS.txt").Duplicates));
        Assert.Equal(6, r.Added);

        var a = rt.Engine.GetResult(x.A)!;
        Assert.Equal(TimeSpan.FromMinutes(50), a.GunTime);
        Assert.Equal(TimeSpan.FromMinutes(50) - TimeSpan.FromSeconds(20), a.MatTime);
        Assert.Equal(TimeSpan.FromMinutes(25) - TimeSpan.FromSeconds(20), a.FirstLap);
        Assert.Equal<TimeSpan?>([TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(50)], a.CoursePasses!);
        // B'nin Finish okuması yok: uydurulmaz.
        var b = rt.Engine.GetResult(x.B)!;
        Assert.Null(b.GunTime);
        Assert.Null(b.FinishTime);
        Assert.Equal<TimeSpan?>([TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(26), null], b.CoursePasses!);
        // TP sayacı (mesafe kartı) güncel.
        var k5 = rt.Engine.Points.Single(p => p.Name == "5K");
        Assert.Equal(2, rt.Engine.CountAthletesAtPoints(x.RaceId).GetValueOrDefault(k5.Id));
    }

    [Fact]
    public async Task Ayni_klasor_ikinci_kez_mukerrer_olusturmaz_sira_sonucu_degistirmez()
    {
        using var dir = new TempDir();
        var files = Files();
        var x = Create(dir, "bir");
        var y = Create(dir, "iki");
        await using var rt1 = x.Rt;
        await using var rt2 = y.Rt;
        string all = WriteFolder(dir, "hepsi", files);
        rt1.ImportFslsFolder(all);
        string snap = Snapshot(rt1);
        long raw = rt1.Db.RawCount;

        var again = rt1.ImportFslsFolder(all);
        Assert.Equal(0, again.Added);
        Assert.Equal(raw, rt1.Db.RawCount);
        Assert.Equal(snap, Snapshot(rt1));

        // Ters sıra: önce Finish + 5K-01, sonra Start + 5K.
        rt2.ImportFslsFolder(WriteFolder(dir, "sonra", files, f => f.StartsWith("Finish", StringComparison.Ordinal) || f.StartsWith("5K-01", StringComparison.Ordinal)));
        rt2.ImportFslsFolder(WriteFolder(dir, "once", files, f => !f.StartsWith("Finish", StringComparison.Ordinal) && !f.StartsWith("5K-01", StringComparison.Ordinal)));
        Assert.Equal(snap, Snapshot(rt2));
        Assert.Equal(raw, rt2.Db.RawCount);
    }

    [Fact]
    public async Task Ana_makinedeki_Finish_kaydi_korunur_reader_atanmamis_nokta_bildirilir()
    {
        using var dir = new TempDir();
        var x = Create(dir, "fin", tpReader: false);
        await using var rt = x.Rt;
        // Ana makinenin canlı / önceki Finish kaydı (aynı ham satır) ve dosyada olmayan ikinci bir Finish okuması.
        string live = dir.File("canli.txt");
        File.WriteAllLines(live, [IpicoLineBuilder.BuildTagLine(1, ChipA, 0, 1, Gun.AddMinutes(50)), IpicoLineBuilder.BuildTagLine(1, ChipB, 0, 1, Gun.AddMinutes(55))]);
        rt.ImportPassFile(live, x.FinishReader);
        long raw = rt.Db.RawCount;

        var r = rt.ImportFslsFolder(WriteFolder(dir, "Offline", Files()));
        var fin = r.Files.Single(f => f.FileName == "Finish-FSLS.txt");
        Assert.Equal((0, 2), (fin.Added, fin.Duplicates));                  // ana makinedeki satır yeniden eklenmedi
        Assert.Equal(TimeSpan.FromMinutes(55), rt.Engine.GetResult(x.B)!.GunTime);   // dosyada olmayan Finish kaydı korundu
        Assert.Equal(TimeSpan.FromMinutes(50), rt.Engine.GetResult(x.A)!.GunTime);
        // 5K noktası parkurda ama reader'ı yok: aktarılmadı, bildirildi; geçiş uydurulmadı.
        Assert.Contains(r.UnmatchedPoints, u => u.StartsWith("5K", StringComparison.Ordinal) && u.Contains("reader atanmamış", StringComparison.Ordinal));
        Assert.All(r.Files.Where(f => f.PointName == "5K"), f => Assert.Equal(0, f.Added));
        Assert.Null(rt.Engine.GetResult(x.A)!.CoursePasses![1]);
        Assert.Equal(raw + 2, rt.Db.RawCount);                               // yalnızca Start dosyasının 2 satırı eklendi
    }

    // ---------------- gerçek FSLS dosyaları (İstanbul Maratonu 2026; depoda değil) ----------------

    private static string? RealDir()
    {
        string? dir = Environment.GetEnvironmentVariable("YBT_FSLS_DIR");
        dir ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "istanbul marathon 2026", "ReaderData");
        return Directory.Exists(dir) && File.Exists(Path.Combine(dir, "..", "TagMap.txt")) ? dir : null;
    }

    /// <summary>Gerçek yarış kurgusu (EventData.txt'teki Marathon parkuru; "TP" noktası bilerek eklenmedi) ve TagMap.txt ile Tag List.</summary>
    private static (EventRuntime Rt, int Marathon) CreateReal(TempDir dir, string name, string tagMap)
    {
        var rt = EventRuntime.CreateNew(dir.File(name + ".tcc"), name, DataClass.Real, new AppLog(dir.File(name + ".log")), new RuntimeOptions());
        var finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish);
        var marathon = rt.SaveRace(new Race(0, "Marathon", 0, 42195, 1, null, 0));
        string[] tps = ["5K", "10K", "15K", "20K", "HM", "25K", "30K", "35K", "40K"];
        int[] km = [5000, 10000, 15000, 20000, 21098, 25000, 30000, 35000, 40000];
        rt.SaveCourse(marathon.Id, [new(0, "Start", PointKind.Start, 0), .. tps.Select((n, i) => new CourseEditItem(0, n, PointKind.Checkpoint, km[i])),
            new(finish.Id, "Finish", PointKind.Finish, 42195)]);
        rt.SaveRace(new Race(0, "15.5K", 0, 15500, 1, null, 0));   // yalnızca ana Finish: "Finish;15.5K" satırları buraya
        int ip = 10;
        foreach (var e in rt.GetCourse(marathon.Id).Points.Where(e => rt.Readers.All(r => r.Config.PointId != e.Point.Id)))
        {
            rt.SaveReader(new ReaderConfig(0, e.Point.Name + "-Dosya", $"10.0.1.{ip++}", 10000, e.Point.Id, false));
        }
        var (file, _) = rt.AttachTagList(tagMap);
        var approval = rt.ApproveTagList(file.Id, new TagListMapping(true, 1, 0, ','));
        Assert.True(approval.Created > 0, $"Created {approval.Created}, kayıtlı {approval.AlreadyRegistered}, sporcu {rt.Engine.AthleteCount}: {approval.Analysis.Summary()} {string.Join(" / ", approval.Notes.Take(5))}");
        rt.AssignRace([.. rt.Engine.Athletes.Select(a => a.Id)], marathon.Id);
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == marathon.Id) with { GunTime = new DateTime(639291203972800000) });
        return (rt, marathon.Id);
    }

    [Fact]
    public async Task Gercek_FSLS_klasoru_toplu_aktarilir_mukerrer_ve_sira_bagimsiz()
    {
        if (RealDir() is not { } real) return;
        using var dir = new TempDir();
        string before = Hash(real);
        var (rt, marathon) = CreateReal(dir, "gercek", Path.Combine(real, "..", "TagMap.txt"));
        await using var _ = rt;
        int points = rt.Engine.Points.Count;

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var r = rt.ImportFslsFolder(real);
        watch.Stop();
        output.WriteLine($"Aktarım {watch.Elapsed.TotalSeconds:0.0} sn. Dosya {r.Files.Select(f => f.FileName).Distinct().Count()}, okuma {r.Reads:N0}, eklenen {r.Added:N0}, " +
                         $"mükerrer {r.Duplicates:N0}, bilinmeyen chip {r.Unknown:N0}.");
        foreach (var f in r.Files) output.WriteLine($"  {f.FileName} [{f.PointName}] okuma {f.Reads:N0}, eklenen {f.Added:N0}, mükerrer {f.Duplicates:N0}, bilinmeyen {f.Unknown:N0} {f.Problem}");
        foreach (string u in r.UnmatchedPoints) output.WriteLine("  Eşleşmeyen: " + u);

        Assert.Equal(before, Hash(real));                                           // özgün dosyalar değişmedi
        Assert.Equal(points, rt.Engine.Points.Count);                               // "TP" oluşturulmadı
        Assert.Contains(r.UnmatchedPoints, u => u.StartsWith("TP ", StringComparison.Ordinal));
        Assert.Empty(r.Unsupported);
        Assert.All(r.Files.Where(f => f.FileName.StartsWith("Finish-FSLS-15K", StringComparison.Ordinal)), f => Assert.True(f.PointName == "Finish (15.5K)" && f.Problem is null && f.Reads > 20000, f.ToString()));
        foreach (var (file, reads, dup) in new[] { ("25K-FSLS.txt", 12614, 3), ("30K-FSLS.txt", 12578, 10), ("35K-FSLS.txt", 12632, 9) })
        {
            var f = r.Files.Single(x => x.FileName == file);
            Assert.Equal((reads, reads - dup, dup), (f.Reads, f.Added, f.Duplicates));
        }

        // Sonuçlar: finish yapan sporcular, Gun / Mat / F.Lap ve Geçiş Süreleri; geçiş yalnızca okuması olan noktada.
        var layout = rt.Engine.GetCourseLayout(marathon);
        var results = rt.Engine.Athletes.Select(a => (A: a, R: rt.Engine.GetResult(a.Id)!)).ToList();
        int finishers = results.Count(x => x.R.GunTime is not null);
        output.WriteLine($"Finish yapan {finishers:N0}, Mat Time olan {results.Count(x => x.R.MatTime is not null):N0}, sporcu {results.Count:N0}.");
        Assert.True(finishers > 1000);
        Assert.All(results.Where(x => x.R.MatTime is not null), x => Assert.True(x.R.MatTime <= x.R.GunTime));
        foreach (var (a, res) in results.Take(3000))
        {
            var crossed = rt.Engine.GetCrossings(a.Id).Select(c => c.PointId).ToHashSet();
            Assert.Equal(layout.Count, res.CoursePasses!.Length);
            for (int i = 0; i < layout.Count; i++)
            {
                if (res.CoursePasses[i] is not null) Assert.Contains(layout[i].Id, crossed);   // eksik geçiş uydurulmadı
            }
        }
        string snap = Snapshot(rt);
        long raw = rt.Db.RawCount;

        var again = rt.ImportFslsFolder(real);
        Assert.Equal(0, again.Added);
        Assert.Equal(raw, rt.Db.RawCount);
        Assert.Equal(snap, Snapshot(rt));

        // Sıra: dosyalar iki kopya klasöre bölünüp ters sırayla yüklenir → aynı sonuç.
        string first = dir.File("ikinci-yari"), second = dir.File("ilk-yari");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(second);
        var names = Directory.GetFiles(real, "*.txt").Order().ToList();
        for (int i = 0; i < names.Count; i++) File.Copy(names[i], Path.Combine(i < names.Count / 2 ? second : first, Path.GetFileName(names[i])));
        var (rt2, _) = CreateReal(dir, "ters", Path.Combine(real, "..", "TagMap.txt"));
        await using var __ = rt2;
        rt2.ImportFslsFolder(first);
        rt2.ImportFslsFolder(second);
        Assert.Equal(raw, rt2.Db.RawCount);
        Assert.Equal(snap, Snapshot(rt2));
    }
}
