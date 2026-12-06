using Timing.App;
using Timing.App.Processing;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 31: çoklu Finish noktası ve mesafe bazlı Finish ataması. SENTETİK veri (gerçek ad / göğüs no / chip yok). Nokta ve mesafe adları
/// yalnızca örnektir; program hiçbir adı sabit kodlamaz (testler farklı adlarla da kurulur).
/// </summary>
public class Revizyon31FinishTests(ITestOutputHelper output)
{
    private static readonly DateTime Day = new(2026, 10, 4);
    private static readonly DateTime Gun = Day.Add(new TimeSpan(9, 0, 0));
    private const string A15 = "058000031a15", B15 = "058000031b15", A21 = "058000031a21", A10 = "058000031a10", A42 = "058000031a42";

    private static RuntimeOptions Quiet => new() { FolderServices = false };

    private static string Line(string chip, DateTime t, byte reader = 1) => IpicoLineBuilder.BuildTagLine(reader, chip, 0, 1, t);

    private static EventRuntime New(TempDir dir, string name) =>
        EventRuntime.CreateNew(dir.File(name + ".tcc"), name, DataClass.Real, new AppLog(dir.File(name + ".log")), Quiet);

    private static string Write(TempDir dir, string name, params string[] lines)
    {
        string path = dir.File(name);
        File.WriteAllLines(path, lines);
        return path;
    }

    private static Race Distance(EventRuntime rt, string name, int meters, string bib, string chip)
    {
        var race = rt.SaveRace(new Race(0, name, 0, meters, 1, null, 0));
        rt.SetGun(race.Id, Gun, "test");
        rt.SaveAthlete(new Athlete(0, bib, chip, "Test", name, race.Id, "TUR", "", "K", "30-34", null));
        return rt.Engine.Races.Single(r => r.Id == race.Id);
    }

    private static AthleteResult Result(EventRuntime rt, string bib) => rt.Engine.GetResult(rt.Engine.Athletes.Single(a => a.Bib == bib).Id)!;

    private static TimingPoint NewFinish(EventRuntime rt, string name) =>
        rt.SavePoint(new TimingPoint(0, name, PointKind.Finish, rt.Engine.Points.Max(p => p.SortOrder) + 1, 0));

    // ------------------------------------------------------------------ 1) tüm mesafeler ortak Finish

