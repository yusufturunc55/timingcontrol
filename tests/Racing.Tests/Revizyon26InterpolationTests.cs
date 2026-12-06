using Timing.Racing;

namespace Racing.Tests;

/// <summary>
/// Revizyon 26: eksik ara nokta (TP) geçişinin doğrusal tahmini. Tahmini = Önceki + (Sonraki − Önceki) × (EksikM − ÖncekiM) / (SonrakiM − ÖncekiM).
/// Start / Finish tahmin edilmez; yetersiz veri, metre eksikliği, sıra hatası, güvenilmez saat ve kesinti aralığı dışı → "hesaplanamadı".
/// Motor tarafı: <see cref="AthleteResult.CourseTimes"/> yalnızca gerçek geçişleri taşır.
/// </summary>
public class Revizyon26InterpolationTests
{
    private static readonly DateTime Day = new(2026, 12, 6);
    private static DateTime At(int h, int m, double s = 0) => Day.AddHours(h).AddMinutes(m).AddSeconds(s);

    private static CourseSlot S(int id, string name, PointKind kind, int metres, DateTime? real) => new(id, name, kind, metres, real);

    /// <summary>Kullanıcının örneği: CP1 5000 m 00:25:00, CP3 15000 m 01:20:00 → CP2 10000 m 00:52:30.</summary>
    [Fact]
    public void CP2_ornegi_00_52_30()
    {
        var start = At(9, 0);
        var slots = new[]
        {
            S(1, "Start", PointKind.Start, 0, start),
            S(2, "CP1", PointKind.Checkpoint, 5000, start.AddMinutes(25)),
            S(3, "CP2", PointKind.Checkpoint, 10000, null),
            S(4, "CP3", PointKind.Checkpoint, 15000, start.AddMinutes(80)),
            S(5, "Finish", PointKind.Finish, 21097, null),
        };
        var r = PassInterpolator.Estimate(slots, 2);
        Assert.True(r.Ok, r.Reason);
        Assert.Equal(start + new TimeSpan(0, 52, 30), r.Time);
        Assert.Equal(1, r.PrevIndex);
        Assert.Equal(3, r.NextIndex);
    }

    [Fact]
    public void Esit_olmayan_mesafeler_metre_oraniyla()
    {
        var slots = new[]
        {
            S(1, "CP1", PointKind.Checkpoint, 3000, At(9, 15)),
            S(2, "CP2", PointKind.Checkpoint, 4000, null),
            S(3, "CP3", PointKind.Checkpoint, 10000, At(10, 0)),
        };
        var r = PassInterpolator.Estimate(slots, 1);
        Assert.True(r.Ok);
        // 45 dk × 1000 / 7000 = 6 dk 25,714 sn
        Assert.Equal(At(9, 15).AddTicks((long)Math.Round(45m * 60 * TimeSpan.TicksPerSecond * 1000 / 7000, MidpointRounding.AwayFromZero)), r.Time);
        // Aynı girdi her zaman aynı sonuç (deterministik).
        Assert.Equal(r.Time, PassInterpolator.Estimate(slots, 1).Time);
    }

    [Fact]
    public void Onceki_de_eksikse_en_yakin_gercek_gecis_Start_kullanilir()
    {
        var slots = new[]
        {
            S(1, "Start", PointKind.Start, 0, At(9, 0)),
            S(2, "CP1", PointKind.Checkpoint, 5000, null),
            S(3, "CP2", PointKind.Checkpoint, 10000, null),
            S(4, "Finish", PointKind.Finish, 20000, At(10, 40)),
        };
        var r = PassInterpolator.Estimate(slots, 2);
        Assert.True(r.Ok);
        Assert.Equal(0, r.PrevIndex);
        Assert.Equal(3, r.NextIndex);
        Assert.Equal(At(9, 50), r.Time);
    }

    [Fact]
    public void Yetersiz_veri_hesaplanamadi()
    {
        var noNext = new[] { S(1, "CP1", PointKind.Checkpoint, 5000, At(9, 25)), S(2, "CP2", PointKind.Checkpoint, 10000, null), S(3, "Finish", PointKind.Finish, 15000, null) };
        Assert.False(PassInterpolator.Estimate(noNext, 1).Ok);
        Assert.Contains("Sonraki", PassInterpolator.Estimate(noNext, 1).Reason);
        var noPrev = new[] { S(1, "Start", PointKind.Start, 0, null), S(2, "CP2", PointKind.Checkpoint, 10000, null), S(3, "Finish", PointKind.Finish, 15000, At(10, 0)) };
        var r = PassInterpolator.Estimate(noPrev, 1);
        Assert.False(r.Ok);
        Assert.Null(r.Time);
        Assert.Contains("Önceki", r.Reason);
    }

    [Fact]
    public void Metre_eksikse_hesaplanamadi()
    {
        var slots = new[]
        {
            S(1, "CP1", PointKind.Checkpoint, 5000, At(9, 25)),
            S(2, "CP2", PointKind.Checkpoint, 0, null),
            S(3, "CP3", PointKind.Checkpoint, 15000, At(10, 20)),
        };
        Assert.False(PassInterpolator.Estimate(slots, 1).Ok);
        slots[0] = S(1, "CP1", PointKind.Checkpoint, 0, At(9, 25));
        slots[1] = S(2, "CP2", PointKind.Checkpoint, 10000, null);
        Assert.False(PassInterpolator.Estimate(slots, 1).Ok);
    }

