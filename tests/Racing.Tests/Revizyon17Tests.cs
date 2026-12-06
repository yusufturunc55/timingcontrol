using Timing.Racing;

namespace Racing.Tests;

/// <summary>Revizyon 17: LapCalculator'ın parkur sırasıyla Geçiş Süreleri dizisi (Course).</summary>
public class Revizyon17Tests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);
    private static readonly Race Race = new(1, "10K", 1, 10000, 1, Gun, 0);
    private static readonly CourseStop[] Stops = [new(0, false), new(1, false), CourseStop.Finish];

    [Fact]
    public void Resmi_start_yokken_dizi_parkur_uzunlugunda_ve_bos()
    {
        var v = LapCalculator.Compute(Race, null, null, [null, null], null, [], Stops, courseHasStart: true);
        Assert.Equal(4, v.Course!.Length);
        Assert.All(v.Course, x => Assert.Null(x));
    }

    [Fact]
    public void Cumulative_Start_olmadan_ve_eksik_TP_kendi_yerinde()
    {
        var v = LapCalculator.Compute(Race, Gun, null, [null, Gun.AddMinutes(30)], Gun.AddMinutes(50), [TimeSpan.FromMinutes(50)], Stops);
        Assert.Equal<TimeSpan?>([null, TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(50)], v.Course!);
    }

    [Fact]
    public void Lap_Time_onceki_noktadan_ve_Start_resmi_starttan()
    {
        var race = Race with { LapType = LapType.LapTime };
        var v = LapCalculator.Compute(race, Gun, Gun.AddSeconds(40), [Gun.AddMinutes(25), Gun.AddMinutes(49)], Gun.AddMinutes(73),
            [TimeSpan.FromMinutes(73)], Stops, courseHasStart: true);
        Assert.Equal<TimeSpan?>([TimeSpan.FromSeconds(40), TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(24), TimeSpan.FromMinutes(24)], v.Course!);
        Assert.Equal(TimeSpan.FromMinutes(25) - TimeSpan.FromSeconds(40), v.FirstLap); // F.Lap değişmedi
    }
}
