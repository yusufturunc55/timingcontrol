using Timing.Racing;

namespace Racing.Tests;

/// <summary>
/// Revizyon 27: Geçiş Süreleri her sporcunun kendi mesafesinin parkuruna göre. 5K, 10K ve Marathon aynı yarışta; her mesafenin
/// farklı noktaları var. Başka mesafenin noktasındaki okuma sporcunun geçiş dizisini uzatmaz / kısaltmaz; eksik geçiş kendi yerinde boş.
/// Parkuru kaydedilmemiş mesafede ara nokta yalnızca km'si mesafeden kısaysa parkura dahildir.
/// </summary>
public class Revizyon27Tests
{
    private static readonly DateTime Day = new(2026, 12, 6);
    private static DateTime At(int h, int m, double s = 0) => Day.AddHours(h).AddMinutes(m).AddSeconds(s);
    private static TimeSpan T(int h, int m, double s = 0) => new TimeSpan(h, m, 0) + TimeSpan.FromSeconds(s);

    // Nokta numaraları: 1 Start · 2 "5K" (10K parkuru) · 3..11 Marathon ara noktaları · 12 Finish
    private const int Start = 1, K10Tp = 2, M5 = 3, M10 = 4, M15 = 5, M20 = 6, Hm = 7, M25 = 8, M30 = 9, M35 = 10, M40 = 11, Finish = 12;

    private static readonly TimingPoint[] Points =
    [
        new(Start, "Start", PointKind.Start, 1, 0),
        new(K10Tp, "5K", PointKind.Checkpoint, 2, 5000),
        new(M5, "5K", PointKind.Checkpoint, 3, 5000),
        new(M10, "10K", PointKind.Checkpoint, 4, 10000),
        new(M15, "15K", PointKind.Checkpoint, 5, 15000),
        new(M20, "20K", PointKind.Checkpoint, 6, 20000),
        new(Hm, "HM", PointKind.Checkpoint, 7, 21097),
        new(M25, "25K", PointKind.Checkpoint, 8, 25000),
        new(M30, "30K", PointKind.Checkpoint, 9, 30000),
        new(M35, "35K", PointKind.Checkpoint, 10, 35000),
        new(M40, "40K", PointKind.Checkpoint, 11, 40000),
        new(Finish, "Finish", PointKind.Finish, 12, 0),
    ];

    private static readonly Race Race5 = new(1, "5K", 1, 5000, 1, At(9, 0), 0);
    private static readonly Race Race10 = new(2, "10K", 2, 10000, 1, At(9, 0), 0);
    private static readonly Race RaceM = new(3, "Marathon", 3, 42195, 1, At(9, 0), 0);

    private static Athlete A(int id, int race) => new(id, id.ToString(), $"0580000{id:00000}", "Ad" + id, "Soyad", race, "TUR", "", "K", "30-34", null);

    private static void Run(RaceEngine e, int id, params (int Point, DateTime Time)[] reads)
    {
        foreach (var (p, t) in reads) e.ApplyRead($"0580000{id:00000}", p, t);
    }

