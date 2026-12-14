using Timing.Racing;

namespace Racing.Tests;

/// <summary>
/// Revizyon 15: ara süre gösterimi (Cumulative / Lap Time, Gun ya da Mat başlangıcı), F.Lap ve Min / Max Lap Time şüpheli
/// etap işareti. Resmi Gun Time, Mat Time, sıralama ve ham okumalar değişmez; eksik geçişten süre uydurulmaz.
/// Örnek: resmi start 09:00:00, start matı 09:00:30, 5K 09:25:00, 10K 09:48:00, 15K 10:12:00, finish 10:40:00.
/// </summary>
public class Revizyon15Tests
{
    private static readonly DateTime Day = new(2026, 12, 6);
    private static DateTime At(int h, int m, double s = 0) => Day.AddHours(h).AddMinutes(m).AddSeconds(s);
    private static TimeSpan T(int h, int m, int s = 0) => new(h, m, s);
    private const int Start = 1, K5 = 2, K10 = 3, K15 = 4, Finish = 5;

    private static readonly TimingPoint[] Points =
    [
        new(Start, "Start", PointKind.Start, 1, 0),
        new(K5, "5K", PointKind.Checkpoint, 2, 5000),
        new(K10, "10K", PointKind.Checkpoint, 3, 10000),
        new(K15, "15K", PointKind.Checkpoint, 4, 15000),
        new(Finish, "Finish", PointKind.Finish, 5, 0),
    ];

    private static readonly Athlete Runner = new(1, "101", "058000000101", "Ad", "Soyad", 1, "TUR", "", "E", "30-34", null);

    private static Race RaceWith(LapType type = LapType.Cumulative, SplitBase origin = SplitBase.Gun, int min = 0, int max = 0, int laps = 1) =>
        new(1, "20K", 1, 20000, laps, At(9, 0), min, 0, type, origin, max, 0);

    private static RaceEngine Run(Race race, bool startMat = true, bool k5 = true, bool k10 = true, bool k15 = true, bool finish = true)
    {
        var e = new RaceEngine(TimeSpan.FromSeconds(30));
        e.Load([race], Points, [Runner]);
        if (startMat) e.ApplyRead(Runner.ChipId, Start, At(9, 0, 30));
        if (k5) e.ApplyRead(Runner.ChipId, K5, At(9, 25));
        if (k10) e.ApplyRead(Runner.ChipId, K10, At(9, 48));
        if (k15) e.ApplyRead(Runner.ChipId, K15, At(10, 12));
        if (finish) e.ApplyRead(Runner.ChipId, Finish, At(10, 40));
        e.Recalculate();
        return e;
    }

    [Fact]
    public void Varsayilan_ayarlar_onceki_davranistir()
    {
        var race = new Race(1, "X", 1, 0, 1, null, 0);
        Assert.Equal(LapType.Cumulative, race.LapType);
        Assert.Equal(SplitBase.Gun, race.SplitBase);
        Assert.Equal(0, race.MaxLapSeconds);
        Assert.Equal(0, race.LapDistanceM);
    }

    [Fact]
    public void Cumulative_gun_baslangicli_ornek_degerler()
    {
        var r = Run(RaceWith()).GetResult(1)!;
        Assert.Equal([T(0, 25), T(0, 48), T(1, 12)], r.SplitView!);
        Assert.Equal(r.Splits, r.SplitView!); // önceki ara süreler (resmi starta göre) aynen
        Assert.Equal(T(1, 40), r.GunTime);
        Assert.Equal(T(1, 39, 30), r.MatTime);
    }

    [Fact]
    public void Lap_time_ardisik_noktalar_arasi_sureyi_gosterir()
    {
        var r = Run(RaceWith(LapType.LapTime)).GetResult(1)!;
        Assert.Equal([T(0, 25), T(0, 23), T(0, 24)], r.SplitView!);
    }

    [Fact]
    public void Lap_type_resmi_gun_mat_ve_siralamayi_degistirmez()
    {
        var cumulative = Run(RaceWith()).GetResult(1)!;
        var lap = Run(RaceWith(LapType.LapTime, SplitBase.Mat, 600, 3600)).GetResult(1)!;
        Assert.Equal((cumulative.Status, cumulative.GunTime, cumulative.MatTime, cumulative.OverallRank, cumulative.FinishTime),
            (lap.Status, lap.GunTime, lap.MatTime, lap.OverallRank, lap.FinishTime));
        Assert.Equal(cumulative.Splits, lap.Splits); // motorun resmi ara geçişleri aynı; değişen yalnızca gösterim
    }

    [Fact]
    public void Revizyon85_eski_mat_ayari_yok_sayilir_ara_sureler_resmi_starttan()
    {
        var gun = Run(RaceWith()).GetResult(1)!;
        var r = Run(RaceWith(origin: SplitBase.Mat)).GetResult(1)!;
        Assert.Equal(gun.SplitView!, r.SplitView!);
        Assert.Equal(gun.CoursePasses!, r.CoursePasses!);
    }

    [Fact]
    public void Revizyon85_start_mati_yoksa_ara_sureler_yine_resmi_starttan_start_bos()
    {
        var r = Run(RaceWith(origin: SplitBase.Mat), startMat: false).GetResult(1)!;
        Assert.All(r.SplitView!, s => Assert.NotNull(s));   // ara noktalar resmi starttan, start halısına bağlı değil
        Assert.Null(r.FirstLap);
        Assert.Null(r.MatTime);                              // Mat Time kuralı değişmedi: start halısı yoksa boş
        Assert.Equal(T(1, 40), r.GunTime);
    }