    [Fact]
    public async Task Tum_mesafeler_ortak_Finish_kullaninca_onceki_davranis_degismez()
    {
        using var dir = new TempDir();
        await using var rt = New(dir, "ortak");
        int reader = rt.SaveReader(new ReaderConfig(0, "Finish-1", "192.168.1.20", 10000, rt.MainFinish!.Id, false)).Config.Id;
        var k10 = Distance(rt, "10K", 10000, "10", A10);
        var k21 = Distance(rt, "21K", 21097, "21", A21);

        Assert.Single(rt.FinishPoints);
        Assert.Equal(rt.MainFinish.Id, rt.FinishOf(k10.Id)!.Id);              // yeni mesafe: varsayılan ana makinedeki ortak Finish
        Assert.Equal(rt.MainFinish.Id, rt.FinishOf(k21.Id)!.Id);
        Assert.Equal([k10.Id, k21.Id], rt.RacesFinishingAt(rt.MainFinish.Id).Select(r => r.Id));

        rt.ImportPassFile(Write(dir, "f.txt", Line(A10, Gun.AddMinutes(45)), Line(A21, Gun.AddMinutes(95))), reader);
        Assert.Equal(TimeSpan.FromMinutes(45), Result(rt, "10").GunTime);
        Assert.Equal(TimeSpan.FromMinutes(95), Result(rt, "21").GunTime);
        Assert.Equal((0, 0L), (rt.WrongFinishReads().Athletes, rt.WrongFinishReads().Reads));
        Assert.Single(rt.GetReaderGroups(), g => g.IsFinish);
        Assert.DoesNotContain(RaceIntegrity.Run(rt).Findings, f => f.Title.Contains("Yanlış Finish", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ 2) 15K ve 21K farklı Finish + yanlış Finish okuması

    [Fact]
    public async Task Farkli_Finish_15K_21K_gecerli_finish_yalniz_kendi_noktasindan_yanlis_okuma_saklanir_ve_uyarilir()
    {
        using var dir = new TempDir();
        await using var rt = New(dir, "iki");
        var main = rt.MainFinish!;
        var f15 = NewFinish(rt, "Finish Alanı B");                               // ad yalnızca örnek
        int mainReader = rt.SaveReader(new ReaderConfig(0, "Ana Finish", "192.168.1.20", 10000, main.Id, false)).Config.Id;
        var field = rt.SaveReader(new ReaderConfig(0, "B Finish", "10.0.0.30", 10000, f15.Id, false, ComputerName: "Saha PC 2", ComputerIp: "10.0.0.31")).Config;
        var k15 = Distance(rt, "15K", 15000, "15", A15);
        rt.SaveAthlete(new Athlete(0, "16", B15, "Test", "15K-b", k15.Id, "TUR", "", "E", "30-34", null));
        var k21 = Distance(rt, "21K", 21097, "21", A21);

        var view = rt.SetRaceFinish(k15.Id, f15.Id);
        Assert.Equal(f15.Id, view.Points[^1].Point.Id);
        Assert.Equal(15000, view.Points[^1].DistanceM);                          // Finish km = mesafe uzunluğu
        Assert.Equal(f15.Id, rt.FinishOf(k15.Id)!.Id);
        Assert.Equal(main.Id, rt.FinishOf(k21.Id)!.Id);
        Assert.False(rt.IsMainMachineReader(field));                             // ayrı Finish: saha bilgisayarı
        Assert.Equal("Saha PC 2", field.ComputerName);

        rt.ImportPassFile(Write(dir, "ana.txt",
            Line(A15, Gun.AddMinutes(60)),                                       // 15K sporcusu ana (21K) Finish'te: yanlış Finish
            Line(B15, Gun.AddMinutes(70)),                                       // 15K sporcusu YALNIZCA yanlış Finish'te
            Line(A21, Gun.AddMinutes(100))), mainReader);
        rt.ImportPassFile(Write(dir, "b.txt",
            Line(A15, Gun.AddMinutes(75)),
            Line(A21, Gun.AddMinutes(80))), field.Id);                           // 21K sporcusu 15K Finish'inde: yanlış Finish

        Assert.Equal(TimeSpan.FromMinutes(75), Result(rt, "15").GunTime);        // kendi Finish'i (60. dk ana Finish okuması değil)
        Assert.Null(Result(rt, "16").GunTime);                                   // yanlış Finish'teki okuma finish sayılmaz
        Assert.Equal(TimeSpan.FromMinutes(100), Result(rt, "21").GunTime);       // 80. dk 15K Finish okuması değil
        Assert.Equal(1, rt.Engine.GetSummary(k15.Id).Finished);
        Assert.Equal(1, rt.Engine.GetSummary(k21.Id).Finished);
        Assert.Equal(5, rt.Db.RawCount);                                         // ham okumalar silinmedi
        Assert.Equal(TimeSpan.FromMinutes(75), Result(rt, "15").CoursePasses![^1]); // Geçiş Süreleri: kendi Finish'i

        var wrong = rt.WrongFinishReads();
        foreach (string e in wrong.Examples) output.WriteLine(e);
        Assert.Equal((3, 3L), (wrong.Athletes, wrong.Reads));
        var report = RaceIntegrity.Run(rt);
        output.WriteLine(report.ToText());
        Assert.Contains(report.Findings, f => f.Title.Contains("Yanlış Finish", StringComparison.Ordinal));

        // Sayaçlar mesafe bazlı: 15K'nın Finish sayacına 21K sporcusu karışmaz.
        var counts15 = rt.Engine.CountAthletesAtPoints(k15.Id);
        var counts21 = rt.Engine.CountAthletesAtPoints(k21.Id);
        Assert.Equal(1, counts15.GetValueOrDefault(f15.Id));
        Assert.Equal(0, counts15.GetValueOrDefault(main.Id));
        Assert.Equal(1, counts21.GetValueOrDefault(main.Id));
        Assert.Equal(0, counts21.GetValueOrDefault(f15.Id));
    }

    // ------------------------------------------------------------------ 3) üç fiziksel Finish + Reader Yönetimi satırları

    [Fact]
    public async Task Uc_fiziksel_Finish_her_biri_tek_satir_ayni_noktanin_readerlari_ayri_satir_olusturmaz()
    {
        using var dir = new TempDir();
        await using var rt = New(dir, "uc");
        var fa = rt.MainFinish!;
        var fb = NewFinish(rt, "Bitiş Kuzey");
        var fc = NewFinish(rt, "Bitiş Güney");
        Assert.Equal([fa.Id, fb.Id, fc.Id], rt.FinishPoints.Select(p => p.Id)); // ana Finish ilk sırada
        Assert.Throws<InvalidOperationException>(() => NewFinish(rt, "bitiş kuzey"));   // aynı adda ikinci Finish yok

        rt.SaveReader(new ReaderConfig(0, "A-1", "192.168.1.20", 10000, fa.Id, false));
        rt.SaveReader(new ReaderConfig(0, "A-2", "192.168.1.21", 10000, fa.Id, false));
        rt.SaveReader(new ReaderConfig(0, "B-1", "10.0.1.20", 10000, fb.Id, false, ComputerName: "Kuzey PC"));
        rt.SaveReader(new ReaderConfig(0, "B-2", "10.0.1.21", 10000, fb.Id, false, ComputerName: "Kuzey PC"));
        rt.SaveReader(new ReaderConfig(0, "C-1", "10.0.2.20", 10000, fc.Id, false, ComputerName: "Güney PC"));
        var k5 = Distance(rt, "5K", 5000, "5", A10);
        var k10 = Distance(rt, "10K", 10000, "10", A15);
        var k21 = Distance(rt, "21K", 21097, "21", A21);
        var k42 = Distance(rt, "42K", 42195, "42", A42);
        rt.SetRaceFinish(k10.Id, fb.Id);
        rt.SetRaceFinish(k21.Id, fc.Id);
        rt.SetRaceFinish(k42.Id, fc.Id);                                          // bir Finish birden fazla mesafede ortak

        var finishRows = rt.GetReaderGroups().Where(g => g.IsFinish).ToList();
        Assert.Equal(3, finishRows.Count);                                        // mesafe sayısı (4) değil, fiziksel nokta sayısı
        Assert.Equal(finishRows.Count, finishRows.Select(g => g.Point!.Id).Distinct().Count());
        Assert.Equal(2, finishRows.Single(g => g.Point!.Id == fb.Id).Members.Count);
        Assert.Equal([k21.Id, k42.Id], rt.RacesFinishingAt(fc.Id).Select(r => r.Id));
        Assert.Equal([k5.Id], rt.RacesFinishingAt(fa.Id).Select(r => r.Id));

        // Silme kuralları: ana Finish ve kullanılan Finish silinemez; kullanılmayan ek Finish silinebilir (reader'ı yoksa).
        Assert.Contains("ana Finish", Assert.Throws<InvalidOperationException>(() => rt.DeletePoint(fa.Id)).Message);
        Assert.Contains("Mesafe Düzenle", Assert.Throws<InvalidOperationException>(() => rt.DeletePoint(fc.Id)).Message);
        var spare = NewFinish(rt, "Yedek Bitiş");
        Assert.True(rt.DeletePoint(spare.Id));
        // Tür kuralları: Finish türü değişmez; mevcut TP Finish yapılamaz.
        Assert.Throws<InvalidOperationException>(() => rt.SavePoint(fb with { Kind = PointKind.Checkpoint }));
        var tp = rt.SavePoint(new TimingPoint(0, "TP 5", PointKind.Checkpoint, 1, 5000));
        Assert.Throws<InvalidOperationException>(() => rt.SavePoint(tp with { Kind = PointKind.Finish }));
    }

    // ------------------------------------------------------------------ 4) bir Finish başka mesafede ara nokta (TP)

    [Fact]
    public async Task Finish_noktasi_baska_mesafede_TP_olarak_kullanilir_resmi_splits_degismez()
    {
        using var dir = new TempDir();
        await using var rt = New(dir, "tp");
        var main = rt.MainFinish!;
        var f10 = NewFinish(rt, "Finish Köprü");
        int mainReader = rt.SaveReader(new ReaderConfig(0, "Ana", "192.168.1.20", 10000, main.Id, false)).Config.Id;
        int bridgeReader = rt.SaveReader(new ReaderConfig(0, "Köprü", "10.0.0.40", 10000, f10.Id, false, ComputerName: "Köprü PC")).Config.Id;
        var k10 = Distance(rt, "10K", 10000, "10", A10);
        var k21 = Distance(rt, "21K", 21097, "21", A21);
        rt.SetRaceFinish(k10.Id, f10.Id);
        // 21K: 10K'nın Finish alanı 10. km'de ara geçiş; Finish ana makinedeki ortak Finish.
        rt.SaveCourse(k21.Id, [new(f10.Id, f10.Name, PointKind.Finish, 10000), new(main.Id, main.Name, PointKind.Finish, 21097)]);
        Assert.Equal(main.Id, rt.FinishOf(k21.Id)!.Id);
        Assert.Equal([f10.Id, main.Id], rt.Engine.GetCourseLayout(k21.Id).Select(p => p.Id));
        // Parkurun ortasında aynı Finish iki kez / yeni Finish oluşturma reddedilir.
        Assert.ThrowsAny<Exception>(() => rt.SaveCourse(k21.Id, [new(main.Id, main.Name, PointKind.Finish, 10000), new(main.Id, main.Name, PointKind.Finish, 21097)]));
        Assert.ThrowsAny<Exception>(() => rt.SaveCourse(k21.Id, [new(0, "Yeni Bitiş", PointKind.Finish, 10000), new(main.Id, main.Name, PointKind.Finish, 21097)]));

        rt.ImportPassFile(Write(dir, "kopru.txt", Line(A10, Gun.AddMinutes(48)), Line(A21, Gun.AddMinutes(50))), bridgeReader);
        rt.ImportPassFile(Write(dir, "ana.txt", Line(A21, Gun.AddMinutes(105))), mainReader);

        var r21 = Result(rt, "21");
        Assert.Equal(TimeSpan.FromMinutes(105), r21.GunTime);                     // 50. dk köprü geçişi finish sayılmadı
        Assert.Equal<TimeSpan?>([TimeSpan.FromMinutes(50), TimeSpan.FromMinutes(105)], r21.CoursePasses!);
        Assert.Equal(rt.Engine.Points.Count(p => p.Kind == PointKind.Checkpoint), r21.Splits.Length); // resmi Splits / dışa aktarma sütunları değişmedi
        Assert.Equal(TimeSpan.FromMinutes(48), Result(rt, "10").GunTime);
        var counts21 = rt.Engine.CountAthletesAtPoints(k21.Id);
        Assert.Equal(1, counts21.GetValueOrDefault(f10.Id));                       // köprüde ara geçiş sayacı
        Assert.Equal(1, counts21.GetValueOrDefault(main.Id));
        Assert.Equal(0, rt.WrongFinishReads().Athletes);                          // TP olarak kullanılan Finish yanlış Finish değildir

        // Silme kuralı: başka mesafede TP olarak kullanılan Finish de silinemez.
        rt.SetRaceFinish(k10.Id, main.Id);
        Assert.Throws<InvalidOperationException>(() => rt.DeletePoint(f10.Id));
    }

    // ------------------------------------------------------------------ 6 + 7) çevrimdışı ReaderData: nokta adından tanıma, mükerrer dosya

    [Fact]
    public async Task Cevrimdisi_ReaderData_farkli_Finish_dosya_adindan_bagimsiz_taninir_ayni_dosya_mukerrer_olusturmaz()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("YBT"));
        string db = paths.NewRaceFolderDb("Coklu", DataClass.Real);
        string folder = Path.GetDirectoryName(db)!;
        await using var rt = EventRuntime.CreateNew(db, "Coklu", DataClass.Real, new AppLog(db + ".log"), Quiet);
        var main = rt.MainFinish!;
        var f15 = NewFinish(rt, "Finish 15K");
        var k15 = Distance(rt, "15K", 15000, "15", A15);
        var k21 = Distance(rt, "21K", 21097, "21", A21);
        rt.SetRaceFinish(k15.Id, f15.Id);

        // USB ile kopyalanan saha bilgisayarı dosyası: adı nokta söylemiyor; nokta satırdan okunur.
        string rd = Path.Combine(folder, RaceFolder.ReaderDataDir);
        Directory.CreateDirectory(rd);
        string[] lines = [Line(A15, Gun.AddMinutes(77)) + ";Finish 15K", Line(A21, Gun.AddMinutes(79)) + ";Finish 15K", Line(A21, Gun.AddMinutes(101)) + ";" + main.Name];
        File.WriteAllLines(Path.Combine(rd, "usb-kopya.txt"), lines);
        File.SetLastWriteTimeUtc(Path.Combine(rd, "usb-kopya.txt"), DateTime.UtcNow.AddMinutes(-5));

        var scan = rt.ScanReaderData();
        Assert.True(scan.Consistent);
        Assert.Equal(3, scan.Added);
        Assert.Equal(0, rt.UnassignedCount);                                      // yanlış Finish okuması atanamayan değil: fiziksel noktasında saklandı
        Assert.Equal(TimeSpan.FromMinutes(77), Result(rt, "15").GunTime);
        Assert.Equal(TimeSpan.FromMinutes(101), Result(rt, "21").GunTime);
        Assert.Equal(1, rt.WrongFinishReads().Athletes);
        int f15Readers = rt.Readers.Count(r => r.Config.PointId == f15.Id);
        Assert.True(f15Readers >= 1);

        // Aynı dosya başka adla yeniden kopyalandı: mükerrer okuma eklenmez, Finish satırı çoğalmaz.
        File.WriteAllLines(Path.Combine(rd, "usb-kopya (2).txt"), lines);
        File.SetLastWriteTimeUtc(Path.Combine(rd, "usb-kopya (2).txt"), DateTime.UtcNow.AddMinutes(-5));
        long raw = rt.Db.RawCount;
        var again = rt.ScanReaderData();
        Assert.Equal(0, again.Added);
        Assert.Equal(raw, rt.Db.RawCount);
        var finishRows = rt.GetReaderGroups().Where(g => g.IsFinish).ToList();
        Assert.Equal(finishRows.Count, finishRows.Select(g => g.Point!.Id).Distinct().Count());
        Assert.Single(finishRows, g => g.Point!.Id == f15.Id);

        // Belirsiz ad tahmin edilmez: iki mesafede ayrı aynı adlı nokta yoksa da tanımsız ad atanmaz.
        File.WriteAllLines(Path.Combine(rd, "baska.txt"), [Line(A15, Gun.AddMinutes(90)) + ";Finish 30K"]);
        File.SetLastWriteTimeUtc(Path.Combine(rd, "baska.txt"), DateTime.UtcNow.AddMinutes(-5));
        rt.ScanReaderData();
        Assert.Equal(1, rt.UnassignedCount);
        Assert.Equal(f15Readers, rt.Readers.Count(r => r.Config.PointId == f15.Id));
        Assert.DoesNotContain(rt.Engine.Points, p => p.Name == "Finish 30K");    // nokta oluşturulmadı
    }

