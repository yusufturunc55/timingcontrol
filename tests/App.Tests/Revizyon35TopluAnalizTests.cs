using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 35: Toplu Derece Hesaplama otomatik analizi — analiz ödül kuralından / nedenden / göğüs no aralığından bağımsız yapılır,
/// bunlar yalnızca uygulamayı engeller; boş sonuçta neden her zaman açıkça söylenir. SENTETİK test yarışı (gerçek yarış verisi yok).
/// Kurgu Revizyon 34 testleriyle aynı: 10K (Start · CP1 3 km · CP2 6 km · Finish 10 km) ve 5K (Start · CP1 2,5 km · CP2 4 km · Finish B 5 km).
/// 10K'da CP2 reader'ı yalnızca 1 numarayı okudu; 3 numaranın CP1'i yok; 21 numara henüz Finish'e gelmedi.
/// </summary>
public class Revizyon35TopluAnalizTests(ITestOutputHelper output)
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);
    private long _seq;

    private sealed class Setup : IAsyncDisposable
    {
        public required TempDir Dir;
        public required EventRuntime Rt;
        public required Race K10, K5;
        public required Dictionary<string, int> Reader;
        public required Dictionary<string, TimingPoint> Point;

        public async ValueTask DisposeAsync()
        {
            await Rt.DisposeAsync();
            Dir.Dispose();
        }
    }

    private static RuntimeOptions Quiet => new() { FolderServices = false };
    private static string Chip(int n) => "0580" + n.ToString("D8");

    private Setup Create(bool reads = true, int cp2Metres = 6000)
    {
        var dir = new TempDir();
        var rt = TestEvents.CreateNew(dir.File(RaceFolder.DbFileName), "Revizyon 35 Test Koşusu", DataClass.Real, new AppLog(dir.File("log")), Quiet);
        var k10 = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var k5 = rt.SaveRace(new Race(0, "5K", 2, 5000, 1, null, 0));
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        var finish = rt.MainFinish!;
        var finishB = rt.SavePoint(new TimingPoint(0, "Finish B", PointKind.Finish, rt.Engine.Points.Max(p => p.SortOrder) + 1, 0));
        rt.SaveCourse(k10.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "CP1", PointKind.Checkpoint, 3000),
            new CourseEditItem(0, "CP2", PointKind.Checkpoint, cp2Metres), new CourseEditItem(finish.Id, finish.Name, PointKind.Finish, 10000)]);
        rt.SaveCourse(k5.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "CP1", PointKind.Checkpoint, 2500),
            new CourseEditItem(0, "CP2", PointKind.Checkpoint, 4000), new CourseEditItem(finishB.Id, finishB.Name, PointKind.Finish, 5000)]);
        var point = new Dictionary<string, TimingPoint>();
        foreach (var race in new[] { k10, k5 })
        {
            foreach (var p in rt.Engine.GetCourseLayout(race.Id)) point[$"{race.Name}/{p.Name}"] = p;
        }
        var reader = new Dictionary<string, int>();
        int port = 13000;
        foreach (var (key, p) in point.Where(kv => kv.Value.Kind == PointKind.Checkpoint).Append(new("Start", start)).Append(new("Finish", finish))
                     .Append(new("FinishB", finishB)))
        {
            reader[key] = rt.SaveReader(new ReaderConfig(0, key.Replace('/', ' '), "127.0.0.1", port++, p.Id, true)).Config.Id;
        }
        rt.ImportAthletes([
            .. Enumerable.Range(1, 21).Select(i => new ImportedAthlete(i.ToString(), Chip(i), "Ad" + i, "Soyad", "10K", "TUR", "", "E", "30-34")),
            .. Enumerable.Range(5001, 10).Select(i => new ImportedAthlete(i.ToString(), Chip(i), "Ad" + i, "Soyad", "5K", "TUR", "", "K", "30-34")),
        ]);
        rt.SetGun(k10.Id, Gun, "test");
        rt.SetGun(k5.Id, Gun, "test");
        var s = new Setup
        {
            Dir = dir, Rt = rt, K10 = rt.Engine.Races.Single(r => r.Name == "10K"), K5 = rt.Engine.Races.Single(r => r.Name == "5K"),
            Reader = reader, Point = point,
        };
        if (reads) RaceReads(s);
        return s;
    }

    private RawRead Raw(int readerId, string chip, DateTime at)
    {
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, at));
        return new RawRead(readerId, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, Interlocked.Increment(ref _seq));
    }

    private void RaceReads(Setup s)
    {
        var reads = new List<RawRead>();
        for (int i = 1; i <= 21; i++)
        {
            reads.Add(Raw(s.Reader["Start"], Chip(i), Gun.AddSeconds(10)));
            if (i != 3) reads.Add(Raw(s.Reader["10K/CP1"], Chip(i), Gun.AddMinutes(15).AddSeconds(i)));
            if (i == 1) reads.Add(Raw(s.Reader["10K/CP2"], Chip(i), Gun.AddMinutes(30).AddSeconds(20)));
            if (i != 21) reads.Add(Raw(s.Reader["Finish"], Chip(i), Gun.AddMinutes(50).AddSeconds(i)));
        }
        for (int i = 5001; i <= 5010; i++)
        {
            reads.Add(Raw(s.Reader["Start"], Chip(i), Gun.AddSeconds(12)));
            reads.Add(Raw(s.Reader["5K/CP1"], Chip(i), Gun.AddMinutes(14)));
            reads.Add(Raw(s.Reader["5K/CP2"], Chip(i), Gun.AddMinutes(22)));
            if (i != 5010) reads.Add(Raw(s.Reader["FinishB"], Chip(i), Gun.AddMinutes(28).AddSeconds(i - 5000)));
        }
        s.Rt.Db.AppendReads(reads);
        s.Rt.Rebuild();
    }

    private static long RawCount(EventRuntime rt) => rt.Db.StreamTagReads((_, _, _) => { });

    /// <summary>Boş neden, boş göğüs no aralığı — pencerenin ilk açılıştaki isteği.</summary>
    private static BatchRequest Cp(Setup s, string race = "10K", string point = "CP2", string reason = "") =>
        new(race == "10K" ? s.K10.Id : s.K5.Id, s.Point[$"{race}/{point}"].Id, "", "", null, null, reason);

    private static void AssertCounters(BatchPreview a)
    {
        Assert.Null(a.AnalysisError);
        Assert.Equal(a.Total, a.Passed + a.AlreadyEstimated + a.MissingTotal + a.Pending);
        Assert.Equal(a.MissingTotal, a.Computable + a.Protected + a.Insufficient);
        Assert.Equal(a.MissingTotal, a.Rows.Count);
        Assert.Equal(a.Rows.Count, a.Rows.Select(r => r.Athlete.Id).Distinct().Count());
    }

    // ------------------------------------------------------------------ 1) kök neden: kural tanımsızken analiz yapılır

    [Fact]
    public async Task Odul_kurali_tanimsizken_analiz_yapilir_uygulama_acik_mesajla_engellenir()
    {
        await using var s = Create();
        var rt = s.Rt;
        long raw = RawCount(rt);
        Assert.Null(rt.GetAwardRules(s.K10.Id));

        var a = rt.Batch.Analyze(Cp(s, reason: "CP2 reader arızası"));
        output.WriteLine(a.Summary);
        AssertCounters(a);
        // Revizyon 34'te bu durumda önizleme BOŞ dönüyordu (tüm sekmeler 0). Artık sporcular sınıflandırılır.
        Assert.Equal(21, a.Total);
        Assert.Equal(1, a.Passed);                          // 1 numaranın CP2'si gerçek
        Assert.Equal(19, a.MissingTotal);                   // 2..20
        Assert.Equal(1, a.Pending);                         // 21 henüz CP2 sonrası geçmedi
        Assert.Equal(19, a.Computable);                     // ödül adayları belirlenemedi: hepsi hesaplanır ama kaydedilemez
        Assert.Equal(0, a.Protected);
        Assert.True(a.RulesMissing);
        Assert.Contains("ödül kuralları tanımlanmamış", a.ApplyBlocker);
        Assert.Contains("Ödül kuralları tanımlanmamış", a.Summary);
        Assert.False(a.CanApply);
        Assert.Null(a.EmptyReason);                         // liste dolu
        // Uygulama reddedilir ve hiçbir şey yazılmaz.
        var applied = rt.Batch.Apply(Cp(s, reason: "CP2 reader arızası"));
        Assert.False(applied.Applied);
        Assert.Contains("ödül kuralları tanımlanmamış", applied.Message);
        Assert.Empty(rt.Db.GetEstimates(activeOnly: false));
        Assert.Equal(raw, RawCount(rt));
    }

    // ------------------------------------------------------------------ 2) neden yalnızca uygulamada zorunlu

    [Fact]
    public async Task Neden_bos_iken_analiz_yapilir_uygulamada_zorunludur()
    {
        await using var s = Create();
        var rt = s.Rt;
        rt.SaveAwardRules(new AwardRules(s.K10.Id, 0, 0, 0, 0, 0, 0));
        var a = rt.Batch.Analyze(Cp(s, reason: ""));
        AssertCounters(a);
        Assert.True(a.Computable > 0);
        Assert.Null(a.ApplyBlocker);
        Assert.Null(a.Blocker);
        Assert.True(a.ReasonMissing);
        Assert.False(a.CanApply);
        var refused = rt.Batch.Apply(Cp(s, reason: "  "));
        Assert.False(refused.Applied);
        Assert.Equal("Hesaplama nedeni zorunludur.", refused.Message);
        Assert.Empty(rt.Db.GetEstimates(activeOnly: false));
        Assert.True(rt.Batch.Analyze(Cp(s, reason: "CP2 reader arızası")).CanApply);
    }

    // ------------------------------------------------------------------ 3) göğüs no aralığı

    [Fact]
    public async Task Bos_gogus_no_araligi_mesafedeki_tum_sporculari_kapsar_eslesmeyen_aralik_nedenini_soyler()
    {
        await using var s = Create();
        var rt = s.Rt;
        var all = rt.Batch.Analyze(Cp(s));
        Assert.Equal(rt.Engine.Athletes.Count(x => x.RaceId == s.K10.Id && !x.IsUnregistered), all.Total);
        Assert.Equal(21, all.Total);
        // Sabit aralık yok: yalnızca başlangıç ya da yalnızca bitiş de çalışır.
        Assert.Equal(11, rt.Batch.Analyze(Cp(s) with { BibFrom = "11" }).Total);
        Assert.Equal(5, rt.Batch.Analyze(Cp(s) with { BibTo = "5" }).Total);
        var none = rt.Batch.Analyze(Cp(s) with { BibFrom = "9000", BibTo = "9100" });
        AssertCounters(none);
        Assert.Equal(0, none.Total);
        Assert.Equal("Göğüs numarası aralığında bu mesafeye ait sporcu bulunamadı.", none.EmptyReason);
        // 5K'nın numaraları 10K'da sayılmaz.
        Assert.Equal(0, rt.Batch.Analyze(Cp(s) with { BibFrom = "5001", BibTo = "5010" }).Total);
    }

    // ------------------------------------------------------------------ 4) eksik geçiş yok

    [Fact]
    public async Task Eksik_gecis_yoksa_neden_yazilir()
    {
        await using var s = Create();
        var a = s.Rt.Batch.Analyze(Cp(s, race: "5K", point: "CP1"));
        AssertCounters(a);
        Assert.Equal(10, a.Total);
        Assert.Equal(10, a.Passed);
        Assert.Equal(0, a.MissingTotal);
        Assert.Equal("Seçilen kontrol noktasında eksik geçiş bulunamadı.", a.EmptyReason);
        Assert.False(a.CanApply);
    }

    // ------------------------------------------------------------------ 5) hesaplanabilir satırlar: önceki / sonraki gerçek geçiş

    [Fact]
    public async Task Hesaplanabilir_satirlar_onceki_ve_sonraki_gercek_gecisi_tasir_sayaclar_tekil()
    {
        await using var s = Create();
        var rt = s.Rt;
        rt.SaveAwardRules(new AwardRules(s.K10.Id, 0, 0, 0, 0, 0, 0));
        var a = rt.Batch.Analyze(Cp(s));
        AssertCounters(a);
        var row2 = a.Rows.Single(r => r.Athlete.Bib == "2");
        Assert.Equal(BatchRowState.Computable, row2.State);
        Assert.Equal("CP1", row2.Prev!.Value.Name);
        Assert.Equal(Gun.AddMinutes(15).AddSeconds(2), row2.Prev.Value.Real);
        Assert.Equal(s.Point["10K/Finish"].Name, row2.Next!.Value.Name);
        Assert.Equal(Gun.AddMinutes(50).AddSeconds(2), row2.Next.Value.Real);
        Assert.Equal(Gun.AddMinutes(30).AddSeconds(2), row2.Estimate);        // 15:02 + 35:00 × 3/7
        // 3 numaranın CP1'i yok: önceki gerçek geçiş start matıdır (metre 0).
        var row3 = a.Rows.Single(r => r.Athlete.Bib == "3");
        Assert.Equal(BatchRowState.Computable, row3.State);
        Assert.Equal(PointKind.Start, row3.Prev!.Value.Kind);
        Assert.Contains("CP1", row3.MissingPoints);
        Assert.All(a.Rows.Where(r => r.State == BatchRowState.Computable),
            r => Assert.True(r.Prev!.Value.Real < r.Estimate && r.Estimate < r.Next!.Value.Real));
        Assert.Equal(19, a.Computable);
        Assert.Equal(a.Computable, a.EstimatesToCreate);
    }

    // ------------------------------------------------------------------ 6) metre eksik

    [Fact]
    public async Task Metre_eksikse_hesaplanamayan_ve_neden_yazilir()
    {
        await using var s = Create(cp2Metres: 0);
        var a = s.Rt.Batch.Analyze(Cp(s));
        output.WriteLine(a.Summary + " | " + a.EmptyReason);
        AssertCounters(a);
        Assert.True(a.MissingTotal > 0);
        Assert.Equal(0, a.Computable);
        Assert.Equal(a.MissingTotal, a.Insufficient);
        Assert.All(a.Rows, r => Assert.Contains("metre", r.Note));
        Assert.Contains("metre bilgileri eksik", a.EmptyReason);
    }

    // ------------------------------------------------------------------ 7) veriler işlenmemiş

    [Fact]
    public async Task Hic_gecis_yoksa_veriler_islenmemis_denir()
    {
        await using var s = Create(reads: false);
        var a = s.Rt.Batch.Analyze(Cp(s));
        AssertCounters(a);
        Assert.Equal(21, a.Total);
        Assert.Equal(21, a.Pending);
        Assert.Equal(0, a.WithAnyPass);
        Assert.StartsWith("Yarış verileri henüz işlenmemiş", a.EmptyReason);
    }

    // ------------------------------------------------------------------ 8) önceki / sonraki gerçek geçiş yok

    [Fact]
    public async Task Onceki_gercek_gecis_yoksa_hesaplanamayan_nedeniyle_listelenir()
    {
        await using var s = Create(reads: false);
        var rt = s.Rt;
        // Yalnızca Finish okuması olan sporcular: start matı ve CP'ler yok.
        rt.Db.AppendReads(Enumerable.Range(1, 4).Select(i => Raw(s.Reader["Finish"], Chip(i), Gun.AddMinutes(50).AddSeconds(i))).ToList());
        rt.Rebuild();
        var a = rt.Batch.Analyze(Cp(s));
        AssertCounters(a);
        Assert.Equal(4, a.MissingTotal);
        Assert.Equal(4, a.Insufficient);
        Assert.All(a.Rows, r => Assert.StartsWith("Önceki gerçek geçiş yok", r.Note));
        Assert.StartsWith("Eksik geçişlerin hiçbiri hesaplanamadı", a.EmptyReason);
    }

    // ------------------------------------------------------------------ 9) analiz hataları sessiz kalmaz

    [Fact]
    public async Task Gecersiz_secimde_analiz_hatasi_bos_ekran_nedeni_olur()
    {
        await using var s = Create();
        var rt = s.Rt;
        var finish = rt.Batch.Analyze(Cp(s) with { PointId = s.Point["10K/Finish"].Id });
        Assert.Contains("Start ve Finish", finish.AnalysisError);
        Assert.Equal(finish.AnalysisError, finish.EmptyReason);
        Assert.False(finish.CanApply);
        var other = rt.Batch.Analyze(Cp(s) with { PointId = s.Point["5K/CP2"].Id });
        Assert.Contains("parkurunda tanımlı değil", other.AnalysisError);
        var half = rt.Batch.Analyze(Cp(s) with { FaultFrom = Gun });
        Assert.Contains("birlikte", half.AnalysisError);
        Assert.Equal("Mesafe bulunamadı.", rt.Batch.Analyze(Cp(s) with { RaceId = 99999 }).AnalysisError);
        Assert.Equal("Kontrol noktası bulunamadı.", rt.Batch.Analyze(Cp(s) with { PointId = 99999 }).AnalysisError);
    }

    // ------------------------------------------------------------------ 10) uygulama gerçek veriyi yeniden denetler

    [Fact]
    public async Task Onayda_analizden_sonra_gelen_gercek_okuma_tahminin_onune_gecer_ve_geri_alinir()
    {
        await using var s = Create();
        var rt = s.Rt;
        rt.SaveAwardRules(new AwardRules(s.K10.Id, 0, 0, 0, 0, 0, 0));
        var shown = rt.Batch.Analyze(Cp(s, reason: "CP2 reader arızası"));
        Assert.Contains(shown.Rows, r => r.Athlete.Bib == "2" && r.State == BatchRowState.Computable);
        long rawBefore = RawCount(rt);
        // Analizden sonra 2 numaranın gerçek CP2 okuması gelir.
        rt.Db.AppendReads([Raw(s.Reader["10K/CP2"], Chip(2), Gun.AddMinutes(30).AddSeconds(40))]);
        rt.Rebuild();
        var applied = rt.Batch.Apply(Cp(s, reason: "CP2 reader arızası"), shown);
        Assert.True(applied.Applied, applied.Message);
        Assert.Equal(shown.Computable - 1, applied.Added);
        var bib2 = rt.Engine.Athletes.Single(x => x.Bib == "2");
        Assert.DoesNotContain(rt.Db.GetEstimates(activeOnly: true), e => e.AthleteId == bib2.Id);
        Assert.Equal(Gun.AddMinutes(30).AddSeconds(40), rt.Engine.GetResult(bib2.Id)!.CourseTimes![2]);   // gerçek okuma korunur
        Assert.Equal(rawBefore + 1, RawCount(rt));                                                       // tahmin ham okuma olmadı
        // Tahmin gerçek geçiş sayılmaz; yeniden analizde "tahmini mevcut" grubunda.
        var after = rt.Batch.Analyze(Cp(s));
        AssertCounters(after);
        Assert.Equal(applied.Added, after.AlreadyEstimated);
        Assert.Equal(0, after.MissingTotal);
        Assert.Contains("tahmini geçişi zaten var", after.EmptyReason);
        // Geri alma korunur.
        Assert.Equal(applied.Added, rt.UndoPassOperation(applied.OperationId).Estimates);
        Assert.Empty(rt.Db.GetEstimates(activeOnly: true));
    }

    // ------------------------------------------------------------------ 11) ödül adayları ayrı grupta

    [Fact]
    public async Task Odul_adaylari_hesaplanacaklardan_ayri_sayilir()
    {
        await using var s = Create();
        var rt = s.Rt;
        rt.SaveAwardRules(new AwardRules(s.K10.Id, 3, 0, 0, 0, 0, 0));
        var a = rt.Batch.Analyze(Cp(s, reason: "CP2 reader arızası"));
        output.WriteLine(a.Summary);
        AssertCounters(a);
        Assert.True(a.Protected > 0);
        Assert.All(a.Rows.Where(r => r.State == BatchRowState.AwardProtected), r => Assert.Null(r.Estimate));
        Assert.DoesNotContain(a.Rows.Where(r => r.State == BatchRowState.Computable), r => r.Risk is not null);
        Assert.True(a.CanApply);
    }
}
