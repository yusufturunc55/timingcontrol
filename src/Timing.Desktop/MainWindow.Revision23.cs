using System.IO;
using System.Text;
using Timing.App;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 23: eski yarış aktarımının ve daha önce dönüştürülmüş eski yarışın yeniden işlenmesinin KISA özeti (YBT görünümünde; uzun Windows
/// mesaj kutusu yerine). Ayrıntılı metin "Detaylar" bölümünde.
/// </summary>
public partial class MainWindow
{
    /// <summary>Eski yarış aktarım raporunun sayaçları (son durum: taramanın sonundaki yeniden değerlendirme dahil).</summary>
    internal static ImportCounts LegacyCounts(LegacyImportReport r)
    {
        var s = r.Scan;
        return new ImportCounts(r.Athletes, r.Chips, s?.Lines ?? r.Passes?.Reads ?? 0, s?.FinalProcessed ?? r.Passes?.Added ?? 0,
            s?.FinalDuplicates ?? r.Passes?.Duplicates ?? 0, s?.FinalUnassigned ?? r.Passes?.Unassigned ?? 0, s?.Unknown ?? r.Passes?.Unknown ?? 0, s?.Skipped ?? 0);
    }

    internal void ShowLegacyImportSummary(LegacyImportReport r)
    {
        var highlights = new List<string>();
        if (r.Missing.Count > 0) highlights.Add("Eksik dosya: " + string.Join(", ", r.Missing));
        if (r.Scan is { Unsupported.Count: > 0 } su) highlights.Add("IPICO verisi olmayan dosya (okunmadı): " + string.Join(", ", su.Unsupported.Select(Path.GetFileName)));
        if (r.Scan is { Manual: > 0 } sm) highlights.Add($"ManualTags biçiminde {sm.Manual:N0} elle girilmiş kayıt: noktası doğrulanmadığı için atanamayan olarak saklandı.");
        if (r.Other.Count > 0) highlights.Add($"Tanınmayan {r.Other.Count} dosya / klasör (dokunulmadı) — Detaylar.");
        ImportSummaryDialog.Show(this, "Eski yarış açıldı", $"{Path.GetFileName(r.Folder)} — mesafe {r.Races}, nokta {r.Points}. Hiçbir dosya silinmedi veya değiştirilmedi.",
            LegacyCounts(r), LegacySummary(r) + LegacyFileTable(r.Scan), highlights);
    }

    internal void ShowLegacyUpgradeSummary(LegacyUpgradeReport u)
    {
        var sb = new StringBuilder();
        foreach (string n in u.Notes) sb.AppendLine("• " + n);
        if (u.Rescan is { } s) sb.Append(LegacyFileTable(s));
        var highlights = new List<string>
        {
            $"Dosyalardaki toplam satır: {u.FileLines:N0}; noktasına kayıtlı ham okuma: {u.RawBefore:N0} → {u.RawAfter:N0}.",
            $"Atanamayan okuma: {u.UnassignedBefore:N0} → {u.UnassignedAfter:N0} (noktasına atanan {u.Resolved:N0}, ham kopya / mükerrer {u.Copies:N0}).",
            $"Önce yedek alındı: {u.BackupPath}",
            "Sporcular, chip'ler, elle düzeltmeler ve mevcut geçişler korundu; ham kayıtlar silinmedi.",
        };
        ImportSummaryDialog.Show(this, "Eski yarış yeni kurallarla yeniden işlendi", $"{Rt?.Name} — Revizyon 23 kuralları bir kez uygulandı.",
            null, sb.ToString(), highlights, u.Athletes, u.Chips);
    }

    /// <summary>Dosya başına satır dökümü: satır = eklenen + mükerrer + atanamayan + okunmayan.</summary>
    private static string LegacyFileTable(ReaderDataScanResult? s)
    {
        if (s is null || s.Files.Count == 0) return "";
        var sb = new StringBuilder().AppendLine().AppendLine("Dosya / nokta dökümü (okuma, eklenen, mükerrer, bilinmeyen chip):");
        foreach (var f in s.Files)
        {
            sb.AppendLine($"  {f.FileName} → {f.PointName}: {f.Reads:N0} okuma, {f.Added:N0} eklendi, {f.Duplicates:N0} mükerrer, {f.Unknown:N0} bilinmeyen" +
                          (f.Problem is { Length: > 0 } n ? $" — {n}" : ""));
        }
        sb.AppendLine($"Toplam satır {s.Lines:N0} = {s.Added:N0} eklenen + {s.Duplicates:N0} mükerrer + {s.Unassigned:N0} atanamayan + {s.Skipped:N0} okunmayan " +
                      (s.Consistent ? "✓" : "— TUTMADI"));
        if (s.ResolvedRouted + s.ResolvedCopies > 0)
        {
            sb.AppendLine($"Tarama sonunda yeniden değerlendirme: {s.ResolvedRouted:N0} atanamayan okuma noktasına atandı ({s.ResolvedAdded:N0} yeni), {s.ResolvedCopies:N0} ham kopya çıktı.");
        }
        return sb.ToString();
    }
}
