using System.IO;
using System.Text;
using System.Windows.Controls;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r31): çoklu Finish noktası arayüzü. Yalnızca --demo SİMÜLASYON yarışında çalışır.
    /// <list type="bullet">
    /// <item>Tek Finish varken Mesafe Düzenle'de Finish satırı "Ana Makine" yazısıyla görünür (seçim kutusu yok).</item>
    /// <item>Reader Yönetimi'nden ikinci Finish noktası tanımlanınca Finish satırında ölçüm noktası seçimi çıkar; varsayılan ana Finish.</item>
    /// <item>Seçim kaydedilir ve kalıcıdır; başka Finish noktası diğer mesafeye TP olarak eklenebilir; diğer mesafeler etkilenmez.</item>
    /// <item>Reader Yönetimi'nde her Finish noktası tek satır; ayrı Finish'in reader'ı ana makine sayılmaz.</item>
    /// </list>
    /// </summary>
    public async Task<string> RunRevision31DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        string Describe(int raceId) => string.Join(" → ", rt.GetCourse(raceId).Points.Select(e => $"{e.Point.Name} ({e.DistanceM / 1000.0:0.###})"));

        await WaitFor(() => Vm.Races.Any(c => c.IsRace), 15000);
        var main = rt.MainFinish!;
        var other = rt.Engine.Races.First(r => r.DistanceM > 0);
        string otherBefore = Describe(other.Id);
        var k15 = rt.SaveRace(new Race(0, "R31 15K", 0, 15000, 1, null, 0));
        var k21 = rt.SaveRace(new Race(0, "R31 21K", 0, 21097, 1, null, 0));
        Ok(rt.FinishOf(k15.Id)?.Id == main.Id && rt.FinishOf(k21.Id)?.Id == main.Id, $"Yeni mesafeler varsayılan olarak ana Finish ile oluştu ({main.Name}).");

        // ---- 1) Tek Finish: seçim kutusu yok, "Ana Makine" yazısı
        var w = ShowDistanceEditor(k15.Id, modal: false);
        await WaitFor(() => w.IsVisible, 10000);
        Pump();
        Ok(FindChildren<ComboBox>(w).All(c => !c.IsVisible || c.Items.Count != rt.FinishPoints.Count || rt.FinishPoints.Count > 1)
           && FindChildren<TextBlock>(w).Any(t => t.IsVisible && t.Text == "Ana Makine"),
            "Tek Finish varken Finish satırında \"Ana Makine\" yazıyor, ölçüm noktası seçimi yok.");
        w.Close();
        Pump();

        // ---- 2) Reader Yönetimi → Kontrol Noktaları → Ekle ile ayrı Finish ölçüm noktası (ad örnek; sabit kodlanmaz)
        var fB = rt.SavePoint(new TimingPoint(0, "R31 Finish B", PointKind.Finish, rt.Engine.Points.Max(p => p.SortOrder) + 1, 0));
        Ok(rt.FinishPoints.Count == 2 && rt.MainFinish?.Id == main.Id, $"İkinci Finish noktası tanımlandı; ana Finish değişmedi ({string.Join(", ", rt.FinishPoints.Select(p => p.Name))}).");
        var cfgB = rt.SaveReader(new ReaderConfig(0, "R31 B-1", "10.0.31.20", 10000, fB.Id, false, ComputerName: "R31 Saha PC")).Config;
        Ok(!rt.IsMainMachineReader(cfgB) && OpsStatus.ComputerLabel(rt, cfgB) == "R31 Saha PC",
            $"Ayrı Finish reader'ı ana makine sayılmadı; bilgisayar: \"{OpsStatus.ComputerLabel(rt, cfgB)}\".");

        // ---- 3) Mesafe Düzenle: Finish satırında seçim, varsayılan ana Finish; seç → kaydet
        w = ShowDistanceEditor(k15.Id, modal: false);
        await WaitFor(() => w.IsVisible, 10000);
        Pump();
        var picker = FindChildren<ComboBox>(w).FirstOrDefault(c => c.IsVisible && c.Items.Count == rt.FinishPoints.Count && c.SelectedValue is int);
        Ok(picker is not null && (int)picker.SelectedValue! == main.Id,
            $"Finish satırında ölçüm noktası seçimi var; varsayılan ana Finish (seçili: {picker?.SelectedValue}).");
        SaveWindowImage(w, Path.Combine(outDir, "r31-01-finish-secimi.png"));
        if (picker is not null) picker.SelectedValue = fB.Id;      // kullanıcı seçimi
        Pump();
        await Task.Delay(300);
        Pump();
        var finishRow = w.Rows[^1];
        Ok(finishRow is { IsFixed: true, Kind: PointKind.Finish } && finishRow.PointId == fB.Id && finishRow.Name == fB.Name && finishRow.Km == "15000",
            $"Seçim satıra yansıdı: {finishRow.Name} ({finishRow.Km} km).");
        string? saved = w.SaveForDiagnostics();
        Pump();
        Ok(saved is null && rt.FinishOf(k15.Id)?.Id == fB.Id, $"Kaydedildi: {Describe(k15.Id)} {(saved is null ? "" : "— " + saved)}");
        if (w.IsVisible) w.Close();
        Pump();

        // ---- 4) 21K: B Finish noktası TP olarak (10. km); Finish ana makinede kalır
        w = ShowDistanceEditor(k21.Id, modal: false);
        await WaitFor(() => w.IsVisible, 10000);
        Pump();
        var tp = w.AddFinishAsTp(fB.Id);
        if (tp is not null) tp.Km = "10000";
        Pump();
        saved = w.SaveForDiagnostics();
        Pump();
        var c21 = rt.GetCourse(k21.Id).Points;
        Ok(saved is null && c21.Count == 2 && c21[0].Point.Id == fB.Id && c21[0].DistanceM == 10000 && c21[^1].Point.Id == main.Id,
            $"Finish noktası başka mesafede TP: {Describe(k21.Id)} {(saved is null ? "" : "— " + saved)}");
        Ok(rt.Engine.GetCourseLayout(k21.Id).Select(p => p.Id).SequenceEqual([fB.Id, main.Id]), "Geçiş Süreleri düzeni: B (TP) → ana Finish.");
        if (w.IsVisible) w.Close();
        Pump();
        Ok(Describe(other.Id) == otherBefore, $"Diğer mesafe değişmedi: {otherBefore}");

        // ---- 5) Reader Yönetimi: her Finish noktası tek satır (simülasyon akışı durdurulur: sayaçlar veritabanıyla birebir karşılaştırılır)
        await rt.DisconnectAllAsync();
        await rt.FlushAsync(TimeSpan.FromSeconds(10));
        OpsWindows.ShowReaderManager(this);
        Pump();
        await Task.Delay(1500);
        Pump();
        if (OpsWindows.OpenWindows.OfType<ReaderManagerWindow>().FirstOrDefault() is { } rm)
        {
            string check = rm.SelfCheck();
            report.Append(check);
            SaveWindowImage(rm, Path.Combine(outDir, "r31-02-reader-yonetimi.png"));
            rm.Close();
        }
        else
        {
            Ok(false, "Reader Yönetimi açılamadı.");
        }
        var groups = rt.GetReaderGroups().Where(g => g.IsFinish).ToList();
        Ok(groups.Count == groups.Select(g => g.Point!.Id).Distinct().Count() && groups.Any(g => g.Point!.Id == fB.Id),
            $"Finish satırları: {string.Join(", ", groups.Select(g => g.Name))}.");

        // ---- 6) Silme kuralları
        string Refuse(Action a)
        {
            try { a(); return ""; }
            catch (InvalidOperationException ex) { return ex.Message; }
        }
        Ok(Refuse(() => rt.DeletePoint(fB.Id)).Length > 0 && rt.FinishPoints.Count == 2, "Mesafede kullanılan Finish noktası silinemedi.");
        Ok(Refuse(() => rt.DeletePoint(main.Id)).Contains("ana Finish", StringComparison.Ordinal), "Ana Finish silinemedi.");
        return report.ToString();
    }
}
