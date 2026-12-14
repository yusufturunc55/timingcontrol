using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 15: mesafe ayarları (Lap Type, başlangıç, Min / Max Lap Time, Lap Distance) mesafe başına bağımsızdır, yarış
/// dosyasına hemen yazılır ve kapatıp açınca korunur; parkur kaydı Lap Time / F.Lap sırasını günceller; ham okumalar değişmez.
/// </summary>
public class Revizyon15AppTests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);
    private long _seq;

    private void Read(EventRuntime rt, int readerId, string chip, DateTime time)
    {
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, time));
        rt.Db.AppendReads([new RawRead(readerId, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, ++_seq)]);
    }

    [Fact]
    public async Task Ayarlar_mesafe_basina_bagimsiz_ve_kapatip_acinca_korunur()
    {
        using var dir = new TempDir();
        string path = dir.File("r15.tcc");
        int tenK, half;
        await using (var rt = TestEvents.CreateNew(path, "R15", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions()))
        {
            tenK = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0)).Id;
            half = rt.SaveRace(new Race(0, "21K", 0, 21097, 1, null, 0)).Id;
            var r = rt.Engine.Races.Single(x => x.Id == tenK);
            rt.SaveRace(r with { LapType = LapType.LapTime, SplitBase = SplitBase.Mat, MinLapSeconds = 300, MaxLapSeconds = 1800, LapDistanceM = 1000 });
            Assert.Throws<ArgumentException>(() => rt.SaveRace(r with { MinLapSeconds = 600, MaxLapSeconds = 300 }));
            Assert.Throws<ArgumentException>(() => rt.SaveRace(r with { LapDistanceM = -1 }));
        }
        await using var reopened = EventRuntime.Open(path, new AppLog(dir.File("log2")), new RuntimeOptions());
        var a = reopened.Engine.Races.Single(x => x.Id == tenK);
        var b = reopened.Engine.Races.Single(x => x.Id == half);
        Assert.Equal((LapType.LapTime, SplitBase.Mat, 300, 1800, 1000), (a.LapType, a.SplitBase, a.MinLapSeconds, a.MaxLapSeconds, a.LapDistanceM));
        Assert.Equal((LapType.Cumulative, SplitBase.Gun, 0, 0, 0), (b.LapType, b.SplitBase, b.MinLapSeconds, b.MaxLapSeconds, b.LapDistanceM));
    }

    [Fact]
    public async Task Parkur_kaydi_ve_ayar_degisikligi_ara_sureleri_gunceller_ham_okumalar_degismez()
    {
        using var dir = new TempDir();
        await using var rt = TestEvents.CreateNew(dir.File("r15b.tcc"), "R15b", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions());
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        var finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish);
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        rt.SaveCourse(race.Id, [new(start.Id, "Start", PointKind.Start, 0), new(0, "5K", PointKind.Checkpoint, 5000), new(finish.Id, "Finish", PointKind.Finish, 10000)]);
        var k5 = rt.Engine.Points.Single(p => p.Name == "5K");
        var sr = rt.SaveReader(new ReaderConfig(0, "S", "127.0.0.1", 10000, start.Id, true)).Config.Id;
        var tr = rt.SaveReader(new ReaderConfig(0, "T", "127.0.0.1", 10001, k5.Id, true)).Config.Id;
        var fr = rt.SaveReader(new ReaderConfig(0, "F", "127.0.0.1", 10002, finish.Id, true)).Config.Id;
        string chip = "058000000777";
        rt.SaveAthlete(new Athlete(0, "7", chip, "Ada", "Koş", race.Id, "TUR", "", "K", "30-34", null));
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { GunTime = Gun });
        Read(rt, sr, chip, Gun.AddSeconds(20));
        Read(rt, tr, chip, Gun.AddMinutes(25));
        Read(rt, fr, chip, Gun.AddMinutes(48));
        rt.Rebuild();
        int id = rt.Engine.Athletes.Single(a => a.Bib == "7").Id;
        var before = rt.Engine.GetResult(id)!;
        long raw = rt.Db.RawCount;
        Assert.Equal(new TimeSpan(0, 24, 40), before.FirstLap);
        Assert.Equal(new TimeSpan(0, 25, 0), before.SplitView![rt.Engine.Checkpoints.ToList().FindIndex(p => p.Id == k5.Id)]);

        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { LapType = LapType.LapTime, SplitBase = SplitBase.Mat });
        rt.RecalculateNow();
        var after = rt.Engine.GetResult(id)!;
        // Revizyon 85: eski Mat ayarı yok sayılır — ilk etap resmi starttan (Lap Time).
        Assert.Equal(new TimeSpan(0, 25, 0), after.SplitView![rt.Engine.Checkpoints.ToList().FindIndex(p => p.Id == k5.Id)]);
        Assert.Equal((before.GunTime, before.MatTime, before.Status), (after.GunTime, after.MatTime, after.Status));

        // 5K parkurdan çıkarılınca F.Lap = start matı → finish (parkur sırası motora iletilir).
        rt.SaveCourse(race.Id, [new(start.Id, "Start", PointKind.Start, 0), new(finish.Id, "Finish", PointKind.Finish, 10000)]);
        rt.RecalculateNow();
        Assert.Equal(new TimeSpan(0, 47, 40), rt.Engine.GetResult(id)!.FirstLap);
        Assert.Equal(raw, rt.Db.RawCount);
    }
}
