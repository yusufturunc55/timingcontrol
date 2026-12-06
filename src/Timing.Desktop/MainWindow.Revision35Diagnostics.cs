using System.IO;
using System.Text;
using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r35): Toplu Derece Hesaplama otomatik analizi. Yalnızca --demo SİMÜLASYON yarışında çalışır. En uzak ara noktanın sanal
    /// reader'ları kesilir; pencerede mesafe / nokta seçilince HİÇBİR DÜĞMEYE BASILMADAN analiz kendiliğinden yapılır (ödül kuralı tanımsız,
    /// neden boş, göğüs no aralığı boş), sayaçlar / sekmeler gerçek sporcu kayıtlarıyla dolar; kural tanımsızken uygulama engellenir ve uyarı
    /// görünür; neden yalnızca uygulamada istenir; eşleşmeyen göğüs no aralığında neden yazılır; nokta değişince analiz yenilenir; onay →
    /// uygulama → geri alma. Ham okumalar hiçbir adımda değişmez.
    /// </summary>
    public async Task<string> RunRevision35DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => Vm.Races.Any(c => c.IsRace) && Vm.Rows.Count > 0, 15000);
        var engine = rt.Engine;
        var cp = engine.Races.SelectMany(r => engine.GetCourseLayout(r.Id)).Where(p => p.Kind == PointKind.Checkpoint).DistinctBy(p => p.Id)
            .OrderByDescending(p => p.DistanceM).First();
        foreach (var r in rt.Readers.Where(r => r.Config.PointId == cp.Id).ToList()) await rt.DisconnectAsync(r.Config.Id);
        await WaitFor(() => rt.Assistant.MissingAt(cp, null).Count >= 8, 60000);
        await rt.DisconnectAllAsync();
        await rt.FlushAsync(TimeSpan.FromSeconds(10));
        rt.RecalculateNow();
        await Task.Delay(1000);
        Pump();
        var missing = rt.Assistant.MissingAt(cp, null);
        Ok(missing.Count > 0, $"Kesinti benzetimi: \"{cp.Name}\" noktasında okunmayan {missing.Count} sporcu.");
        if (missing.Count == 0) return report.ToString();
        var race = missing[0].R;
        foreach (var r in engine.Races) rt.RemoveAwardRules(r.Id);
        long raw = rt.Db.StreamTagReads((_, _, _) => { });
        int registered = engine.Athletes.Count(a => a.RaceId == race.Id && !a.IsUnregistered);

        // ---- 1) Kök neden: kural tanımsız, neden boş, aralık boş → analiz yine de kendiliğinden yapılır
        var bw = OpsWindows.ShowBatchEstimate(this)!;
        Pump();
        bw.SetFormForDiagnostics("");
        bw.SelectForDiagnostics(race.Id, cp.Id);
        var a0 = await bw.WaitAnalysisForDiagnostics();
        Pump();
        Ok(a0 is not null && a0.AnalysisError is null && a0.Request.PointId == cp.Id,
            "Seçim yapılınca düğmeye basılmadan analiz edildi: " + a0?.Summary);
        if (a0 is null || a0.AnalysisError is not null) return report.ToString();
        Ok(a0.Total == registered && a0.Total == a0.Passed + a0.AlreadyEstimated + a0.MissingTotal + a0.Pending
                && a0.MissingTotal == a0.Computable + a0.Protected + a0.Insufficient,
            $"Sayaçlar gerçek sporcu kayıtlarından ve tekil: mesafede {a0.Total} (kayıtlı {registered}), geçişi mevcut {a0.Passed}, eksik {a0.MissingTotal}, " +
            $"henüz değerlendirilemeyen {a0.Pending}.");
        Ok(a0.MissingTotal > 0 && bw.ComputableRowsForDiagnostics == a0.Computable && bw.InsufficientRowsForDiagnostics == a0.Insufficient,
            $"Sekmeler dolu: hesaplanacak {bw.ComputableRowsForDiagnostics}, hesaplanamayan {bw.InsufficientRowsForDiagnostics} (Revizyon 34'te bu durumda tümü 0'dı).");
        var item = bw.ComputableItemsForDiagnostics.FirstOrDefault();
        Ok(item is not null && item.PrevPoint.Length > 0 && item.PrevTime.Length > 0 && item.Estimate.Length > 0 && item.Gun.Length > 0
                && item.NextPoint.Length > 0 && item.NextTime.Length > 0,
            item is null ? "Hesaplanacak satır yok." : $"Satır sütunları: önceki {item.PrevPoint} {item.PrevTime} → tahmini {item.Estimate} (Gun {item.Gun}, Mat {item.Mat}) → sonraki {item.NextPoint} {item.NextTime}.");
        Ok(bw.RulesBannerVisibleForDiagnostics && !bw.ApplyEnabledForDiagnostics && bw.BlockerForDiagnostics.Contains("ödül kuralları", StringComparison.Ordinal),
            "Ödül kuralı tanımsız: uyarı şeridi görünür, Onayla ve Uygula kapalı: " + bw.BlockerForDiagnostics);
        Ok(bw.CounterCountForDiagnostics >= 7, $"Özet sayaçları: {bw.CounterCountForDiagnostics} kutu.");
        Ok(rt.Db.GetEstimates(activeOnly: false).Count == 0 && rt.Db.StreamTagReads((_, _, _) => { }) == raw, "Analiz hiçbir şey yazmadı.");
        Pump();
        await Task.Delay(300);
        SaveWindowImage(bw, Path.Combine(outDir, "r35-kural-tanimsiz.png"));

        // ---- 2) Kural tanımlı, neden boş → yalnızca neden istenir
        rt.SaveAwardRules(new AwardRules(race.Id, 3, 3, 3, 1, 0, 0));
        bw.ReanalyzeForDiagnostics();
        var a1 = await bw.WaitAnalysisForDiagnostics();
        Pump();
        Ok(a1 is { ApplyBlocker: null, ReasonMissing: true } && !bw.RulesBannerVisibleForDiagnostics && !bw.ApplyEnabledForDiagnostics
                && bw.BlockerForDiagnostics.Contains("neden", StringComparison.OrdinalIgnoreCase),
            "Kural tanımlı, neden boş: analiz var, uygulama yalnızca neden için bekliyor: " + bw.BlockerForDiagnostics);
        Ok(a1 is not null && bw.ProtectedRowsForDiagnostics == a1.Protected && a1.Rows.Where(r => r.State == BatchRowState.AwardProtected).All(r => r.Estimate is null),
            $"Ödül adayları ayrı sekmede: {a1?.Protected} sporcu, tahmin üretilmedi.");
        bw.SetFormForDiagnostics("Tanılama: reader kesintisi");
        Pump();
        Ok(bw.ApplyEnabledForDiagnostics == (a1?.Computable > 0), "Neden yazılınca Onayla ve Uygula açıldı (yeniden analiz gerekmeden).");

        // ---- 3) Göğüs no aralığı: eşleşmeyen aralık nedeni söyler; boş aralık = tümü
        string far = (engine.Athletes.Select(a => long.TryParse(a.Bib, out long b) ? b : 0).DefaultIfEmpty(0).Max() + 1000).ToString();
        bw.SetFormForDiagnostics("Tanılama: reader kesintisi", far, far);
        var a2 = await bw.WaitAnalysisForDiagnostics();
        Pump();
        Ok(a2 is { Total: 0 } && bw.ComputableEmptyForDiagnostics.Contains("Göğüs numarası aralığında", StringComparison.Ordinal) && !bw.ApplyEnabledForDiagnostics,
            "Eşleşmeyen göğüs no aralığı: " + bw.ComputableEmptyForDiagnostics);
        SaveWindowImage(bw, Path.Combine(outDir, "r35-aralik-bos.png"));
        bw.SetFormForDiagnostics("Tanılama: reader kesintisi");
        var a3 = await bw.WaitAnalysisForDiagnostics();
        Ok(a3 is not null && a3.Total == registered, $"Aralık boşaltılınca yeniden tüm sporcular: {a3?.Total}.");

        // ---- 4) Nokta değişince analiz yenilenir
        var other = engine.GetCourseSlots(race.Id).Where(s => s.Role == PointKind.Checkpoint && s.Point.Id != cp.Id).Select(s => s.Point).FirstOrDefault();
        if (other is not null)
        {
            bw.SelectPointForDiagnostics(other.Id);
            var a4 = await bw.WaitAnalysisForDiagnostics();
            Pump();
            Ok(a4 is not null && a4.Request.PointId == other.Id && a4.AnalysisError is null && (a4.Computable > 0 || a4.EmptyReason is not null),
                $"Nokta \"{other.Name}\" seçilince analiz yenilendi: {a4?.Summary} {(a4?.EmptyReason is { } e ? "Boş: " + e : "")}");
            SaveWindowImage(bw, Path.Combine(outDir, "r35-diger-nokta.png"));
            bw.SelectPointForDiagnostics(cp.Id);
        }
        var a5 = await bw.WaitAnalysisForDiagnostics();
        Pump();
        SaveWindowImage(bw, Path.Combine(outDir, "r35-uygulanmaya-hazir.png"));

        // ---- 5) Onayla ve Uygula → geri alma
        if (a5 is { CanApply: true })
        {
            var applied = bw.Apply(a5)!;
            var est = rt.Db.GetEstimates(activeOnly: true);
            var protectedIds = a5.Rows.Where(r => r.State == BatchRowState.AwardProtected).Select(r => r.Athlete.Id).ToHashSet();
            Ok(applied.Applied && est.Count == applied.Added && est.All(e => !protectedIds.Contains(e.AthleteId)),
                $"Uygulandı: {applied.Added} tahmin; ödül adaylarına yazılmadı. {applied.Message}");
            Ok(rt.Db.StreamTagReads((_, _, _) => { }) == raw, "Ham okumalar değişmedi (tahmin gerçek okuma olarak saklanmadı).");
            var a6 = await bw.WaitAnalysisForDiagnostics();
            Ok(a6 is not null && a6.AlreadyEstimated == applied.Added && a6.Computable == 0,
                $"Uygulamadan sonra yeniden analiz: tahmini mevcut {a6?.AlreadyEstimated}, hesaplanacak {a6?.Computable} (üzerine yazılmaz).");
            var undo = rt.UndoPassOperation(applied.OperationId);
            Ok(rt.Db.GetEstimates(activeOnly: true).Count == 0 && undo.Estimates == applied.Added, "Geri alındı: " + undo.Message);
        }
        else
        {
            Ok(false, "Uygulanabilir analiz yok; uygulama adımı denetlenemedi: " + a5?.Summary + " " + a5?.Blocker);
        }
        Ok(rt.Db.StreamTagReads((_, _, _) => { }) == raw, $"Tüm adımlardan sonra ham okumalar değişmedi ({raw:N0}).");
        bw.Close();
        return report.ToString();
    }
}
