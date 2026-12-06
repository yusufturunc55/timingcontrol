using System.Globalization;
using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 43-C: metre bazlı mesafe girişi (MetreInput, ondalıklı metre saklama, parkur metre kuralları) ve zorunlu kurulum denetimi
/// (eksik / hatalı bilgiyle kurulum tamamlanamaz). SENTETİK yarışlar; mesafe adları ve metreler yalnızca test kurgusudur, programda sabit kodlanmaz.
/// </summary>
public class Revizyon43CMetreKurulumTests
{
    private static RuntimeOptions Options() => new() { FolderServices = false };

    private static string Chip(int n) => "0581" + n.ToString("D8");

    private static EventRuntime NewSetupRace(TempDir dir)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R43C Test", DataClass.Real, new AppLog(dir.File("log")), Options());
        rt.SaveRaceInfo("R43C Test", new DateTime(2027, 4, 25), "Test");
        rt.BeginSetup();
        return rt;
    }

    private static void AddAthletes(EventRuntime rt, string race, int from, int count, bool chips = true)
    {
        var list = new List<ImportedAthlete>();
        for (int i = from; i < from + count; i++) list.Add(new ImportedAthlete(i.ToString(), chips ? Chip(i) : "", "A" + i, "S", race, "TUR", "", "E", "30-34"));
        rt.ImportAthletes(list);
    }

    /// <summary>Kurulumu tamamlanabilir hale getirir: ana Finish'e (bağlı olmayan) reader kaydı + "ödül yok" seçimi.</summary>
    private static void CompleteRequirements(EventRuntime rt)
    {
        if (rt.Readers.All(r => r.Config.PointId != rt.MainFinish!.Id))
        {
            rt.SaveReader(new ReaderConfig(0, "Finish 1", "192.0.2.50", 10000, rt.MainFinish!.Id, false));
        }
        foreach (var r in rt.Engine.Races) rt.SaveAwardRules(new AwardRules(r.Id, 0, 0, 0, 0, 0, 0));
    }

    private static string Blocking(SetupSummary s) => string.Join("; ", s.Blocking.Select(b => b.Title + ": " + b.Detail));

    // ===================================================================== MetreInput

    [Theory]
    [InlineData("350", 350)]
    [InlineData("750", 750)]
    [InlineData("1500", 1500)]
    [InlineData("5000", 5000)]
    [InlineData("10000", 10000)]
    [InlineData("21097,5", 21097.5)]
    [InlineData("21097.5", 21097.5)]
    [InlineData("21 097,5 m", 21097.5)]
    [InlineData("42195", 42195)]
    [InlineData("42195 m", 42195)]
    [InlineData("42,195", 42.195)]
    [InlineData("", 0)]
    public void Metre_girisi_okunur(string text, double expected)
    {
        Assert.True(MetreInput.TryParse(text, out double m), text);
        Assert.Equal(expected, m, 6);
    }

    [Theory]
    [InlineData("-5000")]
    [InlineData("abc")]
    [InlineData("5km")]
    [InlineData("21.097,5")]   // iki ayırıcı
    [InlineData("10.000")]     // belirsiz: 10 bin m mi 10 m mi
    [InlineData("42.195")]     // belirsiz
    [InlineData("1,2345")]     // 3'ten fazla ondalık
    [InlineData("2000000")]    // üst sınır
    public void Hatali_ya_da_belirsiz_metre_reddedilir(string text)
    {
        Assert.False(MetreInput.TryParse(text, out _), text);
    }

    [Fact]
    public void Parkur_uzunlugu_denetimi_km_ile_karistirmayi_yakalar()
    {
        Assert.NotNull(MetreInput.CheckRaceLength(0, required: true));
        Assert.Null(MetreInput.CheckRaceLength(0, required: false));
        Assert.Contains("METRE", MetreInput.CheckRaceLength(42.195, required: true));
        Assert.Null(MetreInput.CheckRaceLength(350, required: true));
        Assert.Null(MetreInput.CheckRaceLength(21097.5, required: true));
    }

    [Fact]
    public void Metin_geri_okunabilir_ve_kulturden_bagimsizdir()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            foreach (var culture in new[] { "tr-TR", "en-US", "de-DE" })
            {
                CultureInfo.CurrentCulture = new CultureInfo(culture);
                foreach (double m in new[] { 350, 21097.5, 42195, 1234.125 })
                {
                    string text = MetreInput.Text(m);
                    Assert.True(MetreInput.TryParse(text, out double back), $"{culture}: {text}");
                    Assert.Equal(m, back, 6);
                }
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = old;
        }
        Assert.Equal("", MetreInput.Text(0));
        Assert.Equal("—", MetreInput.Display(0));
    }

    // ===================================================================== parkurlar: çocuk koşusu, 5K, 10K, yarı maraton, maraton

    public static TheoryData<string, double, double[]> Parkurlar => new()
    {
        { "Çocuk 350", 350, [] },
        { "Çocuk 750", 750, [] },
        { "5K", 5000, [2500] },
        { "10K", 10000, [5000] },
        { "21K", 21097.5, [5000, 10000, 15000, 20000] },
        { "42K", 42195, [5000, 10000, 21097.5, 30000, 40000] },
    };

    [Theory]
    [MemberData(nameof(Parkurlar))]
    public async Task Metre_parkur_kaydedilir_yeniden_acilinca_degismez_ve_kurulum_tamamlanir(string name, double length, double[] tps)
    {
        using var dir = new TempDir();
        string path = dir.File(RaceFolder.DbFileName);
        int raceId;
        await using (var rt = NewSetupRace(dir))
        {
            var race = rt.SaveRace(new Race(0, name, 1, length, 1, null, 0));
            raceId = race.Id;
            var items = new List<CourseEditItem> { new(0, "Start", PointKind.Start, 0) };
            for (int i = 0; i < tps.Length; i++) items.Add(new CourseEditItem(0, $"TP{i + 1}", PointKind.Checkpoint, tps[i]));
            items.Add(new CourseEditItem(rt.MainFinish!.Id, rt.MainFinish.Name, PointKind.Finish, length));
            Assert.Null(rt.ValidateDistanceCourse(race.Id, items, length));
            rt.SaveCourse(race.Id, items);
            AddAthletes(rt, name, 1, 5);
            // Parkurdaki her noktaya (çevrimdışı) reader kaydı: bağlantı zorunlu değil, kayıt zorunlu.
            // Revizyon 44: her reader bir bilgisayarda; aynı bilgisayarda IP:port tekil.
            var field = rt.SaveComputer(new ComputerRecord(0, "SAHA-PC", "", "192.0.2.60", 1, 0));
            int port = 10001;
            foreach (var e in rt.GetCourse(race.Id).Points.Where(e => e.Point.Kind != PointKind.Finish))
            {
                rt.AddReaderAt(field.Id, e.Point.Id, e.Point.Name + " R01", "192.0.2.51", port++);
            }
            CompleteRequirements(rt);
            Assert.Null(rt.DistanceSetupProblem(race.Id));
            var s = rt.GetSetupSummary();
            Assert.True(s.CanComplete, Blocking(s));
            rt.CompleteSetup();
        }
        await using var again = EventRuntime.Open(path, new AppLog(dir.File("log2")), Options());
        var reopened = again.Engine.Races.Single(r => r.Id == raceId);
        Assert.Equal(length, reopened.DistanceM);            // ondalıklı metre kayıpsız
        var course = again.GetCourse(raceId).Points;
        Assert.Equal(0, course[0].DistanceM);
        Assert.Equal(tps, course.Where(e => e.Point.Kind == PointKind.Checkpoint).Select(e => e.DistanceM).ToArray());
        Assert.Equal(length, course[^1].DistanceM);
        Assert.Null(again.DistanceSetupProblem(raceId));
    }

    [Fact]
    public async Task Mevcut_tam_sayi_uzunluklar_degismez()
    {
        using var dir = new TempDir();
        string path = dir.File(RaceFolder.DbFileName);
        await using (var rt = EventRuntime.CreateNew(path, "Eski", DataClass.Real, new AppLog(dir.File("log")), Options()))
        {
            rt.SaveRace(new Race(0, "42K", 1, 42195, 1, null, 0));
            rt.SaveRace(new Race(0, "10K", 2, 10000, 1, null, 0));
        }
        await using var again = EventRuntime.Open(path, new AppLog(dir.File("log2")), Options());
        Assert.Equal(42195, again.Engine.Races.Single(r => r.Name == "42K").DistanceM);
        Assert.Equal(10000, again.Engine.Races.Single(r => r.Name == "10K").DistanceM);
        Assert.Equal("42195", MetreInput.Text(42195));
    }

    // ===================================================================== parkur metre kuralları

    [Fact]
    public async Task Parkur_metre_kurallari_hatali_degerleri_engeller()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var f = rt.MainFinish!;
        CourseEditItem Start(double m) => new(0, "Start", PointKind.Start, m);
        CourseEditItem Tp(string n, double m) => new(0, n, PointKind.Checkpoint, m);
        CourseEditItem Fin(double m) => new(f.Id, f.Name, PointKind.Finish, m);

        Assert.Null(rt.ValidateDistanceCourse(race.Id, [Start(0), Tp("TP1", 2500.5), Tp("TP2", 7500), Fin(10000)], 10000));
        Assert.Contains("0 m", rt.ValidateDistanceCourse(race.Id, [Start(100), Fin(10000)], 10000));                        // Start = 0
        Assert.Contains("eşit olmalı", rt.ValidateDistanceCourse(race.Id, [Start(0), Fin(9000)], 10000));                   // Finish = uzunluk
        Assert.Contains("aşamaz", rt.ValidateDistanceCourse(race.Id, [Start(0), Tp("TP1", 10500), Fin(10000)], 10000));     // TP ≤ uzunluk
        Assert.Contains("önceki", rt.ValidateDistanceCourse(race.Id, [Start(0), Tp("TP1", 7500), Tp("TP2", 2500), Fin(10000)], 10000)); // sıra
        Assert.NotNull(rt.ValidateDistanceCourse(race.Id, [Start(0), Tp("TP1", 0), Fin(10000)], 10000));                   // TP metresi zorunlu
        Assert.Contains("negatif", rt.ValidateDistanceCourse(race.Id, [Start(0), Tp("TP1", -5), Fin(10000)], 10000));
    }

    // ===================================================================== zorunlu kurulum denetimi

    [Fact]
    public async Task Eksiksiz_cevrimdisi_kurulum_tamamlanir()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        rt.SaveRace(new Race(0, "5K", 1, 5000, 1, null, 0));
        AddAthletes(rt, "5K", 1, 10);
        CompleteRequirements(rt);
        var s = rt.GetSetupSummary();
        Assert.True(s.Offline);                       // reader bağlı değil: hata değil
        Assert.True(s.CanComplete, Blocking(s));
    }

    [Fact]
    public async Task StartList_yoksa_kurulum_ilerlemez()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        var s = rt.GetSetupSummary();
        Assert.Equal(SetupStatus.NotConfigured, s.Of(SetupStep.StartList).Status);
        Assert.Contains(s.Blocking, b => b.Step == SetupStep.StartList);
        Assert.Contains(s.Blocking, b => b.Step == SetupStep.Distances);
        Assert.False(s.CanComplete);
        Assert.Throws<InvalidOperationException>(() => rt.CompleteSetup());
    }

    [Fact]
    public async Task Chip_eslesmesi_olmayan_sporcu_kurulumu_engeller()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        rt.SaveRace(new Race(0, "5K", 1, 5000, 1, null, 0));
        AddAthletes(rt, "5K", 1, 5);
        AddAthletes(rt, "5K", 6, 2, chips: false);
        CompleteRequirements(rt);
        var s = rt.GetSetupSummary();
        var item = s.Of(SetupStep.StartList);
        Assert.Equal(SetupStatus.Missing, item.Status);
        Assert.True(item.Critical);
        Assert.Contains("chip", item.Detail);
        Assert.False(s.CanComplete);
    }

    [Fact]
    public async Task Uzunlugu_girilmemis_ya_da_hatali_parkur_kurulumu_engeller()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        var race = rt.SaveRace(new Race(0, "Fun Run", 1, 0, 1, null, 0));    // addan uzunluk çıkmaz → 0
        AddAthletes(rt, "Fun Run", 1, 3);
        CompleteRequirements(rt);
        var s = rt.GetSetupSummary();
        Assert.Equal(SetupStatus.Missing, s.Of(SetupStep.Distances).Status);
        Assert.False(s.CanComplete);
        Assert.NotNull(rt.DistanceSetupProblem(race.Id));

        rt.SaveRace(race with { DistanceM = 42.195 });                         // km ile karıştırılmış
        Assert.Contains("METRE", rt.DistanceSetupProblem(race.Id));
        Assert.False(rt.GetSetupSummary().CanComplete);

        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { DistanceM = 3000 });
        Assert.Null(rt.DistanceSetupProblem(race.Id));
        Assert.True(rt.GetSetupSummary().CanComplete, Blocking(rt.GetSetupSummary()));
    }

    [Fact]
    public async Task Parkur_noktasi_reader_kaydi_olmadan_kurulum_tamamlanmaz()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        rt.SaveCourse(race.Id, [new(0, "TP5", PointKind.Checkpoint, 5000), new(rt.MainFinish!.Id, rt.MainFinish.Name, PointKind.Finish, 10000)]);
        AddAthletes(rt, "10K", 1, 3);
        CompleteRequirements(rt);                         // yalnızca Finish'in reader'ı var
        var s = rt.GetSetupSummary();
        Assert.Equal(SetupStatus.Missing, s.Of(SetupStep.Readers).Status);
        Assert.Contains("TP5", s.Of(SetupStep.Readers).Detail);
        Assert.False(s.CanComplete);
        var tp = rt.GetCourse(race.Id).Points.Single(e => e.Point.Kind == PointKind.Checkpoint).Point;
        var pc = rt.SaveComputer(new ComputerRecord(0, "TP-PC", "", "", 1, 0));
        rt.AddReaderAt(pc.Id, tp.Id, "TP5", "192.0.2.52", 10000);
        Assert.True(rt.GetSetupSummary().CanComplete, Blocking(rt.GetSetupSummary()));
    }

    [Fact]
    public async Task Odul_secimi_yapilmadan_kurulum_tamamlanmaz_odul_yok_acik_secimdir()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        var race = rt.SaveRace(new Race(0, "5K", 1, 5000, 1, null, 0));
        AddAthletes(rt, "5K", 1, 3);
        rt.SaveReader(new ReaderConfig(0, "Finish 1", "192.0.2.50", 10000, rt.MainFinish!.Id, false));
        var s = rt.GetSetupSummary();
        Assert.Equal(SetupStatus.Missing, s.Of(SetupStep.Awards).Status);
        Assert.Contains("Ödül yok", s.Of(SetupStep.Awards).Detail);
        Assert.False(s.CanComplete);
        rt.SaveAwardRules(new AwardRules(race.Id, 0, 0, 0, 0, 0, 0));
        Assert.Equal(SetupStatus.Done, rt.GetSetupSummary().Of(SetupStep.Awards).Status);
        Assert.True(rt.GetSetupSummary().CanComplete);
    }

    [Fact]
    public async Task Onceki_adim_bozulunca_kurulum_yeniden_engellenir()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        var race = rt.SaveRace(new Race(0, "5K", 1, 5000, 1, null, 0));
        AddAthletes(rt, "5K", 1, 3);
        CompleteRequirements(rt);
        Assert.True(rt.GetSetupSummary().CanComplete);
        // Uzunluk değişti ama parkur kaydı eski Finish metresinde kaldı → sonraki adımlar yeniden denetlenir.
        rt.SaveCourse(race.Id, [new(rt.MainFinish!.Id, rt.MainFinish.Name, PointKind.Finish, 5000)]);
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { DistanceM = 6000 });
        var problem = rt.DistanceSetupProblem(race.Id);
        if (problem is not null)
        {
            Assert.False(rt.GetSetupSummary().CanComplete);
            Assert.Contains(rt.GetSetupSummary().Blocking, b => b.Step == SetupStep.Distances);
        }
        else
        {
            // Motor Finish metresini uzunlukla birlikte güncelliyorsa parkur tutarlı kalır.
            Assert.Equal(6000, rt.GetCourse(race.Id).Points[^1].DistanceM);
        }
    }

    // ===================================================================== oransal Toplu Derece / tahmin: ondalıklı metre

    [Fact]
    public void Oransal_tahmin_ondalikli_metreyle_dogru_hesaplanir()
    {
        var t0 = new DateTime(2027, 4, 25, 8, 0, 0);
        var slots = new List<CourseSlot>
        {
            new(1, "Start", PointKind.Start, 0, t0),
            new(2, "TP", PointKind.Checkpoint, 10548.75, null),
            new(3, "Finish", PointKind.Finish, 21097.5, t0.AddHours(2)),
        };
        var r = PassInterpolator.Estimate(slots, 1);
        Assert.True(r.Ok, r.Reason);
        Assert.Equal(t0.AddHours(1), r.Time);

        var marathon = new List<CourseSlot>
        {
            new(1, "Start", PointKind.Start, 0, t0),
            new(2, "Yarı", PointKind.Checkpoint, 21097.5, null),
            new(3, "Finish", PointKind.Finish, 42195, t0.AddHours(4)),
        };
        Assert.Equal(t0.AddHours(2), PassInterpolator.Estimate(marathon, 1).Time);
    }
}