    // ------------------------------------------------------------------ parkuru kaydedilmemiş mesafe ek Finish'i almaz

    [Fact]
    public async Task Parkuru_kaydedilmemis_mesafe_ek_Finish_noktasini_kendiliginden_almaz()
    {
        // --r31 tanılamasında bulunan hata: parkuru hiç kaydedilmemiş (varsayılan) mesafe, Reader Yönetimi'nden eklenen ikinci Finish
        // noktasını kendi parkuruna dahil ediyor ve o noktadaki okumayı finish sayıyordu.
        using var dir = new TempDir();
        await using var rt = New(dir, "varsayilan");
        var main = rt.MainFinish!;
        var race = Distance(rt, "10K", 10000, "10", A10);
        rt.Db.SaveCourse(race.Id, []);                                            // eski dosya gibi: parkur kaydı yok
        var extra = NewFinish(rt, "Ek Bitiş");
        // Revizyon 32: yeni nokta eklenince varsayılan parkur önce sabitlenir (nokta o mesafeye kendiliğinden girmez).
        Assert.False(rt.GetCourse(race.Id).IsDefault);
        Assert.DoesNotContain(extra.Id, rt.GetCourse(race.Id).Points.Select(e => e.Point.Id));
        // Revizyon 31 kuralı ayrıca: ek Finish varken parkur kaydı hiç olmayan (eski dosya) mesafe yine yalnızca ana Finish'i kullanır.
        rt.Db.SaveCourse(race.Id, []);
        rt.Rebuild();
        Assert.True(rt.GetCourse(race.Id).IsDefault);
        int extraReader = rt.SaveReader(new ReaderConfig(0, "Ek", "10.0.0.60", 10000, extra.Id, false)).Config.Id;
        int mainReader = rt.SaveReader(new ReaderConfig(0, "Ana", "192.168.1.20", 10000, main.Id, false)).Config.Id;

        Assert.Equal([main.Id], rt.GetCourse(race.Id).Points.Where(e => e.Point.Kind == PointKind.Finish).Select(e => e.Point.Id));
        Assert.Equal(main.Id, rt.FinishOf(race.Id)!.Id);
        rt.ImportPassFile(Write(dir, "ek.txt", Line(A10, Gun.AddMinutes(40))), extraReader);
        Assert.Null(Result(rt, "10").GunTime);                                     // ek Finish'teki okuma finish değil
        Assert.DoesNotContain(extra.Id, rt.Engine.GetCourseLayout(race.Id).Select(p => p.Id));
        rt.ImportPassFile(Write(dir, "ana.txt", Line(A10, Gun.AddMinutes(44))), mainReader);
        Assert.Equal(TimeSpan.FromMinutes(44), Result(rt, "10").GunTime);
        Assert.Equal(2, rt.Db.RawCount);
    }