    private static RaceEngine Engine(bool savedCourses = true)
    {
        var e = new RaceEngine(TimeSpan.FromSeconds(30));
        e.Load([Race5, Race10, RaceM], Points, [A(1, 1), A(2, 2), A(3, 3), A(4, 3), A(5, 2)]);
        if (savedCourses)
        {
            e.SetCourses(new Dictionary<int, IReadOnlyList<int>>
            {
                [1] = [Start, Finish],
                [2] = [Start, K10Tp, Finish],
                [3] = [Start, M5, M10, M15, M20, Hm, M25, M30, M35, M40, Finish],
            });
        }
        // 1 (5K): Start, Finish + başka mesafelerin 5K noktalarında okuma (aynı parkur yolu)
        Run(e, 1, (Start, At(9, 0, 30)), (M5, At(9, 20)), (K10Tp, At(9, 20)), (Finish, At(9, 25)));
        // 2 (10K): Start, 5K, Finish + Marathon 10K / 15K noktalarında okuma
        Run(e, 2, (Start, At(9, 0, 20)), (K10Tp, At(9, 24)), (M10, At(9, 48)), (M15, At(9, 49)), (Finish, At(9, 50)));
        // 3 (Marathon): 15K ve HM okuması yok (eksik), diğerleri var
        Run(e, 3, (Start, At(9, 1)), (M5, At(9, 20)), (M10, At(9, 40)), (M20, At(10, 20)), (M25, At(10, 45)),
            (M30, At(11, 5)), (M35, At(11, 25)), (M40, At(11, 45)), (Finish, At(11, 55)));
        // 4 (Marathon): koşuyor — Start, 5K
        Run(e, 4, (Start, At(9, 1, 30)), (M5, At(9, 22)));
        // 5 (10K): start halısı okuması yok, bitirdi
        Run(e, 5, (K10Tp, At(9, 26)), (Finish, At(9, 52)));
        e.Recalculate();
        return e;
    }

    private static string[] Names(RaceEngine e, int raceId) => [.. e.GetCourseLayout(raceId).Select(p => p.Name)];

    [Fact]
    public void Her_mesafenin_Gecis_Sureleri_yalnizca_kendi_parkur_noktalari()
    {
        var e = Engine();
        Assert.Equal(["Start", "Finish"], Names(e, 1));
        Assert.Equal(["Start", "5K", "Finish"], Names(e, 2));
        Assert.Equal(["Start", "5K", "10K", "15K", "20K", "HM", "25K", "30K", "35K", "40K", "Finish"], Names(e, 3));

        // 5K sporcusu: başka mesafelerin 5K noktalarındaki okumalar diziyi uzatmaz.
        var r1 = e.GetResult(1)!;
        Assert.Equal<TimeSpan?>([T(0, 0, 30), T(0, 25)], r1.CoursePasses!);
        // 10K sporcusu: Marathon 10K / 15K okumaları eklenmez; yalnızca Start, 5K, Finish.
        var r2 = e.GetResult(2)!;
        Assert.Equal<TimeSpan?>([T(0, 0, 20), T(0, 24), T(0, 50)], r2.CoursePasses!);
        Assert.Equal(T(0, 50), r2.GunTime);
    }

    [Fact]
    public void Eksik_gecis_kendi_yerinde_bos_sonrakiler_kaymaz()
    {
        var e = Engine();
        var r3 = e.GetResult(3)!.CoursePasses!;
        Assert.Equal(11, r3.Length);
        Assert.Equal<TimeSpan?>([T(0, 1), T(0, 20), T(0, 40), null, T(1, 20), null, T(1, 45), T(2, 5), T(2, 25), T(2, 45), T(2, 55)], r3);
        var r4 = e.GetResult(4)!.CoursePasses!;
        Assert.Equal(11, r4.Length);                                       // koşan sporcu: dizi parkur uzunluğunda
        Assert.Equal<TimeSpan?>([T(0, 1, 30), T(0, 22)], r4[..2]);
        Assert.All(r4[2..], v => Assert.Null(v));
        var r5 = e.GetResult(5)!.CoursePasses!;
        Assert.Equal<TimeSpan?>([null, T(0, 26), T(0, 52)], r5);            // start yok: ilk yer boş, sonrakiler yerinde
    }

