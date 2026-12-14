using Timing.Racing;

namespace Racing.Tests;

/// <summary>
/// Revizyon 85: sonuç ekranındaki START, ara kontrol noktaları ve FINISH HER ZAMAN resmi yarış başlangıcından (Gun). START = halı geçişi − resmi start
/// (herkese 00:00:00 DEĞİL), ara nokta / FINISH = geçiş − resmi start, milisaniye korunur, geçiş yoksa boş; mesafenin eski "Mat" ayarı yok sayılır;
/// Gun Time / Mat Time / sıralama değişmez; her mesafe kendi resmi startını kullanır. Örnek: resmi start 16:00:00.
/// </summary>
public class Revizyon85GunReferansTests
{
    private static readonly DateTime Day = new(2026, 12, 14);
    private static DateTime At(int h, int m, double s = 0) => Day.AddHours(h).AddMinutes(m).AddTicks((long)Math.Round(s * TimeSpan.TicksPerSecond));
    private const int Start = 1, K5 = 2, Finish = 3;

    private static readonly TimingPoint[] Points =
    [
        new(Start, "Start", PointKind.Start, 1, 0),
        new(K5, "5K", PointKind.Checkpoint, 2, 5000),
        new(Finish, "Finish", PointKind.Finish, 3, 0),
    ];

    private static Athlete Runner(int id, int raceId = 1) => new(id, id.ToString(), "0580000001" + id.ToString("00"), "Ad", "Soyad" + id, raceId, "TUR", "", "E", "30-34", null);

    private static RaceEngine Run(SplitBase origin, LapType type = LapType.Cumulative)
    {
        var race = new Race(1, "10K", 1, 10000, 1, At(16, 0), 0, 0, type, origin, 0, 0);
        var other = new Race(2, "5K", 2, 5000, 1, At(16, 10), 0);   // kendi resmi startı 16:10
        var e = new RaceEngine(TimeSpan.FromSeconds(5));
        e.Load([race, other], Points, [Runner(1), Runner(2), Runner(3), Runner(4), Runner(5, 2)]);
        e.ApplyRead(Runner(1).ChipId, Start, At(16, 0, 1));
        e.ApplyRead(Runner(2).ChipId, Start, At(16, 0, 2));
        e.ApplyRead(Runner(3).ChipId, Start, At(16, 0, 15));
        e.ApplyRead(Runner(1).ChipId, K5, At(16, 20, 30.456));
        e.ApplyRead(Runner(1).ChipId, Finish, At(16, 41, 7.89));
        e.ApplyRead(Runner(2).ChipId, Finish, At(16, 42, 0));
        // 4: start halısı okuması yok, yalnızca finish.
        e.ApplyRead(Runner(4).ChipId, Finish, At(16, 45, 0));
        e.ApplyRead(Runner(5, 2).ChipId, Start, At(16, 10, 3));
        e.Recalculate();
        return e;
    }

    [Theory]
    [InlineData(SplitBase.Gun)]
    [InlineData(SplitBase.Mat)]   // eski ayar yok sayılır
    public void Start_ara_nokta_ve_finish_resmi_starttan_milisaniye_korunur(SplitBase origin)
    {
        var e = Run(origin);
        // START: herkese 00:00:00 değil, halı geçişi − resmi start.
        Assert.Equal(TimeSpan.FromSeconds(1), e.GetResult(1)!.CoursePasses![0]);
        Assert.Equal(TimeSpan.FromSeconds(2), e.GetResult(2)!.CoursePasses![0]);
        Assert.Equal(TimeSpan.FromSeconds(15), e.GetResult(3)!.CoursePasses![0]);
        var r1 = e.GetResult(1)!;
        Assert.Equal(new TimeSpan(0, 0, 20, 30, 456), r1.CoursePasses![1]);   // 5K
        Assert.Equal(new TimeSpan(0, 0, 41, 7, 890), r1.CoursePasses![2]);    // FINISH
        Assert.Equal(r1.GunTime, r1.CoursePasses![2]);                        // FINISH = Gun Time
        Assert.Equal(new TimeSpan(0, 0, 41, 6, 890), r1.MatTime);             // Mat Time = finish − halı (değişmez)
        Assert.Equal(new TimeSpan(0, 0, 20, 30, 456), r1.CourseSplits![1]);   // resmi çıktı dizisi aynı referans
        // Geçiş yoksa boş; start halısı okuması olmayanın ara / finish dereceleri yine resmi starttan.
        Assert.Null(e.GetResult(2)!.CoursePasses![1]);
        var r4 = e.GetResult(4)!;
        Assert.Null(r4.CoursePasses![0]);
        Assert.Equal(TimeSpan.FromMinutes(45), r4.CoursePasses![2]);
        Assert.Null(r4.MatTime);
        // Her mesafe kendi resmi startı: 5K 16:10 → START 00:00:03.
        Assert.Equal(TimeSpan.FromSeconds(3), e.GetResult(5)!.CoursePasses![0]);
    }

    [Fact]
    public void Eski_mat_ayari_gun_time_mat_time_ve_siralamayi_degistirmez()
    {
        var gun = Run(SplitBase.Gun);
        var mat = Run(SplitBase.Mat);
        foreach (int id in new[] { 1, 2, 3, 4, 5 })
        {
            var a = gun.GetResult(id)!;
            var b = mat.GetResult(id)!;
            Assert.Equal((a.Status, a.GunTime, a.MatTime, a.OverallRank, a.CategoryRank), (b.Status, b.GunTime, b.MatTime, b.OverallRank, b.CategoryRank));
            Assert.Equal(a.CoursePasses!, b.CoursePasses!);
        }
    }
}
