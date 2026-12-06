using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 15-B (sabit Finish yapılandırması): Finish her zaman ana bilgisayardır. Finish noktası her yarışta bulunur, silinemez,
/// türü değiştirilemez, başka nokta Finish yapılamaz; Finish reader'ı ana makine reader'ıdır. Tüm mesafeler aynı Finish reader'ını
/// kullanır; Gun / Mat Time sporcunun kendi mesafesinin startına göre hesaplanır (aynı halı Start + Finish dahil).
/// </summary>
public class Revizyon15BSabitFinishTests
{
    private static readonly DateTime Day = new(2026, 12, 6, 0, 0, 0);

    private static string Line(string chip, DateTime t) => IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, t);

    private static EventRuntime New(TempDir dir, string name, RuntimeOptions? options = null) =>
        EventRuntime.CreateNew(dir.File(name + ".tcc"), name, DataClass.Real, new AppLog(dir.File(name + ".log")), options ?? new RuntimeOptions());

    private static string Write(TempDir dir, string name, params string[] lines)
    {
        string path = dir.File(name);
        File.WriteAllLines(path, lines);
        return path;
    }

    [Fact]
    public async Task Yeni_yarista_ana_Finish_vardir_silinemez_ve_turu_degismez()
    {
        using var dir = new TempDir();
        await using var rt = New(dir, "f1");
        var finish = rt.MainFinish;
        Assert.NotNull(finish);
        Assert.Equal(PointKind.Finish, finish!.Kind);

        var del = Assert.Throws<InvalidOperationException>(() => rt.DeletePoint(finish.Id));
        Assert.Contains("silinemez", del.Message);
        var kind = Assert.Throws<InvalidOperationException>(() => rt.SavePoint(finish with { Kind = PointKind.Checkpoint }));
        Assert.Contains("türü değiştirilemez", kind.Message);
        Assert.Equal(PointKind.Finish, rt.Engine.Points.Single(p => p.Id == finish.Id).Kind);

        // Ad değişikliği ve diğer alanlar serbesttir; Finish olarak kalır.
        rt.SavePoint(finish with { Name = "FINISH" });
        Assert.Equal(("FINISH", PointKind.Finish), (rt.MainFinish!.Name, rt.MainFinish.Kind));
    }

    [Fact]
    public async Task Baska_nokta_Finish_yapilamaz_ve_parkur_yeni_Finish_olusturmaz()
    {
        using var dir = new TempDir();
        await using var rt = New(dir, "f2");
        var start = rt.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        var tp = rt.SavePoint(new TimingPoint(0, "5K", PointKind.Checkpoint, 2, 5000));
        int before = rt.Engine.Points.Count;

        Assert.Throws<InvalidOperationException>(() => rt.SavePoint(tp with { Kind = PointKind.Finish }));
        // Revizyon 31: ayrı Finish ölçüm noktası tanımlanabilir (Revizyon31FinishTests); ancak var olan bir Finish ile AYNI adda olamaz.
        Assert.Throws<InvalidOperationException>(() => rt.SavePoint(new TimingPoint(0, rt.MainFinish!.Name, PointKind.Finish, 9, 0)));
        Assert.Throws<InvalidOperationException>(() => rt.SavePoint(start with { Kind = PointKind.Finish }));

        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        // Revizyon 31: parkurun ORTASINDA yeni Finish noktası oluşturulamaz → reddedilir; hiçbir nokta oluşturulmaz, parkur yazılmaz.
        Assert.ThrowsAny<Exception>(() => rt.SaveCourse(race.Id,
            [new(start.Id, "Start", PointKind.Start, 0), new(0, "Finish B", PointKind.Finish, 5000), new(rt.MainFinish!.Id, "Finish", PointKind.Finish, 10000)]));
        // TP'yi Finish yapmak → reddedilir.
        Assert.Throws<InvalidOperationException>(() => rt.SaveCourse(race.Id,
            [new(start.Id, "Start", PointKind.Start, 0), new(tp.Id, "5K", PointKind.Finish, 10000)]));
        Assert.Equal(before, rt.Engine.Points.Count);
        Assert.Equal([rt.MainFinish!.Id], rt.GetCourse(race.Id).Points.Select(e => e.Point.Id)); // yeni mesafe: yalnızca Finish, değişmedi
        Assert.Equal(PointKind.Checkpoint, rt.Engine.Points.Single(p => p.Id == tp.Id).Kind);

        // Ana Finish ile parkur kaydedilir; Finish en sonda.
        var view = rt.SaveCourse(race.Id,
            [new(start.Id, "Start", PointKind.Start, 0), new(tp.Id, "5K", PointKind.Checkpoint, 5000), new(rt.MainFinish!.Id, "Finish", PointKind.Finish, 10000)]);
        Assert.Equal(rt.MainFinish.Id, view.Points[^1].Point.Id);
    }

    [Fact]
    public async Task Finish_noktasi_olmayan_eski_dosya_acilinca_Finish_eklenir_veriler_degismez()
    {
        using var dir = new TempDir();
        string path = dir.File("eski.tcc");
        using (var db = EventDatabase.Create(path, "Eski", DataClass.Real))
        {
            var s = db.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
            var k = db.SavePoint(new TimingPoint(0, "10K", PointKind.Checkpoint, 2, 10000));
            db.SaveReader(new ReaderConfig(0, "10K-1", "10.0.0.5", 10000, k.Id, false));
            var p = IpicoLineParser.Parse(Line("058000000001", Day.AddHours(9)));
            db.AppendReads([new RawRead(1, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, 1)]);
        }

        // Salt okunur açılışta hiçbir şey yazılmaz.
        await using (var ro = EventRuntime.Open(path, new AppLog(dir.File("ro.log")), new RuntimeOptions { ReadOnly = true }))
        {
            Assert.Null(ro.MainFinish);
        }

        long raw;
        int finishId;
        await using (var rt = EventRuntime.Open(path, new AppLog(dir.File("a.log")), new RuntimeOptions()))
        {
            var f = rt.MainFinish;
            Assert.NotNull(f);
            Assert.Equal("Finish", f!.Name);
            Assert.True(f.SortOrder > rt.Engine.Points.Where(p => p.Id != f.Id).Max(p => p.SortOrder)); // en sonda
            Assert.Equal(3, rt.Engine.Points.Count);
            Assert.Single(rt.Readers);
            raw = rt.Db.RawCount;
            finishId = f.Id;
            Assert.Equal(1, raw);
        }
        await using (var again = EventRuntime.Open(path, new AppLog(dir.File("b.log")), new RuntimeOptions()))
        {
            Assert.Equal(finishId, again.MainFinish!.Id);   // ikinci açılışta yeni Finish eklenmez
            Assert.Equal(3, again.Engine.Points.Count);
            Assert.Equal(raw, again.Db.RawCount);
        }
    }

    [Fact]
    public async Task Finish_readeri_ana_makine_readeridir()
    {
        using var dir = new TempDir();
        await using var rt = New(dir, "f4");
        var start = rt.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        var f = rt.SaveReader(new ReaderConfig(0, "Finish-1", "192.168.1.20", 10000, rt.MainFinish!.Id, false)).Config;
        var s = rt.SaveReader(new ReaderConfig(0, "Start-Saha", "10.0.0.50", 10000, start.Id, false, ComputerName: "Saha PC 1")).Config;
        Assert.True(rt.IsMainMachineReader(f));
        Assert.False(rt.IsMainMachineReader(s));
        // Reader IP ve bağlantı ayarları Finish için de değiştirilebilir.
        var moved = rt.SaveReader(f with { Host = "192.168.1.21", Port = 10200 }).Config;
        Assert.Equal(("192.168.1.21", 10200), (moved.Host, moved.Port));
        Assert.True(rt.IsMainMachineReader(moved));
    }

    [Fact]
    public async Task Ortak_Finish_readeri_5K_10K_21K_kendi_startlarina_gore_hesaplanir()
    {
        using var dir = new TempDir();
        await using var rt = New(dir, "f5");
        var start = rt.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        int startReader = rt.SaveReader(new ReaderConfig(0, "Start-Saha", "10.0.0.50", 10000, start.Id, false, ComputerName: "Saha PC 1")).Config.Id;
        int finishReader = rt.SaveReader(new ReaderConfig(0, "Finish-1", "192.168.1.20", 10000, rt.MainFinish!.Id, false)).Config.Id;

        (string Name, int M, DateTime Gun, string Chip)[] plan =
        [
            ("5K", 5000, Day.AddHours(9), "058000000501"),
            ("10K", 10000, Day.AddHours(9).AddMinutes(10), "058000001001"),
            ("21K", 21097, Day.AddHours(9).AddMinutes(20), "058000002101"),
        ];
        var ids = new Dictionary<string, int>();
        foreach (var (name, m, gun, chip) in plan)
        {
            var race = rt.SaveRace(new Race(0, name, 0, m, 1, null, 0));
            rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { GunTime = gun });
            rt.SaveAthlete(new Athlete(0, name, chip, "A", name, race.Id, "TUR", "", "K", "30-34", null));
            ids[name] = rt.Engine.Athletes.Single(a => a.Bib == name).Id;
        }
        TestEvents.AddStartToCourses(rt); // kullanıcı her mesafeye "Start Ekle" yaptı

        // Tek Finish reader'ı, üç mesafenin sporcuları aynı halıdan geçer.
        rt.ImportPassFile(Write(dir, "finish.txt",
            Line(plan[0].Chip, plan[0].Gun.AddMinutes(25)),
            Line(plan[1].Chip, plan[1].Gun.AddMinutes(45)),
            Line(plan[2].Chip, plan[2].Gun.AddMinutes(90))), finishReader);
        rt.ImportPassFile(Write(dir, "start.txt",
            Line(plan[0].Chip, plan[0].Gun.AddSeconds(10)),
            Line(plan[1].Chip, plan[1].Gun.AddSeconds(30)),
            Line(plan[2].Chip, plan[2].Gun.AddSeconds(60))), startReader);

        var r5 = rt.Engine.GetResult(ids["5K"])!;
        var r10 = rt.Engine.GetResult(ids["10K"])!;
        var r21 = rt.Engine.GetResult(ids["21K"])!;
        Assert.Equal((TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(25) - TimeSpan.FromSeconds(10)), (r5.GunTime!.Value, r5.MatTime!.Value));
        Assert.Equal((TimeSpan.FromMinutes(45), TimeSpan.FromMinutes(45) - TimeSpan.FromSeconds(30)), (r10.GunTime!.Value, r10.MatTime!.Value));
        Assert.Equal((TimeSpan.FromMinutes(90), TimeSpan.FromMinutes(89)), (r21.GunTime!.Value, r21.MatTime!.Value));
        foreach (var (name, _, _, _) in plan) Assert.Equal(1, rt.Engine.GetSummary(rt.Engine.Races.Single(r => r.Name == name).Id).Finished);
    }

    [Fact]
    public async Task Ortak_hali_Start_ve_Finish_iki_mesafe_ayni_Finish_readerinda_ayrilir()
    {
        using var dir = new TempDir();
        await using var rt = New(dir, "f6");
        int finishReader = rt.SaveReader(new ReaderConfig(0, "Finish-1", "192.168.1.20", 10000, rt.MainFinish!.Id, false)).Config.Id;
        var g5 = Day.AddHours(9);
        var g10 = Day.AddHours(9).AddMinutes(10);
        var r5 = rt.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 600, Layout: StartFinishLayout.Shared));
        var r10 = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 600, Layout: StartFinishLayout.Shared));
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == r5.Id) with { GunTime = g5 });
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == r10.Id) with { GunTime = g10 });
        rt.SaveAthlete(new Athlete(0, "5", "058000000005", "A", "B", r5.Id, "TUR", "", "K", "30-34", null));
        rt.SaveAthlete(new Athlete(0, "10", "058000000010", "C", "D", r10.Id, "TUR", "", "E", "30-34", null));

        // Aynı halı: 5K sporcusu 10K startı sırasında (09:10) halıdan geçmez; her sporcu kendi startında ve finishinde geçer.
        rt.ImportPassFile(Write(dir, "hali.txt",
            Line("058000000005", g5.AddSeconds(15)), Line("058000000010", g10.AddSeconds(20)),
            Line("058000000005", g5.AddMinutes(24)), Line("058000000010", g10.AddMinutes(45))), finishReader);

        var a5 = rt.Engine.GetResult(rt.Engine.Athletes.Single(a => a.Bib == "5").Id)!;
        var a10 = rt.Engine.GetResult(rt.Engine.Athletes.Single(a => a.Bib == "10").Id)!;
        Assert.Equal((TimeSpan.FromMinutes(24), TimeSpan.FromMinutes(24) - TimeSpan.FromSeconds(15)), (a5.GunTime!.Value, a5.MatTime!.Value));
        Assert.Equal((TimeSpan.FromMinutes(45), TimeSpan.FromMinutes(45) - TimeSpan.FromSeconds(20)), (a10.GunTime!.Value, a10.MatTime!.Value));
    }
}
