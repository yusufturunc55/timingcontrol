using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 78: Manuel Derece Ekle'de BÜTÜN derecelerin (START, ara noktalar, FINISH; chip / manuel / tahmini) düzenlenmesi, START / FINISH
/// değişince etap oranları korunarak otomatik yeniden hesaplama, elle değiştirilen ara noktanın sabit referans olması, tek atomik kayıt,
/// tek Geri Al ve ham chip okumalarının korunması. SENTETİK yarış (gerçek yarış verisi yok).
/// Kurgu: 10K (Start 0 · CP1 3000 m · CP2 6000 m · Finish 10000 m), resmi start 09:00.
/// </summary>
public class Revizyon78DereceDuzenlemeTests
{
    private static readonly DateTime Gun = new(2026, 12, 13, 9, 0, 0);
    private long _seq;
    private static RuntimeOptions Quiet => new() { FolderServices = false };
    private static string Chip(int n) => "0580" + n.ToString("D8");

    // Sporcu 1'in gerçek chip geçişleri (milisaniyeli): START 00:00:30.250 · CP1 00:15:10.500 · CP2 00:30:40.750 · FINISH 00:51:20.120.
    private static readonly DateTime S1 = Gun + new TimeSpan(0, 0, 0, 30, 250);
    private static readonly DateTime C1 = Gun + new TimeSpan(0, 0, 15, 10, 500);
    private static readonly DateTime C2 = Gun + new TimeSpan(0, 0, 30, 40, 750);
    private static readonly DateTime F1 = Gun + new TimeSpan(0, 0, 51, 20, 120);

    private sealed class Setup : IAsyncDisposable
    {
        public required TempDir Dir;
        public required EventRuntime Rt;
        public required string Path;
        public required Dictionary<string, int> Reader;
        public required Dictionary<string, TimingPoint> Point;

        public async ValueTask DisposeAsync()
        {
            await Rt.DisposeAsync();
            Dir.Dispose();
        }

        public async Task ReopenAsync()
        {
            await Rt.DisposeAsync();
            Rt = EventRuntime.Open(Path, new AppLog(Dir.File("log2")), Quiet);
        }
    }

