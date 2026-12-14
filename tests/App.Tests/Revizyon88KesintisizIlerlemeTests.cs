using Timing.App;
using Timing.App.Manual;
using Timing.App.Tracking;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 88: Parkur Takibi'nde eksik kontrol noktası geçişi tahmini konumu DURDURMAZ. Kök neden: tahmini konum son gerçek geçişten sonraki
/// ilk kontrol noktasında (gerçek geçişi gelene kadar) tutuluyordu; o noktanın kaydı yoksa sporcu orada donuyor, arkadan gelenler geçince ilk
/// üçten düşüyor ve ancak gerçek FINISH zamanında FINISH'te yeniden beliriyordu ("20K / 25K'dan FINISH'e atlama"). Şimdi konum parkur boyunca
/// sürer; gerçek FINISH zamanı gelmeden FINISHED verilmez ve konum bitiş çizgisine oturmaz. Canlı mod aynı motoru kullanır.
/// </summary>
[Collection(TrackingPerformanceCollection.Name)]
public class Revizyon88KesintisizIlerlemeTests(ITestOutputHelper output)
{
    private static readonly DateTime Gun = new(2026, 11, 8, 9, 0, 0);
    private const double M = 42195;

    private static TrackRace Course(double meters, params double[] checkpoints)
    {
        var pts = new List<TrackPoint> { new(0, 1, "START", PointKind.Start, 0) };
        foreach (double c in checkpoints) pts.Add(new TrackPoint(pts.Count, pts.Count + 1, $"{c / 1000:0.#}K", PointKind.Checkpoint, c));
        pts.Add(new TrackPoint(pts.Count, pts.Count + 1, "Finish", PointKind.Finish, meters));
        return new TrackRace(1, $"{meters / 1000:0.###}K", meters, 1, Gun, pts);
    }

    private static TrackRace Marathon() => Course(M, 5000, 10000, 15000, 20000, 21097.5, 25000, 30000, 35000, 40000);

    /// <summary>Sabit tempolu sporcu: verilen noktalarda gerçek geçiş (dakika/km), FINISH dahil.</summary>
    private static TrackAthlete Runner(int id, TrackRace race, double secPerKm, Func<double, bool> has, double finishFactor = 1)
    {
        var passes = race.Points.Where(p => p.Role != PointKind.Start && (p.Role == PointKind.Finish || has(p.Meters)))
            .Select(p => new TrackPass(p.Index, p.Meters, Gun.AddSeconds(p.Meters / 1000 * secPerKm * (p.Role == PointKind.Finish ? finishFactor : 1)))).ToList();
        return new TrackAthlete(id, id.ToString(), "Sporcu " + id, "TUR", GenderClass.Male, 1, 0, Gun, passes, false, "", passes.Last().Time);
    }

    private static TrackingRaceData Data(TrackRace race, params TrackAthlete[] a) => new() { EventName = "test", Races = [race], Athletes = a };

    private static TrackState? At(LiveTracker tr, TrackingRaceData full, int id, DateTime clock) =>
        tr.Compute(full.Until(clock), 1, GenderClass.Male, clock, null, null, null).Top.FirstOrDefault(t => t.Athlete.Id == id);

