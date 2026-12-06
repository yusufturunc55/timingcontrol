using System.Diagnostics;
using System.IO;
using System.Text;
using Timing.App;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r38): program sürüm numarası (Revizyon 38). Ana ekrandaki gri etiket, Hakkında metni, hata kaydı ve YBT Kontrol raporu
    /// çalışan EXE'nin Windows dosya özellikleriyle karşılaştırılır. Yalnızca okur; yarış verisine dokunmaz (hata kaydı tanılama satırıdır).
    /// </summary>
    public async Task<string> RunRevision38DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => IsVisible, 10000);
        Pump();
        var p = MainViewModel.Program;
        string exe = Environment.ProcessPath ?? "";
        var info = File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe) : null;
        // Uygulama YBT.exe (yerel başlatıcı) + YBT.dll olarak da derlenebilir; yönetilen derlemenin bilgisi de karşılaştırılır.
        // Tek dosyalı EXE'de derleme ayrı bir dosya değildir (Assembly.Location boş döner, IL3000); yol uygulama klasöründen kurulur.
        string dll = Path.Combine(AppContext.BaseDirectory, typeof(App).Assembly.GetName().Name + ".dll");
        var dllInfo = File.Exists(dll) ? FileVersionInfo.GetVersionInfo(dll) : null;
        report.AppendLine($"EXE: {exe}");
        report.AppendLine($"Dosya özellikleri: ürün {info?.ProductVersion ?? "—"}, dosya {info?.FileVersion ?? "—"}; derleme: ürün {dllInfo?.ProductVersion ?? "—"}");
        report.AppendLine($"Program: {p.ReportTag}");

        // 1) Ana ekran etiketi
        string label = ProgramVersionLabel.Text;
        Ok(label == "v" + info?.ProductVersion, $"Logo yanındaki etiket \"{label}\" = Windows ürün sürümü \"v{info?.ProductVersion}\".");
        Ok(info is not null && info.FileVersion == p.FileVersion, $"Dosya sürümü {info?.FileVersion} = programın okuduğu {p.FileVersion}.");
        Ok(dllInfo is null || dllInfo.ProductVersion == p.Version, $"Derleme ürün sürümü {dllInfo?.ProductVersion} = {p.Version}.");
        Ok(ProgramVersionLabel.IsVisible && ProgramVersionLabel.ActualWidth > 0, $"Etiket görünür ({ProgramVersionLabel.ActualWidth:0} px).");
        Ok(ProgramVersionLabel.Foreground == Theme.Brush("MutedBrush") && ProgramVersionLabel.FontSize < 15, "Etiket küçük ve gri (MutedBrush).");
        Ok(!label.Contains('+'), "Etikette derleme / commit eki yok.");

        // 2) Hakkında
        string about = AboutText();
        Ok(about.Contains(p.Short, StringComparison.Ordinal), "Hakkında: sürüm " + p.Short);
        Ok(p.Revision is int r && about.Contains($"Revizyon: {r}", StringComparison.Ordinal), $"Hakkında: revizyon {p.Revision?.ToString() ?? "YOK"}.");
        Ok(p.BuildTime is DateTime b && about.Contains(b.ToString("dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal),
            $"Hakkında: derleme tarihi {p.BuildTime:dd.MM.yyyy HH:mm}.");
        Ok(p.BuildTime is DateTime bt && info is not null && Math.Abs((File.GetLastWriteTime(dll.Length > 0 ? dll : exe) - bt).TotalHours) < 24,
            "Derleme tarihi derlenen dosyanın tarihiyle uyumlu (24 saat içinde).");
        File.WriteAllText(Path.Combine(outDir, "hakkinda.txt"), about, Encoding.UTF8);

        // 3) Hata kaydı: dosyadaki HATA satırı sürümü içerir, ekrandaki olay listesi değişmez
        string? shown = null;
        void Capture(Timing.Storage.LogEntry e) { if (e.Message.StartsWith("R38 tanılama", StringComparison.Ordinal)) shown = e.Detail; }
        Vm.Log.EntryAdded += Capture;
        Vm.Log.Error("R38 tanılama hata kaydı (deneme)", "ayrıntı");
        Vm.Log.EntryAdded -= Capture;
        string logFile = Path.Combine(Vm.Log.LogsDir, $"tcc-{DateTime.Now:yyyyMMdd}.log");
        string line = File.Exists(logFile)
            ? File.ReadLines(logFile, Encoding.UTF8).LastOrDefault(l => l.Contains("R38 tanılama hata kaydı", StringComparison.Ordinal)) ?? ""
            : "";
        Ok(line.Contains($"Program: {p.ReportTag} | ayrıntı", StringComparison.Ordinal), "Hata kaydında sürüm: " + line);
        Ok(shown == "ayrıntı", $"Ekrandaki olay listesine giden ayrıntı değişmedi (\"{shown}\").");
        string start = File.Exists(logFile)
            ? File.ReadLines(logFile, Encoding.UTF8).LastOrDefault(l => l.Contains("Uygulama başladı", StringComparison.Ordinal)) ?? ""
            : "";
        Ok(start.Contains($"Uygulama başladı (v{p.Version})", StringComparison.Ordinal) && start.Contains(p.ReportTag, StringComparison.Ordinal),
            "Açılış satırı: " + (start.Length > 160 ? start[..160] + "…" : start));

        // 4) YBT Kontrol raporu
        if (Rt is { } rt)
        {
            string text = Timing.App.Processing.RaceIntegrity.Run(rt).ToText();
            Ok(text.Contains("Program: " + p.ReportTag, StringComparison.Ordinal), "YBT Kontrol raporunda program sürümü.");
        }

        SaveWindowImage(this, Path.Combine(outDir, "r38-01-ana-ekran.png"));
        return report.ToString();
    }
}
