using System.Net;
using System.Net.Sockets;
using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 44: kurulumda Mesafe → Nokta → Bilgisayar → Reader ataması. SENTETİK yarışlar; mesafe, nokta, bilgisayar adları ve IP'ler yalnızca test
/// kurgusudur (192.0.2.x belgeleme adresleri). Reader sayısı sabit değildir (3 ve 5 reader'lı noktalar denenir).
/// </summary>
public class Revizyon44CihazAtamaTests
{
    private static RuntimeOptions Options() => new() { FolderServices = false };

    private static EventRuntime NewRace(TempDir dir, string name = "R44 Test")
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), name, DataClass.Real, new AppLog(dir.File("log")), Options());
        rt.SaveRaceInfo(name, new DateTime(2027, 4, 25), "Test");
        rt.BeginSetup();
        return rt;
    }

    private static void AddAthletes(EventRuntime rt, string race, int from, int count)
    {
        var list = new List<ImportedAthlete>();
        for (int i = from; i < from + count; i++) list.Add(new ImportedAthlete(i.ToString(), "0581" + i.ToString("D8"), "A" + i, "S", race, "TUR", "", "E", "30-34"));
        rt.ImportAthletes(list);
    }

    private static TimingPoint AddTp(EventRuntime rt, int raceId, string name, double metres)
    {
        var items = rt.GetCourse(raceId).Points.Select(e => new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM)).ToList();
        items.Insert(items.Count - 1, new CourseEditItem(0, name, PointKind.Checkpoint, metres));
        rt.SaveCourse(raceId, items);
        return rt.GetCourse(raceId).Points.Single(e => e.Point.Name == name).Point;
    }

    private static PointDevices PointOf(EventRuntime rt, int raceId, int pointId) =>
        rt.GetDeviceTree().Races.Single(r => r.Race.Id == raceId).Points.Single(p => p.Point.Id == pointId);

    [Fact]
    public async Task Agac_yalnizca_aktif_yarisin_parkurlarindan_gelir_onceki_yarisin_cihazi_gelmez()
    {
        using var dirA = new TempDir();
        await using (var a = NewRace(dirA, "A"))
        {
            var race = a.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
            var tp = AddTp(a, race.Id, "KM5", 5000);
            var pc = a.AddComputerAtPoint("A-PC", "192.0.2.10", ComputerRole.Field, tp.Id);
            a.AddReaderAt(pc.Id, tp.Id, "KM5 R01", "192.0.2.100", 10000);
        }
        using var dirB = new TempDir();
        await using var b = NewRace(dirB, "B");
        var k5 = b.SaveRace(new Race(0, "5K", 1, 5000, 1, null, 0));
        var tree = b.GetDeviceTree();
        var only = Assert.Single(tree.Races);
        Assert.Equal("5K", only.Race.Name);
        var finish = Assert.Single(only.Points);
        Assert.Equal(PointKind.Finish, finish.Point.Kind);
        Assert.Empty(finish.Computers);
        Assert.Empty(b.Readers);
        Assert.Empty(b.GetComputers());
        Assert.Contains("bilgisayar ve reader seçilmedi", finish.Problems);
        // Parkura TP eklenince ağaç kendiliğinden güncellenir (ayrı nokta tanımı yok).
        var tp5 = AddTp(b, k5.Id, "TP 2500", 2500);
        Assert.Contains(b.GetDeviceTree().Races[0].Points, p => p.Point.Id == tp5.Id && p.Metres == 2500);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public async Task Bir_bilgisayara_istenen_sayida_reader_eklenir_nokta_ve_bilgisayar_kutucuktan_gelir(int count)
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = rt.SaveRace(new Race(0, "21K", 1, 21097.5, 1, null, 0));
        var start = rt.SaveCourse(race.Id, [new(0, "Start", PointKind.Start, 0), new(rt.MainFinish!.Id, rt.MainFinish.Name, PointKind.Finish, 21097.5)])
            .Points[0].Point;
        var pc = rt.AddComputerAtPoint("START-PC", "192.0.2.20", ComputerRole.Field, start.Id);
        for (int i = 0; i < count; i++) rt.AddReaderAt(pc.Id, start.Id, rt.SuggestReaderName(start.Id), "192.0.2.101", 10000 + i);
        var p = PointOf(rt, race.Id, start.Id);
        var computer = Assert.Single(p.Computers);
        Assert.Equal("START-PC", computer.Computer.Name);
        Assert.Equal(count, computer.Readers.Count);
        Assert.All(computer.Readers, r => Assert.Equal(start.Id, r.Config.PointId));
        Assert.All(computer.Readers, r => Assert.Equal("START-PC", r.Config.ComputerName));
        Assert.Equal(count, computer.Readers.Select(r => r.Config.Name).Distinct().Count());
        Assert.Empty(p.Problems);
        // Reader Yönetimi aynı kayıtları gösterir (ikinci cihaz sistemi yok).
        var groups = rt.GetReaderGroups();
        Assert.Equal(count, groups.Where(g => g.Point?.Id == start.Id).Sum(g => g.Members.Count));
    }

    [Fact]
    public async Task Ayni_bilgisayarda_ayni_ip_port_reddedilir_farkli_bilgisayarda_ayni_yerel_ip_kabul_edilir()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var tpA = AddTp(rt, race.Id, "KM3", 3000);
        var tpB = AddTp(rt, race.Id, "KM7", 7000);
        var pcA = rt.AddComputerAtPoint("SAHA-A", "192.0.2.21", ComputerRole.Field, tpA.Id);
        var pcB = rt.AddComputerAtPoint("SAHA-B", "192.0.2.22", ComputerRole.Field, tpB.Id);
        rt.AddReaderAt(pcA.Id, tpA.Id, "KM3 R01", "192.168.1.100", 10000);
        var ex = Assert.Throws<ArgumentException>(() => rt.AddReaderAt(pcA.Id, tpA.Id, "KM3 R02", "192.168.1.100", 10000));
        Assert.Contains("zaten var", ex.Message);
        rt.AddReaderAt(pcB.Id, tpB.Id, "KM7 R01", "192.168.1.100", 10000);   // farklı saha bilgisayarında aynı yerel IP
        Assert.Equal(2, rt.Readers.Count);
        Assert.All(rt.GetDeviceTree().AllProblems(), p => Assert.DoesNotContain("aynı IP:port", p));
    }

    [Fact]
    public async Task Ayni_adrese_bu_bilgisayardan_ikinci_baglanti_acilmaz()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var tpA = AddTp(rt, race.Id, "KM3", 3000);
        var tpB = AddTp(rt, race.Id, "KM7", 7000);
        var pcA = rt.AddComputerAtPoint("SAHA-A", "", ComputerRole.Field, tpA.Id);
        var pcB = rt.AddComputerAtPoint("SAHA-B", "", ComputerRole.Field, tpB.Id);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        try
        {
            var r1 = rt.AddReaderAt(pcA.Id, tpA.Id, "A1", "127.0.0.1", port);
            var r2 = rt.AddReaderAt(pcB.Id, tpB.Id, "B1", "127.0.0.1", port);
            rt.Connect(r1.Config.Id);
            rt.Connect(r2.Config.Id);
            Assert.DoesNotContain(r1.Events, e => e.Message.Contains("ikinci bağlantı"));
            Assert.Equal(ConnectionState.Disconnected, r2.State);   // mükerrer bağlantı açılmadı
            Assert.Contains(r2.Events, e => e.Message.Contains("ikinci bağlantı"));
        }
        finally
        {
            await rt.DisconnectAllAsync();
            listener.Stop();
        }
    }

    [Fact]
    public async Task Ortak_cihaz_baska_mesafede_yeni_kayit_acmadan_kullanilir_metreler_bagimsiz_kalir()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var k10 = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var k21 = rt.SaveRace(new Race(0, "21K", 2, 21097.5, 1, null, 0));
        var tp10 = AddTp(rt, k10.Id, "KM5", 5000);
        var tp21 = AddTp(rt, k21.Id, "KM5 21K", 5200);
        var pc = rt.AddComputerAtPoint("KM5-PC", "192.0.2.30", ComputerRole.Field, tp10.Id);
        for (int i = 0; i < 3; i++) rt.AddReaderAt(pc.Id, tp10.Id, $"KM5 R0{i + 1}", "192.0.2.110", 10000 + i);
        int readers = rt.Readers.Count, computers = rt.GetComputers().Count;

        var candidates = rt.SharedDeviceCandidates(k21.Id, tp21.Id);
        var c = Assert.Single(candidates);
        Assert.Equal(tp10.Id, c.SourcePointId);
        Assert.Contains("KM5-PC", c.Text);
        rt.UseSharedDevices(k21.Id, tp21.Id, tp10.Id);

        Assert.Equal(readers, rt.Readers.Count);                     // yeni reader kaydı yok
        Assert.Equal(computers, rt.GetComputers().Count);            // yeni bilgisayar kaydı yok
        Assert.Contains(rt.GetCourse(k21.Id).Points, e => e.Point.Id == tp10.Id && e.DistanceM == 5200);   // 21K kendi metresi
        Assert.Contains(rt.GetCourse(k10.Id).Points, e => e.Point.Id == tp10.Id && e.DistanceM == 5000);   // 10K değişmedi
        var p21 = PointOf(rt, k21.Id, tp10.Id);
        Assert.Equal(["10K"], p21.OtherRaces);
        Assert.Equal(3, p21.Computers.Single().Readers.Count);
        Assert.Empty(rt.SharedDeviceCandidates(k21.Id, tp10.Id));

        // Ortak noktayı tek mesafenin parkurundan çıkarmak cihazları silmez ve uyarı gerektirmez (öteki mesafede kullanılıyor).
        var items = rt.GetCourse(k21.Id).Points.Where(e => e.Point.Id != tp10.Id).Select(e => new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM)).ToList();
        Assert.Empty(rt.ReadersLeftWithoutCourse(k21.Id, items));
        rt.SaveCourse(k21.Id, items);
        Assert.Equal(readers, rt.Readers.Count);
        Assert.Equal(3, PointOf(rt, k10.Id, tp10.Id).Computers.Single().Readers.Count);
    }

    [Fact]
    public async Task Farkli_finish_noktalarina_bagimsiz_cihaz_ortak_finishte_mevcut_cihaz_secilir()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var k5 = rt.SaveRace(new Race(0, "5K", 1, 5000, 1, null, 0));
        var k10 = rt.SaveRace(new Race(0, "10K", 2, 10000, 1, null, 0));
        var k21 = rt.SaveRace(new Race(0, "21K", 3, 21000, 1, null, 0));
        var main = rt.MainFinish!;
        var finishB = rt.SavePoint(new TimingPoint(0, "Finish B", PointKind.Finish, 99, 0));
        var finishC = rt.SavePoint(new TimingPoint(0, "Finish C", PointKind.Finish, 100, 0));
        rt.SetRaceFinish(k10.Id, finishB.Id);
        rt.SetRaceFinish(k21.Id, finishC.Id);

        var mainPc = rt.AddComputerAtPoint("ANA-PC", "192.0.2.1", ComputerRole.Main, main.Id);
        rt.AddReaderAt(mainPc.Id, main.Id, "Finish R01", "192.0.2.120", 10000);
        rt.AddReaderAt(mainPc.Id, main.Id, "Finish R02", "192.0.2.121", 10000);
        var pcB = rt.AddComputerAtPoint("FINISHB-PC", "192.0.2.2", ComputerRole.Field, finishB.Id);
        rt.AddReaderAt(pcB.Id, finishB.Id, "Finish B R01", "192.0.2.120", 10000);   // aynı yerel IP, farklı bilgisayar

        // Ana Finish reader'ları önceki kurala göre ana makinenin (bilgisayar adı boş).
        Assert.All(rt.Readers.Where(r => r.Config.PointId == main.Id), r => Assert.Equal("", r.Config.ComputerName));
        var p5 = PointOf(rt, k5.Id, main.Id);
        Assert.Equal("ANA-PC", p5.Computers.Single().Computer.Name);
        Assert.Equal(2, p5.Computers.Single().Readers.Count);
        var p10 = PointOf(rt, k10.Id, finishB.Id);
        Assert.Equal("FINISHB-PC", p10.Computers.Single().Computer.Name);
        Assert.Single(p10.Computers.Single().Readers);
        Assert.Empty(p5.OtherRaces);

        // 21K'nın Finish C'si boş: mevcut Finish cihazları seçilebilir (ana Finish ve Finish B).
        var candidates = rt.SharedDeviceCandidates(k21.Id, finishC.Id);
        Assert.Equal([main.Id, finishB.Id], candidates.Select(c => c.SourcePointId).OrderBy(x => x).ToArray());
        rt.UseSharedDevices(k21.Id, finishC.Id, main.Id);
        Assert.Equal(main.Id, rt.FinishOf(k21.Id)!.Id);
        Assert.Equal(21000, rt.GetCourse(k21.Id).Points[^1].DistanceM);
        Assert.Equal(["21K"], PointOf(rt, k5.Id, main.Id).OtherRaces);
        Assert.Equal(3, rt.Readers.Count);
    }

    [Fact]
    public async Task Eksik_bilgisayar_ve_reader_kurulumu_engeller_cevrimdisi_baglanti_gerekmez()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        AddAthletes(rt, "10K", 1, 5);
        rt.SaveAwardRules(new AwardRules(race.Id, 0, 0, 0, 0, 0, 0));
        var tp = AddTp(rt, race.Id, "KM5", 5000);
        var main = rt.MainFinish!;
        SetupStatus Readers() => rt.GetSetupSummary().Of(SetupStep.Readers).Status;

        Assert.Equal(SetupStatus.NotConfigured, Readers());
        var mainPc = rt.AddComputerAtPoint("ANA-PC", "", ComputerRole.Main, main.Id);
        Assert.Contains("reader seçilmedi", PointOf(rt, race.Id, main.Id).Problems);
        rt.AddReaderAt(mainPc.Id, main.Id, "Finish R01", "192.0.2.120", 10000);
        // TP'ye bilgisayarı olmayan reader (eski yol) → zorunlu eksik.
        var orphan = rt.SaveReader(new ReaderConfig(0, "KM5 eski", "192.0.2.130", 10000, tp.Id, false));
        Assert.Contains(PointOf(rt, race.Id, tp.Id).Problems, p => p.Contains("bilgisayarı belirtilmemiş"));
        Assert.Equal(SetupStatus.Missing, Readers());
        rt.DeleteReader(orphan.Config.Id);
        // Bilgisayar var, reader yok → zorunlu eksik.
        var pc = rt.AddComputerAtPoint("KM5-PC", "AnyDesk 123 456 789", ComputerRole.Field, tp.Id);
        Assert.Equal("AnyDesk 123 456 789", EventRuntime.ComputerAddress(pc));
        Assert.Equal(SetupStatus.Missing, Readers());
        rt.AddReaderAt(pc.Id, tp.Id, "KM5 R01", "192.0.2.131", 10000);
        var s = rt.GetSetupSummary();
        Assert.Equal(SetupStatus.Done, s.Of(SetupStep.Readers).Status);
        Assert.True(s.Offline);                       // hiçbir reader bağlı değil: hata değil
        Assert.True(s.CanComplete, string.Join("; ", s.Blocking.Select(b => b.Detail)));
        Assert.Equal(0, rt.ConnectedCount);
    }

    [Fact]
    public async Task Bilgisayar_noktadan_kaldirilir_readerliysa_kaldirilmaz_kayit_silinmez()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var tp3 = AddTp(rt, race.Id, "KM3", 3000);
        var tp7 = AddTp(rt, race.Id, "KM7", 7000);
        var pc = rt.AddComputerAtPoint("SAHA-PC", "192.0.2.40", ComputerRole.Field, tp3.Id);
        rt.AssignComputerToPoint(pc.Id, tp7.Id);                 // aynı bilgisayar iki noktada (yeni kayıt yok)
        Assert.Single(rt.GetComputers());
        Assert.True(PointOf(rt, race.Id, tp7.Id).Computers.Single().Linked);
        var r = rt.AddReaderAt(pc.Id, tp7.Id, "KM7 R01", "192.0.2.140", 10000);
        Assert.Throws<InvalidOperationException>(() => rt.RemoveComputerFromPoint(pc.Id, tp7.Id));
        rt.DeleteReader(r.Config.Id);
        rt.RemoveComputerFromPoint(pc.Id, tp7.Id);
        Assert.Empty(PointOf(rt, race.Id, tp7.Id).Computers);
        Assert.Single(PointOf(rt, race.Id, tp3.Id).Computers);
        Assert.Single(rt.GetComputers());                       // kayıt silinmedi
        // Yeniden açılışta atamalar korunur.
        rt.AssignComputerToPoint(pc.Id, tp7.Id);
        string path = rt.Db.Path;
        await rt.DisposeAsync();
        await using var again = EventRuntime.Open(path, new AppLog(dir.File("log2")), Options());
        Assert.Single(PointOf(again, race.Id, tp7.Id).Computers);
        Assert.Single(PointOf(again, race.Id, tp3.Id).Computers);
    }

    [Theory]
    [InlineData("192.168.1.20", "192.168.1.20", "")]
    [InlineData("", "", "")]
    [InlineData("AnyDesk 123", "", "AnyDesk 123")]
    [InlineData("SAHA-PC-02", "", "SAHA-PC-02")]
    public void Bilgisayar_adresi_ip_ya_da_baglanti_kimligi(string input, string ip, string id)
    {
        Assert.Equal((ip, id), EventRuntime.SplitComputerAddress(input));
    }

    [Theory]
    [InlineData("192.168.1")]
    [InlineData("300.1.1.1")]
    public void Gecersiz_ip_reddedilir(string input)
    {
        Assert.Throws<ArgumentException>(() => EventRuntime.SplitComputerAddress(input));
    }

    [Fact]
    public async Task Ikinci_ana_makine_eklenemez()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        rt.SaveRace(new Race(0, "5K", 1, 5000, 1, null, 0));
        rt.AddComputerAtPoint("ANA-PC", "", ComputerRole.Main, rt.MainFinish!.Id);
        Assert.Throws<ArgumentException>(() => rt.AddComputerAtPoint("ANA-2", "", ComputerRole.Main, rt.MainFinish!.Id));
    }
}