    [Theory]
    [InlineData(PredictionMethod.ConstantAverage)]
    [InlineData(PredictionMethod.LastSegment)]
    [InlineData(PredictionMethod.WeightedSegments)]
    [InlineData(PredictionMethod.HistoricalProfile)]
    public void Yirmi_bes_K_sonrasi_gecis_yoksa_sporcu_FINISHe_atlamaz_parkurda_ilerler(PredictionMethod method)
    {
        var race = Marathon();
        var leader = Runner(1, race, 180, m => m <= 25000);   // 3:00/km; 25K sonrası ara geçiş yok, FINISH 2:06:35
        var data = Data(race, leader);
        var tr = new LiveTracker { Method = method };
        double prev = 25000;
        var finish = leader.FinishTime!.Value;
        var p25 = Gun.AddSeconds(25 * 180);
        for (int i = 1; i < 40; i++)
        {
            var t = p25 + (finish - p25) * i / 40.0;
            var s = At(tr, data, 1, t);
            Assert.NotNull(s);                                            // ilk üçten düşmez (tek sporcu)
            Assert.False(s.Finished);                                     // gerçek FINISH zamanı gelmeden FINISHED yok
            Assert.True(s.Meters < M, $"{t:HH:mm:ss} {s.Meters}");        // bitiş çizgisine oturmaz
            Assert.True(s.Meters >= prev - 0.01, $"geri gitti {prev} → {s.Meters}");
            Assert.True(s.Meters > 25000 + 0.8 * (t - p25).TotalSeconds * 1000 / 180 - 1, $"{t:HH:mm:ss}: {s.Meters} (durdu)");
            prev = s.Meters;
        }
        var mid = At(tr, data, 1, Gun.AddSeconds(33 * 180))!;
        Assert.Equal(33000, mid.Meters, 0);                               // 30K geçildi, 33 km'de — 30K'da donmuyor
        Assert.NotEqual(TrackConfidence.Good, mid.Confidence);            // eksik geçiş: tahmini, güvenilirlik düşük
        Assert.Contains("30K", mid.Note);
        Assert.Equal("35K", mid.NextPointName);
        var done = At(tr, data, 1, finish)!;
        Assert.True(done.Finished);                                       // gerçek FINISH zamanında işlenir
        Assert.Equal(M, done.Meters);
    }

    [Fact]
    public void Otuz_ve_otuz_bes_eksik_kirk_K_gercek_gecisi_konumu_duzeltir()
    {
        var race = Marathon();
        // 30K ve 35K yok; 40K'ya beklenenden geç geliyor (yavaşladı).
        var a = Runner(1, race, 180, m => m is not (30000 or 35000));
        var slow = a with { Passes = [.. a.Passes.Select(p => p.Meters == 40000 ? p with { Time = Gun.AddSeconds(40 * 180 + 300) } : p)] };
        var data = Data(race, slow);
        var tr = new LiveTracker { Method = PredictionMethod.WeightedSegments };
        var before = At(tr, data, 1, Gun.AddSeconds(40 * 180 + 299))!;
        Assert.True(before.Meters > 40000);                               // tahmin 40K'yı geçmişti (eksik noktalarda durmadı)
        var after = At(tr, data, 1, Gun.AddSeconds(40 * 180 + 300))!;
        Assert.Equal(40000, after.Meters, 3);                             // gerçek 40K geçişi gelince konum düzeltildi
        Assert.Equal(TrackConfidence.Good, after.Confidence);
        var between = At(tr, data, 1, Gun.AddSeconds(32 * 180))!;
        Assert.InRange(between.Meters, 30000.0, 35000.0);                 // 25K–40K arası gerçek geçişler sonradan bilinmiyor
    }

    [Theory]
    [InlineData(5000.0)]
    [InlineData(10000.0)]
    [InlineData(21097.5)]
    [InlineData(42195.0)]
    [InlineData(15500.0)]
    public void Butun_mesafelerde_son_gercek_gecisten_finishe_kadar_kesintisiz(double meters)
    {
        // Yalnızca ilk kontrol noktası gerçek; geri kalan uzun bölüm tahmini.
        var race = Course(meters, meters * 0.2, meters * 0.5, meters * 0.8);
        var a = Runner(1, race, 200, m => m <= meters * 0.2 + 1);
        var tr = new LiveTracker { Method = PredictionMethod.ConstantAverage };
        var data = Data(race, a);
        var t08 = Gun.AddSeconds(meters * 0.8 / 1000 * 200);
        Assert.Equal(meters * 0.8, At(tr, data, 1, t08)!.Meters, 0);
        var late = At(tr, data, 1, a.FinishTime!.Value.AddSeconds(-1))!;
        Assert.False(late.Finished);
        Assert.InRange(late.Meters, meters - 20, meters - 0.01);
    }

