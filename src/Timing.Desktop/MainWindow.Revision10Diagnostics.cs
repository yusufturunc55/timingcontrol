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
        void ShowModalForDiagnostics(Window window) => Dispatcher.BeginInvoke(() => window.ShowDialog());

        await WaitFor(() => Vm.Races.Any(c => c.IsRace), 15000);
        var card = Vm.Races.First(c => c.IsRace);
        var other = Vm.Races.Where(c => c.IsRace).Skip(1).FirstOrDefault();
        var race = rt.Engine.Races.Single(r => r.Id == card.Id);
        var selectedBefore = Vm.SelectedRace;
        Ok(!card.IsExpanded && card.DetailVisibility == Visibility.Collapsed && card.CourseButtonsVisibility == Visibility.Visible
           && Vm.Races.Where(c => !c.IsRace).All(c => c.CourseButtonsVisibility == Visibility.Collapsed),
            $"Kartlar kapalı başlar; aç/kapat ve düzenle düğmeleri yalnızca mesafe kartlarında ({Vm.Races.Count(c => c.IsRace)} mesafe, {Vm.Races.Count(c => !c.IsRace)} diğer kart).");

        Vm.ToggleCourse(card);
        Pump();
        var points = rt.Engine.Points;
        Ok(card.IsExpanded && card.DetailVisibility == Visibility.Visible && card.CoursePoints.Count == points.Count && card.CourseNote.Length > 0
           && (other is null || !other.IsExpanded) && ReferenceEquals(selectedBefore, Vm.SelectedRace),
            $"\"{card.Name}\" açıldı: {card.CoursePoints.Count} nokta (varsayılan parkur notu gösteriliyor); diğer kartlar kapalı; seçili kart/süzgeç değişmedi. " +
            $"Satırlar: {string.Join(" | ", card.CoursePoints.Select(p => $"{p.Name} {p.Kind} {p.Km} {p.Readers} {p.Passes}"))}");
        SaveWindowImage(this, Path.Combine(outDir, "r10-01-kart-acik.png"));

        // ---- Bitirmiş sporcuların sonuçları, ham okumalar ve reader atamaları (kayıttan sonra karşılaştırılır)
        var finishedBefore = rt.Engine.Athletes.Where(a => a.RaceId == race.Id)
            .Select(a => rt.Engine.GetResult(a.Id)).OfType<AthleteResult>()
            .Where(r => r.Status == AthleteStatus.Finished).Take(200).ToDictionary(r => r.AthleteId, r => (r.GunTime, r.MatTime));
        long raw0 = rt.Db.RawCount;
        var readers0 = rt.Readers.Select(r => (r.Config.Id, r.Config.PointId)).OrderBy(x => x.Id).ToList();

        // ---- Düzenleme ekranı: yeni TP ekle, km ver, kaydet
        var dialog = new CourseEditorDialog(rt, race, this);
        ShowModalForDiagnostics(dialog);
        await WaitFor(() => dialog.IsVisible, 10000);
        Pump();
        int countBefore = dialog.Rows.Count;
        var tp = dialog.AddPoint(PointKind.Checkpoint, "R10 Kontrol");
        int at = dialog.Rows.IndexOf(tp);
        int prevKm = dialog.Rows.Take(at).Select(r => MainWindow.TryParseKm(r.Km, out int m) ? m : 0).DefaultIfEmpty(0).Max();
        tp.Km = ((prevKm + 500) / 1000.0).ToString("0.###", CultureInfo.CurrentCulture);
        Pump();
        SaveWindowImage(dialog, Path.Combine(outDir, "r10-02-duzenleme-ekrani.png"));
        Ok(dialog.Rows.Count == countBefore + 1 && dialog.Rows.Take(at).All(r => r.Kind != PointKind.Finish) && dialog.Rows.Skip(at + 1).All(r => r.Kind == PointKind.Finish),
            $"Düzenleme ekranı: {countBefore} nokta yüklendi; \"+ TP Ekle\" yeni noktayı {at + 1}. sıraya (Finish'in önüne) koydu, km = {tp.Km}.");
        string? error = dialog.SaveForDiagnostics();
        if (error is null) dialog.DialogResult = true; else dialog.Close();
        Pump();
        Ok(error is null, "Kaydet: " + (error ?? "hata yok"));

        var course = rt.GetCourse(race.Id);
        Vm.RefreshAllCourses();
        Pump();
        await Task.Delay(300);
        Pump();
        Ok(!course.IsDefault && course.Points.Any(e => e.Point.Name == "R10 Kontrol" && e.Point.Kind == PointKind.Checkpoint)
           && card.CoursePoints.Any(p => p.Name == "R10 Kontrol" && p.Kind == "TP") && card.CourseNote.Length == 0,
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