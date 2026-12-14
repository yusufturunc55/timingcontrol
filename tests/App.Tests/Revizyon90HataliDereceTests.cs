using Timing.App;
using Timing.App.Manual;
using Timing.App.Processing;
using Timing.App.Tracking;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 90: hatalı derece ve DQ sporcuların Parkur Takibi'nden çıkarılması. Kök nedenler: (1) yeniden oynatmada (<see cref="TrackingRaceData.Until"/>)
/// DNS / DNF / DQ kararı bilerek sıfırlanıyordu — DQ sporcu oynatmada görünüyordu; (2) mesafenin Finish halısında sporcu yarış sırasında okunduğunda
/// (ör. 15K'dan hemen sonra) motor bu okumayı finiş sayıyordu — kısa Gun / Mat Time ve Parkur Takibi'nde "bir anda FINISH'e / öne geçme". Şimdi:
/// sonrasında parkurda yarışa devam ettiği (≥ 2 ara nokta sırasıyla) finish okuması finiş sayılmaz; kronolojiye ters / olanaksız hızlı geçişler
/// ORTAK kuralla (<see cref="DegreeReview"/>: YBT Kontrol, YBT Asistan, Parkur Takibi) inceleme listesine girer ve tahmine verilmez; otomatik DQ yok.
/// Ham chip okuması hiçbir durumda değişmez.
/// </summary>
[Collection(TrackingPerformanceCollection.Name)]
public class Revizyon90HataliDereceTests(ITestOutputHelper output)
{
    private static readonly DateTime Gun = new(2026, 11, 8, 9, 0, 0);

