using System.Net;
using System.Net.Sockets;
using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 41: Adım adım yarış kurulum sihirbazının servis katmanı. SENTETİK yarışlar (gerçek veri yok); mesafe, nokta ve bilgisayar adları
/// yalnızca test kurgusudur, programda sabit kodlanmaz. Senaryolar: yeni yarış, boş klasör, yarım kalan kurulum, eski (kurulum kaydı olmayan) yarış,
/// çevrimdışı yarış, çok mesafe, çok Finish, çok bilgisayar / çok reader, parkurdan nokta çıkarma uyarısı.
/// </summary>
public class Revizyon41KurulumTests
{
    private static RuntimeOptions Options() => new() { FolderServices = false };

    private static string Chip(int n) => "0581" + n.ToString("D8");

    /// <summary>Sihirbazla oluşturulmuş gibi yeni yarış: yalnızca Finish noktası, kurulum başlatılmış.</summary>
    private static EventRuntime NewSetupRace(TempDir dir, string name = "R41 Test Koşusu")
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), name, DataClass.Real, new AppLog(dir.File("log")), Options());
        rt.SaveRaceInfo(name, new DateTime(2027, 4, 25), "Test Organizasyonu");
        rt.BeginSetup();
        return rt;
    }

    private static void AddAthletes(EventRuntime rt, string race, int from, int count)
    {
        var list = new List<ImportedAthlete>();
        for (int i = from; i < from + count; i++) list.Add(new ImportedAthlete(i.ToString(), Chip(i), "A" + i, "S", race, "TUR", "", i % 2 == 0 ? "K" : "E", "30-34"));
        rt.ImportAthletes(list);
    }

    private static CourseEditItem Item(TimingPoint p, int km) => new(p.Id, p.Name, p.Kind, km);

    [Fact]
    public async Task Yeni_yaris_kurulumu_baslar_zorunlu_eksikler_listelenir_ve_tamamlanamaz()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        Assert.True(rt.SetupPending);
        var state = rt.GetSetupState()!;
        Assert.False(state.Finished);
        Assert.Equal((int)SetupStep.RaceInfo, state.CurrentStep);
        Assert.Equal(new DateTime(2027, 4, 25), rt.EventDate);
        Assert.Equal("Test Organizasyonu", rt.Organization);
        Assert.NotNull(rt.MainFinish);                                   // Finish varsayılan olarak vardır
        Assert.DoesNotContain(rt.Engine.Points, p => p.Kind == PointKind.Start);   // Start isteğe bağlı

        var s = rt.GetSetupSummary();
        Assert.Equal(SetupStatus.Done, s.Of(SetupStep.RaceInfo).Status);
        Assert.Equal(SetupStatus.NotConfigured, s.Of(SetupStep.TagList).Status);
        Assert.True(s.Of(SetupStep.TagList).Critical);
        Assert.Equal(SetupStatus.NotConfigured, s.Of(SetupStep.Distances).Status);
        Assert.True(s.Of(SetupStep.StartList).Critical);                  // Revizyon 43-C: StartList zorunlu
        Assert.True(s.Of(SetupStep.Readers).Critical);                    // Revizyon 43-C: reader KAYDI zorunlu (bağlantı değil)
        Assert.True(s.Of(SetupStep.Awards).Critical);                     // Revizyon 43-C: açık seçim zorunlu
        Assert.False(s.CanComplete);
        var ex = Assert.Throws<InvalidOperationException>(() => rt.CompleteSetup());
        Assert.Contains("Tag List", ex.Message);
        Assert.True(rt.SetupPending);                                     // başarısız tamamlama durumu değiştirmez
    }

    [Fact]
    public async Task Yarim_kalan_kurulum_yeniden_acilinca_kaldigi_adimdan_devam_eder_veriler_yeniden_istenmez()
    {
        using var dir = new TempDir();
        string tagFile = dir.File("taglist.txt");
        File.WriteAllText(tagFile, "Num\tTag\n1\t" + Chip(1) + "\n2\t" + Chip(2) + "\n");
        await using (var rt = NewSetupRace(dir))
        {
            rt.AttachTagList(tagFile);
            rt.SaveSetupProgress(SetupStep.StartList, skip: SetupStep.StartList);
            rt.SaveSetupProgress(SetupStep.Readers);
            rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        }
        await using var again = EventRuntime.Open(dir.File(RaceFolder.DbFileName), new AppLog(dir.File("log")), Options());
        Assert.True(again.SetupPending);
        var state = again.GetSetupState()!;
        Assert.Equal((int)SetupStep.Readers, state.CurrentStep);
        Assert.Contains((int)SetupStep.StartList, state.Skipped);
        Assert.Equal(new DateTime(2027, 4, 25), again.EventDate);         // 1. adım bilgisi YBT.db'de
        Assert.Single(again.Db.GetTagListFiles());                         // Tag List yeniden yüklenmez
        Assert.Single(again.Engine.Races);
        var tag = again.GetSetupSummary().Of(SetupStep.TagList);
        Assert.Equal(SetupStatus.Missing, tag.Status);                     // yüklendi ama onaylanmadı → tamamlanmış sayılmaz
        Assert.Contains("onaylanmadı", tag.Detail);
        Assert.Equal(SetupStatus.NotConfigured, again.GetSetupSummary().Of(SetupStep.StartList).Status);   // Revizyon 43-C: StartList atlanamaz
    }

    [Fact]
    public async Task Kurulum_kaydi_olmayan_eski_yaris_icin_sihirbaz_kendiliginden_acilmaz_ozet_acilinca_da_acik_kalmaz()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "Eski Yarış", DataClass.Real, new AppLog(dir.File("log")), Options());
        rt.SaveRace(new Race(0, "21K", 1, 21097, 1, null, 0));
        AddAthletes(rt, "21K", 1, 3);
        Assert.Null(rt.GetSetupState());
        Assert.False(rt.SetupPending);
        // Kullanıcı özeti menüden açıp adımlar arasında gezinirse kayıt "tamamlanmış" olarak yazılır; sonraki açılışta sihirbaz açılmaz.
        rt.SaveSetupProgress(SetupStep.Summary);
        Assert.False(rt.SetupPending);
        Assert.True(rt.GetSetupState()!.Finished);
        // Var olan veriler yeniden istenmez: chip'li sporcular Tag List adımını tamamlanmış gösterir.
        Assert.Equal(SetupStatus.Done, rt.GetSetupSummary().Of(SetupStep.TagList).Status);
    }

    [Fact]
    public async Task Cevrimdisi_yaris_bagli_reader_olmadan_tamamlanir_resmi_start_verilmez()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        var race = rt.SaveRace(new Race(0, "5K", 1, 5000, 1, null, 0));
        AddAthletes(rt, "5K", 1, 10);
        // Revizyon 43-C: reader KAYDI zorunlu (parkur noktası reader'sız kalamaz), ödül için açık seçim zorunlu.
        Assert.Equal(SetupStatus.NotConfigured, rt.GetSetupSummary().Of(SetupStep.Readers).Status);
        Assert.False(rt.GetSetupSummary().CanComplete);
        Assert.Throws<InvalidOperationException>(() => rt.CompleteSetup());
        rt.SaveReader(new ReaderConfig(0, "Finish 1", "192.0.2.50", 10000, rt.MainFinish!.Id, false));
        rt.SaveAwardRules(new AwardRules(race.Id, 0, 0, 0, 0, 0, 0));   // "Ödül yok" açık seçimi
        var s = rt.GetSetupSummary();
        Assert.NotEqual(SetupStatus.Missing, s.Of(SetupStep.Readers).Status);
        Assert.NotEqual(SetupStatus.NotConfigured, s.Of(SetupStep.Readers).Status);
        Assert.True(s.Offline);                                            // bağlantı yok: çevrimdışı, hata değil
        Assert.True(s.CanComplete, string.Join("; ", s.Blocking.Select(b => b.Title + ": " + b.Detail)));
        rt.CompleteSetup();
        Assert.False(rt.SetupPending);
        Assert.True(rt.GetSetupState()!.Finished);
        Assert.All(rt.Engine.Races, r => Assert.Null(r.GunTime));        // resmi start verilmedi
        Assert.All(rt.Groups, g => Assert.Null(g.GunTime));
        Assert.Equal(0, rt.ConnectedCount);                                // reader'a bağlanılmadı
    }

    [Fact]
    public async Task Planlanan_start_resmi_start_olmaz_ve_mesafe_kaydindan_bagimsiz_korunur()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var planned = new DateTime(2027, 4, 25, 8, 30, 0);
        rt.SetPlannedStart(race.Id, planned);
        Assert.Equal(planned, rt.GetPlannedStart(race.Id));
        Assert.Null(rt.Engine.Races.Single().GunTime);
        // Mesafe Düzenle / Zamanlama ayarı mesafeyi yeniden yazar: planlanan start kaybolmaz (ayrı tablo).
        rt.SaveRace(rt.Engine.Races.Single() with { LapType = LapType.LapTime, StartWindowSeconds = 1200 });
        Assert.Equal(planned, rt.GetPlannedStart(race.Id));
        Assert.Null(rt.Engine.Races.Single().GunTime);
        rt.SetPlannedStart(race.Id, null);
        Assert.Null(rt.GetPlannedStart(race.Id));
    }

    [Fact]
    public async Task Cok_mesafe_cok_Finish_ve_ortak_fiziksel_nokta()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        var k10 = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var k21 = rt.SaveRace(new Race(0, "21K", 2, 21000, 1, null, 0));
        var main = rt.MainFinish!;
        // 10K: kendi TP'si ile ana Finish
        rt.SaveCourse(k10.Id, [new CourseEditItem(0, "Köprü", PointKind.Checkpoint, 5000), Item(main, 10000)]);
        var bridge = rt.Engine.Points.Single(p => p.Name == "Köprü");
        // 21K: ayrı Finish ölçüm noktası
        var finish2 = rt.SavePoint(new TimingPoint(0, "Finish B", PointKind.Finish, 99, 0));
        rt.SaveCourse(k21.Id, [Item(finish2, 21000)]);
        Assert.Equal(finish2.Id, rt.FinishOf(k21.Id)!.Id);
        Assert.Equal(main.Id, rt.FinishOf(k10.Id)!.Id);

        // Ortak fiziksel nokta: 10K'nın Köprü noktası 21K'da 7 km'de (aynı nokta, mesafeye özel km)
        Assert.Contains(rt.SharedPointCandidates(k21.Id), p => p.Id == bridge.Id);
        var course = rt.AddSharedPoint(k21.Id, bridge.Id, 7000);
        Assert.Equal([bridge.Id, finish2.Id], course.Points.Select(e => e.Point.Id).ToArray());
        Assert.Equal(7000, course.Points[0].DistanceM);
        Assert.Equal(5000, rt.GetCourse(k10.Id).Points[0].DistanceM);      // 10K'daki km değişmedi
        Assert.Equal(2, rt.Engine.Points.Count(p => p.Kind == PointKind.Finish));
        Assert.Throws<ArgumentException>(() => rt.AddSharedPoint(k21.Id, bridge.Id, 7000));   // zaten parkurda
        // Finish km'yi geçen ortak nokta reddedilir (mevcut Mesafe Düzenle kuralı)
        var k5 = rt.SaveRace(new Race(0, "5K", 3, 5000, 1, null, 0));
        rt.SaveCourse(k5.Id, [Item(main, 5000)]);
        Assert.Throws<ArgumentException>(() => rt.AddSharedPoint(k5.Id, bridge.Id, 6000));

        AddAthletes(rt, "10K", 1, 4);
        AddAthletes(rt, "21K", 101, 4);
        AddAthletes(rt, "5K", 201, 4);
        var s = rt.GetSetupSummary();
        Assert.Equal(SetupStatus.Done, s.Of(SetupStep.Distances).Status);
        Assert.Equal(3, s.Races);
        Assert.Equal(1, s.Checkpoints);
    }

    [Fact]
    public async Task Cok_bilgisayar_her_birinde_cok_reader_ad_degisince_reader_bilgisi_guncellenir()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        var race = rt.SaveRace(new Race(0, "Maraton", 1, 42195, 1, null, 0));
        var start = rt.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        rt.SaveCourse(race.Id, [Item(start, 0), new CourseEditItem(0, "21 KM", PointKind.Checkpoint, 21000), Item(rt.MainFinish!, 42195)]);
        var tp = rt.Engine.Points.Single(p => p.Name == "21 KM");

        var mainPc = rt.SaveComputer(new ComputerRecord(0, "ANA-PC", "SN-1", "192.168.1.10", (int)ComputerRole.Main, rt.MainFinish!.Id));
        var startPc = rt.SaveComputer(new ComputerRecord(0, "START-PC", "", "192.168.1.20", (int)ComputerRole.Field, start.Id));
        var tpPc = rt.SaveComputer(new ComputerRecord(0, "TP21-PC", "", "192.168.1.30", (int)ComputerRole.Field, tp.Id));
        // Ana makinede iki Finish reader'ı (ana Finish reader kaydında bilgisayar adı tutulmaz), Start'ta iki, TP'de bir reader
        rt.SaveReader(new ReaderConfig(0, "Finish A", "192.168.1.101", 10000, rt.MainFinish!.Id, true));
        rt.SaveReader(new ReaderConfig(0, "Finish B", "192.168.1.102", 10000, rt.MainFinish!.Id, true));
        rt.SaveReader(new ReaderConfig(0, "Start A", "192.168.1.111", 10000, start.Id, true, ComputerName: "START-PC", ComputerIp: "192.168.1.20"));
        rt.SaveReader(new ReaderConfig(0, "Start B", "192.168.1.112", 10000, start.Id, true, ComputerName: "start-pc", ComputerIp: "192.168.1.20"));
        rt.SaveReader(new ReaderConfig(0, "TP A", "192.168.1.121", 10000, tp.Id, true, ComputerName: "TP21-PC", ComputerIp: "192.168.1.30"));

        var computers = rt.GetComputers();
        Assert.Equal(3, computers.Count);
        Assert.Equal(2, computers.Single(c => c.Name == "ANA-PC").Readers.Count);
        Assert.Equal(2, computers.Single(c => c.Name == "START-PC").Readers.Count);   // büyük / küçük harf duyarsız
        Assert.Single(computers.Single(c => c.Name == "TP21-PC").Readers);
        Assert.Empty(rt.ReadersWithoutComputer());
        Assert.Equal(SetupStatus.Done, rt.GetSetupSummary().Of(SetupStep.Readers).Status);

        // Ad / IP değişince bağlı reader kayıtları güncellenir; reader adresi, noktası değişmez.
        rt.SaveComputer(new ComputerRecord(startPc.Id, "START-1", "", "192.168.1.21", (int)ComputerRole.Field, start.Id));
        var startReaders = rt.Readers.Where(r => r.Config.PointId == start.Id).ToList();
        Assert.All(startReaders, r => Assert.Equal("START-1", r.Config.ComputerName));
        Assert.All(startReaders, r => Assert.Equal("192.168.1.21", r.Config.ComputerIp));
        Assert.Contains(startReaders, r => r.Config.Host == "192.168.1.111");

        Assert.Throws<ArgumentException>(() => rt.SaveComputer(new ComputerRecord(0, "start-1", "", "", 1, 0)));        // ad benzersiz
        Assert.Throws<ArgumentException>(() => rt.SaveComputer(new ComputerRecord(0, "X", "", "999.1.1.1.1", 1, 0)));    // geçersiz IP
        Assert.Throws<InvalidOperationException>(() => rt.DeleteComputer(tpPc.Id));                                     // reader'ı var
        var spare = rt.SaveComputer(new ComputerRecord(0, "YEDEK-PC", "", "", 1, 0));
        rt.DeleteComputer(spare.Id);
        Assert.DoesNotContain(rt.GetComputers(), c => c.Name == "YEDEK-PC");
        Assert.Equal(5, rt.Readers.Count);                                  // hiçbir reader silinmedi
        _ = mainPc;
    }

    [Fact]
    public async Task Reader_kayitlarindan_gelen_bilgisayar_listelenir_ve_kaydedilince_ayni_bilgisayar_kalir()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        var start = rt.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        rt.SaveReader(new ReaderConfig(0, "S1", "10.0.0.5", 10000, start.Id, true, ComputerName: "SAHA-1", ComputerIp: "10.0.0.50"));
        var c = Assert.Single(rt.GetComputers());
        Assert.False(c.Stored);
        rt.SaveComputer(new ComputerRecord(0, "SAHA-A", "", "10.0.0.51", (int)ComputerRole.Field, start.Id), previousName: c.Name);
        var stored = Assert.Single(rt.GetComputers());
        Assert.True(stored.Stored);
        Assert.Equal("SAHA-A", Assert.Single(stored.Readers).Config.ComputerName);
    }

    [Fact]
    public async Task Reader_atanmis_nokta_parkurdan_cikarken_uyari_verilir_ortak_noktada_verilmez()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        var k10 = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var k21 = rt.SaveRace(new Race(0, "21K", 2, 21000, 1, null, 0));
        var main = rt.MainFinish!;
        rt.SaveCourse(k10.Id, [new CourseEditItem(0, "TP5", PointKind.Checkpoint, 5000), Item(main, 10000)]);
        rt.SaveCourse(k21.Id, [Item(main, 21000)]);
        var tp5 = rt.Engine.Points.Single(p => p.Name == "TP5");
        rt.SaveReader(new ReaderConfig(0, "TP5 Reader", "10.0.0.9", 10000, tp5.Id, true));

        var orphan = rt.ReadersLeftWithoutCourse(k10.Id, [Item(main, 10000)]);
        var (point, readers) = Assert.Single(orphan);
        Assert.Equal(tp5.Id, point.Id);
        Assert.Equal("TP5 Reader", Assert.Single(readers).Config.Name);
        Assert.Empty(rt.ReadersLeftWithoutCourse(k10.Id, [Item(tp5, 5000), Item(main, 10000)]));   // nokta kalıyorsa uyarı yok

        rt.AddSharedPoint(k21.Id, tp5.Id, 5000);                                  // nokta 21K'da da kullanılıyor
        Assert.Empty(rt.ReadersLeftWithoutCourse(k10.Id, [Item(main, 10000)]));
        // Parkurdan çıkarma noktayı / reader'ı silmez
        rt.SaveCourse(k10.Id, [Item(main, 10000)]);
        Assert.Contains(rt.Engine.Points, p => p.Id == tp5.Id);
        Assert.Single(rt.Readers, r => r.Config.PointId == tp5.Id);
    }

    [Fact]
    public async Task Odul_kurallari_ve_siralama_dayanagi_kaydedilir_tanimsiz_mesafe_uyari_olur()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        var k10 = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var k21 = rt.SaveRace(new Race(0, "21K", 2, 21000, 1, null, 0));
        Assert.Equal(SetupStatus.Missing, rt.GetSetupSummary().Of(SetupStep.Awards).Status);   // Revizyon 43-C: seçim yapılmadı → zorunlu eksik
        rt.SaveAwardRules(new AwardRules(k10.Id, 3, 3, 3, 3, 0, 1));
        rt.SetAwardBasis(k10.Id, onMat: true);
        Assert.True(rt.AwardOnMat(k10.Id));
        Assert.False(rt.AwardOnMat(k21.Id));
        var item = rt.GetSetupSummary().Of(SetupStep.Awards);
        Assert.Equal(SetupStatus.Missing, item.Status);
        Assert.Contains("21K", item.Detail);
        Assert.True(item.Critical);
        rt.SaveAwardRules(new AwardRules(k21.Id, 5, 0, 0, 0, 0, 0));
        Assert.Equal(SetupStatus.Done, rt.GetSetupSummary().Of(SetupStep.Awards).Status);
        // Ödül kuralı kaydı Toplu Derece'nin kullandığı kayıtla aynıdır (ikinci yapılandırma yok)
        Assert.Equal(3, rt.GetAwardRules(k10.Id)!.Overall);
    }

    [Fact]
    public async Task Zamanlama_sorunlari_zorunlu_eksik_olarak_gosterilir()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        var race = rt.SaveRace(new Race(0, "Tur", 1, 4000, 4, null, 300));
        // Ortak halı + Min Lap 0 mevcut kuralla kaydedilemez; doğrudan veritabanına yazılmış eski kayıt gibi denetlenir.
        rt.Db.SaveRace(race with { Layout = StartFinishLayout.Shared, MinLapSeconds = 0 });
        rt.Rebuild();
        var t = rt.GetSetupSummary().Of(SetupStep.Timing);
        Assert.Equal(SetupStatus.Missing, t.Status);
        Assert.True(t.Critical);
        Assert.Contains("Min Lap", t.Detail);
    }

    [Fact]
    public async Task Bozuk_kurulum_kaydi_sihirbazi_ilk_adimdan_acar_veri_degismez()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        rt.Db.SetSetting(EventRuntime.SetupStateKey, "{bozuk");
        var state = rt.GetSetupState()!;
        Assert.Equal(0, state.CurrentStep);
        Assert.False(state.Finished);
        Assert.True(rt.SetupPending);
    }

    [Fact]
    public async Task Baglanti_testi_bilgisayar_ve_reader_ayri_dogrulanmamis_baglanti_online_gosterilmez()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int open = ((IPEndPoint)listener.LocalEndpoint).Port;
        int closed;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            closed = ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        try
        {
            var finish = rt.MainFinish!;
            rt.SaveComputer(new ComputerRecord(0, Environment.MachineName, "", "", (int)ComputerRole.Main, finish.Id));
            rt.SaveComputer(new ComputerRecord(0, "IPSIZ-PC", "", "", (int)ComputerRole.Field, 0));
            rt.SaveReader(new ReaderConfig(0, "Açık", "127.0.0.1", open, finish.Id, true));
            rt.SaveReader(new ReaderConfig(0, "Kapalı", "127.0.0.1", closed, finish.Id, true));
            var results = await rt.TestSetupConnectionsAsync(TimeSpan.FromSeconds(2));
            Assert.True(results.Single(r => r.Name == Environment.MachineName).Verified);          // bu bilgisayar
            Assert.False(results.Single(r => r.Name == "IPSIZ-PC").Verified);                     // IP yok → doğrulanmadı
            Assert.True(results.Single(r => r.Name == "Açık").Verified);
            Assert.False(results.Single(r => r.Name == "Kapalı").Verified);
            Assert.All(rt.Readers, r => Assert.Equal(Timing.Reader.ConnectionState.Disconnected, r.State));   // test bağlantı durumunu değiştirmez
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Simulasyon_yarisinda_ag_testi_yapilmaz()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "Sim", DataClass.Sim, new AppLog(dir.File("log")), Options(), SampleData.Generate(20));
        var results = await rt.TestSetupConnectionsAsync(TimeSpan.FromSeconds(1));
        Assert.NotEmpty(results);
        Assert.All(results, r => Assert.False(r.Verified));
        Assert.All(results, r => Assert.Contains("Simülasyon", r.Message, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Bos_yaris_klasoru_tanimi_yalnizca_bos_ya_da_standart_alt_klasorlu_klasor()
    {
        using var dir = new TempDir();
        string root = dir.Path;
        string Make(string name)
        {
            string f = Path.Combine(root, name);
            Directory.CreateDirectory(f);
            return f;
        }
        string empty = Make("Bos Yaris");
        string withSubs = Make("Alt Klasorlu");
        RaceFolder.EnsureStructure(withSubs);
        File.WriteAllText(Path.Combine(withSubs, RaceFolder.ReaderDataDir, "ham.txt"), "x");   // alt klasör içeriği engel değil
        string withFile = Make("Dosyali");
        File.WriteAllText(Path.Combine(withFile, "not.txt"), "x");
        string ybt = Make("YBT Yarisi");
        File.WriteAllBytes(Path.Combine(ybt, RaceFolder.DbFileName), [0]);
        string legacy = Make("Eski Program");
        File.WriteAllText(Path.Combine(legacy, RaceFolder.EventDataFile), "x");
        string other = Make("Fotograflar");
        Directory.CreateDirectory(Path.Combine(other, "Tatil"));
        Directory.CreateDirectory(Path.Combine(empty, "Derin", "Bos"));   // derindeki klasör listelenmez; "Bos Yaris" artık standart dışı alt klasörlü

        Assert.False(RaceFolder.IsUnconfiguredFolder(empty));
        Assert.True(RaceFolder.IsUnconfiguredFolder(withSubs));
        Assert.False(RaceFolder.IsUnconfiguredFolder(withFile));
        Assert.False(RaceFolder.IsUnconfiguredFolder(ybt));
        Assert.False(RaceFolder.IsUnconfiguredFolder(legacy));
        Assert.False(RaceFolder.IsUnconfiguredFolder(other));
        string truly = Make("Tamamen Bos");
        Assert.True(RaceFolder.IsUnconfiguredFolder(truly));
        Assert.Equal(new[] { truly, withSubs }.Order(StringComparer.OrdinalIgnoreCase), RaceFolder.FindUnconfiguredFolders(root));
    }

    [Fact]
    public async Task Bos_klasorde_yerinde_yaris_olusturulur_ve_kurulum_baslar()
    {
        using var dir = new TempDir();
        string folder = Path.Combine(dir.Path, "Bahar Kosusu");
        Directory.CreateDirectory(Path.Combine(folder, RaceFolder.ReaderDataDir));
        Assert.True(RaceFolder.IsUnconfiguredFolder(folder));
        await using (var rt = EventRuntime.CreateNew(Path.Combine(folder, RaceFolder.DbFileName), "Bahar Kosusu", DataClass.Real, new AppLog(dir.File("log")), Options()))
        {
            rt.BeginSetup();
            Assert.True(rt.SetupPending);
            Assert.Null(rt.EventDate);                                   // tarih uydurulmaz; 1. adımda istenir
            Assert.Equal(SetupStatus.Missing, rt.GetSetupSummary().Of(SetupStep.RaceInfo).Status);   // Revizyon 43-C: tarih zorunlu
        }
        Assert.False(RaceFolder.IsUnconfiguredFolder(folder));          // artık YBT yarış klasörü
        Assert.True(RaceFolder.IsRaceFolder(folder));
        Assert.True(Directory.Exists(Path.Combine(folder, RaceFolder.ReaderDataDir)));
    }

    [Fact]
    public async Task Yaris_bilgileri_dogrulanir_ad_degisince_klasor_tasinmaz()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        string db = rt.Db.Path;
        Assert.Throws<ArgumentException>(() => rt.SaveRaceInfo("  ", DateTime.Today, ""));
        Assert.Throws<ArgumentException>(() => rt.SaveRaceInfo("X", new DateTime(1990, 1, 1), ""));
        rt.SaveRaceInfo("Yeni Ad", new DateTime(2027, 5, 1), "");
        Assert.Equal("Yeni Ad", rt.Name);
        Assert.Equal(db, rt.Db.Path);
        Assert.Equal("", rt.Organization);
    }

    [Fact]
    public async Task Kurulum_tamamlaninca_tekrar_tamamlama_ve_gezinme_durumu_bozmaz()
    {
        using var dir = new TempDir();
        await using var rt = NewSetupRace(dir);
        var race = rt.SaveRace(new Race(0, "5K", 1, 5000, 1, null, 0));
        AddAthletes(rt, "5K", 1, 3);
        rt.SaveReader(new ReaderConfig(0, "Finish 1", "192.0.2.50", 10000, rt.MainFinish!.Id, false));
        rt.SaveAwardRules(new AwardRules(race.Id, 0, 0, 0, 0, 0, 0));
        rt.CompleteSetup();
        rt.SaveSetupProgress(SetupStep.Distances);   // özet sonradan açılıp gezinildi
        Assert.True(rt.GetSetupState()!.Finished);
        Assert.False(rt.SetupPending);
        rt.CompleteSetup();
        Assert.NotNull(rt.GetSetupState()!.FinishedUtc);
    }
}
