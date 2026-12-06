using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 15-B (Start ve Finish noktaları düzeltmesi): yeni yarışta ve yeni mesafede yalnızca Finish kendiliğinden oluşur; Start
/// ve ara TP'leri kullanıcı ekler (Start eklenip çıkarılabilir). Start yoksa Gun Time resmi start ve Finish geçişinden hesaplanır;
/// Mat Time ve F.Lap boş kalır. Manuel Start (resmi start) start halısı geçişi sayılmaz. Değişiklikler kalıcıdır.
/// </summary>
public class Revizyon15BStartDuzeltmeTests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);

    private static string Line(string chip, DateTime t) => IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, t);

    private static EventRuntime New(TempDir dir, string name) =>
        EventRuntime.CreateNew(dir.File(name + ".tcc"), name, DataClass.Real, new AppLog(dir.File(name + ".log")), new RuntimeOptions());

    private static string Write(TempDir dir, string name, params string[] lines)
    {
        string path = dir.File(name);
        File.WriteAllLines(path, lines);
        return path;
    }

    private static IReadOnlyList<CourseEditItem> Items(CourseView c) =>
        [.. c.Points.Select(e => new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM))];

    [Fact]
    public async Task Yeni_yarista_ve_yeni_mesafede_yalnizca_Finish_olusur()
    {
        using var dir = new TempDir();
        await using var rt = New(dir, "s1");
        var only = Assert.Single(rt.Engine.Points);
        Assert.Equal(PointKind.Finish, only.Kind);

        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        var course = rt.GetCourse(race.Id);
        Assert.False(course.IsDefault);
        var entry = Assert.Single(course.Points);
        Assert.Equal((only.Id, 10000), (entry.Point.Id, entry.DistanceM)); // Finish km = mesafe uzunluğu

        // Uzunluk değişince Finish km'si de değişir.
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { DistanceM = 10500 });
        Assert.Equal(10500, rt.GetCourse(race.Id).Points.Single().DistanceM);
        Assert.Single(rt.Engine.Points); // Start / TP kendiliğinden oluşmadı
    }

    [Fact]
    public async Task Baslangic_listesinden_olusan_mesafe_de_yalnizca_Finish_ile_baslar()
    {
        using var dir = new TempDir();
        await using var rt = New(dir, "s2");
        var data = TabularReader.Read(System.Text.Encoding.UTF8.GetBytes("Bib;Ad;Soyad;Mesafe\n1;A;B;21K\n"));
        var rows = AthleteSheet.Parse(data, true, AthleteSheet.SuggestColumns(data.Rows[0].Cells)).Rows.ToList();
        rt.ApplyAthleteMatch(rt.PlanAthleteMatch(rows));
        var race = rt.Engine.Races.Single(r => r.Name == "21K");
        Assert.Equal([rt.MainFinish!.Id], rt.GetCourse(race.Id).Points.Select(e => e.Point.Id));
    }

    [Fact]
    public async Task Start_yokken_Gun_Time_hesaplanir_Mat_ve_FLap_bos_manuel_start_start_gecisi_sayilmaz()
    {
        using var dir = new TempDir();
        await using var rt = New(dir, "s3");
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        rt.SaveAthlete(new Athlete(0, "1", "058000000001", "A", "B", race.Id, "TUR", "", "K", "30-34", null));
        int id = rt.Engine.Athletes.Single().Id;
        // Başka bir mesafe için tanımlı Start halısı (bu mesafenin parkurunda yok) ve TP.
        var start = rt.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        int startReader = rt.SaveReader(new ReaderConfig(0, "Start-1", "10.0.0.1", 10000, start.Id, false)).Config.Id;
        rt.SaveCourse(race.Id, [new(0, "5K", PointKind.Checkpoint, 5000), new(rt.MainFinish!.Id, "Finish", PointKind.Finish, 10000)]);
        int tpReader = rt.SaveReader(new ReaderConfig(0, "5K-1", "10.0.0.2", 10000, rt.Engine.Points.Single(p => p.Name == "5K").Id, false, ComputerName: "Saha PC")).Config.Id;
        int finishReader = rt.SaveReader(new ReaderConfig(0, "Finish-1", "10.0.0.3", 10000, rt.MainFinish.Id, false)).Config.Id;

        rt.SetGun(race.Id, Gun, "Manuel Start");   // resmi start: halı geçişi değildir
        rt.ImportPassFile(Write(dir, "s.txt", Line("058000000001", Gun.AddSeconds(30))), startReader);
        rt.ImportPassFile(Write(dir, "t.txt", Line("058000000001", Gun.AddMinutes(24))), tpReader);
        rt.ImportPassFile(Write(dir, "f.txt", Line("058000000001", Gun.AddMinutes(50))), finishReader);

        var r = rt.Engine.GetResult(id)!;
        Assert.Equal(TimeSpan.FromMinutes(50), r.GunTime);   // resmi start + Finish geçişi
        Assert.Null(r.MatTime);                              // parkurda Start yok → start halısı geçişi yok
        Assert.Null(r.FirstLap);                             // F.Lap start geçişine bağlı → boş
        Assert.Equal(AthleteStatus.Finished, r.Status);

        // Kullanıcı Start ekleyince aynı ham okumalardan Mat Time ve F.Lap hesaplanır.
        rt.SaveCourse(race.Id, [new(start.Id, "Start", PointKind.Start, 0), .. Items(rt.GetCourse(race.Id))]);
        rt.Engine.Recalculate(); // uygulamada yeniden hesap döngüsü yapar
        var r2 = rt.Engine.GetResult(id)!;
        Assert.Equal((TimeSpan.FromMinutes(50), TimeSpan.FromMinutes(50) - TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(24) - TimeSpan.FromSeconds(30)),
            (r2.GunTime!.Value, r2.MatTime!.Value, r2.FirstLap!.Value));
    }

    [Fact]
    public async Task Start_ve_TP_eklenir_cikarilir_kalici_ve_noktalar_silinmez()
    {
        using var dir = new TempDir();
        string path = dir.File("s4.tcc");
        int raceId, startId;
        await using (var rt = EventRuntime.CreateNew(path, "s4", DataClass.Real, new AppLog(dir.File("a.log")), new RuntimeOptions()))
        {
            var race = rt.SaveRace(new Race(0, "21K", 0, 21097, 1, null, 0));
            raceId = race.Id;
            int fin = rt.MainFinish!.Id;
            // Start Ekle + TP Ekle (ad ve km kullanıcıdan): yeni noktalar oluşur.
            Assert.Null(rt.ValidateDistanceCourse(raceId, [new(0, "Start", PointKind.Start, 0), new(0, "Köprü", PointKind.Checkpoint, 7500), new(fin, "Finish", PointKind.Finish, 21097)], 21097));
            rt.SaveCourse(raceId, [new(0, "Start", PointKind.Start, 0), new(0, "Köprü", PointKind.Checkpoint, 7500), new(fin, "Finish", PointKind.Finish, 21097)]);
            startId = rt.Engine.Points.Single(p => p.Kind == PointKind.Start).Id;
            rt.SaveReader(new ReaderConfig(0, "Start-Saha", "10.0.0.50", 10000, startId, false, ComputerName: "Saha PC 1"));
        }
        await using (var rt = EventRuntime.Open(path, new AppLog(dir.File("b.log")), new RuntimeOptions()))
        {
            Assert.Equal(["Start", "Köprü", "Finish"], rt.GetCourse(raceId).Points.Select(e => e.Point.Name));
            Assert.Equal(7500, rt.GetCourse(raceId).Points[1].DistanceM);
            // Start parkurdan çıkarılır: nokta, reader ve bilgisayar ataması yarışta kalır.
            var items = Items(rt.GetCourse(raceId)).Skip(1).ToList();
            Assert.Null(rt.ValidateDistanceCourse(raceId, items, 21097));
            rt.SaveCourse(raceId, items);
            Assert.Contains(rt.Engine.Points, p => p.Id == startId);
            Assert.Equal("Saha PC 1", rt.Readers.Single(r => r.Config.PointId == startId).Config.ComputerName);
        }
        await using (var rt = EventRuntime.Open(path, new AppLog(dir.File("c.log")), new RuntimeOptions()))
        {
            Assert.Equal(["Köprü", "Finish"], rt.GetCourse(raceId).Points.Select(e => e.Point.Name));
        }
    }

    [Fact]
    public async Task Mevcut_yarisin_kontrol_noktalari_ve_parkuru_korunur()
    {
        using var dir = new TempDir();
        string path = dir.File("eski.tcc");
        int raceId;
        using (var db = EventDatabase.Create(path, "Eski", DataClass.Real))
        {
            var s = db.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
            var k = db.SavePoint(new TimingPoint(0, "10K", PointKind.Checkpoint, 2, 10000));
            var f = db.SavePoint(new TimingPoint(0, "Finish", PointKind.Finish, 3, 0));
            raceId = db.SaveRace(new Race(0, "21K", 1, 21097, 1, null, 0)).Id;
            db.SaveCourse(raceId, [new CoursePoint(raceId, s.Id, 1, 0), new CoursePoint(raceId, k.Id, 2, 10000), new CoursePoint(raceId, f.Id, 3, 21097)]);
        }
        await using var rt = EventRuntime.Open(path, new AppLog(dir.File("a.log")), new RuntimeOptions());
        Assert.Equal(3, rt.Engine.Points.Count);
        Assert.Equal(["Start", "10K", "Finish"], rt.GetCourse(raceId).Points.Select(e => e.Point.Name));
    }
}
