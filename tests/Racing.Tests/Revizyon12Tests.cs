using Timing.Racing;

namespace Racing.Tests;

/// <summary>
/// Revizyon 12: mesafe kartındaki TP sayaçları yalnızca GEÇERLİ geçişleri sayar (sonuç hesabıyla aynı kurallar);
/// tekrar okumalar sayıyı artırmaz, her sporcu bir noktada bir kez sayılır. (Simülasyon verisiyle.)
/// </summary>
public class Revizyon12Tests
{
    private static readonly DateTime Day = new(2026, 12, 6);
    private static DateTime At(int h, int m, double s) => Day.AddHours(h).AddMinutes(m).AddSeconds(s);
    private const int Start = 1, Tp = 2, Finish = 3;

    private static readonly TimingPoint[] Points =
    [
        new(Start, "Start", PointKind.Start, 1, 0),
        new(Tp, "5K", PointKind.Checkpoint, 2, 5000),
        new(Finish, "Finish", PointKind.Finish, 3, 0),
    ];

    private static Athlete A(int id) => new(id, (100 + id).ToString(), $"0580000002{id:00}", "Ad" + id, "Soyad", 1, "TUR", "", "E", "30-34", null);

    private static RaceEngine Engine(DateTime? gun, int laps, params Athlete[] athletes)
    {
        var e = new RaceEngine(TimeSpan.FromSeconds(30));
        e.Load([new Race(1, "10K", 1, 10000, laps, gun, 0)], Points, athletes);
        return e;
    }

    [Fact]
    public void Start_TP_Finish_sayaclari_gecerli_gecisleri_sporcu_basina_bir_kez_sayar()
    {
        var e = Engine(At(9, 0, 0), 1, A(1), A(2), A(3), A(4));
        e.ApplyRead(A(1).ChipId, Start, At(9, 0, 4));
        e.ApplyRead(A(1).ChipId, Start, At(9, 0, 4.5));   // tekrar okuma
        e.ApplyRead(A(1).ChipId, Start, At(9, 2, 0));     // cooldown sonrası yine start matı
        e.ApplyRead(A(2).ChipId, Start, At(8, 40, 0));    // starttan çok önce (ısınma) → geçerli start değil
        e.ApplyRead(A(3).ChipId, Start, At(9, 0, 9));
        e.ApplyRead(A(1).ChipId, Tp, At(9, 25, 0));
        e.ApplyRead(A(1).ChipId, Tp, At(9, 25, 1));       // tekrar okuma
        e.ApplyRead(A(4).ChipId, Tp, At(8, 59, 0));       // resmi starttan önce → ara süre değil
        e.ApplyRead(A(1).ChipId, Finish, At(9, 50, 0));
        e.ApplyRead(A(3).ChipId, Finish, At(9, 51, 0));
        e.ApplyRead(A(3).ChipId, Finish, At(9, 52, 0));   // ikinci finish okuması
        e.Recalculate();

        var c = e.CountAthletesAtPoints(1);
        Assert.Equal(2, c.GetValueOrDefault(Start));
        Assert.Equal(1, c.GetValueOrDefault(Tp));
        Assert.Equal(2, c.GetValueOrDefault(Finish));
        Assert.Equal(e.GetSummary(1).Finished, c.GetValueOrDefault(Finish));
    }

    [Fact]
    public void Tur_tamamlanmadan_finish_sayilmaz_resmi_start_yoksa_gecerli_gecis_yoktur()
    {
        var e = Engine(At(9, 0, 0), 2, A(1));
        e.ApplyRead(A(1).ChipId, Finish, At(9, 20, 0)); // 2 turdan ilki
        e.Recalculate();
        Assert.Equal(0, e.CountAthletesAtPoints(1).GetValueOrDefault(Finish));
        e.ApplyRead(A(1).ChipId, Finish, At(9, 41, 0));
        e.Recalculate();
        Assert.Equal(1, e.CountAthletesAtPoints(1).GetValueOrDefault(Finish));

        var noGun = Engine(null, 1, A(2));
        noGun.ApplyRead(A(2).ChipId, Start, At(9, 0, 5));
        noGun.ApplyRead(A(2).ChipId, Finish, At(9, 40, 0));
        noGun.Recalculate();
        Assert.DoesNotContain(noGun.CountAthletesAtPoints(1), kv => kv.Value > 0);
    }

    [Fact]
    public void Sonradan_eklenen_okumalar_sayaca_yansir()
    {
        var e = Engine(At(9, 0, 0), 1, A(1), A(2));
        e.ApplyRead(A(1).ChipId, Tp, At(9, 24, 0));
        e.Recalculate();
        Assert.Equal(1, e.CountAthletesAtPoints(1).GetValueOrDefault(Tp));
        // Ör. çevrimdışı tutulan ara nokta kayıtları sonradan işlenir.
        e.ApplyRead(A(2).ChipId, Tp, At(9, 26, 0));
        e.Recalculate();
        Assert.Equal(2, e.CountAthletesAtPoints(1).GetValueOrDefault(Tp));
    }
}
