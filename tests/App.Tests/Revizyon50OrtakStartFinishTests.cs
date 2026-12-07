using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 50: "Start / Finish Aynı Yer" (ortak halı) ve ortak noktada tek cihaz seçimi. SENTETİK yarışlar (gerçek yarış bilgisi yok);
/// reader adresleri belgeleme aralığından (192.0.2.x), bağlantı kurulmaz.
/// </summary>
public class Revizyon50OrtakStartFinishTests
{
    private static readonly DateTime Gun = new(2027, 5, 9, 9, 0, 0);

    private static RuntimeOptions Options() => new() { FolderServices = false };

    private static EventRuntime NewRace(TempDir dir, string name = "R50 Test")
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), name, DataClass.Real, new AppLog(dir.File("log")), Options());
        rt.SaveRaceInfo(name, Gun.Date, "Test");
        rt.BeginSetup();
        return rt;
    }

    /// <summary>Envanter: ilk üç reader'a adres verilir (bağlantı planı denetimi için); bilgisayar bağları boş.</summary>
    private static DeviceInventory Inventory()
    {
        var inv = DeviceInventory.CreateDefault();
        inv.Readers = [.. inv.Readers.Select((r, i) => i < 3 ? r with { Ip = $"192.0.2.{11 + i}", Port = 10000 } : r)];
        return inv;
    }

    private static InventoryReader[] R(DeviceInventory inv, params int[] n) => [.. n.Select(i => inv.Reader(DeviceInventory.ReaderKey(i))!)];

    private static Race[] ThreeRaces(EventRuntime rt) =>
        [rt.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 0)), rt.SaveRace(new Race(0, "10K", 0, 10000, 2, null, 0)), rt.SaveRace(new Race(0, "21K", 0, 21000, 3, null, 0))];

    private static PointDevices PointOf(EventRuntime rt, int raceId, int pointId) =>
        rt.GetDeviceTree().Races.Single(r => r.Race.Id == raceId).Points.Single(p => p.Point.Id == pointId);

    [Fact]
    public async Task Tum_mesafeler_ortak_start_finish_tek_alan_ana_makine_varsayilan()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var races = ThreeRaces(rt);
        foreach (var r in races) rt.SetSharedStartFinish(r.Id, true);

        var groups = rt.GetSharedStartFinishGroups();
        var g = Assert.Single(groups);                                                       // üç Start/Finish yapılandırması DEĞİL, tek alan
        Assert.True(g.IsMainFinish);
        Assert.Equal(rt.MainFinish!.Id, g.Point.Id);
        Assert.Equal(["5K", "10K", "21K"], g.Races.Select(r => r.Name));
        Assert.Empty(g.FinishOnly);
        foreach (var r in races)
        {
            Assert.Equal(StartFinishLayout.Shared, rt.Engine.Races.Single(x => x.Id == r.Id).Layout);
            var p = PointOf(rt, r.Id, g.Point.Id);
            Assert.Equal(ComputerRole.Main, Assert.Single(p.Computers).Computer.Role);       // varsayılan bilgisayar Ana Makine
            // Revizyon 54 (kullanıcı isteği): ortak Start / Finish ana makinede — reader ana ekrandan IP ile bağlanır; reader'ın henüz olmaması
            // kurulumu ENGELLEMEZ (önceden "reader seçilmedi" ile adım engelleniyordu), hazırlıkta uyarı olarak görünür.
            Assert.Empty(p.Problems);
            Assert.True(p.MainDirect);
        }
        Assert.DoesNotContain(rt.GetSetupSummary().Blocking, i => i.Step == SetupStep.Readers);
        Assert.Equal(SetupStatus.Warning, rt.GetSetupSummary().Items.Single(i => i.Step == SetupStep.Readers).Status);
        // Min Lap girilmeden ortak halı kurulumu tamamlanamaz (start tekrar okuması finiş sayılabilir).
        Assert.Contains("En Kısa Geçerli Derece", rt.DistanceSetupProblem(races[0].Id));
    }

    [Fact]
    public async Task Uc_reader_ana_makinede_bir_kez_secilir_butun_mesafelere_uygulanir_mukerrer_baglanti_yok()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var inv = Inventory();
        rt.Inventory = inv;
        var races = ThreeRaces(rt);
        foreach (var r in races) rt.SetSharedStartFinish(r.Id, true);
        int point = rt.MainFinish!.Id;

        rt.AssignInventoryDevices(point, null, R(inv, 1, 2, 3));
        Assert.Equal(3, rt.Readers.Count(r => r.Config.PointId == point));                   // 3 fiziksel kayıt — mesafe başına kopya YOK
        foreach (var r in races)
        {
            var p = PointOf(rt, r.Id, point);
            Assert.Equal(3, Assert.Single(p.Computers).Readers.Count);
            Assert.Empty(p.Problems);
        }
        // Reader Yönetimi: Finish noktası tek satır, aynı fiziksel cihaz tekrarlanmaz.
        var finishRows = rt.GetReaderGroups().Where(x => x.Point?.Id == point).ToList();
        Assert.Equal(3, Assert.Single(finishRows).Physical.Count);
        // Bağlantı planı: her host:port bir kez.
        var plan = rt.PlanConnectAll().Connect;
        Assert.Equal(3, plan.Count);
        Assert.Equal(3, plan.Select(x => (x.Config.Host, x.Config.Port)).Distinct().Count());

        // Ortak atama değişince bütün mesafeler güncellenir (bir reader çıkarılır).
        rt.AssignInventoryDevices(point, null, R(inv, 1, 3));
        foreach (var r in races) Assert.Equal(2, Assert.Single(PointOf(rt, r.Id, point).Computers).Readers.Count);
    }

    [Fact]
    public async Task Ayri_start_finish_mesafesi_bagimsiz_uzak_finish_ve_ortak_nokta_ayni_yarista()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var races = ThreeRaces(rt);
        var main = rt.MainFinish!;
        // 21K: başka lokasyonda (uzak) ortak Start/Finish — ek Finish ölçüm noktası.
        var remote = rt.SavePoint(new TimingPoint(0, "Uzak Finish", PointKind.Finish, rt.Engine.Points.Max(p => p.SortOrder) + 1, 0));
        rt.SaveCourse(races[2].Id, [new CourseEditItem(remote.Id, remote.Name, PointKind.Finish, 21000)]);
        // 10K: ayrı Start (işaretsiz), Finish ana Finish.
        var start = rt.SavePoint(new TimingPoint(0, "Start 10K", PointKind.Start, 1, 0));
        rt.SaveCourse(races[1].Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 10000)]);

        rt.SetSharedStartFinish(races[0].Id, true);
        rt.SetSharedStartFinish(races[2].Id, true);

        var groups = rt.GetSharedStartFinishGroups();
        Assert.Equal(2, groups.Count);
        Assert.True(groups[0].IsMainFinish);
        Assert.Equal(["5K"], groups[0].Races.Select(r => r.Name));
        Assert.Equal(["10K"], groups[0].FinishOnly.Select(r => r.Name));                     // aynı Finish halısı, Start'ı ayrı
        Assert.False(groups[1].IsMainFinish);
        Assert.Equal(remote.Id, groups[1].Point.Id);
        Assert.Empty(PointOf(rt, races[2].Id, remote.Id).Computers);                          // uzak noktaya ana makine kendiliğinden bağlanmaz

        // Ayrı Start'lı mesafe: Start ve Finish farklı noktalar, ayrı bilgisayar / reader alabilir.
        var slots10 = rt.Engine.GetCourseSlots(races[1].Id);
        Assert.Equal((start.Id, PointKind.Start), (slots10[0].Point.Id, slots10[0].Role));
        Assert.Equal((main.Id, PointKind.Finish), (slots10[^1].Point.Id, slots10[^1].Role));
        var pc = rt.AddComputerAtPoint("Saha PC 1", "", ComputerRole.Field, start.Id);
        rt.AddReaderAt(pc.Id, start.Id, "Start 10K-1", "192.0.2.21", 10001);
        Assert.Equal("Saha PC 1", Assert.Single(PointOf(rt, races[1].Id, start.Id).Computers).Computer.Name);

        // Ortak halılı mesafeler: Start yuvası kendi Finish noktası (Geçiş Süreleri'nde Start ve Finish ayrı).
        var slots21 = rt.Engine.GetCourseSlots(races[2].Id);
        Assert.Equal([(remote.Id, PointKind.Start), (remote.Id, PointKind.Finish)], slots21.Select(s => (s.Point.Id, s.Role)));
        var slots5 = rt.Engine.GetCourseSlots(races[0].Id);
        Assert.Equal([(main.Id, PointKind.Start), (main.Id, PointKind.Finish)], slots5.Select(s => (s.Point.Id, s.Role)));
    }

    [Fact]
    public async Task Ortak_halida_gun_ve_mat_time_start_ve_finish_ayri_gecis_belirsiz_gecis_finis_sayilmaz()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = rt.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 0));
        rt.SetSharedStartFinish(race.Id, true);
        race = rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { MinLapSeconds = 600, GunTime = Gun });
        int reader = rt.SaveReader(new ReaderConfig(0, "Finish 1", "192.0.2.50", 10000, rt.MainFinish!.Id, false)).Config.Id;
        var a = rt.SaveAthlete(new Athlete(0, "1", "058000005001", "A", "Bir", race.Id, "TUR", "", "K", "30-34", null));
        var b = rt.SaveAthlete(new Athlete(0, "2", "058000005002", "B", "İki", race.Id, "TUR", "", "E", "30-34", null));
        string file = dir.File("finish.txt");
        File.WriteAllLines(file,
        [
            IpicoLineBuilder.BuildTagLine(0, a.ChipId, 0, 1, Gun.AddSeconds(20)),           // start halısı
            IpicoLineBuilder.BuildTagLine(0, a.ChipId, 0, 2, Gun.AddSeconds(21)),           // aynı geçişte tekrar okuma
            IpicoLineBuilder.BuildTagLine(0, a.ChipId, 0, 1, Gun.AddMinutes(25)),           // finiş
            IpicoLineBuilder.BuildTagLine(0, b.ChipId, 0, 1, Gun.AddSeconds(40)),           // yalnızca start (Min Lap dolmadan)
        ]);
        var imported = rt.ImportPassFile(file, reader);
        Assert.Equal(4, imported.Added);
        Assert.Equal(4, rt.Db.RawCount);                                                    // ham okumalar korunur

        var ra = rt.Engine.GetResult(a.Id)!;
        Assert.Equal(AthleteStatus.Finished, ra.Status);
        Assert.Equal(TimeSpan.FromMinutes(25), ra.GunTime);
        Assert.Equal(TimeSpan.FromMinutes(25) - TimeSpan.FromSeconds(21), ra.MatTime);       // start = geçişin son görülmesi
        Assert.Equal(2, ra.CourseTimes!.Length);
        Assert.Equal(Gun.AddSeconds(21), ra.CourseTimes[0]);                                 // Start
        Assert.Equal(Gun.AddMinutes(25), ra.CourseTimes[1]);                                 // Finish
        Assert.Equal([true, true], ra.CourseReached!);

        var rb = rt.Engine.GetResult(b.Id)!;
        Assert.NotEqual(AthleteStatus.Finished, rb.Status);                                  // tek start geçişi finiş yapılmaz
        Assert.Null(rb.GunTime);
        Assert.Equal(Gun.AddSeconds(40), rb.CourseTimes![0]);
        Assert.Null(rb.CourseTimes[1]);
    }

    [Fact]
    public async Task Ortak_halida_manuel_giris_dogru_satira_gider_start_ve_finish_ayri_satir()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = rt.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 0));
        rt.SetSharedStartFinish(race.Id, true);
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { MinLapSeconds = 600, GunTime = Gun });
        int reader = rt.SaveReader(new ReaderConfig(0, "Finish 1", "192.0.2.50", 10000, rt.MainFinish!.Id, false)).Config.Id;
        var a = rt.SaveAthlete(new Athlete(0, "7", "058000005007", "A", "Yedi", race.Id, "TUR", "", "K", "30-34", null));
        string file = dir.File("s.txt");
        File.WriteAllLines(file, [IpicoLineBuilder.BuildTagLine(0, a.ChipId, 0, 1, Gun.AddSeconds(30))]);
        rt.ImportPassFile(file, reader);

        var sheet = rt.GetManualSheet("7", out _)!;
        Assert.Equal([PointKind.Start, PointKind.Finish], sheet.Rows.Select(r => r.Role));
        Assert.All(sheet.Rows, r => Assert.Equal(rt.MainFinish!.Id, r.Point.Id));            // aynı fiziksel nokta, iki mantıksal geçiş
        Assert.Equal(PassSource.Real, sheet.Rows[0].Source);
        Assert.Equal(PassSource.Missing, sheet.Rows[1].Source);
        var check = rt.CheckManualInputs(sheet, [new ManualInput(rt.MainFinish!.Id, ManualInputMode.Clock, "09:28:00", sheet.Rows[1].Index)]);
        Assert.DoesNotContain(check.Issues, i => i.Level == IssueLevel.Error);
        Assert.Equal(1, Assert.Single(check.Entries).SlotIndex);                              // Finish satırı (Start satırına yazılmaz)
    }

    [Fact]
    public async Task Atamalar_ve_ortak_secim_yeniden_acilinca_korunur_yeni_yaris_devralmaz()
    {
        using var dir = new TempDir();
        string path = dir.File(RaceFolder.DbFileName);
        var inv = Inventory();
        int point;
        await using (var rt = NewRace(dir))
        {
            rt.Inventory = inv;
            foreach (var r in ThreeRaces(rt)) rt.SetSharedStartFinish(r.Id, true);
            point = rt.MainFinish!.Id;
            rt.AssignInventoryDevices(point, null, R(inv, 1, 2, 3));
        }
        await using (var again = EventRuntime.Open(path, new AppLog(dir.File("log2")), Options()))
        {
            Assert.All(again.Engine.Races, r => Assert.Equal(StartFinishLayout.Shared, r.Layout));
            var g = Assert.Single(again.GetSharedStartFinishGroups());
            Assert.Equal(3, g.Races.Count);
            Assert.Equal(3, again.Readers.Count(r => r.Config.PointId == point));
            Assert.All(again.Engine.Races, r => Assert.Equal(PointKind.Start, again.Engine.GetCourseSlots(r.Id)[0].Role));

            // İşaret kaldırılınca yeniden değerlendirilir: ortak cihazlar silinmez (diğer mesafeler kullanıyor).
            var k5 = again.Engine.Races.Single(r => r.Name == "5K");
            again.SetSharedStartFinish(k5.Id, false);
            Assert.Equal(StartFinishLayout.Separate, again.Engine.Races.Single(r => r.Id == k5.Id).Layout);
            Assert.Equal(PointKind.Finish, Assert.Single(again.Engine.GetCourseSlots(k5.Id)).Role);
            Assert.Equal(3, again.Readers.Count(r => r.Config.PointId == point));
            var g2 = Assert.Single(again.GetSharedStartFinishGroups());
            Assert.Equal(["10K", "21K"], g2.Races.Select(r => r.Name));
            Assert.Equal(["5K"], g2.FinishOnly.Select(r => r.Name));
        }

        using var dir2 = new TempDir();
        await using var fresh = NewRace(dir2, "R50 Yeni");
        fresh.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 0));
        Assert.All(fresh.Engine.Races, r => Assert.Equal(StartFinishLayout.Separate, r.Layout));
        Assert.Empty(fresh.GetSharedStartFinishGroups());
        Assert.Empty(fresh.Readers);
        Assert.Empty(fresh.GetDeviceTree().Races.Single().Points.Single().Computers);
    }

    [Fact]
    public async Task Ayri_startta_gecis_varsa_ortak_yapilamaz_parkur_ve_okumalar_degismez()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        var main = rt.MainFinish!;
        var start = rt.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        rt.SaveCourse(race.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 10000)]);
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { GunTime = Gun });
        int reader = rt.SaveReader(new ReaderConfig(0, "Start 1", "192.0.2.60", 10000, start.Id, false)).Config.Id;
        var a = rt.SaveAthlete(new Athlete(0, "1", "058000005101", "A", "Bir", race.Id, "TUR", "", "K", "30-34", null));
        string file = dir.File("start.txt");
        File.WriteAllLines(file, [IpicoLineBuilder.BuildTagLine(0, a.ChipId, 0, 1, Gun.AddSeconds(15))]);
        rt.ImportPassFile(file, reader);

        var ex = Assert.Throws<InvalidOperationException>(() => rt.SetSharedStartFinish(race.Id, true));
        Assert.Contains("geçiş kayıtları var", ex.Message);
        Assert.Equal(StartFinishLayout.Separate, rt.Engine.Races.Single(r => r.Id == race.Id).Layout);
        Assert.Equal([start.Id, main.Id], rt.GetCourse(race.Id).Points.Select(e => e.Point.Id));
        Assert.Equal(1, rt.Db.RawCount);

        // Geçişi olmayan mesafede ayrı Start yalnızca bu parkurdan çıkar; nokta ve reader'ı silinmez.
        var other = rt.SaveRace(new Race(0, "5K", 0, 5000, 2, null, 0));
        rt.SaveCourse(other.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 5000)]);
        rt.SetSharedStartFinish(other.Id, true);
        Assert.Equal([main.Id], rt.GetCourse(other.Id).Points.Select(e => e.Point.Id));
        Assert.Contains(rt.Engine.Points, p => p.Id == start.Id);
        Assert.Contains(rt.Readers, r => r.Config.Id == reader);
        Assert.Equal([start.Id, main.Id], rt.GetCourse(race.Id).Points.Select(e => e.Point.Id));
    }
}
