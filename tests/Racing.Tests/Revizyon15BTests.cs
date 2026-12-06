using Timing.Racing;

namespace Racing.Tests;

/// <summary>
/// Revizyon 15-B: farklı Start / Finish lokasyonları ve ortak Start / Finish halısı. Resmi start 09:00:00.
/// Gun Time = finish − resmi start; Mat Time = finish − start halısı. Okumaların geliş sırası sonucu değiştirmez.
/// </summary>
public class Revizyon15BTests
{
    private static readonly DateTime Day = new(2026, 12, 6);
    private static DateTime At(int h, int m, double s = 0) => Day.AddHours(h).AddMinutes(m).AddSeconds(s);
    private static TimeSpan T(int h, int m, double s = 0) => new TimeSpan(h, m, 0) + TimeSpan.FromSeconds(s);

    // İki ayrı start lokasyonu (StartA, StartB), bir ara nokta (K5) ve ortak finish.
    private const int StartA = 1, StartB = 2, K5 = 3, Finish = 4;

    private static readonly TimingPoint[] Points =
    [
        new(StartA, "Start A", PointKind.Start, 1, 0),
        new(StartB, "Start B", PointKind.Start, 2, 0),
        new(K5, "5K", PointKind.Checkpoint, 3, 5000),
        new(Finish, "Finish", PointKind.Finish, 4, 0),
    ];

    private static readonly Athlete Runner = new(1, "101", "058000000101", "Ad", "Soyad", 1, "TUR", "", "E", "30-34", null);

    private static Race RaceWith(StartFinishLayout layout = StartFinishLayout.Separate, int minLap = 0, int laps = 1) =>
        new(1, "10K", 1, 10000, laps, At(9, 0), minLap, 0, Layout: layout);

    private static RaceEngine Engine(Race race, params int[] course)
    {
        var e = new RaceEngine(TimeSpan.FromSeconds(30));
        e.Load([race], Points, [Runner]);
        if (course.Length > 0) e.SetCourses(new Dictionary<int, IReadOnlyList<int>> { [race.Id] = course });
        return e;
    }

    private static AthleteResult Result(RaceEngine e)
    {
        e.Recalculate();
        return e.GetResult(Runner.Id)!;
    }

    [Fact]
    public void Varsayilan_yerlesim_farkli_lokasyon_onceki_davranis()
    {
        Assert.Equal(StartFinishLayout.Separate, new Race(1, "X", 1, 0, 1, null, 0).Layout);
    }

    [Fact]
    public void Farkli_lokasyon_gun_ve_mat_farkli_cihazlardan_hesaplanir()
    {
        var e = Engine(RaceWith(), StartA, K5, Finish);
        e.ApplyRead(Runner.ChipId, StartA, At(9, 0, 40));
        e.ApplyRead(Runner.ChipId, K5, At(9, 24));
        e.ApplyRead(Runner.ChipId, Finish, At(9, 50, 10));
        var r = Result(e);
        Assert.Equal(T(0, 50, 10), r.GunTime);
        Assert.Equal(T(0, 49, 30), r.MatTime);
        Assert.Equal(T(0, 23, 20), r.FirstLap);
    }

    [Fact]
    public void Mesafe_kendi_start_noktasini_kullanir_diger_start_sayilmaz()
    {
        // Bu mesafenin parkuru Start B'den başlıyor; Start A'daki okuma (başka mesafenin starti) start sayılmaz.
        var e = Engine(RaceWith(), StartB, K5, Finish);
        e.ApplyRead(Runner.ChipId, StartA, At(9, 0, 5));
        e.ApplyRead(Runner.ChipId, Finish, At(9, 50));
        var r = Result(e);
        Assert.Equal(T(0, 50), r.GunTime);
        Assert.Null(r.MatTime);
        Assert.True(r.ChipStartMissing);
        var ends = e.GetEndPoints(1);
        Assert.Equal([StartB], ends.Start);
        Assert.Equal([Finish], ends.Finish);
    }

