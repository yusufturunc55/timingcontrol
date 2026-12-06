using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows.Controls;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r32): mesafeye özel geçiş süreleri. Yalnızca --demo SİMÜLASYON yarışında çalışır; veri değiştirmez.
    /// <list type="bullet">
    /// <item>Her mesafeden bir sporcunun Sporcu Detayı "ARA SÜRELER" alanı yalnızca kendi parkur noktalarını (sayı, ad, sıra) gösterir;
    /// değerler ana tablodaki Geçiş Süreleri ile aynıdır.</item>
    /// <item>Ana tablodaki Geçiş Süreleri hücre sayısı her satırda kendi parkur uzunluğudur (doldurma yok).</item>
    /// <item>Excel çıktısı mesafe başına bir sayfa; her sayfanın ara nokta sütunları yalnızca o mesafenin TP'leri.</item>
    /// </list>
    /// </summary>
    public async Task<string> RunRevision32DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => Vm.Races.Any(c => c.IsRace) && Vm.Rows.Count > 0, 15000);
        await WaitFor(() => Vm.Rows.Count(r => r.R.CoursePasses?.Count(x => x is not null) > 1) > 20, 30000);
        await rt.DisconnectAllAsync();               // ölçüm sırasında canlı akış tabloyu değiştirmesin
        await rt.FlushAsync(TimeSpan.FromSeconds(10));
        rt.RecalculateNow();
        await Task.Delay(1500);
        Pump();

        var engine = rt.Engine;
        int allTps = engine.Checkpoints.Count;
        Ok(allTps > 0, $"Organizasyonda {allTps} ara nokta var (mesafeler bunların yalnızca kendi parkurundakileri kullanmalı).");

        // ---- 1) Sporcu Detayı ve ana tablo: her mesafeden geçişi olan bir sporcu
        foreach (var race in engine.Races.Where(r => r.DistanceM > 0))
        {
            var slots = engine.GetCourseSlots(race.Id).Select(s => s.Point.Name).ToList();
            var row = Vm.Rows.FirstOrDefault(r => r.A.RaceId == race.Id && r.R.CoursePasses?.Count(x => x is not null) > 1);
            if (row is null)
            {
                report.AppendLine($"[--] {race.Name}: geçişi olan sporcu yok (denetlenmedi).");
                continue;
            }
            Ok(row.Passes.Count == slots.Count && row.R.CourseSplits?.Length == slots.Count,
                $"{race.Name} No {row.Bib}: Geçiş Süreleri {row.Passes.Count} hücre, parkur {slots.Count} nokta ({string.Join(", ", slots)}).");

            AthleteGrid.SelectedItem = row;
            RefreshAthleteDetail();
            Pump();
            var panel = AthleteDetailHost.Content as StackPanel;
            var children = panel?.Children.OfType<System.Windows.UIElement>().ToList() ?? [];
            int title = children.FindIndex(c => c is TextBlock { Text: "ARA SÜRELER" or "SPLITS" });
            var wrap = title >= 0 && title + 1 < children.Count ? children[title + 1] as WrapPanel : null;
            var texts = wrap?.Children.OfType<Border>().Select(b => (b.Child as TextBlock)?.Text ?? "").ToList() ?? [];
            bool namesOk = texts.Count == slots.Count && texts.Select((t, i) => t.StartsWith(slots[i] + "  ", StringComparison.Ordinal)).All(x => x);
            bool valuesOk = texts.Count == row.Passes.Count && texts.Select((t, i) => t.EndsWith(row.Passes[i].Text.TrimEnd(','), StringComparison.Ordinal)).All(x => x);
            Ok(namesOk && valuesOk, $"{race.Name} No {row.Bib} Sporcu Detayı ARA SÜRELER: {string.Join(" | ", texts)}");
        }

        // ---- 2) Excel: mesafe başına sayfa, kendi TP sütunları
        string xlsx = Path.Combine(outDir, "r32-sonuclar.xlsx");
        var ids = ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.All));
        ResultExporter.WriteXlsx(rt, xlsx, ids);
        var table = ResultExporter.BuildTable(rt, ids);
        using (var zip = ZipFile.OpenRead(xlsx))
        {
            int sheets = zip.Entries.Count(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal));
            Ok(sheets == table.Sections.Count, $"Excel: {sheets} sayfa, {table.Sections.Count} mesafe bölümü.");
        }
        foreach (var s in table.Sections)
        {
            var race = engine.Races.FirstOrDefault(r => r.Name == s.Distance);
            var own = race is null ? [] : engine.GetCourseSlots(race.Id).Where(x => x.Role == PointKind.Checkpoint).Select(x => x.Point.Name).ToList();
            Ok(s.CheckpointNames.SequenceEqual(own) && s.Rows.All(r => r.Length == s.Header.Count),
                $"Excel / PDF \"{(s.Distance.Length > 0 ? s.Distance : "mesafesiz")}\": ara nokta sütunları {(own.Count > 0 ? string.Join(", ", s.CheckpointNames) : "yok")} ({s.Rows.Count} satır).");
        }
        string pdf = Path.Combine(outDir, "r32-sonuclar-yatay.pdf");
        int n = ResultExporter.WritePdf(rt, pdf, ids, new PdfExportOptions(true, "Tüm yarış sonuçları", null, ""));
        Ok(n == ids.Count && File.Exists(pdf), $"PDF (yatay): {n} sporcu, mesafe başına kendi sütun başlığı.");
        return report.ToString();
    }
}