    private Setup Create(bool chips = true)
    {
        var dir = new TempDir();
        string path = dir.File(RaceFolder.DbFileName);
        var rt = TestEvents.CreateNew(path, "Revizyon 78 Test Koşusu", DataClass.Real, new AppLog(dir.File("log")), Quiet);
        var k10 = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        var finish = rt.MainFinish!;
        rt.SaveCourse(k10.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "CP1", PointKind.Checkpoint, 3000),
            new CourseEditItem(0, "CP2", PointKind.Checkpoint, 6000), new CourseEditItem(finish.Id, finish.Name, PointKind.Finish, 10000)]);
        var point = rt.Engine.GetCourseLayout(k10.Id).ToDictionary(p => p.Name);
        var reader = new Dictionary<string, int>();
        int port = 12800;
        foreach (var (name, p) in point) reader[name] = rt.SaveReader(new ReaderConfig(0, name, "127.0.0.1", port++, p.Id, true)).Config.Id;
        rt.ImportAthletes([.. Enumerable.Range(1, 3).Select(i => new ImportedAthlete(i.ToString(), Chip(i), "Ad" + i, "Soyad", "10K", "TUR", "", "E", "30-34"))]);
        rt.SetGun(k10.Id, Gun, "test");
        var s = new Setup { Dir = dir, Rt = rt, Path = path, Reader = reader, Point = point };
        if (chips)
        {
            string startName = start.Name, finishName = finish.Name;
            rt.Db.AppendReads([
                Raw(reader[startName], Chip(1), S1), Raw(reader["CP1"], Chip(1), C1), Raw(reader["CP2"], Chip(1), C2), Raw(reader[finishName], Chip(1), F1),
                // Sporcu 2: 00:50:00'da bitirir (sporcu 1'den önde).
                Raw(reader[startName], Chip(2), Gun.AddSeconds(20)), Raw(reader["CP1"], Chip(2), Gun.AddMinutes(15)),
                Raw(reader["CP2"], Chip(2), Gun.AddMinutes(30)), Raw(reader[finishName], Chip(2), Gun.AddMinutes(50)),
            ]);
            rt.Rebuild();
        }
        return s;
    }

    private RawRead Raw(int readerId, string chip, DateTime at)
    {
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, at));
        return new RawRead(readerId, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, Interlocked.Increment(ref _seq));
    }

    private static long RawCount(EventRuntime rt) => rt.Db.StreamTagReads((_, _, _) => { });
    private static Athlete Bib(EventRuntime rt, string bib) => rt.Engine.Athletes.Single(a => a.Bib == bib);
    private static string Issues(DegreePlan p) => string.Join(" | ", p.Issues.Select(i => i.Message));

    /// <summary>Kullanıcının formülü: yeni = yeniS + (eski − eskiS) · (yeniF − yeniS) / (eskiF − eskiS).</summary>
    private static DateTime Scale(DateTime old, DateTime oldS, DateTime oldF, DateTime newS, DateTime newF) =>
        new(newS.Ticks + (long)Math.Round((newF.Ticks - newS.Ticks) * ((double)(old.Ticks - oldS.Ticks) / (oldF.Ticks - oldS.Ticks))));

    // ------------------------------------------------------------------ 1) bütün satırlar düzenlenebilir, mevcut dereceler korunur

    [Fact]
    public async Task Butun_satirlar_duzenlenebilir_degismeyen_chip_milisaniyesi_korunur()
    {
        await using var s = Create();
        var rt = s.Rt;
        var sheet = rt.GetManualSheet("1", out _)!;
        Assert.All(sheet.Rows, r => Assert.Null(ManualDegreePlanner.LockReason(sheet, r)));   // chip START / ara / FINISH kilitli değil
        var plan = rt.PlanManualDegree(sheet, null, null, null);
        Assert.Empty(plan.Changes);
        Assert.Equal([S1, C1, C2, F1], plan.Rows.Select(r => r.Time!.Value));          // milisaniyeler aynen
        Assert.All(plan.Rows, r => Assert.Equal(DegreeSource.Chip, r.Source));
        // Kutularda gösterilen tam saniye değeri (değiştirilmeden) yeniden yazılırsa değişiklik sayılmaz: gerçek milisaniye korunur.
        var same = rt.PlanManualDegree(sheet, null, null, new Dictionary<int, DateTime> { [1] = Gun + new TimeSpan(0, 15, 10), [3] = Gun + new TimeSpan(0, 51, 20) });
        Assert.Empty(same.Changes);
        Assert.Equal(C1, same.Rows[1].Time);
        // Kaydedilecek değişiklik yok → hiçbir şey yazılmaz.
        var res = rt.SaveManualDegree(new ManualDegreeRequest("1", null, null, new Dictionary<int, DateTime>(), "Kamera", "Kontrol", true, "Hakem"));
        Assert.False(res.Saved);
        Assert.Empty(rt.Db.GetUndoHistory());
    }

    // ------------------------------------------------------------------ 2) FINISH değişince bütün ara dereceler oranla

    [Fact]
    public async Task Finish_degisince_butun_ara_dereceler_etap_oranlariyla_yeniden_hesaplanir()
    {
        await using var s = Create();
        var rt = s.Rt;
        var sheet = rt.GetManualSheet("1", out _)!;
        var newF = Gun + new TimeSpan(0, 49, 0);
        var plan = rt.PlanManualDegree(sheet, null, newF, null);
        Assert.False(plan.HasErrors, Issues(plan));
        Assert.Equal([DegreeSource.Chip, DegreeSource.Estimated, DegreeSource.Estimated, DegreeSource.Manual], plan.Rows.Select(r => r.Source));
        Assert.Equal(S1, plan.Rows[0].Time);                                    // START değişmedi (milisaniyesiyle)
        Assert.Equal(Scale(C1, S1, F1, S1, newF), plan.Rows[1].Time);           // CP1 = yeniS + (eski − S) · (yeniF − S) / (F − S)
        Assert.Equal(Scale(C2, S1, F1, S1, newF), plan.Rows[2].Time);           // CP2 aynı formül (mevcut chip de yeniden hesaplanır)
        Assert.Equal(newF, plan.Rows[3].Time);
        Assert.Equal(C1, plan.Rows[1].Current);                                 // mevcut derece salt okunur bilgi
        Assert.True(plan.Rows[1].Difference < TimeSpan.Zero);
        // Etap oranları korunur: (CP1−S):(CP2−CP1):(F−CP2) eski ve yeni dağılımda aynı.
        double Ratio(IReadOnlyList<DateTime> t) => (t[1] - t[0]).TotalMilliseconds / (t[3] - t[0]).TotalMilliseconds;
        Assert.Equal(Ratio([S1, C1, C2, F1]), Ratio([.. plan.Rows.Select(r => r.Time!.Value)]), 6);
        Assert.Equal(newF - S1, plan.Total);
    }

    // ------------------------------------------------------------------ 3) START değişince de aynı hesap

    [Fact]
    public async Task Start_degisince_ve_ikisi_birlikte_degisince_formul_uygulanir_resmi_start_degismez()
    {
        await using var s = Create();
        var rt = s.Rt;
        var sheet = rt.GetManualSheet("1", out _)!;
        var newS = Gun.AddSeconds(45);
        var onlyStart = rt.PlanManualDegree(sheet, newS, null, null);
        Assert.False(onlyStart.HasErrors, Issues(onlyStart));
        Assert.Equal(DegreeSource.Manual, onlyStart.Rows[0].Source);
        Assert.Equal(F1, onlyStart.Rows[3].Time);                               // FINISH referans olarak kalır
        Assert.Equal(Scale(C1, S1, F1, newS, F1), onlyStart.Rows[1].Time);
        Assert.Equal(Scale(C2, S1, F1, newS, F1), onlyStart.Rows[2].Time);

        var newF = Gun + new TimeSpan(0, 55, 0);
        var both = rt.PlanManualDegree(sheet, newS, newF, null);
        Assert.Equal(Scale(C1, S1, F1, newS, newF), both.Rows[1].Time);
        Assert.Equal(Scale(C2, S1, F1, newS, newF), both.Rows[2].Time);
        Assert.Equal(Gun, rt.Engine.GetOfficialStart(Bib(rt, "1").Id));          // plan resmi Gun Start'a dokunmaz
    }

    // ------------------------------------------------------------------ 4) tek ara nokta elle; sabit referans

    [Fact]
    public async Task Elle_degistirilen_ara_nokta_sabit_referanstir_digerleri_referanslar_arasinda_hesaplanir()
    {
        await using var s = Create();
        var rt = s.Rt;
        var sheet = rt.GetManualSheet("1", out _)!;
        // Yalnızca CP1 değişir: START ve FINISH referans; CP2, CP1 ile FINISH arasında oranla.
        var cp1 = Gun + new TimeSpan(0, 16, 0);
        var single = rt.PlanManualDegree(sheet, null, null, new Dictionary<int, DateTime> { [1] = cp1 });
        Assert.False(single.HasErrors, Issues(single));
        Assert.Equal([DegreeSource.Chip, DegreeSource.Manual, DegreeSource.Estimated, DegreeSource.Chip], single.Rows.Select(r => r.Source));
        Assert.Equal(S1, single.Rows[0].Time);
        Assert.Equal(F1, single.Rows[3].Time);
        Assert.Equal(Scale(C2, C1, F1, cp1, F1), single.Rows[2].Time);

        // Önce FINISH değişti (hepsi otomatik), sonra CP1 elle: CP1 sabit kalır, CP2 yeni CP1 ile yeni FINISH arasında yeniden hesaplanır.
        var newF = Gun + new TimeSpan(0, 49, 0);
        var after = rt.PlanManualDegree(sheet, null, newF, new Dictionary<int, DateTime> { [1] = cp1 });
        Assert.Equal(cp1, after.Rows[1].Time);
        Assert.Equal(DegreeSource.Manual, after.Rows[1].Source);
        Assert.Equal(Scale(C2, C1, F1, cp1, newF), after.Rows[2].Time);
        Assert.Equal(DegreeSource.Estimated, after.Rows[2].Source);

        // Kronolojik sıra ve En Kısa Geçerli Derece korunur.
        // Yalnızca CP2 erkene alınırsa CP1 de START ile CP2 arasında yeniden hesaplanır (sıra korunur); iki elle değer ters sıradaysa hata.
        var early = rt.PlanManualDegree(sheet, null, null, new Dictionary<int, DateTime> { [2] = Gun.AddMinutes(10) });
        Assert.False(early.HasErrors, Issues(early));
        Assert.True(early.Rows[1].Time < early.Rows[2].Time);
        Assert.Contains(rt.PlanManualDegree(sheet, null, null, new Dictionary<int, DateTime> { [1] = Gun.AddMinutes(20), [2] = Gun.AddMinutes(10) }).Issues,
            i => i.Level == IssueLevel.Error);
        rt.SaveRace(rt.Engine.Races.Single() with { MinLapSeconds = 40 * 60 });
        var shortFinish = rt.PlanManualDegree(rt.GetManualSheet("1", out _)!, null, Gun.AddMinutes(30).AddSeconds(50), null);
        Assert.Contains(shortFinish.Issues, i => i.Code == "min-lap" || i.Code == "order");
    }

    // ------------------------------------------------------------------ 5) eski dağılım yoksa mesafeye orantılı

    [Fact]
    public async Task Gecerli_eski_dagilim_yoksa_mevcut_gecisler_korunur_eksikler_mesafeye_orantili()
    {
        await using var s = Create(chips: false);
        var rt = s.Rt;
        rt.Db.AppendReads([Raw(s.Reader["CP1"], Chip(3), Gun + new TimeSpan(0, 0, 15, 0, 400))]);
        rt.Rebuild();
        var sheet = rt.GetManualSheet("3", out _)!;
        var start = Gun.AddSeconds(10);
        var finish = Gun + new TimeSpan(0, 52, 0);
        var plan = rt.PlanManualDegree(sheet, start, finish, null);
        Assert.False(plan.HasErrors, Issues(plan));
        var cp1 = Gun + new TimeSpan(0, 0, 15, 0, 400);
        Assert.Equal(cp1, plan.Rows[1].Time);                                  // eski FINISH yok: gerçek CP1 aynen korunur
        Assert.Equal(DegreeSource.Chip, plan.Rows[1].Source);
        Assert.Equal(cp1.Ticks + (long)Math.Round((finish.Ticks - cp1.Ticks) * (3000.0 / 7000.0)), plan.Rows[2].Time!.Value.Ticks);
        Assert.Equal(DegreeSource.Estimated, plan.Rows[2].Source);

        // Hiç geçişi olmayan sporcu: bütün ara noktalar mesafeye orantılı.
        var empty = rt.PlanManualDegree(rt.GetManualSheet("2", out _)!, start, finish, null);
        Assert.Equal(start.Ticks + (long)Math.Round((finish.Ticks - start.Ticks) * 0.3), empty.Rows[1].Time!.Value.Ticks);
        Assert.Equal(start.Ticks + (long)Math.Round((finish.Ticks - start.Ticks) * 0.6), empty.Rows[2].Time!.Value.Ticks);
    }

    // ------------------------------------------------------------------ 6) kaydet: tek işlem, düzeltme kayıtları, sonuçlar güncellenir

    [Fact]
    public async Task Kaydet_tek_atomik_islem_sonuclar_guncellenir_ham_chip_degismez_geri_al_hepsini_dondurur()
    {
        await using var s = Create();
        var rt = s.Rt;
        long raw = RawCount(rt);
        int id1 = Bib(rt, "1").Id, id2 = Bib(rt, "2").Id;
        Assert.Equal(1, rt.Engine.GetResult(id2)!.OverallRank);                 // önce sporcu 2 önde
        var newF = Gun + new TimeSpan(0, 49, 0);
        var sheet = rt.GetManualSheet("1", out _)!;
        var plan = rt.PlanManualDegree(sheet, null, newF, null);

        // Mevcut gerçek ölçüm değişiyor: yetkili onayı olmadan kaydedilmez, hiçbir şey yazılmaz.
        var noApprover = rt.SaveManualDegree(new ManualDegreeRequest("1", null, newF, new Dictionary<int, DateTime>(), "Fotofiniş", "Reader saati kaydı", true));
        Assert.False(noApprover.Saved);
        Assert.Contains("yetkili onayı", noApprover.Message, StringComparison.Ordinal);
        Assert.Empty(rt.Db.GetUndoHistory());

        var res = rt.SaveManualDegree(new ManualDegreeRequest("1", null, newF, new Dictionary<int, DateTime>(), "Fotofiniş", "Reader saati kaydı", true, "Baş hakem"));
        Assert.True(res.Saved, res.Message);
        var undo = Assert.Single(rt.Db.GetUndoHistory());
        Assert.Equal(res.OperationId, undo.OperationId);
        var stored = rt.Db.GetManualEntriesOf(res.OperationId);
        Assert.Equal(3, stored.Count);                                         // FINISH (manuel) + CP1, CP2 (otomatik) — hepsi aynı işlem
        Assert.All(stored, m => Assert.Equal(ManualEntryKind.Correction, m.Kind));
        Assert.Equal((int)ManualInputMode.GunDegree, stored.Single(m => m.PointId == rt.MainFinish!.Id).InputMode);
        Assert.Equal(2, stored.Count(m => m.InputMode == (int)ManualInputMode.Recalculated));
        Assert.Equal(F1, stored.Single(m => m.PointId == rt.MainFinish!.Id).ReplacedTime);
        Assert.Equal(raw, RawCount(rt));                                       // ham chip okumaları değişmedi

        var r1 = rt.Engine.GetResult(id1)!;
        Assert.Equal(newF - Gun, r1.GunTime);                                  // Gun Time
        Assert.Equal(newF - S1, r1.MatTime);                                   // Mat Time (gerçek start matından)
        Assert.Equal(1, r1.OverallRank);                                       // genel klasman güncellendi
        Assert.Equal(1, r1.CategoryRank);                                      // kategori sıralaması güncellendi
        Assert.Equal(2, rt.Engine.GetResult(id2)!.OverallRank);
        Assert.Equal(plan.Rows[1].Time!.Value - Gun, r1.CourseSplits![1]);     // ara derece sonuçta yeni değer
        Assert.True(r1.CourseManual![1] && r1.CourseManual![2] && r1.CourseManual![3]);   // gerçek geçiş / kanıt sayılmaz
        Assert.False(r1.CourseManual![0]);                                     // değişmeyen START gerçek kalır
        Assert.Equal(Gun, rt.Engine.GetOfficialStart(id1));                    // resmi Gun Start değişmedi
        // Ham geçişler (reader okumaları) motorda da duruyor: düzeltme ayrı kayıt.
        Assert.Contains(rt.Engine.GetCrossings(id1), c => c.PointId == rt.MainFinish!.Id && c.RealReads > 0 && c.First == F1);
        var after = rt.GetManualSheet("1", out _)!;
        Assert.Equal(PassSource.Corrected, after.Rows[1].Source);
        Assert.Equal("Otomatik yeniden hesaplanan", after.Rows[1].SourceText);
        Assert.Equal(DegreeSource.SavedRecalculated, rt.PlanManualDegree(after, null, null, null).Rows[1].Source);
        Assert.Equal(PassSource.Real, after.Rows[0].Source);

        // Program yeniden açılınca kayıtlar durur; tek Geri Al bütün dereceleri önceki durumuna döndürür.
        await s.ReopenAsync();
        rt = s.Rt;
        Assert.Equal(newF - Gun, rt.Engine.GetResult(id1)!.GunTime);
        var u = rt.UndoLast();
        Assert.True(u.Done, u.Message);
        var back = rt.GetManualSheet("1", out _)!;
        Assert.Equal([S1, C1, C2, F1], back.Rows.Select(r => r.Time!.Value));
        Assert.All(back.Rows, r => Assert.Equal(PassSource.Real, r.Source));
        Assert.Equal(F1 - Gun, rt.Engine.GetResult(id1)!.GunTime);
        Assert.Equal(1, rt.Engine.GetResult(id2)!.OverallRank);
        Assert.Equal(raw, RawCount(rt));
    }

    [Fact]
    public async Task Start_degistirme_kaydi_ve_tahmini_satirin_yeniden_hesaplanmasi_tek_islemde_geri_alinir()
    {
        await using var s = Create(chips: false);
        var rt = s.Rt;
        // Önce eksik sporcuya START / FINISH girilir (Revizyon 74 akışı): CP1 / CP2 tahmini.
        Assert.True(rt.SaveManualDegree(new ManualDegreeRequest("2", Gun.AddSeconds(10), Gun.AddMinutes(50), new Dictionary<int, DateTime>(), "Kamera", "Reader arızası", true)).Saved);
        var est = rt.Db.GetEstimates(activeOnly: true).Where(e => e.AthleteId == Bib(rt, "2").Id).ToList();
        Assert.Equal(2, est.Count);
        // Sonra START değiştirilir: kayıtlı manuel START düzeltilir (yetkili), tahminler oranla yeniden hesaplanır (eskiler "yenilendi").
        var newS = Gun.AddSeconds(40);
        var sheet = rt.GetManualSheet("2", out _)!;
        var plan = rt.PlanManualDegree(sheet, newS, null, null);
        Assert.Equal([DegreeSource.Manual, DegreeSource.Estimated, DegreeSource.Estimated, DegreeSource.SavedManual], plan.Rows.Select(r => r.Source));
        var res = rt.SaveManualDegree(new ManualDegreeRequest("2", newS, null, new Dictionary<int, DateTime>(), "Kamera", "Geç start", true, "Hakem"));
        Assert.True(res.Saved, res.Message);
        var r = rt.Engine.GetResult(Bib(rt, "2").Id)!;
        Assert.Equal(Gun.AddMinutes(50) - newS, r.MatTime);
        Assert.Equal(Gun.AddMinutes(50) - Gun, r.GunTime);
        var active = rt.Db.GetEstimates(activeOnly: true).Where(e => e.AthleteId == Bib(rt, "2").Id).ToList();
        Assert.Equal(2, active.Count);
        Assert.All(active, e => Assert.Equal(res.OperationId, e.OperationId));
        Assert.True(rt.UndoLast().Done);
        var restored = rt.Db.GetEstimates(activeOnly: true).Where(e => e.AthleteId == Bib(rt, "2").Id).Select(e => e.Id).OrderBy(x => x).ToList();
        Assert.Equal(est.Select(e => e.Id).OrderBy(x => x), restored);           // önceki tahminler geri geldi
        Assert.Equal(Gun.AddMinutes(50) - Gun.AddSeconds(10), rt.Engine.GetResult(Bib(rt, "2").Id)!.MatTime);
    }

    // ------------------------------------------------------------------ 7) düzeltme yazılamayan satırlar kilitli

    [Fact]
    public async Task Cok_turlu_mesafede_mevcut_olcum_kilitli_sabit_referanstir()
    {
        await using var s = Create();
        var rt = s.Rt;
        rt.SaveRace(rt.Engine.Races.Single() with { Laps = 2 });
        var sheet = rt.GetManualSheet("1", out _)!;
        Assert.All(sheet.Rows.Where(r => r.Source == PassSource.Real), r => Assert.NotNull(ManualDegreePlanner.LockReason(sheet, r)));
        var plan = rt.PlanManualDegree(sheet, null, null, new Dictionary<int, DateTime> { [1] = Gun.AddMinutes(16) });
        Assert.Contains(plan.Issues, i => i.Code == "locked" && i.Level == IssueLevel.Error);
        Assert.Empty(plan.Changes);
    }
}
