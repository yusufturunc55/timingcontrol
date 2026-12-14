using Timing.App;
using Timing.App.Manual;
using Timing.App.Tracking;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 86: Parkur Takibi geçmiş yarış oynatma. Oynatıcı seçili mesafenin resmi START'ında (00:00:00) bekler; Oynat / Duraklat / Durdur /
/// Baştan Başlat, zaman çubuğu ileri / geri, 1x–50x hız; oynatma görüntüsüne yalnızca o ana kadarki gerçek geçişler girer (tahmin gelecekteki
/// geçiş / bitirişi bilmez); oynatma kayıt yazmaz, merkezi sunucuya olay göndermez. Gerçek geçmiş yarış KOPYASINDA baştan sona oynatma
/// (<c>YBT_R35_REAL</c>; yoksa denetimsiz geçer).
/// </summary>
public class Revizyon86OynatmaTests(ITestOutputHelper output)
{
    private static readonly DateTime Gun = new(2026, 11, 8, 9, 0, 0);
    private const double L = 10000;

    private static TrackRace Race(int id, DateTime? gun) => new(id, id == 1 ? "10K" : "5K", L, 1, gun,
    [
        new TrackPoint(0, 1, "START", PointKind.Start, 0),
        new TrackPoint(1, 2, "5K", PointKind.Checkpoint, 5000),
        new TrackPoint(2, 3, "Finish", PointKind.Finish, L),
    ]);

    private static TrackAthlete A(int id, GenderClass g, double k5, double fin, int raceId = 1, DateTime? start = null)
    {
        var s = start ?? Gun;
        return new(id, id.ToString(), "Sporcu " + id, "TUR", g, raceId, 0, s,
            [new TrackPass(1, 5000, s.AddSeconds(k5)), new TrackPass(2, L, s.AddSeconds(fin))], false, "", s.AddSeconds(fin));
    }

    private static TrackingRaceData Data() => new()
    {
        EventName = "oynatma",
        Races = [Race(1, Gun), Race(2, Gun.AddMinutes(30))],
        Athletes =
        [
            A(1, GenderClass.Male, 900, 1800), A(2, GenderClass.Male, 950, 1900), A(3, GenderClass.Male, 1000, 2000), A(4, GenderClass.Male, 1100, 2300),
            A(5, GenderClass.Female, 1000, 2100), A(6, GenderClass.Female, 1050, 2200), A(7, GenderClass.Female, 1200, 2500),
            A(8, GenderClass.Male, 700, 1400, raceId: 2, start: Gun.AddMinutes(30)),
        ],
    };

    [Fact]
    public void Oynatma_araligi_mesafenin_resmi_startindan_ve_son_gecisinden()
    {
        var d = Data();
        var r1 = ReplayPlayer.RangeFor(d, 1)!.Value;
        Assert.Equal(Gun, r1.From);
        Assert.Equal(Gun.AddSeconds(2500).AddMinutes(1), r1.To);
        var r2 = ReplayPlayer.RangeFor(d, 2)!.Value;   // her mesafe kendi resmi START'ı
        Assert.Equal(Gun.AddMinutes(30), r2.From);
        Assert.Null(ReplayPlayer.RangeFor(new TrackingRaceData { EventName = "x", Races = [Race(1, null)], Athletes = [] }, 1));
    }

    [Fact]
    public void Oynat_duraklat_durdur_bastan_hiz_ve_zaman_cubugu()
    {
        var p = new ReplayPlayer();
        p.Load(ReplayPlayer.RangeFor(Data(), 1));
        // Açılışta START'ta bekler: kronometre 00:00:00.
        Assert.Equal(TimeSpan.Zero, p.Elapsed);
        Assert.False(p.Playing);
        Assert.False(p.Advance(TimeSpan.FromSeconds(1)));   // oynatılmıyorken saat ilerlemez

        p.Play();
        Assert.True(p.Advance(TimeSpan.FromSeconds(1)));
        Assert.Equal(TimeSpan.FromSeconds(1), p.Elapsed);
        foreach (int s in ReplayPlayer.Speeds)
        {
            p.SetSpeed(s);
            var before = p.Elapsed;
            p.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(TimeSpan.FromSeconds(s), p.Elapsed - before);   // kronometre ve geçişler aynı hızla
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => p.SetSpeed(3));
        p.SetSpeed(1);
        Assert.Equal(TimeSpan.FromSeconds(89), p.Elapsed);   // 1 + (1 + 2 + 5 + 10 + 20 + 50)
        Assert.True(p.Advance(TimeSpan.FromMinutes(5)));       // pencere donup açılınca: tek turda en çok 2 sn işlenir
        Assert.Equal(TimeSpan.FromSeconds(91), p.Elapsed);

        p.Pause();
        var paused = p.Clock;
        p.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(paused, p.Clock);

        p.Seek(0.5);   // ileri
        Assert.Equal(p.From + TimeSpan.FromTicks((p.To - p.From).Ticks / 2), p.Clock);
        p.Seek(0.1);   // geri
        Assert.True(p.Clock < p.From + TimeSpan.FromTicks((p.To - p.From).Ticks / 2));
        Assert.False(p.Playing);

        p.Stop();
        Assert.Equal(TimeSpan.Zero, p.Elapsed);
        Assert.False(p.Playing);
        p.Restart();
        Assert.True(p.Playing);
        Assert.Equal(TimeSpan.Zero, p.Elapsed);

        // Sonda kendiliğinden durur; Oynat yeniden baştan başlatır.
        p.SeekTo(p.To.AddSeconds(-1));
        p.SetSpeed(50);
        p.Advance(TimeSpan.FromSeconds(1));
        Assert.True(p.AtEnd);
        Assert.False(p.Playing);
        p.Play();
        Assert.Equal(TimeSpan.Zero, p.Elapsed);
        Assert.True(p.Playing);
    }

