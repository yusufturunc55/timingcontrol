using Timing.App;
using Timing.Racing;

namespace App.Tests;

/// <summary>Revizyon 02 / 09 — Canlı Geçişler: tekrar eden okumalar, finish geçerliliği, Mat Time uydurmama.</summary>
public class LivePassTrackerTests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);

    private static (RaceEngine Engine, LivePassTracker Tracker) Setup(DateTime? gun, int laps = 1)
    {
        var engine = new RaceEngine(TimeSpan.FromSeconds(60));
        engine.Load(
            [new Race(1, "10K", 1, 10000, laps, gun, 0)],
            [new TimingPoint(1, "START", PointKind.Start, 1, 0), new TimingPoint(2, "5 KM", PointKind.Checkpoint, 2, 5000), new TimingPoint(3, "FINISH", PointKind.Finish, 3, 0)],
            [
                new Athlete(1, "101", "058000000101", "Ayşe", "Yılmaz", 1, "TUR", "", "K", "30-34", null),
                new Athlete(2, "102", "058000000102", "Mehmet", "Kaya", 1, "TUR", "", "E", "35-39", null),
            ]);
        engine.Recalculate();
        var tracker = new LivePassTracker(engine);
        tracker.Initialize(1000);
        return (engine, tracker);
    }

    private static IReadOnlyList<LivePass> Apply(RaceEngine engine, LivePassTracker tracker, params (string Chip, int Point, DateTime Time)[] reads)
    {
        foreach (var (chip, point, time) in reads) engine.ApplyRead(chip, point, time);
        var changed = engine.Recalculate();
        return tracker.Update(changed.Select(r => r.AthleteId));
    }

    [Fact]
    public void Ayni_gecisin_tekrar_okumalari_yeni_finish_uretmez()
    {
        var (engine, tracker) = Setup(Gun);
        Apply(engine, tracker, ("058000000101", 1, Gun.AddSeconds(5)));
        var first = Apply(engine, tracker, ("058000000101", 3, Gun.AddMinutes(40)));
        var finish = Assert.Single(first);
        Assert.True(finish.IsValidFinish);
        Assert.Equal(TimeSpan.FromMinutes(40), finish.GunTime);
        Assert.Equal(TimeSpan.FromMinutes(40) - TimeSpan.FromSeconds(5), finish.MatTime);

        // Aynı matta birkaç saniye içinde tekrar okumalar: yeni satır yok.
        var again = Apply(engine, tracker,
            ("058000000101", 3, Gun.AddMinutes(40).AddSeconds(1)),
            ("058000000101", 3, Gun.AddMinutes(40).AddSeconds(3)),
            ("058000000101", 3, Gun.AddMinutes(40).AddMilliseconds(500)));
        Assert.Empty(again);
        Assert.Equal(TimeSpan.FromMinutes(40), engine.GetResult(1)!.GunTime);
    }

    [Fact]
    public void Start_mati_yoksa_mat_time_bos_gun_time_dolu()
    {
        var (engine, tracker) = Setup(Gun);
        var split = Assert.Single(Apply(engine, tracker, ("058000000102", 2, Gun.AddMinutes(22))));
        Assert.Equal(TimeSpan.FromMinutes(22), split.GunTime);
        Assert.Null(split.MatTime);
        Assert.True(split.ChipStartMissing);

        var p = Assert.Single(Apply(engine, tracker, ("058000000102", 3, Gun.AddMinutes(45))));
        Assert.True(p.IsValidFinish);
        Assert.Equal(TimeSpan.FromMinutes(45), p.GunTime);
        Assert.Null(p.MatTime);
        Assert.True(p.ChipStartMissing);
        // Sonuç tablosuyla aynı kural.
        var r = engine.GetResult(2)!;
        Assert.Null(r.MatTime);
        Assert.True(r.ChipStartMissing);
    }

    [Fact]
    public void Start_varsa_isaret_yok()
    {
        var (engine, tracker) = Setup(Gun);
        Apply(engine, tracker, ("058000000101", 1, Gun.AddSeconds(5)));
        var p = Assert.Single(Apply(engine, tracker, ("058000000101", 3, Gun.AddMinutes(40))));
        Assert.False(p.ChipStartMissing);
    }

    [Fact]
    public void Gun_verilmeden_finish_gecerli_sayilmaz_gun_verilince_finish_olur()
    {
        var (engine, tracker) = Setup(null);
        var before = Assert.Single(Apply(engine, tracker, ("058000000101", 3, Gun.AddMinutes(40))));
        Assert.False(before.IsValidFinish);
        Assert.Null(before.GunTime);
        Assert.NotEqual(AthleteStatus.Finished, engine.GetResult(1)!.Status);

        engine.UpsertRace(new Race(1, "10K", 1, 10000, 1, Gun, 0));
        var changed = engine.Recalculate();
        var after = Assert.Single(tracker.Update(changed.Select(r => r.AthleteId)));
        Assert.True(after.IsValidFinish);
        Assert.Equal(TimeSpan.FromMinutes(40), after.GunTime);

        // Bir kez gösterilir.
        Assert.Empty(tracker.Update([1]));
    }

    [Fact]
    public void Tur_sayisi_tamamlanmadan_finish_gecerli_degildir()
    {
        var (engine, tracker) = Setup(Gun, laps: 2);
        var lap1 = Assert.Single(Apply(engine, tracker, ("058000000101", 3, Gun.AddMinutes(20))));
        Assert.False(lap1.IsValidFinish);
        var lap2 = Assert.Single(Apply(engine, tracker, ("058000000101", 3, Gun.AddMinutes(41))));
        Assert.True(lap2.IsValidFinish);
        Assert.Equal(TimeSpan.FromMinutes(41), lap2.GunTime);
    }

    [Fact]
    public void Ara_nokta_gecisi_ve_bilgileri_dogru()
    {
        var (engine, tracker) = Setup(Gun);
        Apply(engine, tracker, ("058000000101", 1, Gun.AddSeconds(10)));
        var p = Assert.Single(Apply(engine, tracker, ("058000000101", 2, Gun.AddMinutes(20))));
        Assert.Equal("5 KM", p.PointName);
        Assert.Equal(PointKind.Checkpoint, p.PointKind);
        Assert.Equal("101", p.Bib);
        Assert.Equal("Ayşe Yılmaz", p.Name);
        Assert.Equal("K 30-34", p.Category);
        Assert.Equal("10K", p.RaceName);
        Assert.Equal(Gun.AddMinutes(20), p.PassTime);
        Assert.Equal(TimeSpan.FromMinutes(20), p.GunTime);
        Assert.Equal(TimeSpan.FromMinutes(20) - TimeSpan.FromSeconds(10), p.MatTime);
        Assert.False(p.IsValidFinish);
    }

    [Fact]
    public void Gun_oncesi_finish_okumasi_finish_sayilmaz()
    {
        var (engine, tracker) = Setup(Gun);
        var p = Assert.Single(Apply(engine, tracker, ("058000000101", 3, Gun.AddMinutes(-5))));
        Assert.False(p.IsValidFinish);
        Assert.Null(p.GunTime);
        Assert.Null(p.MatTime);
    }

    [Fact]
    public void Acilista_mevcut_gecisler_sirayla_yuklenir()
    {
        var engine = new RaceEngine(TimeSpan.FromSeconds(60));
        engine.Load(
            [new Race(1, "10K", 1, 10000, 1, Gun, 0)],
            [new TimingPoint(1, "START", PointKind.Start, 1, 0), new TimingPoint(3, "FINISH", PointKind.Finish, 3, 0)],
            [new Athlete(1, "101", "a1", "A", "B", 1, "", "", "K", "", null), new Athlete(2, "102", "a2", "C", "D", 1, "", "", "E", "", null)]);
        engine.ApplyRead("a1", 3, Gun.AddMinutes(41));
        engine.ApplyRead("a2", 3, Gun.AddMinutes(40));
        engine.ApplyRead("a2", 3, Gun.AddMinutes(40).AddSeconds(2));
        engine.Recalculate();
        var tracker = new LivePassTracker(engine);
        var initial = tracker.Initialize(1000);
        Assert.Equal(["102", "101"], initial.Select(p => p.Bib));
        Assert.All(initial, p => Assert.True(p.IsValidFinish));
        Assert.Empty(tracker.Update([1, 2]));
    }
}