    // ------------------------------------------------------------------ 9) yeniden açılışta atamalar korunur

    [Fact]
    public async Task Finish_atamalari_yeniden_acilista_korunur()
    {
        using var dir = new TempDir();
        string path = dir.File("kalici.tcc");
        int f15Id, k15Id, k21Id, mainId;
        await using (var rt = EventRuntime.CreateNew(path, "kalici", DataClass.Real, new AppLog(dir.File("a.log")), Quiet))
        {
            mainId = rt.MainFinish!.Id;
            f15Id = NewFinish(rt, "Finish Doğu").Id;
            k15Id = Distance(rt, "15K", 15000, "15", A15).Id;
            k21Id = Distance(rt, "21K", 21097, "21", A21).Id;
            rt.SetRaceFinish(k15Id, f15Id);
        }
        await using (var again = EventRuntime.Open(path, new AppLog(dir.File("b.log")), Quiet))
        {
            Assert.Equal(f15Id, again.FinishOf(k15Id)!.Id);
            Assert.Equal(mainId, again.FinishOf(k21Id)!.Id);
            Assert.Equal(mainId, again.MainFinish!.Id);                           // ana Finish değişmedi
            Assert.Equal(2, again.FinishPoints.Count);
        }
    }

    // ------------------------------------------------------------------ 8) eski yarışlar