    [Fact]
    public void Oynatmada_tahmin_gelecekteki_gecisi_ve_bitirisi_bilmez_ileri_geri_yeniden_hesaplanir()
    {
        var d = Data();
        var p = new ReplayPlayer();
        p.Load(ReplayPlayer.RangeFor(d, 1));
        var tracker = new LiveTracker();
        TrackSnapshot At(DateTime clock) => tracker.Compute(d.Until(clock), 1, GenderClass.Male, clock, null, null, null);

        var s0 = At(p.Clock);
        Assert.Equal(0, s0.ElapsedSeconds);
        Assert.All(s0.Top, t => Assert.Null(t.LastPass));

        // 5K geçişinden hemen önce: sporcu 1'in 5K geçişi henüz yok; bitirişi bilinmiyor.
        var before = At(Gun.AddSeconds(899));
        Assert.All(before.Top, t => Assert.Null(t.LastPass));
        Assert.All(before.Top, t => Assert.False(t.Finished));
        var after = At(Gun.AddSeconds(901));
        Assert.Equal(1, after.Top[0].Athlete.Id);
        Assert.NotNull(after.Top[0].LastPass);
        Assert.All(after.Top, t => Assert.All(t.Athlete.Passes, x => Assert.True(x.Time <= Gun.AddSeconds(901))));
        // Bitirişten önce tahmini bitiriş gerçek bitirişle aynı olamaz (gerçek FINISH bilinmiyor) ve sporcu FINISH'te değil.
        Assert.False(after.Top[0].Finished);

        // İleri al → geri al: aynı an aynı sonuç (durum kalmaz).
        var mid1 = At(Gun.AddSeconds(1500));
        At(Gun.AddSeconds(2400));
        var mid2 = At(Gun.AddSeconds(1500));
        Assert.Equal(mid1.Top.Select(t => (t.Athlete.Id, t.Meters)), mid2.Top.Select(t => (t.Athlete.Id, t.Meters)));

        // Sonda: ilk üç gerçek bitiriş sırasıyla.
        var end = At(p.To);
        Assert.Equal([1, 2, 3], end.Top.Select(t => t.Athlete.Id));
        Assert.All(end.Top, t => Assert.True(t.Finished));
        // Kadın klasmanı ayrı.
        var women = tracker.Compute(d.Until(p.To), 1, GenderClass.Female, p.To, null, null, null);
        Assert.Equal([5, 6, 7], women.Top.Select(t => t.Athlete.Id));
    }

    [Fact]
    public void Oynatma_arayuzu_kayit_yazmaz_merkeze_olay_gondermez()
    {
        // Mimari denetim: Parkur Takibi penceresi yarış / start / sonuç yazan ve merkezi sunucuya gönderen API'leri çağırmaz.
        string root = RepoRoot();
        string src = File.ReadAllText(Path.Combine(root, "src", "Timing.Desktop", "CourseTrackingWindow.cs"));
        foreach (string forbidden in new[] { "GiveRaceStart", "GiveStart(", "SetGun(", "SetGroupGun(", "ResetRaces(", "CentralRaceClient", "OfficialStartsAsync",
                     "SaveManual", "ApplyManual", "SetOverride", "Db.", "ImportPass" })
            Assert.DoesNotContain(forbidden, src, StringComparison.Ordinal);
        string player = File.ReadAllText(Path.Combine(root, "src", "Timing.App", "Tracking", "ReplayPlayer.cs"));
        Assert.DoesNotContain("EventRuntime", player, StringComparison.Ordinal);
    }

    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    public static IEnumerable<object[]> Folders() => Revizyon35GercekYarisTests.Folders();

