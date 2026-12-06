using System.Diagnostics;
using Timing.App;
using Timing.App.Manual;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 35: Toplu Derece Hesaplama analizinin GERÇEK yarış veritabanının KOPYASI üzerinde denetlenmesi. Gerçek veri depoda değildir:
/// <c>YBT_R35_REAL</c> ortam değişkeni bir ya da daha çok YBT yarış klasörünü (";" ile) gösterir; <c>derle.ps1</c> C:\YBT altındaki YBT.db içeren
/// klasörleri kendiliğinden yazar. Değişken yoksa test HİÇBİR ŞEY DENETLEMEDEN geçer ve bunu çıktıya yazar. Özgün klasöre yazılmaz.
/// Yarışa özel ad / mesafe / nokta sabit kodlanmaz: her mesafenin her ara noktası denetlenir.
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon35GercekYarisTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Folders()
    {
        string? env = Environment.GetEnvironmentVariable("YBT_R35_REAL");
        var list = (env ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(f => File.Exists(Path.Combine(f, RaceFolder.DbFileName))).ToList();
        if (list.Count == 0) yield return [""];
        foreach (string f in list) yield return [f];
    }

    [Theory]
    [MemberData(nameof(Folders))]
    public async Task Gercek_yaris_kopyasinda_her_ara_nokta_analiz_edilir(string real)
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
        long raw = rt.Db.RawCount;
        int estimatesBefore = rt.Db.GetEstimates(activeOnly: false).Count;
        output.WriteLine($"=== {Path.GetFileName(real)}: {rt.Engine.Athletes.Count} sporcu, {raw} ham kayıt ===");
        int analysed = 0;
        foreach (var race in rt.Engine.Races)
        {
            var layout = rt.Engine.GetCourseSlots(race.Id);
            foreach (var slot in layout.Where(s => s.Role == PointKind.Checkpoint))
            {
                var sw = Stopwatch.StartNew();
                var a = rt.Batch.Analyze(new BatchRequest(race.Id, slot.Point.Id, "", "", null, null, ""));
                sw.Stop();
                output.WriteLine($"{race.Name} / {slot.Point.Name}: {a.Summary} [{sw.ElapsedMilliseconds} ms] " +
                                 (a.ApplyBlocker is { } b ? "Uygulama engeli: " + b : "") + (a.EmptyReason is { } e ? " Boş: " + e : ""));
                foreach (var g in a.Rows.Where(r => r.State == BatchRowState.Insufficient).GroupBy(r => r.Note).OrderByDescending(g => g.Count()).Take(3))
                {
                    output.WriteLine($"    hesaplanamayan {g.Count()}: {g.Key}");
                }
                Assert.Null(a.AnalysisError);
                // Sayaçlar tekil ve tutarlı: her sporcu tek grupta.
                Assert.Equal(a.Total, a.Passed + a.AlreadyEstimated + a.MissingTotal + a.Pending);
                Assert.Equal(a.MissingTotal, a.Computable + a.Protected + a.Insufficient);
                Assert.Equal(a.Rows.Count, a.Rows.Select(r => r.Athlete.Id).Distinct().Count());
                // Toplam = mesafedeki (kayıtlı) sporcu sayısı; analiz gerçek kayıtları kullanır.
                Assert.Equal(rt.Engine.Athletes.Count(x => x.RaceId == race.Id && !x.IsUnregistered), a.Total);
                // Hesaplanan her tahmin önceki ile sonraki gerçek geçişin arasında.
                foreach (var r in a.Rows.Where(r => r.State == BatchRowState.Computable))
                {
                    Assert.True(r.Prev!.Value.Real < r.Estimate && r.Estimate < r.Next!.Value.Real, $"{r.Athlete.Bib}: tahmin aralık dışında");
                }
                // Ödül kuralı tanımsızsa uygulama engellenir ama analiz yapılır.
                if (rt.GetAwardRules(race.Id) is null) Assert.NotNull(a.ApplyBlocker);
                if (a.MissingTotal == 0) Assert.NotNull(a.EmptyReason);
                analysed++;
            }
        }
        output.WriteLine($"{analysed} mesafe / ara nokta analiz edildi.");
        // Analiz hiçbir şey yazmaz.
        Assert.Equal(raw, rt.Db.RawCount);
        Assert.Equal(estimatesBefore, rt.Db.GetEstimates(activeOnly: false).Count);

        // İkinci aşama (YALNIZCA geçici kopyada): her mesafede hesaplanabilir eksiği olan ilk ara noktada kural tanımsız / neden boş /
        // aralık boş / eşleşmeyen aralık / onay → uygulama → geri alma. Resmi sonuçlar ve ham okumalar değişmemeli.
        if (rt.ResultsFinal || rt.ReadOnly)
        {
            output.WriteLine("Kopya kesinleşmiş ya da salt okunur: uygulama aşaması DENETLENMEDİ.");
            return;
        }
        int appliedPoints = 0;
        foreach (var race in rt.Engine.Races)
        foreach (var pick in rt.Engine.GetCourseSlots(race.Id).Where(s => s.Role == PointKind.Checkpoint)
                     .Select(s => rt.Batch.Analyze(new BatchRequest(race.Id, s.Point.Id, "", "", null, null, ""))).Where(a => a.Computable > 0).ToList())
        {
            var original = rt.GetAwardRules(race.Id);
            var req = pick.Request;
            string tag = $"{race.Name} / {pick.PointName}";

            // a) ödül kuralı tanımsız: analiz dolu, uygulama açık mesajla engellenir
            rt.RemoveAwardRules(race.Id);
            var noRules = rt.Batch.Analyze(req with { Reason = "Test" });
            Assert.True(noRules.Computable > 0, tag);
            Assert.Contains("ödül kuralları tanımlanmamış", noRules.ApplyBlocker);
            var refused = rt.Batch.Apply(req with { Reason = "Test" });
            Assert.False(refused.Applied);
            Assert.Contains("ödül kuralları tanımlanmamış", refused.Message);

            // b) kural tanımlı, neden boş: analiz var, uygulama yalnızca nedeni ister
            rt.SaveAwardRules(new AwardRules(race.Id, 3, 3, 3, 1, 0, 0));
            var noReason = rt.Batch.Analyze(req);
            Assert.Null(noReason.ApplyBlocker);
            Assert.True(noReason.ReasonMissing);
            Assert.False(noReason.CanApply);
            Assert.Equal("Hesaplama nedeni zorunludur.", rt.Batch.Apply(req).Message);

            // c) eşleşmeyen göğüs no aralığı: neden yazılır
            var none = rt.Batch.Analyze(req with { BibFrom = "99999999", BibTo = "99999999" });
            Assert.Equal(0, none.Total);
            Assert.Equal("Göğüs numarası aralığında bu mesafeye ait sporcu bulunamadı.", none.EmptyReason);

            // d) onay → uygulama → geri alma
            var official = rt.Engine.Athletes.Where(x => x.RaceId == race.Id).ToDictionary(x => x.Id, x => rt.Engine.GetResult(x.Id)?.GunTime);
            var shown = rt.Batch.Analyze(req with { Reason = "Revizyon 35 kopya testi" });
            if (shown.Computable == 0)
            {
                // Küçük mesafede eksiği olanların tümü ödül adayı olabilir: uygulama hiçbir şey yazmadan reddedilir.
                Assert.True(shown.Protected > 0, tag);
                Assert.Equal("Uygulanacak tahmin yok.", rt.Batch.Apply(req with { Reason = "Revizyon 35 kopya testi" }, shown).Message);
                Assert.NotNull(shown.EmptyReason);
                output.WriteLine($"{tag}: kural tanımlanınca eksiği olan {shown.Protected} sporcunun tümü ödül adayı → uygulanacak tahmin yok (doğru), neden: {shown.EmptyReason}");
                if (original is not null) rt.SaveAwardRules(original);
                else rt.RemoveAwardRules(race.Id);
                continue;
            }
            var applied = rt.Batch.Apply(req with { Reason = "Revizyon 35 kopya testi" }, shown);
            Assert.True(applied.Applied, tag + ": " + applied.Message);
            var protectedIds = shown.Rows.Where(r => r.State == BatchRowState.AwardProtected).Select(r => r.Athlete.Id).ToHashSet();
            var added = rt.Db.GetEstimates(activeOnly: true).Where(e => e.OperationId == applied.OperationId).ToList();
            Assert.Equal(applied.Added, added.Count);
            Assert.DoesNotContain(added, e => protectedIds.Contains(e.AthleteId));
            Assert.Equal(raw, rt.Db.RawCount);
            Assert.All(official, kv => Assert.Equal(kv.Value, rt.Engine.GetResult(kv.Key)?.GunTime));
            var again = rt.Batch.Analyze(req);
            Assert.Equal(0, again.Computable);
            Assert.True(again.AlreadyEstimated >= applied.Added);
            Assert.Equal(applied.Added, rt.UndoPassOperation(applied.OperationId).Estimates);
            output.WriteLine($"{tag}: kural tanımsız → engellendi; neden boş → engellendi; eşleşmeyen aralık → neden yazıldı; " +
                             $"uygulandı {applied.Added} tahmin ({shown.Protected} ödül adayı hariç), geri alındı.");
            if (original is not null) rt.SaveAwardRules(original);
            else rt.RemoveAwardRules(race.Id);
            appliedPoints++;
        }
        output.WriteLine($"{appliedPoints} mesafe / ara noktada uygulama aşaması denetlendi (geçici kopyada).");
        Assert.Equal(raw, rt.Db.RawCount);
    }
}
