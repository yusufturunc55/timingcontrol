using Timing.Racing;

namespace Racing.Tests;

/// <summary>
/// Revizyon 24: sonuç tablosu sıralama seçenekleri (Göğüs No, Gun Time, Mat Time, Uyarılar, Eksik Kontrol Noktaları,
/// En Hızlı Etap). Sıralama yalnızca okur: sonuçlar, Gun / Mat Time, F.Lap ve Geçiş Süreleri değişmez.
/// Parkur: Start, CP1, CP2, Finish; resmi start 09:00; Max Lap Time 1 saat (aşan etap ⚠).
/// </summary>
public class Revizyon24Tests
{
    private static readonly DateTime Day = new(2026, 12, 6);
    private static DateTime At(int h, int m, double s = 0) => Day.AddHours(h).AddMinutes(m).AddSeconds(s);
    private static TimeSpan T(int h, int m, double s = 0) => new TimeSpan(h, m, 0) + TimeSpan.FromSeconds(s);

    private const int Start = 1, Cp1 = 2, Cp2 = 3, Finish = 4, Start5 = 5;

    private static readonly TimingPoint[] Points =
    [
        new(Start, "Start", PointKind.Start, 1, 0),
        new(Cp1, "CP1", PointKind.Checkpoint, 2, 3000),
        new(Cp2, "CP2", PointKind.Checkpoint, 3, 6000),
        new(Finish, "Finish", PointKind.Finish, 4, 0),
        new(Start5, "Start 5K", PointKind.Start, 5, 0),
    ];

    private static readonly Race Race10 = new(1, "10K", 1, 10000, 1, At(9, 0), 0, MaxLapSeconds: 3600);
    private static readonly Race Race5 = new(2, "5K", 2, 5000, 1, At(9, 30), 0);

    private static Athlete A(int id, string bib, int race = 1, AthleteStatus? status = null) =>
        new(id, bib, $"0580000{id:00000}", "Ad" + id, "Soyad", race, "TUR", "", id % 2 == 0 ? "K" : "E", "30-34", status);

    // 1 "10": tam parkur 1:00:00 · 2 "2": tam parkur 0:45 · 3 "7": CP1 ve start halısı yok, bitirdi
    // 4 "5": koşuyor (Start, CP1) · 5 "3": başlamadı · 6 "100": elle DSQ, tam parkur 0:40 · 7 "8": CP1 etabı 1 saatten uzun (⚠)
    private static readonly Athlete[] Athletes =
    [
        A(1, "10"), A(2, "2"), A(3, "7"), A(4, "5"), A(5, "3"), A(6, "100", status: AthleteStatus.Dsq), A(7, "8"),
    ];

    private static RaceEngine Engine()
    {
        var e = new RaceEngine(TimeSpan.FromSeconds(30));
        e.Load([Race10, Race5], Points, [.. Athletes, A(8, "20", 2), A(9, "1", 2)]);
        e.SetCourses(new Dictionary<int, IReadOnlyList<int>> { [1] = [Start, Cp1, Cp2, Finish], [2] = [Start5, Finish] });
        void Run(int id, params (int Point, DateTime Time)[] reads)
        {
            string chip = $"0580000{id:00000}";
            foreach (var (p, t) in reads) e.ApplyRead(chip, p, t);
        }
        Run(1, (Start, At(9, 0, 30)), (Cp1, At(9, 20)), (Cp2, At(9, 40)), (Finish, At(10, 0)));
        Run(2, (Start, At(9, 0, 10)), (Cp1, At(9, 15)), (Cp2, At(9, 30)), (Finish, At(9, 45)));
        Run(3, (Cp2, At(9, 35)), (Finish, At(9, 50)));
        Run(4, (Start, At(9, 0, 20)), (Cp1, At(9, 25)));
        Run(6, (Start, At(9, 0, 5)), (Cp1, At(9, 12)), (Cp2, At(9, 25)), (Finish, At(9, 40)));
        Run(7, (Start, At(9, 0, 15)), (Cp1, At(10, 20)), (Cp2, At(10, 30)), (Finish, At(10, 40)));
        // 5K: 8 "20" bitirdi 0:30, 9 "1" bitirdi 0:25
        Run(8, (Start5, At(9, 30, 5)), (Finish, At(10, 0)));
        Run(9, (Start5, At(9, 30, 2)), (Finish, At(9, 55)));
        e.Recalculate();
        return e;
    }

