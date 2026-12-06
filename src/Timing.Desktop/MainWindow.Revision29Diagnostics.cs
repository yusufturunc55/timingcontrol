using System.IO;
using System.Text;
using Timing.App;
using Timing.App.Processing;
using Timing.Protocol;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r29): YBT Kontrol ekranı. Yalnızca --demo SİMÜLASYON yarışında çalışır; veri değiştirmez.
    /// <list type="bullet">
    /// <item>Simülasyon yarışında açılışta Kontrol penceresi kendiliğinden açılmaz.</item>
    /// <item>Veri menüsünde "YBT Kontrol" var; pencere 12 sayaç, 18 aşama ve Detaylar listesini gösterir; sayaçlar motorla aynı.</item>
    /// <item>Denetim ve pencere ham kayıt / atanamayan / sonuç sayısını değiştirmez; rapor metni dışa aktarılabilir.</item>
    /// </list>
    /// </summary>
    public async Task<string> RunRevision29DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => Vm.Rows.Count(r => r.R.MatTime is not null) > 20, 30000);
        await rt.DisconnectAllAsync();
        await rt.FlushAsync(TimeSpan.FromSeconds(10));
        rt.RecalculateNow();
        await Task.Delay(1000);
        Pump();

        Ok(!OpsWindows.OpenWindows.OfType<ControlCenterWindow>().Any() && LastOpenIntegrity is null,
            "Simülasyon yarışında açılışta YBT Kontrol penceresi kendiliğinden açılmadı.");
        Ok(DataMenuItems().Any(i => i.Text.StartsWith("YBT Kontrol", StringComparison.Ordinal)), "Veri menüsünde \"YBT Kontrol\" var.");

        long raw = rt.Db.RawCount, un = rt.Db.CountUnassigned();
        int gun = rt.Engine.Athletes.Count(a => rt.Engine.GetResult(a.Id)?.GunTime is not null);
        var window = ShowControlCenter();
        await WaitFor(() => window.Report is not null, 20000);
        Pump();
        var r = window.Report;
        Ok(r is not null, "Kontrol penceresi açıldı, denetim arka planda tamamlandı.");
        if (r is not null)
        {
            var c = RaceIntegrity.Run(rt).Counters;
            Ok(r.CounterRows().Count == 12, $"12 sayaç: {string.Join(" | ", r.CounterRows().Select(x => x.Label + " " + x.Value))}");
            Ok(RaceIntegrity.Stages.Count == 18, "18 işleme aşaması listelendi.");
            Ok(window.FindingCount == r.Findings.Count, $"Detaylar: {window.FindingCount} bulgu ({r.Problems} hata, {r.Warnings} uyarı).");
            Ok(c.GunTimes == gun, $"Gun Time sayacı motorla aynı: {c.GunTimes} / {gun}.");
            File.WriteAllText(Path.Combine(outDir, "kontrol-raporu.txt"), r.ToText(), new UTF8Encoding(true));
            Ok(r.ToText().Contains("AŞAMALAR", StringComparison.Ordinal), "Teknik rapor metni üretildi (kontrol-raporu.txt).");
        }
        await window.RecheckAsync();
        Ok(rt.Db.RawCount == raw && rt.Db.CountUnassigned() == un, $"Denetim veriyi değiştirmedi (ham {raw}, atanamayan {un}).");
        Ok(rt.Engine.Athletes.Count(a => rt.Engine.GetResult(a.Id)?.GunTime is not null) == gun, "Sonuçlar değişmedi.");
        window.Close();
        return report.ToString();
    }
}
