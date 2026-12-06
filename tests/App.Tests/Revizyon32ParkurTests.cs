using System.IO.Compression;
using System.Xml.Linq;
using Timing.App;
using Timing.App.Assistant;
using Timing.App.Processing;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 32: Geçiş Süreleri ve ara süreler her sporcunun KENDİ mesafesinin parkurundan kurulur; organizasyonun diğer noktaları
/// sütun / boş alan / eksik nokta / uyarı / tahmin olarak görünmez. SENTETİK veri (gerçek ad / göğüs no / chip yok). Nokta ve mesafe
/// adları yalnızca örnektir; program hiçbir adı sabit kodlamaz.
/// </summary>
public class Revizyon32ParkurTests(ITestOutputHelper output)
{
    private static readonly DateTime Gun = new(2026, 11, 8, 9, 0, 0);
    private static RuntimeOptions Quiet => new() { FolderServices = false };

    private sealed class Kurgu : IAsyncDisposable
    {
        public required TempDir Dir { get; init; }
        public required EventRuntime Rt { get; init; }
        public required Race K5 { get; init; }
        public required Race K10 { get; init; }
        public required Race K50 { get; init; }
        public required Dictionary<string, int> Reader { get; init; }

        public async ValueTask DisposeAsync()
        {
            await Rt.DisposeAsync();
            Dir.Dispose();
        }
    }

    private static string Chip(string bib) => "05800032" + bib.PadLeft(4, '0');

