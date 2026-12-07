using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r17): ana ekran Geçiş Süreleri sütunu. Tek sütun (F.Lap'tan hemen sonra, genişletilebilir, TP başına sütun yok);
    /// her sporcunun değerleri kendi mesafesinin parkur sırasıyla ve parkur uzunluğunda; geçilmemiş nokta "--:--:--"; ipucunda
    /// nokta adı; elle girilen geçiş tabloya kendiliğinden işlenir (yenileme yok); çevrimdışı dosya yalnızca boş yeri doldurur,
    /// diğer değerleri değiştirmez. Yalnızca --demo SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision17DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        AthleteRow Row(int id) => Vm.Rows.First(r => r.A.Id == id);

        await WaitFor(() => Vm.Races.Any(c => c.IsRace) && Vm.Rows.Count > 0, 15000);
        rt.RecalculateNow();
        await WaitFor(() => Vm.Rows.Any(r => r.PassedCount > 0), 15000);
        Pump();

        // ---- 1) Sütun: tek, F.Lap'tan hemen sonra, genişletilebilir
        var passes = AthleteGrid.Columns.FirstOrDefault(c => c.SortMemberPath == ColumnDef.PassesKey);
        var flap = AthleteGrid.Columns.FirstOrDefault(c => c.SortMemberPath == ColumnDef.FirstLapKey);
        Ok(passes is not null && flap is not null && passes.DisplayIndex == flap.DisplayIndex + 1 && !passes.CanUserResize && passes.ActualWidth >= MainWindow.PassBoxWidth * 2
           && !AthleteGrid.Columns.Any(c => c.SortMemberPath.StartsWith("Split", StringComparison.Ordinal)),
            $"\"{passes?.Header}\" sütunu F.Lap'tan hemen sonra (sıra {passes?.DisplayIndex}), genişliği {passes?.ActualWidth:0} px (Revizyon 57: nokta kutucuklarına göre otomatik); TP başına ayrı DataGrid sütunu yok.");
        if (passes is not null)
        {
            double w0 = passes.ActualWidth;
            passes.Width = new System.Windows.Controls.DataGridLength(w0 + 120);
            Pump();
            Ok(passes.ActualWidth > w0 + 100, $"Sütun genişletildi: {w0:0} → {passes.ActualWidth:0} px.");
        }

        // ---- 2) Her sporcu kendi parkuru: değer sayısı = parkur noktası sayısı, biçim ss:dd:sn ya da --:--:--, Finish en sonda
        var format = new Regex(@"^(\d{2}:\d{2}:\d{2}|--:--:--),?$");
        var bad = Vm.Rows.Where(r => !r.A.IsUnregistered && AthleteRow.Layouts.TryGetValue(r.A.RaceId, out var l)
                && (r.Passes.Count != l.Count || r.Passes.Any(p => !format.IsMatch(p.Text)) || rt.Engine.Points.First(p => p.Id == l[^1].PointId).Kind != PointKind.Finish))
            .Take(3).Select(r => r.Bib).ToList();
        int checkedRows = Vm.Rows.Count(r => !r.A.IsUnregistered && AthleteRow.Layouts.ContainsKey(r.A.RaceId));
        Ok(bad.Count == 0 && checkedRows > 0, $"{checkedRows:N0} sporcunun Geçiş Süreleri kendi parkur sırası ve uzunluğunda, biçim ss:dd:sn / --:--:--, Finish en sonda" + (bad.Count > 0 ? $" (hatalı: {string.Join(", ", bad)})" : "."));
        var sample = Vm.Rows.Where(r => r.PassedCount > 0 && r.Passes.Count >= 3).OrderByDescending(r => r.PassedCount).First();
        Ok(sample.Passes.Zip(AthleteRow.Layouts[sample.A.RaceId]).All(x => x.First.Tip.StartsWith(x.Second.Name, StringComparison.Ordinal)),
            $"İpuçları nokta adını gösteriyor (No {sample.Bib}): {string.Join(" | ", sample.Passes.Select(p => p.Tip))}");
        report.AppendLine($"[BİLGİ] Örnek satır No {sample.Bib} ({sample.RaceName}): {sample.PassesText}");

        // Ekran görüntüsü için örnek sporcunun mesafesi seçilir.
        Vm.SelectedRace = Vm.Races.First(c => c.Id == sample.A.RaceId);
        RefreshFilter();
        Pump();
        AthleteGrid.ScrollIntoView(sample, passes); // Geçiş Süreleri sütunu görünür olsun (yatay kaydırma)
        Pump();
        SaveWindowImage(this, Path.Combine(outDir, "r17-01-gecis-sureleri.png"));

        // ---- 3) Canlı: elle girilen geçiş tabloya kendiliğinden işlenir; diğer değerler değişmez
        (AthleteRow Row, int Slot)? Gap(int skip) => Vm.Rows.Where(r => r.A.RaceId > 0 && !r.A.IsUnregistered && r.R.CoursePasses is { } v
                && rt.Engine.Races.First(x => x.Id == r.A.RaceId) is { GunTime: not null, LapType: LapType.Cumulative, SplitBase: SplitBase.Gun }
                && AthleteRow.Layouts.TryGetValue(r.A.RaceId, out var l) && Enumerable.Range(0, v.Length - 1).Any(i => v[i] is null && rt.Engine.Points.First(p => p.Id == l[i].PointId).Kind == PointKind.Checkpoint))
            .Skip(skip)
            .Select(r => ((AthleteRow, int)?)(r, Enumerable.Range(0, r.R.CoursePasses!.Length - 1).First(i => r.R.CoursePasses![i] is null && rt.Engine.Points.First(p => p.Id == AthleteRow.Layouts[r.A.RaceId][i].PointId).Kind == PointKind.Checkpoint)))
            .FirstOrDefault();
        if (Gap(0) is { } live)
        {
            int id = live.Row.A.Id, slot = live.Slot;
            var layout = AthleteRow.Layouts[live.Row.A.RaceId];
            var gun = rt.Engine.Races.First(x => x.Id == live.Row.A.RaceId).GunTime!.Value;
            var before = live.Row.R.CoursePasses!.ToArray();
            var at = gun + (before.Take(slot).LastOrDefault(v => v is not null) ?? TimeSpan.Zero) + TimeSpan.FromSeconds(61);
            rt.AddManualTime(live.Row.Bib, layout[slot].PointId, at, "r17 canlı geçiş");
            await WaitFor(() => Row(id).R.CoursePasses?[slot] is not null, 10000);
            var after = Row(id).R.CoursePasses!;
            // Simülasyon sürdüğü için sonraki boş noktalar dolabilir; denetim: önceden geçerli olan değerler değişmedi.
            bool othersSame = Enumerable.Range(0, before.Length).Where(i => i != slot && before[i] is not null).All(i => before[i] == after[i]);
            Ok(after[slot] == at - gun && othersSame && Row(id).Passes[slot].Text.StartsWith(AthleteRow.PassText(at - gun), StringComparison.Ordinal),
                $"Canlı: No {live.Row.Bib} \"{layout[slot].Name}\" geçişi tabloya kendiliğinden işlendi ({AthleteRow.PassText(at - gun)}); önceki geçerli değerler aynı. Satır: {Row(id).PassesText}");
        }
        else Ok(false, "Canlı denetim için boş TP'si olan sporcu bulunamadı.");

        // ---- 4) Çevrimdışı dosya: boş TP yerini doldurur, mevcut değerleri değiştirmez; ikinci kez mükerrer eklenmez
        if (Gap(1) is { } off)
        {
            int id = off.Row.A.Id, slot = off.Slot;
            var layout = AthleteRow.Layouts[off.Row.A.RaceId];
            var gun = rt.Engine.Races.First(x => x.Id == off.Row.A.RaceId).GunTime!.Value;
            var before = off.Row.R.CoursePasses!.ToArray();
            var reader = rt.Readers.First(r => r.Config.PointId == layout[slot].PointId).Config;
            var at = gun + (before.Take(slot).LastOrDefault(v => v is not null) ?? TimeSpan.Zero) + TimeSpan.FromSeconds(73);
            string file = Path.Combine(outDir, "r17-tp.txt");
            File.WriteAllLines(file, [IpicoLineBuilder.BuildTagLine(0, off.Row.ChipId, 0, 1, at)]);
            var first = rt.ImportPassFile(file, reader.Id);
            await WaitFor(() => Row(id).R.CoursePasses?[slot] is not null, 10000);
            var after = Row(id).R.CoursePasses!;
            // Simülasyon sürdüğü için sonraki boş noktalar dolabilir; denetim: önceden geçerli olan değerler değişmedi.
            bool othersSame = Enumerable.Range(0, before.Length).Where(i => i != slot && before[i] is not null).All(i => before[i] == after[i]);
            var second = rt.ImportPassFile(file, reader.Id);
            Pump();
            Ok(after[slot] == at - gun && othersSame && first.Added == 1 && second.Added == 0 && second.Duplicates == 1 && Row(id).R.CoursePasses![slot] == after[slot],
                $"Çevrimdışı: \"{reader.Name}\" dosyası No {off.Row.Bib} için \"{layout[slot].Name}\" boşluğunu doldurdu ({AthleteRow.PassText(at - gun)}); önceki geçerli değerler değişmedi; ikinci yükleme mükerrer eklenmedi. Satır: {Row(id).PassesText}");
        }
        else Ok(false, "Çevrimdışı denetim için boş TP'si olan ikinci sporcu bulunamadı.");

        Vm.SelectedRace = Vm.Races.First(c => c.IsAll);
        RefreshFilter();
        Pump();
        return report.ToString();
    }
}
