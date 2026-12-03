using Timing.Racing;

namespace Racing.Tests;

/// <summary>Revizyon 10: mesafe kartındaki "geçiş" sayısı — noktadan en az bir kez geçen sporcu sayısı (yalnızca o mesafe).</summary>
public class Revizyon10Tests
{
    private static readonly DateTime Day = new(2026, 12, 6);
    private static DateTime At(int h, int m, double s) => Day.AddHours(h).AddMinutes(m).AddSeconds(s);

    private static Athlete A(int id, int race) =>
        new(id, (100 + id).ToString(), $"0580000001{id:00}", "Ad" + id, "Soyad", race, "TUR", "", "E", "30-34", null);

    [Fact]
    public void Nokta_gecis_sayisi_mesafeye_gore_ve_sporcu_basina_bir_kez_sayilir()
    {
        var e = new RaceEngine(TimeSpan.FromSeconds(30));
        e.Load([new Race(1, "10K", 1, 10000, 1, At(9, 0, 0), 0), new Race(2, "21K", 2, 21097, 1, At(9, 0, 0), 0)],
            [new TimingPoint(1, "Start", PointKind.Start, 1, 0), new TimingPoint(2, "5K", PointKind.Checkpoint, 2, 5000), new TimingPoint(3, "Finish", PointKind.Finish, 3, 0)],
            [A(1, 1), A(2, 1), A(3, 2)]);
        e.ApplyRead(A(1, 1).ChipId, 1, At(9, 0, 5));
        e.ApplyRead(A(1, 1).ChipId, 1, At(9, 0, 6)); // tekrar okuma: yine 1 sporcu
        e.ApplyRead(A(2, 1).ChipId, 1, At(9, 0, 7));
        e.ApplyRead(A(1, 1).ChipId, 2, At(9, 25, 0));
        e.ApplyRead(A(3, 2).ChipId, 2, At(9, 22, 0)); // başka mesafe
        e.Recalculate();

        var tenK = e.CountAthletesAtPoints(1);
        Assert.Equal(2, tenK.GetValueOrDefault(1));
        Assert.Equal(1, tenK.GetValueOrDefault(2));
        Assert.Equal(0, tenK.GetValueOrDefault(3));
        Assert.Equal(1, e.CountAthletesAtPoints(2).GetValueOrDefault(2));
        Assert.DoesNotContain(e.CountAthletesAtPoints(99), kv => kv.Value > 0);
    }
}