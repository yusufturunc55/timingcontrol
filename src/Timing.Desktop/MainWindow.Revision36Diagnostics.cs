using System.IO;
using System.Text;
using System.Windows.Controls;
using Timing.App;
using Timing.Protocol;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r36): Start Geçiş Penceresi arayüzü (Revizyon 36). Yalnızca --demo SİMÜLASYON yarışında çalışır. Mesafe Düzenle ve Ayarlar
    /// pencereleri gerçek denetimleriyle açılır: genel / mesafeye özel seçim, dakika:saniye doğrulaması, kayıt, yarış sürerken (reader bağlıyken)
    /// genel değerin değiştirilmesi, yeni yarışlar için genel ayarın ayrı saklanması ve ham kayıtların değişmemesi denetlenir.
    /// </summary>
    public async Task<string> RunRevision36DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => Vm.Races.Any(c => c.IsRace) && Vm.Rows.Count > 0, 15000);
        await Task.Delay(1500);
        rt.RecalculateNow();
        long raw = rt.Db.RawCount;
        Ok(rt.StartWindowSeconds == Vm.Settings.StartWindowSeconds,
            $"Yeni (simülasyon) yarış genel ayardaki pencereyi aldı: {EventRuntime.StartWindowText(rt.StartWindowSeconds)} (genel ayar {EventRuntime.StartWindowText(Vm.Settings.StartWindowSeconds)}).");

        // ---- 1) Mesafe Düzenle: varsayılan "Genel ayarı kullan", süre kutusu kapalı ve genel değeri gösterir
        var race = rt.Engine.Races.OrderBy(r => r.SortOrder).First(r => r.GunTime is not null);
        var w = ShowDistanceEditor(race.Id, modal: false);
        await WaitFor(() => w.IsVisible, 10000);
        Pump();
        Ok(!w.StartWindowSpecific && !w.StartWindowBoxEnabled && w.StartWindowTextBox == EventRuntime.StartWindowText(rt.StartWindowSeconds),
            $"Mesafe Düzenle: \"Genel ayar\" seçili, süre kutusu kapalı ({w.StartWindowTextBox}).");
        Ok(w.StartWindowInfo.Contains("(genel)", StringComparison.Ordinal), "Bilgi satırı: " + w.StartWindowInfo);
        SaveWindowImage(w, Path.Combine(outDir, "r36-01-mesafe-genel.png"));

        // ---- 2) Geçersiz süre reddedilir, hiçbir şey kaydedilmez
        w.StartWindowSpecific = true;
        Pump();
        Ok(w.StartWindowBoxEnabled, "\"Mesafeye özel\" seçilince süre kutusu açılır.");
        w.StartWindowTextBox = "15:60";
        string? bad = w.SaveForDiagnostics();
        Ok(bad is not null && bad.Contains("Start Geçiş Penceresi", StringComparison.Ordinal) && rt.Engine.Races.First(r => r.Id == race.Id).StartWindowSeconds == 0,
            "Geçersiz süre (15:60) reddedildi: " + bad);

        // ---- 3) Mesafeye özel 30:00 kaydedilir; etkin pencere ve bilgi satırı güncellenir
        w.StartWindowTextBox = "30:00";
        string? error = w.SaveForDiagnostics();
        Pump();
        var saved = rt.Engine.Races.First(r => r.Id == race.Id);
        Ok(error is null && saved.StartWindowSeconds == 1800 && rt.Engine.StartWindowOf(race.Id) == TimeSpan.FromMinutes(30),
            $"\"{saved.Name}\" mesafeye özel 30:00 kaydedildi ({rt.StartWindowLabel(saved)}).");
        Ok(rt.LastStartWindowChange is { } c1 && c1.Athletes > 0, $"Değişiklik sonrası yeniden değerlendirme: {rt.LastStartWindowChange}.");
        Ok(w.StartWindowInfo.Contains("30:00 (mesafeye özel)", StringComparison.Ordinal), "Bilgi satırı: " + w.StartWindowInfo);
        SaveWindowImage(w, Path.Combine(outDir, "r36-02-mesafe-ozel.png"));
        w.Close();

        // ---- 4) Ayarlar: yarışın genel değeri yarış sürerken değişir; yeni yarışlar için genel ayar ayrı saklanır
        bool active = rt.HasActiveReaders;
        var settings = new SettingsWindow(Vm, this);
        settings.Show();
        Pump();
        var boxes = FindChildren<TextBox>(settings).Where(t => t.Width == 80).ToList();
        Ok(boxes.Count == 2 && boxes[0].Text == EventRuntime.StartWindowText(Vm.Settings.StartWindowSeconds) && boxes[1].Text == EventRuntime.StartWindowText(rt.StartWindowSeconds),
            $"Ayarlar → Genel: \"yeni yarışlar için\" ({(boxes.Count > 0 ? boxes[0].Text : "-")}) ve \"bu yarış\" ({(boxes.Count > 1 ? boxes[1].Text : "-")}) Start Geçiş Penceresi alanları.");
        SaveWindowImage(settings, Path.Combine(outDir, "r36-03-ayarlar.png"));
        int appBefore = Vm.Settings.StartWindowSeconds;
        if (boxes.Count == 2)
        {
            boxes[1].Text = "20:00";
            bool applied = settings.ApplyForDiagnostics();
            Ok(applied && rt.StartWindowSeconds == 1200 && Vm.Settings.StartWindowSeconds == appBefore,
                $"Bu yarışın genel penceresi 20:00 oldu{(active ? " (reader bağlıyken — yarış sürerken)" : "")}; yeni yarışlar için genel ayar değişmedi ({EventRuntime.StartWindowText(Vm.Settings.StartWindowSeconds)}). {settings.MessageForDiagnostics}");
            Ok(rt.Db.GetSetting(EventRuntime.StartWindowKey) == "1200", "Yarışın değeri YBT.db'ye yazıldı (meta start_window_seconds = 1200).");
            Ok(rt.Engine.StartWindowOf(race.Id) == TimeSpan.FromMinutes(30), "Mesafeye özel 30:00 genel değişiklikten etkilenmedi.");
            boxes[0].Text = "25:00";
            Ok(settings.ApplyForDiagnostics() && Vm.Settings.StartWindowSeconds == 1500 && rt.StartWindowSeconds == 1200,
                "Yeni yarışlar için genel değer 25:00 kaydedildi; açık yarışın değeri değişmedi.");
            Ok(AppSettingsFileValue() == 1500, "Genel değer ayarlar dosyasına yazıldı.");
            boxes[0].Text = "1:2:3";
            Ok(!settings.ApplyForDiagnostics() && Vm.Settings.StartWindowSeconds == 1500, "Geçersiz süre Ayarlar'da reddedildi: " + settings.MessageForDiagnostics);
            boxes[0].Text = EventRuntime.StartWindowText(appBefore);
            settings.ApplyForDiagnostics();
        }
        settings.Close();
        await rt.FlushAsync(TimeSpan.FromSeconds(5));
        Ok(rt.Db.RawCount >= raw, $"Ham kayıtlar silinmedi ({raw:N0} → {rt.Db.RawCount:N0}; simülasyon okuma eklemeye devam eder).");
        return report.ToString();

        int AppSettingsFileValue() => Timing.Storage.AppSettings.Load(Vm.Paths.SettingsPath).StartWindowSeconds;
    }
}
