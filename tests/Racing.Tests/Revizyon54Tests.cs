using Timing.Racing;

namespace Racing.Tests;

/// <summary>
/// Revizyon 54: ortak Start / Finish (ayrı Start noktası YOK) parkur sayaçları — start geçişi Finish noktasının sayısına eklenmez, Start ayrı sayılır
/// (sol panel mesafe kartı, Mesafe Düzenle ile aynı satırlar). Eski <c>CountAthletesAtPoints</c> davranışı değişmedi.
/// </summary>
public class Revizyon54Tests
{
    private static readonly DateTime Day = new(2027, 5, 9);
    private static DateTime At(int h, int m, double s = 0) => Day.AddHours(h).AddMinutes(m).AddSeconds(s);

    private const int K5 = 3, Finish = 4;

    private static readonly TimingPoint[] Points =
    [
        new(K5, "TP 5000", PointKind.Checkpoint, 3, 5000),
        new(Finish, "Finish", PointKind.Finish, 4, 0),
    ];

    private static readonly Athlete A = new(1, "101", "058000000101", "Ad", "Soyad", 1, "TUR", "", "E", "30-34", null);
    private static readonly Athlete B = new(2, "102", "058000000102", "Ad", "Soyad", 1, "TUR", "", "K", "30-34", null);

    private static RaceEngine SharedEngine()
    {
        var race = new Race(1, "10K", 1, 10000, 1, At(9, 0), 600, 0, Layout: StartFinishLayout.Shared);
        var e = new RaceEngine(TimeSpan.FromSeconds(30));
        e.Load([race], Points, [A, B]);
        e.SetCourses(new Dictionary<int, IReadOnlyList<int>> { [race.Id] = [K5, Finish] });
        return e;
    }

    [Fact]
    public void Ortak_halida_start_finishten_ayri_sayilir()
    {
        var e = SharedEngine();
        // A: start + TP + finish; B: yalnızca start (henüz finiş yok).
        e.ApplyRead(A.ChipId, Finish, At(9, 0, 20));
        e.ApplyRead(A.ChipId, K5, At(9, 24));
        e.ApplyRead(A.ChipId, Finish, At(9, 50));
        e.ApplyRead(B.ChipId, Finish, At(9, 0, 40));
        e.Recalculate();

        var (starts, points) = e.CountAthletesAtCourse(1);
        Assert.Equal(2, starts);
        Assert.Equal(1, points.GetValueOrDefault(K5));
        Assert.Equal(1, points.GetValueOrDefault(Finish));   // önceden start geçişleri de buraya ekleniyordu (3)

        // Start yuvası motorda var; Mat Time A için start halısından.
        Assert.Equal(PointKind.Start, e.GetCourseSlots(1)[0].Role);
        Assert.Equal(TimeSpan.FromMinutes(50) - TimeSpan.FromSeconds(20), e.GetResult(A.Id)!.MatTime);
    }

    [Fact]
    public void Eski_nokta_sayaci_degismedi()
    {
        var e = SharedEngine();
        e.ApplyRead(A.ChipId, Finish, At(9, 0, 20));
        e.ApplyRead(A.ChipId, Finish, At(9, 50));
        e.Recalculate();
        // Geriye dönük: CountAthletesAtPoints ortak halıda start'ı Finish noktasına yazmaya devam eder (eski çağıranlar için).
        Assert.Equal(2, e.CountAthletesAtPoints(1).GetValueOrDefault(Finish));
        Assert.Equal(1, e.CountAthletesAtCourse(1).Points.GetValueOrDefault(Finish));
    }
}
