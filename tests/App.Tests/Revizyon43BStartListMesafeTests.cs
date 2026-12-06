using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 43-B: mesafeler yalnızca StartList'in mesafe bilgisinden oluşur. SENTETİK veriler; mesafe adları yalnızca test kurgusudur
/// (programda sabit kodlanmaz). Denetlenen: addan kesin uzunluk kuralı, hatalı / boş değerin mesafe oluşturmaması ve bildirilmesi,
/// StartList'siz ve uzunluğu doğrulanmamış mesafede kurulumun tamamlanamaması, yeniden yüklemede parkur / reader / ham okumanın korunması.
/// </summary>
public class Revizyon43BStartListMesafeTests
{
    private static readonly DateTime Gun = new(2027, 4, 25, 9, 0, 0);

    private static string Chip(int n) => "0581" + (440000 + n).ToString("D8");

    private static EventRuntime NewSetupRace(TempDir dir)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R43B", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions { FolderServices = false });
        rt.SaveRaceInfo("R43B", new DateTime(2027, 4, 25), "");
        rt.BeginSetup();
        return rt;
    }

    private static void Load(EventRuntime rt, Func<int, string> distance, int count = 20)
    {
        var rows = Enumerable.Range(1, count)
            .Select(n => new SheetAthlete(n + 1, n.ToString(), "A" + n, "S" + n, n % 2 == 0 ? "K" : "E", "", "40-44", distance(n), "TUR", "", Chip(n)))
            .ToList();
        rt.ApplyAthleteMatch(rt.PlanAthleteMatch(rows));
    }

    private static Race RaceOf(EventRuntime rt, string name) => rt.Engine.Races.Single(r => r.Name == name);

    [Theory]
    [InlineData("10K", 10000)]
    [InlineData("5 km", 5000)]
    [InlineData("15,5K", 15500)]
    [InlineData("21.1 KM", 21100)]
    [InlineData(" 42,195 k ", 42195)]
    public void Addan_kesin_uzunluk_yalnizca_sayi_ve_km_birimiyle(string name, int meters)
    {
        Assert.True(StartListDistance.TryExactMeters(name, out int m));
        Assert.Equal(meters, m);
    }

    [Theory]
    [InlineData("Maraton")]
    [InlineData("Half Marathon")]
    [InlineData("10M")]          // mil olabilir: uzunluk uydurulmaz
    [InlineData("10K Elite")]
    [InlineData("Trail 7,5")]
    [InlineData("0K")]
    [InlineData("")]
    public void Addan_uzunluk_cikarilamayan_adlar_dogrulanir(string name)
    {
        Assert.False(StartListDistance.TryExactMeters(name, out int m));
        Assert.Equal(0, m);
    }

    [Theory]
    [InlineData("", DistanceValueKind.Empty)]
    [InlineData("   ", DistanceValueKind.Empty)]
    [InlineData("#N/A", DistanceValueKind.Invalid)]
    [InlineData("#REF!", DistanceValueKind.Invalid)]
    [InlineData("-", DistanceValueKind.Invalid)]
    [InlineData("?", DistanceValueKind.Invalid)]
    [InlineData("10K", DistanceValueKind.Valid)]
    [InlineData("Maraton", DistanceValueKind.Valid)]
    public void Mesafe_degeri_siniflandirilir(string value, DistanceValueKind kind) => Assert.Equal(kind, StartListDistance.Classify(value));

    [Fact]
    public async Task StartList_yuklenmeden_mesafe_adimi_tamamlanmis_gorunmez()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        var item = rt.GetSetupSummary().Of(SetupStep.Distances);
        Assert.Equal(SetupStatus.NotConfigured, item.Status);
        Assert.True(item.Critical);
        Assert.Contains("StartList yüklenmedi", item.Detail);
        Assert.Contains(rt.GetSetupSummary().Blocking, b => b.Step == SetupStep.Distances);
    }

    [Fact]
    public async Task StartList_yalnizca_gecerli_mesafeleri_olusturur_hatali_ve_bos_bildirilir()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        Load(rt, n => n <= 6 ? "5K" : n <= 12 ? "10K" : n <= 15 ? "Maraton" : n <= 17 ? "#N/A" : n == 18 ? "-" : "");

        Assert.Equal(["10K", "5K", "Maraton"], rt.Engine.Races.Select(r => r.Name).Order(StringComparer.Ordinal));
        Assert.Equal(5000, RaceOf(rt, "5K").DistanceM);
        Assert.Equal(10000, RaceOf(rt, "10K").DistanceM);
        Assert.Equal(0, RaceOf(rt, "Maraton").DistanceM);                                 // addan çıkarılamadı → doğrulanacak
        Assert.Equal(6, rt.Engine.Athletes.Count(a => a.RaceId == RaceOf(rt, "5K").Id));   // aynı mesafedeki sporcular tek mesafe altında
        Assert.Equal(5, rt.Engine.Athletes.Count(a => a.RaceId == Race.Unassigned));      // hatalı / boş → mesafesiz (silinmez)
        foreach (var r in rt.Engine.Races)
        {
            var course = rt.GetCourse(r.Id).Points;
            Assert.Equal([PointKind.Finish], course.Select(e => e.Point.Kind));            // yalnızca Finish; Start / TP kendiliğinden yok
            Assert.Equal(r.DistanceM, course[0].DistanceM);
        }

        var issues = rt.GetStartListDistanceIssues();
        Assert.Equal(2, issues.EmptyRows);
        Assert.Equal(["19", "20"], issues.EmptyBibs);
        Assert.Equal(2, issues.Invalid.Count);
        Assert.Contains(issues.Invalid, i => i is { Value: "#N/A", Rows: 2 } && i.Bibs.SequenceEqual(["16", "17"]));
        Assert.Contains(issues.Invalid, i => i is { Value: "-", Rows: 1 });
        Assert.Contains("#N/A", issues.Text());

        var item = rt.GetSetupSummary().Of(SetupStep.Distances);
        Assert.Equal(SetupStatus.Missing, item.Status);                                    // Maraton uzunluğu doğrulanmadı
        Assert.True(item.Critical);
        Assert.Contains("Maraton", item.Detail);
        Assert.Contains("#N/A", item.Detail);
        Assert.False(rt.GetSetupSummary().CanComplete);

        rt.SaveRace(RaceOf(rt, "Maraton") with { DistanceM = 42195 });                    // kullanıcı Düzenle'de doğrular
        Assert.NotEqual(SetupStatus.Missing, rt.GetSetupSummary().Of(SetupStep.Distances).Status);
    }

    [Fact]
    public async Task Gecerli_mesafesi_olmayan_StartList_mesafe_olusturmaz()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        Load(rt, n => n % 2 == 0 ? "#N/A" : "", 6);
        Assert.Empty(rt.Engine.Races);
        Assert.Equal(6, rt.Engine.Athletes.Count);
        var item = rt.GetSetupSummary().Of(SetupStep.Distances);
        Assert.Equal(SetupStatus.NotConfigured, item.Status);
        Assert.Contains("geçerli mesafe bilgisi yok", item.Detail);
    }

    [Fact]
    public async Task StartList_guncellenince_sayilar_guncellenir_parkur_reader_ve_ham_okuma_korunur()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        Load(rt, n => n <= 10 ? "10K" : n <= 18 ? "Maraton" : "#N/A");
        var k10 = RaceOf(rt, "10K");
        var mar = rt.SaveRace(RaceOf(rt, "Maraton") with { DistanceM = 42195 });
        var start = rt.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        rt.SaveCourse(k10.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "KM5", PointKind.Checkpoint, 5000),
            new CourseEditItem(rt.MainFinish!.Id, rt.MainFinish.Name, PointKind.Finish, 10000)]);
        int reader = rt.SaveReader(new ReaderConfig(0, "Start 1", "192.0.2.11", 10000, start.Id, false)).Config.Id;
        rt.SaveRace(RaceOf(rt, "10K") with { GunTime = Gun });
        string file = dir.File("start.txt");
        File.WriteAllLines(file, [IpicoLineBuilder.BuildTagLine(0, Chip(1), 0, 1, Gun.AddSeconds(5))]);
        rt.ImportPassFile(file, reader);
        long raw = rt.Db.RawCount;
        var course10 = rt.GetCourse(k10.Id).Points.Select(e => (e.Point.Id, e.DistanceM)).ToList();
        var courseMar = rt.GetCourse(mar.Id).Points.Select(e => (e.Point.Id, e.DistanceM)).ToList();

        // Güncel liste: 1–4 Maraton'a geçti, hatalı satırlar düzeltildi (10K), yeni sporcular 21–22 (10K).
        Load(rt, n => n <= 4 ? "Maraton" : n <= 10 ? "10K" : n <= 18 ? "Maraton" : "10K", 22);

        Assert.Equal(["10K", "Maraton"], rt.Engine.Races.Select(r => r.Name).Order(StringComparer.Ordinal));
        Assert.Equal(10, rt.Engine.Athletes.Count(a => a.RaceId == k10.Id));
        Assert.Equal(12, rt.Engine.Athletes.Count(a => a.RaceId == mar.Id));
        Assert.False(rt.GetStartListDistanceIssues().Any);                                // sorun düzeldi → bildirim kalktı
        Assert.Equal(course10, rt.GetCourse(k10.Id).Points.Select(e => (e.Point.Id, e.DistanceM)));
        Assert.Equal(courseMar, rt.GetCourse(mar.Id).Points.Select(e => (e.Point.Id, e.DistanceM)));
        Assert.Equal(42195, RaceOf(rt, "Maraton").DistanceM);                             // doğrulanmış uzunluk korunur
        Assert.Equal(Gun, RaceOf(rt, "10K").GunTime);                                    // resmi start korunur
        Assert.Equal(raw, rt.Db.RawCount);                                                // ham okuma korunur
        Assert.Single(rt.Readers);
    }

    [Fact]
    public async Task Startlistte_olmayan_mesafe_kendiliginden_silinmez()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        Load(rt, n => n <= 10 ? "5K" : "10K");
        var k10 = RaceOf(rt, "10K");
        Load(rt, _ => "5K");
        // Silme kullanıcı kararıdır (Mesafe Yönetimi, uyarıyla); parkur ve geçiş kayıtları kaybolmasın diye kendiliğinden silinmez.
        Assert.Contains(rt.Engine.Races, r => r.Id == k10.Id);
        Assert.Equal(0, rt.Engine.Athletes.Count(a => a.RaceId == k10.Id));
        Assert.Equal(20, rt.Engine.Athletes.Count(a => a.RaceId == RaceOf(rt, "5K").Id));
    }

    [Fact]
    public async Task Onceki_yaristaki_mesafe_yeni_yarisa_gelmez()
    {
        using var dirA = new TempDir();
        using var dirB = new TempDir();
        await using (var a = NewSetupRace(dirA)) Load(a, _ => "Maraton");
        await using var b = NewSetupRace(dirB);
        Load(b, _ => "10K");
        Assert.Equal(["10K"], b.Engine.Races.Select(r => r.Name));
    }

    [Fact]
    public async Task Eski_CSV_iceri_aktarmada_hatali_deger_mesafe_olusturmaz()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        rt.ImportAthletes([new ImportedAthlete("1", Chip(1), "A", "B", "#N/A", "TUR", "", "E", "30-34"),
                           new ImportedAthlete("2", Chip(2), "C", "D", "21K", "TUR", "", "K", "30-34")]);
        Assert.Equal(["21K"], rt.Engine.Races.Select(r => r.Name));
        Assert.Equal(21000, rt.Engine.Races.Single().DistanceM);
        Assert.Equal(Race.Unassigned, rt.Engine.Athletes.Single(a => a.Bib == "1").RaceId);
    }
}
