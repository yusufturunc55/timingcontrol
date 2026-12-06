using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r10): mesafe kartını açar/kapatır (Start / TP / Finish listesi), parkur düzenleme ekranını açıp yeni TP ekler,
    /// kaydeder ve kartın güncellendiğini, ham okumaların / reader atamalarının / bitirmiş sporcuların sonuçlarının değişmediğini
    /// denetler. Ekran görüntüleri alır. Yalnızca --demo SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision10DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => Vm.Races.Any(c => c.IsRace), 15000);
        var card = Vm.Races.First(c => c.IsRace);
        var other = Vm.Races.Where(c => c.IsRace).Skip(1).FirstOrDefault();
        var race = rt.Engine.Races.Single(r => r.Id == card.Id);
        var selectedBefore = Vm.SelectedRace;
        Ok(!card.IsExpanded && card.DetailVisibility == Visibility.Collapsed && card.RaceOnlyVisibility == Visibility.Visible
           && Vm.Races.Where(c => !c.IsRace).All(c => c.RaceOnlyVisibility == Visibility.Collapsed),
            $"Kartlar kapalı başlar; aç/kapat oku, bağlantı göstergesi ve süre yalnızca mesafe kartlarında ({Vm.Races.Count(c => c.IsRace)} mesafe, {Vm.Races.Count(c => !c.IsRace)} diğer kart).");

        Vm.ToggleCourse(card);
        Pump();
        var points = rt.Engine.Points;
        Ok(card.IsExpanded && card.DetailVisibility == Visibility.Visible && card.CoursePoints.Count == points.Count && card.CourseIsDefault
           && (other is null || !other.IsExpanded) && ReferenceEquals(selectedBefore, Vm.SelectedRace),
            $"\"{card.Name}\" açıldı: {card.CoursePoints.Count} nokta (varsayılan parkur); diğer kartlar kapalı; seçili kart/süzgeç değişmedi. " +
            $"Satırlar: {string.Join(" | ", card.CoursePoints.Select(p => $"{p.Name} {p.Kind} {p.PassesText}"))}");
        SaveWindowImage(this, Path.Combine(outDir, "r10-01-kart-acik.png"));

        // ---- Bitirmiş sporcuların sonuçları, ham okumalar ve reader atamaları (kayıttan sonra karşılaştırılır)
        var finishedBefore = rt.Engine.Athletes.Where(a => a.RaceId == race.Id)
            .Select(a => rt.Engine.GetResult(a.Id)).OfType<AthleteResult>()
            .Where(r => r.Status == AthleteStatus.Finished).Take(200).ToDictionary(r => r.AthleteId, r => (r.GunTime, r.MatTime));
        long raw0 = rt.Db.RawCount;
        var readers0 = rt.Readers.Select(r => (r.Config.Id, r.Config.PointId)).OrderBy(x => x.Id).ToList();

        // ---- Düzenleme ekranı: yeni TP ekle, km ver, kaydet
        // Revizyon 14: parkur düzenleme kartın düzenleme ikonundan açılan Mesafe Düzenle penceresinin sağ bölmesindedir.
        var dialog = ShowDistanceEditor(race.Id, modal: false);
        await WaitFor(() => dialog.IsVisible, 10000);
        Pump();
        int countBefore = dialog.Rows.Count;
        int KmOf(DistancePointRow r) => MetreInput.TryParse(r.Km, out double m) ? (int)m : 0;
        int prevKm = dialog.Rows.Where(r => r.Kind != PointKind.Finish).Select(KmOf).DefaultIfEmpty(0).Max();
        int finishKm = dialog.Rows.Where(r => r.Kind == PointKind.Finish).Select(KmOf).DefaultIfEmpty(0).Max();
        int newKm = finishKm > prevKm + 1 ? (prevKm + finishKm) / 2 : prevKm + 500;
        var tp = dialog.AddPoint("R10 Kontrol", MetreInput.Text(newKm));
        int at = dialog.Rows.IndexOf(tp);
        Pump();
        SaveWindowImage(dialog, Path.Combine(outDir, "r10-02-duzenleme-ekrani.png"));
        Ok(dialog.Rows.Count == countBefore + 1 && dialog.Rows.Take(at).All(r => r.Kind != PointKind.Finish) && dialog.Rows.Skip(at + 1).All(r => r.Kind == PointKind.Finish),
            $"Düzenleme ekranı: {countBefore} nokta yüklendi; \"+ TP Ekle\" yeni noktayı {at + 1}. sıraya (Finish'in önüne) koydu, km = {tp.Km}.");
        string? error = dialog.SaveForDiagnostics();
        dialog.CloseForDiagnostics();
        Pump();
        Ok(error is null, "Kaydet: " + (error ?? "hata yok"));

        var course = rt.GetCourse(race.Id);
        Vm.RefreshAllCourses();
        Pump();
        await Task.Delay(300);
        Pump();
        Ok(!course.IsDefault && course.Points.Any(e => e.Point.Name == "R10 Kontrol" && e.Point.Kind == PointKind.Checkpoint)
           && card.CoursePoints.Any(p => p.Name == "R10 Kontrol" && p.Kind == "TP") && !card.CourseIsDefault,
            $"Parkur kaydedildi ve kart güncellendi: {string.Join(" → ", course.Points.Select(e => e.Point.Name + (e.DistanceM > 0 ? $" ({e.DistanceM / 1000.0:0.###} km)" : "")))}.");
        var stillFinished = finishedBefore.Count(kv => rt.Engine.GetResult(kv.Key) is { Status: AthleteStatus.Finished } r && r.GunTime == kv.Value.GunTime && r.MatTime == kv.Value.MatTime);
        Ok(stillFinished == finishedBefore.Count,
            $"Bitirmiş {finishedBefore.Count} sporcunun Gun/Mat süresi değişmedi ({stillFinished}/{finishedBefore.Count}).");
        var readers1 = rt.Readers.Select(r => (r.Config.Id, r.Config.PointId)).OrderBy(x => x.Id).ToList();
        Ok(rt.Db.RawCount >= raw0 && readers0.SequenceEqual(readers1),
            $"Ham okumalar silinmedi ({raw0:N0} → {rt.Db.RawCount:N0}, simülasyon sürdükçe artar); reader atamaları aynı ({readers1.Count} reader).");
        SaveWindowImage(this, Path.Combine(outDir, "r10-03-kart-guncel.png"));

        Vm.ToggleCourse(card);
        Pump();
        Ok(!card.IsExpanded && card.DetailVisibility == Visibility.Collapsed, "Kart yeniden kapatıldı (ayrıntı gizli, kart kompakt).");
        return report.ToString();
    }
}