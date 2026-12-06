using System.Text;
using Timing.App.Processing;
using Timing.Racing;

namespace Timing.App.Assistant;

/// <summary>
/// Revizyon 29: veri işleme motoru ve bütünlük denetimi komutları. Yanıtlar yalnızca gerçek verilerden (sayaçlar, bulgular, dosya kayıtları)
/// üretilir; ölçülemeyen bir neden teşhis olarak sunulmaz. Tek değiştiren komut "güvenli düzeltme"dir: önizleme gösterilir, onayla
/// (önce yedek alınarak) yeniden işleme yapılır; ham okumalar, elle düzeltmeler ve mevcut chip bağlantıları değişmez, geçiş uydurulmaz.
/// </summary>
public sealed partial class YbtAssistant
{
    private static string Line(IntegrityFinding f) =>
        $"[{IntegrityReport.LevelText(f.Level)}] Aşama {f.Stage} ({f.StageName}): {f.Title} — {f.Detail}" + (f.Source.Length > 0 ? $" Kaynak: {f.Source}." : "");

    /// <summary>"Bu yarışın dereceleri neden gelmedi?"</summary>
    private string WhyNoResults()
    {
        var r = RaceIntegrity.Run(rt);
        var c = r.Counters;
        var sb = new StringBuilder();
        if (c.GunTimes > 0)
        {
            sb.AppendLine($"Dereceler hesaplanmış: {c.GunTimes:N0} sporcunun Gun Time'ı, {c.MatTimes:N0} sporcunun Mat Time'ı var ({c.Athletes:N0} sporcu, {c.Finishers:N0} finish).");
        }
        else
        {
            sb.AppendLine($"Hiç derece yok: {c.Athletes:N0} sporcu, chip bağlı {c.AthletesWithChip:N0}, {c.TagReads:N0} chip okuması, işlenen {c.ProcessedReads:N0}, " +
                          $"atanamayan {c.Unassigned:N0}, bilinmeyen chip {c.UnknownChips:N0}.");
        }
        var causes = r.Findings.Where(f => f.Level == IntegrityLevel.Problem && f.Stage is 2 or 4 or 6 or 7 or 9 or 11 or 14).ToList();
        if (causes.Count > 0)
        {
            sb.AppendLine("Verilerde ölçülen engeller:");
            foreach (var f in causes)
            {
                sb.AppendLine("• " + Line(f));
                foreach (string e in f.Examples.Take(4)) sb.AppendLine("    · " + e);
            }
        }
        else if (c.GunTimes == 0)
        {
            sb.AppendLine("Denetim, dereceyi engelleyen ölçülebilir bir hata bulamadı (ör. henüz Finish okuması yok). Neden tahmin edilmez.");
        }
        var missing = r.Findings.FirstOrDefault(f => f.Title.StartsWith("Finish noktasında okunup", StringComparison.Ordinal));
        if (missing is not null)
        {
            sb.AppendLine("• " + Line(missing));
            foreach (string e in missing.Examples.Take(4)) sb.AppendLine("    · " + e);
        }
        if (rt.LastProcessing is { Pending: false } p) sb.AppendLine().AppendLine("Bu açılışta otomatik düzeltme yapıldı:").AppendLine(p.ToText());
        if (r.HasSafeFix) sb.AppendLine("Güvenli düzeltme var: \"Güvenli şekilde düzeltilebilen hataları düzelt\" yazın (önce önizleme gösterilir).");
        return sb.ToString().TrimEnd();
    }

