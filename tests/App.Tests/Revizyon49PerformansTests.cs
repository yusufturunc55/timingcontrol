using System.Diagnostics;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 49 performans denetimi: 5.000 sporcu ve 200.000 ham okuma (Finish'te her sporcuya 40 tekrar okuma — reader'ın chip'i halıda
/// defalarca görmesi) diske yazılır, motora işlenir, sonuç yeniden hesaplanır. Süreler test çıktısına yazılır; sınırlar bu bilgisayarın
/// ölçümünün birkaç katıdır (yavaş saha bilgisayarı payı). Ham okumaların hepsi saklanır, sporcu başına tek finiş çıkar.
/// </summary>
public class Revizyon49PerformansTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Bes_bin_sporcu_iki_yuz_bin_okuma_islenir_ve_sure_olculur()
    {
        const int athletes = 5000, repeats = 40;
        using var dir = new TempDir();
        await using var rt = TestEvents.CreateNew(dir.File("perf.tcc"), "Perf", DataClass.Sim, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false }, SampleData.Generate(athletes, seed: 7));
        var gun = new DateTime(2026, 12, 6, 9, 0, 0);
        foreach (var race in rt.Engine.Races) rt.SetGun(race.Id, gun, "perf");
        int finish = rt.MainFinish!.Id;
        var reader = rt.SaveReader(new ReaderConfig(0, "Perf Finish", "192.0.2.60", 10060, finish, false));
        var chips = rt.Engine.Athletes.Where(a => a.ChipId.Length > 0).Select(a => a.ChipId).ToList();
        Assert.True(chips.Count >= athletes * 9 / 10);

        string file = dir.File("finish-okumalari.txt");
        using (var w = new StreamWriter(file))
        {
            for (int i = 0; i < chips.Count; i++)
            {
                var first = gun.AddMinutes(30).AddSeconds(i * 0.7);
                for (int k = 0; k < repeats; k++) w.WriteLine(IpicoLineBuilder.BuildTagLine(0, chips[i], 0, (byte)(k % 200), first.AddMilliseconds(k * 50)));
            }
        }
        int expectedLines = chips.Count * repeats;

        var sw = Stopwatch.StartNew();
        var result = rt.ImportPassFile(file, reader.Config.Id);
        var import = sw.Elapsed;
        sw.Restart();
        rt.Rebuild();                     // yarışın tamamı veritabanından yeniden kurulur (açılış / yapı değişikliği ile aynı yol)
        var recalc = sw.Elapsed;

        output.WriteLine($"Sporcu {chips.Count:N0}, ham satır {expectedLines:N0}: içe aktarma + ilk hesap {import.TotalSeconds:N1} sn, veritabanından tam yeniden kurma {recalc.TotalSeconds:N2} sn.");
        Assert.Equal(expectedLines, result.Added);
        Assert.Equal(expectedLines, rt.Db.RawCount);                                      // hiçbir ham okuma atılmadı
        Assert.Equal(chips.Count, rt.Engine.Athletes.Count(a => rt.Engine.GetResult(a.Id)?.Status == AthleteStatus.Finished));   // sporcu başına tek finiş
        Assert.True(import < TimeSpan.FromSeconds(180), $"200.000 okuma içe aktarması çok yavaş: {import.TotalSeconds:N1} sn");
        Assert.True(recalc < TimeSpan.FromSeconds(60), $"5.000 sporcu / 200.000 okumanın yeniden kurulması çok yavaş: {recalc.TotalSeconds:N1} sn");
    }
}
