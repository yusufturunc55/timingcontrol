using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 46: nokta kartında bilgisayar seçimi ve seçilen bilgisayara göre süzülen reader listesi. Finish ana makineye zorunlu bağlanmaz
/// (uzak Finish). SENTETİK yarışlar; envanter adresleri boş.
/// </summary>
public class Revizyon46CihazSecimTests
{
    private static RuntimeOptions Options() => new() { FolderServices = false };

    private static EventRuntime NewRace(TempDir dir, string name = "R46 Test")
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), name, DataClass.Real, new AppLog(dir.File("log")), Options());
        rt.SaveRaceInfo(name, new DateTime(2027, 5, 9), "Test");
        rt.BeginSetup();
        return rt;
    }

    private static PointDevices PointOf(EventRuntime rt, int raceId, int pointId) =>
        rt.GetDeviceTree().Races.Single(r => r.Race.Id == raceId).Points.Single(p => p.Point.Id == pointId);

    private static InventoryReader[] R(DeviceInventory inv, params int[] n) => [.. n.Select(i => inv.Reader(DeviceInventory.ReaderKey(i))!)];

    private static InventoryComputer Pc(DeviceInventory inv, int n) => inv.Computer(DeviceInventory.ComputerKey(n))!;

    /// <summary>Ortak Start ve ana Finish'li iki mesafe (10K, 21K); her mesafede kendi TP'si.</summary>
    private static (Race K10, Race K21, TimingPoint Start, TimingPoint Cp10, TimingPoint Cp21) TwoRaces(EventRuntime rt)
    {
        rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        rt.SaveRace(new Race(0, "21K", 0, 21000, 2, null, 0));
        var k10 = rt.Engine.Races.Single(r => r.Name == "10K");
        var k21 = rt.Engine.Races.Single(r => r.Name == "21K");
        var main = rt.MainFinish!;
        var start = rt.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        rt.SaveCourse(k10.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "CP10", PointKind.Checkpoint, 5000),
            new CourseEditItem(main.Id, main.Name, PointKind.Finish, 10000)]);
        rt.SaveCourse(k21.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "CP21", PointKind.Checkpoint, 5200),
            new CourseEditItem(main.Id, main.Name, PointKind.Finish, 21000)]);
        return (k10, k21, start, rt.Engine.Points.Single(p => p.Name == "CP10"), rt.Engine.Points.Single(p => p.Name == "CP21"));
    }

    // ===================================================================== envanter süzgeci

    [Fact]
    public void Reader_listesi_secilen_bilgisayara_gore_suzulur_bagsiz_readerlar_her_listede()
    {
        var inv = DeviceInventory.CreateDefault();
        inv.Readers = [.. inv.Readers.Select(r => r.Key switch
        {
            "RD01" => r with { Computer = DeviceInventory.MainOwnerKey },
            "RD02" => r with { Computer = "PC03" },
            "RD03" => r with { Computer = "PC03" },
            "RD04" => r with { Computer = "PC04" },
            _ => r,
        })];
        Assert.Empty(DeviceInventory.Validate(inv));

        var pc3 = inv.ReadersFor("PC03");
        Assert.Equal(["RD02", "RD03"], pc3.Take(2).Select(r => r.Key));   // kendi reader'ları başta
        Assert.DoesNotContain(pc3, r => r.Key is "RD01" or "RD04");
        Assert.Equal(18, pc3.Count);                                       // 2 kendi + 16 bağsız

        var pc4 = inv.ReadersFor("PC04");
        Assert.Equal("RD04", pc4[0].Key);
        Assert.DoesNotContain(pc4, r => r.Key is "RD02" or "RD03" or "RD01");
        Assert.Equal(17, pc4.Count);

        var main = inv.ReadersFor(DeviceInventory.MainOwnerKey);
        Assert.Equal("RD01", main[0].Key);
        Assert.Equal(17, main.Count);

        Assert.Equal(20, DeviceInventory.CreateDefault().ReadersFor("PC07").Count);   // bağlar tanımlanmamışsa tüm reader'lar
        Assert.True(DeviceInventory.BelongsElsewhere(inv.Reader("RD02")!, "PC04"));
        Assert.False(DeviceInventory.BelongsElsewhere(inv.Reader("RD02")!, "pc03"));
        Assert.False(DeviceInventory.BelongsElsewhere(inv.Reader("RD09")!, "PC04"));
        Assert.Equal("Ana Makine", inv.ComputerDisplay(DeviceInventory.MainOwnerKey));
        Assert.Equal("PC 03", inv.ComputerDisplay("PC03"));
    }

    [Fact]
    public void Envanterde_bilinmeyen_bilgisayara_bagli_reader_dosya_hatasidir()
    {
        using var dir = new TempDir();
        string path = dir.File(DeviceInventory.FileName);
        var inv = DeviceInventory.CreateDefault();
        inv.Readers[0] = inv.Readers[0] with { Computer = "PC99" };
        Assert.Contains(DeviceInventory.Validate(inv), p => p.Contains("PC99", StringComparison.Ordinal));
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(inv));
        string before = File.ReadAllText(path);
        var loaded = DeviceInventory.Load(path, out string? note);
        Assert.True(loaded.LoadFailed);
        Assert.Contains("PC99", note);
        Assert.Equal(before, File.ReadAllText(path));   // bozuk dosyaya yazılmaz
    }

    [Fact]
    public async Task Baska_bilgisayara_bagli_reader_atanamaz()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var (_, _, _, cp10, _) = TwoRaces(rt);
        var inv = DeviceInventory.CreateDefault();
        inv.Readers[4] = inv.Readers[4] with { Computer = "PC05" };   // RD05 → PC 05
        var ex = Assert.Throws<ArgumentException>(() => rt.AssignInventoryDevices(cp10.Id, Pc(inv, 4), R(inv, 5)));
        Assert.Contains("PC05", ex.Message);
        Assert.Empty(rt.Readers);
        rt.AssignInventoryDevices(cp10.Id, Pc(inv, 5), R(inv, 5));
        Assert.Single(rt.Readers);
    }

    [Fact]
    public async Task Agacta_envanter_bagi_uyusmayan_reader_sorun_olarak_gorunur()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var (k10, _, _, cp10, _) = TwoRaces(rt);
        var inv = DeviceInventory.CreateDefault();
        rt.AssignInventoryDevices(cp10.Id, Pc(inv, 4), R(inv, 7));
        Assert.Empty(PointOf(rt, k10.Id, cp10.Id).Problems);
        // Envanter sonradan değişti: Reader 07 artık PC 08'e bağlı.
        inv.Readers[6] = inv.Readers[6] with { Computer = "PC08" };
        rt.Inventory = inv;
        var problems = PointOf(rt, k10.Id, cp10.Id).Problems;
        Assert.Contains(problems, p => p.Contains("Reader 07", StringComparison.Ordinal) && p.Contains("PC 08", StringComparison.Ordinal));
        rt.Inventory = null;
        Assert.Empty(PointOf(rt, k10.Id, cp10.Id).Problems);
    }

    // ===================================================================== senaryolar

    [Fact]
    public async Task Tek_bilgisayar_tek_reader()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var (k10, _, _, cp10, _) = TwoRaces(rt);
        var inv = DeviceInventory.CreateDefault();
        Assert.Contains("bilgisayar ve reader seçilmedi", PointOf(rt, k10.Id, cp10.Id).Problems);
        rt.AssignInventoryDevices(cp10.Id, Pc(inv, 1), []);
        Assert.Contains("reader seçilmedi", PointOf(rt, k10.Id, cp10.Id).Problems.Single());
        rt.AssignInventoryDevices(cp10.Id, Pc(inv, 1), R(inv, 1));
        var p = PointOf(rt, k10.Id, cp10.Id);
        Assert.Empty(p.Problems);
        Assert.Equal("PC 01", p.Computers.Single().Computer.Name);
        Assert.Equal("Reader 01", p.Computers.Single().Readers.Single().Config.Name);
        Assert.Equal("", p.Computers.Single().Readers.Single().Config.Host);
    }

    [Fact]
    public async Task Bir_bilgisayar_uc_reader()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var (k10, _, _, cp10, _) = TwoRaces(rt);
        var inv = DeviceInventory.CreateDefault();
        var res = rt.AssignInventoryDevices(cp10.Id, Pc(inv, 4), R(inv, 3, 7, 12));
        Assert.Equal(3, res.Added.Count);
        var p = PointOf(rt, k10.Id, cp10.Id);
        Assert.Empty(p.Problems);
        Assert.Equal(["Reader 03", "Reader 07", "Reader 12"], p.Computers.Single().Readers.Select(r => r.Config.Name).Order());
        Assert.All(rt.Readers, r => Assert.Equal("PC 04", r.Config.ComputerName));
    }

    [Fact]
    public async Task Iki_mesafe_ortak_finish_tek_kayit_iki_mesafede_gorunur()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var (k10, k21, _, _, _) = TwoRaces(rt);
        var inv = DeviceInventory.CreateDefault();
        var main = rt.MainFinish!;
        rt.AssignInventoryDevices(main.Id, Pc(inv, 9), R(inv, 1, 2));
        Assert.Equal(2, rt.Readers.Count);
        foreach (var race in new[] { k10, k21 })
        {
            var p = PointOf(rt, race.Id, main.Id);
            Assert.Empty(p.Problems);
            Assert.Equal("PC 09", p.Computers.Single().Computer.Name);
            Assert.Equal(2, p.Computers.Single().Readers.Count);
            Assert.Single(p.OtherRaces);
        }
        // Aynı reader başka noktada (çakışma) kullanılamaz.
        var cp21 = rt.Engine.Points.Single(p => p.Name == "CP21");
        var ex = Assert.Throws<ArgumentException>(() => rt.AssignInventoryDevices(cp21.Id, Pc(inv, 3), R(inv, 1)));
        Assert.Contains("Reader 01", ex.Message);
    }

    [Fact]
    public async Task Uzak_finish_ana_makine_olmadan_sorunsuz_ana_makine_kendiliginden_baglanmaz()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var (k10, _, _, _, _) = TwoRaces(rt);
        var inv = DeviceInventory.CreateDefault();
        var main = rt.MainFinish!;
        Assert.Empty(PointOf(rt, k10.Id, main.Id).Computers);   // boş yarışta Finish'e ana makine bağlanmamış
        rt.AssignInventoryDevices(main.Id, Pc(inv, 11), R(inv, 1));
        var p = PointOf(rt, k10.Id, main.Id);
        Assert.Empty(p.Problems);
        var pc = p.Computers.Single();
        Assert.Equal("PC 11", pc.Computer.Name);
        Assert.Equal(ComputerRole.Field, pc.Computer.Role);
        Assert.Equal("PC 11", rt.Readers.Single().Config.ComputerName);
        Assert.DoesNotContain(rt.GetComputers(), c => c.Stored && c.Role == ComputerRole.Main);
    }

    [Fact]
    public async Task Ana_makinede_finish()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var (k10, _, _, _, _) = TwoRaces(rt);
        var inv = DeviceInventory.CreateDefault();
        var main = rt.MainFinish!;
        rt.AssignInventoryDevices(main.Id, null, R(inv, 1, 2));
        var p = PointOf(rt, k10.Id, main.Id);
        Assert.Empty(p.Problems);
        Assert.Equal(ComputerRole.Main, p.Computers.Single().Computer.Role);
        Assert.Equal(2, p.Computers.Single().Readers.Count);
        Assert.Equal(EventRuntime.MainMachineName, rt.InventoryReaderUses()["RD01"].ComputerName);
    }

    [Fact]
    public async Task Start_ve_finish_farkli_bilgisayarlarda()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var (k10, k21, start, _, _) = TwoRaces(rt);
        var inv = DeviceInventory.CreateDefault();
        var main = rt.MainFinish!;
        rt.AssignInventoryDevices(start.Id, Pc(inv, 2), R(inv, 5));
        rt.AssignInventoryDevices(main.Id, Pc(inv, 11), R(inv, 1, 2));
        foreach (var race in new[] { k10, k21 })
        {
            Assert.Equal("PC 02", PointOf(rt, race.Id, start.Id).Computers.Single().Computer.Name);
            Assert.Equal("PC 11", PointOf(rt, race.Id, main.Id).Computers.Single().Computer.Name);
        }
        Assert.Equal(2, rt.GetComputers().Count(c => c.Stored));
    }

    [Fact]
    public async Task Bilgisayar_degisince_eski_bilgisayarin_readerlari_noktadan_kaldirilir()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var (k10, _, _, cp10, _) = TwoRaces(rt);
        var inv = DeviceInventory.CreateDefault();
        rt.AssignInventoryDevices(cp10.Id, Pc(inv, 4), R(inv, 3, 7));
        rt.ClearPointComputer(cp10.Id, "PC 04");
        Assert.Empty(rt.Readers);
        Assert.Empty(PointOf(rt, k10.Id, cp10.Id).Computers);
        rt.AssignInventoryDevices(cp10.Id, Pc(inv, 6), R(inv, 3));   // Reader 03 artık serbest
        Assert.Equal("PC 06", PointOf(rt, k10.Id, cp10.Id).Computers.Single().Computer.Name);
        Assert.Equal("PC 06", rt.Readers.Single().Config.ComputerName);
    }

    [Fact]
    public async Task Ham_okumasi_olan_reader_bilgisayar_degisiminde_korunur()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var (_, _, _, cp10, _) = TwoRaces(rt);
        var inv = DeviceInventory.CreateDefault();
        rt.AssignInventoryDevices(cp10.Id, Pc(inv, 4), R(inv, 3));
        var reader = rt.Readers.Single();
        string file = dir.File("okuma.txt");
        File.WriteAllLines(file, [IpicoLineBuilder.BuildTagLine(0, "058001234567", 0, 1, new DateTime(2027, 5, 9, 9, 30, 0))]);
        rt.ImportPassFile(file, reader.Config.Id);
        Assert.True(rt.Db.CountTagReadsForReader(reader.Config.Id) > 0);
        var ex = Assert.Throws<InvalidOperationException>(() => rt.ClearPointComputer(cp10.Id, "PC 04"));
        Assert.Contains("ham okuma", ex.Message);
        Assert.Single(rt.Readers);
        Assert.True(rt.Db.CountTagReadsForReader(reader.Config.Id) > 0);
    }

    [Fact]
    public async Task Elle_eklenmis_reader_varken_bilgisayar_degisimi_reddedilir()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var (_, _, _, cp10, _) = TwoRaces(rt);
        var pc = rt.AddComputerAtPoint("SAHA-PC", "192.0.2.40", ComputerRole.Field, cp10.Id);
        rt.AddReaderAt(pc.Id, cp10.Id, "Elle R1", "192.0.2.41", 10000);
        Assert.Throws<InvalidOperationException>(() => rt.ClearPointComputer(cp10.Id, "SAHA-PC"));
        Assert.Single(rt.Readers);
    }
}