    private static void LegacyFolder(string folder, string finish10, string finish21, string[]? tagMap)
    {
        string rd = Path.Combine(folder, "ReaderData");
        Directory.CreateDirectory(rd);
        File.WriteAllLines(Path.Combine(folder, "EventData.txt"),
        [
            "'Distance;Status;Mintime,Maxtime,Lapdistance;StartMats;NoLaps;LapTimeType;StartTimeInTicks;CheckPoints",
            $"10K;1;0,0,0;True;1;Cumulative;{Gun.Ticks};Start#{finish10}^10000",
            $"21K;1;0,0,0;True;1;Cumulative;{Gun.Ticks};Start#TP5^5000#{finish21}^21097",
        ]);
        File.WriteAllLines(Path.Combine(folder, "Contestants.txt"),
        [
            "'Firstname;Middlename;Lastname;Bibnumber;Lapcorrection;Affiliation;Category;Distance;Email;Phone;ExtraInfo;State",
            "Test;;Bir;10;0;TUR;M;10K;;;Gender#Male;Normal",
            "Test;;İki;21;0;TUR;F;21K;;;Gender#Female;Normal",
        ]);
        if (tagMap is not null) File.WriteAllLines(Path.Combine(folder, "TagMap.txt"), tagMap);
        File.WriteAllLines(Path.Combine(rd, "Start-FSLS.txt"), [Line(A10, Gun.AddSeconds(20)) + ";Start", Line(A21, Gun.AddSeconds(25)) + ";Start"]);
        File.WriteAllLines(Path.Combine(rd, "F1-FSLS.txt"), [Line(A10, Gun.AddMinutes(46), 2) + ";" + finish10]);
        File.WriteAllLines(Path.Combine(rd, "F2-FSLS.txt"), [Line(A21, Gun.AddMinutes(104), 3) + ";" + finish21]);
        foreach (string f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(-5));
    }