    private static List<string> Sorted(RaceEngine e, ResultSortMode mode, int? raceFilter = 1)
    {
        var races = new Dictionary<int, (Race Race, IReadOnlyList<PointKind> Layout)>
        {
            [1] = (Race10, [.. e.GetCourseLayout(1).Select(p => p.Kind)]),
            [2] = (Race5, [.. e.GetCourseLayout(2).Select(p => p.Kind)]),
        };
        // Önce süzgeç (mesafe), sonra sıralama — sonuç ekranıyla aynı sıra.
        var visible = e.Athletes.Where(a => raceFilter is null || a.RaceId == raceFilter).ToList();
        return [.. ResultOrdering.Sort(visible, a => ResultOrdering.KeyOf(a, e.GetResult(a.Id)!, races[a.RaceId].Race, races[a.RaceId].Layout), mode).Select(a => a.Bib)];
    }

    [Fact]
    public void Gogus_no_sayisal_siralanir()
    {
        Assert.Equal(["2", "3", "5", "7", "8", "10", "100"], Sorted(Engine(), ResultSortMode.OnBib));
        Assert.True(ResultOrdering.CompareBib("9", "A1") < 0); // sayısal göğüs no önce
        Assert.True(ResultOrdering.CompareBib("", "1") > 0); // boş sonda
    }

    [Fact]
    public void Gun_Time_gecerli_derece_ustte_Gun_Time_olmayan_altta()
    {
        // Geçerli derece (FINISHED) süreye göre; elle DSQ (süresi var, derecesi yok) sonra; Gun Time'ı olmayanlar en altta.
        Assert.Equal(["2", "7", "10", "8", "100", "3", "5"], Sorted(Engine(), ResultSortMode.OnGunResult));
    }

    [Fact]
    public void Mat_Time_eksik_sporcular_altta()
    {
        // "7" bitirdi ama start halısı okuması yok: Mat Time boş → altta (Gun Time'ı olsa da).
        Assert.Equal(["2", "10", "8", "100", "3", "5", "7"], Sorted(Engine(), ResultSortMode.OnMatResult));
    }

    [Fact]
    public void Uyarili_sporcular_ustte_kritik_olan_once()
    {
        var e = Engine();
        // "8": iki kritik (CP1 etabı ve F.Lap Max Lap Time dışında); "7": bir kritik (CP1 atlandı) + bir uyarı (start halısı yok).
        Assert.Equal(["8", "7", "2", "3", "5", "10", "100"], Sorted(e, ResultSortMode.OnWarnings));
        var layout = e.GetCourseLayout(1).Select(p => p.Kind).ToList();
        Assert.Equal(new ResultWarnings(2, 0), ResultOrdering.WarningsOf(e.GetResult(7)!, layout));
        Assert.Equal(new ResultWarnings(1, 1), ResultOrdering.WarningsOf(e.GetResult(3)!, layout));
        Assert.False(ResultOrdering.WarningsOf(e.GetResult(4)!, layout).Any); // koşan sporcu: bitirmediği için eksik nokta uyarı değil
    }

    [Fact]
    public void Eksik_kontrol_noktasi_cok_olan_once_hic_gecisi_olmayan_en_altta()
    {
        var e = Engine();
        // "5" (CP2 + Finish) ve "7" (Start + CP1) ikişer eksik → göğüs no; eksiksizler; hiç geçişi olmayan "3" en altta.
        Assert.Equal(["5", "7", "2", "8", "10", "100", "3"], Sorted(e, ResultSortMode.OnMissedCheckpoints));
        Assert.Equal(2, ResultOrdering.MissedCheckpoints(e.GetResult(3)!));
        Assert.Equal(0, ResultOrdering.MissedCheckpoints(e.GetResult(1)!));
        Assert.Null(ResultOrdering.MissedCheckpoints(e.GetResult(5)!));
        Assert.Equal([false, false, true, true], e.GetResult(3)!.CourseReached!);
    }

    [Fact]
    public void En_hizli_etap_verisi_olanlar_ustte_olmayanlar_altta()
    {
        var e = Engine();
        // F.Lap: "100" 11:55, "2" 14:50, "10" 19:30, "5" 24:40. "8"in F.Lap'ı ⚠ (geçersiz); "7" ve "3"te F.Lap yok.
        Assert.Equal(["100", "2", "10", "5", "3", "7", "8"], Sorted(e, ResultSortMode.FastestLap));
        Assert.Equal(T(0, 11, 55), ResultOrdering.FastestLap(e.GetResult(6)!, Race10));
        Assert.Null(ResultOrdering.FastestLap(e.GetResult(7)!, Race10));
    }