    /// <summary>"Bütün yarış verilerini kontrol et." / "Yarıştaki bütün veri hatalarını göster."</summary>
    private string IntegrityText(bool details)
    {
        var r = RaceIntegrity.Run(rt);
        var sb = new StringBuilder();
        sb.AppendLine($"Yarış veri denetimi — {r.RaceName}: {r.Problems} çözülemeyen hata, {r.Warnings} uyarı. Hiçbir veri değiştirilmedi.");
        foreach (var (label, value) in r.CounterRows()) sb.AppendLine($"• {label}: {value}");
        var list = r.Findings.Where(f => details ? f.Level != IntegrityLevel.Ok : f.Level is IntegrityLevel.Problem or IntegrityLevel.Warning or IntegrityLevel.Fixed)
            .OrderByDescending(f => f.Level == IntegrityLevel.Problem).ThenBy(f => f.Stage).ToList();
        if (list.Count == 0) sb.AppendLine("Sorun bulunmadı.");
        foreach (var f in list)
        {
            sb.AppendLine(Line(f));
            if (details) foreach (string e in f.Examples.Take(6)) sb.AppendLine("    · " + e);
        }
        if (r.HasSafeFix) sb.AppendLine("Güvenli düzeltme var: \"Güvenli şekilde düzeltilebilen hataları düzelt\".");
        return sb.ToString().TrimEnd();
    }

    /// <summary>"İşlenmeyen reader kayıtlarını bul."</summary>
    private string UnprocessedReads()
    {
        var sb = new StringBuilder();
        var pending = rt.UnprocessedReaderFiles();
        var latest = rt.LatestReaderFiles();
        var unread = latest.Where(x => x.Lines > 0 && x.Added + x.Duplicates + x.Unassigned == 0).ToList();
        var skipped = latest.Where(x => EventRuntime.SkippedLines(x) > 0 && x.Added + x.Duplicates + x.Unassigned > 0).ToList();
        var (routable, reasons) = rt.UnassignedSummary();
        sb.AppendLine($"İşlenmemiş (yeni / değişmiş) ReaderData dosyası: {pending.Count:N0}" + (pending.Count > 0 ? " — " + string.Join(", ", pending.Take(8)) : ""));
        sb.AppendLine($"Hiçbir satırı işlenemeyen dosya: {unread.Count:N0}" + (unread.Count > 0 ? " — " + string.Join(", ", unread.Take(8).Select(x => $"{x.RelPath} ({x.Lines:N0} satır)")) : ""));
        sb.AppendLine($"IPICO paketi olmayan satırı bulunan dosya: {skipped.Count:N0}" +
                      (skipped.Count > 0 ? " — " + string.Join(", ", skipped.Take(6).Select(x => $"{x.RelPath} ({EventRuntime.SkippedLines(x):N0})")) : ""));
        sb.AppendLine($"Noktaya atanamayan okuma: {rt.Db.CountUnassigned():N0} (güncel kurallarla atanabilecek {routable:N0}).");
        foreach (var (reason, count, example) in reasons.Take(8)) sb.AppendLine($"    · {count:N0} × {reason} (ör. {example})");
        if (pending.Count > 0 || routable > 0) sb.AppendLine("Bunları işlemek için: \"ReaderData dosyalarını tekrar değerlendir\" (önizleme, onayla uygulanır).");
        return sb.ToString().TrimEnd();
    }

    /// <summary>"Chip eşleştirmelerini kontrol et."</summary>
    private string ChipCheck()
    {
        var r = RaceIntegrity.Run(rt);
        var c = r.Counters;
        var sb = new StringBuilder();
        sb.AppendLine($"Sporcu {c.Athletes:N0}, chip bağlı {c.AthletesWithChip:N0}, chipsiz {c.Athletes - c.AthletesWithChip:N0}; bilinmeyen chip {c.UnknownChips:N0} ({c.UnknownChipReads:N0} okuma).");
        foreach (var f in r.Findings.Where(f => f.Stage is 2 or 4))
        {
            sb.AppendLine(Line(f));
            foreach (string e in f.Examples.Take(8)) sb.AppendLine("    · " + e);
        }
        var unknown = rt.Engine.GetUnknownTags().OrderByDescending(u => u.Count).Take(5).ToList();
        if (unknown.Count > 0) sb.AppendLine("En çok okunan bilinmeyen chipler: " + string.Join(", ", unknown.Select(u => $"{u.TagId} ({u.Count:N0})")));
        sb.AppendLine("Chipler tahminle bağlanmaz; çakışmalı satırlar düzeltilmiş Tag List ile ya da elle bağlanır.");
        return sb.ToString().TrimEnd();
    }

