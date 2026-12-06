using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 49 regresyonu (denetim bulgusu, Kritik): "Tümünü Bağla" kaydın bilgisayarına bakmıyordu. Aynı IP:port farklı saha bilgisayarlarında
/// tanımlıysa (Revizyon 44 buna izin verir) en küçük Id'li kayıt bağlanıyor; ana makinedeki Finish cihazının okumaları başka noktanın (TP) kaydına
/// yazılabiliyordu. Yalnızca plan sınanır; gerçek cihaza bağlanılmaz.
/// </summary>
public class Revizyon49TumunuBaglaTests
{
    private static EventRuntime NewRace(TempDir dir) =>
        EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R49 Bağlantı", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions { FolderServices = false });

    private static TimingPoint AddTp(EventRuntime rt, int raceId, string name, double metres)
    {
        var items = rt.GetCourse(raceId).Points.Select(e => new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM)).ToList();
        items.Insert(items.Count - 1, new CourseEditItem(0, name, PointKind.Checkpoint, metres));
        rt.SaveCourse(raceId, items);
        return rt.GetCourse(raceId).Points.Single(e => e.Point.Name == name).Point;
    }

    [Fact]
    public async Task Ayni_adres_iki_bilgisayarda_ise_yalnizca_bu_bilgisayarin_kaydi_baglanir()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var tp = AddTp(rt, race.Id, "KM5", 5000);
        // Önce (küçük Id) saha bilgisayarındaki TP reader'ı, sonra ana makinedeki ana Finish reader'ı — ikisi de aynı yerel adres.
        var pc = rt.AddComputerAtPoint("SAHA-PC03", "192.0.2.30", ComputerRole.Field, tp.Id);
        var tpReader = rt.AddReaderAt(pc.Id, tp.Id, "KM5 R01", "192.0.2.100", 10000);
        var finish = rt.SaveReader(new ReaderConfig(0, "Finish 1", "192.0.2.100", 10000, rt.MainFinish!.Id, true));
        Assert.True(tpReader.Config.Id < finish.Config.Id);

        var (connect, skipped) = rt.PlanConnectAll();
        Assert.Equal([finish.Config.Id], connect.Select(r => r.Config.Id));
        var skip = Assert.Single(skipped);
        Assert.Equal(tpReader.Config.Id, skip.Reader.Config.Id);
        Assert.Contains("birden çok bilgisayarda", skip.Why);
    }

    [Fact]
    public async Task Bu_bilgisayara_ait_kayit_yoksa_belirsiz_adrese_baglanilmaz()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var tpA = AddTp(rt, race.Id, "KM3", 3000);
        var tpB = AddTp(rt, race.Id, "KM7", 7000);
        var pcA = rt.AddComputerAtPoint("SAHA-A", "192.0.2.21", ComputerRole.Field, tpA.Id);
        var pcB = rt.AddComputerAtPoint("SAHA-B", "192.0.2.22", ComputerRole.Field, tpB.Id);
        rt.AddReaderAt(pcA.Id, tpA.Id, "KM3 R01", "192.0.2.100", 10000);
        rt.AddReaderAt(pcB.Id, tpB.Id, "KM7 R01", "192.0.2.100", 10000);

        var (connect, skipped) = rt.PlanConnectAll();
        Assert.Empty(connect);
        Assert.Equal(2, skipped.Count);
        Assert.All(skipped, s => Assert.Contains("belirsiz", s.Why));
    }

    [Fact]
    public async Task Tek_bilgisayarda_tanimli_adresler_eskisi_gibi_baglanir()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var tp = AddTp(rt, race.Id, "KM5", 5000);
        var pc = rt.AddComputerAtPoint("SAHA-PC03", "192.0.2.30", ComputerRole.Field, tp.Id);
        var a = rt.AddReaderAt(pc.Id, tp.Id, "KM5 R01", "192.0.2.101", 10000);
        var b = rt.SaveReader(new ReaderConfig(0, "Finish 1", "192.0.2.100", 10000, rt.MainFinish!.Id, true));

        var (connect, skipped) = rt.PlanConnectAll();
        Assert.Equal(new[] { a.Config.Id, b.Config.Id }.Order(), connect.Select(r => r.Config.Id).Order());
        Assert.Empty(skipped);
    }
}