    [Theory]
    [MemberData(nameof(Folders))]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Gercek_gecmis_yaris_kopyasinda_bastan_sona_oynatma(string real)
    {
        if (real.Length == 0)
        {
            output.WriteLine("YBT_R35_REAL tanımlı değil ya da YBT.db yok: gerçek yarış kopyası DENETLENMEDİ.");
            return;
        }
        using var dir = new TempDir();
        string copy = dir.File("Kopya");
        Directory.CreateDirectory(copy);
        foreach (string f in Directory.EnumerateFiles(real, "YBT.db*").Where(f => !f.EndsWith(RaceLock.Extension, StringComparison.OrdinalIgnoreCase))) File.Copy(f, Path.Combine(copy, Path.GetFileName(f)));
        string db = Path.Combine(copy, RaceFolder.DbFileName);
        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("kopya.log")), new RuntimeOptions { FolderServices = false });
        rt.RecalculateNow();
        long raw = rt.Db.RawCount;
        var guns = rt.Engine.Races.ToDictionary(r => r.Id, r => r.GunTime);
        var data = TrackingRaceData.FromRuntime(rt);
        var tracker = new LiveTracker();
        int played = 0;
        foreach (var race in data.Races.Where(r => r.Meters > 0))
        {
            if (ReplayPlayer.RangeFor(data, race.Id) is not { } range) continue;
            // Oynatmada DNS / DNF / DQ kararı önceden bilinmez (Until): gerçek FINISH kaydı olan herkes bitirmiş görünür.
            var finishers = data.Athletes.Where(a => a.RaceId == race.Id && a.Finished && a.OfficialStart is not null).ToList();
            if (finishers.Count < 3 || !data.Athletes.Any(a => a.RaceId == race.Id && a.Passes.Any(p => p.Meters > 0 && p.Meters < race.Meters))) continue;
            var p = new ReplayPlayer();
            p.Load(range);
            p.SetSpeed(50);
            Assert.Equal(TimeSpan.Zero, p.Elapsed);
            foreach (var gender in new[] { GenderClass.Male, GenderClass.Female })
            {
                if (finishers.Count(a => a.Gender == gender) < 3) continue;
                p.Stop();
                const int Steps = 60;
                int knownBefore = -1, steps = 0;
                for (int i = 0; i <= Steps; i++)
                {
                    p.Seek(i / (double)Steps);
                    var cut = data.Until(p.Clock);
                    var s = tracker.Compute(cut, race.Id, gender, p.Clock, null, null, null);
                    Assert.Equal(p.Clock, s.Now);
                    // Gelecek veri yok: hiçbir geçiş / FINISH oynatma saatinden sonra değil.
                    Assert.All(cut.Athletes, a => Assert.All(a.Passes, x => Assert.True(x.Time <= p.Clock)));
                    Assert.All(cut.Athletes, a => Assert.True(a.FinishTime is null || a.FinishTime <= p.Clock));
                    int known = cut.Athletes.Where(a => a.RaceId == race.Id).Sum(a => a.Passes.Count);
                    Assert.True(known >= knownBefore, "geçişler zaman sırasıyla birikir");
                    knownBefore = known;
                    steps++;
                }
                // Sonda ilk üç = gerçek bitirişte en hızlı üç (resmi starttan).
                static double Net(TrackAthlete a) => (a.FinishTime!.Value - a.OfficialStart!.Value).TotalSeconds;
                var expected = finishers.Where(a => a.Gender == gender).Select(Net).Order().Take(3).ToList();
                var end = tracker.Compute(data.Until(p.To), race.Id, gender, p.To, null, null, null);
                Assert.All(end.Top, t => Assert.True(t.Finished));
                Assert.Equal(expected, end.Top.Select(t => Net(t.Athlete)).ToList());   // eşit derecede sıra değişebilir: dereceler karşılaştırılır
                // Oynatıcının kendi saatiyle (Advance, 50x) bir bölüm: kronometre ve geçişler aynı hızda.
                p.Stop();
                p.Play();
                for (int k = 0; k < 30; k++) p.Advance(TimeSpan.FromSeconds(2));
                var want = TimeSpan.FromSeconds(3000) < p.Length ? TimeSpan.FromSeconds(3000) : p.Length;
                Assert.Equal(want, p.Elapsed);
                output.WriteLine($"{Path.GetFileName(real)} / {race.Name} / {gender}: {steps} adımda baştan sona oynatıldı ({range.From:HH:mm:ss} → {range.To:HH:mm:ss}), " +
                    $"son ilk üç: {string.Join(", ", end.Top.Select(t => t.Athlete.Bib))}");
                played++;
            }
        }
        output.WriteLine($"{Path.GetFileName(real)}: {played} mesafe / klasman oynatıldı.");
        // Kayıtlar değişmedi: ham okuma, resmi startlar. Özgün klasör yalnızca kopyalanır (açık / canlı yarış dosyası kilitli olabilir —
        // özgün dosya hiç açılmaz).
        Assert.Equal(raw, rt.Db.RawCount);
        Assert.All(rt.Engine.Races, r => Assert.Equal(guns[r.Id], r.GunTime));
    }
}