    [Fact]
    public void Cok_turlu_yarista_en_hizli_tur_ve_sinir_disi_tur_gecersiz()
    {
        var race = new Race(1, "3 Tur", 1, 3000, 3, At(9, 0), 0, MaxLapSeconds: 900);
        var runner = A(1, "1");
        var e = new RaceEngine(TimeSpan.FromSeconds(30));
        e.Load([race], [new TimingPoint(Finish, "Finish", PointKind.Finish, 1, 0)], [runner]);
        e.ApplyRead(runner.ChipId, Finish, At(9, 12));
        e.ApplyRead(runner.ChipId, Finish, At(9, 22)); // 10 dk — en hızlı
        e.ApplyRead(runner.ChipId, Finish, At(9, 40)); // 18 dk — Max Lap Time dışında, sayılmaz
        e.Recalculate();
        var r = e.GetResult(1)!;
        Assert.Equal(3, r.Laps.Length);
        Assert.Equal(T(0, 10), ResultOrdering.FastestLap(r, race));
    }

    [Fact]
    public void Suzgecle_birlikte_once_suzgec_sonra_siralama()
    {
        var e = Engine();
        Assert.Equal(["1", "20"], Sorted(e, ResultSortMode.OnGunResult, raceFilter: 2));
        Assert.Equal(["1", "20"], Sorted(e, ResultSortMode.OnBib, raceFilter: 2));
        Assert.Equal(9, Sorted(e, ResultSortMode.OnBib, raceFilter: null).Count);
    }

    [Fact]
    public void Siralama_sonuclari_degistirmez()
    {
        var e = Engine();
        var before = e.Athletes.Select(a => e.GetResult(a.Id)!).ToList();
        foreach (var mode in ResultOrdering.Modes) Sorted(e, mode, null);
        var after = e.Athletes.Select(a => e.GetResult(a.Id)!).ToList();
        for (int i = 0; i < before.Count; i++)
        {
            Assert.Same(before[i], after[i]);
        }
        var r1 = e.GetResult(1)!;
        Assert.Equal(T(1, 0), r1.GunTime);
        Assert.Equal(T(0, 59, 30), r1.MatTime);
        Assert.Equal(T(0, 19, 30), r1.FirstLap);
        Assert.Equal(1, r1.OverallRank is null ? 0 : 1);
    }

    [Fact]
    public void Parkurda_Start_yoksa_start_halisi_uyari_sayilmaz()
    {
        var race = new Race(1, "10K", 1, 10000, 1, At(9, 0), 0);
        var runner = A(1, "1");
        var e = new RaceEngine(TimeSpan.FromSeconds(30));
        e.Load([race], Points, [runner]);
        e.SetCourses(new Dictionary<int, IReadOnlyList<int>> { [1] = [Cp1, Finish] });
        e.ApplyRead(runner.ChipId, Cp1, At(9, 20));
        e.ApplyRead(runner.ChipId, Finish, At(9, 50));
        e.Recalculate();
        var r = e.GetResult(1)!;
        Assert.True(r.ChipStartMissing); // motorun mevcut bayrağı değişmedi
        Assert.Equal([true, true], r.CourseReached!);
        Assert.False(ResultOrdering.WarningsOf(r, [.. e.GetCourseLayout(1).Select(p => p.Kind)]).Any);
        Assert.Equal(0, ResultOrdering.MissedCheckpoints(r));
    }

    [Fact]
    public void Ic_adlar_ve_Turkce_etiketler()
    {
        Assert.Equal(["Göğüs No", "Gun Time", "Mat Time", "Uyarılar", "Eksik Kontrol Noktaları", "En Hızlı Etap"],
            ResultOrdering.Modes.Select(m => ResultOrdering.Label(m)));
        Assert.True(ResultOrdering.TryParse("OnMissedCheckpoints", out var m));
        Assert.Equal(ResultSortMode.OnMissedCheckpoints, m);
        Assert.False(ResultOrdering.TryParse("Bilinmeyen", out _));
        Assert.False(ResultOrdering.TryParse(null, out _));
    }
}