    [Fact]
    public void Start_ve_Finish_tahmin_edilmez()
    {
        var slots = new[]
        {
            S(1, "Start", PointKind.Start, 0, null),
            S(2, "CP1", PointKind.Checkpoint, 5000, At(9, 25)),
            S(3, "Finish", PointKind.Finish, 10000, null),
        };
        Assert.Contains("Start", PassInterpolator.Estimate(slots, 0).Reason);
        Assert.Contains("Finish", PassInterpolator.Estimate(slots, 2).Reason);
        Assert.False(PassInterpolator.Estimate(slots, 0).Ok);
        Assert.False(PassInterpolator.Estimate(slots, 2).Ok);
    }

    [Fact]
    public void Sira_hatasi_ve_guvenilmez_saat_hesaplanamadi()
    {
        var badMetres = new[]
        {
            S(1, "CP1", PointKind.Checkpoint, 12000, At(9, 25)),
            S(2, "CP2", PointKind.Checkpoint, 10000, null),
            S(3, "CP3", PointKind.Checkpoint, 15000, At(10, 20)),
        };
        Assert.Contains("Metre sırası", PassInterpolator.Estimate(badMetres, 1).Reason);
        var badTime = new[]
        {
            S(1, "CP1", PointKind.Checkpoint, 5000, At(10, 25)),
            S(2, "CP2", PointKind.Checkpoint, 10000, null),
            S(3, "CP3", PointKind.Checkpoint, 15000, At(10, 20)),
        };
        Assert.Contains("Zaman sırası", PassInterpolator.Estimate(badTime, 1).Reason);
        var ok = new[]
        {
            S(1, "CP1", PointKind.Checkpoint, 5000, At(9, 25)),
            S(2, "CP2", PointKind.Checkpoint, 10000, null),
            S(3, "CP3", PointKind.Checkpoint, 15000, At(10, 20)),
        };
        var r = PassInterpolator.Estimate(ok, 1, new HashSet<int> { 3 });
        Assert.False(r.Ok);
        Assert.Contains("saati güvenilir değil", r.Reason);
        Assert.True(PassInterpolator.Estimate(ok, 1, new HashSet<int> { 99 }).Ok);
    }

    [Fact]
    public void Kesinti_araligi_disinda_tahmin_uretilmez()
    {
        var slots = new[]
        {
            S(1, "CP1", PointKind.Checkpoint, 5000, At(9, 25)),
            S(2, "CP2", PointKind.Checkpoint, 10000, null),
            S(3, "CP3", PointKind.Checkpoint, 15000, At(10, 20)),
        };
        Assert.True(PassInterpolator.Estimate(slots, 1, null, (At(9, 40), At(10, 0))).Ok);   // 09:52:30 aralıkta
        var r = PassInterpolator.Estimate(slots, 1, null, (At(9, 0), At(9, 45)));
        Assert.False(r.Ok);
        Assert.Contains("kesinti aralığının", r.Reason);
    }

    [Fact]
    public void Gercek_gecis_varsa_tahmin_gerekmez()
    {
        var slots = new[]
        {
            S(1, "CP1", PointKind.Checkpoint, 5000, At(9, 25)),
            S(2, "CP2", PointKind.Checkpoint, 10000, At(9, 50)),
            S(3, "CP3", PointKind.Checkpoint, 15000, At(10, 20)),
        };
        Assert.False(PassInterpolator.Estimate(slots, 1).Ok);
    }

    [Fact]
    public void Motor_CourseTimes_yalnizca_gercek_gecisleri_parkur_sirasiyla_tasir()
    {
        var points = new TimingPoint[]
        {
            new(1, "Start", PointKind.Start, 1, 0),
            new(2, "CP1", PointKind.Checkpoint, 2, 5000),
            new(3, "CP2", PointKind.Checkpoint, 3, 10000),
            new(4, "CP3", PointKind.Checkpoint, 4, 15000),
            new(5, "Finish", PointKind.Finish, 5, 0),
        };
        var race = new Race(1, "21K", 1, 21097, 1, At(9, 0), 0);
        var e = new RaceEngine(TimeSpan.FromSeconds(30));
        e.Load([race], points, [new Athlete(1, "125", "058000000125", "Ad", "Soyad", 1, "TUR", "", "E", "30-34", null)]);
        e.ApplyRead("058000000125", 1, At(9, 0, 10));
        e.ApplyRead("058000000125", 2, At(9, 25));
        e.ApplyRead("058000000125", 4, At(10, 20));
        e.ApplyRead("058000000125", 5, At(10, 50));
        e.Recalculate();
        var r = e.GetResult(1)!;
        Assert.NotNull(r.CourseTimes);
        Assert.Equal([At(9, 0, 10), At(9, 25), null, At(10, 20), At(10, 50)], r.CourseTimes!);
        Assert.Equal(r.CoursePasses!.Length, r.CourseTimes!.Length);
    }
}