    private static string Line(string chip, DateTime t) => IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, t);

    private static string Chip(string bib) => "0580000" + bib.PadLeft(5, '0');

    // ---------------- ortak kural (birim) ----------------

    private static CrossingSlot S(string name, PointKind role, double m, double? min, bool real = true) =>
        new(name, role, m, min is { } x ? Gun.AddMinutes(x) : null, real && min is not null);

    [Fact]
    public void Negatif_derece_ve_FINISHten_sonra_START_kesin_gecersiz_otomatik_DQ_yok()
    {
        var slots = new[] { S("Start", PointKind.Start, 0, 40), S("5K", PointKind.Checkpoint, 5000, 20), S("Finish", PointKind.Finish, 10000, 35) };
        var issues = CrossingValidity.Check(Gun, TimeSpan.FromMinutes(35), TimeSpan.FromMinutes(-5), slots, null);
        Assert.Contains(issues, i => i.Kind == CrossingIssueKind.NegativeTime && i.Invalid);
        Assert.Contains(issues, i => i.Kind == CrossingIssueKind.StartAfterFinish && i.Invalid);
        var ok = CrossingValidity.Check(Gun, TimeSpan.FromMinutes(35), TimeSpan.FromMinutes(34),
            [S("Start", PointKind.Start, 0, 1), S("5K", PointKind.Checkpoint, 5000, 18), S("Finish", PointKind.Finish, 10000, 35)], null);
        Assert.Empty(ok);
    }

    [Fact]
    public void Kronolojiye_ters_gecis_supheli_elle_girilen_gecis_denetlenmez()
    {
        var slots = new[] { S("5K", PointKind.Checkpoint, 5000, 25), S("7.5K", PointKind.Checkpoint, 7500, 20), S("Finish", PointKind.Finish, 10000, 40) };
        var i = Assert.Single(CrossingValidity.Check(Gun, null, null, slots, null));
        Assert.Equal(CrossingIssueKind.OutOfOrder, i.Kind);
        Assert.False(i.Invalid);
        Assert.Equal(1, i.Slot);
        Assert.Empty(CrossingValidity.Check(Gun, null, null, [slots[0], S("7.5K", PointKind.Checkpoint, 7500, 20, real: false), slots[2]], null));
    }

    private static IReadOnlyList<CrossingValidity.Segment> Runner(double secPerKm, params double[] km)
    {
        var slots = km.Select((k, i) => S($"{k}K", i == km.Length - 1 ? PointKind.Finish : PointKind.Checkpoint, k * 1000, k * secPerKm / 60)).ToArray();
        return [.. CrossingValidity.Segments(Gun, slots)];
    }

    [Fact]
    public void Hiz_siniri_mesafenin_kendi_verisinden_az_veride_hiz_denetimi_yok_metresi_supheli_etap_sporcuya_yazilmaz()
    {
        // az veri: model sınırsız (tek sporcunun hızına göre karar verilmez)
        Assert.Null(CrossingValidity.BuildModel(Enumerable.Range(0, 10).Select(i => Runner(240 + i, 2.5, 5, 7.5, 10))).Ceiling);

        var field = Enumerable.Range(0, 80).Select(i => Runner(180 + i * 3, 2.5, 5, 7.5, 10)).ToList();   // 3:00–7:00 dk/km
        var model = CrossingValidity.BuildModel(field);
        Assert.NotNull(model.Ceiling);
        Assert.InRange(model.Ceiling!.Value, 1000.0 / 180 * 1.5, 1000.0 / 180 * 2.5);   // en hızlı sporcunun temposundan (sabit değer yok)
        Assert.Empty(model.MetreSuspects);

        // en hızlı sporcu hiçbir zaman şüpheli değil; 2,5K → Finish 6 dakikada (75 km/sa) şüpheli
        var fast = new[] { S("2.5K", PointKind.Checkpoint, 2500, 7.5), S("5K", PointKind.Checkpoint, 5000, 15), S("7.5K", PointKind.Checkpoint, 7500, 22.5), S("Finish", PointKind.Finish, 10000, 30) };
        Assert.Empty(CrossingValidity.Check(Gun, TimeSpan.FromMinutes(30), null, fast, model));
        var bogus = new[] { S("2.5K", PointKind.Checkpoint, 2500, 12), S("5K", PointKind.Checkpoint, 5000, null), S("7.5K", PointKind.Checkpoint, 7500, null), S("Finish", PointKind.Finish, 10000, 18) };
        var i = Assert.Single(CrossingValidity.Check(Gun, TimeSpan.FromMinutes(18), null, bogus, model));
        Assert.Equal(CrossingIssueKind.ImpossibleSpeed, i.Kind);
        Assert.False(i.Invalid);
        Assert.Equal(3, i.Slot);

        // yanlış metreli nokta (5K gerçekte 3K'da): bütün sporcular 2.5K → 5K'da "olanaksız hızlı" → metre şüpheli, sporculara yazılmaz
        var wrong = Enumerable.Range(0, 80).Select(i =>
        {
            double p = 180 + i * 3;
            var slots = new[] { S("2.5K", PointKind.Checkpoint, 2500, 2.5 * p / 60), S("5K", PointKind.Checkpoint, 5000, 2.62 * p / 60), S("7.5K", PointKind.Checkpoint, 7500, 7.5 * p / 60), S("Finish", PointKind.Finish, 10000, 10 * p / 60) };
            return slots;
        }).ToList();
        var wm = CrossingValidity.BuildModel(wrong.Select(s => (IReadOnlyList<CrossingValidity.Segment>)[.. CrossingValidity.Segments(Gun, s)]));
        Assert.Contains((0, 1), wm.MetreSuspects);
        Assert.All(wrong, s => Assert.Empty(CrossingValidity.Check(Gun, null, null, s, wm)));
    }

    // ---------------- motor + Parkur Takibi + YBT Kontrol (gerçek EventRuntime) ----------------

    private sealed record Setup(TempDir Dir, EventRuntime Rt, int RaceId, int[] Readers);

    /// <summary>
    /// 10K: Start, 2.5K, 5K, 7.5K, Finish. 1–3 gerçek liderler; 4 yarış ortasında Finish halısında okunup yarışa devam ediyor; 5 Finish okumasından
    /// sonra yalnızca bir nokta (kronolojiye ters); 6 2.5K'dan 8 dakikada FINISH (olanaksız hız); 7 START halısına geç basmış (kısa Mat Time);
    /// 100–179 hız modeli için alan.
    /// </summary>
    private static async Task<Setup> CreateAsync(TempDir dir, string name = "r90")
    {
        Directory.CreateDirectory(Path.Combine(dir.Path, name));
        var rt = EventRuntime.CreateNew(Path.Combine(dir.Path, name, RaceFolder.DbFileName), name, DataClass.Real, new AppLog(dir.File(name + ".log")), new RuntimeOptions());
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        int fin = rt.MainFinish!.Id;
        rt.SaveCourse(race.Id, [new(0, "Start", PointKind.Start, 0), new(0, "2.5K", PointKind.Checkpoint, 2500), new(0, "5K", PointKind.Checkpoint, 5000),
            new(0, "7.5K", PointKind.Checkpoint, 7500), new(fin, "Finish", PointKind.Finish, 10000)]);
        var pts = rt.GetCourse(race.Id).Points.Select(p => p.Point).ToList();
        var readers = new int[5];
        for (int i = 0; i < pts.Count; i++)
        {
            bool main = pts[i].Id == fin;
            readers[i] = rt.SaveReader(new ReaderConfig(0, pts[i].Name + "-1", "10.0.0." + (10 + i), 10000 + i, pts[i].Id, false, ComputerName: main ? "" : "Saha PC " + i)).Config.Id;
        }
        var lines = new List<string>[5];
        for (int i = 0; i < 5; i++) lines[i] = [];
        void Add(string bib, string gender, params (int Slot, double Min)[] reads)
        {
            rt.SaveAthlete(new Athlete(0, bib, Chip(bib), "S" + bib, "K", race.Id, "TUR", "", gender, "", null));
            foreach (var (slot, min) in reads) lines[slot].Add(Line(Chip(bib), Gun.AddMinutes(min)));
        }
        Add("1", "E", (0, 0.1), (1, 8), (2, 16), (3, 24), (4, 32));
        Add("2", "E", (1, 9), (2, 18), (3, 27), (4, 36));
        Add("3", "E", (1, 10), (2, 20), (3, 30), (4, 40));
        Add("4", "E", (1, 11), (4, 14), (2, 22), (3, 33));                 // finish okuması, sonra 5K ve 7.5K → yarışa devam etti
        Add("5", "E", (1, 11), (4, 15), (2, 22));                          // finish okumasından sonra yalnızca 5K → inceleme
        Add("6", "E", (1, 12), (4, 20));                                   // 2.5K → Finish 7,5 km 8 dakikada → inceleme
        Add("7", "E", (0, 6), (1, 14), (2, 22), (3, 30), (4, 37.5));       // START halısına 6 dk geç: Mat 31:30 < 1 no'nun Mat'ı, Gun 37:30
        for (int i = 0; i < 80; i++)
        {
            double p = (330 + i * 3) / 60.0;                               // 5:30–9:27 dk/km
            Add((100 + i).ToString(), "E", (1, 2.5 * p), (2, 5 * p), (3, 7.5 * p), (4, 10 * p));
        }
        rt.SetGun(race.Id, Gun, "test");
        for (int i = 0; i < 5; i++)
        {
            string path = dir.File($"{name}-{i}.txt");
            File.WriteAllLines(path, lines[i]);
            rt.ImportPassFile(path, readers[i]);
        }
        rt.RecalculateNow();
        await Task.CompletedTask;
        return new Setup(dir, rt, race.Id, readers);
    }

    private static Athlete A(EventRuntime rt, string bib) => rt.Engine.Athletes.Single(a => a.Bib == bib);

    private static string[] Top3(EventRuntime rt, int raceId, DateTime at, TrackingRaceData? data = null) =>
        [.. new LiveTracker().Compute((data ?? rt.TrackingSnapshot()).Until(at), raceId, GenderClass.Male, at, null, null, null).Top.Select(t => t.Athlete.Bib)];

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Yaris_ortasindaki_finish_okumasi_finis_sayilmaz_ham_okuma_silinmez_supheliler_incelemeye_girer_otomatik_DQ_yok()
    {
        using var dir = new TempDir();
        var s = await CreateAsync(dir);
        await using var rt = s.Rt;
        long raw = rt.Db.RawCount;

        var r4 = rt.Engine.GetResult(A(rt, "4").Id)!;
        Assert.NotEqual(AthleteStatus.Finished, r4.Status);                 // yarışa devam etti: 14. dakikadaki finish okuması finiş değil
        Assert.Null(r4.GunTime);
        Assert.Equal(1, r4.ContradictedFinishReads);
        Assert.Equal(AthleteStatus.Finished, rt.Engine.GetResult(A(rt, "1").Id)!.Status);
        // tek sonraki nokta kanıt değildir: resmi sonuç değişmez, sporcu yalnızca incelemeye girer (otomatik DQ yok)
        var r5 = rt.Engine.GetResult(A(rt, "5").Id)!;
        Assert.Equal(AthleteStatus.Finished, r5.Status);
        Assert.Null(A(rt, "5").StatusOverride);
        Assert.Null(A(rt, "6").StatusOverride);

        var review = DegreeReview.Run(rt);
        Assert.Contains(review.ByAthlete[A(rt, "5").Id].Issues, i => i.Kind == CrossingIssueKind.OutOfOrder);
        Assert.Contains(review.ByAthlete[A(rt, "6").Id].Issues, i => i.Kind == CrossingIssueKind.ImpossibleSpeed);
        Assert.Contains(review.ContradictedFinishes, c => c.Bib == "4");
        foreach (string bib in new[] { "1", "2", "3", "7", "100", "179" }) Assert.False(review.ByAthlete.ContainsKey(A(rt, bib).Id), bib);   // hızlı ama tutarlı: şüpheli değil

        // YBT Kontrol ve YBT Asistan aynı kuraldan
        var integrity = RaceIntegrity.Run(rt);
        Assert.Contains(integrity.Findings, f => f.Stage == 13 && f.Title == "İnceleme gereken derece / geçiş" && f.Examples.Any(e => e.StartsWith("#5:")) && f.Examples.Any(e => e.StartsWith("#6:")));
        Assert.Contains(integrity.Findings, f => f.Stage == 13 && f.Title == "Finiş sayılmayan finish okuması" && f.Examples.Any(e => e.StartsWith("#4:")));
        var audit = Timing.App.Assistant.RaceAudit.Run(rt).ToText();
        Assert.Contains("Hatalı geçiş sırası", audit);
        Assert.Contains("Olanaksız etap hızı", audit);

        // Parkur Takibi: hatalı finish ile kimse öne / FINISH'e atlamaz; tutarlı gerçek geçişler konumu düzeltmeye devam eder
        var data = rt.TrackingSnapshot(force: true);
        foreach (string bib in new[] { "4", "5", "6" }) Assert.Null(data.Athletes.Single(a => a.Bib == bib).FinishTime);
        Assert.Contains(data.Athletes.Single(a => a.Bib == "5").Passes, p => p.Meters == 5000);      // 5K gerçek geçişi kullanılır
        Assert.True(data.Athletes.Single(a => a.Bib == "5").UnderReview);
        Assert.Equal(["1", "2", "3"], Top3(rt, s.RaceId, Gun.AddMinutes(20)));
        Assert.Equal(["1", "2", "3"], Top3(rt, s.RaceId, Gun.AddMinutes(26)));

        Assert.Equal(raw, rt.Db.RawCount);                                  // ham okuma silinmedi / değişmedi
    }

    [Fact]
    public async Task Fiziksel_ilerleme_Gun_Time_referansindan_kisa_Mat_Time_lider_yapmaz()
    {
        using var dir = new TempDir();
        var s = await CreateAsync(dir);
        await using var rt = s.Rt;
        var r1 = rt.Engine.GetResult(A(rt, "1").Id)!;
        var r7 = rt.Engine.GetResult(A(rt, "7").Id)!;
        Assert.True(r7.MatTime < r1.MatTime);                               // 7'nin Mat Time'ı kısa (START halısına geç bastı)
        Assert.True(r7.GunTime > r1.GunTime);
        var snap = new LiveTracker().Compute(rt.TrackingSnapshot(force: true).Until(Gun.AddMinutes(28)), s.RaceId, GenderClass.Male, Gun.AddMinutes(28), null, null, null);
        var st1 = snap.Top.Single(t => t.Athlete.Bib == "1");
        Assert.DoesNotContain(snap.Top.Take(1), t => t.Athlete.Bib == "7");
        Assert.True(st1.Meters > 7500);
    }

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Lider_DQ_takipten_aninda_cikar_ilk_uc_guncellenir_Normale_donunce_geri_gelir_yeniden_acilista_korunur()
    {
        using var dir = new TempDir();
        var s = await CreateAsync(dir, "r90dq");
        string db = Path.Combine(dir.Path, "r90dq", RaceFolder.DbFileName);
        var at = Gun.AddMinutes(20);
        long raw;
        await using (var rt = s.Rt)
        {
            raw = rt.Db.RawCount;
            Assert.Equal(["1", "2", "3"], Top3(rt, s.RaceId, at));
            var before = rt.TrackingSnapshot();
            rt.SaveAthlete(A(rt, "1") with { StatusOverride = AthleteStatus.Dsq });
            var after = rt.TrackingSnapshot();                              // Yenile / yeniden başlatma yok: durum değişikliği önbelleği geçersiz kılar
            Assert.NotSame(before, after);
            Assert.True(after.Athletes.Single(a => a.Bib == "1").Out);
            Assert.Equal("DQ", after.Athletes.Single(a => a.Bib == "1").OutText);
            Assert.Equal(["2", "3", "4"], Top3(rt, s.RaceId, at));      // 4: yarış ortasındaki finish okuması finiş sayılmadı, koşuyor

            // geçmiş yarış oynatma: DQ sporcu hiçbir anda (ileri / geri sarma) takibe girmez; FINISH saati gelmeden işlenmez
            foreach (int min in new[] { 5, 20, 33, 45, 10, 31 })
            {
                var cut = after.Until(Gun.AddMinutes(min));
                Assert.True(cut.Athletes.Single(a => a.Bib == "1").Out, $"{min}. dk");
                Assert.DoesNotContain("1", Top3(rt, s.RaceId, Gun.AddMinutes(min), cut));
                Assert.Equal(min >= 36, cut.Athletes.Single(a => a.Bib == "2").Finished);
            }
            foreach (var st in new[] { AthleteStatus.Dns, AthleteStatus.Dnf })
            {
                rt.SaveAthlete(A(rt, "2") with { StatusOverride = st });
                Assert.True(rt.TrackingSnapshot().Until(at).Athletes.Single(a => a.Bib == "2").Out);
                rt.SaveAthlete(A(rt, "2") with { StatusOverride = null });
            }

            rt.SaveAthlete(A(rt, "1") with { StatusOverride = null });       // Normal: geçerli verisiyle yeniden değerlendirilir
            Assert.False(rt.TrackingSnapshot().Athletes.Single(a => a.Bib == "1").Out);
            Assert.Equal(["1", "2", "3"], Top3(rt, s.RaceId, at));
            rt.SaveAthlete(A(rt, "3") with { StatusOverride = AthleteStatus.Dsq });
            Assert.Equal(raw, rt.Db.RawCount);
        }
        await using (var re = EventRuntime.Open(db, new AppLog(dir.File("re.log")), new RuntimeOptions { FolderServices = false }))
        {
            re.RecalculateNow();
            Assert.Equal(AthleteStatus.Dsq, A(re, "3").StatusOverride);
            Assert.True(re.TrackingSnapshot(force: true).Athletes.Single(a => a.Bib == "3").Out);
            Assert.Equal(["1", "2", "4"], Top3(re, s.RaceId, at));
            Assert.Equal(raw, re.Db.RawCount);
        }
    }

    // ---------------- gerçek geçmiş yarış kopyası ----------------

    public static IEnumerable<object[]> Folders() => Revizyon35GercekYarisTests.Folders();

    [Theory]
    [MemberData(nameof(Folders))]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Gercek_yaris_kopyasinda_DQ_DNS_DNF_takipte_yok_supheli_finish_takipte_FINISH_vermez_ham_okuma_degismez(string real)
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
        var data = rt.TrackingSnapshot(force: true);
        var review = data.Review!;
        var byId = rt.Engine.Athletes.ToDictionary(a => a.Id);
        foreach (var t in data.Athletes)
        {
            var a = byId[t.Id];
            var status = a.StatusOverride ?? rt.Engine.GetResult(a.Id)?.Status;
            Assert.Equal(status is AthleteStatus.Dns or AthleteStatus.Dnf or AthleteStatus.Dsq, t.Out);
            if (review.ByAthlete.TryGetValue(a.Id, out var item) && item.Issues.Any(i => i.Invalid)) Assert.Null(t.FinishTime);
        }
        // oynatmada (ileri / geri) durum kararları korunur
        foreach (var race in data.Races)
        {
            if (ReplayPlayer.RangeFor(data, race.Id) is not { } range) continue;
            foreach (double f in new[] { 0.3, 0.8, 0.1 })
            {
                var cut = data.Until(range.From + (range.To - range.From) * f);
                Assert.Equal(data.Athletes.Where(x => x.RaceId == race.Id).Count(x => x.Out), cut.Athletes.Where(x => x.RaceId == race.Id).Count(x => x.Out));
            }
        }
        int contradicted = review.ContradictedFinishes.Count, suspect = review.Items.Count(), metre = review.MetreSuspects.Count;
        output.WriteLine($"{Path.GetFileName(real)}: inceleme {suspect} sporcu (kesin geçersiz {review.Items.Count(i => i.Invalid)}), finiş sayılmayan okuma {contradicted} sporcu, metresi şüpheli etap {metre}.");
        Assert.Equal(raw, rt.Db.RawCount);
    }
}
