using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r18): sadeleştirilmiş Mesafe Düzenle penceresi. Görünen düğmeler yalnızca Start Ekle / TP Ekle / Kaydet / Vazgeç
    /// (+ Gelişmiş Ayarlar açıcı ve satır sil ikonları); lokasyon seçimi, Ortak TP, saat, Geri Al / Kapat yok; Gelişmiş Ayarlar kapalı;
    /// Finish en altta, Ana Makine, kilitli; Start km 0; TP'ler km'ye göre sıralanır; kayıt kalıcı ve ana ekrana yansır; kaydedilmeden
    /// kapatılan değişiklik uygulanmaz; diğer mesafeler etkilenmez. Yalnızca --demo SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision18DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        string Describe(int raceId) => string.Join(" → ", rt.GetCourse(raceId).Points.Select(e => $"{e.Point.Name} ({e.DistanceM / 1000.0:0.###})"));

        await WaitFor(() => Vm.Races.Any(c => c.IsRace), 15000);
        var other = rt.Engine.Races.First(r => r.DistanceM > 0);
        string otherBefore = Describe(other.Id);
        var k10 = rt.SaveRace(new Race(0, "R18 10K", 0, 10000, 1, null, 0));
        Ok(rt.GetCourse(k10.Id).Points is [{ Point.Kind: PointKind.Finish }], "Yeni mesafe yalnızca Finish ile oluştu.");

        // ---- 1) Görünüm: sade düğmeler, lokasyon / Ortak TP / saat / Geri Al yok, Gelişmiş Ayarlar kapalı
        var w = ShowDistanceEditor(k10.Id, modal: false);
        await WaitFor(() => w.IsVisible, 10000);
        Pump();
        var texts = w.ButtonTexts.Where(t => t.Length > 1).ToList(); // tek karakterli ikon düğmeleri (sil) hariç
        string[] expected = ["+ Start Ekle", "+ TP Ekle", "Kaydet", "Vazgeç"];
        Ok(expected.All(texts.Contains) && texts.Count(t => !t.Contains("Gelişmiş", StringComparison.Ordinal)) == expected.Length,
            $"Düğmeler: {string.Join(" | ", texts)} (Ortak TP, Saat Senkronizasyonu, Geri Al, Kapat yok).");
        Ok(FindChildren<RadioButton>(w).All(r => !r.IsVisible) && FindChild<ListBox>(w) is not { IsVisible: true },
            "Start / Finish lokasyon seçimi ve mesafe listesi yok.");
        Ok(!w.AdvancedOpen && w.MinLapText == "00:00:00" && w.LapDistanceText == "0",
            "Min / Max Lap Time ve Lap Distance varsayılan olarak kapalı \"Gelişmiş Ayarlar\" bölümünde.");
        var finish = w.Rows[^1];
        Ok(w.Rows.Count == 1 && finish is { Kind: PointKind.Finish, IsFixed: true } && !w.Remove(finish) && finish.Km == "10000",
            $"Finish tek satır, en altta, silinemez, km = mesafe uzunluğu ({finish.Km}).");
        SaveWindowImage(w, Path.Combine(outDir, "r18-01-bos.png"));

        // ---- 2) Start ve TP ekle; km'ye göre sıralama
        var start = w.AddStart();
        var tpB = w.AddPoint("7,5K", "7500");
        var tpA = w.AddPoint("2,5K", "");
        tpA.Km = "2500"; // km sonradan yazıldı: satır Finish'in önündeydi
        bool sorted = w.SortByKm();
        Pump();
        Ok(start is { Km: "0" } && sorted && w.Rows.Select(r => r.Name).SequenceEqual(["Start", "2,5K", "7,5K", "Finish"]),
            $"Sıra km'ye göre: {string.Join(" → ", w.Rows.Select(r => $"{r.Name} ({r.Km})"))}; Start 0 km en üstte, Finish en altta.");
        w.AdvancedOpen = true;
        Pump();
        SaveWindowImage(w, Path.Combine(outDir, "r18-02-noktalar-gelismis.png"));
        w.AdvancedOpen = false;
        Pump();
        Ok(w.ActualWidth < 760, $"Pencere kompakt: {w.ActualWidth:0} × {w.ActualHeight:0} px.");

        // ---- 3) Kaydet: kalıcı, ana ekrana yansır, diğer mesafe değişmez
        string? saved = w.SaveForDiagnostics();
        Pump();
        w.CloseForDiagnostics();
        Ok(saved is null && Describe(k10.Id) == "Start (0) → 2,5K (2,5) → 7,5K (7,5) → Finish (10)", $"Kaydedildi: {Describe(k10.Id)}");
        bool LayoutIs(string names) => string.Join(", ", AthleteRow.Layouts.GetValueOrDefault(k10.Id)?.Select(x => x.Name) ?? []) == names;
        await WaitFor(() => LayoutIs("Start, 2,5K, 7,5K, Finish"), 10000);
        var card = Vm.Races.FirstOrDefault(c => c.Id == k10.Id);
        if (card is not null && !card.IsExpanded) Vm.ToggleCourse(card);
        Pump();
        Ok(LayoutIs("Start, 2,5K, 7,5K, Finish") && card is not null && card.CoursePoints.Any(p => p.Name == "7,5K"),
            "Ana ekran kendiliğinden güncellendi (Geçiş Süreleri sırası ve mesafe kartı).");
        Ok(Describe(other.Id) == otherBefore, $"Diğer mesafe (\"{other.Name}\") değişmedi: {Describe(other.Id)}");

        // ---- 4) Vazgeç: kaydedilmemiş değişiklik uygulanmaz
        var w2 = ShowDistanceEditor(k10.Id, modal: false);
        await WaitFor(() => w2.IsVisible, 10000);
        Pump();
        w2.Remove(w2.Rows[0]);
        w2.AddPoint("Vazgeçilen", "5000");
        w2.NameText = "R18 değişmemeli";
        Ok(w2.IsDirty, "Pencerede kaydedilmemiş değişiklik var.");
        w2.CloseForDiagnostics();
        Pump();
        Ok(Describe(k10.Id) == "Start (0) → 2,5K (2,5) → 7,5K (7,5) → Finish (10)" && rt.Engine.Races.Single(r => r.Id == k10.Id).Name == "R18 10K",
            "Kaydetmeden kapatılan değişiklikler uygulanmadı.");

        // ---- 5) Start silinebilir; hatalı Gelişmiş Ayar bölümü açar
        var w3 = ShowDistanceEditor(k10.Id, modal: false);
        await WaitFor(() => w3.IsVisible, 10000);
        Pump();
        w3.MaxLapText = "abc";
        string? advErr = w3.SaveForDiagnostics();
        Ok(advErr is not null && w3.AdvancedOpen, $"Hatalı Max Lap Time: Gelişmiş Ayarlar açıldı, mesaj: \"{advErr}\"");
        w3.MaxLapText = "00:00:00";
        w3.Remove(w3.Rows[0]);
        string? s3 = w3.SaveForDiagnostics();
        Pump();
        w3.CloseForDiagnostics();
        Ok(s3 is null && Describe(k10.Id) == "2,5K (2,5) → 7,5K (7,5) → Finish (10)", $"Start silindi ve kaydedildi: {Describe(k10.Id)}");
        return report.ToString();
    }
}