    /// <summary>"Eski program sonuçlarıyla YBT sonuçlarını karşılaştır."</summary>
    private string CompareLegacy()
    {
        var cmp = rt.CompareWithLegacyFile();
        if (cmp is null) return "Bu yarışın özgün eski sonuç listesi (QuickExport.csv) bulunamadı; karşılaştırma yapılamadı. Sonuçlar ham verilerden hesaplanmaya devam eder.";
        var sb = new StringBuilder();
        sb.AppendLine(cmp.ToText());
        foreach (string e in cmp.Examples.Concat(cmp.MoreExamples).Take(15)) sb.AppendLine("    · " + e);
        sb.AppendLine("Eski sonuçlar doğru kabul edilmez; farklar gizlenmez ve sonuçlar eşitlenmez. Farklı satırları sporcu satırındaki ham okumalardan inceleyin.");
        return sb.ToString().TrimEnd();
    }

    /// <summary>"Eksik dereceleri yeniden hesapla." / "ReaderData dosyalarını tekrar değerlendir." / "Güvenli şekilde düzeltilebilen hataları düzelt."</summary>
    private AssistantReply PreviewRepair(ParsedCommand cmd)
    {
        if (rt.ReadOnly) return new AssistantReply("Yarış salt okunur açık; düzeltme yapılamaz.");
        var plan = rt.PlanRepairs();
        if (plan.Count == 0)
        {
            return new AssistantReply("Güvenli şekilde düzeltilebilecek hata bulunamadı (bağlanabilecek chip, işlenmemiş dosya, güncel kurallarla atanabilecek okuma yok). " +
                                      "Hiçbir şey değiştirilmedi.");
        }
        var sb = new StringBuilder();
        foreach (string s in plan) sb.AppendLine("• " + s);
        sb.AppendLine();
        sb.AppendLine("Önce veritabanı yedeği alınır (Backup klasörü). Ham okumalar, elle düzeltmeler ve mevcut chip bağlantıları silinmez / değişmez; geçiş uydurulmaz.");
        sb.AppendLine("Bu işlem asistanın \"geri al\" komutuyla geri alınmaz; gerekirse yedekten dönülür.");
        if (rt.ResultsFinal) sb.AppendLine("Sonuçlar KESİNLEŞTİRİLMİŞ: onaylarsanız yeni kurallar kesinleşmiş sonuçlara uygulanır.");
        var preview = new AssistantPreview(Guid.NewGuid(), AssistantIntent.SafeRepair, cmd.Text, "Güvenli düzeltme ve yeniden işleme", sb.ToString().TrimEnd(), plan.Count, 0, true, cmd);
        lock (_gate) _pending = preview;
        return new AssistantReply("Önizleme hazır; hiçbir şey değiştirilmedi. Uygulamak için \"Onayla ve Uygula\".", preview);
    }

    private AssistantReply ConfirmRepair(AssistantPreview p)
    {
        var report = rt.ReprocessIfNeeded(force: true, approveFinal: true);
        rt.LogInfo($"Asistan: güvenli düzeltme uygulandı (komut \"{p.Command}\"). Onaylayan: {UserName}.");
        if (report is null) return Say("Uygulanacak düzeltme kalmadı; hiçbir şey değiştirilmedi.");
        var after = RaceIntegrity.Run(rt);
        return Say(report.ToText() + $"\n\nDenetim: {after.Problems} çözülemeyen hata, {after.Warnings} uyarı.", changed: true);
    }
}
