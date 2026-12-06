using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 49 regresyonu (denetim bulgusu, Yüksek): sporcu kendi resmi startı olan bir yarış grubuna atanınca / grubu silinince sonuç yeniden
/// hesaplanmıyordu ("grup sonucu etkilemez" varsayımı). Gun Time eski starta göre kalıyor; o arada alınan Excel / PDF yanlış çıkıyordu.
/// </summary>
public class Revizyon49GrupStartTests
{
    private static readonly DateTime Distance = new(2026, 12, 6, 8, 15, 0), Elite = new(2026, 12, 6, 8, 0, 0);

    [Fact]
    public async Task Grup_atama_ve_silme_resmi_starti_degisen_sporcuyu_yeniden_hesaplar()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R49 Grup", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false });
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var a = rt.SaveAthlete(new Athlete(0, "7", "058000000007", "Ada", "Koş", race.Id, "TUR", "", "K", "30-34", null));
        rt.SetGun(race.Id, Distance, "test");
        var elite = rt.SaveGroup(new RaceGroup(0, "Elite", 1));
        rt.SetGroupGun(elite.Id, Elite, "test");
        rt.Engine.ApplyRead(a.ChipId, rt.MainFinish!.Id, new DateTime(2026, 12, 6, 9, 0, 0));
        rt.Engine.Recalculate();
        Assert.Equal(TimeSpan.FromMinutes(45), rt.Engine.GetResult(a.Id)!.GunTime);

        rt.AssignGroup([a.Id], elite.Id);
        rt.Engine.Recalculate();
        Assert.Equal(TimeSpan.FromMinutes(60), rt.Engine.GetResult(a.Id)!.GunTime);   // grubun startından

        rt.AssignGroup([a.Id], RaceGroup.None);
        rt.Engine.Recalculate();
        Assert.Equal(TimeSpan.FromMinutes(45), rt.Engine.GetResult(a.Id)!.GunTime);   // mesafenin startına döndü
    }
}
