using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 49 regresyonu (denetim bulgusu, Yüksek): yeni Id "en büyük Id + 1" ile veriliyordu. Son eklenen mesafe / nokta silinip yenisi
/// eklenince aynı Id'yi alıyor ve silinemeyen ya da silinmeyen bağlı kayıtları (ödül kuralı, planlanan start, elle zaman) devralıyordu.
/// Artık silinmiş bir kaydın Id'si, ona başvuran kayıt kaldığı sürece yeniden verilmez.
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon49IdYenidenKullanimTests
{
    [Fact]
    public async Task Silinen_mesafenin_odul_kurali_ve_planlanan_starti_yeni_mesafeye_gecmez()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R49 Id", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false });
        var b = rt.SaveRace(new Race(0, "21K", 2, 21097, 1, null, 0));
        rt.SaveAwardRules(new AwardRules(b.Id, 5, 3, 3, 3, 0, 1));
        rt.SetPlannedStart(b.Id, new DateTime(2026, 12, 6, 8, 0, 0));
        rt.DeleteRace(b.Id);

        var c = rt.SaveRace(new Race(0, "5K", 3, 5000, 1, null, 0));
        Assert.NotEqual(b.Id, c.Id);
        Assert.Null(rt.GetAwardRules(c.Id));
        Assert.Null(rt.GetPlannedStart(c.Id));
    }

    [Fact]
    public async Task Silinen_noktanin_elle_zamanlari_yeni_noktaya_gecmez()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R49 Id", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false });
        var race = rt.SaveRace(new Race(0, "21K", 2, 21097, 1, null, 0));
        rt.SaveAthlete(new Athlete(0, "21", "058000000021", "Ada", "Koş", race.Id, "TUR", "", "K", "30-34", null));
        var p = rt.SavePoint(new TimingPoint(0, "10K", PointKind.Checkpoint, 5, 10000));
        rt.AddManualTime("21", p.Id, new DateTime(2026, 12, 6, 9, 0, 0), "test");
        Assert.True(rt.DeletePoint(p.Id));

        var q = rt.SavePoint(new TimingPoint(0, "Yeni TP", PointKind.Checkpoint, 5, 7000));
        Assert.NotEqual(p.Id, q.Id);
        Assert.DoesNotContain(rt.Db.GetManualTimes(), m => m.PointId == q.Id);
    }
}