    [Fact]
    public async Task Eski_yarista_farkli_adli_Finish_istasyonlari_ayri_Finish_noktasi_olur()
    {
        using var dir = new TempDir();
        string folder = dir.File("YBT\\Eski");
        LegacyFolder(folder, "Finish", "Finish HM", ["Num,Tag", $"10,{A10}", $"21,{A21}"]);
        string db = Path.Combine(folder, RaceFolder.DbFileName);
        var report = EventRuntime.CreateFromLegacyFolder(folder, db, new AppLog(dir.File("l.log")), Quiet);
        foreach (string n in report.Notes) output.WriteLine(n);
        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("o.log")), Quiet);
        var k10 = rt.Engine.Races.Single(r => r.Name == "10K");
        var k21 = rt.Engine.Races.Single(r => r.Name == "21K");
        Assert.Equal(2, rt.FinishPoints.Count);
        Assert.Equal("Finish", rt.FinishOf(k10.Id)!.Name);
        Assert.Equal("Finish HM", rt.FinishOf(k21.Id)!.Name);
        Assert.Equal(rt.MainFinish!.Id, rt.FinishOf(k10.Id)!.Id);
        Assert.Contains(report.Notes, n => n.Contains("ayrı Finish ölçüm noktası", StringComparison.Ordinal));
        Assert.Equal(TimeSpan.FromMinutes(46), Result(rt, "10").GunTime);
        Assert.Equal(TimeSpan.FromMinutes(104), Result(rt, "21").GunTime);
        Assert.Equal(0, rt.UnassignedCount);
    }

    [Fact]
    public async Task Eski_tek_Finishli_yarista_tek_Finish_kalir_sonuclar_degismez()
    {
        using var dir = new TempDir();
        string folder = dir.File("YBT\\Tek");
        LegacyFolder(folder, "Finish", "Finish", ["Num,Tag", $"10,{A10}", $"21,{A21}"]);
        string db = Path.Combine(folder, RaceFolder.DbFileName);
        EventRuntime.CreateFromLegacyFolder(folder, db, new AppLog(dir.File("l.log")), Quiet);
        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("o.log")), Quiet);
        Assert.Single(rt.FinishPoints);
        Assert.All(rt.Engine.Races, r => Assert.Equal(rt.MainFinish!.Id, rt.FinishOf(r.Id)!.Id));
        Assert.Equal(TimeSpan.FromMinutes(46), Result(rt, "10").GunTime);
        Assert.Equal(TimeSpan.FromMinutes(104), Result(rt, "21").GunTime);
        Assert.Single(rt.GetReaderGroups(), g => g.IsFinish);
    }

    [Fact]
    public async Task Eski_yarista_tanınmayan_TagMap_aktarimi_durdurmaz_chip_baglanmaz_nedeni_raporlanir()
    {
        // Revizyon 31 sırasında bulunan hata: TagMap tanınmayınca BindLegacyTagMap null dönüyor, aktarım NullReferenceException ile duruyordu.
        using var dir = new TempDir();
        string folder = dir.File("YBT\\Bozuk");
        LegacyFolder(folder, "Finish", "Finish", ["bu bir tag listesi değil", "xyz"]);
        string db = Path.Combine(folder, RaceFolder.DbFileName);
        var report = EventRuntime.CreateFromLegacyFolder(folder, db, new AppLog(dir.File("l.log")), Quiet);
        foreach (string n in report.Notes) output.WriteLine(n);
        Assert.Contains(report.Notes, n => n.Contains("TagMap", StringComparison.Ordinal));
        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("o.log")), Quiet);
        Assert.Equal(2, rt.Engine.Athletes.Count(a => !a.IsUnregistered));
        Assert.All(rt.Engine.Athletes.Where(a => !a.IsUnregistered), a => Assert.Equal("", a.ChipId));
        Assert.True(rt.Db.RawCount + rt.Db.CountUnassigned() > 0);                // ham satırlar saklandı
    }
}