    [Fact]
    public void Start_verisi_sonradan_gelince_mat_ve_flap_hesaplanir()
    {
        var e = Engine(RaceWith(), StartA, K5, Finish);
        e.ApplyRead(Runner.ChipId, Finish, At(9, 50, 10));
        e.ApplyRead(Runner.ChipId, K5, At(9, 24));
        var before = Result(e);
        Assert.Equal(T(0, 50, 10), before.GunTime); // resmi start var: Gun Time hesaplanır
        Assert.Null(before.MatTime);                  // start halısı yok: Mat Time boş
        Assert.Null(before.FirstLap);                 // F.Lap başlangıç verisini bekler
        Assert.Equal(AthleteStatus.Finished, before.Status);

        e.ApplyRead(Runner.ChipId, StartA, At(9, 0, 40)); // çevrimdışı Start dosyası sonradan
        var after = Result(e);
        Assert.Equal(T(0, 50, 10), after.GunTime);
        Assert.Equal(T(0, 49, 30), after.MatTime);
        Assert.Equal(T(0, 23, 20), after.FirstLap);
        Assert.False(after.ChipStartMissing);
    }

    [Fact]
    public void Gelis_sirasi_sonucu_degistirmez()
    {
        var reads = new (int Point, DateTime Time)[]
        {
            (StartA, At(9, 0, 38)), (StartA, At(9, 0, 40)), (K5, At(9, 24)), (K5, At(9, 24, 1)), (Finish, At(9, 50, 10)), (Finish, At(9, 50, 12)),
        };
        AthleteResult? reference = null;
        var rng = new Random(15);
        for (int round = 0; round < 20; round++)
        {
            var e = Engine(RaceWith(), StartA, K5, Finish);
            foreach (var (p, t) in reads.OrderBy(_ => rng.Next())) e.ApplyRead(Runner.ChipId, p, t);
            var r = Result(e);
            reference ??= r;
            Assert.Equal((reference.GunTime, reference.MatTime, reference.FirstLap, reference.FinishTime), (r.GunTime, r.MatTime, r.FirstLap, r.FinishTime));
        }
        Assert.Equal(T(0, 49, 30), reference!.MatTime);
    }

    [Fact]
    public void Ortak_hali_start_ve_finish_ayrilir()
    {
        var e = Engine(RaceWith(StartFinishLayout.Shared, minLap: 300), StartA, K5, Finish);
        e.ApplyRead(Runner.ChipId, Finish, At(8, 58));       // start öncesi bekleme (start sayılmaz)
        e.ApplyRead(Runner.ChipId, Finish, At(9, 0, 20));    // start geçişi
        e.ApplyRead(Runner.ChipId, Finish, At(9, 2));        // starttan sonra halıda tekrar okuma (Min Lap dolmadı)
        e.ApplyRead(Runner.ChipId, K5, At(9, 24));
        e.ApplyRead(Runner.ChipId, Finish, At(9, 50, 10));   // finish
        var r = Result(e);
        Assert.Equal(T(0, 50, 10), r.GunTime);
        Assert.Equal(T(0, 49, 50), r.MatTime);
        Assert.Equal(At(9, 50, 10), r.FinishTime);
        Assert.Equal(T(0, 23, 40), r.FirstLap);
    }

    [Fact]
    public void Ortak_halida_tekrar_okuma_finish_sayilmaz()
    {
        // Min Lap 5 dk: starttan 3 dk sonraki ayrı geçiş (tekrar okuma) finish değildir; sporcu bitirmemiştir.
        var e = Engine(RaceWith(StartFinishLayout.Shared, minLap: 300), StartA, K5, Finish);
        e.ApplyRead(Runner.ChipId, Finish, At(9, 0, 20));
        e.ApplyRead(Runner.ChipId, Finish, At(9, 3, 20));
        var r = Result(e);
        Assert.Null(r.GunTime);
        Assert.Null(r.FinishTime);
        Assert.Equal(AthleteStatus.Started, r.Status);
    }

