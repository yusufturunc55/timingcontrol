using Timing.App;
using Timing.Clock;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 96 (2. aşama): Web Admin Uzaktan Yönetim'deki turuncu ("START vermeye hazır") gösterim için YBT.exe canlı anlık görüntüsüne yalnızca
/// START hazırlığı etkin MERKEZİ reader'ların kimlikleri yazılır. Hazırlık start VERMEZ; ana makinenin yerel reader'ı merkeze yazılmaz. Simülasyon
/// yarışı (ışık geçersiz kılma yalnızca simülasyonda).
/// </summary>
public sealed class Revizyon96StartHazirTests
{
    private const string Central = "9F0E8D7C-6B5A-4938-8271-605F4E3D2C1B";

    [Fact]
    public async Task Start_hazir_yalniz_merkezi_reader_kimligiyle_anlik_goruntuye_yazilir_iptalde_kalkar()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R96 Start", DataClass.Sim, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false, AutoReconnect = false });
        var races = Revizyon81StartHazirlikTests.SharedRaces(rt);
        var central = rt.SaveReader(new ReaderConfig(0, "Reader01", "192.0.2.70", 10000, rt.MainFinish!.Id, false, DeviceId: DeviceInventory.CentralPrefix + Central.ToLowerInvariant()));
        var local = rt.SaveReader(new ReaderConfig(0, "Ana", "192.0.2.71", 10001, rt.MainFinish.Id, false));
        rt.StartPrepLightOverride = _ => new ReaderLight(ReaderLightColor.Green, "x", "y");

        Assert.Empty(LiveSnapshotBuilder.Build(rt, Central, 1).StartReady);
        rt.PrepareStart(local.Config.Id, null, "test");
        Assert.Empty(LiveSnapshotBuilder.StartReadyOf(rt));   // merkezde olmayan reader yazılmaz
        rt.CancelStartPrep(local.Config.Id, "test");

        rt.PrepareStart(central.Config.Id, null, "test");
        var body = LiveSnapshotBuilder.Build(rt, Central, 2);
        Assert.Equal([Central.ToLowerInvariant()], body.StartReady);
        Assert.All(races, r => Assert.Null(rt.Engine.Races.Single(x => x.Id == r.Id).GunTime));   // hazırlık start vermez
        // Hazırlık değişikliği içerik değişikliğidir (YBT.exe hemen yeniden gönderir).
        string withPrep = LiveSnapshotBuilder.Fingerprint(body);
        rt.CancelStartPrep(central.Config.Id, "test");
        var after = LiveSnapshotBuilder.Build(rt, Central, 3);
        Assert.Empty(after.StartReady);
        Assert.NotEqual(withPrep, LiveSnapshotBuilder.Fingerprint(after));
    }
}
