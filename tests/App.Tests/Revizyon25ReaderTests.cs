using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 25: Reader Yönetimi'nde mükerrer kayıtların düzeltilmesi — Finish tek satır, "(dosya)" ibaresi yok, ham veri dosyası
/// kaynakları fiziksel reader sayılmaz, bilinmeyen IP / port gösterilmez, sayaçlar mükerrersiz ve son chip zamanı reader zamanı.
/// Düzeltme yedekle, bir kez yapılır; ham okumalar, fiziksel reader'lar ve sonuçlar değişmez.
/// </summary>
public class Revizyon25ReaderTests(ITestOutputHelper output)
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);
    private const string Chip = "058000000777";
    private const string Chip2 = "058000000778";

    private static string Line(string chip, DateTime t, byte reader = 0) => IpicoLineBuilder.BuildTagLine(reader, chip, 0, 1, t);

    private static string Write(TempDir dir, string name, params string[] lines)
    {
        string path = dir.File(name);
        File.WriteAllLines(path, lines);
        return path;
    }

    private static int BackupCount(string folder)
    {
        string b = Path.Combine(folder, RaceFolder.BackupDir);
        return Directory.Exists(b) ? Directory.GetFiles(b).Length : 0;
    }

    /// <summary>0.8.4 ve öncesinin ürettiği durum: Finish'te iki fiziksel reader + "Finish (dosya)", TP'de "5K (dosya)", boş "Start (dosya)".</summary>
    private static async Task<(string Db, int FinishFile, int TpFile, int EmptyFile, int R01, int R02)> CreateOldStyle(TempDir dir)
    {
        string folder = dir.File("Yaris25");
        Directory.CreateDirectory(folder);
        string db = Path.Combine(folder, RaceFolder.DbFileName);
        await using var rt = TestEvents.CreateNew(db, "Yaris25", DataClass.Real, new AppLog(dir.File("c.log")), new RuntimeOptions { FolderServices = false });
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        var finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish);
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        rt.SaveCourse(race.Id, [new(start.Id, "Start", PointKind.Start, 0), new(0, "5K", PointKind.Checkpoint, 5000), new(finish.Id, "Finish", PointKind.Finish, 10000)]);
        var k5 = rt.Engine.Points.Single(p => p.Name == "5K");
        rt.SaveReader(new ReaderConfig(0, "Start-Saha", "10.0.0.50", 10000, start.Id, false));
        rt.SaveReader(new ReaderConfig(0, "5K-1", "10.0.0.51", 10000, k5.Id, false));
        int r01 = rt.SaveReader(new ReaderConfig(0, "Finish R01", "10.0.0.60", 10000, finish.Id, false)).Config.Id;
        int r02 = rt.SaveReader(new ReaderConfig(0, "Finish R02", "10.0.0.61", 10001, finish.Id, false)).Config.Id;
        const string dev = "ReaderData dosyası — bağlantısız";
        int ff = rt.SaveReader(new ReaderConfig(0, "Finish (dosya)", "0.0.0.0", 10000, finish.Id, false, DeviceId: dev)).Config.Id;
        int tf = rt.SaveReader(new ReaderConfig(0, "5K (dosya)", "0.0.0.0", 10000, k5.Id, false, DeviceId: dev)).Config.Id;
        int ef = rt.SaveReader(new ReaderConfig(0, "Start (dosya)", "0.0.0.0", 10000, start.Id, false, DeviceId: dev)).Config.Id;
        rt.SaveAthlete(new Athlete(0, "7", Chip, "Ada", "Koş", race.Id, "TUR", "", "K", "30-34", null));
        rt.SaveAthlete(new Athlete(0, "8", Chip2, "Ece", "Yürü", race.Id, "TUR", "", "K", "30-34", null));
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { GunTime = Gun });

        // Aynı finish okuması hem R01'de hem dosya kaynağında (aynı chip, aynı reader zamanı) → mükerrersiz sayımda bir kez.
        rt.ImportPassFile(Write(dir, "r01.txt", Line(Chip, Gun.AddMinutes(48)), Line(Chip2, Gun.AddMinutes(51))), r01);
        rt.ImportPassFile(Write(dir, "f.txt", Line(Chip, Gun.AddMinutes(48))), ff);
        rt.ImportPassFile(Write(dir, "r02.txt", Line(Chip2, Gun.AddMinutes(51).AddSeconds(2))), r02);
        rt.ImportPassFile(Write(dir, "tp.txt", Line(Chip, Gun.AddMinutes(25))), tf);
        return (db, ff, tf, ef, r01, r02);
    }

    [Fact]
    public void Kaynak_turu_ad_ip_ve_port_gosterimi()
    {
        var live = new ReaderConfig(1, "Finish R01", "10.0.0.60", 10000, 1, true);
        var file = new ReaderConfig(2, "Finish (dosya)", "0.0.0.0", 10000, 1, false, DeviceId: "ReaderData dosyası — bağlantısız");
        var legacy = new ReaderConfig(3, "Finish", "0.0.0.0", 10000, 1, false, DeviceId: EventRuntime.SourceReaderPrefix + "START-FINISH.txt#R01");
        Assert.Equal(ReaderSourceKind.LiveReader, EventRuntime.SourceKindOf(live));
        Assert.Equal(ReaderSourceKind.ReaderDataFile, EventRuntime.SourceKindOf(file));
        Assert.Equal(ReaderSourceKind.LegacyFile, EventRuntime.SourceKindOf(legacy));
        Assert.Equal("Finish", EventRuntime.DisplayName(file));
        Assert.Equal("Finish R01", EventRuntime.DisplayName(live));
        Assert.Equal("10.0.0.60", EventRuntime.KnownHost(live));
        Assert.Equal(10000, EventRuntime.KnownPort(live));
        Assert.Null(EventRuntime.KnownHost(file));     // 0.0.0.0 gösterilmez
        Assert.Null(EventRuntime.KnownPort(file));     // varsayılan 10000 gösterilmez
        Assert.Null(EventRuntime.KnownHost(legacy));
        Assert.Null(EventRuntime.KnownPort(legacy));
    }

    [Fact]
    public async Task Eski_dosya_kayitlari_yedekle_bir_kez_duzeltilir_ham_veri_ve_sonuclar_degismez()
    {
        using var dir = new TempDir();
        var x = await CreateOldStyle(dir);
        string folder = Path.GetDirectoryName(x.Db)!;
        long raw;
        TimeSpan? gun7, gun8;
        int readers;
        using (var check = EventDatabase.Open(x.Db))
        {
            raw = check.RawCount;
            readers = check.GetReaders().Count;
        }
        Assert.Equal(0, BackupCount(folder));

        await using (var rt = EventRuntime.Open(x.Db, new AppLog(dir.File("o1.log")), new RuntimeOptions { FolderServices = false }))
        {
            var by = rt.Engine.Athletes.ToDictionary(a => a.Bib);
            gun7 = rt.Engine.GetResult(by["7"].Id)!.GunTime;
            gun8 = rt.Engine.GetResult(by["8"].Id)!.GunTime;
            Assert.Equal(new TimeSpan(0, 48, 0), gun7);
            Assert.Equal(new TimeSpan(0, 51, 0), gun8);

            Assert.Equal(1, BackupCount(folder));                                             // önce yedek
            Assert.Equal("1", rt.Db.GetSetting(EventRuntime.ReaderRecordsR25Key));
            Assert.Equal(raw, rt.Db.RawCount);                                                // ham okumalar aynı
            Assert.DoesNotContain(rt.Readers, r => r.Config.Name.EndsWith("(dosya)"));
            Assert.DoesNotContain(rt.Readers, r => r.Config.Id == x.EmptyFile);               // ham kaydı olmayan yapay kayıt kaldırıldı
            Assert.Equal(readers - 1, rt.Readers.Count);
            Assert.Contains(rt.Readers, r => r.Config.Id == x.FinishFile && r.Config.Name == "Finish");
            Assert.Contains(rt.Readers, r => r.Config.Id == x.TpFile && r.Config.Name == "5K");
            Assert.Equal("10.0.0.60", rt.Readers.Single(r => r.Config.Id == x.R01).Config.Host);   // fiziksel cihaz bilgisi korundu
            Assert.Equal(10001, rt.Readers.Single(r => r.Config.Id == x.R02).Config.Port);

            // Finish tek satır: R01 + R02 + dosya kaynağı.
            var groups = rt.GetReaderGroups();
            foreach (var g in groups) output.WriteLine($"{g.Key} {g.Name} [{string.Join(", ", g.Members.Select(m => m.Config.Id + ":" + m.Config.Name))}]");
            var fin = Assert.Single(groups, g => g.IsFinish);
            Assert.Equal("Finish", fin.Name);
            Assert.Equal(new[] { x.R01, x.R02, x.FinishFile }.Order(), fin.Members.Select(m => m.Config.Id).Order());
            Assert.Equal(2, fin.Physical.Count);                                              // dosya kaynağı fiziksel reader sayılmaz
            Assert.Equal(x.R01, fin.Primary!.Config.Id);
            Assert.Equal(rt.Readers.Count, groups.Sum(g => g.Members.Count));                 // her kayıt tam bir satırda
            Assert.Equal(rt.Readers.Count, groups.SelectMany(g => g.Members).Select(m => m.Config.Id).Distinct().Count());
            Assert.Contains(groups, g => g.Members.Any(m => m.Config.Id == x.TpFile) && g.Primary?.Config.Name == "5K-1");
            Assert.Equal(3, groups.Count);                                                    // Start, 5K, Finish

            // Sayaçlar: ham satır 4, mükerrersiz okuma 3 (aynı chip + aynı zaman bir kez), benzersiz chip 2; son chip = reader zamanı.
            var s = rt.GetGroupStats(fin);
            Assert.Equal(4, s.RawRows);
            Assert.Equal(3, s.DistinctReads);
            Assert.Equal(2, s.DistinctChips);
            Assert.Equal(Gun.AddMinutes(51).AddSeconds(2), s.LastReaderTime);                 // içe aktarma zamanı değil
            var fs = rt.GetReaderStats(rt.Readers.Single(r => r.Config.Id == x.FinishFile));
            Assert.Equal((1L, 1L, Gun.AddMinutes(48)), (fs.RawRows, fs.DistinctReads, fs.LastReaderTime!.Value));
        }

        // İkinci açılış: yeni yedek ve değişiklik yok.
        await using (var rt = EventRuntime.Open(x.Db, new AppLog(dir.File("o2.log")), new RuntimeOptions { FolderServices = false }))
        {
            Assert.Equal(1, BackupCount(folder));
            Assert.Equal(readers - 1, rt.Readers.Count);
            Assert.Equal(raw, rt.Db.RawCount);
            var by = rt.Engine.Athletes.ToDictionary(a => a.Bib);
            Assert.Equal(gun7, rt.Engine.GetResult(by["7"].Id)!.GunTime);
            Assert.Equal(gun8, rt.Engine.GetResult(by["8"].Id)!.GunTime);
        }
    }

    [Fact]
    public async Task Yeni_ReaderData_kaydi_dosya_ibaresi_tasimaz_ve_bos_kayit_varsa_ham_kayitli_kayit_silinmez()
    {
        using var dir = new TempDir();
        var x = await CreateOldStyle(dir);
        await using var rt = EventRuntime.Open(x.Db, new AppLog(dir.File("o.log")), new RuntimeOptions { FolderServices = false });
        // Ham kaydı olan dosya kaynağı RemoveEmptyFileReaders ile asla silinmez.
        Assert.Equal(0, rt.RemoveEmptyFileReaders());
        Assert.Contains(rt.Readers, r => r.Config.Id == x.FinishFile);
        Assert.Contains(rt.Readers, r => r.Config.Id == x.TpFile);
    }

    [Fact]
    public async Task Eski_program_klasorunde_Finish_tek_satir_kaynaklar_ayri_ve_adres_gosterilmez()
    {
        using var dir = new TempDir();
        string legacy = dir.File("YBT\\Eski Etap 25");
        Revizyon23EskiYarisTests.WriteLegacy(legacy);
        string db = Path.Combine(legacy, RaceFolder.DbFileName);
        EventRuntime.CreateFromLegacyFolder(legacy, db, new AppLog(dir.File("l.log")), new RuntimeOptions { FolderServices = false });
        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("o.log")), new RuntimeOptions { FolderServices = false });

        Assert.Equal("1", rt.Db.GetSetting(EventRuntime.ReaderRecordsR25Key));
        Assert.DoesNotContain(rt.Readers, r => r.Config.Name.EndsWith("(dosya)"));
        var groups = rt.GetReaderGroups();
        foreach (var g in groups) output.WriteLine($"{g.Key} {g.Name} [{string.Join(", ", g.Members.Select(m => m.Config.DeviceId))}]");
        var fin = Assert.Single(groups, g => g.IsFinish);
        Assert.Contains(fin.Members, m => m.Config.DeviceId.EndsWith("START-FINISH.txt#R01"));
        Assert.Contains(fin.Members, m => m.Config.DeviceId.EndsWith("START-FINISH.txt#R02"));
        Assert.Empty(fin.Physical);                                                            // dosyalar fiziksel cihaz değil
        Assert.All(groups, g => Assert.True(g.FileOnly));
        Assert.All(rt.Readers, r => Assert.Null(EventRuntime.KnownHost(r.Config)));
        Assert.All(rt.Readers, r => Assert.Null(EventRuntime.KnownPort(r.Config)));
        Assert.Equal(rt.Readers.Count, groups.SelectMany(g => g.Members).Select(m => m.Config.Id).Distinct().Count());
        Assert.Equal(groups.Count, groups.Select(g => g.Key).Distinct().Count());
        Assert.Single(groups, g => g.Name == "CP1");                                          // nokta başına tek satır

        var s = rt.GetGroupStats(fin);
        Assert.True(s.DistinctReads <= s.RawRows);
        Assert.Equal(Revizyon23EskiYarisTests.Day, s.LastReaderTime!.Value.Date);               // yarış günü, açılış günü değil
        Assert.Equal(new TimeSpan(10, 26, 8), s.LastReaderTime.Value.TimeOfDay);
        long all = groups.Sum(g => rt.GetGroupStats(g).RawRows);
        Assert.Equal(rt.Db.RawCount, all);                                                     // satırlar toplamı ham kayıt sayısı
    }

    [Fact]
    public async Task Simulasyonda_Finish_tek_satir_ve_sayaclar_veritabaniyla_tutarli()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File("sim.tcc"), "Sim25", DataClass.Sim, new AppLog(dir.File("s.log")), new RuntimeOptions(), SampleData.Generate(60, seed: 5));
        var groups = rt.GetReaderGroups();
        Assert.Single(groups, g => g.IsFinish);
        Assert.Equal(rt.Readers.Count, groups.SelectMany(g => g.Members).Select(m => m.Config.Id).Distinct().Count());
        rt.InvalidateGroupStats();
        foreach (var g in groups)
        {
            var s = rt.GetGroupStats(g);
            Assert.Equal(rt.Db.ReadStatsForReaders([.. g.Members.Select(m => m.Config.Id)]), s);
        }
    }
}
