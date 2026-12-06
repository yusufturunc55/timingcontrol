using System.IO;
using System.Text;
using Timing.App;
using Timing.Protocol;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r37): Dışa Aktar penceresi (Revizyon 37). Yalnızca --demo SİMÜLASYON yarışında çalışır. Pencere gerçek formuyla açılır
    /// (modal değil); Mesafe / Kategori kutularının her kapsamda etkin olduğu, mesafe değişince kategori listesinin o mesafenin gerçek
    /// kategorileriyle yenilendiği, kapsam metni ve sporcu sayısının anında güncellendiği, PDF sayfa yönünün yalnızca PDF'te göründüğü ve
    /// yazılan Excel / PDF dosyasındaki sporcu sayısının ekrandakiyle aynı olduğu denetlenir. Dosyalar yalnızca tanılama klasörüne yazılır.
    /// </summary>
    public async Task<string> RunRevision37DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => Vm.Races.Any(c => c.IsRace) && Vm.Rows.Count > 0, 15000);
        await Task.Delay(1500);
        rt.RecalculateNow();
        var engine = rt.Engine;
        var races = engine.Races.OrderBy(r => r.SortOrder).ToList();
        if (races.Count < 2)
        {
            Ok(false, "Simülasyon yarışında en az iki mesafe gerekli.");
            return report.ToString();
        }
        var form = new ExportForm(this, Vm, rt, []);
        form.Dialog.Show();
        Pump();
        await form.WaitForDiagnostics();
        Pump();

        // ---- 1) Varsayılan: Tüm sonuçlar, Tüm mesafeler, Tüm kategoriler — kutular etkin
        int all = engine.Athletes.Count;
        Ok(form.DistanceEnabledForDiagnostics && form.CategoryEnabledForDiagnostics,
            "Varsayılan kapsamda (Tüm sonuçlar) Mesafe ve Kategori kutuları etkin (önceki sürümde kilitliydi).");
        Ok(form.DistanceItemsForDiagnostics.SequenceEqual(new[] { "Tüm mesafeler" }.Concat(races.Select(r => r.Name))),
            "Mesafe seçenekleri: " + string.Join(", ", form.DistanceItemsForDiagnostics));
        Ok(form.CategoryItemsForDiagnostics.SequenceEqual(new[] { "Tüm kategoriler" }.Concat(ResultExporter.CategoriesOf(rt, 0))),
            $"Kategori seçenekleri (tüm mesafeler): {form.CategoryItemsForDiagnostics.Count - 1} gerçek kategori + Tüm kategoriler.");
        Ok(form.Selected.Count == all && form.SummaryForDiagnostics.Contains($"Aktarılacak sporcu: {all:N0}", StringComparison.Ordinal),
            form.SummaryForDiagnostics);
        Ok(!form.OrientationVisibleForDiagnostics, "Excel seçiliyken PDF sayfa yönü görünmüyor.");
        SaveWindowImage(form.Dialog, Path.Combine(outDir, "r37-varsayilan.png"));

        // ---- 2) Yalnızca mesafe → kategori listesi o mesafenin gerçek kategorileri
        var race = races.MaxBy(r => ResultExporter.CategoriesOf(rt, r.Id).Count)!;
        form.SetForDiagnostics(raceId: race.Id);
        await form.WaitForDiagnostics();
        Pump();
        var raceCats = ResultExporter.CategoriesOf(rt, race.Id);
        int inRace = engine.Athletes.Count(a => a.RaceId == race.Id);
        Ok(form.CategoryItemsForDiagnostics.SequenceEqual(new[] { "Tüm kategoriler" }.Concat(raceCats)),
            $"\"{race.Name}\" seçilince kategori listesi yenilendi: {string.Join(", ", raceCats)}.");
        Ok(form.Selected.Count == inRace && form.SummaryForDiagnostics.Contains($"Kapsam: {race.Name} / Tüm kategoriler", StringComparison.Ordinal),
            form.SummaryForDiagnostics + $" (mesafedeki sporcu {inRace:N0}).");

        // ---- 3) Mesafe + kategori birlikte
        string cat = raceCats.MaxBy(c => engine.Athletes.Count(a => a.RaceId == race.Id && string.Equals(a.AgeCategory.Trim(), c, StringComparison.OrdinalIgnoreCase)))!;
        form.SetForDiagnostics(category: cat);
        await form.WaitForDiagnostics();
        Pump();
        int both = engine.Athletes.Count(a => a.RaceId == race.Id && string.Equals(a.AgeCategory.Trim(), cat, StringComparison.OrdinalIgnoreCase));
        Ok(form.Selected.Count == both && form.SummaryForDiagnostics.Contains($"Kapsam: {race.Name} / {cat}", StringComparison.Ordinal)
                && form.SummaryForDiagnostics.Contains($"Aktarılacak sporcu: {both:N0}", StringComparison.Ordinal),
            form.SummaryForDiagnostics);
        Ok(form.ValidateForDiagnostics() is null, "Devam düğmesi doğrulaması geçti (sayı hesaplandı, sporcu var).");
        SaveWindowImage(form.Dialog, Path.Combine(outDir, "r37-mesafe-kategori.png"));
        string xlsx = Path.Combine(outDir, "r37-mesafe-kategori.xlsx");
        int written = ResultExporter.WriteXlsx(rt, xlsx, form.Selected);
        Ok(written == both && File.Exists(xlsx), $"Excel dosyası yazıldı: {written:N0} sporcu (ekranda {both:N0}).");

        // ---- 4) Yalnızca kategori (tüm mesafeler); seçim yeni listede varsa korunur
        form.SetForDiagnostics(raceId: 0);
        await form.WaitForDiagnostics();
        Pump();
        int onlyCat = engine.Athletes.Count(a => string.Equals(a.AgeCategory.Trim(), cat, StringComparison.OrdinalIgnoreCase));
        Ok(form.Request().Category == cat && form.Selected.Count == onlyCat
                && form.SummaryForDiagnostics.Contains($"Kapsam: Tüm mesafeler / {cat}", StringComparison.Ordinal),
            "Mesafe 'Tüm mesafeler' yapılınca kategori seçimi korundu: " + form.SummaryForDiagnostics);

        // ---- 5) Başka mesafede olmayan kategori → "Tüm kategoriler"e döner
        var other = races.FirstOrDefault(r => !ResultExporter.CategoriesOf(rt, r.Id).Contains(cat, StringComparer.OrdinalIgnoreCase));
        if (other is not null)
        {
            form.SetForDiagnostics(raceId: other.Id);
            await form.WaitForDiagnostics();
            Pump();
            Ok(form.Request().Category == "" && form.Selected.Count == engine.Athletes.Count(a => a.RaceId == other.Id),
                $"\"{other.Name}\" mesafesinde \"{cat}\" yok: kategori 'Tüm kategoriler'e döndü. {form.SummaryForDiagnostics}");
        }
        else
        {
            report.AppendLine($"[--] \"{cat}\" kategorisi her mesafede var: kategori sıfırlama adımı bu veride DENETLENMEDİ (birim testte denetlendi).");
        }

        // ---- 6) Kapsam değişince süzgeçler kilitlenmez; PDF sayfa yönü yalnızca PDF'te
        form.SetForDiagnostics(scope: ExportScope.Finishers, raceId: race.Id, category: "");
        await form.WaitForDiagnostics();
        Pump();
        int finishers = engine.Athletes.Count(a => a.RaceId == race.Id && engine.GetResult(a.Id)?.Status == Timing.Racing.AthleteStatus.Finished);
        Ok(form.DistanceEnabledForDiagnostics && form.CategoryEnabledForDiagnostics && form.Selected.Count == finishers,
            $"'Sadece finish yapan' kapsamında da kutular etkin; {form.SummaryForDiagnostics} (motorda {finishers:N0}).");
        form.SetForDiagnostics(format: "pdf");
        await form.WaitForDiagnostics();
        Pump();
        Ok(form.OrientationVisibleForDiagnostics && form.IsPdf, "PDF seçilince sayfa yönü görünüyor.");
        SaveWindowImage(form.Dialog, Path.Combine(outDir, "r37-pdf.png"));
        string pdf = Path.Combine(outDir, "r37-finish.pdf");
        int pdfCount = ResultExporter.WritePdf(rt, pdf, form.Selected,
            new PdfExportOptions(form.Landscape, ResultExporter.ScopeLabel(rt, form.Request()), null, ""));
        Ok(pdfCount == form.Selected.Count && File.Exists(pdf), $"PDF dosyası yazıldı: {pdfCount:N0} sporcu (ekranda {form.Selected.Count:N0}).");
        form.SetForDiagnostics(format: "xlsx");
        await form.WaitForDiagnostics();
        Pump();
        Ok(!form.OrientationVisibleForDiagnostics, "Excel'e dönülünce PDF sayfa yönü yeniden gizlendi.");
        form.Dialog.Close();
        return report.ToString();
    }
}
