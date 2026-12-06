using System.Diagnostics;
using Timing.App;
using Timing.App.Speaker;
using Timing.Protocol;
using Timing.Racing;
using Timing.Simulator;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 33 — Canlı Spiker Ekranı akışı (<see cref="SpeakerFeed"/>). Sentetik veri. Denetlenen kurallar:
/// canlı / geçmiş ayrımı (açılıştaki ve sonradan içe aktarılan geçişler canlı akışa düşmez), mükerrer okuma, gerçek geçiş zamanına göre sıra,
/// yoğun finiş, birden çok fiziksel Finish noktası, kontrol noktası süzgeci (sporcunun kendi parkuru), durdurma sayacı, geç geçerli olan finiş,
/// sahte süre üretmeme ve yalnızca görüntüleme (sonuçlar değişmez).
/// </summary>
public class Revizyon33SpikerTests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);

    // Noktalar: Start, CP (5 km, iki mesafede ortak), CP15 (yalnızca 21K), Finish A (10K'nın Finish'i; 21K için ara nokta), Finish B (21K).
    private const int Start = 1, Cp = 2, Cp15 = 3, FinA = 4, FinB = 5;
    private const int R10 = 1, R21 = 2;

    private static string Chip(int id) => "05800033" + id.ToString("0000", System.Globalization.CultureInfo.InvariantCulture);

    private static RaceEngine Engine(int athletes10 = 20, int athletes21 = 20, bool gun = true)
    {
        var e = new RaceEngine(TimeSpan.FromSeconds(30));
        var races = new[]
        {
            new Race(R10, "10K", 1, 10000, 1, gun ? Gun : null, 0),
            new Race(R21, "21K", 2, 21097, 1, gun ? Gun : null, 0),
        };
        var points = new[]
        {
            new TimingPoint(Start, "Start", PointKind.Start, 1, 0),
            new TimingPoint(Cp, "5 KM", PointKind.Checkpoint, 2, 5000),
            new TimingPoint(Cp15, "15 KM", PointKind.Checkpoint, 3, 15000),
            new TimingPoint(FinA, "Finish 10K", PointKind.Finish, 4, 0),
            new TimingPoint(FinB, "Finish 21K", PointKind.Finish, 5, 0),
        };
        var list = new List<Athlete>();
        for (int i = 1; i <= athletes10; i++) list.Add(new Athlete(i, i.ToString(), Chip(i), "On" + i, "Kilometre", R10, "TUR", i % 3 == 0 ? "Kulüp A" : "", i % 2 == 0 ? "K" : "E", "30-34", null));
        for (int i = 1; i <= athletes21; i++)
        {
            int id = 1000 + i;
            list.Add(new Athlete(id, id.ToString(), Chip(id), "Yirmibir" + i, "Kilometre", R21, "KEN", "", "E", "40-44", null));
        }
        e.Load(races, points, list);
        e.SetCourses(new Dictionary<int, IReadOnlyList<int>> { [R10] = [Start, Cp, FinA], [R21] = [Start, Cp, Cp15, FinA, FinB] });
        e.Recalculate();
        return e;
    }

    /// <summary>Bağlı reader'dan canlı okuma: motora işlenir ve akışa bildirilir (EventRuntime.LiveTagApplied ile aynı sıra).</summary>
    private static void Live(RaceEngine e, SpeakerFeed f, int id, int point, DateTime t)
    {
        e.ApplyRead(Chip(id), point, t);
        f.ObserveLive(Chip(id), point, t);
    }

    /// <summary>Sonradan içe aktarılan dosya / açılışta kurulum: motora işlenir, akışa BİLDİRİLMEZ.</summary>
    private static void Imported(RaceEngine e, int id, int point, DateTime t) => e.ApplyRead(Chip(id), point, t);

    private static int Recalc(RaceEngine e, SpeakerFeed f)
    {
        var changed = e.Recalculate();
        f.NotifyResultsChanged(changed.Select(r => r.AthleteId));
        return f.Process();
    }

    private static readonly SpeakerFilter AllFinish = SpeakerFilter.Default;

    [Fact]
    public void Acilista_var_olan_gecisler_canli_gorunmez_gecmiste_gorunur()
    {
        var e = Engine();
        for (int i = 1; i <= 15; i++)
        {
            Imported(e, i, Start, Gun.AddSeconds(i));
            Imported(e, i, FinA, Gun.AddMinutes(40 + i));
        }
        e.Recalculate();
        var f = new SpeakerFeed(e);
        Assert.Equal(0, Recalc(e, f));
        Assert.Empty(f.Live(AllFinish));
        var history = f.History(AllFinish);
        Assert.Equal(15, history.Count);
        Assert.All(history, h => Assert.False(h.Live));
        Assert.Equal("15", e.GetAthlete(history[0].AthleteId)!.Bib); // en yeni geçiş önce
    }

    [Fact]
    public void Sonradan_ice_aktarilan_okumalar_canli_akisa_dusmez()
    {
        var e = Engine();
        var f = new SpeakerFeed(e);
        // Pencere açıkken USB / Çevrimdışı Dosya ile eski Finish kayıtları gelir.
        for (int i = 1; i <= 10; i++)
        {
            Imported(e, i, Start, Gun.AddSeconds(i));
            Imported(e, i, FinA, Gun.AddMinutes(30 + i));
        }
        // Aynı anda gerçek bir canlı finiş.
        Live(e, f, 11, Start, Gun.AddSeconds(11));
        Live(e, f, 11, FinA, Gun.AddMinutes(45));
        Recalc(e, f);
        var live = f.Live(AllFinish);
        var only = Assert.Single(live);
        Assert.Equal(11, only.AthleteId);
        Assert.True(only.Live);
        Assert.Equal(11, f.History(AllFinish).Count); // geçmiş inceleme hepsini gösterir
    }

    [Fact]
    public void Tekrar_okumalar_mukerrer_kayit_uretmez()
    {
        var e = Engine();
        var f = new SpeakerFeed(e);
        Live(e, f, 1, Start, Gun.AddSeconds(3));
        Recalc(e, f);
        var fin = Gun.AddMinutes(42);
        foreach (double s in new[] { 0, 0.3, 0.7, 1.2, 2.5, 0.1 }) Live(e, f, 1, FinA, fin.AddSeconds(s));
        Recalc(e, f);
        foreach (double s in new[] { 4.0, 6.0 }) Live(e, f, 1, FinA, fin.AddSeconds(s)); // aynı geçişin geç okumaları
        Recalc(e, f);
        Assert.Single(f.Live(AllFinish));
        // Cooldown'dan sonra aynı sporcu Finish halısından yeniden geçer (ör. geri döndü): yeni finiş değildir.
        Live(e, f, 1, FinA, fin.AddMinutes(5));
        Recalc(e, f);
        var only = Assert.Single(f.Live(AllFinish));
        Assert.Equal(fin, only.PassTime);
        Assert.Equal(TimeSpan.FromMinutes(42), f.BuildTile(only)!.GunTime);
    }

    [Fact]
    public void Siralama_gercek_gecis_zamanina_gore_gelis_sirasina_ve_mat_time_a_gore_degil()
    {
        var e = Engine();
        var f = new SpeakerFeed(e);
        // 1: starttan 5 dk geç geçti (Mat Time kısa), finişi 10:00:05; 2: hemen start (Mat Time uzun), finişi 10:00:10.
        Live(e, f, 1, Start, Gun.AddMinutes(5));
        Live(e, f, 2, Start, Gun.AddSeconds(2));
        Recalc(e, f);
        // Okumalar ters sırayla gelir (2'ninki önce işlenir).
        Live(e, f, 2, FinA, Gun.AddHours(1).AddSeconds(10));
        Recalc(e, f);
        Live(e, f, 1, FinA, Gun.AddHours(1).AddSeconds(5));
        Recalc(e, f);
        var live = f.Live(AllFinish);
        Assert.Equal([2, 1], live.Select(x => x.AthleteId));
        var t1 = f.BuildTile(live[1])!;
        var t2 = f.BuildTile(live[0])!;
        Assert.True(t1.MatTime < t2.MatTime); // Mat Time sırası farklı olsa da sıra gerçek geçiş zamanına göre
    }

    [Fact]
    public void Yogun_finis_aninda_her_sporcu_bir_kez_ve_gecis_zamani_sirasinda()
    {
        const int n = 400;
        var e = Engine(athletes10: n, athletes21: 0);
        var f = new SpeakerFeed(e);
        var rnd = new Random(33);
        for (int i = 1; i <= n; i++) Live(e, f, i, Start, Gun.AddMilliseconds(i * 10));
        Recalc(e, f);
        // 400 sporcu ~40 sn içinde; her biri 5 kez okunur; okumalar karışık sırayla gelir.
        var reads = new List<(int Id, DateTime T)>();
        for (int i = 1; i <= n; i++)
        {
            var t = Gun.AddMinutes(50).AddMilliseconds(i * 100);
            for (int k = 0; k < 5; k++) reads.Add((i, t.AddMilliseconds(k * 150)));
        }
        foreach (var (id, t) in reads.OrderBy(_ => rnd.Next()))
        {
            Live(e, f, id, FinA, t);
            if (rnd.Next(50) == 0) Recalc(e, f);
        }
        var sw = Stopwatch.StartNew();
        Recalc(e, f);
        sw.Stop();
        var live = f.Live(AllFinish);
        Assert.Equal(n, live.Count);
        Assert.Equal(n, live.Select(x => x.AthleteId).Distinct().Count());
        Assert.True(live.Zip(live.Skip(1)).All(p => p.First.PassTime >= p.Second.PassTime), "sıra geçiş zamanına göre değil");
        var top = f.Live(AllFinish, 0, 10);
        Assert.Equal(Enumerable.Range(n - 9, 10).Reverse(), top.Select(x => x.AthleteId));
        Assert.Equal(0, f.PendingCount);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"işleme {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Farkli_finish_noktalari_ve_kontrol_noktasi_suzgeci()
    {
        var e = Engine(athletes10: 3, athletes21: 3);
        var f = new SpeakerFeed(e);
        for (int i = 1; i <= 3; i++)
        {
            Live(e, f, i, Start, Gun.AddSeconds(i));
            Live(e, f, 1000 + i, Start, Gun.AddSeconds(i));
        }
        Recalc(e, f);
        for (int i = 1; i <= 3; i++)
        {
            Live(e, f, i, Cp, Gun.AddMinutes(20 + i));
            Live(e, f, 1000 + i, Cp, Gun.AddMinutes(18 + i));
            Live(e, f, 1000 + i, Cp15, Gun.AddMinutes(55 + i));
            Live(e, f, 1000 + i, FinA, Gun.AddMinutes(70 + i)); // 21K için ara nokta
        }
        Live(e, f, 2, Cp15, Gun.AddMinutes(30)); // 10K sporcusu 15 KM halısında okundu: parkurunda yok
        Recalc(e, f);
        for (int i = 1; i <= 3; i++)
        {
            Live(e, f, i, FinA, Gun.AddMinutes(40 + i));
            Live(e, f, 1000 + i, FinB, Gun.AddMinutes(90 + i));
        }
        Recalc(e, f);

        var options = f.PointOptions();
        Assert.Contains(options, o => o.Mode == SpeakerPointMode.Finish && o.PointId == FinA);
        Assert.Contains(options, o => o.Mode == SpeakerPointMode.Finish && o.PointId == FinB);
        Assert.Contains(options, o => o.Mode == SpeakerPointMode.Checkpoint && o.PointId == FinA); // 21K için ara nokta
        Assert.DoesNotContain(options, o => o.Mode == SpeakerPointMode.Checkpoint && o.PointId == Start);

        int[] Ids(SpeakerFilter flt) => [.. f.Live(flt).Select(x => x.AthleteId).Order()];
        Assert.Equal([1, 2, 3, 1001, 1002, 1003], Ids(AllFinish));
        Assert.Equal([1, 2, 3], Ids(new SpeakerFilter(0, SpeakerPointMode.Finish, FinA)));
        Assert.Equal([1001, 1002, 1003], Ids(new SpeakerFilter(0, SpeakerPointMode.Finish, FinB)));
        Assert.Equal([1001, 1002, 1003], Ids(new SpeakerFilter(0, SpeakerPointMode.Checkpoint, FinA)));
        Assert.Equal([1, 2, 3, 1001, 1002, 1003], Ids(new SpeakerFilter(0, SpeakerPointMode.Checkpoint, Cp)));
        Assert.Equal([1, 2, 3], Ids(new SpeakerFilter(R10, SpeakerPointMode.Checkpoint, Cp)));
        Assert.Equal([1001, 1002, 1003], Ids(new SpeakerFilter(0, SpeakerPointMode.Checkpoint, Cp15))); // 10K sporcusu yok
        Assert.Empty(Ids(new SpeakerFilter(R10, SpeakerPointMode.Finish, FinB)));

        // Kontrol noktası kutucuğu o noktanın süresini gösterir (Finish süresi değil).
        var cp = f.Live(new SpeakerFilter(0, SpeakerPointMode.Checkpoint, Cp15))[0];
        var tile = f.BuildTile(cp)!;
        Assert.Equal("15 KM", tile.PointName);
        Assert.Equal(cp.PassTime - Gun, tile.GunTime);
        Assert.Null(tile.OverallRank);
        // Finish kutucuğu resmi sonuçla aynı.
        var fin = f.Live(new SpeakerFilter(0, SpeakerPointMode.Finish, FinB))[0];
        var r = e.GetResult(fin.AthleteId)!;
        var ft = f.BuildTile(fin)!;
        Assert.Equal((r.GunTime, r.MatTime, r.OverallRank, r.CategoryRank), (ft.GunTime, ft.MatTime, ft.OverallRank, ft.CategoryRank));
        Assert.Equal("21K", ft.RaceName);
        Assert.Equal("KEN", ft.Country);
    }

    [Fact]
    public void Durdurulmusken_yeni_gecisler_kaybolmaz_ve_sayilir()
    {
        var e = Engine();
        var f = new SpeakerFeed(e);
        for (int i = 1; i <= 12; i++) Live(e, f, i, Start, Gun.AddSeconds(i));
        Recalc(e, f);
        for (int i = 1; i <= 5; i++) Live(e, f, i, FinA, Gun.AddMinutes(40 + i));
        Recalc(e, f);
        long pause = f.LastSeq; // spiker "Durdur"a bastı
        var frozen = f.Live(AllFinish).Where(x => x.Seq <= pause).Take(10).Select(x => x.AthleteId).ToList();
        for (int i = 6; i <= 12; i++) Live(e, f, i, FinA, Gun.AddMinutes(40 + i));
        Recalc(e, f);
        Assert.Equal(7, f.CountSince(pause, AllFinish));
        Assert.Equal(frozen, f.Live(AllFinish).Where(x => x.Seq <= pause).Take(10).Select(x => x.AthleteId).ToList()); // ekran sabit
        // "Devam": son 10, en yeni önce.
        Assert.Equal(Enumerable.Range(3, 10).Reverse(), f.Live(AllFinish, 0, 10).Select(x => x.AthleteId));
        // Kontrol noktası süzgecinde bu sürede yeni geçiş yok.
        Assert.Equal(0, f.CountSince(pause, new SpeakerFilter(0, SpeakerPointMode.Checkpoint, Cp)));
    }

    [Fact]
    public void Sonuc_hesaplanmadan_gosterilmez_resmi_start_sonradan_verilince_finis_gelir()
    {
        var e = Engine(gun: false);
        var f = new SpeakerFeed(e);
        Live(e, f, 1, Start, Gun.AddSeconds(4));
        Live(e, f, 1, FinA, Gun.AddMinutes(44));
        Assert.Equal(0, f.Process()); // sonuç henüz hesaplanmadı: bekler
        Assert.True(f.PendingCount > 0);
        Recalc(e, f);
        Assert.Empty(f.Live(AllFinish)); // resmi start yok: geçerli finiş yok, süre uydurulmaz
        e.UpsertRace(new Race(R10, "10K", 1, 10000, 1, Gun, 0));
        Recalc(e, f);
        var only = Assert.Single(f.Live(AllFinish));
        Assert.Equal(1, only.AthleteId);
        Assert.Equal(TimeSpan.FromMinutes(44), f.BuildTile(only)!.GunTime);
    }

    [Fact]
    public void Start_mati_yoksa_mat_time_uydurulmaz()
    {
        var e = Engine();
        var f = new SpeakerFeed(e);
        Live(e, f, 7, FinA, Gun.AddMinutes(47));
        Recalc(e, f);
        var tile = f.BuildTile(Assert.Single(f.Live(AllFinish)))!;
        Assert.Equal(TimeSpan.FromMinutes(47), tile.GunTime);
        Assert.Null(tile.MatTime);
        Assert.Null(tile.FinishStatus);
    }

    [Fact]
    public void Sonradan_gecersiz_olan_finis_sure_gostermez()
    {
        var e = Engine();
        var f = new SpeakerFeed(e);
        Live(e, f, 3, Start, Gun.AddSeconds(4));
        Live(e, f, 3, FinA, Gun.AddMinutes(41));
        Recalc(e, f);
        var entry = Assert.Single(f.Live(AllFinish));
        var a = e.GetAthlete(3)!;
        e.UpsertAthlete(a with { StatusOverride = AthleteStatus.Dsq });
        e.Recalculate();
        var tile = f.BuildTile(entry)!;
        Assert.Equal(AthleteStatus.Dsq, tile.FinishStatus);
        Assert.Null(tile.GunTime);
        Assert.Null(tile.OverallRank);
    }

    [Fact]
    public void Akis_yalnizca_okur_sonuclar_degismez()
    {
        var e = Engine();
        var f = new SpeakerFeed(e);
        for (int i = 1; i <= 10; i++)
        {
            Live(e, f, i, Start, Gun.AddSeconds(i));
            Live(e, f, i, Cp, Gun.AddMinutes(20 + i));
            Live(e, f, i, FinA, Gun.AddMinutes(40 + i));
        }
        e.Recalculate();
        var before = e.Athletes.Select(a => e.GetResult(a.Id)).ToList();
        long raw = e.ProcessedReads;
        f.NotifyResultsChanged(e.Athletes.Select(a => a.Id));
        f.Process();
        f.History(AllFinish);
        f.History(new SpeakerFilter(0, SpeakerPointMode.Checkpoint, Cp));
        f.Search("5", AllFinish);
        foreach (var x in f.Live(AllFinish)) f.BuildTile(x);
        Assert.Equal(raw, e.ProcessedReads);
        Assert.Empty(e.Recalculate()); // akış hiçbir sporcuyu yeniden hesaplatmadı
        Assert.Equal(before, e.Athletes.Select(a => e.GetResult(a.Id)).ToList());
    }

    [Fact]
    public void Gogus_no_aramasi_gecmis_dahil_bulur_bilinmeyeni_bildirir()
    {
        var e = Engine();
        Imported(e, 4, Start, Gun.AddSeconds(4));
        Imported(e, 4, FinA, Gun.AddMinutes(39));
        e.Recalculate();
        var f = new SpeakerFeed(e);
        var found = f.Search("4", AllFinish)!.Value;
        Assert.Equal("4", found.Athlete.Bib);
        Assert.Single(found.Entries);
        Assert.Empty(f.Search("5", AllFinish)!.Value.Entries); // henüz bitirmedi
        Assert.Null(f.Search("99999", AllFinish));
    }

    /// <summary>
    /// Regresyon (geliştirme sırasında yoğun finiş testinde bulundu): aynı geçişin okumaları karışık sırayla gelince (ör. aynı noktada iki reader)
    /// kayıt ilk İŞLENEN okumanın zamanında kalıyordu; sıra yanlış oluyordu. Kayıt, geçişin ilk görülme zamanına taşınmalı.
    /// </summary>
    [Fact]
    public void Karisik_sirada_gelen_okumalarda_gecis_zamani_ilk_gorulmedir()
    {
        var e = Engine();
        var f = new SpeakerFeed(e);
        Live(e, f, 1, Start, Gun.AddSeconds(1));
        Live(e, f, 2, Start, Gun.AddSeconds(2));
        Recalc(e, f);
        var t = Gun.AddMinutes(45);
        Live(e, f, 1, FinA, t.AddSeconds(2.0)); // 1'in geç okuması önce gelir
        Live(e, f, 2, FinA, t.AddSeconds(1.0));
        Recalc(e, f);
        Assert.Equal([1, 2], f.Live(AllFinish).Select(x => x.AthleteId));
        Live(e, f, 1, FinA, t); // 1'in ilk görülmesi sonra gelir
        Recalc(e, f);
        var live = f.Live(AllFinish);
        Assert.Equal([2, 1], live.Select(x => x.AthleteId));
        Assert.Equal(t, live[1].PassTime);
        Assert.Equal(2, live.Count);
        Assert.Equal(e.GetResult(1)!.FinishTime, live[1].PassTime);
    }

    // ---------------- EventRuntime ile uçtan uca: canlı TCP okuması vs. çevrimdışı dosya ----------------

    private static readonly RuntimeOptions Fast = new()
    {
        Backoff = [TimeSpan.FromMilliseconds(50)],
        ConnectTimeout = TimeSpan.FromSeconds(2),
        SimSpeed = 2000,
    };

    private static async Task WaitUntil(Func<bool> condition, string what, int seconds = 20)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.Elapsed > TimeSpan.FromSeconds(seconds)) throw new TimeoutException($"Zaman aşımı: {what}");
            await Task.Delay(15);
        }
    }

    private static string Line(string chip, DateTime t) => IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, t);

    [Fact]
    public async Task Canli_reader_okumasi_spikere_duser_ice_aktarilan_dosya_dusmez()
    {
        using var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        await using var server = new TcpSimulatorServer();
        await using var rt = TestEvents.CreateNew(dir.File("yaris.tcc"), "Spiker", DataClass.Real, log, Fast);
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish);
        var a1 = rt.SaveAthlete(new Athlete(0, "101", Chip(101), "Ayşe", "Yılmaz", race.Id, "TUR", "", "K", "30-34", null));
        var a2 = rt.SaveAthlete(new Athlete(0, "102", Chip(102), "Ali", "Kaya", race.Id, "TUR", "", "E", "30-34", null));
        var a3 = rt.SaveAthlete(new Athlete(0, "103", Chip(103), "Can", "Ak", race.Id, "TUR", "", "E", "30-34", null));
        var reader = rt.SaveReader(new ReaderConfig(0, "Finish", "127.0.0.1", server.Port, finish.Id, true));
        rt.SetGun(race.Id, Gun, "test");

        // Spiker ekranı açılmadan önceki canlı finiş: geçmiştir.
        rt.ConnectAll();
        await WaitUntil(() => server.ClientCount == 1, "reader bağlansın");
        await server.SendLineAsync(Line(a1.ChipId, Gun.AddMinutes(40)));
        await WaitUntil(() => rt.Db.RawCount == 1, "ilk satır");
        await rt.FlushAsync(TimeSpan.FromSeconds(5));

        using var sub = new SpeakerSubscription(rt);
        var feed = sub.Feed;
        // Pencere açıkken: canlı finiş (a2) ve USB ile içe aktarılan eski kayıt (a3).
        await server.SendLineAsync(Line(a2.ChipId, Gun.AddMinutes(42)));
        await server.SendLineAsync(Line(a2.ChipId, Gun.AddMinutes(42).AddSeconds(1))); // tekrar okuma
        await WaitUntil(() => rt.Db.RawCount == 3, "canlı satırlar");
        await rt.FlushAsync(TimeSpan.FromSeconds(5));
        string file = dir.File("usb.txt");
        File.WriteAllLines(file, [Line(a3.ChipId, Gun.AddMinutes(41))]);
        var imp = rt.ImportPassFile(file, reader.Config.Id);
        Assert.Equal(1, imp.Added);
        rt.RecalculateNow();
        await WaitUntil(() => { feed.Process(); return feed.Live(SpeakerFilter.Default).Count >= 1 && feed.PendingCount == 0; }, "canlı geçiş işlensin");

        var live = feed.Live(SpeakerFilter.Default);
        var only = Assert.Single(live);
        Assert.Equal(a2.Id, only.AthleteId);
        Assert.Equal(Gun.AddMinutes(42), only.PassTime);
        Assert.Equal(3, rt.Engine.FinishedCount); // sonuçlar: üçü de bitirdi (spiker yalnızca görüntüler)
        Assert.Equal(3, feed.History(SpeakerFilter.Default).Count);
    }
}