    [Fact]
    public void Parkuru_kaydedilmemis_mesafe_km_ile_kendi_noktalarini_kullanir()
    {
        var e = Engine(savedCourses: false);
        // Varsayılan parkur: km'si mesafeden kısa ara noktalar. 5K: yok · 10K: iki "5K" noktası · Marathon: tüm ara noktalar.
        Assert.Equal(["Start", "Finish"], Names(e, 1));
        Assert.Equal(["Start", "5K", "5K", "Finish"], Names(e, 2));
        Assert.Equal(12, Names(e, 3).Length);
        var r2 = e.GetResult(2)!;
        Assert.Equal(4, r2.CoursePasses!.Length);
        Assert.Equal(T(0, 50), r2.GunTime);                                // resmi süre değişmez
        Assert.Null(r2.Splits[Array.FindIndex(e.Checkpoints.ToArray(), p => p.Id == M15)]);   // 15K okuması 10K sporcusuna ara süre üretmez
        Assert.Equal(T(0, 25), e.GetResult(1)!.GunTime);
        Assert.Equal(2, e.GetResult(1)!.CoursePasses!.Length);
    }

    [Fact]
    public void Varsayilan_parkur_kurali_bilinmeyen_km_ve_uzunlukta_noktayi_birakir()
    {
        var tp = new TimingPoint(5, "CP", PointKind.Checkpoint, 2, 15000);
        Assert.False(RaceEngine.InDefaultCourse(tp, 10000));
        Assert.False(RaceEngine.InDefaultCourse(tp with { DistanceM = 10000 }, 10000));   // mesafe sonundaki nokta Finish'tir
        Assert.True(RaceEngine.InDefaultCourse(tp with { DistanceM = 5000 }, 10000));
        Assert.True(RaceEngine.InDefaultCourse(tp, 0));                                  // mesafe uzunluğu bilinmiyor
        Assert.True(RaceEngine.InDefaultCourse(tp with { DistanceM = 0 }, 10000));        // noktanın km'si bilinmiyor
        Assert.True(RaceEngine.InDefaultCourse(new TimingPoint(1, "Start", PointKind.Start, 1, 0), 5000));
        Assert.True(RaceEngine.InDefaultCourse(new TimingPoint(9, "Finish", PointKind.Finish, 9, 0), 5000));
    }

    [Fact]
    public void Mesafe_uzunlugu_degisince_varsayilan_parkur_yenilenir()
    {
        var e = Engine(savedCourses: false);
        Assert.Equal(4, Names(e, 2).Length);
        e.UpsertRace(Race10 with { DistanceM = 21097 });
        e.Recalculate();
        Assert.Equal(["Start", "5K", "5K", "10K", "15K", "20K", "Finish"], Names(e, 2));
        Assert.Equal(7, e.GetResult(2)!.CoursePasses!.Length);
    }

    [Fact]
    public void Mat_Time_siralamasinda_sira_numarasi_en_iyi_sureden_baslar_suresizler_altta()
    {
        var e = Engine();
        var layouts = new[] { Race5, Race10, RaceM }.ToDictionary(r => r.Id, r => (Race: r, Layout: (IReadOnlyList<PointKind>)[.. e.GetCourseLayout(r.Id).Select(p => p.Kind)]));
        var rows = Enumerable.Range(1, 5).Select(id => (Id: id, R: e.GetResult(id)!)).ToList();
        ResultSortKey Key((int Id, AthleteResult R) x)
        {
            var a = A(x.Id, new[] { 1, 2, 3, 3, 2 }[x.Id - 1]);
            var (race, layout) = layouts[a.RaceId];
            return ResultOrdering.KeyOf(a, x.R, race, layout);
        }
        // Süzgeç: 10K + Marathon (5K hariç) → sıra 1'den
        var filtered = rows.Where(x => x.Id != 1).ToList();
        var sorted = ResultOrdering.Sort(filtered, Key, ResultSortMode.OnMatResult).ToList();
        var rank = sorted.Select((x, i) => (x.Id, Rank: i + 1)).ToDictionary(x => x.Id, x => x.Rank);
        Assert.Equal(1, rank[2]);   // 10K Mat 0:49:40
        Assert.Equal(2, rank[3]);   // Marathon Mat 2:54:00
        Assert.True(rank[5] > rank[3] && rank[4] > rank[3]);   // Mat Time'ı olmayanlar (start yok / koşuyor) altta
        Assert.Equal(sorted.Count, rank.Values.Max());
    }
}
