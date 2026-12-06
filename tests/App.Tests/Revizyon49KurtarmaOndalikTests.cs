using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 49 regresyonu (denetim bulgusu, Orta): Revizyon 43-C'den beri metre değerleri ondalıklıdır; kurtarma YBT-Event.json'daki
/// tur uzunluğunu tamsayı okuyordu. "400.5" gibi bir değerde FormatException yakalanmıyor ve bozuk yarışın kurtarılması tamamen duruyordu.
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon49KurtarmaOndalikTests
{
    [Fact]
    public async Task Ondalikli_tur_uzunlugu_olan_yaris_metin_dosyalarindan_kurtarilir()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("YBT"));
        string db = paths.NewRaceFolderDb("Ondalik", DataClass.Real);
        string folder = Path.GetDirectoryName(db)!;
        var quiet = new RuntimeOptions { FolderServices = false };
        await using (var rt = EventRuntime.CreateNew(db, "Ondalik", DataClass.Real, new AppLog(dir.File("a.log")), quiet))
        {
            var race = rt.SaveRace(new Race(0, "Pist", 0, 4005, 10, null, 0));
            rt.SaveRace(race with { LapDistanceM = 400.5 });
            rt.SaveAthlete(new Athlete(0, "1", "058000000001", "Ada", "Koş", race.Id, "TUR", "", "K", "30-34", null));
            rt.SyncRaceFiles(checkConsistency: false);
        }
        Assert.Contains("400.5", File.ReadAllText(Path.Combine(folder, RaceFolder.ExtrasFile)));
        File.WriteAllText(db, "bozuk veritabanı");
        foreach (string s in new[] { "-wal", "-shm" }) if (File.Exists(db + s)) File.Delete(db + s);

        var report = EventRuntime.RecoverFolder(folder, new AppLog(dir.File("k.log")), quiet);
        Assert.Null(report.FromBackup);
        await using var back = EventRuntime.Open(db, new AppLog(dir.File("b.log")), quiet);
        Assert.Equal(400.5, back.Engine.Races.Single(r => r.Name == "Pist").LapDistanceM);
    }
}
