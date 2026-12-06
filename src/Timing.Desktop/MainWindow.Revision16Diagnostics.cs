using System.IO;
using System.Text;
using System.Windows;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r16): mesafe bazlı bağımsız kontrol noktaları. Mesafe Düzenle penceresiyle 5K / 10K / 21K kurulur; 5K'ya eklenen
    /// Start ve TP'nin 10K, 21K ve eski (parkuru kaydedilmemiş) mesafelere yansımadığı, 5K'daki düzenleme / silmenin diğerlerini
    /// etkilemediği, ortak TP'nin yalnızca "Ortak TP" ile elle eklendiği ve ana tablodaki geçiş sütunlarının seçili mesafenin
    /// parkuruna göre gösterildiği denetlenir. Yalnızca --demo SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision16DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        string Describe(int raceId) => string.Join(" → ", rt.GetCourse(raceId).Points.Select(e => $"{e.Point.Name}#{e.Point.Id} ({e.DistanceM / 1000.0:0.###})"));

        await WaitFor(() => Vm.Races.Any(c => c.IsRace), 15000);
        var legacy = rt.Engine.Races.Where(r => r.DistanceM > 0).ToList();
        long raw0 = rt.Db.RawCount;
        int points0 = rt.Engine.Points.Count;

        var k5 = rt.SaveRace(new Race(0, "R16 5K", 0, 5000, 1, null, 0));
        var k10 = rt.SaveRace(new Race(0, "R16 10K", 0, 10000, 1, null, 0));
        var k21 = rt.SaveRace(new Race(0, "R16 21K", 0, 21097, 1, null, 0));
        Ok(new[] { k5, k10, k21 }.All(r => rt.GetCourse(r.Id).Points is [{ Point.Kind: PointKind.Finish }]) && rt.Engine.Points.Count == points0,
            "Yeni mesafeler (5K, 10K, 21K) yalnızca Finish ile oluştu; Start / TP kendiliğinden eklenmedi.");

        // ---- 1) 10K: Start + "5K" TP
        var w10 = ShowDistanceEditor(k10.Id, modal: false);
        await WaitFor(() => w10.IsVisible, 10000);
        Pump();
        w10.AddStart();
        w10.AddPoint("5K", "5000");
        string? s10 = w10.SaveForDiagnostics();
        Pump();
        w10.CloseForDiagnostics();
        int tp10 = rt.GetCourse(k10.Id).Points.FirstOrDefault(e => e.Point.Kind == PointKind.Checkpoint)?.Point.Id ?? 0;
        Ok(s10 is null && tp10 > 0, $"10K kaydedildi: {Describe(k10.Id)}");

        // ---- 2) 21K: Start + "10K" TP + 10K'nın "5K" noktası "Ortak TP" ile (aynı reader, elle)
        var w21 = ShowDistanceEditor(k21.Id, modal: false);
        await WaitFor(() => w21.IsVisible, 10000);
        Pump();
        w21.AddStart();
        w21.AddPoint("10K", "10000");
        bool sharedOffered = w21.SharedCandidates().Any(p => p.Id == tp10);
        var sharedRow = w21.AddShared(tp10);
        string? s21 = w21.SaveForDiagnostics();
        Pump();
        w21.CloseForDiagnostics();
        var c21 = rt.GetCourse(k21.Id).Points;
        Ok(s21 is null && sharedOffered && sharedRow is not null && c21.Any(e => e.Point.Id == tp10) && c21[0].Point.Id != rt.GetCourse(k10.Id).Points[0].Point.Id,
            $"21K kaydedildi (\"5K\" 10K ile elle ortak; Start'lar ayrı): {Describe(k21.Id)}");

        string before10 = Describe(k10.Id), before21 = Describe(k21.Id);
        var legacyBefore = legacy.ToDictionary(r => r.Id, r => Describe(r.Id));

        // ---- 3) 5K: Start + "2,5K" TP — 10K, 21K ve eski mesafeler değişmez
        var w5 = ShowDistanceEditor(k5.Id, modal: false);
        await WaitFor(() => w5.IsVisible, 10000);
        Pump();
        w5.AddStart();
        w5.AddPoint("2,5K", "2500");
        Pump();
        string? s5 = w5.SaveForDiagnostics();
        Pump();
        var c5 = rt.GetCourse(k5.Id).Points;
        var new5 = c5.Where(e => e.Point.Kind != PointKind.Finish).Select(e => e.Point.Id).ToHashSet();
        Ok(s5 is null && c5.Select(e => e.Point.Name).SequenceEqual(["Start", "2,5K", "Finish"]) && new5.Count == 2,
            $"5K kaydedildi: {Describe(k5.Id)}");
        SaveWindowImage(w5, Path.Combine(outDir, "r16-01-5k-duzenle.png"));
        Ok(Describe(k10.Id) == before10 && Describe(k21.Id) == before21,
            $"5K'ya eklenen Start ve TP 10K ve 21K'ya yansımadı. 10K: {Describe(k10.Id)} · 21K: {Describe(k21.Id)}");
        Ok(legacy.All(r => Describe(r.Id) == legacyBefore[r.Id] && rt.GetCourse(r.Id).Points.All(e => !new5.Contains(e.Point.Id))),
            $"Eski mesafeler ({string.Join(", ", legacy.Select(r => r.Name))}) değişmedi; 5K'nın yeni noktaları onlara eklenmedi.");
        Ok(new5.All(id => rt.RacesUsingPoint(id, k5.Id, includeDefault: true).Count == 0), "5K'nın Start ve TP noktası başka hiçbir mesafede kullanılmıyor.");

        // ---- 4) Ana tablo (Revizyon 17: tek Geçiş Süreleri sütunu): her mesafenin geçiş sırası kendi parkuruna göre
        string Layout(int raceId) => string.Join(", ", AthleteRow.Layouts.GetValueOrDefault(raceId)?.Select(x => x.Name) ?? []);
        await WaitFor(() => Layout(k5.Id) == "Start, 2,5K, Finish", 10000);
        Ok(Layout(k5.Id) == "Start, 2,5K, Finish", $"5K geçiş sırası: {Layout(k5.Id)}");
        Ok(Layout(k10.Id) == "Start, 5K, Finish", $"10K geçiş sırası: {Layout(k10.Id)}");
        Ok(Layout(k21.Id) == "Start, 5K, 10K, Finish", $"21K geçiş sırası: {Layout(k21.Id)}");
        Ok(AthleteGrid.Columns.Count(c => c.SortMemberPath == ColumnDef.PassesKey) == 1 && !AthleteGrid.Columns.Any(c => c.SortMemberPath.StartsWith("Split", StringComparison.Ordinal)),
            "Ana tabloda tek Geçiş Süreleri sütunu var; TP başına ayrı sütun yok.");

        // ---- 5) 5K'da düzenleme ve silme: TP adı / km değişir, Start çıkarılır — diğerleri etkilenmez
        w5.Rows.First(r => r.Kind == PointKind.Checkpoint).Name = "2,5K Köprü";
        w5.Rows.First(r => r.Kind == PointKind.Checkpoint).Km = "3000";
        w5.Remove(w5.Rows[0]);
        Pump();
        string? s5b = w5.SaveForDiagnostics();
        Pump();
        w5.CloseForDiagnostics();
        Ok(s5b is null && rt.GetCourse(k5.Id).Points.Select(e => e.Point.Name).SequenceEqual(["2,5K Köprü", "Finish"])
           && Describe(k10.Id) == before10 && Describe(k21.Id) == before21 && legacy.All(r => Describe(r.Id) == legacyBefore[r.Id]),
            $"5K'da ad / km değişti ve Start çıkarıldı ({Describe(k5.Id)}); 10K, 21K ve eski mesafeler aynı.");

        // ---- 6) Ortak noktanın adı tek mesafeden değiştirilemez
        var w21b = ShowDistanceEditor(k21.Id, modal: false);
        await WaitFor(() => w21b.IsVisible, 10000);
        Pump();
        w21b.Rows.First(r => r.PointId == tp10).Name = "Değişti";
        string? s21b = w21b.SaveForDiagnostics();
        Pump();
        w21b.CloseForDiagnostics();
        Ok(s21b is not null && rt.Engine.Points.Single(p => p.Id == tp10).Name == "5K", $"Ortak \"5K\" noktası 21K'dan yeniden adlandırılamadı: {s21b}");

        Ok(rt.Db.RawCount >= raw0, $"Ham okumalar silinmedi ({raw0:N0} → {rt.Db.RawCount:N0}).");
        Pump();
        return report.ToString();
    }
}
