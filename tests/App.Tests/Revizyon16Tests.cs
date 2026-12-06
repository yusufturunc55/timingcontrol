using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 16: mesafe bazlı bağımsız kontrol noktaları. Her mesafenin Start ve TP noktaları kendine aittir; bir mesafeye eklenen,
/// düzenlenen ya da çıkarılan nokta diğer mesafeleri etkilemez. Aynı reader'ın başka mesafede TP olarak kullanılması yalnızca elle
/// (PointId ile) olur. Geçiş süreleri ve sayaçlar sporcunun kendi mesafesinin parkuruna göredir. Değişiklikler kalıcıdır.
/// </summary>
public class Revizyon16Tests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);

    private static string Line(string chip, DateTime t) => IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, t);

    private static string Write(TempDir dir, string name, params string[] lines)
    {
        string path = dir.File(name);
        File.WriteAllLines(path, lines);
        return path;
    }

    private static IReadOnlyList<CourseEditItem> Items(CourseView c) =>
        [.. c.Points.Select(e => new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM))];

    private static string Describe(CourseView c) => string.Join(" | ", c.Points.Select(e => $"{e.Point.Id}:{e.Point.Name}:{e.Point.Kind}:{e.DistanceM}"));

    /// <summary>5K, 10K ve 21K; 10K ve 21K'nın kendi Start ve TP'leri var.</summary>
    private static (Race K5, Race K10, Race K21) ThreeDistances(EventRuntime rt)
    {
        var k5 = rt.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 0));
        var k10 = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        var k21 = rt.SaveRace(new Race(0, "21K", 0, 21097, 1, null, 0));
        int fin = rt.MainFinish!.Id;
        rt.SaveCourse(k10.Id, [new(0, "Start", PointKind.Start, 0), new(0, "5K", PointKind.Checkpoint, 5000), new(fin, "Finish", PointKind.Finish, 10000)]);
        rt.SaveCourse(k21.Id, [new(0, "Start", PointKind.Start, 0), new(0, "10K", PointKind.Checkpoint, 10000), new(fin, "Finish", PointKind.Finish, 21097)]);
        return (k5, k10, k21);
    }

    [Fact]
    public async Task FiveK_mesafesine_eklenen_TP_10K_ve_21K_mesafelerine_yansimaz_ve_kalicidir()
    {
        using var dir = new TempDir();
        string path = dir.File("r16a.tcc");
        int k5Id, k10Id, k21Id;
        string before10, before21;
        await using (var rt = EventRuntime.CreateNew(path, "r16a", DataClass.Real, new AppLog(dir.File("a.log")), new RuntimeOptions()))
        {
            var (k5, k10, k21) = ThreeDistances(rt);
            (k5Id, k10Id, k21Id) = (k5.Id, k10.Id, k21.Id);
            before10 = Describe(rt.GetCourse(k10Id));
            before21 = Describe(rt.GetCourse(k21Id));
            int pointsBefore = rt.Engine.Points.Count;

            // 5K'ya Start + "2,5K" TP (adı ve km'si elle). Aynı adlı "Start" 10K / 21K'nın Start'ı DEĞİLDİR.
            rt.SaveCourse(k5Id, [new(0, "Start", PointKind.Start, 0), new(0, "2,5K", PointKind.Checkpoint, 2500), new(rt.MainFinish!.Id, "Finish", PointKind.Finish, 5000)]);

            var c5 = rt.GetCourse(k5Id);
            Assert.Equal(["Start", "2,5K", "Finish"], c5.Points.Select(e => e.Point.Name));
            Assert.Equal(pointsBefore + 2, rt.Engine.Points.Count);           // 5K için iki yeni nokta
            Assert.Equal(before10, Describe(rt.GetCourse(k10Id)));          // 10K değişmedi
            Assert.Equal(before21, Describe(rt.GetCourse(k21Id)));          // 21K değişmedi
            Assert.DoesNotContain(rt.GetCourse(k10Id).Points, e => e.Point.Id == c5.Points[0].Point.Id || e.Point.Id == c5.Points[1].Point.Id);
            Assert.DoesNotContain(rt.GetCourse(k21Id).Points, e => e.Point.Id == c5.Points[0].Point.Id || e.Point.Id == c5.Points[1].Point.Id);
            Assert.Empty(rt.RacesUsingPoint(c5.Points[1].Point.Id, k5Id, includeDefault: true));
            Assert.Empty(rt.RacesUsingPoint(c5.Points[0].Point.Id, k5Id, includeDefault: true));
        }
        // Program kapatılıp açıldığında korunur.
        await using (var rt = EventRuntime.Open(path, new AppLog(dir.File("b.log")), new RuntimeOptions()))
        {
            Assert.Equal(["Start", "2,5K", "Finish"], rt.GetCourse(k5Id).Points.Select(e => e.Point.Name));
            Assert.Equal(2500, rt.GetCourse(k5Id).Points[1].DistanceM);
            Assert.Equal(before10, Describe(rt.GetCourse(k10Id)));
            Assert.Equal(before21, Describe(rt.GetCourse(k21Id)));
        }
    }

    [Fact]
    public async Task Bir_mesafedeki_duzenleme_ve_silme_diger_mesafeleri_etkilemez()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File("r16b.tcc"), "r16b", DataClass.Real, new AppLog(dir.File("a.log")), new RuntimeOptions());
        var (k5, k10, k21) = ThreeDistances(rt);
        rt.SaveCourse(k5.Id, [new(0, "Start", PointKind.Start, 0), new(0, "2,5K", PointKind.Checkpoint, 2500), new(rt.MainFinish!.Id, "Finish", PointKind.Finish, 5000)]);
        string before10 = Describe(rt.GetCourse(k10.Id)), before21 = Describe(rt.GetCourse(k21.Id));
        int start10 = rt.GetCourse(k10.Id).Points[0].Point.Id;

        // 5K: TP'nin adı ve km'si değişir, Start çıkarılır.
        var c5 = rt.GetCourse(k5.Id);
        var edit = new List<CourseEditItem> { new(c5.Points[1].Point.Id, "Köprü", PointKind.Checkpoint, 3000), new(rt.MainFinish.Id, "Finish", PointKind.Finish, 5000) };
        Assert.Null(rt.ValidateDistanceCourse(k5.Id, edit, 5000));
        rt.SaveCourse(k5.Id, edit);

        Assert.Equal(["Köprü", "Finish"], rt.GetCourse(k5.Id).Points.Select(e => e.Point.Name));
        Assert.Equal(before10, Describe(rt.GetCourse(k10.Id)));
        Assert.Equal(before21, Describe(rt.GetCourse(k21.Id)));
        Assert.Contains(rt.Engine.Points, p => p.Id == start10);
        Assert.Contains(rt.Engine.Points, p => p.Id == c5.Points[0].Point.Id); // çıkarılan Start yarıştan silinmedi

        // 10K'dan 5K noktasını çıkarmak 21K'yı etkilemez.
        rt.SaveCourse(k10.Id, [.. Items(rt.GetCourse(k10.Id)).Where(i => i.Kind != PointKind.Checkpoint)]);
        Assert.Equal(before21, Describe(rt.GetCourse(k21.Id)));
    }

    [Fact]
    public async Task Ortak_reader_yalnizca_elle_gecis_sureleri_ve_sayaclar_mesafeye_gore()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File("r16c.tcc"), "r16c", DataClass.Real, new AppLog(dir.File("a.log")), new RuntimeOptions());
        var (k5, k10, k21) = ThreeDistances(rt);
        int fin = rt.MainFinish!.Id;
        rt.SaveCourse(k5.Id, [new(0, "Start", PointKind.Start, 0), new(0, "2,5K", PointKind.Checkpoint, 2500), new(fin, "Finish", PointKind.Finish, 5000)]);
        var c5 = rt.GetCourse(k5.Id);
        var c10 = rt.GetCourse(k10.Id);
        int tp5 = c5.Points[1].Point.Id, tp10 = c10.Points[1].Point.Id;

        // 21K, 10K'nın "5K" noktasını (aynı fiziksel reader) ELLE kullanır.
        rt.SaveCourse(k21.Id, [.. Items(rt.GetCourse(k21.Id)).Take(1), new(tp10, "5K", PointKind.Checkpoint, 5000), .. Items(rt.GetCourse(k21.Id)).Skip(1)]);
        Assert.Equal(["21K"], rt.RacesUsingPoint(tp10, k10.Id));
        Assert.Equal(["Start", "5K", "10K", "Finish"], rt.GetCourse(k21.Id).Points.Select(e => e.Point.Name));

        rt.SaveAthlete(new Athlete(0, "1", "058000000001", "Beş", "K", k5.Id, "TUR", "", "K", "", null));
        rt.SaveAthlete(new Athlete(0, "2", "058000000002", "On", "K", k10.Id, "TUR", "", "K", "", null));
        rt.SaveAthlete(new Athlete(0, "3", "058000000003", "Yirmi", "K", k21.Id, "TUR", "", "K", "", null));
        int a5 = rt.Engine.FindByBib("1")!.Id, a10 = rt.Engine.FindByBib("2")!.Id, a21 = rt.Engine.FindByBib("3")!.Id;

        int r5 = rt.SaveReader(new ReaderConfig(0, "2,5K-1", "10.0.0.5", 10000, tp5, false, ComputerName: "Saha PC 5")).Config.Id;
        int r10 = rt.SaveReader(new ReaderConfig(0, "5K-1", "10.0.0.10", 10000, tp10, false, ComputerName: "Saha PC 10")).Config.Id;
        int rStart5 = rt.SaveReader(new ReaderConfig(0, "Start-5K", "10.0.0.6", 10000, c5.Points[0].Point.Id, false)).Config.Id;
        int rFin = rt.SaveReader(new ReaderConfig(0, "Finish-1", "10.0.0.1", 10000, fin, false)).Config.Id;
        foreach (var r in new[] { k5, k10, k21 }) rt.SetGun(r.Id, Gun, "test");

        // Herkes 5K'nın 2,5K halısından da geçiyor (ör. aynı yol); 10K ve 21K sporcuları 10K'nın "5K" halısından da geçiyor.
        rt.ImportPassFile(Write(dir, "s5.txt", Line("058000000001", Gun.AddSeconds(20))), rStart5);
        rt.ImportPassFile(Write(dir, "t5.txt", Line("058000000001", Gun.AddMinutes(12)), Line("058000000002", Gun.AddMinutes(11)), Line("058000000003", Gun.AddMinutes(11))), r5);
        rt.ImportPassFile(Write(dir, "t10.txt", Line("058000000002", Gun.AddMinutes(22)), Line("058000000003", Gun.AddMinutes(23))), r10);
        rt.ImportPassFile(Write(dir, "f.txt", Line("058000000001", Gun.AddMinutes(25)), Line("058000000002", Gun.AddMinutes(45)), Line("058000000003", Gun.AddMinutes(100))), rFin);

        var cps = rt.Engine.Checkpoints.Select(p => p.Id).ToList();
        int i5 = cps.IndexOf(tp5), i10 = cps.IndexOf(tp10);
        var res5 = rt.Engine.GetResult(a5)!;
        var res10 = rt.Engine.GetResult(a10)!;
        var res21 = rt.Engine.GetResult(a21)!;

        // Geçiş süreleri yalnızca sporcunun kendi parkurundaki noktalardan.
        Assert.Equal(TimeSpan.FromMinutes(12), res5.Splits[i5]);
        Assert.Null(res5.Splits[i10]);
        Assert.Null(res10.Splits[i5]);                        // 10K sporcusu 5K'nın TP'sinden geçti ama 10K parkurunda yok
        Assert.Equal(TimeSpan.FromMinutes(22), res10.Splits[i10]);
        Assert.Null(res21.Splits[i5]);
        Assert.Equal(TimeSpan.FromMinutes(23), res21.Splits[i10]); // elle ortak kullanılan nokta 21K'da da geçerli

        // Gun / Mat / F.Lap mesafenin kendi kuralıyla: 5K'nın Start halısı var; 10K'nın Start'ına reader atanmadı → Mat ve F.Lap boş.
        Assert.Equal((TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(25) - TimeSpan.FromSeconds(20)), (res5.GunTime!.Value, res5.MatTime!.Value));
        Assert.Equal(TimeSpan.FromMinutes(12) - TimeSpan.FromSeconds(20), res5.FirstLap);
        Assert.Equal(TimeSpan.FromMinutes(45), res10.GunTime);
        Assert.Null(res10.MatTime);
        Assert.Null(res10.FirstLap);

        // Sayaçlar bağımsız: her mesafe yalnızca kendi sporcularını ve kendi parkur noktalarını sayar.
        var n5 = rt.Engine.CountAthletesAtPoints(k5.Id);
        var n10 = rt.Engine.CountAthletesAtPoints(k10.Id);
        var n21 = rt.Engine.CountAthletesAtPoints(k21.Id);
        Assert.Equal(1, n5.GetValueOrDefault(tp5));
        Assert.Equal(0, n5.GetValueOrDefault(tp10));
        Assert.Equal(0, n10.GetValueOrDefault(tp5));
        Assert.Equal(1, n10.GetValueOrDefault(tp10));
        Assert.Equal(1, n21.GetValueOrDefault(tp10));
        Assert.Equal((1, 1, 1), (n5.GetValueOrDefault(fin), n10.GetValueOrDefault(fin), n21.GetValueOrDefault(fin)));

        // Ortak noktanın adı tek mesafeden değiştirilemez; km mesafeye özeldir.
        var rename = Items(rt.GetCourse(k21.Id)).Select(i => i.PointId == tp10 ? i with { Name = "Köprü" } : i).ToList();
        Assert.NotNull(rt.ValidateCourse(k21.Id, rename));
        var km = Items(rt.GetCourse(k21.Id)).Select(i => i.PointId == tp10 ? i with { DistanceM = 5100 } : i).ToList();
        rt.SaveCourse(k21.Id, km);
        Assert.Equal(5100, rt.GetCourse(k21.Id).Points.Single(e => e.Point.Id == tp10).DistanceM);
        Assert.Equal(5000, rt.GetCourse(k10.Id).Points.Single(e => e.Point.Id == tp10).DistanceM);
    }

    [Fact]
    public async Task Eski_dosyada_yeni_nokta_parkuru_kaydedilmemis_mesafelere_eklenmez_mevcutlar_korunur()
    {
        using var dir = new TempDir();
        string path = dir.File("eski16.tcc");
        int k5, k10, start, tp, finish;
        using (var db = EventDatabase.Create(path, "Eski", DataClass.Real))
        {
            start = db.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0)).Id;
            tp = db.SavePoint(new TimingPoint(0, "5K", PointKind.Checkpoint, 2, 5000)).Id;
            finish = db.SavePoint(new TimingPoint(0, "Finish", PointKind.Finish, 3, 0)).Id;
            k5 = db.SaveRace(new Race(0, "5K", 1, 5000, 1, null, 0)).Id;
            k10 = db.SaveRace(new Race(0, "10K", 2, 10000, 1, null, 0)).Id;
        }
        await using var rt = EventRuntime.Open(path, new AppLog(dir.File("a.log")), new RuntimeOptions());
        Assert.True(rt.GetCourse(k10).IsDefault);
        rt.SaveCourse(k5, [new(0, "Start", PointKind.Start, 0), new(0, "2,5K", PointKind.Checkpoint, 2500), new(finish, "Finish", PointKind.Finish, 5000)]);

        var c10 = rt.GetCourse(k10);
        Assert.Equal([start, tp, finish], c10.Points.Select(e => e.Point.Id)); // eski parkur aynen korundu, yeni noktalar yok
        Assert.Equal(5, rt.Engine.Points.Count);                                 // eski 3 nokta silinmedi, 5K için 2 yeni
        Assert.DoesNotContain(c10.Points, e => e.Point.Name == "2,5K");
    }
}
