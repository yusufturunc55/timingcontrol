using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 49 regresyonu (denetim bulgusu, Yüksek): yetkili düzeltme noktadaki bütün geçişlerin yerine tek geçiş koyuyordu; çok turlu yarışta
/// Finish düzeltmesi tur sayısını 1'e indirip bitirmiş sporcuyu "Yarışta" durumuna düşürüyordu. Artık düzeltme açık nedenle reddedilir ve
/// hiçbir şey yazılmaz (hangi turun düzeltildiği bu ekranda belirlenemez; tur bazında düzeltme ayrı bir geliştirme kararıdır).
/// </summary>
public class Revizyon49TurluDuzeltmeTests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);

    [Fact]
    public async Task Cok_turlu_yarista_duzeltme_reddedilir_sporcunun_finisi_korunur()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R49 Tur", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false });
        var race = rt.SaveRace(new Race(0, "3 Tur", 1, 3000, 3, null, 0));
        var a = rt.SaveAthlete(new Athlete(0, "21", "058000000021", "Ada", "Koş", race.Id, "TUR", "", "K", "30-34", null));
        rt.SetGun(race.Id, Gun, "test");
        int finish = rt.MainFinish!.Id;
        foreach (int m in new[] { 20, 40, 60 }) rt.Engine.ApplyRead(a.ChipId, finish, Gun.AddMinutes(m));
        rt.Engine.Recalculate();
        var before = rt.Engine.GetResult(a.Id)!;
        Assert.Equal(AthleteStatus.Finished, before.Status);
        Assert.Equal(TimeSpan.FromMinutes(60), before.GunTime);

        var res = rt.CorrectPass(new ManualCorrectionRequest("21", new ManualInput(finish, ManualInputMode.Clock, "10:00:30"), "Video", "Saat kayması", "Hakem A", true));
        rt.Engine.Recalculate();
        Assert.False(res.Saved);
        Assert.Contains("turlu", res.Message);
        Assert.Empty(rt.Db.GetManualEntries());
        var after = rt.Engine.GetResult(a.Id)!;
        Assert.Equal((AthleteStatus.Finished, before.GunTime), (after.Status, after.GunTime));
    }
}