    [Fact]
    public void Tahmini_bitirisi_gecen_sporcu_FINISHED_olmaz_bitis_dogrulanmadi_yazar()
    {
        var race = Marathon();
        var a = Runner(1, race, 180, m => m <= 25000, finishFactor: 1.2);   // gerçek FINISH çok daha geç
        var data = Data(race, a);
        var tr = new LiveTracker { Method = PredictionMethod.ConstantAverage };
        var s = At(tr, data, 1, Gun.AddSeconds(M / 1000 * 180 + 600))!;
        Assert.False(s.Finished);
        Assert.True(s.Meters < M);
        Assert.Contains("doğrulanmadı", s.Note);
        Assert.True(s.PredictedFinishSeconds > (s.ElapsedSeconds - 1));
    }

    [Fact]
    public void Butun_oynatma_hizlarinda_ve_ileri_geri_sarmada_ayni_konum()
    {
        var race = Marathon();
        var runners = new[]
        {
            Runner(1, race, 178, m => m <= 25000), Runner(2, race, 181, m => m is not (30000 or 35000)), Runner(3, race, 185, _ => true),
            Runner(4, race, 190, m => m <= 20000),
        };
        var data = Data(race, runners);
        var tr = new LiveTracker { Method = PredictionMethod.WeightedSegments };
        var range = ReplayPlayer.RangeFor(data, 1);
        Assert.NotNull(range);
        foreach (int speed in ReplayPlayer.Speeds)
        {
            var player = new ReplayPlayer();
            player.Load(range);
            player.SetSpeed(speed);
            player.Play();
            var last = new Dictionary<int, (DateTime T, double M, DateTime? Pass)>();
            int ticks = 0;
            while (player.Playing && ticks++ < 200_000)
            {
                player.Advance(TimeSpan.FromMilliseconds(250));
                var snap = tr.Compute(data.Until(player.Clock), 1, GenderClass.Male, player.Clock, null, null, null);
                foreach (var s in snap.Top)
                {
                    var me = runners.First(r => r.Id == s.Athlete.Id);
                    Assert.True(s.Finished == (player.Clock >= me.FinishTime), $"{speed}x {s.Athlete.Id} {player.Clock:HH:mm:ss}");
                    if (!s.Finished) Assert.True(s.Meters < M);
                    var passTime = s.LastPass?.Time;
                    if (last.TryGetValue(s.Athlete.Id, out var p) && p.Pass == passTime && !s.Finished)
                    {
                        // Tahmin ileri sıçramaz: yeni gerçek geçiş yokken adım başına en çok fiziksel hız sınırı kadar (gerçek geçiş / FINISH düzeltmesi ayrı).
                        double dt = (player.Clock - p.T).TotalSeconds;
                        Assert.True(s.Meters - p.M <= PacePredictor.MaxSpeed * dt + 1, $"{speed}x sporcu {s.Athlete.Id}: {p.M:0} → {s.Meters:0} ({dt:0} sn)");
                    }
                    last[s.Athlete.Id] = (player.Clock, s.Meters, passTime);
                }
            }
            Assert.True(player.AtEnd, $"{speed}x sona ulaşmadı");
            Assert.Equal(3, last.Count);                           // ilk üç gösterilir (en yavaş 4. sporcu hiç girmez)
        }

        // İleri / geri sarma: aynı saatte, oynatarak varılan konumla doğrudan hesap aynı.
        var seek = new ReplayPlayer();
        seek.Load(range);
        foreach (double f in new[] { 0.9, 0.3, 0.75, 0.1, 0.6 })
        {
            seek.Seek(f);
            var direct = tr.Compute(data.Until(seek.Clock), 1, GenderClass.Male, seek.Clock, null, null, null);
            var again = tr.Compute(data.Until(seek.Clock), 1, GenderClass.Male, seek.Clock, null, null, null);
            Assert.Equal(direct.Top.Select(t => (t.Athlete.Id, Math.Round(t.Meters, 3))), again.Top.Select(t => (t.Athlete.Id, Math.Round(t.Meters, 3))));
            Assert.All(direct.Top, t => Assert.Equal(t.Finished, seek.Clock >= runners.First(r => r.Id == t.Athlete.Id).FinishTime));
        }
    }

