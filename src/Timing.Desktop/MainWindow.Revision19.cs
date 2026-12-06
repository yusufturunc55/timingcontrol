using System.IO;
using System.Text;
using Microsoft.Win32;
using Timing.App;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 19-C: Veri → Çevrimdışı Klasör İçe Aktar. Seçilen klasördeki (varsayılan C:\YBT\Offline) tüm FSLS TXT dosyaları okunur;
/// nokta adı dosyadaki satırdan alınır ve parkurlardaki noktalarla eşleştirilir. Parkurda olmayan nokta oluşturulmaz, raporlanır.
/// </summary>
public partial class MainWindow
{
    private async Task ShowFslsFolderImportAsync()
    {
        var rt = Rt!;
        string initial = rt.RaceFolderPath ?? (Directory.Exists(Vm.Paths.OfflineDir) ? Vm.Paths.OfflineDir : Vm.Paths.Root);
        var pick = new OpenFolderDialog
        {
            Title = En ? "Offline reader folder (FSLS)" : "Çevrimdışı reader klasörü (FSLS)",
            InitialDirectory = initial,
        };
        if (pick.ShowDialog(this) != true) return;
        string folder = pick.FolderName;
        var result = await OperationProgressWindow.RunAsync(this, En ? "Import FSLS Folder" : "Çevrimdışı Klasör İçe Aktar", folder,
            (p, _) => rt.ImportFslsFolder(folder, p));
        Vm.SetStatus(FslsSummary(result, oneLine: true));
        FormDialog.Info(this, En ? "Offline folder imported" : "Çevrimdışı klasör içe aktarıldı", FslsSummary(result, oneLine: false));
    }

    internal static string FslsSummary(FslsFolderImportResult r, bool oneLine)
    {
        string head = $"{r.Files.Select(f => f.FileName).Distinct().Count()} FSLS dosyası: {r.Reads:N0} okuma, {r.Added:N0} yeni eklendi, {r.Duplicates:N0} mükerrer atlandı"
                      + (r.Unknown > 0 ? $", {r.Unknown:N0} bilinmeyen chip" : "") + ".";
        if (oneLine) return head + (r.UnmatchedPoints.Count > 0 ? $" {r.UnmatchedPoints.Count} nokta eşleşmedi." : "");
        var sb = new StringBuilder(head).AppendLine().AppendLine();
        foreach (var f in r.Files)
        {
            sb.Append("• ").Append(f.FileName).Append(" [").Append(f.PointName).Append("]: ");
            if (f.Targets.Count > 0) sb.Append($"{f.Added:N0} eklendi, {f.Duplicates:N0} mükerrer → {string.Join(", ", f.Targets)}");
            else sb.Append("aktarılmadı");
            if (f.Problem is not null) sb.Append(" — ").Append(f.Problem);
            sb.AppendLine();
        }
        if (r.UnmatchedPoints.Count > 0)
        {
            sb.AppendLine().AppendLine("Eşleşmeyen noktalar (oluşturulmadı):");
            foreach (string u in r.UnmatchedPoints) sb.Append("• ").AppendLine(u);
        }
        if (r.Unsupported.Count > 0) sb.AppendLine().Append("FSLS olmayan dosyalar (okunmadı): ").AppendLine(string.Join(", ", r.Unsupported));
        foreach (string w in r.Warnings) sb.Append("• ").AppendLine(w);
        return sb.AppendLine().Append("Dosyalar değiştirilmedi; ham satırlar ve özgün reader zamanları saklandı, sonuçlar yeniden hesaplandı.").ToString();
    }
}
