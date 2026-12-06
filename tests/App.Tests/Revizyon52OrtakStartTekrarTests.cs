using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 52: ortak Start / Finish işaretli mesafelerde ayrı Start (mükerrer Start cihaz seçimi) hatası. Kök neden: Revizyon 50'de işaretten
/// sonra Mesafe Düzenle'deki "Start Ekle" her mesafeye yeni, ayrı bir Start noktası yazabiliyordu; kurulum o noktalar için ayrıca bilgisayar /
/// reader istiyor ve İleri'yi engelliyordu. SENTETİK yarışlar; reader adresleri belgeleme aralığından, bağlantı kurulmaz.
/// </summary>
public class Revizyon52OrtakStartTekrarTests
{
    private static readonly DateTime Gun = new(2027, 5, 9, 9, 0, 0);

    private static RuntimeOptions Options() => new() { FolderServices = false };

    private static EventRuntime NewRace(TempDir dir)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R52 Test", DataClass.Real, new AppLog(dir.File("log")), Options());
        rt.SaveRaceInfo("R52 Test", Gun.Date, "Test");
        rt.BeginSetup();
        return rt;
    }

    private static InventoryReader[] R(DeviceInventory inv, params int[] n) => [.. n.Select(i => inv.Reader(DeviceInventory.ReaderKey(i))!)];

    /// <summary>Kullanıcının durumu: 5K (TP "3" ile), 10K, 21K işaretli; ardından her mesafeye ayrı Start yazılmış (Revizyon 50 verisi).</summary>
    private static (Race K5, Race K10, Race K21, TimingPoint Tp) UserCase(EventRuntime rt)
    {
        var k5 = rt.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 0));
        var k10 = rt.SaveRace(new Race(0, "10K", 0, 10000, 2, null, 0));
        var k21 = rt.SaveRace(new Race(0, "21K", 0, 21000, 3, null, 0));
        var main = rt.MainFinish!;
        rt.SaveCourse(k5.Id, [new CourseEditItem(0, "3", PointKind.Checkpoint, 3000), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 5000)]);
        var tp = rt.Engine.Points.Single(p => p.Name == "3");
        foreach (var r in new[] { k5, k10, k21 })
        {
            rt.SetSharedStartFinish(r.Id, true);
            rt.SaveRace(rt.Engine.Races.Single(x => x.Id == r.Id) with { MinLapSeconds = 600 });
        }
        // Revizyon 50 hatası: işaretten sonra her mesafeye yeni bir "Start" noktası (artık servis reddettiği için doğrudan veritabanına yazılır).
        foreach (var r in new[] { k5, k10, k21 })
        {
            var start = rt.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
            var course = rt.GetCourse(r.Id).Points;
            rt.Db.SaveCourse(r.Id, [new CoursePoint(r.Id, start.Id, 1, 0), .. course.Select((e, i) => new CoursePoint(r.Id, e.Point.Id, i + 2, e.DistanceM))]);
        }
        return (k5, k10, k21, tp);
    }

    [Fact]
    public async Task Ortak_start_finishte_ayri_start_eklenemez_servis_reddeder()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        rt.SetSharedStartFinish(race.Id, true);
        var main = rt.MainFinish!;
        CourseEditItem[] withStart = [new(0, "Start", PointKind.Start, 0), new(main.Id, main.Name, PointKind.Finish, 10000)];

        Assert.Contains("ayrı Start eklenemez", rt.ValidateDistanceCourse(race.Id, withStart, 10000));
        var ex = Assert.Throws<ArgumentException>(() => rt.SaveCourse(race.Id, withStart));
        Assert.Contains("ayrı Start eklenemez", ex.Message);
        Assert.Equal([main.Id], rt.GetCourse(race.Id).Points.Select(e => e.Point.Id));
        Assert.DoesNotContain(rt.Engine.Points, p => p.Kind == PointKind.Start);          // reddedilen kayıtta nokta da oluşmadı

        rt.SetSharedStartFinish(race.Id, false);                                           // işaret kalkınca ayrı Start yine eklenebilir
        rt.SaveCourse(race.Id, withStart);
        Assert.Equal(2, rt.GetCourse(race.Id).Points.Count);
    }

    [Fact]
    public async Task Onceki_revizyondan_kalan_ayri_startlar_acilista_temizlenir_tek_secim_tum_mesafeleri_tamamlar()
    {
        using var dir = new TempDir();
        string path = dir.File(RaceFolder.DbFileName);
        Race k5, k10, k21;
        TimingPoint tp;
        await using (var rt = NewRace(dir))
        {
            (k5, k10, k21, tp) = UserCase(rt);
            // Hatanın kendisi: her mesafede ayrı Start noktası cihaz istiyor.
            var startProblems = rt.GetDeviceTree().Races.SelectMany(r => r.Points).Where(p => p.Point.Kind == PointKind.Start).Select(p => p.Point.Id).Distinct().ToList();
            Assert.Equal(3, startProblems.Count);
        }

        var inv = DeviceInventory.CreateDefault();
        await using var again = EventRuntime.Open(path, new AppLog(dir.File("log2")), Options());
        again.Inventory = inv;
        int main = again.MainFinish!.Id;
        Assert.Equal([main], again.GetCourse(k10.Id).Points.Select(e => e.Point.Id));
        Assert.Equal([main], again.GetCourse(k21.Id).Points.Select(e => e.Point.Id));
        Assert.Equal([tp.Id, main], again.GetCourse(k5.Id).Points.Select(e => e.Point.Id));  // bağımsız TP korunur
        Assert.Equal(3, again.Engine.Points.Count(p => p.Kind == PointKind.Start));          // noktalar silinmedi (yalnızca parkurdan çıktı)
        Assert.All(again.Engine.Races, r => Assert.Null(again.DistanceSetupProblem(r.Id)));

        // Ortak alanda tek bilgisayar (Ana Makine) + üç reader → bütün mesafelerin Start ve Finish'i tamam; yalnızca 5K'nın TP'si kalır.
        again.AssignInventoryDevices(main, null, R(inv, 1, 2, 3));
        var tree = again.GetDeviceTree();
        Assert.DoesNotContain(tree.Races.SelectMany(r => r.Points), p => p.Point.Kind == PointKind.Start);
        Assert.Equal([$"{tp.Name}: bilgisayar ve reader seçilmedi"], tree.AllProblems());
        Assert.Equal(3, again.Readers.Count);                                                  // mesafe başına kopya yok

        var pc = again.AddComputerAtPoint("Saha PC 1", "", ComputerRole.Field, tp.Id);
        again.AddReaderAt(pc.Id, tp.Id, "TP3-1", "192.0.2.31", 10001);
        Assert.Empty(again.GetDeviceTree().AllProblems());
        Assert.DoesNotContain(again.GetSetupSummary().Blocking, i => i.Step == SetupStep.Readers);   // (Mesafeler adımı burada StartList olmadığı için eksik; parkurlar Tamam)
        // Sonuç hesabında Start ve Finish iki mantıksal geçiş olarak kalır (Start yuvası = ortak nokta).
        Assert.All(again.Engine.Races, r =>
        {
            var slots = again.Engine.GetCourseSlots(r.Id);
            Assert.Equal((main, PointKind.Start), (slots[0].Point.Id, slots[0].Role));
            Assert.Equal((main, PointKind.Finish), (slots[^1].Point.Id, slots[^1].Role));
        });
    }

    [Fact]
    public async Task Gecisi_olan_ayri_start_temizlenmez_kurulumda_sorun_olarak_kalir()
    {
        using var dir = new TempDir();
        string path = dir.File(RaceFolder.DbFileName);
        int startId, raceId;
        await using (var rt = NewRace(dir))
        {
            var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
            raceId = race.Id;
            rt.SetSharedStartFinish(race.Id, true);
            rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { MinLapSeconds = 600, GunTime = Gun });
            var start = rt.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
            startId = start.Id;
            rt.Db.SaveCourse(race.Id, [new CoursePoint(race.Id, start.Id, 1, 0), new CoursePoint(race.Id, rt.MainFinish!.Id, 2, 10000)]);
            rt.Rebuild();
            int reader = rt.SaveReader(new ReaderConfig(0, "Start 1", "192.0.2.40", 10000, start.Id, false)).Config.Id;
            var a = rt.SaveAthlete(new Athlete(0, "1", "058000005201", "A", "Bir", race.Id, "TUR", "", "K", "30-34", null));
            string file = dir.File("start.txt");
            File.WriteAllLines(file, [IpicoLineBuilder.BuildTagLine(0, a.ChipId, 0, 1, Gun.AddSeconds(15))]);
            rt.ImportPassFile(file, reader);
        }
        await using var again = EventRuntime.Open(path, new AppLog(dir.File("log2")), Options());
        Assert.Equal([startId, again.MainFinish!.Id], again.GetCourse(raceId).Points.Select(e => e.Point.Id));   // sonuç sessizce değişmez
        Assert.Equal(1, again.Db.RawCount);
        Assert.Contains("ayrı Start eklenemez", again.DistanceSetupProblem(raceId));
    }

    [Fact]
    public async Task Eski_program_yarisi_kuraldan_muaf()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0) with { Layout = StartFinishLayout.Shared, MinLapSeconds = 600 });
        Assert.True(rt.ForbidsSeparateStart(race));
        rt.Db.SetSetting("legacy_imported_utc", "1");
        Assert.False(rt.ForbidsSeparateStart(race));
        Assert.Empty(rt.NormalizeSharedStarts());
    }
}