    [Fact]
    public void Motorun_FINISH_saymadigi_bitis_okumasi_sporcuyu_FINISHe_tasimaz()
    {
        // Gerçek kopyadaki örüntü: 5K, 10K, sonra fiziksel olarak imkânsız erken bitiş halısı okuması; motor FINISH saymadı (FinishTime yok).
        var race = Marathon();
        var a = new TrackAthlete(1, "1", "S", "TUR", GenderClass.Male, 1, 0, Gun,
            [new TrackPass(1, 5000, Gun.AddSeconds(1443)), new TrackPass(2, 10000, Gun.AddSeconds(2869)), new TrackPass(10, M, Gun.AddSeconds(4435))], false, "", null);
        var tr = new LiveTracker { Method = PredictionMethod.ConstantAverage };
        var s = tr.StateOf(a, race, 4500, null, new HashSet<int>());
        Assert.False(s.Finished);
        Assert.InRange(s.Meters, 15000.0, 16500.0);                          // 10K'dan sonra kendi temposuyla (~3,49 m/sn)
        Assert.Equal(10000, s.LastPass!.Meters);
    }

    [Fact]
    public void Uzunlugu_tanimsiz_mesafede_sahte_konum_yok()
    {
        var race = new TrackRace(1, "Tekerlekli", 0, 1, Gun, [new(0, 1, "START", PointKind.Start, 0), new(1, 2, "5K", PointKind.Checkpoint, 5000), new(2, 3, "Finish", PointKind.Finish, 0)]);
        var a = new TrackAthlete(1, "1", "S", "TUR", GenderClass.Male, 1, 0, Gun, [new TrackPass(1, 5000, Gun.AddSeconds(900))], false, "", null);
        var snap = new LiveTracker().Compute(Data(race, a), 1, GenderClass.Male, Gun.AddSeconds(1200), null, null, null);
        Assert.Empty(snap.Top);
        Assert.Contains("uzunluğu", snap.Message);
    }

    // ---------------- gerçek geçmiş maraton kopyası ----------------

    public static IEnumerable<object[]> Folders() => Revizyon35GercekYarisTests.Folders();