    [Fact]
    public void Eksik_gecisten_sahte_etap_hesaplanmaz()
    {
        var lap = Run(RaceWith(LapType.LapTime), k10: false).GetResult(1)!;
        Assert.Equal(T(0, 25), lap.SplitView![0]);
        Assert.Null(lap.SplitView[1]); // 10K okunmadı
        Assert.Null(lap.SplitView[2]); // 15K etabı 5K'dan köprülenmez
        var cumulative = Run(RaceWith(), k10: false).GetResult(1)!;
        Assert.Equal([T(0, 25), null, T(1, 12)], cumulative.SplitView!);
    }

    [Fact]
    public void F_lap_start_mati_ile_ilk_sonraki_nokta_arasidir()
    {
        Assert.Equal(T(0, 24, 30), Run(RaceWith()).GetResult(1)!.FirstLap);
        Assert.Null(Run(RaceWith(), startMat: false).GetResult(1)!.FirstLap);   // start halısı geçişi yok
        Assert.Null(Run(RaceWith(), k5: false).GetResult(1)!.FirstLap);         // ilk nokta yok: 10K'ya atlanmaz
        Assert.Equal(T(0, 24, 30), LapCalculator.FirstLap(At(9, 0, 30), At(9, 25)));
        Assert.Null(LapCalculator.FirstLap(At(9, 25), At(9, 0, 30)));          // sıra bozuk
    }

    [Fact]
    public void Parkur_sirasi_kullanilir_parkurda_olmayan_nokta_lap_time_da_bos()
    {
        var e = new RaceEngine(TimeSpan.FromSeconds(30));
        e.Load([RaceWith(LapType.LapTime)], Points, [Runner]);
        e.SetCourses(new Dictionary<int, IReadOnlyList<int>> { [1] = [Start, K5, K15, Finish] });
        foreach (var (p, t) in new[] { (Start, At(9, 0, 30)), (K5, At(9, 25)), (K10, At(9, 48)), (K15, At(10, 12)), (Finish, At(10, 40)) }) e.ApplyRead(Runner.ChipId, p, t);
        e.Recalculate();
        var r = e.GetResult(1)!;
        Assert.Equal([T(0, 25), null, T(0, 47)], r.SplitView!);

        // Ara noktası olmayan parkurda F.Lap = start matı → finish.
        e.SetCourses(new Dictionary<int, IReadOnlyList<int>> { [1] = [Start, Finish] });
        e.Recalculate();
        Assert.Equal(T(1, 39, 30), e.GetResult(1)!.FirstLap);
    }

    [Fact]
    public void Min_max_lap_disindaki_etap_supheli_isaretlenir_sure_ve_gecis_degismez()
    {
        var plain = Run(RaceWith(LapType.LapTime)).GetResult(1)!;
        Assert.False(plain.LapSuspicious);
        Assert.All(plain.SplitSuspicious!, x => Assert.False(x));

        // Etaplar: 5K 25:00 (starttan Gun), 10K 23:00, 15K 24:00, finish 28:00. Max 24:30 → 5K ve finish etabı şüpheli.
        var e = Run(RaceWith(LapType.LapTime, max: 24 * 60 + 30));
        var r = e.GetResult(1)!;
        Assert.Equal([true, false, false], r.SplitSuspicious!);
        Assert.True(r.LapSuspicious);
        Assert.Equal(plain.SplitView, r.SplitView); // süreler aynı, yalnızca işaret
        Assert.Equal(plain.GunTime, r.GunTime);
        Assert.Equal(5, r.ReadCount);                // hiçbir okuma atılmadı

        // Min 23:30 → 10K etabı (23:00) şüpheli.
        var m = Run(RaceWith(LapType.LapTime, min: 23 * 60 + 30)).GetResult(1)!;
        Assert.Equal([false, true, false], m.SplitSuspicious!);
        Assert.Equal(AthleteStatus.Finished, m.Status);
    }

    [Fact]
    public void Sinirlar_sifirsa_hic_isaret_yok()
    {
        var r = Run(RaceWith(LapType.Cumulative, min: 0, max: 0)).GetResult(1)!;
        Assert.False(r.LapSuspicious);
        Assert.False(r.FirstLapSuspicious);
    }

    [Fact]
    public void Cok_turlu_yarista_turlar_sinirlarla_denetlenir()
    {
        var e = new RaceEngine(TimeSpan.FromSeconds(30));
        var race = new Race(1, "Pist", 1, 1200, 3, At(9, 0), 0, 0, LapType.Cumulative, SplitBase.Gun, 5 * 60, 400);
        e.Load([race], [Points[0], Points[4]], [Runner]);
        e.ApplyRead(Runner.ChipId, Start, At(9, 0, 5));
        foreach (var t in new[] { At(9, 4), At(9, 8), At(9, 15) }) e.ApplyRead(Runner.ChipId, Finish, t);
        e.Recalculate();
        var r = e.GetResult(1)!;
        Assert.Equal(AthleteStatus.Finished, r.Status);
        Assert.Equal(T(0, 15), r.GunTime);
        Assert.True(r.LapSuspicious);                       // 3. tur 7:00 > 5:00
        Assert.Equal(new TimeSpan(0, 3, 55), r.FirstLap);   // start matı → ilk finish geçişi (1. tur)
    }

    [Fact]
    public void Sonradan_gelen_ara_nokta_okumasi_hesaba_katilir()
    {
        var e = Run(RaceWith(LapType.LapTime), k10: false);
        Assert.Null(e.GetResult(1)!.SplitView![1]);
        e.ApplyRead(Runner.ChipId, K10, At(9, 48)); // ör. çevrimdışı TP dosyasından sonradan yüklenen okuma
        e.Recalculate();
        Assert.Equal([T(0, 25), T(0, 23), T(0, 24)], e.GetResult(1)!.SplitView!);
    }
}
