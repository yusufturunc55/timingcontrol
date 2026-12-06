using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 43: yeni yarışın bağımsız kurulumu ve sade Mesafeler adımının servisleri. SENTETİK yarışlar; mesafe / nokta adları yalnızca
/// test kurgusudur, programda sabit kodlanmaz. Kök neden arayüzdeydi (önceki yarışa bağlı sihirbaz penceresi yeniden kullanılıyordu; --r43
/// gerçek pencerelerle denetler); bu testler veri katmanında yarışların birbirinden yalıtıldığını ve silme / reader paylaşımının veriyi koruduğunu sınar.
/// </summary>
public class Revizyon43BagimsizKurulumTests
{
    private static readonly DateTime Gun = new(2027, 4, 25, 9, 0, 0);

    private static RuntimeOptions Options() => new() { FolderServices = false };

    private static string Chip(int n) => "0581" + (430000 + n).ToString("D8");

    private static EventRuntime NewSetupRace(TempDir dir, string name)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), name, DataClass.Real, new AppLog(dir.File("log")), Options());
        rt.SaveRaceInfo(name, new DateTime(2027, 4, 25), "");
        rt.BeginSetup();
        return rt;
    }

    private static void AddAthletes(EventRuntime rt, string race, int from, int count)
    {
        var list = new List<ImportedAthlete>();
        for (int i = from; i < from + count; i++) list.Add(new ImportedAthlete(i.ToString(), Chip(i), "A" + i, "S", race, "TUR", "", i % 2 == 0 ? "K" : "E", "30-34"));
        rt.ImportAthletes(list);
    }

    private static int AddTp(EventRuntime rt, int raceId, string name, int m)
    {
        var items = rt.GetCourse(raceId).Points.Select(e => new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM)).ToList();
        items.Insert(items.Count - 1, new CourseEditItem(0, name, PointKind.Checkpoint, m));
        rt.SaveCourse(raceId, items);
        return rt.GetCourse(raceId).Points.Single(e => e.Point.Name == name).Point.Id;
    }

    private static List<PointKind> Kinds(EventRuntime rt, int raceId) => [.. rt.GetCourse(raceId).Points.Select(e => e.Point.Kind)];

    /// <summary>Önceki yarışı tamamen yapılandırır: mesafe, grup, Start / TP, bilgisayar, reader, sporcu, resmi start, ham okuma.</summary>
    private static async Task<string> FullyConfiguredRace(TempDir dir)
    {
        await using var a = NewSetupRace(dir, "R43 Önceki");
        AddAthletes(a, "Marathon", 1, 5);
        var mar = a.Engine.Races.Single();
        mar = a.SaveRace(mar with { DistanceM = 42195 });
        var start = a.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        a.SaveCourse(mar.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "Köprü", PointKind.Checkpoint, 21000),
            new CourseEditItem(a.MainFinish!.Id, a.MainFinish.Name, PointKind.Finish, 42195)]);
        a.SaveGroup(new RaceGroup(0, "Elite", 0));
        a.SaveComputer(new ComputerRecord(0, "START-PC", "", "192.0.2.10", (int)ComputerRole.Field, start.Id));
        int reader = a.SaveReader(new ReaderConfig(0, "Start 1", "192.0.2.11", 10000, start.Id, false, ComputerName: "START-PC")).Config.Id;
        a.SaveRace(a.Engine.Races.Single() with { GunTime = Gun });
        string file = dir.File("start.txt");
        File.WriteAllLines(file, [IpicoLineBuilder.BuildTagLine(0, Chip(1), 0, 1, Gun.AddSeconds(5))]);
        a.ImportPassFile(file, reader);
        Assert.True(a.Db.RawCount > 0);
        return a.Db.Path;
    }

    [Fact]
    public async Task Yeni_yaris_onceki_yarisin_hicbir_yaris_ozel_verisini_almaz()
    {
        using var dirA = new TempDir();
        using var dirB = new TempDir();
        await FullyConfiguredRace(dirA);

        await using var b = NewSetupRace(dirB, "R43 Yeni");
        Assert.Empty(b.Engine.Races);                                    // mesafe yok (Marathon gelmedi)
        Assert.Empty(b.Groups);                                          // grup yok
        Assert.Empty(b.Engine.Athletes);                                 // sporcu / chip eşleşmesi yok
        Assert.Empty(b.Readers);                                         // reader / reader ataması yok
        Assert.Empty(b.GetComputers());                                  // bilgisayar yok
        Assert.Equal(0, b.Db.RawCount);                                  // geçiş / ham okuma yok
        var point = Assert.Single(b.Engine.Points);                      // yalnızca varsayılan Finish
        Assert.Equal(PointKind.Finish, point.Kind);
        Assert.Empty(b.Db.GetTagListFiles());
        Assert.Equal((int)SetupStep.RaceInfo, b.GetSetupState()!.CurrentStep);
        Assert.False(b.GetSetupState()!.Finished);
    }

    [Fact]
    public async Task Startlistten_yalnizca_kendi_mesafeleri_olusur_her_biri_yalnizca_Finish_ile()
    {
        using var dirA = new TempDir();
        using var dirB = new TempDir();
        await FullyConfiguredRace(dirA);
        await using var b = NewSetupRace(dirB, "R43 Üç Mesafe");
        AddAthletes(b, "5K", 1, 4);
        AddAthletes(b, "10K", 5, 4);
        AddAthletes(b, "21K", 9, 4);
        Assert.Equal(["10K", "21K", "5K"], b.Engine.Races.Select(r => r.Name).OrderBy(x => x, StringComparer.Ordinal));
        foreach (var r in b.Engine.Races) Assert.Equal([PointKind.Finish], Kinds(b, r.Id));
        Assert.All(b.Engine.Races, r => Assert.Null(r.GunTime));        // kurulum saati başlatmaz
    }

    [Fact]
    public async Task Iki_bagimsiz_yaris_farkli_mesafelerle_birbirine_karismaz_ve_yeniden_acilinca_korunur()
    {
        using var dirA = new TempDir();
        using var dirB = new TempDir();
        string dbA = await FullyConfiguredRace(dirA);
        string dbB;
        await using (var b = NewSetupRace(dirB, "R43 İkinci"))
        {
            AddAthletes(b, "5K", 1, 3);
            var k5 = b.Engine.Races.Single();
            AddTp(b, k5.Id, "KM2", 2000);
            b.SaveSetupProgress(SetupStep.Distances);
            dbB = b.Db.Path;
        }

        await using (var a = EventRuntime.Open(dbA, new AppLog(dirA.File("log2")), Options()))
        {
            var mar = Assert.Single(a.Engine.Races);
            Assert.Equal("Marathon", mar.Name);
            Assert.Equal(["Start", "Köprü", "Finish"], a.GetCourse(mar.Id).Points.Select(e => e.Point.Name));
            Assert.Equal("Start 1", Assert.Single(a.Readers).Config.Name);
            Assert.Contains(a.GetComputers(), c => c.Name == "START-PC");
            Assert.Equal(Gun, mar.GunTime);
            Assert.DoesNotContain(a.Engine.Points, p => p.Name == "KM2");
        }
        await using (var b = EventRuntime.Open(dbB, new AppLog(dirB.File("log2")), Options()))
        {
            var k5 = Assert.Single(b.Engine.Races);
            Assert.Equal("5K", k5.Name);
            Assert.Equal([PointKind.Checkpoint, PointKind.Finish], Kinds(b, k5.Id));   // yarım kurulum kendi kaydını korur
            Assert.Equal((int)SetupStep.Distances, b.GetSetupState()!.CurrentStep);
            Assert.Empty(b.Readers);
            Assert.DoesNotContain(b.Engine.Points, p => p.Name is "Start" or "Köprü");
        }
    }

    [Fact]
    public async Task Mesafe_silme_sporcu_chip_ve_ham_okumayi_silmez_iliskili_kayit_uyarisi_verilir()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir, "R43 Silme");
        AddAthletes(rt, "10K", 1, 6);
        AddAthletes(rt, "5K", 7, 2);
        var k10 = rt.Engine.Races.Single(r => r.Name == "10K");
        int tp = AddTp(rt, k10.Id, "KM5", 5000);
        int reader = rt.SaveReader(new ReaderConfig(0, "KM5-1", "192.0.2.5", 10000, tp, false)).Config.Id;
        string file = dir.File("km5.txt");
        File.WriteAllLines(file, [IpicoLineBuilder.BuildTagLine(0, Chip(1), 0, 1, Gun.AddMinutes(20)), IpicoLineBuilder.BuildTagLine(0, Chip(2), 0, 1, Gun.AddMinutes(21))]);
        rt.ImportPassFile(file, reader);

        var impact = rt.GetDistanceDeleteImpact(k10.Id);
        Assert.Equal(6, impact.Athletes);
        Assert.Equal(6, impact.Chips);
        Assert.Equal(1, impact.Readers);
        Assert.Equal(2, impact.RawReads);
        Assert.True(impact.HasRelated);

        long raw = rt.Db.RawCount;
        var chips = rt.Engine.Athletes.Select(a => (a.Bib, a.ChipId)).OrderBy(x => x.Bib).ToList();
        rt.DeleteRace(k10.Id);
        Assert.DoesNotContain(rt.Engine.Races, r => r.Id == k10.Id);
        Assert.Equal(8, rt.Engine.Athletes.Count);                                       // sporcular silinmedi
        Assert.Equal(chips, rt.Engine.Athletes.Select(a => (a.Bib, a.ChipId)).OrderBy(x => x.Bib).ToList());   // chip eşleşmeleri aynı
        Assert.Equal(raw, rt.Db.RawCount);                                                // ham okumalar silinmedi
        Assert.Equal(6, rt.Engine.Athletes.Count(a => a.RaceId == Race.Unassigned));
        Assert.Contains(rt.Readers, r => r.Config.Id == reader);                          // reader kaydı duruyor
        Assert.Equal([PointKind.Finish], Kinds(rt, rt.Engine.Races.Single().Id));        // 5K parkuru etkilenmedi
    }

    [Fact]
    public async Task Iliskili_kaydi_olmayan_mesafe_uyarisiz_silinir()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir, "R43 Boş Mesafe");
        var empty = rt.SaveRace(new Race(0, "3K", 0, 3000, 1, null, 0));
        var impact = rt.GetDistanceDeleteImpact(empty.Id);
        Assert.False(impact.HasRelated);
        Assert.Equal(0, impact.Athletes);
        rt.DeleteRace(empty.Id);
        Assert.Empty(rt.Engine.Races);
    }

    [Fact]
    public async Task Ayni_reader_baska_mesafede_kullanilir_yeni_reader_kaydi_olusmaz_parkurlar_karismaz()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir, "R43 Ortak Reader");
        var k10 = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        var k21 = rt.SaveRace(new Race(0, "21K", 0, 21097, 1, null, 0));
        int km5 = AddTp(rt, k10.Id, "KM5", 5000);
        int km5b = AddTp(rt, k21.Id, "KM5", 5000);
        Assert.NotEqual(km5, km5b);                                              // aynı ad otomatik ortak yapılmaz
        int km15 = AddTp(rt, k21.Id, "KM15", 15000);
        rt.SaveReader(new ReaderConfig(0, "KM5-1", "192.0.2.5", 10000, km5, false));
        var before10 = rt.GetCourse(k10.Id).Points.Select(e => (e.Point.Id, e.DistanceM)).ToList();

        var candidates = rt.ReaderShareCandidates(km5);
        Assert.Contains(candidates, c => c.RaceId == k21.Id && c.PointId == km5b);
        Assert.DoesNotContain(candidates, c => c.PointId == km15 && c.RaceId == k10.Id);

        rt.ShareReaderPoint(km5, k21.Id, km5b);
        Assert.Single(rt.Readers);                                               // yeni reader kaydı yok
        Assert.Equal(before10, rt.GetCourse(k10.Id).Points.Select(e => (e.Point.Id, e.DistanceM)).ToList());   // 10K değişmedi
        Assert.Equal([(km5, 5000), (km15, 15000), (rt.MainFinish!.Id, 21097)],
            rt.GetCourse(k21.Id).Points.Select(e => (e.Point.Id, e.DistanceM)).ToList());                       // 21K: km korunur
        Assert.DoesNotContain(rt.Engine.Points, p => p.Id == km5b);              // boş kalan nokta kaldırıldı
        Assert.Empty(rt.ReaderShareCandidates(km5));                             // ikinci kez eklenmez
    }

    [Fact]
    public async Task Verisi_olan_ya_da_turu_farkli_nokta_reader_paylasimina_aday_olmaz()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir, "R43 Aday");
        var k10 = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        var k21 = rt.SaveRace(new Race(0, "21K", 0, 21097, 1, null, 0));
        int km5 = AddTp(rt, k10.Id, "KM5", 5000);
        int own = AddTp(rt, k21.Id, "KM5", 5000);
        rt.SaveReader(new ReaderConfig(0, "KM5-1", "192.0.2.5", 10000, km5, false));
        rt.SaveReader(new ReaderConfig(0, "KM5-21K", "192.0.2.6", 10000, own, false));   // kendi reader'ı var → birleştirilmez
        Assert.Empty(rt.ReaderShareCandidates(km5));
        Assert.Throws<ArgumentException>(() => rt.ShareReaderPoint(km5, k21.Id, own));
        Assert.Equal(2, rt.Readers.Count);
        Assert.Empty(rt.ReaderShareCandidates(rt.MainFinish!.Id));              // Finish burada paylaşılmaz
    }
}
