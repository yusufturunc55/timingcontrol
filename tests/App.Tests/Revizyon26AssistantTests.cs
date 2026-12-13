using System.Diagnostics;
using Timing.App;
using Timing.App.Assistant;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 26: YBT Asistan — yerel komut motoru, eksik geçiş tahmini (önizleme / onay / geri al), gerçek verinin önceliği,
/// kalıcılık, ham okuma ve resmi sürelerin korunması. Ayrı test yarışlarında çalışır (gerçek yarış verisi kullanılmaz).
/// Kurgu: 10K (Start · CP1 3 km · CP2 6 km · Finish 10 km) ve 5K (Start · CP1 2,5 km · CP2 4 km · Finish 5 km) — iki mesafede
/// aynı adlı ama ayrı CP1 / CP2 noktaları. 10K'da CP2 reader'ı çalışmadı (yalnızca 1 numara okundu).
/// </summary>
public class Revizyon26AssistantTests(ITestOutputHelper output)
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);
    private long _seq;

    private sealed class Setup : IAsyncDisposable
    {
        public required TempDir Dir;
        public required EventRuntime Rt;
        public required string Path;
        public required Race K10, K5;
        public required Dictionary<string, int> Reader;   // "10K/CP2" → reader id
        public required Dictionary<string, TimingPoint> Point;

        public async ValueTask DisposeAsync()
        {
            await Rt.DisposeAsync();
            Dir.Dispose();
        }
    }

    private static string Chip(int n) => "0580" + n.ToString("D8");

    private Setup Create(int n10 = 20, int n5 = 10)
    {
        var dir = new TempDir();
        string path = dir.File(RaceFolder.DbFileName);
        var rt = TestEvents.CreateNew(path, "Revizyon 26 Test Koşusu", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions { FolderServices = false });
        var k10 = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var k5 = rt.SaveRace(new Race(0, "5K", 2, 5000, 1, null, 0));
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        var finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish);
        rt.SaveCourse(k10.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "CP1", PointKind.Checkpoint, 3000),
            new CourseEditItem(0, "CP2", PointKind.Checkpoint, 6000), new CourseEditItem(finish.Id, finish.Name, PointKind.Finish, 10000)]);
        rt.SaveCourse(k5.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "CP1", PointKind.Checkpoint, 2500),
            new CourseEditItem(0, "CP2", PointKind.Checkpoint, 4000), new CourseEditItem(finish.Id, finish.Name, PointKind.Finish, 5000)]);
        var point = new Dictionary<string, TimingPoint>();
        foreach (var race in new[] { k10, k5 })
        {
            foreach (var p in rt.Engine.GetCourseLayout(race.Id)) point[$"{race.Name}/{p.Name}"] = p;
        }
        var reader = new Dictionary<string, int>();
        int port = 11000;
        foreach (var (key, p) in point.Where(kv => kv.Value.Kind == PointKind.Checkpoint).Append(new("Start", start)).Append(new("Finish", finish)))
        {
            reader[key] = rt.SaveReader(new ReaderConfig(0, key.Replace('/', ' '), "127.0.0.1", port++, p.Id, true)).Config.Id;
        }
        reader["10K/Start"] = reader["5K/Start"] = reader["Start"];
        reader["10K/Finish"] = reader["5K/Finish"] = reader["Finish"];
        rt.ImportAthletes([
            .. Enumerable.Range(1, n10).Select(i => new ImportedAthlete(i.ToString(), Chip(i), "Ad" + i, "Soyad", "10K", "TUR", "", "E", "30-34")),
            .. Enumerable.Range(5001, n5).Select(i => new ImportedAthlete(i.ToString(), Chip(i), "Ad" + i, "Soyad", "5K", "TUR", "", "K", "30-34")),
        ]);
        rt.SetGun(k10.Id, Gun, "test");
        rt.SetGun(k5.Id, Gun, "test");
        // Revizyon 34: toplu tahmin ödül kuralı tanımsızken yapılmaz; bu testlerde ödül yok (0) olarak tanımlanır.
        rt.SaveAwardRules(new Timing.App.Manual.AwardRules(k10.Id, 0, 0, 0, 0, 0, 0));
        rt.SaveAwardRules(new Timing.App.Manual.AwardRules(k5.Id, 0, 0, 0, 0, 0, 0));
        return new Setup { Dir = dir, Rt = rt, Path = path, K10 = rt.Engine.Races.Single(r => r.Name == "10K"), K5 = rt.Engine.Races.Single(r => r.Name == "5K"), Reader = reader, Point = point };
    }

    private RawRead Raw(int readerId, string chip, DateTime at)
    {
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, at));
        return new RawRead(readerId, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, Interlocked.Increment(ref _seq));
    }

    /// <summary>
    /// 10K: Start +10 sn, CP1 15:00+i, CP2 yalnızca 1 numarada, Finish 50:00+i. 5K: Start, CP1, CP2, Finish tam; 5001'in CP1'i yok.
    /// Beklenen CP2 tahmini (10K): 15:00 + 35:00 × 3000 / 7000 = 30:00 (+i sn).
    /// </summary>
    private void RaceReads(Setup s, int n10 = 20, int n5 = 10)
    {
        var reads = new List<RawRead>();
        for (int i = 1; i <= n10; i++)
        {
            reads.Add(Raw(s.Reader["Start"], Chip(i), Gun.AddSeconds(10)));
            reads.Add(Raw(s.Reader["10K/CP1"], Chip(i), Gun.AddMinutes(15).AddSeconds(i)));
            if (i == 1) reads.Add(Raw(s.Reader["10K/CP2"], Chip(i), Gun.AddMinutes(30).AddSeconds(20)));
            reads.Add(Raw(s.Reader["Finish"], Chip(i), Gun.AddMinutes(50).AddSeconds(i)));
        }
        for (int i = 5001; i < 5001 + n5; i++)
        {
            reads.Add(Raw(s.Reader["Start"], Chip(i), Gun.AddSeconds(12)));
            if (i != 5001) reads.Add(Raw(s.Reader["5K/CP1"], Chip(i), Gun.AddMinutes(14)));
            reads.Add(Raw(s.Reader["5K/CP2"], Chip(i), Gun.AddMinutes(22)));
            reads.Add(Raw(s.Reader["Finish"], Chip(i), Gun.AddMinutes(28)));
        }
        s.Rt.Db.AppendReads(reads);
        s.Rt.Rebuild();
    }

    private static long RawCount(EventRuntime rt) => rt.Db.StreamTagReads((_, _, _) => { });

    private static Athlete Bib(Setup s, string bib) => s.Rt.Engine.Athletes.Single(a => a.Bib == bib);

    [Fact]
    public async Task Ornek_komutlar_dogru_istege_cozumlenir_tanimsiz_komut_islem_yapmaz()
    {
        await using var s = Create();
        var points = s.Rt.Engine.Points;
        var races = s.Rt.Engine.Races;
        AssistantIntent I(string text) => AssistantParser.Parse(text, points, races).Intent;
        Assert.Equal(AssistantIntent.PointNoData, I("CP2 neden veri göndermiyor?"));
        Assert.Equal(AssistantIntent.MissingAtPoint, I("CP2 noktasındaki eksik geçişleri bul."));
        Assert.Equal(AssistantIntent.AthletePasses, I("125 numaralı sporcunun bütün geçişlerini göster."));
        Assert.Equal(AssistantIntent.FinishWithoutStart, I("Start yapmadan Finish yapan sporcuları listele."));
        Assert.Equal(AssistantIntent.MissingCheckpoints, I("10K yarışındaki eksik kontrol noktalarını bul."));
        Assert.Equal(AssistantIntent.RecentFinishes, I("Son 5 dakikada kaç sporcu Finish yaptı?"));
        Assert.Equal(AssistantIntent.ReaderCheck, I("Reader bağlantılarını kontrol et."));
        Assert.Equal(AssistantIntent.Duplicates, I("Mükerrer chip kayıtlarını bul."));
        Assert.Equal(AssistantIntent.ExportExcel, I("Yarış sonuçlarını Excel olarak dışa aktar."));
        Assert.Equal(AssistantIntent.Audit, I("Yarıştaki bütün uyarıları kontrol et."));
        Assert.Equal(AssistantIntent.Undo, I("Son yaptığın işlemi geri al."));
        Assert.Equal(AssistantIntent.EstimateMissing, I("cp2 eksik geçişlerini tahmin et"));
        Assert.Equal(AssistantIntent.Unknown, I("bugün hava nasıl olacak"));

        var p = AssistantParser.Parse("10K yarışındaki CP2 eksik geçişlerini tahmin et 01:20:00-01:40:00", points, races);
        Assert.Equal(s.K10.Id, p.Race?.Id);
        Assert.Equal(2, p.Points.Count);   // iki mesafenin aynı adlı CP2 noktası (ayrı noktalar)
        Assert.Equal((new TimeSpan(1, 20, 0), new TimeSpan(1, 40, 0)), p.Window);   // Revizyon 75: yarış derecesi
        Assert.Equal("125", AssistantParser.Parse("125 numaralı sporcu", points, races).Bib);
        Assert.Equal(15, AssistantParser.Parse("son 15 dakikada finish", points, races).Minutes);

        var before = s.Rt.Db.GetAssistantOperations().Count;
        var reply = s.Rt.Assistant.Ask("bugün hava nasıl olacak");
        Assert.Contains("anlayamadım", reply.Text);
        Assert.Null(reply.Preview);
        Assert.Equal(before, s.Rt.Db.GetAssistantOperations().Count);
    }

    [Fact]
    public async Task CP2_tahmini_kendi_mesafesinin_metreleriyle_onizleme_onay_ham_ve_resmi_degismez()
    {
        await using var s = Create();
        RaceReads(s);
        var rt = s.Rt;
        long raw = RawCount(rt);
        var official = rt.Engine.Athletes.ToDictionary(a => a.Id, a => rt.Engine.GetResult(a.Id)!);

        var reply = rt.Assistant.Ask("CP2 eksik geçişlerini tahmin et");
        output.WriteLine(reply.Text + "\n" + reply.Preview?.Details);
        var preview = Assert.IsType<AssistantPreview>(reply.Preview);
        Assert.True(preview.CanApply);
        Assert.Equal(19, preview.Changes);          // 10K'da CP2'si olmayan 19 sporcu; 5K'nın CP2'si tam
        Assert.Equal(0, preview.NotComputable);
        Assert.Contains("Etkilenecek sporcu: 19", preview.Details);
        Assert.Empty(rt.Db.GetEstimates(activeOnly: false));   // önizleme hiçbir şey yazmaz

        var done = rt.Assistant.Confirm(preview.Id);
        Assert.True(done.Changed, done.Text);
        var est = rt.Db.GetEstimates(activeOnly: true);
        Assert.Equal(19, est.Count);
        var cp2 = s.Point["10K/CP2"];
        Assert.All(est, e => Assert.Equal(cp2.Id, e.PointId));
        var a2 = Bib(s, "2");
        var e2 = est.Single(e => e.AthleteId == a2.Id);
        Assert.Equal(Gun.AddMinutes(30).AddSeconds(2), e2.Time);   // 15:02 + (50:02 − 15:02) × 3/7 = 30:02
        Assert.Equal(s.Point["10K/CP1"].Id, e2.PrevPointId);
        Assert.Equal(rt.Engine.Points.Single(p => p.Kind == PointKind.Finish).Id, e2.NextPointId);
        Assert.Equal(YbtAssistant.UserName, e2.CreatedBy);
        Assert.Equal(PassInterpolator.Method, e2.Method);

        // Ham okuma, Gun / Mat, geçiş dizileri ve sayaçlar değişmedi; tahmin motora verilmedi.
        Assert.Equal(raw, RawCount(rt));
        foreach (var a in rt.Engine.Athletes)
        {
            var r = rt.Engine.GetResult(a.Id)!;
            Assert.Equal(official[a.Id].GunTime, r.GunTime);
            Assert.Equal(official[a.Id].MatTime, r.MatTime);
            Assert.Equal(official[a.Id].CoursePasses, r.CoursePasses);
            Assert.Equal(official[a.Id].ReadCount, r.ReadCount);
        }
        Assert.Null(rt.Engine.GetResult(a2.Id)!.CourseTimes![2]);

        // Aynı komut tekrar: mükerrer tahmin oluşmaz.
        var again = rt.Assistant.Ask("CP2 eksik geçişlerini tahmin et");
        Assert.False(again.Preview?.CanApply ?? false);
        Assert.Equal(19, rt.Db.GetEstimates(activeOnly: true).Count);

        // Sporcunun geçişleri: tahmin "~" ve TAHMİNİ olarak işaretli.
        var passes = rt.Assistant.Ask("2 numaralı sporcunun bütün geçişlerini göster");
        Assert.Contains("~09:30:02 (TAHMİNİ", passes.Text);
    }

    [Fact]
    public async Task Ayni_adli_TP_farkli_mesafede_ayri_mesafe_secimi_ve_yetersiz_veri()
    {
        await using var s = Create();
        RaceReads(s);
        var rt = s.Rt;
        // 5K'da 5001'in CP1'i yok: yalnızca 5K'nın CP1'i (2,5 km) için tahmin, 10K'nın CP1'i etkilenmez.
        var reply = rt.Assistant.Ask("5K yarışındaki CP1 eksik geçişlerini tahmin et");
        var p = Assert.IsType<AssistantPreview>(reply.Preview);
        Assert.Equal(1, p.Changes);
        rt.Assistant.Confirm(p.Id);
        var e = Assert.Single(rt.Db.GetEstimates(activeOnly: true));
        Assert.Equal(s.Point["5K/CP1"].Id, e.PointId);
        // Start 00:00:12 (0 m) → CP2 00:22:00 (4000 m): 2500 m → 12 sn + 21:48 × 2500 / 4000 = 13:49,5 → 00:13:37.5
        Assert.Equal(Gun.AddSeconds(12).AddTicks((long)Math.Round((decimal)TimeSpan.FromSeconds(22 * 60 - 12).Ticks * 2500 / 4000, MidpointRounding.AwayFromZero)), e.Time);

        // Yetersiz veri: koşan sporcu (yalnızca Start + CP1) ve sonraki noktası olmayan sporcu tahmin listesine girmez.
        var runner = rt.Engine.Athletes.First(a => a.RaceId == s.K10.Id);
        var cands = rt.Assistant.ComputeEstimates([s.Point["10K/CP2"]], s.K10, null);
        Assert.Equal(19, cands.Count(c => c.Result.Ok));
        Assert.DoesNotContain(cands, c => c.Athlete.Id == runner.Id);   // 1 numaranın CP2'si gerçek

        // Start ve Finish tahmin edilmez.
        var sf = rt.Assistant.Ask("Finish eksik geçişlerini tahmin et");
        Assert.Contains("Start ve Finish tahmin edilmez", sf.Text);
        Assert.Null(sf.Preview);
    }

    [Fact]
    public async Task Geri_al_ve_tahminden_sonra_gelen_gercek_veri_onceliklidir()
    {
        await using var s = Create();
        RaceReads(s);
        var rt = s.Rt;
        var p = rt.Assistant.Ask("CP2 eksik geçişlerini tahmin et").Preview!;
        rt.Assistant.Confirm(p.Id);
        Assert.Equal(19, rt.Db.GetEstimates(activeOnly: true).Count);
        int changed = 0;
        rt.Assistant.EstimatesChanged += () => changed++;
        string? notice = null;
        rt.Assistant.Notice += t => notice = t;

        // 2 ve 3 numaranın gerçek CP2 okuması sonradan gelir (ör. saha dosyası aktarıldı).
        rt.Db.AppendReads([Raw(s.Reader["10K/CP2"], Chip(2), Gun.AddMinutes(31)), Raw(s.Reader["10K/CP2"], Chip(3), Gun.AddMinutes(29))]);
        rt.Rebuild();
        Assert.Equal(2, rt.Assistant.CheckRealData());
        Assert.NotNull(notice);
        Assert.Equal(1, changed);
        Assert.Equal(17, rt.Db.GetEstimates(activeOnly: true).Count);
        var all = rt.Db.GetEstimates(activeOnly: false);
        Assert.Equal(19, all.Count);   // tahmin geçmişte kalır (silinmez)
        Assert.Equal(2, all.Count(e => e.Status == EstimateStatus.Superseded));
        Assert.Equal(Gun.AddMinutes(31), rt.Engine.GetResult(Bib(s, "2").Id)!.CourseTimes![2]);   // gerçek veri gösterilir
        Assert.Equal(0, rt.Assistant.CheckRealData());   // ikinci kontrol bir şey yapmaz

        // Geri al: kalan tahminler "geri alındı"; gerçek veriyle değişenler ve gerçek okumalar etkilenmez.
        var undo = rt.Assistant.Ask("Son yaptığın işlemi geri al.");
        Assert.Contains("geri alındı", undo.Text);
        Assert.Empty(rt.Db.GetEstimates(activeOnly: true));
        all = rt.Db.GetEstimates(activeOnly: false);
        Assert.Equal(17, all.Count(e => e.Status == EstimateStatus.Undone));
        Assert.Equal(2, all.Count(e => e.Status == EstimateStatus.Superseded));
        Assert.Equal(Gun.AddMinutes(31), rt.Engine.GetResult(Bib(s, "2").Id)!.CourseTimes![2]);
        Assert.True(rt.Db.GetAssistantOperations().Single().Undone);
        Assert.Contains("Geri alınacak asistan işlemi yok", rt.Assistant.Ask("son işlemi geri al").Text);
    }

    [Fact]
    public async Task Kesinlestirilmis_sonuclarda_tahmin_uygulanmaz_iptal_hicbir_sey_yazmaz()
    {
        await using var s = Create();
        RaceReads(s);
        var rt = s.Rt;
        var p = rt.Assistant.Ask("CP2 eksik geçişlerini tahmin et").Preview!;
        Assert.Contains("iptal edildi", rt.Assistant.Cancel().Text);
        Assert.Contains("Onay bekleyen işlem yok", rt.Assistant.Confirm(p.Id).Text);
        Assert.Empty(rt.Db.GetEstimates(activeOnly: false));

        rt.SetResultsFinal(true);
        var q = rt.Assistant.Ask("CP2 eksik geçişlerini tahmin et").Preview!;
        Assert.False(q.CanApply);
        Assert.Contains("kesinleştirilmiş", q.Details);
        Assert.Contains("Onay bekleyen işlem yok", rt.Assistant.Confirm(q.Id).Text);
        Assert.Empty(rt.Db.GetEstimates(activeOnly: false));
    }

    [Fact]
    public async Task Tahminler_islem_ve_sohbet_gecmisi_yeniden_acilista_korunur()
    {
        string path;
        var dir = new TempDir();
        try
        {
            var s = Create();
            RaceReads(s);
            var p = s.Rt.Assistant.Ask("CP2 eksik geçişlerini tahmin et").Preview!;
            s.Rt.Assistant.Confirm(p.Id);
            // Kapatıp (WAL yazılır) veritabanını başka klasöre kopyala; ilk klasör silinir, kopya yeni süreçteki gibi açılır.
            await s.Rt.DisposeAsync();
            path = dir.File(RaceFolder.DbFileName);
            File.Copy(s.Path, path);
            s.Dir.Dispose();

            await using var rt = EventRuntime.Open(path, new AppLog(dir.File("r.log")), new RuntimeOptions { FolderServices = false });
            Assert.Equal(19, rt.Db.GetEstimates(activeOnly: true).Count);
            var op = Assert.Single(rt.Db.GetAssistantOperations());
            Assert.False(op.Undone);
            Assert.Equal(YbtAssistant.UserName, op.UserName);
            var msgs = rt.Assistant.History();
            Assert.Contains(msgs, m => m.Role == 0 && m.Text.Contains("CP2 eksik"));
            Assert.Contains(msgs, m => m.Role == 1 && m.OperationId == op.Id);
            // Yeniden açılışta da geri alınabilir.
            Assert.Contains("geri alındı", rt.Assistant.UndoLast().Text);
            Assert.Empty(rt.Db.GetEstimates(activeOnly: true));
        }
        finally
        {
            dir.Dispose();
        }
    }

    [Fact]
    public async Task Onay_sirasinda_canli_okumalar_gelmeye_devam_eder()
    {
        await using var s = Create(n10: 400, n5: 10);
        RaceReads(s, n10: 400, n5: 10);
        var rt = s.Rt;
        long raw = RawCount(rt);
        var p = rt.Assistant.Ask("CP2 eksik geçişlerini tahmin et").Preview!;
        using var cts = new CancellationTokenSource();
        int written = 0;
        var live = Task.Run(() =>
        {
            int i = 0;
            while (!cts.IsCancellationRequested && i < 2000)
            {
                rt.Db.AppendReads([Raw(s.Reader["Finish"], Chip(90000 + i), Gun.AddMinutes(60).AddSeconds(i))]);
                i++;
                Interlocked.Increment(ref written);
            }
        });
        var reply = await Task.Run(() => rt.Assistant.Confirm(p.Id));
        cts.Cancel();
        await live;
        Assert.True(reply.Changed, reply.Text);
        Assert.Equal(399, rt.Db.GetEstimates(activeOnly: true).Count);
        Assert.Equal(raw + written, RawCount(rt));
        output.WriteLine($"Onay sırasında yazılan canlı okuma: {written}");
    }

    [Fact]
    public async Task Binlerce_sporcuda_toplu_tahmin_ve_denetim_makul_surede()
    {
        const int n = 4000;
        await using var s = Create(n10: n, n5: 10);
        RaceReads(s, n10: n, n5: 10);
        var rt = s.Rt;
        var sw = Stopwatch.StartNew();
        var p = rt.Assistant.Ask("CP2 eksik geçişlerini tahmin et").Preview!;
        long preview = sw.ElapsedMilliseconds;
        Assert.Equal(n - 1, p.Changes);
        sw.Restart();
        rt.Assistant.Confirm(p.Id);
        long apply = sw.ElapsedMilliseconds;
        Assert.Equal(n - 1, rt.Db.GetEstimates(activeOnly: true).Count);
        sw.Restart();
        var audit = RaceAudit.Run(rt);
        long auditMs = sw.ElapsedMilliseconds;
        sw.Restart();
        rt.Assistant.CheckRealData();
        long check = sw.ElapsedMilliseconds;
        output.WriteLine($"{n} sporcu: önizleme {preview} ms, uygulama {apply} ms, denetim {auditMs} ms, gerçek veri kontrolü {check} ms");
        Assert.True(preview < 20000 && apply < 20000 && auditMs < 20000 && check < 10000);
        Assert.Contains(audit.Findings, f => f.Topic == "Eksik geçiş yoğunluğu" && f.Text.StartsWith("CP2"));
    }

    [Fact]
    public async Task Sorgular_ve_denetim_yalnizca_okur()
    {
        await using var s = Create();
        RaceReads(s);
        var rt = s.Rt;
        // Start okuması olmayan bir 10K finişeri ve mükerrer ham satır.
        rt.ImportAthletes([new ImportedAthlete("77", Chip(77), "Ad", "Soyad", "10K", "TUR", "", "E", "30-34")]);
        rt.Db.AppendReads([Raw(s.Reader["10K/CP1"], Chip(77), Gun.AddMinutes(16)), Raw(s.Reader["Finish"], Chip(77), Gun.AddMinutes(52))]);
        var dupRead = Raw(s.Reader["Finish"], Chip(5), Gun.AddMinutes(50).AddSeconds(5));
        rt.Db.AppendReads([dupRead with { SessionId = Guid.NewGuid() }]);
        rt.Rebuild();
        long raw = RawCount(rt);
        var snapshot = rt.Engine.Athletes.ToDictionary(a => a.Id, a => rt.Engine.GetResult(a.Id)!.GunTime);

        Assert.Contains("77", rt.Assistant.Ask("Start yapmadan Finish yapan sporcuları listele.").Text);
        var missing = rt.Assistant.Ask("CP2 noktasındaki eksik geçişleri bul.").Text;
        Assert.Contains("20 sporcu", missing);   // 19 + 77
        Assert.Contains("CP2", rt.Assistant.Ask("10K yarışındaki eksik kontrol noktalarını bul.").Text);
        Assert.Contains("Aynı reader'da aynı chip", rt.Assistant.Ask("Mükerrer chip kayıtlarını bul.").Text);
        Assert.Matches(@"tekrarlanan ham satır: [1-9]", rt.Assistant.Ask("Mükerrer chip kayıtlarını bul.").Text);
        Assert.Contains("CP2", rt.Assistant.Ask("CP2 neden veri göndermiyor?").Text);
        Assert.Contains("Elektrik kesintisi ancak sahadan doğrulanırsa", rt.Assistant.Ask("CP2 neden veri göndermiyor?").Text);
        Assert.Contains("Reader", rt.Assistant.Ask("Reader bağlantılarını kontrol et.").Text);
        Assert.Contains("Finish yapan", rt.Assistant.Ask("Son 5 dakikada kaç sporcu Finish yaptı?").Text);
        var audit = rt.Assistant.Ask("Yarıştaki bütün uyarıları kontrol et.").Text;
        output.WriteLine(audit);
        Assert.Contains("Start okuması olmayan finişer", audit);
        Assert.Contains("Eksik geçiş yoğunluğu", audit);
        Assert.Contains("Mükerrer ham okuma", audit);
        Assert.DoesNotContain("elektrik kesintisi oldu", audit, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(raw, RawCount(rt));
        Assert.All(rt.Engine.Athletes, a => Assert.Equal(snapshot[a.Id], rt.Engine.GetResult(a.Id)!.GunTime));
        Assert.Empty(rt.Db.GetAssistantOperations());
    }

    [Fact]
    public async Task Excel_disa_aktarma_onayla_yazilir()
    {
        await using var s = Create();
        RaceReads(s);
        var rt = s.Rt;
        var reply = rt.Assistant.Ask("Yarış sonuçlarını Excel olarak dışa aktar.");
        var p = Assert.IsType<AssistantPreview>(reply.Preview);
        string export = Path.Combine(rt.RaceFolderPath!, RaceFolder.ExportDir);
        Assert.False(Directory.Exists(export) && Directory.GetFiles(export, "*.xlsx").Length > 0);   // önizleme dosya yazmaz
        var done = rt.Assistant.Confirm(p.Id);
        Assert.Contains("Excel dosyası yazıldı", done.Text);
        Assert.Single(Directory.GetFiles(export, "*.xlsx"));
    }
}
