using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 53: "Start / Finish Aynı Yer" işaretli mesafede parkur satırları Start (0 m) + Finish — Start, Finish ile aynı fiziksel nokta
/// (ayrı nokta kaydı yok, mükerrer cihaz seçimi yok). SENTETİK yarışlar; reader adresleri belgeleme aralığından (192.0.2.x), bağlantı yok.
/// </summary>
public class Revizyon53OrtakStartSatiriTests
{
    private static readonly DateTime Gun = new(2027, 5, 9, 9, 0, 0);

    private static RuntimeOptions Options() => new() { FolderServices = false };

    private static EventRuntime NewRace(TempDir dir)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R53 Test", DataClass.Real, new AppLog(dir.File("log")), Options());
        rt.SaveRaceInfo("R53 Test", Gun.Date, "Test");
        return rt;
    }

    private static Race[] ThreeRaces(EventRuntime rt) =>
        [rt.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 0)), rt.SaveRace(new Race(0, "10K", 0, 10000, 2, null, 0)), rt.SaveRace(new Race(0, "21K", 0, 21000, 3, null, 0))];

    private static (int Point, PointKind Role, double M, bool Shared)[] Rows(EventRuntime rt, int raceId) =>
        [.. rt.GetCourseRows(raceId).Select(r => (r.Point.Id, r.Role, r.DistanceM, r.SharedMat))];

    [Fact]
    public async Task Isaretlenen_her_mesafede_start_0_m_ve_finish_ayri_satir_ayri_start_noktasi_yok()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var races = ThreeRaces(rt);
        int pointsBefore = rt.Engine.Points.Count;
        foreach (var r in races) rt.SetSharedStartFinish(r.Id, true);
        int main = rt.MainFinish!.Id;

        foreach (var r in races)
        {
            // Kullanıcının hatası: yalnızca Finish görünüyordu. Şimdi Start ilk, Finish son; ikisi aynı fiziksel nokta.
            Assert.Equal([(main, PointKind.Start, 0, true), (main, PointKind.Finish, r.DistanceM, false)], Rows(rt, r.Id));
            Assert.Equal(rt.Engine.GetCourseSlots(r.Id).Select(s => (s.Point.Id, s.Role)), Rows(rt, r.Id).Select(x => (x.Point, x.Role)));
        }
        Assert.Equal(pointsBefore, rt.Engine.Points.Count);                                   // yeni (ayrı) Start noktası oluşmadı
        Assert.DoesNotContain(rt.Engine.Points, p => p.Kind == PointKind.Start);
        Assert.Empty(rt.AuditSharedCourses());

        // İkinci kez işaretlemek ikinci Start üretmez.
        foreach (var r in races) rt.SetSharedStartFinish(r.Id, true);
        Assert.All(races, r => Assert.Single(Rows(rt, r.Id), x => x.Role == PointKind.Start));

        // Ortak cihaz: tek nokta, tek seçim bütün mesafelere (kurulumda yalnızca reader eksik sorunu, Start sorunu yok).
        Assert.Single(rt.GetSharedStartFinishGroups());
        rt.SaveReader(new ReaderConfig(0, "Finish 1", "192.0.2.50", 10000, main, false));
        Assert.Empty(rt.GetDeviceTree().AllProblems());
    }

    [Fact]
    public async Task Ara_tp_eklenir_start_ilk_finish_son_yeniden_acilista_korunur()
    {
        using var dir = new TempDir();
        string db;
        int raceId, main;
        (int, PointKind, double, bool)[] expected;
        await using (var rt = NewRace(dir))
        {
            var race = ThreeRaces(rt)[1];
            raceId = race.Id;
            rt.SetSharedStartFinish(race.Id, true);
            main = rt.MainFinish!.Id;
            rt.SaveCourse(race.Id, [new CourseEditItem(0, "TP 5000", PointKind.Checkpoint, 5000), new CourseEditItem(main, rt.MainFinish.Name, PointKind.Finish, 10000)]);
            int tp = rt.Engine.Points.Single(p => p.Name == "TP 5000").Id;
            expected = [(main, PointKind.Start, 0, true), (tp, PointKind.Checkpoint, 5000, false), (main, PointKind.Finish, 10000, false)];
            Assert.Equal(expected, Rows(rt, race.Id));
            // Ayrı Start parkura yazılamaz (Revizyon 52 kuralı korunur).
            Assert.Throws<ArgumentException>(() => rt.SaveCourse(race.Id,
                [new CourseEditItem(0, "Start", PointKind.Start, 0), new CourseEditItem(main, rt.MainFinish.Name, PointKind.Finish, 10000)]));
            db = rt.Db.Path;
        }
        await using var again = EventRuntime.Open(db, new AppLog(dir.File("log2")), Options());
        Assert.Equal(expected, Rows(again, raceId));
        Assert.Equal(StartFinishLayout.Shared, again.Engine.Races.Single(r => r.Id == raceId).Layout);
        Assert.Empty(again.AuditSharedCourses());
    }

    [Fact]
    public async Task Ayri_start_ve_uzak_finish_mesafeleri_degismez()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var races = ThreeRaces(rt);
        var main = rt.MainFinish!;
        var start = rt.SavePoint(new TimingPoint(0, "Start 10K", PointKind.Start, 1, 0));
        rt.SaveCourse(races[1].Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 10000)]);
        var remote = rt.SavePoint(new TimingPoint(0, "Uzak Finish", PointKind.Finish, rt.Engine.Points.Max(p => p.SortOrder) + 1, 0));
        rt.SaveCourse(races[2].Id, [new CourseEditItem(remote.Id, remote.Name, PointKind.Finish, 21000)]);

        // İşaretsiz: ayrı Start'lı 10K kendi noktalarıyla; Start'sız 5K yalnızca Finish (Start kendiliğinden eklenmez).
        Assert.Equal([(start.Id, PointKind.Start, 0, false), (main.Id, PointKind.Finish, 10000, false)], Rows(rt, races[1].Id));
        Assert.Equal([(main.Id, PointKind.Finish, 5000, false)], Rows(rt, races[0].Id));
        // Uzak Finish'te ortak halı: Start = uzak Finish noktası.
        rt.SetSharedStartFinish(races[2].Id, true);
        Assert.Equal([(remote.Id, PointKind.Start, 0, true), (remote.Id, PointKind.Finish, 21000, false)], Rows(rt, races[2].Id));
        // İşaret kaldırılınca ortak Start satırı kalkar (nokta / cihaz silinmez).
        rt.SetSharedStartFinish(races[2].Id, false);
        Assert.Equal([(remote.Id, PointKind.Finish, 21000, false)], Rows(rt, races[2].Id));
        Assert.Contains(rt.Engine.Points, p => p.Id == remote.Id);
    }

    [Fact]
    public async Task Gecisli_ayri_start_korunan_ortak_mesafede_ikinci_start_satiri_olusmaz()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = rt.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 0));
        var main = rt.MainFinish!;
        var start = rt.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        rt.SaveCourse(race.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 5000)]);
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { GunTime = Gun });
        int reader = rt.SaveReader(new ReaderConfig(0, "Start 1", "192.0.2.60", 10000, start.Id, false)).Config.Id;
        var a = rt.SaveAthlete(new Athlete(0, "1", "058000005301", "A", "Bir", race.Id, "TUR", "", "K", "30-34", null));
        string file = dir.File("start.txt");
        File.WriteAllLines(file, [IpicoLineBuilder.BuildTagLine(0, a.ChipId, 0, 1, Gun.AddSeconds(15))]);
        rt.ImportPassFile(file, reader);
        // Önceki sürümün bıraktığı durum: işaret var, parkurda geçişli ayrı Start (Revizyon 52 dokunmaz).
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { Layout = StartFinishLayout.Shared, MinLapSeconds = 600 });
        Assert.Empty(rt.NormalizeSharedStarts());

        var rows = Rows(rt, race.Id);
        Assert.Equal([(start.Id, PointKind.Start, 0, false), (main.Id, PointKind.Finish, 5000, false)], rows);   // tek Start satırı
        Assert.Null(rt.SharedStartOf(race.Id));
        Assert.Empty(rt.AuditSharedCourses());
        Assert.Equal(1, rt.Db.RawCount);
    }

    [Fact]
    public async Task Ortak_halida_mat_time_start_penceresi_ve_en_kisa_derece_start_ile_finishi_karistirmaz()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = rt.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 0));
        rt.SetSharedStartFinish(race.Id, true);
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { MinLapSeconds = 600, GunTime = Gun, StartWindowSeconds = 300 });
        int reader = rt.SaveReader(new ReaderConfig(0, "Finish 1", "192.0.2.50", 10000, rt.MainFinish!.Id, false)).Config.Id;
        var a = rt.SaveAthlete(new Athlete(0, "1", "058000005311", "A", "Bir", race.Id, "TUR", "", "K", "30-34", null));
        var b = rt.SaveAthlete(new Athlete(0, "2", "058000005312", "B", "İki", race.Id, "TUR", "", "E", "30-34", null));
        var c = rt.SaveAthlete(new Athlete(0, "3", "058000005313", "C", "Üç", race.Id, "TUR", "", "E", "30-34", null));
        string file = dir.File("mat.txt");
        File.WriteAllLines(file,
        [
            IpicoLineBuilder.BuildTagLine(0, a.ChipId, 0, 1, Gun.AddSeconds(30)),      // A start (pencere içinde)
            IpicoLineBuilder.BuildTagLine(0, a.ChipId, 0, 1, Gun.AddMinutes(4)),       // A Min Lap dolmadan tekrar okuma: finiş DEĞİL
            IpicoLineBuilder.BuildTagLine(0, a.ChipId, 0, 1, Gun.AddMinutes(26)),      // A finiş
            IpicoLineBuilder.BuildTagLine(0, b.ChipId, 0, 1, Gun.AddMinutes(2)),       // B start (pencere içinde)
            IpicoLineBuilder.BuildTagLine(0, b.ChipId, 0, 1, Gun.AddMinutes(31)),      // B finiş
            IpicoLineBuilder.BuildTagLine(0, c.ChipId, 0, 1, Gun.AddMinutes(33)),      // C yalnızca bir okuma: pencere dışında → start değil, finiş
        ]);
        Assert.Equal(6, rt.ImportPassFile(file, reader).Added);

        var ra = rt.Engine.GetResult(a.Id)!;
        Assert.Equal(AthleteStatus.Finished, ra.Status);
        Assert.Equal(TimeSpan.FromMinutes(26), ra.GunTime);
        Assert.Equal(TimeSpan.FromMinutes(26) - TimeSpan.FromSeconds(30), ra.MatTime);
        Assert.Equal([Gun.AddSeconds(30), Gun.AddMinutes(26)], ra.CourseTimes!);              // Geçiş Süreleri: Start ve Finish ayrı

        var rb = rt.Engine.GetResult(b.Id)!;
        Assert.Equal(TimeSpan.FromMinutes(31) - TimeSpan.FromMinutes(2), rb.MatTime);
        Assert.Equal([Gun.AddMinutes(2), Gun.AddMinutes(31)], rb.CourseTimes!);

        var rc = rt.Engine.GetResult(c.Id)!;
        Assert.Equal(AthleteStatus.Finished, rc.Status);
        Assert.Equal(TimeSpan.FromMinutes(33), rc.GunTime);
        Assert.Null(rc.MatTime);                                                              // start okuması yok: sahte start zamanı üretilmez
        Assert.Null(rc.CourseTimes![0]);
        Assert.Equal(6, rt.Db.RawCount);                                                      // ham okumalar korunur
    }
}
