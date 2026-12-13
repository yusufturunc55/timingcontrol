using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 34: Manuel Derece Girişi, Toplu Derece Hesaplama ve ödül sıralaması koruması. SENTETİK test yarışı (gerçek yarış verisi yok).
/// Kurgu: 10K (Start · CP1 3 km · CP2 6 km · ana Finish 10 km) ve 5K (Start · CP1 2,5 km · CP2 4 km · AYRI Finish noktası 5 km).
/// 10K'da CP2 reader'ı çalışmadı (yalnızca 1 numara okundu); 3 numaranın CP1'i de yok; 21 numara yalnızca Start + CP1 (koşuyor).
/// 5K tam; 5010 numaranın Finish'i yok.
/// </summary>
public class Revizyon34ManuelDereceTests(ITestOutputHelper output)
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);
    private long _seq;

    private sealed class Setup : IAsyncDisposable
    {
        public required TempDir Dir;
        public required EventRuntime Rt;
        public required string Path;
        public required Race K10, K5;
        public required TimingPoint FinishB;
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
    private static string Clock(DateTime t) => t.ToString("HH:mm:ss.ff", System.Globalization.CultureInfo.InvariantCulture);

    private Setup Create(bool reads = true)
    {
        var dir = new TempDir();
        string path = dir.File(RaceFolder.DbFileName);
        var rt = TestEvents.CreateNew(path, "Revizyon 34 Test Koşusu", DataClass.Real, new AppLog(dir.File("log")), Quiet);
        var k10 = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var k5 = rt.SaveRace(new Race(0, "5K", 2, 5000, 1, null, 0));
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        var finish = rt.MainFinish!;
        var finishB = rt.SavePoint(new TimingPoint(0, "Finish B", PointKind.Finish, rt.Engine.Points.Max(p => p.SortOrder) + 1, 0));
        rt.SaveCourse(k10.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "CP1", PointKind.Checkpoint, 3000),
            new CourseEditItem(0, "CP2", PointKind.Checkpoint, 6000), new CourseEditItem(finish.Id, finish.Name, PointKind.Finish, 10000)]);
        rt.SaveCourse(k5.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "CP1", PointKind.Checkpoint, 2500),
            new CourseEditItem(0, "CP2", PointKind.Checkpoint, 4000), new CourseEditItem(finishB.Id, finishB.Name, PointKind.Finish, 5000)]);
        var point = new Dictionary<string, TimingPoint>();
        foreach (var race in new[] { k10, k5 })
        {
            foreach (var p in rt.Engine.GetCourseLayout(race.Id)) point[$"{race.Name}/{p.Name}"] = p;
        }
        var reader = new Dictionary<string, int>();
        int port = 12000;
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
            Dir = dir, Rt = rt, Path = path, K10 = rt.Engine.Races.Single(r => r.Name == "10K"), K5 = rt.Engine.Races.Single(r => r.Name == "5K"),
            FinishB = finishB, Reader = reader, Point = point,
        };
        if (reads) RaceReads(s);
        return s;
    }

    private RawRead Raw(int readerId, string chip, DateTime at)
    {
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, at));
        return new RawRead(readerId, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, Interlocked.Increment(ref _seq));
    }

    /// <summary>10K: Start +10 sn, CP1 15:00+i (3 hariç), CP2 yalnızca 1'de, Finish 50:00+i (21 hariç). 5K: Start +12 sn, CP1 14:00, CP2 22:00, Finish B 28:00+k (5010 hariç).</summary>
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
    private static Athlete Bib(Setup s, string bib) => s.Rt.Engine.Athletes.Single(a => a.Bib == bib);
    private static AthleteResult Res(Setup s, string bib) => s.Rt.Engine.GetResult(Bib(s, bib).Id)!;
    private static void ZeroRules(Setup s)
    {
        s.Rt.SaveAwardRules(new AwardRules(s.K10.Id, 0, 0, 0, 0, 0, 0));
        s.Rt.SaveAwardRules(new AwardRules(s.K5.Id, 0, 0, 0, 0, 0, 0));
    }

    private BatchRequest Cp2(Setup s, string reason = "CP2 reader arızası") =>
        new(s.K10.Id, s.Point["10K/CP2"].Id, "", "", null, null, reason);

    // ------------------------------------------------------------------ 1) tek sporcu, birden çok satır, kalıcılık

    [Fact]
    public async Task Manuel_derece_birden_cok_eksik_satir_tek_islemde_kaydedilir_yeniden_acilinca_korunur()
    {
        await using var s = Create();
        var rt = s.Rt;
        long raw = RawCount(rt);
        var sheet = rt.GetManualSheet("3", out string err)!;
        Assert.True(sheet is not null, err);
        // Yalnızca sporcunun kendi parkuru: Start, CP1, CP2, Finish (5K'nın noktaları ve Finish B yok).
        Assert.Equal([s.Point["10K/Start"].Id, s.Point["10K/CP1"].Id, s.Point["10K/CP2"].Id, s.Point["10K/Finish"].Id], sheet.Rows.Select(r => r.Point.Id));
        Assert.Equal([PassSource.Real, PassSource.Missing, PassSource.Missing, PassSource.Real], sheet.Rows.Select(r => r.Source));
        Assert.Equal([false, true, true, false], sheet.Rows.Select(r => r.CanEnter));
        Assert.Equal(TimeSpan.FromMinutes(50).Add(TimeSpan.FromSeconds(3)), sheet.Rows[3].GunDegree);

        var cp1 = s.Point["10K/CP1"].Id;
        var cp2 = s.Point["10K/CP2"].Id;
        var res = rt.SaveManualPasses(new ManualSaveRequest("3",
            [new ManualInput(cp1, ManualInputMode.Clock, "09:15:03"), new ManualInput(cp2, ManualInputMode.GunDegree, "0:30:03")],
            "Saha görevlisi formu", "CP reader arızası", AcceptWarnings: false));
        Assert.True(res.Saved, res.Message + " | " + string.Join("; ", res.Issues.Select(i => i.Message)));
        var r3 = Res(s, "3");
        Assert.Equal(Gun.AddMinutes(15).AddSeconds(3), r3.CourseTimes![1]);
        Assert.Equal(Gun.AddMinutes(30).AddSeconds(3), r3.CourseTimes[2]);
        Assert.Equal([false, true, true, false], r3.CourseManual!);
        Assert.Equal(TimeSpan.FromMinutes(50).Add(TimeSpan.FromSeconds(3)), r3.GunTime);   // gerçek Finish değişmedi
        Assert.Equal(raw, RawCount(rt));                                                    // ham okuma eklenmedi / silinmedi
        var entries = rt.Db.GetManualEntries().Where(m => m.Bib == "3").ToList();
        Assert.Equal(2, entries.Count);
        Assert.Single(entries.Select(e => e.OperationId).Distinct());                        // tek işlem grubu
        Assert.All(entries, e => Assert.Equal("CP reader arızası", e.Reason));
        Assert.Equal("manual", rt.Db.GetAssistantOperations().Single(o => o.Id == res.OperationId).Kind);

        // Kaydedilen manuel satır artık kilitli: normal girişle değiştirilemez.
        var again = rt.SaveManualPasses(new ManualSaveRequest("3", [new ManualInput(cp1, ManualInputMode.Clock, "09:15:30")], "", "deneme", true));
        Assert.False(again.Saved);
        Assert.Contains(again.Issues, i => i.Code == "locked");

        // Yeniden açılış: manuel geçişler ve bilgileri korunur.
        await rt.DisposeAsync();
        s.Rt = EventRuntime.Open(s.Path, new AppLog(s.Dir.File("log2")), Quiet);
        var reopened = s.Rt.GetManualSheet("3", out _)!;
        Assert.Equal(PassSource.Manual, reopened.Rows[1].Source);
        Assert.Equal(Gun.AddMinutes(30).AddSeconds(3), reopened.Rows[2].Time);
        Assert.Equal("Saha görevlisi formu", reopened.Rows[2].Manual!.Source);
        Assert.Equal((int)ManualInputMode.GunDegree, reopened.Rows[2].Manual!.InputMode);
        Assert.Equal(raw, RawCount(s.Rt));
    }

    // ------------------------------------------------------------------ 2) Mat derecesi ve doğrulama

    [Fact]
    public async Task Mat_derecesi_ve_dogrulama_hatalari_sonuca_islenmez()
    {
        await using var s = Create();
        var rt = s.Rt;
        var sheet = rt.GetManualSheet("4", out _)!;
        int cp2 = s.Point["10K/CP2"].Id;
        List<ManualPassIssue> Check(ManualInputMode mode, string text) => rt.CheckManualInputs(sheet, [new ManualInput(cp2, mode, text)]).Issues;

        var mat = rt.CheckManualInputs(sheet, [new ManualInput(cp2, ManualInputMode.MatDegree, "0:30:00")]);
        Assert.Empty(mat.Issues);
        Assert.Equal(Gun.AddMinutes(30).AddSeconds(10), mat.Entries.Single().Time);       // Mat referansı = start matı 09:00:10
        Assert.Contains(Check(ManualInputMode.Clock, "09:10:00"), i => i.Code == "before-prev");   // CP1 09:15:04'ten önce
        Assert.Contains(Check(ManualInputMode.Clock, "09:55:00"), i => i.Code == "after-next");    // Finish 09:50:04'ten sonra
        Assert.Contains(Check(ManualInputMode.Clock, "25:99"), i => i.Code == "invalid");
        Assert.Contains(Check(ManualInputMode.Clock, "08:59:00"), i => i.Code == "negative");
        Assert.Contains(Check(ManualInputMode.GunDegree, "-0:10:00"), i => i.Code == "invalid");
        var warn = Check(ManualInputMode.Clock, "09:16:00");                                        // 3 km 56 sn: olağan dışı etap
        Assert.Contains(warn, i => i.Code == "unusual-leg" && i.Level == IssueLevel.Warning);
        Assert.DoesNotContain(warn, i => i.Level == IssueLevel.Error);
        // Parkurda olmayan nokta (5K'nın CP1'i) reddedilir.
        Assert.Contains(rt.CheckManualInputs(sheet, [new ManualInput(s.Point["5K/CP1"].Id, ManualInputMode.Clock, "09:20:00")]).Issues, i => i.Code == "slot");

        // Hatalı kayıt yazılmaz; neden zorunlu; uyarı ayrıca onaylanmadan kaydedilmez.
        Assert.False(rt.SaveManualPasses(new ManualSaveRequest("4", [new ManualInput(cp2, ManualInputMode.Clock, "09:10:00")], "", "neden", true)).Saved);
        Assert.False(rt.SaveManualPasses(new ManualSaveRequest("4", [new ManualInput(cp2, ManualInputMode.Clock, "09:30:00")], "", "", true)).Saved);
        var unconfirmed = rt.SaveManualPasses(new ManualSaveRequest("4", [new ManualInput(cp2, ManualInputMode.Clock, "09:16:00")], "", "neden", false));
        Assert.False(unconfirmed.Saved);
        Assert.True(unconfirmed.HasWarnings);
        Assert.Empty(rt.Db.GetManualEntries());
        Assert.Null(Res(s, "4").CourseTimes![2]);
        var confirmed = rt.SaveManualPasses(new ManualSaveRequest("4", [new ManualInput(cp2, ManualInputMode.Clock, "09:16:00")], "", "neden", true));
        Assert.True(confirmed.Saved, confirmed.Message);
        Assert.Contains("olağan dışı", rt.Db.GetManualEntries().Single().Warnings);
    }

    // ------------------------------------------------------------------ 3) gerçek ölçüm kilidi ve yetkili düzeltme

    [Fact]
    public async Task Gercek_olcum_kilitli_duzeltme_yetkili_onayi_ister_ham_okuma_degismez_geri_alinir()
    {
        await using var s = Create();
        var rt = s.Rt;
        long raw = RawCount(rt);
        int cp1 = s.Point["10K/CP1"].Id;
        var real = Gun.AddMinutes(15).AddSeconds(5);
        Assert.Equal(real, Res(s, "5").CourseTimes![1]);

        var locked = rt.SaveManualPasses(new ManualSaveRequest("5", [new ManualInput(cp1, ManualInputMode.Clock, "09:15:30")], "", "neden", true));
        Assert.False(locked.Saved);
        Assert.Contains(locked.Issues, i => i.Code == "locked");
        var noApprover = rt.CorrectPass(new ManualCorrectionRequest("5", new ManualInput(cp1, ManualInputMode.Clock, "09:15:30"), "Video", "Reader saat kayması", "", true));
        Assert.False(noApprover.Saved);
        Assert.Contains("yetkili", noApprover.Message);

        var ok = rt.CorrectPass(new ManualCorrectionRequest("5", new ManualInput(cp1, ManualInputMode.Clock, "09:15:30"), "Video", "Reader saat kayması", "Hakem A", true));
        Assert.True(ok.Saved, ok.Message);
        Assert.Equal(Gun.AddMinutes(15).AddSeconds(30), Res(s, "5").CourseTimes![1]);
        Assert.True(Res(s, "5").CourseManual![1]);
        Assert.Equal(PassSource.Corrected, rt.GetManualSheet("5", out _)!.Rows[1].Source);
        var rec = rt.Db.GetManualEntries().Single();
        Assert.Equal(ManualEntryKind.Correction, rec.Kind);
        Assert.Equal("Hakem A", rec.ApprovedBy);
        Assert.Equal(real, rec.ReplacedTime);
        // Ham okuma ve motorun ham geçişi değişmedi.
        Assert.Equal(raw, RawCount(rt));
        Assert.Contains(rt.Engine.GetCrossings(Bib(s, "5").Id), c => c.PointId == cp1 && c.First == real && c.RealReads > 0);

        var undo = rt.UndoPassOperation(ok.OperationId);
        Assert.Equal(1, undo.Manual);
        Assert.Equal(real, Res(s, "5").CourseTimes![1]);
        Assert.Equal(PassSource.Real, rt.GetManualSheet("5", out _)!.Rows[1].Source);
        Assert.True(rt.Db.GetManualEntries().Single().Cancelled);   // kayıt silinmez, iptal görünür
    }

    // ------------------------------------------------------------------ 4) toplu hesaplama: önizleme, onay, grup geri alma

    [Fact]
    public async Task Toplu_hesaplama_onizleme_sayilari_onay_ve_grup_halinde_geri_alma()
    {
        await using var s = Create();
        var rt = s.Rt;
        long raw = RawCount(rt);
        var official = rt.Engine.Athletes.ToDictionary(a => a.Id, a => rt.Engine.GetResult(a.Id)!);

        // Ödül kuralları tanımsızken toplu işlem yapılmaz.
        Assert.Contains("ödül kuralları tanımlanmamış", rt.Batch.Preview(Cp2(s)).Blocker);
        ZeroRules(s);

        var p = rt.Batch.Preview(Cp2(s));
        output.WriteLine(p.Summary);
        Assert.Null(p.Blocker);
        Assert.Equal(19, p.MissingTotal);                    // 2..20 (1'in CP2'si gerçek; 21 henüz geçmedi)
        Assert.Equal(0, p.Protected);
        Assert.Equal(19, p.Computable + p.Insufficient);
        Assert.Equal(p.Computable, p.EstimatesToCreate);
        Assert.True(p.CanApply);
        var row2 = p.Rows.Single(r => r.Athlete.Bib == "2");
        Assert.Equal(Gun.AddMinutes(30).AddSeconds(2), row2.Estimate);   // 15:02 + 35:00 × 3/7
        Assert.Empty(rt.Db.GetEstimates(activeOnly: false));             // önizleme yazmaz
        Assert.False(rt.Batch.Preview(Cp2(s, reason: " ")).CanApply);     // neden zorunlu

        // Göğüs no aralığı ve arıza aralığı
        Assert.Equal(6, rt.Batch.Preview(Cp2(s) with { BibFrom = "10", BibTo = "15" }).MissingTotal);
        var outside = rt.Batch.Preview(Cp2(s) with { FaultFrom = Gun.AddMinutes(31), FaultTo = Gun.AddMinutes(40) });
        Assert.Equal(0, outside.Computable);                              // tahminler 09:30'da, arıza aralığının dışında
        // Start / Finish ve başka mesafenin noktası
        Assert.Contains("Start ve Finish", rt.Batch.Preview(Cp2(s) with { PointId = s.Point["10K/Finish"].Id }).Blocker);
        Assert.Contains("parkurunda tanımlı değil", rt.Batch.Preview(Cp2(s) with { PointId = s.Point["5K/CP2"].Id }).Blocker);

        var applied = rt.Batch.Apply(Cp2(s), p);
        Assert.True(applied.Applied, applied.Message);
        Assert.Equal(p.Computable, applied.Added);
        var est = rt.Db.GetEstimates(activeOnly: true);
        Assert.Equal(applied.Added, est.Count);
        Assert.All(est, e => Assert.Equal(applied.OperationId, e.OperationId));
        // Tahmin sonuca, Gun / Mat'a, geçiş dizisine ve ham okumaya girmez.
        Assert.Equal(raw, RawCount(rt));
        foreach (var a in rt.Engine.Athletes)
        {
            var r = rt.Engine.GetResult(a.Id)!;
            Assert.Equal(official[a.Id].GunTime, r.GunTime);
            Assert.Equal(official[a.Id].MatTime, r.MatTime);
            Assert.Equal(official[a.Id].ReadCount, r.ReadCount);
        }
        Assert.Null(Res(s, "2").CourseTimes![2]);
        Assert.Equal(PassSource.Estimated, rt.GetManualSheet("2", out _)!.Rows[2].Source);
        // Aynı istek tekrar: mevcut tahminin üzerine yazılmaz.
        Assert.Equal(0, rt.Batch.Preview(Cp2(s)).MissingTotal);

        var undo = rt.UndoPassOperation(applied.OperationId);
        Assert.Equal(applied.Added, undo.Estimates);
        Assert.Empty(rt.Db.GetEstimates(activeOnly: true));
        Assert.Equal(applied.Added, rt.Db.GetEstimates(activeOnly: false).Count(e => e.Status == EstimateStatus.Undone));   // geçmiş korunur

        // Kural kaldırılınca yine engellenir.
        rt.RemoveAwardRules(s.K10.Id);
        Assert.Null(rt.GetAwardRules(s.K10.Id));
        Assert.NotNull(rt.Batch.Preview(Cp2(s)).Blocker);
    }

    // ------------------------------------------------------------------ 5) ödül koruması

    [Fact]
    public async Task Odul_korumasi_ilk_siralar_eksik_parkur_belirsizligi_Mat_ve_kosan_sporcu()
    {
        await using var s = Create();
        var rt = s.Rt;
        rt.SaveAwardRules(new AwardRules(s.K10.Id, 3, 0, 0, 0, 0, 0));
        rt.SaveAwardRules(new AwardRules(s.K5.Id, 0, 0, 1, 0, 0, 0));
        var p = rt.Batch.Preview(Cp2(s));
        foreach (var r in p.Rows.Where(r => r.State == BatchRowState.AwardProtected)) output.WriteLine($"{r.Athlete.Bib}: {r.Note}");
        // Gun sırası 1-3 (1, 2, 3) + ilk 3'te parkuru eksik 2 sporcu (2, 3) → 4 ve 5 de ödül sırasına girebilir.
        Assert.Equal(["2", "3", "4", "5"], p.Rows.Where(r => r.State == BatchRowState.AwardProtected).Select(r => r.Athlete.Bib));
        Assert.Equal(15, p.Computable);
        Assert.All(p.Rows.Where(r => r.State == BatchRowState.AwardProtected), r => Assert.NotEmpty(r.Risk!.Reasons));
        Assert.Contains("CP2", p.Rows.Single(r => r.Athlete.Bib == "3").MissingPoints);
        Assert.Contains("CP1", p.Rows.Single(r => r.Athlete.Bib == "3").MissingPoints);

        var ev = AwardGuard.Evaluate(rt.Engine, rt.GetAwardRules(s.K10.Id)!);
        Assert.True(ev.IsProtected(Bib(s, "21").Id));                     // koşuyor; son geçişi sınır süresinden kısa
        Assert.Contains(ev.Protected[Bib(s, "21").Id].Reasons, x => x.Contains("henüz bitirmedi"));
        Assert.False(ev.IsProtected(Bib(s, "12").Id));
        // Kadın klasmanı (5K): ilk sıradaki korunur; yaş kategorisi ve erkek klasmanı ayrı.
        Assert.True(AwardGuard.Evaluate(rt.Engine, rt.GetAwardRules(s.K5.Id)!).IsProtected(Bib(s, "5001").Id));
        var age = AwardGuard.Evaluate(rt.Engine, new AwardRules(s.K10.Id, 0, 0, 0, 1, 0, 0));
        Assert.True(age.IsProtected(Bib(s, "1").Id));
        Assert.False(age.IsProtected(Bib(s, "6").Id));
        var male = AwardGuard.Evaluate(rt.Engine, new AwardRules(s.K10.Id, 0, 2, 0, 0, 0, 0));
        Assert.True(male.IsProtected(Bib(s, "2").Id));
        Assert.Equal(2, male.GenderRank[Bib(s, "2").Id]);

        // Koruma yetkili onayı olmadan kapatılamaz; onayla kapatılınca ödül adayları da hesaplanır.
        Assert.Contains("yetkili", rt.Batch.Preview(Cp2(s) with { AwardProtection = false }).Blocker);
        var off = rt.Batch.Preview(Cp2(s) with { AwardProtection = false, ProtectionOffApprovedBy = "Hakem A" });
        Assert.Equal(0, off.Protected);
        Assert.Equal(19, off.Computable + off.Insufficient);

        // Uygulamada ödül adaylarına tahmin yazılmaz.
        var applied = rt.Batch.Apply(Cp2(s), p);
        Assert.True(applied.Applied, applied.Message);
        var ids = new[] { "2", "3", "4", "5" }.Select(b => Bib(s, b).Id).ToHashSet();
        Assert.DoesNotContain(rt.Db.GetEstimates(activeOnly: true), e => ids.Contains(e.AthleteId));
    }

    // ------------------------------------------------------------------ 6) farklı mesafe, farklı Finish noktası

    [Fact]
    public async Task Farkli_mesafe_ve_farkli_Finish_noktasi_manuel_finis_sonuca_girer()
    {
        await using var s = Create();
        var rt = s.Rt;
        Assert.Equal(s.FinishB.Id, rt.FinishOf(s.K5.Id)!.Id);
        var sheet = rt.GetManualSheet("5010", out _)!;
        Assert.Equal([s.Point["5K/Start"].Id, s.Point["5K/CP1"].Id, s.Point["5K/CP2"].Id, s.FinishB.Id], sheet.Rows.Select(r => r.Point.Id));
        Assert.DoesNotContain(sheet.Rows, r => r.Point.Id == rt.MainFinish!.Id);
        Assert.Equal(PassSource.Missing, sheet.Rows[3].Source);
        Assert.Null(Res(s, "5010").GunTime);

        // Ana Finish'e (bu mesafenin parkurunda değil) giriş reddedilir.
        Assert.Contains(rt.CheckManualInputs(sheet, [new ManualInput(rt.MainFinish!.Id, ManualInputMode.Clock, "09:28:30")]).Issues, i => i.Code == "slot");
        var ok = rt.SaveManualPasses(new ManualSaveRequest("5010", [new ManualInput(s.FinishB.Id, ManualInputMode.GunDegree, "0:28:30")], "Kâğıt finiş listesi",
            "Finish B reader'ı kapandı", true));
        Assert.True(ok.Saved, ok.Message);
        var r = Res(s, "5010");
        Assert.Equal(AthleteStatus.Finished, r.Status);
        Assert.Equal(new TimeSpan(0, 28, 30), r.GunTime);
        Assert.True(r.CourseManual![3]);
        // 10K sporcusu bu Finish noktasından etkilenmez.
        Assert.Equal(TimeSpan.FromMinutes(50).Add(TimeSpan.FromSeconds(7)), Res(s, "7").GunTime);
    }

    // ------------------------------------------------------------------ 7) geç gelen gerçek veri ve çakışma

    [Fact]
    public async Task Gec_gelen_gercek_veri_tahminin_yerini_alir_manuel_cakisma_bildirilir_geri_alma_gercegi_silmez()
    {
        await using var s = Create();
        var rt = s.Rt;
        ZeroRules(s);
        var applied = rt.Batch.Apply(Cp2(s));
        Assert.True(applied.Applied, applied.Message);
        int a6 = Bib(s, "6").Id, a7 = Bib(s, "7").Id;
        int cp2 = s.Point["10K/CP2"].Id;

        // 6: gerçek CP2 okuması sonradan geldi → gerçek önceliklidir, tahmin geçmişte kalır.
        rt.Db.AppendReads([Raw(s.Reader["10K/CP2"], Chip(6), Gun.AddMinutes(30).AddSeconds(40))]);
        rt.Rebuild();
        rt.Assistant.CheckRealData();
        Assert.DoesNotContain(rt.Db.GetEstimates(activeOnly: true), e => e.AthleteId == a6);
        Assert.Contains(rt.Db.GetEstimates(activeOnly: false), e => e.AthleteId == a6 && e.Status == EstimateStatus.Superseded);
        Assert.Equal(Gun.AddMinutes(30).AddSeconds(40), Res(s, "6").CourseTimes![2]);

        // 7: tahmini satıra manuel giriş yapılabilir; manuel geçiş tahminin yerini alır.
        var man = rt.SaveManualPasses(new ManualSaveRequest("7", [new ManualInput(cp2, ManualInputMode.Clock, "09:30:07")], "Hakem formu", "Reader arızası", true));
        Assert.True(man.Saved, man.Message);
        Assert.DoesNotContain(rt.Db.GetEstimates(activeOnly: true), e => e.AthleteId == a7);
        Assert.Null(rt.CheckManualConflicts());

        // Sonra farklı zamanlı gerçek okuma gelir → çakışma bildirilir (bir kez), hiçbir kayıt silinmez.
        long rawBefore = RawCount(rt);
        rt.Db.AppendReads([Raw(s.Reader["10K/CP2"], Chip(7), Gun.AddMinutes(31).AddSeconds(30))]);
        rt.Rebuild();
        var conflicts = rt.GetManualConflicts();
        Assert.Equal("7", Assert.Single(conflicts).Athlete.Bib);
        Assert.NotNull(rt.CheckManualConflicts());
        Assert.Null(rt.CheckManualConflicts());
        Assert.Single(rt.Db.GetManualEntries());

        // Manuel işlem geri alınır: sonradan gelen gerçek okuma kalır ve geçerli olur.
        rt.UndoPassOperation(man.OperationId);
        Assert.Equal(rawBefore + 1, RawCount(rt));
        Assert.Equal(Gun.AddMinutes(31).AddSeconds(30), Res(s, "7").CourseTimes![2]);
        Assert.False(Res(s, "7").CourseManual![2]);
    }

    // ------------------------------------------------------------------ 8) kesinleşmiş sonuç

    [Fact]
    public async Task Kesinlesmis_sonucta_degisiklik_yetkili_onayi_ister_toplu_tahmin_uygulanmaz()
    {
        await using var s = Create();
        var rt = s.Rt;
        ZeroRules(s);
        rt.SetResultsFinal(true);
        int cp2 = s.Point["10K/CP2"].Id;
        var denied = rt.SaveManualPasses(new ManualSaveRequest("8", [new ManualInput(cp2, ManualInputMode.Clock, "09:30:08")], "", "Reader arızası", true));
        Assert.False(denied.Saved);
        Assert.Contains("kesinleştirilmiş", denied.Message);
        var ok = rt.SaveManualPasses(new ManualSaveRequest("8", [new ManualInput(cp2, ManualInputMode.Clock, "09:30:08")], "", "Reader arızası", true, "Baş hakem"));
        Assert.True(ok.Saved, ok.Message);
        Assert.Equal("Baş hakem", rt.Db.GetManualEntries().Single().ApprovedBy);
        Assert.Contains("kesinleştirilmiş", rt.Batch.Preview(Cp2(s)).Blocker);
        Assert.False(rt.Batch.Apply(Cp2(s)).Applied);
    }

    // ------------------------------------------------------------------ 9) YBT Asistan örnek komutu

    [Fact]
    public async Task Asistan_ornek_komutu_ayni_motoru_ve_odul_korumasini_kullanir()
    {
        await using var s = Create();
        var rt = s.Rt;
        const string command = "10K mesafesinde CP2 verileri eksik. Önceki ve sonraki noktalara göre hesapla ama ödül alabilecek sporculara dokunma.";
        // Kural yokken asistan da uygulamaz.
        var blocked = rt.Assistant.Ask(command);
        output.WriteLine(blocked.Text + "\n" + blocked.Preview?.Details);
        Assert.False(blocked.Preview?.CanApply ?? false);

        rt.SaveAwardRules(new AwardRules(s.K10.Id, 3, 0, 0, 0, 0, 0));
        var reply = rt.Assistant.Ask(command);
        output.WriteLine(reply.Text + "\n" + reply.Preview?.Details);
        var preview = Assert.IsType<Timing.App.Assistant.AssistantPreview>(reply.Preview);
        Assert.True(preview.CanApply);
        Assert.Empty(rt.Db.GetEstimates(activeOnly: false));
        var done = rt.Assistant.Confirm(preview.Id);
        Assert.True(done.Changed, done.Text);
        var est = rt.Db.GetEstimates(activeOnly: true);
        Assert.Equal(15, est.Count);   // ödül adayları (2, 3, 4, 5) hariç
        var protectedIds = new[] { "2", "3", "4", "5" }.Select(b => Bib(s, b).Id).ToHashSet();
        Assert.DoesNotContain(est, e => protectedIds.Contains(e.AthleteId));
        Assert.All(est, e => Assert.Equal(s.Point["10K/CP2"].Id, e.PointId));   // 5K'nın aynı adlı CP2'si etkilenmez
        // Geri alma tek grup.
        rt.Assistant.UndoLast();
        Assert.Empty(rt.Db.GetEstimates(activeOnly: true));
    }

    // ------------------------------------------------------------------ 10) dışa aktarma veri türlerini ayırır

    [Fact]
    public async Task Disa_aktarma_manuel_ve_tahmini_degerleri_isaretler_ve_aciklar()
    {
        await using var s = Create();
        var rt = s.Rt;
        ZeroRules(s);
        var plain = ResultExporter.BuildTable(rt, [.. rt.Engine.Athletes.Select(a => a.Id)]);
        Assert.Empty(plain.Legend);
        Assert.DoesNotContain(plain.Sections.SelectMany(x => x.Rows).SelectMany(r => r), c => c.EndsWith(ResultExporter.ManualMark, StringComparison.Ordinal));

        Assert.True(rt.SaveManualPasses(new ManualSaveRequest("5010", [new ManualInput(s.FinishB.Id, ManualInputMode.Clock, "09:28:30")], "", "Kâğıt liste", true)).Saved);
        Assert.True(rt.Batch.Apply(Cp2(s)).Applied);
        var table = ResultExporter.BuildTable(rt, [.. rt.Engine.Athletes.Select(a => a.Id)]);
        foreach (var l in table.Legend) output.WriteLine(l);
        Assert.Equal(2, table.Legend.Count);
        var k5 = table.Sections.Single(x => x.Distance == "5K");
        string[] Row(ResultSection sec, string bib) => sec.Rows.Single(r => r[ResultExporter.ColBib] == bib);
        var row5010 = Row(k5, "5010");
        output.WriteLine(string.Join(" | ", row5010));
        Assert.Contains(row5010, c => c.Contains("28:30", StringComparison.Ordinal) && c.EndsWith(ResultExporter.ManualMark, StringComparison.Ordinal));
        var k10 = table.Sections.Single(x => x.Distance == "10K");
        Assert.Contains(Row(k10, "2"), c => c.StartsWith(ResultExporter.EstimateMark, StringComparison.Ordinal));
        Assert.DoesNotContain(Row(k10, "1"), c => c.StartsWith(ResultExporter.EstimateMark, StringComparison.Ordinal));
        Assert.DoesNotContain(Row(k10, "1"), c => c.EndsWith(ResultExporter.ManualMark, StringComparison.Ordinal));
    }
}