    /// <summary>
    /// 5K = Start, CP3, Finish (3 nokta) · 10K = Start, CP1, CP2, Finish (4 nokta) · 50K = Start, 10 TP, Finish (12 nokta).
    /// 501 (5K) tüm noktalarından geçer ve başka mesafenin CP2'sinde de okunur; 502 (5K) CP3'ü atlar; 1001 (10K) tam; 1002 (10K) CP2'yi atlar;
    /// 5001 (50K) tam.
    /// </summary>
    private static Kurgu Kur()
    {
        var dir = new TempDir();
        var rt = EventRuntime.CreateNew(dir.File("r32.tcc"), "R32", DataClass.Real, new AppLog(dir.File("r32.log")), Quiet);
        var main = rt.MainFinish!;
        var k10 = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var k5 = rt.SaveRace(new Race(0, "5K", 2, 5000, 1, null, 0));
        var k50 = rt.SaveRace(new Race(0, "50K", 3, 50000, 1, null, 0));
        rt.SaveCourse(k10.Id, [new CourseEditItem(0, "Start", PointKind.Start, 0), new CourseEditItem(0, "CP1", PointKind.Checkpoint, 3000),
            new CourseEditItem(0, "CP2", PointKind.Checkpoint, 6000), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 10000)]);
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        rt.SaveCourse(k5.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "CP3", PointKind.Checkpoint, 2500),
            new CourseEditItem(main.Id, main.Name, PointKind.Finish, 5000)]);
        rt.SaveCourse(k50.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0),
            .. Enumerable.Range(1, 10).Select(i => new CourseEditItem(0, $"U{i}", PointKind.Checkpoint, i * 4000)),
            new CourseEditItem(main.Id, main.Name, PointKind.Finish, 50000)]);
        foreach (var r in rt.Engine.Races) rt.SetGun(r.Id, Gun, "test");

        var readers = new Dictionary<string, int>();
        int ip = 10;
        foreach (var p in rt.Engine.Points) readers[p.Name] = rt.SaveReader(new ReaderConfig(0, p.Name, $"10.32.0.{ip++}", 10000, p.Id, false)).Config.Id;

        void Athlete(string bib, Race race) => rt.SaveAthlete(new Athlete(0, bib, Chip(bib), "Test", bib, race.Id, "TUR", "", "K", "30-34", null));
        Athlete("501", k5);
        Athlete("502", k5);
        Athlete("1001", k10);
        Athlete("1002", k10);
        Athlete("5001", k50);

        var reads = new Dictionary<string, List<string>>();
        void Pass(string bib, string point, TimeSpan after) =>
            (reads.TryGetValue(point, out var l) ? l : reads[point] = []).Add(IpicoLineBuilder.BuildTagLine(1, Chip(bib), 0, 1, Gun + after));
        Pass("501", "Start", TimeSpan.FromSeconds(20));
        Pass("501", "CP3", TimeSpan.FromMinutes(15));
        Pass("501", "CP2", TimeSpan.FromMinutes(20));           // başka mesafenin noktası: ham kayıt saklanır, 5K sonucuna girmez
        Pass("501", main.Name, TimeSpan.FromMinutes(30));
        Pass("502", "Start", TimeSpan.FromSeconds(25));
        Pass("502", main.Name, TimeSpan.FromMinutes(32));       // CP3 atlandı (parkurda tanımlı, geçiş yok)
        Pass("1001", "Start", TimeSpan.FromSeconds(10));
        Pass("1001", "CP1", TimeSpan.FromMinutes(14));
        Pass("1001", "CP2", TimeSpan.FromMinutes(28));
        Pass("1001", main.Name, TimeSpan.FromMinutes(48));
        Pass("1002", "Start", TimeSpan.FromSeconds(12));
        Pass("1002", "CP1", TimeSpan.FromMinutes(15));
        Pass("1002", main.Name, TimeSpan.FromMinutes(50));      // CP2 atlandı
        Pass("5001", "Start", TimeSpan.FromSeconds(5));
        for (int i = 1; i <= 10; i++) Pass("5001", $"U{i}", TimeSpan.FromMinutes(18 * i));
        Pass("5001", main.Name, TimeSpan.FromMinutes(230));
        foreach (var (point, lines) in reads)
        {
            string path = dir.File($"{point}.txt");
            File.WriteAllLines(path, lines);
            rt.ImportPassFile(path, readers[point]);
        }
        return new Kurgu
        {
            Dir = dir, Rt = rt, Reader = readers,
            K5 = rt.Engine.Races.Single(r => r.Id == k5.Id), K10 = rt.Engine.Races.Single(r => r.Id == k10.Id), K50 = rt.Engine.Races.Single(r => r.Id == k50.Id),
        };
    }

    private static AthleteResult Result(EventRuntime rt, string bib) => rt.Engine.GetResult(rt.Engine.FindByBib(bib)!.Id)!;

    private static string[] Names(EventRuntime rt, Race race) => [.. rt.Engine.GetCourseSlots(race.Id).Select(s => s.Point.Name)];

    // ------------------------------------------------------------------ 1) 3 / 4 / 12 noktalı mesafeler, tek tablo

    [Fact]
    public async Task Uc_dort_ve_on_iki_noktali_mesafeler_tek_tabloda_yalniz_kendi_noktalarini_gosterir()
    {
        await using var k = Kur();
        var rt = k.Rt;
        string fin = rt.MainFinish!.Name;
        Assert.Equal(["Start", "CP3", fin], Names(rt, k.K5));
        Assert.Equal(["Start", "CP1", "CP2", fin], Names(rt, k.K10));
        Assert.Equal(12, Names(rt, k.K50).Length);
        Assert.Equal([PointKind.Start, PointKind.Checkpoint, PointKind.Finish], rt.Engine.GetCourseSlots(k.K5.Id).Select(s => s.Role));

        // "Tüm Sporcular": her satır kendi parkur uzunluğunda (doldurma yok)
        foreach (var a in rt.Engine.Athletes)
        {
            var r = rt.Engine.GetResult(a.Id)!;
            int n = rt.Engine.GetCourseSlots(a.RaceId).Count;
            Assert.Equal(n, r.CoursePasses!.Length);
            Assert.Equal(n, r.CourseSplits!.Length);
            Assert.Equal(n, r.CourseReached!.Length);
            output.WriteLine($"{a.Bib}: {string.Join(", ", r.CourseSplits.Select(x => TimeFormat.Duration(x)))}");
        }
        Assert.Equal([3, 3, 4, 4, 12], rt.Engine.Athletes.OrderBy(a => a.Bib.Length).ThenBy(a => a.Bib).Select(a => Result(rt, a.Bib).CourseSplits!.Length));

        // 501: kendi noktaları dolu; başka mesafenin CP2 okuması hiçbir alana girmez (ham kayıt korunur)
        var r501 = Result(rt, "501");
        Assert.Equal([TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30)], r501.CourseSplits!.Select(x => x!.Value));
        Assert.Equal(TimeSpan.FromMinutes(30), r501.GunTime);
        Assert.DoesNotContain("CP2", Names(rt, k.K5));
        Assert.Equal(4 + 2 + 4 + 3 + 12, rt.Db.RawCount);                // tüm ham okumalar saklı (CP2'deki 5K okuması dahil)
    }

    // ------------------------------------------------------------------ 2) tanımlı ama geçilmemiş / tanımsız nokta

    [Fact]
    public async Task Tanimli_gecilmemis_nokta_eksik_sayilir_tanimsiz_nokta_hicbir_yerde_sayilmaz()
    {
        await using var k = Kur();
        var rt = k.Rt;
        var roles5 = rt.Engine.GetCourseSlots(k.K5.Id).Select(s => s.Role).ToList();
        var roles10 = rt.Engine.GetCourseSlots(k.K10.Id).Select(s => s.Role).ToList();

        // 502: CP3 parkurda tanımlı ama geçilmemiş → "--:--:--" yerinde (sıra kaymaz), eksik nokta ve kritik uyarı
        var r502 = Result(rt, "502");
        Assert.Null(r502.CourseSplits![1]);
        Assert.Null(r502.CoursePasses![1]);
        Assert.NotNull(r502.CoursePasses[2]);
        Assert.Equal(1, ResultOrdering.MissedCheckpoints(r502));
        Assert.Equal(1, ResultOrdering.WarningsOf(r502, roles5).Critical);

        // 501: CP2 5K parkurunda yok → eksik değil, uyarı değil
        var r501 = Result(rt, "501");
        Assert.Equal(0, ResultOrdering.MissedCheckpoints(r501));
        Assert.Equal(new ResultWarnings(0, 0), ResultOrdering.WarningsOf(r501, roles5));

        // 1002: CP2 10K parkurunda tanımlı ve geçilmemiş
        var r1002 = Result(rt, "1002");
        Assert.Null(r1002.CourseSplits![2]);
        Assert.Equal(1, ResultOrdering.MissedCheckpoints(r1002));
        Assert.Equal(1, ResultOrdering.WarningsOf(r1002, roles10).Critical);

        // YBT Asistan "eksik kontrol noktaları": yalnızca kendi parkurundaki TP'ler
        string reply = rt.Assistant.Ask("eksik kontrol noktaları").Text;
        output.WriteLine(reply);
        Assert.Contains("502", reply);
        Assert.Contains("1002", reply);
        Assert.DoesNotContain("501 ", reply);
        Assert.DoesNotContain("1001 ", reply);

        // Tahmini geçiş: CP2 yalnızca 10K sporcusuna (1002) önerilir; 5K sporcusuna parkurunda olmayan nokta için tahmin yok
        var cp2 = rt.Engine.Points.Single(p => p.Name == "CP2");
        var candidates = rt.Assistant.ComputeEstimates([cp2], null, null);
        Assert.All(candidates, c => Assert.Equal(k.K10.Id, c.Race.Id));
        Assert.Contains(candidates, c => c.Athlete.Bib == "1002");
        Assert.DoesNotContain(candidates, c => c.Athlete.Bib is "501" or "502");

        // Kontrol denetimi: 5K sporcusu CP2 için "eksik TP" listesinde değil
        var audit = RaceAudit.Run(rt);
        foreach (var f in audit.Findings) output.WriteLine($"{f.Level} {f.Topic}: {f.Text} [{string.Join("; ", f.Examples)}]");
        var missing = Assert.Single(audit.Findings, f => f.Topic == "Eksik kontrol noktası");
        Assert.Equal(2, missing.Examples.Count);                                  // yalnızca 502 (CP3) ve 1002 (CP2)
        Assert.Contains(missing.Examples, x => x.StartsWith("502 ", StringComparison.Ordinal) && x.EndsWith(": CP3", StringComparison.Ordinal));
        Assert.Contains(missing.Examples, x => x.StartsWith("1002 ", StringComparison.Ordinal) && x.EndsWith(": CP2", StringComparison.Ordinal));
        Assert.DoesNotContain(missing.Examples, x => x.StartsWith("501 ", StringComparison.Ordinal));
        // 501'in CP2'deki GERÇEK okuması eksik nokta değildir; ham kayıt olarak saklanır ve ayrı "parkur dışı okuma" bilgisidir (sonuca katılmaz).
        Assert.Contains(audit.Findings, f => f.Topic == "Parkur dışı nokta okuması" && f.Examples.Any(x => x.StartsWith("501 ", StringComparison.Ordinal)));
    }

    // ------------------------------------------------------------------ 3) TP eklemek diğer mesafeleri etkilemez

    [Fact]
    public async Task Bir_mesafeye_TP_eklemek_diger_mesafelerin_parkurunu_ve_sonucunu_degistirmez()
    {
        await using var k = Kur();
        var rt = k.Rt;
        string[] before5 = Names(rt, k.K5), before50 = Names(rt, k.K50);
        var splits501 = Result(rt, "501").CourseSplits!.ToArray();

        // Mesafe Düzenle yoluyla 10K'ya yeni TP
        var c10 = rt.GetCourse(k.K10.Id).Points;
        rt.SaveCourse(k.K10.Id, [.. c10.Take(c10.Count - 1).Select(e => new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM)),
            new CourseEditItem(0, "CP2b", PointKind.Checkpoint, 8000), new CourseEditItem(c10[^1].Point.Id, c10[^1].Point.Name, PointKind.Finish, 10000)]);
        Assert.Equal(5, Names(rt, k.K10).Length);
        Assert.Equal(before5, Names(rt, k.K5));
        Assert.Equal(before50, Names(rt, k.K50));
        Assert.Equal(splits501, Result(rt, "501").CourseSplits);

        // Reader Yönetimi → Kontrol Noktaları yoluyla yeni nokta: parkuru hiç kaydedilmemiş mesafe bile onu kendiliğinden almaz (kök neden)
        rt.Db.SaveCourse(k.K5.Id, []);                              // eski dosya gibi: 5K'nın parkur kaydı yok
        rt.Rebuild();
        Assert.True(rt.GetCourse(k.K5.Id).IsDefault);
        string[] default5 = Names(rt, k.K5);
        var added = rt.SavePoint(new TimingPoint(0, "Yeni TP", PointKind.Checkpoint, rt.Engine.Points.Max(p => p.SortOrder) + 1, 1000));
        Assert.False(rt.GetCourse(k.K5.Id).IsDefault);              // önce o anki parkuru sabitlendi
        Assert.Equal(default5, Names(rt, k.K5));
        Assert.DoesNotContain(added.Id, rt.Engine.GetCourseSlots(k.K5.Id).Select(s => s.Point.Id));
        Assert.DoesNotContain(added.Id, rt.Engine.GetCourseSlots(k.K10.Id).Select(s => s.Point.Id));
        Assert.DoesNotContain(added.Id, rt.Engine.GetCourseSlots(k.K50.Id).Select(s => s.Point.Id));

        // Noktanın km'sini değiştirmek de varsayılan parkurlu mesafeyi değiştirmez
        rt.Db.SaveCourse(k.K5.Id, []);
        rt.Rebuild();
        string[] default5b = Names(rt, k.K5);
        var u1 = rt.Engine.Points.Single(p => p.Name == "U1");
        rt.SavePoint(u1 with { DistanceM = 4900 });
        Assert.Equal(default5b, Names(rt, k.K5));
    }

    // ------------------------------------------------------------------ 4) Excel / PDF / CSV aynı kural

    private static Dictionary<string, List<string>> SheetHeaders(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var wb = XDocument.Load(zip.GetEntry("xl/workbook.xml")!.Open());
        var names = wb.Descendants(ns + "sheet").Select(s => s.Attribute("name")!.Value).ToList();
        var result = new Dictionary<string, List<string>>();
        for (int i = 0; i < names.Count; i++)
        {
            var sheet = XDocument.Load(zip.GetEntry($"xl/worksheets/sheet{i + 1}.xml")!.Open());
            var rows = sheet.Descendants(ns + "row").ToList();
            result[names[i]] = [.. rows[0].Descendants(ns + "t").Select(t => t.Value)];
            result[names[i] + "#rows"] = [.. rows.Skip(1).Select(r => string.Join("|", r.Descendants(ns + "t").Select(t => t.Value)))];
        }
        return result;
    }

    [Fact]
    public async Task Excel_PDF_ve_CSV_yalnizca_mesafenin_kendi_noktalarini_yazar()
    {
        await using var k = Kur();
        var rt = k.Rt;
        var ids = ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.All));

        // Sonuç tablosu (Excel ve PDF ortak): mesafe bölümleri, her biri kendi TP sütunlarıyla
        var table = ResultExporter.BuildTable(rt, ids);
        Assert.Equal(["10K", "5K", "50K"], table.Sections.Select(s => s.Distance));
        Assert.Equal(["CP1", "CP2"], table.Sections[0].CheckpointNames);
        Assert.Equal(["CP3"], table.Sections[1].CheckpointNames);
        Assert.Equal(10, table.Sections[2].CheckpointNames.Count);
        Assert.All(table.Sections, s => Assert.All(s.Rows, row => Assert.Equal(s.Header.Count, row.Length)));

        // Excel: mesafe başına sayfa
        string xlsx = k.Dir.File("sonuc.xlsx");
        Assert.Equal(5, ResultExporter.WriteXlsx(rt, xlsx, ids));
        var sheets = SheetHeaders(xlsx);
        Assert.Equal([.. ResultExporter.BaseHeader, "CP3", "Yarış Durumu"], sheets["5K"]);
        Assert.Equal([.. ResultExporter.BaseHeader, "CP1", "CP2", "Yarış Durumu"], sheets["10K"]);
        Assert.Equal(ResultExporter.BaseHeader.Count + 10 + 1, sheets["50K"].Count);
        Assert.DoesNotContain("CP2", sheets["5K"]);
        Assert.DoesNotContain("U1", sheets["10K"]);
        Assert.Contains(sheets["5K#rows"], r => r.Contains("|501|", StringComparison.Ordinal) && r.Contains(TimeFormat.Duration(TimeSpan.FromMinutes(15)), StringComparison.Ordinal));

        // Tek mesafe → tek sayfa
        string one = k.Dir.File("tek.xlsx");
        ResultExporter.WriteXlsx(rt, one, ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.Distance, k.K5.Id)));
        var single = SheetHeaders(one);
        Assert.Equal(2, single.Count);                                // başlık + satırlar
        Assert.Equal([.. ResultExporter.BaseHeader, "CP3", "Yarış Durumu"], single.First().Value);

        // PDF: yatayda her bölüm yalnızca kendi ara noktaları
        Assert.Equal(["CP3"], ResultExporter.PdfColumns(table.Sections[1], landscape: true).Select(c => c.Header).Intersect(["CP1", "CP2", "CP3", "U1"]));
        Assert.Equal(["CP1", "CP2"], ResultExporter.PdfColumns(table.Sections[0], landscape: true).Select(c => c.Header).Intersect(["CP1", "CP2", "CP3", "U1"]));
        Assert.DoesNotContain(ResultExporter.PdfColumns(table.Sections[1], landscape: false), c => c.Header is "CP1" or "CP2" or "CP3");
        string pdf = k.Dir.File("sonuc.pdf");
        Assert.Equal(5, ResultExporter.WritePdf(rt, pdf, ids, new PdfExportOptions(true, "Tüm yarış sonuçları", null, "")));
        Assert.True(new FileInfo(pdf).Length > 1000);

        // CSV: her mesafe kendi başlık satırıyla
        string csv = k.Dir.File("sonuc.csv");
        Assert.Equal(5, rt.ExportResultsCsv(csv));
        var headers = File.ReadAllLines(csv).Where(l => l.StartsWith("veri_sinifi;", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, headers.Count);
        Assert.Single(headers, h => h.Contains(";ara_CP3;", StringComparison.Ordinal) && !h.Contains("ara_CP2", StringComparison.Ordinal) && !h.Contains("ara_CP1", StringComparison.Ordinal));
        Assert.Single(headers, h => h.Contains(";ara_CP1;ara_CP2;", StringComparison.Ordinal) && !h.Contains("ara_CP3", StringComparison.Ordinal));
        string filtered = k.Dir.File("secim.xlsx");
        Assert.Equal(2, rt.ExportAthletes(filtered, [rt.Engine.FindByBib("501")!.Id, rt.Engine.FindByBib("1001")!.Id]));
        var fs = SheetHeaders(filtered);
        Assert.Contains("ara_CP3", fs["5K"]);
        Assert.DoesNotContain("ara_CP2", fs["5K"]);
    }

    // ------------------------------------------------------------------ 5) eski yarış içe aktarma

    private static void LegacyFolder(string folder)
    {
        string rd = Path.Combine(folder, "ReaderData");
        Directory.CreateDirectory(rd);
        // Her mesafenin kendi CheckPoints tanımı (Asya örneğindeki gibi 5K'da CP1 ve CP3, 10K'da CP1 ve CP2).
        File.WriteAllLines(Path.Combine(folder, "EventData.txt"),
        [
            "'Distance;Status;Mintime,Maxtime,Lapdistance;StartMats;NoLaps;LapTimeType;StartTimeInTicks;CheckPoints",
            $"10K;1;0,0,0;True;1;Cumulative;{Gun.Ticks};Start#CP1^2000#CP2^4000#Finish^10000",
            $"5K;1;0,0,0;True;1;Cumulative;{Gun.Ticks};Start#CP1^2000#CP3^3000#Finish^5000",
        ]);
        File.WriteAllLines(Path.Combine(folder, "Contestants.txt"),
        [
            "'Firstname;Middlename;Lastname;Bibnumber;Lapcorrection;Affiliation;Category;Distance;Email;Phone;ExtraInfo;State",
            "Test;;Bir;10;0;TUR;M;10K;;;Gender#Male;Normal",
            "Test;;İki;5;0;TUR;F;5K;;;Gender#Female;Normal",
        ]);
        File.WriteAllLines(Path.Combine(folder, "TagMap.txt"), ["Num,Tag", $"10,{Chip("10")}", $"5,{Chip("5")}"]);
        string L(string bib, TimeSpan t, string point) => IpicoLineBuilder.BuildTagLine(1, Chip(bib), 0, 1, Gun + t) + ";" + point;
        File.WriteAllLines(Path.Combine(rd, "Saha-FSLS.txt"),
        [
            L("10", TimeSpan.FromSeconds(10), "Start"), L("5", TimeSpan.FromSeconds(12), "Start"),
            L("10", TimeSpan.FromMinutes(9), "CP1"), L("5", TimeSpan.FromMinutes(10), "CP1"),
            L("10", TimeSpan.FromMinutes(18), "CP2"), L("5", TimeSpan.FromMinutes(15), "CP3"),
            L("5", TimeSpan.FromMinutes(27), "Finish"), L("10", TimeSpan.FromMinutes(45), "Finish"),
        ]);
        foreach (string f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(-5));
    }

    [Fact]
    public async Task Eski_yarista_her_mesafe_kendi_EventData_tanimiyla_kurulur_hatali_parkur_guvenle_duzeltilir_duzenleme_korunur()
    {
        using var dir = new TempDir();
        string folder = dir.File("YBT\\Eski32");
        LegacyFolder(folder);
        string db = Path.Combine(folder, RaceFolder.DbFileName);
        var report = EventRuntime.CreateFromLegacyFolder(folder, db, new AppLog(dir.File("l.log")), Quiet);
        foreach (string n in report.Notes) output.WriteLine(n);
        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("o.log")), Quiet);
        var k10 = rt.Engine.Races.Single(r => r.Name == "10K");
        var k5 = rt.Engine.Races.Single(r => r.Name == "5K");
        string fin = rt.MainFinish!.Name;

        // İçe aktarma: mesafeler birbirinden bağımsız, ReaderData noktaları diğer mesafeye eklenmez
        Assert.Equal(["Start", "CP1", "CP3", fin], Names(rt, k5));
        Assert.Equal(["Start", "CP1", "CP2", fin], Names(rt, k10));
        Assert.Empty(rt.AuditLegacyCourses());
        Assert.Equal(4, Result(rt, "5").CourseSplits!.Length);
        Assert.Equal(TimeSpan.FromMinutes(27), Result(rt, "5").GunTime);
        long raw = rt.Db.RawCount;

        // Önceki hatalı sürümlerin bıraktığı durum: 5K'nın parkuru kaydedilmemiş → organizasyonun noktalarıyla (CP2 dahil) kuruluyor
        rt.Db.SaveCourse(k5.Id, []);
        rt.Rebuild();
        Assert.Contains("CP2", Names(rt, k5));
        var finding = Assert.Single(rt.AuditLegacyCourses());
        Assert.True(finding.IsDefault);
        Assert.Equal(["CP2"], finding.Extra);
        Assert.NotNull(finding.Repair);
        Assert.Contains(RaceIntegrity.Run(rt).Findings, f => f.Stage == 7 && f.SafeFix && f.Detail.Contains("5K", StringComparison.Ordinal));
        Assert.Contains(rt.PlanRepairs(), p => p.StartsWith("5K:", StringComparison.Ordinal));

        // Kullanıcının 10K parkurunda yaptığı geçerli düzenleme (CP1 çıkarıldı) korunur
        var c10 = rt.GetCourse(k10.Id).Points;
        rt.SaveCourse(k10.Id, [.. c10.Where(e => e.Point.Name != "CP1").Select(e => new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM))]);
        Assert.Contains(rt.AuditLegacyCourses(), f => f.Race == "10K" && !f.IsDefault && f.Repair is null);

        // Güvenli düzeltme (yeniden işleme): yalnızca kaydı olmayan 5K özgün tanımına göre kaydedilir
        var processed = rt.ReprocessIfNeeded(force: true);
        Assert.NotNull(processed);
        foreach (string a in processed!.Applied) output.WriteLine(a);
        Assert.Contains(processed.Applied, a => a.StartsWith("5K:", StringComparison.Ordinal));
        Assert.Equal(["Start", "CP1", "CP3", fin], Names(rt, k5));
        Assert.False(rt.GetCourse(k5.Id).IsDefault);
        Assert.Equal(["Start", "CP2", fin], Names(rt, k10));             // kullanıcı düzenlemesi değişmedi
        Assert.Equal(raw, rt.Db.RawCount);                                // ham okuma silinmedi / eklenmedi
        Assert.Equal(TimeSpan.FromMinutes(27), Result(rt, "5").GunTime);
        Assert.Equal(4, Result(rt, "5").CourseSplits!.Length);
        Assert.DoesNotContain(rt.AuditLegacyCourses(), f => f.Race == "5K");
    }
}
