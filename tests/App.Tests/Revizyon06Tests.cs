using System.Diagnostics;
using System.Text;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 06: mesafe ve kategori yönetimi. Parkur mesafesi, yarış grubu ve yaş kategorisi sporcunun üç bağımsız alanıdır
/// (veri modeli, 0.6.4); hepsi başlangıç listesindeki ayrı sütunlardan gelir, kendiliğinden atanmaz/tahmin edilmez;
/// Kayıtsız ve mesafesi atanmamış sporcular ayrı sayılır; mesafe ya da grup silinince sporcu/chip silinmez.
/// </summary>
public class Revizyon06Tests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);
    private long _seq;

    private sealed class Setup : IAsyncDisposable
    {
        public required TempDir Dir;
        public required EventRuntime Rt;
        public required string Path;
        public required AppLog Log;
        public required int StartReader;
        public required int FinishReader;

        public async ValueTask DisposeAsync()
        {
            await Rt.DisposeAsync();
            Dir.Dispose();
        }
    }

    private static Setup Create()
    {
        var dir = new TempDir();
        string path = dir.File("r06.tcc");
        var log = new AppLog(dir.File("log"));
        var rt = TestEvents.CreateNew(path, "Revizyon 06", DataClass.Real, log, new RuntimeOptions());
        var points = rt.Engine.Points;
        var s = rt.SaveReader(new ReaderConfig(0, "Start", "127.0.0.1", 10000, points.Single(p => p.Kind == PointKind.Start).Id, true));
        var f = rt.SaveReader(new ReaderConfig(0, "Finish", "127.0.0.1", 10001, points.Single(p => p.Kind == PointKind.Finish).Id, true));
        return new Setup { Dir = dir, Rt = rt, Path = path, Log = log, StartReader = s.Config.Id, FinishReader = f.Config.Id };
    }

    private static string Chip(int n) => "0580" + n.ToString("D8");

    private static void Approve(Setup s, IEnumerable<int> bibs)
    {
        string path = s.Dir.File($"tl{Guid.NewGuid():N}.csv");
        File.WriteAllText(path, "Chip;Bib\n" + string.Concat(bibs.Select(b => $"{Chip(b)};{b}\n")), new UTF8Encoding(false));
        var (file, _) = s.Rt.AttachTagList(path);
        s.Rt.ApproveTagList(file.Id, new TagListMapping(true, 0, 1, null));
    }

    private static List<SheetAthlete> Sheet(string csv)
    {
        var data = TabularReader.Read(Encoding.UTF8.GetBytes(csv));
        return AthleteSheet.Parse(data, true, AthleteSheet.SuggestColumns(data.Rows[0].Cells)).Rows.ToList();
    }

    private static void Import(Setup s, string csv) => s.Rt.ApplyAthleteMatch(s.Rt.PlanAthleteMatch(Sheet(csv)));

    private void Read(Setup s, int readerId, string chip, double secondsAfterGun)
    {
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, Gun.AddSeconds(secondsAfterGun)));
        s.Rt.Db.AppendReads([new RawRead(readerId, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, ++_seq)]);
    }

    private const string StartList =
        "Bib;Ad;Soyad;Cinsiyet;Kategori;Mesafe;Yarış Grubu;Ülke\n" +
        "1;Ali;Koş;E;M40-44;Marathon;Genel;TUR\n" +
        "2;Ayşe;Yol;K;W35-39;Half Marathon;Genel;TUR\n" +
        "3;Can;Hız;E;;15K;;TUR\n" +                       // grup yazılmamış
        "4;Deniz;Su;K;W20-24;10K;Genel;TUR\n" +
        "5;Eren;Elit;E;MPRO;Marathon;Elite;KEN\n" +       // aynı parkurda farklı grup
        "6;Fatma;Teker;K;;Marathon;Wheelchair;TUR\n" +
        "7;Gül;Boş;K;W50-54;;Genel;TUR\n" +               // mesafe yazılmamış
        "8;Hakan;Tekrar;E;;  half   MARATHON ; elite ;TUR\n"; // aynı mesafe ve grup, farklı yazım

    [Fact]
    public async Task Mesafeler_baslangic_listesindeki_gercek_bilgiden_olusur_ve_mesafesiz_sporcuya_atanmaz()
    {
        await using var s = Create();
        Assert.Empty(s.Rt.Engine.Races); // sabit/varsayılan mesafe yok
        Approve(s, Enumerable.Range(1, 10));
        Assert.Empty(s.Rt.Engine.Races); // Tag List onayı mesafe oluşturmaz ("Genel" yok)
        Assert.All(s.Rt.Engine.Athletes, a => Assert.Equal(Race.Unassigned, a.RaceId));

        Import(s, StartList);
        Assert.Equal(["Marathon", "Half Marathon", "15K", "10K"], s.Rt.Engine.Races.Select(r => r.Name));
        Assert.Equal(["Genel", "Elite", "Wheelchair"], s.Rt.Groups.Select(g => g.Name));
        var e = s.Rt.Engine;
        Assert.Equal("Half Marathon", e.Races.Single(r => r.Id == e.FindByBib("8")!.RaceId).Name); // tekrar oluşturulmadı
        Assert.Equal(Race.Unassigned, e.FindByBib("7")!.RaceId); // mesafe kendiliğinden atanmadı
        Assert.Equal(Race.Unassigned, e.FindByBib("9")!.RaceId); // Kayıtsız: mesafe yok
        Assert.Equal(("W35-39", "K"), (e.FindByBib("2")!.AgeCategory, e.FindByBib("2")!.Gender)); // kategori aktarıldı
        Assert.Equal("", e.FindByBib("3")!.AgeCategory); // kategori yoksa boş (hesaplanmadı)

        // Aynı liste tekrar: mükerrer mesafe ve mükerrer sporcu yok.
        Import(s, StartList);
        Assert.Equal(4, e.Races.Count);
        Assert.Equal(3, s.Rt.Groups.Count);
        Assert.Equal(0, s.Rt.LastImportCreatedGroups);
        Assert.Equal(10, e.Athletes.Count);
        Assert.Equal(10, s.Rt.Db.GetAthletes().Count);
    }

    [Fact]
    public async Task Panel_sayilari_Kayitsiz_ve_mesafesi_atanmamisi_ayirir_ve_veritabaniyla_ayni()
    {
        await using var s = Create();
        Approve(s, Enumerable.Range(1, 10));
        Import(s, StartList);
        var c = s.Rt.Engine.GetPanelCounts();
        Assert.Equal(10, c.All.Registered);
        Assert.Equal(2, c.Unregistered.Registered);   // 9, 10
        Assert.Equal(1, c.Unassigned.Registered);     // 7 (kayıtlı, mesafesi yok)
        Assert.Equal((0, 0), (c.All.Started, c.All.Finished)); // yarış başlamadı

        var db = s.Rt.Db.GetAthletes();
        var raceIds = s.Rt.Db.GetRaces().Select(r => r.Id).ToHashSet();
        Assert.Equal(db.Count, c.All.Registered);
        Assert.Equal(db.Count(a => a.IsUnregistered), c.Unregistered.Registered);
        Assert.Equal(db.Count(a => !a.IsUnregistered && !raceIds.Contains(a.RaceId)), c.Unassigned.Registered);
        foreach (var r in s.Rt.Engine.Races) Assert.Equal(db.Count(a => a.RaceId == r.Id), s.Rt.Engine.GetSummary(r.Id).Registered);
    }

    [Fact]
    public async Task Start_ve_finish_sayilari_gecislerden_hesaplanir()
    {
        await using var s = Create();
        Approve(s, [1, 2, 3]);
        Import(s, "Bib;Ad;Soyad;Mesafe\n1;A;A;10K\n2;B;B;10K\n3;C;C;10K\n");
        TestEvents.AddStartToCourses(s.Rt); // kullanıcı mesafeye "Start Ekle" yaptı
        var race = s.Rt.Engine.Races.Single();
        Assert.Equal((3, 0, 0), Sum(s.Rt.Engine.GetSummary(race.Id)));
        s.Rt.SetGun(race.Id, Gun, "test");
        Read(s, s.StartReader, Chip(1), 5);
        Read(s, s.StartReader, Chip(2), 6);
        Read(s, s.FinishReader, Chip(1), 2400);
        s.Rt.Rebuild();
        Assert.Equal((3, 2, 1), Sum(s.Rt.Engine.GetSummary(race.Id)));
        Assert.Equal((3, 2, 1), Sum(s.Rt.Engine.GetPanelCounts().All));

        static (int, int, int) Sum(RaceSummary r) => (r.Registered, r.Started, r.Finished);
    }

    [Fact]
    public async Task Elle_mesafe_ve_yaris_grubu_olusturma_ad_degistirme_km()
    {
        await using var s = Create();
        var m = s.Rt.SaveRace(new Race(0, "Marathon", 0, 42195, 1, null, 0));
        var elites = s.Rt.SaveGroup(new RaceGroup(0, "Elites", 0));
        Assert.Throws<ArgumentException>(() => s.Rt.SaveGroup(new RaceGroup(0, " ELITES ", 0))); // aynı grup adı
        s.Rt.SaveGroup(elites with { Name = "Elite" });
        s.Rt.SaveGroup(new RaceGroup(0, "Marathon", 0)); // grup ve parkur ayrı alanlar: aynı ad kullanılabilir
        Assert.Equal("42,195", m.KmText.Replace('.', ','));
        Assert.Throws<ArgumentException>(() => s.Rt.SaveRace(new Race(0, " marathon ", 0, 0, 1, null, 0))); // aynı ad
        s.Rt.SaveRace(m with { Name = "Maraton", DistanceM = 42200 });
        Assert.Equal("Maraton", s.Rt.Engine.Races.Single(r => r.Id == m.Id).Name);

        // Yeniden açınca uzunluk ve yarış grupları korunur (şema 7).
        await s.Rt.DisposeAsync();
        s.Rt = EventRuntime.Open(s.Path, s.Log, new RuntimeOptions()); // Setup kapanışta bunu kapatır
        Assert.Equal(("Maraton", 42200), s.Rt.Engine.Races.Where(r => r.Id == m.Id).Select(r => (r.Name, r.DistanceM)).Single());
        Assert.Equal(["Elite", "Marathon"], s.Rt.Groups.Select(g => g.Name));
        Assert.Single(s.Rt.Engine.Races);
    }

    [Fact]
    public async Task Parkur_mesafesi_yaris_grubu_ve_yas_kategorisi_bagimsiz_alanlardir()
    {
        await using var s = Create();
        Approve(s, Enumerable.Range(1, 10));
        Import(s, StartList);
        var e = s.Rt.Engine;
        int RaceOf(string name) => e.Races.Single(r => r.Name == name).Id;
        int GroupOf(string name) => s.Rt.Groups.Single(g => g.Name == name).Id;

        // Aynı parkurda (Marathon) üç ayrı grup; her sporcuda üç alan ayrı.
        Assert.Equal((RaceOf("Marathon"), GroupOf("Genel"), "M40-44"), Fields("1"));
        Assert.Equal((RaceOf("Marathon"), GroupOf("Elite"), "MPRO"), Fields("5"));
        Assert.Equal((RaceOf("Marathon"), GroupOf("Wheelchair"), ""), Fields("6"));
        Assert.Equal((RaceOf("Half Marathon"), GroupOf("Elite"), ""), Fields("8"));   // grup bir parkura bağlı değil
        Assert.Equal((RaceOf("15K"), RaceGroup.None, ""), Fields("3"));             // grup yazılmamış → atanmaz
        Assert.Equal((Timing.Racing.Race.Unassigned, GroupOf("Genel"), "W50-54"), Fields("7")); // mesafe yoksa grup yine alınır
        Assert.Equal((Timing.Racing.Race.Unassigned, RaceGroup.None, ""), Fields("9"));  // Kayıtsız

        var c = e.GetPanelCounts();
        Assert.Equal((4, 2, 1), (c.Groups[GroupOf("Genel")].Registered, c.Groups[GroupOf("Elite")].Registered, c.Groups[GroupOf("Wheelchair")].Registered));
        Assert.Equal(3, e.GetSummary(RaceOf("Marathon")).Registered); // grup sayımı parkur sayımını değiştirmez

        // Kalıcılık: veritabanında üç alan ayrı sütun.
        var stored = s.Rt.Db.GetAthletes().Single(a => a.Bib == "5");
        Assert.Equal((RaceOf("Marathon"), GroupOf("Elite"), "MPRO", Chip(5)), (stored.RaceId, stored.GroupId, stored.AgeCategory, stored.ChipId));

        // Grup sütunu olmayan liste: mevcut gruplar korunur, yeni grup oluşmaz, tahmin edilmez.
        Import(s, "Bib;Ad;Soyad;Mesafe\n5;Eren;Elit;Marathon\n");
        Assert.Equal(GroupOf("Elite"), e.FindByBib("5")!.GroupId);
        Assert.Equal(3, s.Rt.Groups.Count);

        (int, int, string) Fields(string bib)
        {
            var a = e.FindByBib(bib)!;
            return (a.RaceId, a.GroupId, a.AgeCategory);
        }
    }

    [Fact]
    public async Task Toplu_grup_atamasi_ve_grup_silme_sonuclari_chipleri_ve_mesafeyi_degistirmez()
    {
        await using var s = Create();
        Approve(s, Enumerable.Range(1, 6));
        Import(s, "Bib;Ad;Soyad;Kategori;Mesafe;Yarış Grubu\n1;A;A;M40;10K;Genel\n2;B;B;W35;10K;Genel\n3;C;C;;10K;\n");
        var tenK = s.Rt.Engine.Races.Single();
        s.Rt.SetGun(tenK.Id, Gun, "test");
        Read(s, s.StartReader, Chip(1), 5);
        Read(s, s.FinishReader, Chip(1), 2400);
        s.Rt.Rebuild();
        var before = s.Rt.Engine.GetResult(s.Rt.Engine.FindByBib("1")!.Id)!;
        long raw = s.Rt.Db.RawCount;

        var elite = s.Rt.SaveGroup(new RaceGroup(0, "Elite", 0));
        var ids = s.Rt.Engine.Athletes.Where(a => a.Bib is "1" or "3").Select(a => a.Id).ToList();
        Assert.Equal(2, s.Rt.AssignGroup(ids, elite.Id));
        Assert.Equal(0, s.Rt.AssignGroup(ids, elite.Id)); // değişiklik yok
        var a1 = s.Rt.Engine.FindByBib("1")!;
        Assert.Equal((tenK.Id, elite.Id, "M40", Chip(1)), (a1.RaceId, a1.GroupId, a1.AgeCategory, a1.ChipId));
        var after = s.Rt.Engine.GetResult(a1.Id)!;
        Assert.Equal((before.Status, before.MatTime, before.GunTime), (after.Status, after.MatTime, after.GunTime)); // sonuç değişmedi
        Assert.Equal(elite.Id, s.Rt.Db.GetAthletes().Single(a => a.Bib == "1").GroupId);
        Assert.Equal(2, s.Rt.Engine.GetPanelCounts().Groups[elite.Id].Registered);

        Assert.Equal(2, s.Rt.DeleteGroup(elite.Id));
        Assert.DoesNotContain(s.Rt.Groups, g => g.Id == elite.Id);
        a1 = s.Rt.Engine.FindByBib("1")!;
        Assert.Equal((tenK.Id, RaceGroup.None, Chip(1)), (a1.RaceId, a1.GroupId, a1.ChipId)); // mesafe ve chip korunur
        Assert.Equal(AthleteStatus.Finished, s.Rt.Engine.GetResult(a1.Id)!.Status);
        Assert.Equal(6, s.Rt.Db.GetAthletes().Count);
        Assert.Equal(raw, s.Rt.Db.RawCount);
        Assert.Equal(6, s.Rt.Db.GetTagListEntries().Count);
    }

    [Fact]
    public async Task Toplu_mesafe_atamasi_chip_ve_ham_kayitlari_korur()
    {
        await using var s = Create();
        Approve(s, Enumerable.Range(1, 6));
        var tenK = s.Rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        s.Rt.SetGun(tenK.Id, Gun, "test");
        Read(s, s.StartReader, Chip(1), 5);
        Read(s, s.FinishReader, Chip(1), 2400);
        s.Rt.Rebuild();
        long raw = s.Rt.Db.RawCount;
        var ids = s.Rt.Engine.Athletes.Where(a => int.Parse(a.Bib) <= 3).Select(a => a.Id).ToList();

        Assert.Equal(3, s.Rt.AssignRace(ids, tenK.Id));
        Assert.Equal(0, s.Rt.AssignRace(ids, tenK.Id)); // değişiklik yok
        var a1 = s.Rt.Engine.FindByBib("1")!;
        Assert.Equal((tenK.Id, Chip(1)), (a1.RaceId, a1.ChipId));
        Assert.Equal(AthleteStatus.Finished, s.Rt.Engine.GetResult(a1.Id)!.Status); // geçişler yeniden uygulandı
        Assert.Equal(raw, s.Rt.Db.RawCount);
        Assert.Equal(6, s.Rt.Db.GetAthletes().Count);

        // Mesafeyi kaldırma (atanmamış) ve geri.
        Assert.Equal(1, s.Rt.AssignRace([a1.Id], Race.Unassigned));
        Assert.Equal(AthleteStatus.Registered, s.Rt.Engine.GetResult(a1.Id)!.Status);
        Assert.Equal(raw, s.Rt.Db.RawCount);
    }

    [Fact]
    public async Task Mesafe_silinince_sporcu_chip_ve_ham_kayit_silinmez()
    {
        await using var s = Create();
        Approve(s, Enumerable.Range(1, 4));
        Import(s, "Bib;Ad;Soyad;Mesafe\n1;A;A;10K\n2;B;B;10K\n3;C;C;5K\n");
        var tenK = s.Rt.Engine.Races.Single(r => r.Name == "10K");
        Read(s, s.FinishReader, Chip(1), 100);
        s.Rt.Rebuild();
        long raw = s.Rt.Db.RawCount;

        Assert.Equal(2, s.Rt.DeleteRace(tenK.Id));
        Assert.DoesNotContain(s.Rt.Engine.Races, r => r.Id == tenK.Id);
        Assert.Equal(4, s.Rt.Db.GetAthletes().Count);
        var a1 = s.Rt.Engine.FindByBib("1")!;
        Assert.Equal((Race.Unassigned, Chip(1), "A A"), (a1.RaceId, a1.ChipId, a1.FullName));
        Assert.Equal(raw, s.Rt.Db.RawCount);
        Assert.Equal(2, s.Rt.Engine.GetPanelCounts().Unassigned.Registered);
        Assert.Equal(1, s.Rt.Engine.GetPanelCounts().Unregistered.Registered);
        Assert.Equal(4, s.Rt.Db.GetTagListEntries().Count);

        // Aynı liste tekrar yüklenince silinen mesafe listedeki adla yeniden oluşur (bir kez).
        Import(s, "Bib;Ad;Soyad;Mesafe\n1;A;A;10K\n2;B;B;10K\n3;C;C;5K\n");
        Assert.Single(s.Rt.Engine.Races, r => r.Name == "10K");
        Assert.Equal(4, s.Rt.Engine.Athletes.Count);
    }

    [Fact]
    public async Task Tag_List_yokken_mesafesiz_yeni_kayit_atanmamis_kalir()
    {
        await using var s = Create();
        Import(s, "Bib;Ad;Soyad;Mesafe\n1;A;A;\n2;B;B;10K\n");
        Assert.Equal(Race.Unassigned, s.Rt.Engine.FindByBib("1")!.RaceId);
        Assert.Single(s.Rt.Engine.Races);
        Assert.Equal(1, s.Rt.ImportAthletes([new ImportedAthlete("3", "", "C", "C", "", "", "", "", "")]).Added);
        Assert.Equal(Race.Unassigned, s.Rt.Engine.FindByBib("3")!.RaceId);
        Assert.Single(s.Rt.Engine.Races); // "Genel" oluşturulmadı
    }

    [Fact]
    public async Task Buyuk_listede_mesafe_olusturma_ve_toplu_atama_hizli()
    {
        await using var s = Create();
        const int n = 25_000;
        Approve(s, Enumerable.Range(1, n));
        string[] courses = ["Marathon", "Half Marathon", "15K", "10K"];
        string[] groups = ["Genel", "Genel", "Genel", "Elite", "Wheelchair"];
        var sheet = new StringBuilder("Bib;Ad;Soyad;Kategori;Mesafe;Yarış Grubu\n");
        for (int i = 1; i <= n - 100; i++)
        {
            sheet.Append(i).Append(";Ad").Append(i).Append(";S;C").Append(i % 7).Append(';').Append(courses[i % courses.Length]).Append(';').Append(groups[i % groups.Length]).Append('\n');
        }
        var sw = Stopwatch.StartNew();
        Import(s, sheet.ToString());
        long importMs = sw.ElapsedMilliseconds;
        Assert.Equal(4, s.Rt.Engine.Races.Count);
        Assert.Equal(3, s.Rt.Groups.Count);
        var c = s.Rt.Engine.GetPanelCounts();
        Assert.Equal((n, 100, 0), (c.All.Registered, c.Unregistered.Registered, c.Unassigned.Registered));

        var target = s.Rt.Engine.Races.Single(r => r.Name == "10K");
        var ids = s.Rt.Engine.Athletes.Where(a => a.RaceId != target.Id).Take(10_000).Select(a => a.Id).ToList();
        sw.Restart();
        Assert.Equal(10_000, s.Rt.AssignRace(ids, target.Id));
        long assignMs = sw.ElapsedMilliseconds;
        Assert.Equal(n, s.Rt.Db.GetAthletes().Count);
        var elite = s.Rt.Groups.Single(g => g.Name == "Elite");
        sw.Restart();
        int movedGroups = s.Rt.AssignGroup([.. s.Rt.Engine.Athletes.Where(a => a.GroupId != elite.Id).Take(10_000).Select(a => a.Id)], elite.Id);
        long groupMs = sw.ElapsedMilliseconds;
        Assert.Equal(10_000, movedGroups);
        Console.WriteLine($"R06 {n}: içe aktarma {importMs} ms, 10.000 sporcuya toplu mesafe ataması {assignMs} ms, toplu grup ataması {groupMs} ms");
    }
}
