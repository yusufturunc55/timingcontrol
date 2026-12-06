using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 45: yarışlardan bağımsız cihaz envanteri ve kurulumda kutucuklu bilgisayar / reader seçimi. SENTETİK yarışlar; IP'ler belgeleme
/// adresleri (192.0.2.x) ya da boş (envanterde tanımlanmamış).
/// </summary>
public class Revizyon45CihazEnvanteriTests
{
    private static RuntimeOptions Options() => new() { FolderServices = false };

    private static EventRuntime NewRace(TempDir dir, string name = "R45 Test")
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), name, DataClass.Real, new AppLog(dir.File("log")), Options());
        rt.SaveRaceInfo(name, new DateTime(2027, 4, 25), "Test");
        rt.BeginSetup();
        return rt;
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

    private static InventoryReader[] R(DeviceInventory inv, params int[] n) => [.. n.Select(i => inv.Reader(DeviceInventory.ReaderKey(i))!)];

    private static InventoryComputer Pc(DeviceInventory inv, int n) => inv.Computer(DeviceInventory.ComputerKey(n))!;

    // ===================================================================== envanter dosyası

    [Fact]
    public void Envanter_ilk_acilista_20_bilgisayar_20_reader_adresler_bos()
    {
        using var dir = new TempDir();
        string path = dir.File(DeviceInventory.FileName);
        var inv = DeviceInventory.Load(path, out string? note);
        Assert.True(File.Exists(path));
        Assert.NotNull(note);
        Assert.Equal(20, inv.Computers.Count);
        Assert.Equal(20, inv.Readers.Count);
        Assert.Equal("PC 01", inv.Computers[0].Name);
        Assert.Equal("PC 20", inv.Computers[^1].Name);
        Assert.Equal("Reader 01", inv.Readers[0].Name);
        Assert.All(inv.Computers, c => Assert.Equal("", c.Address));
        Assert.All(inv.Readers, r => { Assert.Equal("", r.Ip); Assert.Equal(0, r.Port); Assert.Equal(DeviceLink.ViaComputer, r.Link); });
    }

    [Fact]
    public void Envanter_dosyadaki_adresleri_ve_ek_cihazlari_korur_kapasite_artirilir()
    {
        using var dir = new TempDir();
        string path = dir.File(DeviceInventory.FileName);
        var inv = DeviceInventory.CreateDefault();
        inv.Readers[2] = inv.Readers[2] with { Ip = "192.0.2.103", Port = 10000 };
        inv.EnsureCapacity(25, 30);
        inv.Save(path);
        var again = DeviceInventory.Load(path, out _);
        Assert.Equal(25, again.Computers.Count);
        Assert.Equal(30, again.Readers.Count);
        Assert.Equal("PC 25", again.Computers[^1].Name);
        Assert.Equal("192.0.2.103", again.Reader("RD03")!.Ip);
        Assert.Equal(10000, again.Reader("RD03")!.Port);
    }

    [Fact]
    public void Bozuk_ya_da_tekrarli_envanter_dosyasinin_uzerine_yazilmaz()
    {
        using var dir = new TempDir();
        string path = dir.File(DeviceInventory.FileName);
        File.WriteAllText(path, "{ bozuk");
        var inv = DeviceInventory.Load(path, out string? note);
        Assert.True(inv.LoadFailed);
        Assert.Contains("okunamadı", note);
        Assert.Equal("{ bozuk", File.ReadAllText(path));
        Assert.Throws<InvalidOperationException>(() => inv.Save(path));
        Assert.Equal(20, inv.Readers.Count);

        File.WriteAllText(path, """{"Computers":[{"Key":"PC01","Name":"A"},{"Key":"pc01","Name":"B"}],"Readers":[]}""");
        var dup = DeviceInventory.Load(path, out note);
        Assert.True(dup.LoadFailed);
        Assert.Contains("tekrar eden bilgisayar kimliği", note);
    }

    // ===================================================================== yarışa atama

    [Fact]
    public async Task Tek_bilgisayar_tek_reader_noktaya_atanir_adres_uydurulmaz()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var inv = DeviceInventory.CreateDefault();
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var cp2 = AddTp(rt, race.Id, "CP2", 5000);
        var result = rt.AssignInventoryDevices(cp2.Id, Pc(inv, 4), R(inv, 3));
        Assert.Equal("PC 04", result.ComputerName);
        Assert.Equal(["Reader 03"], result.Added);
        var reader = Assert.Single(rt.Readers);
        Assert.Equal(cp2.Id, reader.Config.PointId);
        Assert.Equal("PC 04", reader.Config.ComputerName);
        Assert.Equal("RD03", EventRuntime.InventoryKeyOf(reader.Config));
        Assert.Equal("", reader.Config.Host);          // envanterde IP yok → boş (sahte IP yok)
        Assert.Equal(0, reader.Config.Port);
        var pc = Assert.Single(rt.GetComputers(), c => c.Stored);
        Assert.Equal(("PC 04", ""), (pc.Name, pc.Ip));
        var p = PointOf(rt, race.Id, cp2.Id);
        Assert.Empty(p.Problems);
        Assert.Single(p.Computers.Single().Readers);

        // IP'si olmayan reader'a bağlanılmaz; durum Online değil.
        rt.Connect(reader.Config.Id);
        Assert.Equal(ConnectionState.Disconnected, reader.State);
        Assert.Contains(reader.Events, e => e.Message.Contains("IP adresi henüz tanımlanmadı"));
        var checks = await rt.TestSetupConnectionsAsync(TimeSpan.FromMilliseconds(200), CancellationToken.None);
        Assert.Contains(checks, c => c.Name == "Reader 03" && !c.Verified && c.Message.Contains("IP adresi tanımlanmadı"));
    }

    [Fact]
    public async Task Envanterdeki_ip_port_kayda_gecer_bilgisayar_adresi_de()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var inv = DeviceInventory.CreateDefault();
        inv.Computers[3] = inv.Computers[3] with { Address = "192.0.2.4" };
        inv.Readers[6] = inv.Readers[6] with { Ip = "192.0.2.107", Port = 10000 };
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var tp = AddTp(rt, race.Id, "KM5", 5000);
        rt.AssignInventoryDevices(tp.Id, Pc(inv, 4), R(inv, 7));
        var r = Assert.Single(rt.Readers);
        Assert.Equal(("192.0.2.107", 10000), (r.Config.Host, r.Config.Port));
        Assert.Equal("192.0.2.4", rt.GetComputers().Single(c => c.Stored).Ip);
    }

    [Fact]
    public async Task Tek_bilgisayara_uc_reader_atanir_isaret_kaldirilinca_cikar()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var inv = DeviceInventory.CreateDefault();
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var cp = AddTp(rt, race.Id, "CP2", 5000);
        rt.AssignInventoryDevices(cp.Id, Pc(inv, 4), R(inv, 3, 7, 12));
        var pc = PointOf(rt, race.Id, cp.Id).Computers.Single();
        Assert.Equal(["Reader 03", "Reader 07", "Reader 12"], pc.Readers.Select(x => x.Config.Name).Order().ToArray());
        // Aynı seçim yeniden kaydedilince mükerrer kayıt oluşmaz.
        var again = rt.AssignInventoryDevices(cp.Id, Pc(inv, 4), R(inv, 3, 7, 12));
        Assert.Empty(again.Added);
        Assert.Equal(3, rt.Readers.Count);
        // Reader 07'nin işareti kaldırıldı → bu noktadan çıkar; diğerleri kalır.
        var res = rt.AssignInventoryDevices(cp.Id, Pc(inv, 4), R(inv, 3, 12));
        Assert.Equal(["Reader 07"], res.Removed);
        Assert.Equal(2, rt.Readers.Count);
        // Reader Yönetimi aynı kayıtları gösterir.
        Assert.Equal(2, rt.GetReaderGroups().Where(g => g.Point?.Id == cp.Id).Sum(g => g.Members.Count));
    }

    [Fact]
    public async Task Ayni_reader_iki_bilgisayara_ya_da_iki_noktaya_atanamaz_nerede_kullanildigi_yazar()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var inv = DeviceInventory.CreateDefault();
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var cp1 = AddTp(rt, race.Id, "CP1", 3000);
        var cp2 = AddTp(rt, race.Id, "CP2", 6000);
        rt.AssignInventoryDevices(cp1.Id, Pc(inv, 4), R(inv, 3));
        var use = rt.InventoryReaderUses()["RD03"];
        Assert.Equal("PC 04 · CP1 (10K)", use.Text);

        var ex = Assert.Throws<ArgumentException>(() => rt.AssignInventoryDevices(cp1.Id, Pc(inv, 5), R(inv, 3)));
        Assert.Contains("PC 04 · CP1", ex.Message);
        Assert.Throws<ArgumentException>(() => rt.AssignInventoryDevices(cp2.Id, Pc(inv, 4), R(inv, 3)));
        Assert.Throws<ArgumentException>(() => rt.AssignInventoryDevices(cp2.Id, Pc(inv, 4), R(inv, 5, 5)));
        Assert.Single(rt.Readers);                                       // reddedilen seçim hiçbir kayıt açmadı
        Assert.Single(rt.GetComputers(), c => c.Stored);
        // Doğrudan kayıt yoluyla da ikinci kopya açılmaz.
        Assert.Throws<ArgumentException>(() => rt.SaveReader(new ReaderConfig(0, "Kopya", "", 0, cp2.Id, true, DeviceId: "envanter:RD03", ComputerName: "PC 05")));
        // Önce kaldırılınca başka yerde kullanılabilir.
        rt.AssignInventoryDevices(cp1.Id, Pc(inv, 4), []);
        rt.AssignInventoryDevices(cp2.Id, Pc(inv, 5), R(inv, 3));
        Assert.Equal("PC 05 · CP2 (10K)", rt.InventoryReaderUses()["RD03"].Text);
    }

    [Fact]
    public async Task Ortak_start_ve_finish_noktalarinda_ayni_cihaz_her_mesafede_tek_kayit()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var inv = DeviceInventory.CreateDefault();
        var k10 = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var k21 = rt.SaveRace(new Race(0, "21K", 2, 21000, 1, null, 0));
        var main = rt.MainFinish!;
        var start = rt.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        rt.SaveCourse(k10.Id, [new(start.Id, start.Name, PointKind.Start, 0), new(main.Id, main.Name, PointKind.Finish, 10000)]);
        rt.SaveCourse(k21.Id, [new(start.Id, start.Name, PointKind.Start, 0), new(main.Id, main.Name, PointKind.Finish, 21000)]);

        rt.AssignInventoryDevices(main.Id, null, R(inv, 1, 2));          // Ana Makine
        rt.AssignInventoryDevices(start.Id, Pc(inv, 2), R(inv, 5, 6, 7));
        Assert.Equal(5, rt.Readers.Count);
        Assert.All(rt.Readers.Where(r => r.Config.PointId == main.Id), r => Assert.Equal("", r.Config.ComputerName));   // ana makine kuralı
        var mainPc = Assert.Single(rt.GetComputers(), c => c.Role == ComputerRole.Main);
        Assert.Equal(EventRuntime.MainMachineName, mainPc.Name);
        foreach (var race in new[] { k10, k21 })
        {
            Assert.Equal(2, PointOf(rt, race.Id, main.Id).Computers.Single().Readers.Count);
            Assert.Equal(3, PointOf(rt, race.Id, start.Id).Computers.Single().Readers.Count);
            Assert.Empty(rt.GetDeviceTree().Races.Single(r => r.Race.Id == race.Id).Points.SelectMany(p => p.Problems));
        }
        Assert.Equal(["21K"], PointOf(rt, k10.Id, start.Id).OtherRaces);
        Assert.Equal("Ana Makine · Finish (10K, 21K)", rt.InventoryReaderUses()["RD01"].Text);
        // Ana makine ikinci kez seçilince aynı kayıt kullanılır (ikinci ana makine yok).
        rt.AssignInventoryDevices(main.Id, null, R(inv, 1, 2, 9));
        Assert.Single(rt.GetComputers(), c => c.Role == ComputerRole.Main);
        Assert.Equal(6, rt.Readers.Count);
    }

    [Fact]
    public async Task Farkli_mesafelerde_ortak_cihaz_kullanimi_yeni_kayit_acmaz()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var inv = DeviceInventory.CreateDefault();
        var k10 = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var k21 = rt.SaveRace(new Race(0, "21K", 2, 21000, 1, null, 0));
        var tp10 = AddTp(rt, k10.Id, "KM5", 5000);
        var tp21 = AddTp(rt, k21.Id, "KM5 21K", 5200);
        rt.AssignInventoryDevices(tp10.Id, Pc(inv, 6), R(inv, 10, 11));
        rt.UseSharedDevices(k21.Id, tp21.Id, tp10.Id);
        Assert.Equal(2, rt.Readers.Count);
        Assert.Single(rt.GetComputers(), c => c.Stored);
        Assert.Equal(2, PointOf(rt, k21.Id, tp10.Id).Computers.Single().Readers.Count);
        Assert.Contains(rt.GetCourse(k21.Id).Points, e => e.Point.Id == tp10.Id && e.DistanceM == 5200);
        // Aynı bilgisayar başka noktada da seçilebilir (yeni bilgisayar kaydı açılmaz); reader'lar o noktaya özel.
        var tp7 = AddTp(rt, k21.Id, "KM7", 7000);
        rt.AssignInventoryDevices(tp7.Id, Pc(inv, 6), R(inv, 12));
        Assert.Single(rt.GetComputers(), c => c.Stored);
        Assert.Equal(["KM5", "KM7"], rt.ComputerPointNames("PC 06").Order().ToArray());
        // Ortak noktaya 21K kutusundan bakınca aynı reader'lar seçili (aynı bilgisayar, aynı nokta).
        var uses = rt.InventoryReaderUses();
        Assert.Equal(tp10.Id, uses["RD10"].PointId);
        Assert.Equal(["10K", "21K"], uses["RD10"].Races.Order().ToArray());
    }

    [Fact]
    public async Task Yeni_yarista_envanter_var_onceki_atamalar_gelmez()
    {
        using var dirA = new TempDir();
        using var appDir = new TempDir();
        string invPath = appDir.File(DeviceInventory.FileName);
        var inv = DeviceInventory.Load(invPath, out _);
        await using (var a = NewRace(dirA, "A"))
        {
            var race = a.SaveRace(new Race(0, "5K", 1, 5000, 1, null, 0));
            a.AssignInventoryDevices(a.MainFinish!.Id, Pc(inv, 1), R(inv, 1, 2, 3));
            Assert.Equal(3, a.Readers.Count);
            // Regresyon: ana Finish'e atanan SAHA bilgisayarının reader'ı "Ana Makine" olarak gösterilmez (tanılama --r45 bulgusu).
            Assert.Equal("PC 01 · Finish (5K)", a.InventoryReaderUses()["RD01"].Text);
        }
        using var dirB = new TempDir();
        await using var b = NewRace(dirB, "B");
        b.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        Assert.Empty(b.Readers);
        Assert.Empty(b.GetComputers());
        Assert.Empty(b.InventoryReaderUses());
        var invAgain = DeviceInventory.Load(invPath, out _);
        Assert.Equal(20, invAgain.Readers.Count);            // envanter yarıştan bağımsız, aynen kullanılabilir
        b.AssignInventoryDevices(b.MainFinish!.Id, Pc(invAgain, 1), R(invAgain, 1));   // önceki yarıştaki atama engel değil
        Assert.Single(b.Readers);
    }

    [Fact]
    public async Task Dogrudan_ag_readeri_henuz_atanamaz()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var inv = DeviceInventory.CreateDefault();
        inv.Readers[4] = inv.Readers[4] with { Link = DeviceLink.DirectNetwork };
        rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var ex = Assert.Throws<ArgumentException>(() => rt.AssignInventoryDevices(rt.MainFinish!.Id, null, R(inv, 5)));
        Assert.Contains("henüz desteklenmiyor", ex.Message);
        Assert.Empty(rt.Readers);
    }

    [Fact]
    public async Task Ham_okumasi_olan_reader_isaret_kaldirilinca_silinmez()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var inv = DeviceInventory.CreateDefault();
        rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var main = rt.MainFinish!;
        rt.AssignInventoryDevices(main.Id, null, R(inv, 1));
        var reader = rt.Readers.Single();
        string file = dir.File("finish.txt");
        File.WriteAllLines(file, [IpicoLineBuilder.BuildTagLine(0, "058100000001", 0, 1, new DateTime(2027, 4, 25, 9, 30, 0))]);
        rt.ImportPassFile(file, reader.Config.Id);
        Assert.True(rt.Db.CountTagReadsForReader(reader.Config.Id) > 0);
        Assert.Throws<InvalidOperationException>(() => rt.AssignInventoryDevices(main.Id, null, []));
        Assert.Single(rt.Readers);
    }

    [Fact]
    public async Task Atamalar_ve_eksik_denetimi_yeniden_acilista_korunur()
    {
        using var dir = new TempDir();
        string path;
        int raceId, cpId;
        var inv = DeviceInventory.CreateDefault();
        await using (var rt = NewRace(dir))
        {
            var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
            raceId = race.Id;
            var cp = AddTp(rt, race.Id, "CP2", 5000);
            cpId = cp.Id;
            rt.AssignInventoryDevices(cp.Id, Pc(inv, 4), R(inv, 3, 7, 12));
            rt.AssignInventoryDevices(rt.MainFinish!.Id, null, R(inv, 1));
            Assert.Empty(rt.GetDeviceTree().AllProblems());
            Assert.Contains("IP adresi henüz tanımlanmadı", rt.GetSetupSummary().Of(SetupStep.Readers).Detail);
            path = rt.Db.Path;
        }
        await using var again = EventRuntime.Open(path, new AppLog(dir.File("log2")), Options());
        Assert.Equal(3, PointOf(again, raceId, cpId).Computers.Single().Readers.Count);
        Assert.Equal(4, again.InventoryReaderUses().Count);
        Assert.Equal(SetupStatus.Done, again.GetSetupSummary().Of(SetupStep.Readers).Status);
    }
}
