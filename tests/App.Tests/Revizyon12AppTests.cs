using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 12: mesafe kartındaki bağlantı göstergesi. Yalnızca doğrulanmış (bağlı) reader online sayılır; gerekli
/// reader'lardan biri bile bağlı değilse kırmızı; reader atanmamışsa doğrulanamaz (kırmızı); simülasyon ayrı (gri).
/// </summary>
public class Revizyon12AppTests
{
    private static readonly (ConnectionState, bool)[] AllOnline = [(ConnectionState.Connected, true), (ConnectionState.Connected, true)];

    [Fact]
    public void Gosterge_durumu_reader_baglantilarindan_cikar()
    {
        Assert.Equal(new RaceLinkStatus(RaceLinkState.Online, 2, 2), RaceLinkStatus.Evaluate(AllOnline, false));
        Assert.Equal(RaceLinkState.Offline, RaceLinkStatus.Evaluate([(ConnectionState.Connected, true), (ConnectionState.Disconnected, true)], false).State);
        Assert.Equal(RaceLinkState.Offline, RaceLinkStatus.Evaluate([(ConnectionState.Connected, true), (ConnectionState.Reconnecting, true)], false).State);
        Assert.Equal(RaceLinkState.Offline, RaceLinkStatus.Evaluate([(ConnectionState.Connecting, true)], false).State);
        // IP / port girilmemiş reader doğrulanmış sayılmaz.
        Assert.Equal(RaceLinkState.Offline, RaceLinkStatus.Evaluate([(ConnectionState.Connected, false)], false).State);
        Assert.Equal(new RaceLinkStatus(RaceLinkState.NoReaders, 0, 0), RaceLinkStatus.Evaluate([], false));
        // Simülasyonda sanal bağlantılar gerçek bağlantı gibi gösterilmez.
        Assert.Equal(new RaceLinkStatus(RaceLinkState.Simulation, 2, 2), RaceLinkStatus.Evaluate(AllOnline, true));
    }

    [Fact]
    public async Task Gerekli_readerlar_parkur_noktalarindan_ve_mesafeden_belirlenir()
    {
        using var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        await using var rt = TestEvents.CreateNew(dir.File("r12.tcc"), "Revizyon 12", DataClass.Real, log, new RuntimeOptions());
        var tenK = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        var half = rt.SaveRace(new Race(0, "21K", 0, 21097, 1, null, 0));
        TestEvents.AddStartToCourses(rt);
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        var finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish);

        // Reader yok → doğrulanamaz.
        Assert.Equal(RaceLinkState.NoReaders, rt.GetRaceLinkStatus(tenK.Id).State);

        rt.SaveReader(new ReaderConfig(0, "Start", "127.0.0.1", 10000, start.Id, true));
        rt.SaveReader(new ReaderConfig(0, "Finish", "127.0.0.1", 10001, finish.Id, true));
        rt.SaveReader(new ReaderConfig(0, "Kapalı", "127.0.0.1", 10002, finish.Id, false));                // etkin değil → sayılmaz
        rt.SaveReader(new ReaderConfig(0, "21K özel", "127.0.0.1", 10003, finish.Id, true, RaceId: half.Id)); // başka mesafeye bağlı
        // Bağlantı kurulmadı: gerçek yarışta offline (kırmızı); "online" gösterilmez.
        Assert.Equal(new RaceLinkStatus(RaceLinkState.Offline, 0, 2), rt.GetRaceLinkStatus(tenK.Id));
        Assert.Equal(new RaceLinkStatus(RaceLinkState.Offline, 0, 3), rt.GetRaceLinkStatus(half.Id));

        // Parkurundan Start çıkarılan mesafede Start reader'ı gerekli değildir.
        rt.SaveCourse(tenK.Id, [new CourseEditItem(finish.Id, "Finish", PointKind.Finish, 10000)]);
        Assert.Equal(1, rt.GetRaceLinkStatus(tenK.Id).Total);
    }

    [Fact]
    public async Task Simulasyon_yarisinda_gosterge_simulasyon_durumundadir()
    {
        using var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        await using var rt = TestEvents.CreateNew(dir.File("sim.tcc"), "Sim", DataClass.Sim, log, new RuntimeOptions());
        var race = rt.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 0));
        rt.SaveReader(new ReaderConfig(0, "Finish", "127.0.0.1", 10001, rt.Engine.Points.Single(p => p.Kind == PointKind.Finish).Id, true));
        Assert.Equal(RaceLinkState.Simulation, rt.GetRaceLinkStatus(race.Id).State);
    }
}
