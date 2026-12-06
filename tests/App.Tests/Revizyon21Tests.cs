using System.Security.Cryptography;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 21: yarış klasörü mimarisi ve otomatik ReaderData sistemi. Her yarış kendi klasöründe (YBT.db + metin dosyaları + Export / Import /
/// ReaderData / Backup); ReaderData dosyaları satır içeriğine göre (chip → sporcu → mesafe → o mesafenin noktası) dağıtılır; mükerrer dosya
/// ve satır düzeyinde engellenir; kesinleştirilmiş yarışta onay beklenir; bozuk veritabanı kurtarılır. Tüm veriler sentetiktir.
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon21Tests(ITestOutputHelper output)
{
    private static readonly DateTime G10 = new(2026, 11, 1, 9, 0, 0), G5 = new(2026, 11, 1, 9, 30, 0);
    private const string C1 = "058000000a01", C2 = "058000000a02", C3 = "058000000a03", CX = "058000000f99";
    private const string AbPacket = "ab0100020304ff";

    private static string L(string chip, DateTime t, string point) => IpicoLineBuilder.BuildTagLine(1, chip, 0, 1, t) + ";" + point;

    private static RuntimeOptions Quiet => new() { FolderServices = false };

    /// <summary>Dosyayı yazar ve "kopyalama tamamlandı" sayılacak kadar eski tarih verir.</summary>
    private static string Put(string folder, string rel, params string[] lines)
    {
        string path = Path.Combine(folder, RaceFolder.ReaderDataDir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, lines);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(-10));
        return path;
    }

    private static void Age(string path) => File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(-10));

    /// <summary>
    /// İki mesafe, BAĞIMSIZ Start noktaları (ikisi de "Start" adlı), 10K'da 5K TP, ortak ana Finish. A, B: 10K; C: 5K. Reader yok
    /// (ReaderData dosyaları için bağlantısız dosya reader'ı kendiliğinden oluşur).
    /// </summary>
    private static EventRuntime Setup(string db, string name, RuntimeOptions? options = null, AppLog? log = null)
    {
        var rt = EventRuntime.CreateNew(db, name, DataClass.Real, log ?? new AppLog(db + ".log"), options ?? Quiet);
        var finish = rt.MainFinish!;
        var k10 = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        var k5 = rt.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 0));
        rt.SaveCourse(k10.Id, [new(0, "Start", PointKind.Start, 0), new(0, "5K", PointKind.Checkpoint, 5000), new(finish.Id, finish.Name, PointKind.Finish, 10000)]);
        rt.SaveCourse(k5.Id, [new(0, "Start", PointKind.Start, 0), new(finish.Id, finish.Name, PointKind.Finish, 5000)]);
        rt.SaveAthlete(new Athlete(0, "1", C1, "Ada", "Koş", k10.Id, "TUR", "", "K", "30-34", null));
        rt.SaveAthlete(new Athlete(0, "2", C2, "Can", "Koş", k10.Id, "TUR", "", "E", "30-34", null));
        rt.SaveAthlete(new Athlete(0, "3", C3, "Ece", "Hız", k5.Id, "TUR", "", "K", "18-29", null));
        rt.SetGun(k10.Id, G10, "test");
        rt.SetGun(k5.Id, G5, "test");
        return rt;
    }

    private static AthleteResult R(EventRuntime rt, string bib) => rt.Engine.GetResult(rt.Engine.Athletes.Single(a => a.Bib == bib).Id)!;

    private static string Snapshot(EventRuntime rt) => string.Join("\n", rt.Engine.Athletes.OrderBy(a => a.Bib).Select(a => rt.Engine.GetResult(a.Id)!)
        .Select(r => $"{r.GunTime}|{r.MatTime}|{r.FirstLap}|{r.FinishTime}|{string.Join(",", r.CoursePasses ?? [])}"));

    private static async Task Until(Func<bool> condition, int seconds = 20)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && sw.Elapsed.TotalSeconds < seconds) await Task.Delay(100);
    }

    [Fact]
    public async Task Yeni_yaris_klasoru_alt_klasorleri_metin_dosyalarini_ve_benzersiz_kimligi_olusturur()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("YBT"));
        string db1 = paths.NewRaceFolderDb("Bahar Koşusu", DataClass.Real);
        string db2 = paths.NewRaceFolderDb("Bahar Koşusu", DataClass.Real);      // aynı ad: üzerine yazılmaz
        string sim = paths.NewRaceFolderDb("Deneme", DataClass.Sim);
        Assert.NotEqual(Path.GetDirectoryName(db1), Path.GetDirectoryName(db2));
        Assert.Equal("Bahar Koşusu (2)", Path.GetFileName(Path.GetDirectoryName(db2)));
        Assert.Equal(RaceFolder.DbFileName, Path.GetFileName(db1));
        Assert.StartsWith(paths.SimRacesRoot, sim, StringComparison.OrdinalIgnoreCase);       // simülasyon ayrı kökte
        Assert.False(sim.StartsWith(paths.RacesRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

        string id1, id2;
        string f1 = Path.GetDirectoryName(db1)!;
        await using (var rt1 = Setup(db1, "Bahar Koşusu", new RuntimeOptions()))
        await using (var rt2 = EventRuntime.CreateNew(db2, "Bahar Koşusu", DataClass.Real, new AppLog(dir.File("2.log")), new RuntimeOptions()))
        {
            id1 = rt1.Db.EventId;
            id2 = rt2.Db.EventId;
            Assert.Equal(f1, rt1.RaceFolderPath);
            // Yeni yarış yalnızca Finish ile başlar (Start / TP bu testte parkur düzenlenerek eklendi).
            Assert.Single(rt2.Engine.Points);
            Assert.Equal(PointKind.Finish, rt2.Engine.Points[0].Kind);
        }
        Assert.NotEqual(id1, id2);
        foreach (string sub in RaceFolder.SubFolders) Assert.True(Directory.Exists(Path.Combine(f1, sub)), sub);
        foreach (string file in new[] { RaceFolder.EventDataFile, RaceFolder.EventSettingsFile, RaceFolder.ContestantsFile, RaceFolder.TagMapFile, RaceFolder.QuickExportFile, RaceFolder.ExtrasFile })
        {
            Assert.True(File.Exists(Path.Combine(f1, file)), file);
        }
        // Eski programla uyumlu biçimler (sentetik içerik).
        string[] ev = File.ReadAllLines(Path.Combine(f1, RaceFolder.EventDataFile));
        Assert.Contains(ev, l => l.StartsWith("10K;", StringComparison.Ordinal) && l.Contains($";{G10.Ticks};", StringComparison.Ordinal) && l.Contains("5K^5000", StringComparison.Ordinal));
        Assert.Equal("Num,Tag", File.ReadAllLines(Path.Combine(f1, RaceFolder.TagMapFile))[0]);
        Assert.Contains($"1,{C1}", File.ReadAllLines(Path.Combine(f1, RaceFolder.TagMapFile)));
        Assert.Contains(File.ReadAllLines(Path.Combine(f1, RaceFolder.EventSettingsFile)), l => l == "YBT.EventId," + id1);
        Assert.StartsWith("Pl;Bib;Name;Distance", File.ReadAllLines(Path.Combine(f1, RaceFolder.QuickExportFile))[0].TrimStart('﻿'), StringComparison.Ordinal);
        // Eski program klasörü olarak listelenmez; YBT yarış klasörü olarak listelenir.
        Assert.False(LegacyRaceFolder.IsRaceFolder(f1));
        Assert.DoesNotContain(f1, LegacyRaceFolder.FindRaceFolders(paths.RacesRoot));
        var list = paths.ListEvents();
        Assert.Contains(list, e => string.Equals(e.Path, db1, StringComparison.OrdinalIgnoreCase) && e.EventId == id1 && !e.Damaged);
        Assert.Equal(2, list.Count);                                             // veritabanı olmayan boş klasör listelenmez
    }

    [Fact]
    public async Task ReaderData_satirlari_sporcunun_mesafesine_gore_dagitilir_belirsiz_saklanir_ab_gecis_sayilmaz()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("YBT"));
        string db = paths.NewRaceFolderDb("Yarış", DataClass.Real);
        string folder = Path.GetDirectoryName(db)!;
        await using var rt = Setup(db, "Yarış");
        int points = rt.Engine.Points.Count;
        // Dosya adları bilerek yanıltıcı: nokta içerikten alınır.
        Put(folder, @"USB1\Start-FSLS.txt", L(C1, G10.AddSeconds(20), "Start"), L(C3, G5.AddSeconds(15), "Start"), L(CX, G10.AddSeconds(25), "Start"));
        Put(folder, @"USB1\bilinmeyen-ad.txt", L(C1, G10.AddMinutes(25), "5K"), L(C3, G5.AddMinutes(10), "5K"), L(C1, G10.AddMinutes(30), "HM"));
        Put(folder, "Finish-A.txt", L(C1, G10.AddMinutes(50), "Finish"), L(C3, G5.AddMinutes(22), "Finish"), AbPacket + ";Finish");
        Put(folder, "Finish-B.txt", L(C1, G10.AddMinutes(50), "Finish"), L(C2, G10.AddMinutes(55), "Finish"));
        File.WriteAllText(Path.Combine(folder, RaceFolder.ReaderDataDir, "notlar.txt"), "reader verisi değil");
        Age(Path.Combine(folder, RaceFolder.ReaderDataDir, "notlar.txt"));

        var r = rt.ScanReaderData();
        foreach (string w in r.Warnings) output.WriteLine("uyarı: " + w);
        Assert.Equal(points + 0, rt.Engine.Points.Count);                         // HM oluşturulmadı
        Assert.Contains(@"notlar.txt", r.Unsupported.Select(Path.GetFileName));
        Assert.Equal(1, r.Reports);                                                // ab cihaz paketi: geçiş değil
        Assert.Equal(3, r.Unassigned);                                             // CX Start (iki bağımsız Start: belirsiz), C3 "5K" (5K parkurunda yok), C1 HM
        Assert.Equal(1, r.Duplicates);                                             // Finish-B'deki aynı ham satır
        Assert.Equal(3, rt.UnassignedCount);
        Assert.Contains(rt.GetUnassignedReads(), u => u.TagId == CX && u.Reason.Contains("belirsiz", StringComparison.Ordinal));

        var a = R(rt, "1");
        Assert.Equal(TimeSpan.FromMinutes(50), a.GunTime);
        Assert.Equal(TimeSpan.FromMinutes(50) - TimeSpan.FromSeconds(20), a.MatTime);
        Assert.Equal(TimeSpan.FromMinutes(25) - TimeSpan.FromSeconds(20), a.FirstLap);
        Assert.Equal<TimeSpan?>([TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(50)], a.CoursePasses!);
        var c = R(rt, "3");                                                        // 5K: kendi Start'ı ve kendi gun'ı
        Assert.Equal(TimeSpan.FromMinutes(22), c.GunTime);
        Assert.Equal(TimeSpan.FromMinutes(22) - TimeSpan.FromSeconds(15), c.MatTime);
        var b = R(rt, "2");                                                        // Start / 5K okuması yok: uydurulmaz
        Assert.Equal(TimeSpan.FromMinutes(55), b.GunTime);
        Assert.Null(b.MatTime);
        Assert.Equal<TimeSpan?>([null, null, TimeSpan.FromMinutes(55)], b.CoursePasses!);
        // Ham satırlar korunur: ab paketi de ham kayıt olarak saklandı.
        Assert.Equal(7, rt.Db.RawCount);                                          // 6 chip geçişi + 1 cihaz paketi; atanamayan 3 satır ayrı tabloda
        Assert.All(rt.Readers, x => Assert.False(x.Config.Enabled));              // dosya reader'ları bağlantısız

        // Aynı tarama tekrar: dosya düzeyinde atlanır.
        var again = rt.ScanReaderData();
        Assert.Empty(again.Files);
        Assert.Equal(0, again.Added);
    }

    [Fact]
    public async Task Ayni_dosya_yeniden_kopyalaninca_adi_degisince_ve_sona_satir_eklenince_mukerrer_olusmaz_sira_bagimsiz()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("YBT"));
        string db = paths.NewRaceFolderDb("Yarış", DataClass.Real);
        string folder = Path.GetDirectoryName(db)!;
        string snapshot1;
        await using (var rt = Setup(db, "Yarış"))
        {
            string fa = Put(folder, "Finish-A.txt", L(C1, G10.AddMinutes(50), "Finish"), L(C3, G5.AddMinutes(22), "Finish"));
            Put(folder, "5K-1.txt", L(C1, G10.AddMinutes(25), "5K"));
            Assert.Equal(3, rt.ScanReaderData().Added);
            long raw = rt.Db.RawCount;

            // Aynı dosya başka adla / başka klasöre kopyalandı: içerik özeti aynı → okunmaz, kayda geçer.
            Directory.CreateDirectory(Path.Combine(folder, RaceFolder.ReaderDataDir, "USB2"));
            string copy = Path.Combine(folder, RaceFolder.ReaderDataDir, "USB2", "Finish (kopya).txt");
            File.Copy(fa, copy);
            Age(copy);
            var r = rt.ScanReaderData();
            Assert.Equal(@"ReaderData\USB2\Finish (kopya).txt", Assert.Single(r.SameContent));
            Assert.Equal(raw, rt.Db.RawCount);

            // Aynı satırların bir kısmı başka bir dosyada + yeni satır (canlı + USB karışık senaryosu): yalnızca yeni satır eklenir.
            Put(folder, "Karisik.txt", L(C1, G10.AddMinutes(50), "Finish"), L(C2, G10.AddMinutes(55), "Finish"));
            r = rt.ScanReaderData();
            Assert.Equal((1, 1), (r.Added, r.Duplicates));

            // Dosyanın sonuna satır eklendi (reader dosyası büyüyor): eski satırlar mükerrer, yeni satır eklenir.
            File.AppendAllLines(fa, [L(C2, G10.AddMinutes(26), "5K")]);
            Age(fa);
            r = rt.ScanReaderData();
            Assert.Equal((1, 2), (r.Added, r.Duplicates));
            Assert.Equal(raw + 2, rt.Db.RawCount);
            snapshot1 = Snapshot(rt);
            Assert.Equal(TimeSpan.FromMinutes(26), R(rt, "2").CoursePasses![1]);
            var files = rt.Db.GetReaderFiles();
            Assert.Contains(files, f => f.RelPath.EndsWith("Finish (kopya).txt", StringComparison.Ordinal) && f.Note.Contains("aynı", StringComparison.Ordinal));
        }

        // Aynı satırlar farklı dosya düzeni ve sırayla başka bir yarışa: sonuç aynı (yükleme sırası bağımsız).
        string db2 = paths.NewRaceFolderDb("Yarış Ters", DataClass.Real);
        string folder2 = Path.GetDirectoryName(db2)!;
        await using (var rt2 = Setup(db2, "Yarış Ters"))
        {
            Put(folder2, "a.txt", L(C2, G10.AddMinutes(26), "5K"), L(C2, G10.AddMinutes(55), "Finish"));
            Put(folder2, "b.txt", L(C3, G5.AddMinutes(22), "Finish"), L(C1, G10.AddMinutes(25), "5K"), L(C1, G10.AddMinutes(50), "Finish"), L(C1, G10.AddMinutes(50), "Finish"));
            rt2.ScanReaderData();
            Assert.Equal(snapshot1, Snapshot(rt2));
        }
    }

    [Fact]
    public async Task Ana_makinedeki_Finish_kaydi_ile_USB_dosyasindaki_ayni_satir_mukerrer_sayilir()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("YBT"));
        string db = paths.NewRaceFolderDb("Yarış", DataClass.Real);
        string folder = Path.GetDirectoryName(db)!;
        await using var rt = Setup(db, "Yarış");
        // Ana makinenin Finish reader'ı (canlı verinin yerine: aynı ham satırlar veritabanında).
        var finishReader = rt.SaveReader(new ReaderConfig(0, "Finish-1", "127.0.0.1", 10000, rt.MainFinish!.Id, false)).Config;
        string live = dir.File("canli.txt");
        File.WriteAllLines(live, [L(C1, G10.AddMinutes(50), "Finish")[..^7], L(C2, G10.AddMinutes(55), "Finish")[..^7]]);
        Assert.Equal(2, rt.ImportPassFile(live, finishReader.Id).Added);
        // USB ile gelen aynı Finish satırları + yeni bir satır.
        Put(folder, "Finish-USB.txt", L(C1, G10.AddMinutes(50), "Finish"), L(C2, G10.AddMinutes(55), "Finish"), L(C3, G5.AddMinutes(22), "Finish"));
        var r = rt.ScanReaderData();
        Assert.Equal((1, 2), (r.Added, r.Duplicates));
        Assert.Equal(TimeSpan.FromMinutes(22), R(rt, "3").GunTime);
        Assert.DoesNotContain(rt.Readers, x => x.Config.Name.Contains("(dosya)", StringComparison.Ordinal) && x.Config.PointId == rt.MainFinish!.Id);
    }

    [Fact]
    public async Task Atanamayan_okuma_sporcu_eklenince_cozulur_silinmez()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("YBT"));
        string db = paths.NewRaceFolderDb("Yarış", DataClass.Real);
        string folder = Path.GetDirectoryName(db)!;
        await using var rt = Setup(db, "Yarış");
        Put(folder, "Start.txt", L(CX, G5.AddSeconds(12), "Start"));
        Assert.Equal(1, rt.ScanReaderData().Unassigned);
        // Chip sonradan 5K sporcusuna verildi: okuma 5K'nın kendi Start'ına atanır.
        var k5 = rt.Engine.Races.Single(x => x.Name == "5K");
        rt.SaveAthlete(new Athlete(0, "9", CX, "Yeni", "Kişi", k5.Id, "TUR", "", "E", "", null));
        Assert.Equal(1, rt.ResolveUnassigned());
        Assert.Equal(0, rt.UnassignedCount);
        Assert.Single(rt.Db.GetUnassigned(includeResolved: true));               // kayıt silinmedi, çözüldü işaretlendi
        Assert.Equal(TimeSpan.FromSeconds(12), R(rt, "9").CoursePasses![0]);
        Assert.Equal(0, rt.ResolveUnassigned());
    }

    [Fact]
    public async Task Kesinlestirilmis_yarista_yeni_dosya_onay_bekler_sonuc_degismez()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("YBT"));
        string db = paths.NewRaceFolderDb("Yarış", DataClass.Real);
        string folder = Path.GetDirectoryName(db)!;
        await using var rt = Setup(db, "Yarış");
        Put(folder, "Finish.txt", L(C1, G10.AddMinutes(50), "Finish"));
        rt.ScanReaderData();
        rt.SetResultsFinal(true);
        string before = Snapshot(rt);
        IReadOnlyList<string>? pending = null;
        rt.ReaderDataPending += p => pending = p;
        Put(folder, "Finish-2.txt", L(C2, G10.AddMinutes(55), "Finish"));
        var r = rt.ScanReaderData();
        Assert.Equal([@"ReaderData\Finish-2.txt"], r.Pending);
        Assert.Equal(r.Pending, pending);
        Assert.Equal(before, Snapshot(rt));
        r = rt.ScanReaderData(allowWhenFinal: true);                              // kullanıcı onayı
        Assert.Equal(1, r.Added);
        Assert.Equal(TimeSpan.FromMinutes(55), R(rt, "2").GunTime);
        Assert.True(rt.ResultsFinal);
    }

    [Fact]
    public async Task Yaris_grubunun_kendi_startı_kullanilir_test_okumasi_start_sayilmaz()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("YBT"));
        string db = paths.NewRaceFolderDb("Yarış", DataClass.Real);
        string folder = Path.GetDirectoryName(db)!;
        await using var rt = Setup(db, "Yarış");
        var elite = rt.SaveGroup(new RaceGroup(0, "Elit", 0));
        var a = rt.Engine.Athletes.Single(x => x.Bib == "1");
        rt.SaveAthlete(a with { GroupId = elite.Id });
        Put(folder, "Finish.txt", L(C1, G10.AddMinutes(50), "Finish"), L(C2, G10.AddMinutes(55), "Finish"));
        // Yarış öncesi test okuması (gun'dan 1 saat önce): Start sayılmaz.
        Put(folder, "Start.txt", L(C2, G10.AddHours(-1), "Start"));
        rt.ScanReaderData();
        Assert.Null(R(rt, "2").MatTime);
        rt.SetGroupGun(elite.Id, G10.AddMinutes(-10), "test");
        Assert.Equal(TimeSpan.FromMinutes(60), R(rt, "1").GunTime);              // grup startından
        Assert.Equal(TimeSpan.FromMinutes(55), R(rt, "2").GunTime);              // mesafe startından
        rt.SetGroupGun(elite.Id, null, "test");
        Assert.Equal(TimeSpan.FromMinutes(50), R(rt, "1").GunTime);
        Assert.Null(rt.Groups.Single().GunTime);
    }

    [Fact]
    public async Task Program_kapaliyken_eklenen_dosya_acilista_tasinmis_klasorde_de_islenir_canli_izleme_calisir()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("YBT"));
        string db = paths.NewRaceFolderDb("Taşınacak", DataClass.Real);
        string folder = Path.GetDirectoryName(db)!;
        await using (var rt = Setup(db, "Taşınacak", new RuntimeOptions()))
        {
        }
        // Program kapalı: dosya kopyalandı, klasör başka bir yere (ör. USB) taşındı.
        Put(folder, "Finish-USB.txt", L(C1, G10.AddMinutes(50), "Finish"));
        string moved = dir.File("USB-Disk\\Taşınacak");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        Directory.Move(folder, moved);
        string movedDb = Path.Combine(moved, RaceFolder.DbFileName);

        await using (var rt = EventRuntime.Open(movedDb, new AppLog(dir.File("ac.log")), new RuntimeOptions()))
        {
            Assert.Equal(moved, rt.RaceFolderPath);
            await Until(() => R(rt, "1").GunTime is not null);
            Assert.Equal(TimeSpan.FromMinutes(50), R(rt, "1").GunTime);       // açılışta kendiliğinden işlendi

            // Açıkken kopyalanan dosya: izleme (elle yenileme yok). Kopyalama süren dosya tamamlanınca işlenir.
            string live = Path.Combine(moved, RaceFolder.ReaderDataDir, "USB3", "Finish-2.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(live)!);
            File.WriteAllLines(live, [L(C2, G10.AddMinutes(55), "Finish")]);
            await Until(() => R(rt, "2").GunTime is not null, 30);
            Assert.Equal(TimeSpan.FromMinutes(55), R(rt, "2").GunTime);
            await rt.WaitReaderDataIdleAsync(TimeSpan.FromSeconds(10));
        }
        // Yeniden açılış: mükerrer oluşmaz.
        await using (var rt = EventRuntime.Open(movedDb, new AppLog(dir.File("ac2.log")), new RuntimeOptions()))
        {
            long raw = rt.Db.RawCount;
            await Task.Delay(1500);
            await rt.WaitReaderDataIdleAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(raw, rt.Db.RawCount);
            Assert.Equal(2, raw);
        }
    }

    [Fact]
    public async Task Uc_yaris_ayni_chip_ve_numaralarla_birbirinden_bagimsizdir()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("YBT"));
        var dbs = new[] { "A", "B", "C" }.Select(n => paths.NewRaceFolderDb("Yarış " + n, DataClass.Real)).ToArray();
        for (int i = 0; i < dbs.Length; i++)
        {
            await using var rt = Setup(dbs[i], "Yarış " + i);
            Put(Path.GetDirectoryName(dbs[i])!, "Finish.txt", L(C1, G10.AddMinutes(40 + i), "Finish"));
            rt.ScanReaderData();
        }
        var ids = new HashSet<string>();
        for (int i = 0; i < dbs.Length; i++)
        {
            await using var rt = EventRuntime.Open(dbs[i], new AppLog(dir.File($"o{i}.log")), Quiet);
            Assert.True(ids.Add(rt.Db.EventId));
            Assert.Equal(TimeSpan.FromMinutes(40 + i), R(rt, "1").GunTime);        // yalnızca kendi ReaderData'sı
            Assert.Equal(1, rt.Db.RawCount);
        }
    }

    [Fact]
    public async Task Bozuk_veritabani_yedekten_ve_ReaderDatadan_kurtarilir_bozuk_dosya_silinmez()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("YBT"));
        string db = paths.NewRaceFolderDb("Kurtarma", DataClass.Real);
        string folder = Path.GetDirectoryName(db)!;
        await using (var rt = Setup(db, "Kurtarma"))
        {
            Put(folder, "Finish.txt", L(C1, G10.AddMinutes(50), "Finish"));
            rt.ScanReaderData();
            rt.Backup(Path.Combine(folder, RaceFolder.BackupDir), 5);
            Put(folder, "Finish-2.txt", L(C2, G10.AddMinutes(55), "Finish"));    // yedekten sonra gelen veri
            rt.ScanReaderData();
            rt.SyncRaceFiles(checkConsistency: false);
        }
        File.WriteAllText(db, "bozuk veritabanı");
        foreach (string s in new[] { "-wal", "-shm" }) File.Delete(db + s);
        Assert.Contains(paths.ListEvents(), e => e.Damaged && string.Equals(e.Path, db, StringComparison.OrdinalIgnoreCase));

        var report = EventRuntime.RecoverFolder(folder, new AppLog(dir.File("k.log")), Quiet);
        foreach (string n in report.Notes.Concat(report.Lost)) output.WriteLine(n);
        Assert.NotNull(report.FromBackup);
        Assert.True(File.Exists(Path.Combine(report.DamagedCopy, RaceFolder.DbFileName)));    // bozuk dosya korundu
        Assert.NotEmpty(report.Lost);
        await using (var rt = EventRuntime.Open(db, new AppLog(dir.File("k2.log")), Quiet))
        {
            Assert.Equal(TimeSpan.FromMinutes(50), R(rt, "1").GunTime);
            Assert.Equal(TimeSpan.FromMinutes(55), R(rt, "2").GunTime);       // yedekten sonraki veri ReaderData'dan
            Assert.Equal(2, rt.Db.RawCount);
        }

        // Yedek de yoksa: metin dosyaları + ReaderData'dan yeniden kurulur.
        File.WriteAllText(db, "yine bozuk");
        foreach (string s in new[] { "-wal", "-shm" }) if (File.Exists(db + s)) File.Delete(db + s);
        foreach (string b in Directory.GetFiles(Path.Combine(folder, RaceFolder.BackupDir))) File.Move(b, b + ".kenar");
        var report2 = EventRuntime.RecoverFolder(folder, new AppLog(dir.File("k3.log")), Quiet);
        foreach (string n in report2.Notes.Concat(report2.Lost)) output.WriteLine("2: " + n);
        Assert.True(report2.FromBackup is null, report2.FromBackup);
        await using (var rt = EventRuntime.Open(db, new AppLog(dir.File("k4.log")), Quiet))
        {
            Assert.Equal(3, rt.Engine.AthleteCount);
            Assert.Equal(2, rt.Engine.Races.Count);
            Assert.Equal(TimeSpan.FromMinutes(50), R(rt, "1").GunTime);
            Assert.Equal(TimeSpan.FromMinutes(55), R(rt, "2").GunTime);
            var k10 = rt.Engine.Races.Single(x => x.Name == "10K");
            Assert.Equal(G10, k10.GunTime);
        }
    }

    [Fact]
    public async Task Eski_yaris_klasoru_yeni_YBT_klasorune_aktarilir_eski_dosyalar_degismez()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("YBT"));
        string legacy = dir.File(@"YBT\yarislar\Eski 2026");
        Directory.CreateDirectory(Path.Combine(legacy, "ReaderData"));
        File.WriteAllLines(Path.Combine(legacy, "EventData.txt"), [$"10K;1;0,0,0;True;2;Cumulative;{G10.Ticks};Start#5K^5000#Finish^10000"]);
        File.WriteAllLines(Path.Combine(legacy, "Contestants.txt"), ["'Firstname;Middlename;Lastname;Bibnumber;Lapcorrection;Affiliation;Category;Distance;Email;Phone;ExtraInfo;State",
            "Ada;;Koş;1;0;TUR;F;10K;;;Gender#Female;Normal"]);
        File.WriteAllLines(Path.Combine(legacy, "TagMap.txt"), ["Num,Tag", $"1,{C1}"]);
        File.WriteAllLines(Path.Combine(legacy, "ReaderData", "Finish-FSLS.txt"), [L(C1, G10.AddMinutes(50), "Finish")]);
        string hash = string.Join("|", Directory.GetFiles(legacy, "*", SearchOption.AllDirectories).Order().Select(f => f + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))));

        string target = paths.NewRaceFolderDb("Eski 2026 - YBT", DataClass.Real);
        var report = EventRuntime.CreateFromLegacyFolder(legacy, target, new AppLog(dir.File("l.log")), new RuntimeOptions());
        Assert.Equal(1, report.Passes!.Added);
        Assert.Equal(hash, string.Join("|", Directory.GetFiles(legacy, "*", SearchOption.AllDirectories).Order().Select(f => f + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))))));
        string newFolder = Path.GetDirectoryName(target)!;
        Assert.True(File.Exists(Path.Combine(newFolder, RaceFolder.ReaderDataDir, "Finish-FSLS.txt")));
        Assert.True(File.Exists(Path.Combine(newFolder, RaceFolder.ImportDir, "Eski program", "EventData.txt")));
        // Yarış Aç: eski klasör bağlı YBT yarışı olarak görünür; yeni klasör eski program klasörü sayılmaz.
        Assert.Equal([legacy], LegacyRaceFolder.FindRaceFolders(paths.RacesRoot));
        Assert.Contains(paths.ListEvents(), e => e.SourceFolder == legacy && string.Equals(e.Path, target, StringComparison.OrdinalIgnoreCase));
        await using var rt = EventRuntime.Open(target, new AppLog(dir.File("l2.log")), Quiet);
        Assert.Equal(TimeSpan.FromMinutes(50), R(rt, "1").GunTime);
        Assert.Equal(0, rt.ScanReaderData().Added);                               // ikinci açılışta mükerrer yok
    }

    /// <summary>Gerçek FSLS dosyaları (depoda değil): YBT_FSLS_DIR ya da Masaüstü\istanbul marathon 2026\ReaderData varsa yalnızca KOPYA üzerinde.</summary>
    [Fact]
    public async Task Gercek_FSLS_dosyalari_ReaderDataya_kopyalaninca_okunur_ikinci_kez_eklenmez()
    {
        string? src = Environment.GetEnvironmentVariable("YBT_FSLS_DIR");
        if (string.IsNullOrEmpty(src)) src = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "istanbul marathon 2026", "ReaderData");
        if (!Directory.Exists(src))
        {
            output.WriteLine("Gerçek FSLS klasörü yok; denetlenmedi.");
            return;
        }
        var files = Directory.GetFiles(src, "*.txt", SearchOption.AllDirectories).Take(40).ToList();
        if (files.Count == 0) return;
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("YBT"));
        string db = paths.NewRaceFolderDb("Gercek Format", DataClass.Real);
        string folder = Path.GetDirectoryName(db)!;
        await using var rt = EventRuntime.CreateNew(db, "Gercek Format", DataClass.Real, new AppLog(dir.File("g.log")), Quiet);
        foreach (string f in files)
        {
            string to = Path.Combine(folder, RaceFolder.ReaderDataDir, Path.GetRelativePath(src, f));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(f, to);
            Age(to);
        }
        var r = rt.ScanReaderData();
        output.WriteLine($"{r.FileCount} dosya, {r.Reads} okuma, {r.Added} eklendi, {r.Unassigned} atanamayan, {r.Reports} cihaz paketi, {r.Bad} hatalı.");
        Assert.True(r.Reads > 0);
        long raw = rt.Db.RawCount;
        // Parkur tanımlı değil: noktalar OLUŞTURULMAZ; okumalar atanamayan olarak saklanır (Finish hariç).
        Assert.Single(rt.Engine.Points);
        var again = rt.ScanReaderData();
        Assert.Equal(0, again.Added);
        Assert.Equal(raw, rt.Db.RawCount);
    }
}
