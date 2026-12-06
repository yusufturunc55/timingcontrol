using System.Security.Cryptography;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 21 (yarış klasörü mimarisi): yarış arşivinde yalnızca yarış klasörleri; listeleme fiziksel klasörlerden (taşınan / silinen /
/// yeniden adlandırılan yansır, hayalet yarış yok, silinen yeniden oluşturulmaz); eski program klasörü arşivde YERİNDE dönüştürülür;
/// önceki sürümün .tcc dosyası kopyalanarak geçirilir; açık yarışın klasörü kaybolursa geçersiz konuma yazılmaz. Tüm veriler sentetiktir.
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon21KlasorTests(ITestOutputHelper output)
{
    private static readonly DateTime G10 = new(2026, 11, 1, 9, 0, 0);
    private const string C1 = "058000000a01";

    private static string L(string chip, DateTime t, string point) => IpicoLineBuilder.BuildTagLine(1, chip, 0, 1, t) + ";" + point;

    private static RuntimeOptions Quiet => new() { FolderServices = false };

    private static string Hash(string folder) => string.Join("|", Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order()
        .Select(f => f + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))));

    private static void WriteLegacy(string legacy)
    {
        Directory.CreateDirectory(Path.Combine(legacy, "ReaderData"));
        File.WriteAllLines(Path.Combine(legacy, "EventData.txt"), [$"10K;1;0,0,0;True;2;Cumulative;{G10.Ticks};Start#Finish^10000"]);
        File.WriteAllLines(Path.Combine(legacy, "Contestants.txt"), ["'Firstname;Middlename;Lastname;Bibnumber;Lapcorrection;Affiliation;Category;Distance;Email;Phone;ExtraInfo;State",
            "Ada;;Koş;1;0;TUR;F;10K;;;Gender#Female;Normal"]);
        File.WriteAllLines(Path.Combine(legacy, "TagMap.txt"), ["Num,Tag", $"1,{C1}"]);
        File.WriteAllLines(Path.Combine(legacy, "ReaderData", "Finish-FSLS.txt"), [L(C1, G10.AddMinutes(50), "Finish")]);
        foreach (string f in Directory.GetFiles(legacy, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(-5));   // kopyalama tamamlanmış
    }

    private static async Task Until(Func<bool> condition, int seconds = 20)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && sw.Elapsed.TotalSeconds < seconds) await Task.Delay(100);
    }

    [Fact]
    public async Task Yaris_arsivi_yoksa_olusturulur_icinde_yalnizca_yaris_klasoru_bulunur()
    {
        using var dir = new TempDir();
        string races = dir.File("YBT");
        var (root, note) = DataPaths.PrepareRacesRoot(races, dir.File("uygulama"));
        Assert.Null(note);
        var paths = new DataPaths(dir.File("uygulama"), null, root);
        string db = paths.NewRaceFolderDb("İlk Yarış", DataClass.Real);
        await using (EventRuntime.CreateNew(db, "İlk Yarış", DataClass.Real, new AppLog(dir.File("l.log")), new RuntimeOptions()))
        {
        }
        Assert.Equal([Path.Combine(races, "İlk Yarış")], Directory.GetFileSystemEntries(races));          // sistem dosyası / klasörü yok
        Assert.Empty(RaceFolder.MissingParts(Path.Combine(races, "İlk Yarış")));
        Assert.False(File.Exists(Path.Combine(races, "ayarlar.json")));
    }

    [Fact]
    public void NewFolder_klasoru_hemen_olusturur_ayni_ad_icin_benzersizdir()
    {
        using var dir = new TempDir();
        string a = RaceFolder.NewFolder(dir.Path, "Koşu");
        string b = RaceFolder.NewFolder(dir.Path, "Koşu");
        Assert.True(Directory.Exists(a));
        Assert.True(Directory.Exists(b));
        Assert.NotEqual(a, b);
    }

    [Fact]
    public async Task Liste_fiziksel_klasorlerden_tasinan_yeniden_adlandirilan_silinen_yansir_yeniden_olusturulmaz()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("uyg"), null, dir.File("YBT"));
        string dbA = paths.NewRaceFolderDb("Test A", DataClass.Real);
        string dbB = paths.NewRaceFolderDb("Test B", DataClass.Real);
        foreach (string db in new[] { dbA, dbB })
        {
            await using var rt = EventRuntime.CreateNew(db, Path.GetFileName(Path.GetDirectoryName(db))!, DataClass.Real, new AppLog(db + ".log"), new RuntimeOptions());
        }
        Assert.Equal(2, paths.ListEvents().Count);
        string folderA = Path.GetDirectoryName(dbA)!, folderB = Path.GetDirectoryName(dbB)!;

        // Arşivden dışarı taşındı → listede yok; geri getirildi → yeniden görünür.
        string outside = dir.File("Dis\\Test A");
        Directory.CreateDirectory(dir.File("Dis"));
        Directory.Move(folderA, outside);
        Assert.DoesNotContain(paths.ListEvents(), e => e.Name == "Test A");
        Directory.Move(outside, folderA);
        Assert.Contains(paths.ListEvents(), e => e.Name == "Test A");

        // Yeniden adlandırma: yeni yolu listelenir, eski yol hayalet olarak kalmaz.
        string renamed = dir.File("YBT\\Test A - 2026");
        Directory.Move(folderA, renamed);
        var list = paths.ListEvents();
        Assert.Contains(list, e => string.Equals(e.Path, Path.Combine(renamed, RaceFolder.DbFileName), StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(list, e => e.Path.StartsWith(folderA + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

        // Test yarışının klasörü silindi → listede yok ve hiçbir işlem onu yeniden oluşturmaz.
        Directory.Delete(folderB, recursive: true);
        Assert.DoesNotContain(paths.ListEvents(), e => e.Name == "Test B");
        Assert.Single(paths.ListEvents());
        Assert.False(Directory.Exists(folderB));
        Assert.Throws<FileNotFoundException>(() => EventRuntime.Open(dbB, new AppLog(dir.File("x.log")), Quiet).DisposeAsync().AsTask().GetAwaiter().GetResult());
        Assert.False(Directory.Exists(folderB));
    }

    [Fact]
    public async Task Arsivdeki_eski_program_klasoru_yerinde_donusturulur_ozgun_dosyalar_korunur()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("uyg"), null, dir.File("YBT"));
        string legacy = dir.File("YBT\\Eski Maraton");
        WriteLegacy(legacy);
        string before = Hash(legacy);
        Assert.Equal([legacy], LegacyRaceFolder.FindRaceFolders(paths.RacesRoot));

        string db = Path.Combine(legacy, RaceFolder.DbFileName);
        var report = EventRuntime.CreateFromLegacyFolder(legacy, db, new AppLog(dir.File("l.log")), Quiet);
        foreach (string n in report.Notes) output.WriteLine(n);
        Assert.Equal(1, report.Passes!.Added);
        Assert.True(RaceFolder.IsRaceFolder(legacy));
        Assert.Empty(LegacyRaceFolder.FindRaceFolders(paths.RacesRoot));                       // artık YBT yarış klasörü
        Assert.Single(paths.ListEvents());
        // Özgün dosyalar değişmedi; kopyaları Import\Eski program klasöründe.
        foreach (string f in new[] { "EventData.txt", "Contestants.txt", "TagMap.txt" })
        {
            Assert.True(File.Exists(Path.Combine(legacy, RaceFolder.ImportDir, "Eski program", f)), f);
        }
        Assert.Equal(File.ReadAllBytes(Path.Combine(legacy, RaceFolder.ImportDir, "Eski program", "EventData.txt")),
            File.ReadAllBytes(Path.Combine(dir.File("YBT\\Eski Maraton"), RaceFolder.ImportDir, "Eski program", "EventData.txt")));
        Assert.True(File.Exists(Path.Combine(legacy, "ReaderData", "Finish-FSLS.txt")));
        Assert.Equal(L(C1, G10.AddMinutes(50), "Finish"), File.ReadAllLines(Path.Combine(legacy, "ReaderData", "Finish-FSLS.txt")).Single());

        await using (var rt = EventRuntime.Open(db, new AppLog(dir.File("o.log")), new RuntimeOptions()))
        {
            var a = rt.Engine.Athletes.Single();
            Assert.Equal(TimeSpan.FromMinutes(50), rt.Engine.GetResult(a.Id)!.GunTime);
            await Task.Delay(1500);
            await rt.WaitReaderDataIdleAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(1, rt.Db.RawCount);                                                    // açılış taraması mükerrer eklemez
        }
        Assert.Throws<IOException>(() => EventRuntime.CreateFromLegacyFolder(legacy, db, new AppLog(dir.File("l2.log")), Quiet));   // ikinci dönüştürme yok
        _ = before;
    }

    [Fact]
    public void Yerinde_donusturme_basarisizsa_yarim_veritabani_kenara_alinir_klasor_eski_haline_doner()
    {
        using var dir = new TempDir();
        string legacy = dir.File("YBT\\Bozuk Eski");
        Directory.CreateDirectory(legacy);
        File.WriteAllLines(Path.Combine(legacy, "EventData.txt"), ["anlamsiz"]);                 // mesafe yok → aktarım hata verir
        string db = Path.Combine(legacy, RaceFolder.DbFileName);
        Assert.ThrowsAny<Exception>(() => EventRuntime.CreateFromLegacyFolder(legacy, db, new AppLog(dir.File("l.log")), Quiet));
        Assert.False(File.Exists(db));
        Assert.True(LegacyRaceFolder.IsRaceFolder(legacy));
        Assert.Contains(Directory.GetDirectories(Path.Combine(legacy, RaceFolder.BackupDir)), d => Path.GetFileName(d).StartsWith("Yarim-Aktarim-"));
        Assert.Equal(["anlamsiz"], File.ReadAllLines(Path.Combine(legacy, "EventData.txt")));
    }

    [Fact]
    public async Task Arsiv_disindaki_eski_klasor_kopyalanip_donusturulur_kaynak_degismez()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("uyg"), null, dir.File("YBT"));
        string source = dir.File("USB\\Eski Koşu");
        WriteLegacy(source);
        string before = Hash(source);

        // Yarış Aç → "Başka Klasör Seç" ile aynı adımlar: arşive kopya, sonra yerinde dönüştürme.
        string work = RaceFolder.NewFolder(paths.RacesRoot, Path.GetFileName(source));
        RaceFolder.CopyTree(source, work);
        var report = EventRuntime.CreateFromLegacyFolder(work, Path.Combine(work, RaceFolder.DbFileName), new AppLog(dir.File("l.log")), Quiet);
        Assert.Equal(1, report.Passes!.Added);
        Assert.Equal(before, Hash(source));                                                     // USB'deki kaynak değişmedi
        Assert.Contains(paths.ListEvents(), e => e.Name == "Eski Koşu" || e.Path.StartsWith(work, StringComparison.OrdinalIgnoreCase));
        await using var rt = EventRuntime.Open(Path.Combine(work, RaceFolder.DbFileName), new AppLog(dir.File("o.log")), Quiet);
        Assert.Equal(TimeSpan.FromMinutes(50), rt.Engine.GetResult(rt.Engine.Athletes.Single().Id)!.GunTime);
    }

    [Fact]
    public async Task Onceki_surum_tcc_dosyasi_kopyalanarak_gecirilir_ozgun_degismez_listede_bir_kez_gorunur()
    {
        using var dir = new TempDir();
        var oldPaths = new DataPaths(dir.File("eski"));
        string old = oldPaths.NewEventPath("Kış Koşusu", DataClass.Real);
        await using (var rt = EventRuntime.CreateNew(old, "Kış Koşusu", DataClass.Real, new AppLog(dir.File("e.log")), Quiet))
        {
            var finish = rt.MainFinish!;
            var r = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
            rt.SaveCourse(r.Id, [new(finish.Id, finish.Name, PointKind.Finish, 10000)]);
            rt.SaveAthlete(new Athlete(0, "1", C1, "Ada", "Koş", r.Id, "TUR", "", "K", "30-34", null));
        }
        string oldHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(old)));
        var paths = new DataPaths(dir.File("uyg"), null, dir.File("YBT")) { LegacyDataRoots = [dir.File("eski")] };
        Assert.Contains(paths.ListEvents(), e => e.IsOldVersionFile && e.Name == "Kış Koşusu");

        string migrated = paths.MigrateOldEvent(old);
        Assert.Equal(oldHash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(old))));        // özgün dosya değişmedi
        Assert.StartsWith(paths.RacesRoot, migrated, StringComparison.OrdinalIgnoreCase);
        var list = paths.ListEvents();
        Assert.Single(list, e => e.Name == "Kış Koşusu");                                         // eski dosya artık listelenmez
        Assert.False(list.Single(e => e.Name == "Kış Koşusu").IsOldVersionFile);
        await using (var rt = EventRuntime.Open(migrated, new AppLog(dir.File("m.log")), new RuntimeOptions()))
        {
            Assert.Equal(1, rt.Engine.AthleteCount);
            Assert.DoesNotContain(RaceFolder.MissingParts(Path.GetDirectoryName(migrated)!), p => p != RaceFolder.DbFileName);
        }
    }

    [Fact]
    public async Task Geri_yuklenen_yedek_yeni_yaris_klasoru_ve_yeni_kimlik_alir()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("uyg"), null, dir.File("YBT"));
        string db = paths.NewRaceFolderDb("Yedekli", DataClass.Real);
        string id, backup;
        await using (var rt = EventRuntime.CreateNew(db, "Yedekli", DataClass.Real, new AppLog(dir.File("l.log")), Quiet))
        {
            id = rt.Db.EventId;
            backup = rt.Backup(Path.Combine(Path.GetDirectoryName(db)!, RaceFolder.BackupDir), 5);
        }
        string restored = BackupManager.Restore(backup, paths);
        Assert.NotEqual(Path.GetDirectoryName(db), Path.GetDirectoryName(restored));
        Assert.True(File.Exists(db));
        using var copy = EventDatabase.Open(restored);
        Assert.NotEqual(id, copy.EventId);
    }

    [Fact]
    public async Task Tag_List_ve_baslangic_listesi_kaynagi_Import_klasorune_kopyalanir_ustune_yazilmaz()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("uyg"), null, dir.File("YBT"));
        string db = paths.NewRaceFolderDb("Liste", DataClass.Real);
        string src = dir.File("TagMap.txt");
        File.WriteAllLines(src, ["Num,Tag", "0007,058000000a07"]);
        await using var rt = EventRuntime.CreateNew(db, "Liste", DataClass.Real, new AppLog(dir.File("l.log")), Quiet);
        string? first = rt.CopySourceToImport(src);
        Assert.NotNull(first);
        Assert.Equal(File.ReadAllBytes(src), File.ReadAllBytes(first!));
        Assert.Equal(first, rt.CopySourceToImport(src));                                       // aynı içerik: ikinci kopya yok
        File.WriteAllLines(src, ["Num,Tag", "0008,058000000a08"]);
        string? second = rt.CopySourceToImport(src);
        Assert.NotEqual(first, second);
        Assert.Contains("0007", File.ReadAllText(first!));                                        // önceki kopya korunur
    }

    [Fact]
    public async Task Acik_yarisin_ReaderData_klasoru_kaybolursa_yeniden_olusturulmaz_uyarilir_onarilir_guvenli_kopya_alinir()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("uyg"), null, dir.File("YBT"));
        string db = paths.NewRaceFolderDb("Güvenlik", DataClass.Real);
        string folder = Path.GetDirectoryName(db)!;
        string readerData = Path.Combine(folder, RaceFolder.ReaderDataDir);
        var options = new RuntimeOptions { TempRoot = dir.File("uyg\\Gecici") };
        await using var rt = EventRuntime.CreateNew(db, "Güvenlik", DataClass.Real, new AppLog(dir.File("l.log")), options);
        var problems = new List<string?>();
        rt.FolderProblemChanged += p => { lock (problems) problems.Add(p); };
        Assert.Null(rt.FolderProblem);

        string aside = dir.File("kenar-ReaderData");
        Directory.Move(readerData, aside);                                                      // kullanıcı ReaderData'yı taşıdı
        await Until(() => rt.FolderProblem is not null);
        Assert.NotNull(rt.FolderProblem);
        Assert.Contains("ReaderData", rt.FolderProblem);
        await Task.Delay(2500);
        Assert.False(Directory.Exists(readerData));                                             // kendiliğinden yeniden oluşturulmadı
        Assert.NotNull(rt.FolderTempPath);
        Assert.False(rt.FolderTempPath!.StartsWith(paths.RacesRoot, StringComparison.OrdinalIgnoreCase));   // geçici kayıt arşiv dışında

        // Güvenli kopya başka bir konuma: aynı yarış kimliği, açık yarış değişmez.
        string safe = rt.SaveSafeCopy(dir.File("Kurtarilan"));
        using (var copy = EventDatabase.Open(safe)) Assert.Equal(rt.Db.EventId, copy.EventId);
        Assert.True(Directory.Exists(Path.Combine(Path.GetDirectoryName(safe)!, RaceFolder.ReaderDataDir)));

        // Kullanıcı onayıyla onarım: klasör yerinde → ReaderData yeniden kurulur, sorun kalkar.
        rt.RepairRaceFolder();
        Assert.True(Directory.Exists(readerData));
        Assert.Null(rt.FolderProblem);
        lock (problems)
        {
            Assert.Contains(problems, p => p is not null);
            Assert.Null(problems[^1]);
        }
    }
}