    [Fact]
    public void Ortak_halida_ara_nokta_gecisinden_onceki_gecis_finish_olamaz()
    {
        // Min Lap 5 dk dolmuş olsa da 5K geçişinden önceki halı geçişi (09:06) finish sayılmaz; finish 5K'dan sonraki geçiştir.
        var e = Engine(RaceWith(StartFinishLayout.Shared, minLap: 300), StartA, K5, Finish);
        e.ApplyRead(Runner.ChipId, Finish, At(9, 0, 20));
        e.ApplyRead(Runner.ChipId, Finish, At(9, 6));
        e.ApplyRead(Runner.ChipId, K5, At(9, 24));
        e.ApplyRead(Runner.ChipId, Finish, At(9, 50));
        var r = Result(e);
        Assert.Equal(At(9, 50), r.FinishTime);
        Assert.Equal(T(0, 49, 40), r.MatTime);
    }

    [Fact]
    public void Ortak_halida_start_okumasi_yoksa_ilk_gecis_finish_olur_mat_bos()
    {
        // Start okuması kaçırılmış: Min Lap dolduktan sonraki ilk geçiş start sayılmaz, finish'tir; Mat Time uydurulmaz.
        var e = Engine(RaceWith(StartFinishLayout.Shared, minLap: 300), StartA, K5, Finish);
        e.ApplyRead(Runner.ChipId, Finish, At(9, 48));
        var r = Result(e);
        Assert.Equal(T(0, 48), r.GunTime);
        Assert.Null(r.MatTime);
        Assert.True(r.ChipStartMissing);
    }

    [Fact]
    public void Ortak_hali_turlu_yaris()
    {
        // 3 tur, ortak halı: start + 3 tur geçişi; tur süreleri start halısından.
        var e = Engine(RaceWith(StartFinishLayout.Shared, minLap: 300, laps: 3), StartA, Finish);
        e.ApplyRead(Runner.ChipId, Finish, At(9, 0, 10));
        e.ApplyRead(Runner.ChipId, Finish, At(9, 10, 10));
        e.ApplyRead(Runner.ChipId, Finish, At(9, 20, 40));
        e.ApplyRead(Runner.ChipId, Finish, At(9, 31));
        var r = Result(e);
        Assert.Equal([T(0, 10), T(0, 10, 30), T(0, 10, 20)], r.Laps);
        Assert.Equal(T(0, 31), r.GunTime);
        Assert.Equal(T(0, 30, 50), r.MatTime);
    }

    [Fact]
    public void Ortak_hali_nokta_sayaclari_start_ve_finish_ayri()
    {
        var e = Engine(RaceWith(StartFinishLayout.Shared, minLap: 300), StartA, K5, Finish);
        e.ApplyRead(Runner.ChipId, Finish, At(9, 0, 20));
        e.ApplyRead(Runner.ChipId, K5, At(9, 24));
        e.ApplyRead(Runner.ChipId, Finish, At(9, 50));
        e.Recalculate();
        var counts = e.CountAthletesAtPoints(1);
        Assert.Equal(1, counts.GetValueOrDefault(StartA));
        Assert.Equal(1, counts.GetValueOrDefault(K5));
        Assert.Equal(1, counts.GetValueOrDefault(Finish));
    }

    [Fact]
    public void Yerlesim_degisince_sonuc_ham_okumalardan_yeniden_hesaplanir()
    {
        var race = RaceWith(minLap: 300);
        var e = Engine(race, StartA, K5, Finish);
        e.ApplyRead(Runner.ChipId, Finish, At(9, 0, 20));
        e.ApplyRead(Runner.ChipId, K5, At(9, 24));
        e.ApplyRead(Runner.ChipId, Finish, At(9, 50));
        Assert.Null(Result(e).MatTime); // farklı lokasyon: halıda start yok
        e.UpsertRace(race with { Layout = StartFinishLayout.Shared });
        Assert.Equal(T(0, 49, 40), Result(e).MatTime);
        e.UpsertRace(race);
        Assert.Null(Result(e).MatTime);
    }
}