    [Theory]
    [MemberData(nameof(Folders))]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Gercek_maraton_kopyasinda_eksik_gecis_senaryolari_kesintisiz(string real)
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
        await using var rt = EventRuntime.Open(Path.Combine(copy, RaceFolder.DbFileName), new AppLog(dir.File("kopya.log")), new RuntimeOptions { FolderServices = false });
        rt.RecalculateNow();
        long raw = rt.Db.RawCount;
        var full = rt.TrackingSnapshot();
        int checkedRaces = 0;
        foreach (var race in full.Races.Where(r => r.Meters >= 20000 && r.Points.Count(p => p.Role == PointKind.Checkpoint && p.Meters > 25000) >= 2))
        {
            foreach (var g in new[] { GenderClass.Male, GenderClass.Female })
            {
                var top = full.Athletes.Where(a => a.RaceId == race.Id && a.Gender == g && a.Finished && a.OfficialStart is not null)
                    .OrderBy(a => a.FinishTime!.Value - a.OfficialStart!.Value).Take(10).ToList();
                if (top.Count < 3) continue;
                var leader = top[0];
                var scenarios = new (string Name, Func<TrackPass, bool> Keep)[]
                {
                    ("bütün noktalar", _ => true),
                    ("25K sonrası ara geçiş yok", p => p.Meters <= 25000 || p.Meters >= race.Meters),
                    ("30K ve 35K yok", p => p.Meters is not (30000 or 35000)),
                    ("son ara geçiş ile FINISH arası uzun", p => p.Meters <= race.Meters * 0.5 || p.Meters >= race.Meters),
                };
                foreach (var (name, keep) in scenarios)
                {
                    // Senaryo bütün sporculara uygulanır (o noktaların reader'ı kayıt üretmemiş gibi) — yalnızca bellekteki kopya.
                    var data = new TrackingRaceData
                    {
                        EventName = full.EventName, Races = full.Races,
                        Athletes = [.. full.Athletes.Where(a => a.RaceId == race.Id).Select(a => a with { Passes = [.. a.Passes.Where(keep)] })],
                    };
                    var tr = new LiveTracker { Method = PredictionMethod.WeightedSegments };
                    var s0 = leader.OfficialStart!.Value;
                    double prev = 0;
                    var finishOf = data.Athletes.ToDictionary(x => x.Id, x => x.FinishTime);
                    for (int i = 1; i <= 120; i++)
                    {
                        var t = s0 + (leader.FinishTime!.Value - s0) * i / 120.0 - (i == 120 ? TimeSpan.FromSeconds(1) : TimeSpan.Zero);
                        var cut = data.Until(t);
                        var snap = tr.Compute(cut, race.Id, g, t, null, null, null);
                        // Gösterilen ilk üç: gerçek FINISH zamanı gelmeden FINISHED yok, bitiş çizgisinde değil.
                        foreach (var x in snap.Top)
                        {
                            bool done = finishOf[x.Athlete.Id] is { } f && t >= f;
                            Assert.True(x.Finished == done, $"{race.Name} {g} {name}: {t:HH:mm:ss} #{x.Athlete.Bib} FINISHED={x.Finished}");
                            if (!x.Finished) Assert.True(x.Meters < race.Meters, $"{race.Name} {g} {name}: {t:HH:mm:ss} #{x.Athlete.Bib} bitiş çizgisinde");
                        }
                        // Lider (en hızlı bitiren; grupta ilk üçün dışında kalabilir) parkurda kesintisiz ilerler.
                        var st = tr.StateOf(cut.Athletes.First(x => x.Id == leader.Id), race, (t - s0).TotalSeconds, null, new HashSet<int>());
                        Assert.False(st.Finished, $"{race.Name} {g} {name}: {t:HH:mm:ss} FINISH gelmeden FINISHED");
                        Assert.True(st.Meters < race.Meters, $"{race.Name} {g} {name}: {t:HH:mm:ss} bitiş çizgisinde ({st.Meters})");
                        if (st.LastPass is not null) Assert.True(st.Meters >= prev - 3000, $"{race.Name} {g} {name}: {prev:0} → {st.Meters:0} ({t:HH:mm:ss})");
                        prev = Math.Max(prev, st.Meters);
                    }
                    var end = tr.StateOf(data.Until(leader.FinishTime!.Value).Athletes.First(x => x.Id == leader.Id), race, (leader.FinishTime!.Value - s0).TotalSeconds, null, new HashSet<int>());
                    Assert.True(end.Finished, $"{race.Name} {g} {name}: gerçek FINISH zamanında işlenmedi");
                    Assert.True(prev > race.Meters * 0.9, $"{race.Name} {g} {name}: FINISH'ten önce en çok {prev:0} m — parkurda ilerlemedi");
                    output.WriteLine($"{race.Name} {g} {name}: en hızlı bitiren, FINISH öncesi en ileri {prev:0} m / {race.Meters:0} m");
                }
                checkedRaces++;
            }
        }
        output.WriteLine($"{Path.GetFileName(real)}: {checkedRaces} mesafe / klasman denetlendi.");
        Assert.Equal(raw, rt.Db.RawCount);   // ham okumalar değişmedi
    }
}
