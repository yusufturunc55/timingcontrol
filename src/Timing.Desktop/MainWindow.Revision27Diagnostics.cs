using System.IO;
using System.Text;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r27): mesafe bazlı Geçiş Süreleri ve Sıra sütunu. Yalnızca --demo SİMÜLASYON yarışında çalışır; veri değiştirmez.
    /// <list type="bullet">
    /// <item>Seçim kutusu sütunu yok; en solda dar "Sıra" sütunu.</item>
    /// <item>Her sporcunun Geçiş Süreleri yalnızca kendi mesafesinin parkur noktaları (sayı ve sıra); başka mesafenin noktası yok.</item>
    /// <item>Eksik geçiş kendi yerinde "--:--:--"; sonraki değerler kaymaz.</item>
    /// <item>Sıra numarası görünen sıradır: Mat Time / Gun Time sıralamasında en iyi süre 1; süresizler altta; süzgeçte 1'den başlar.</item>
    /// </list>
    /// </summary>
    public async Task<string> RunRevision27DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => Vm.Races.Any(c => c.IsRace) && Vm.Rows.Count > 0, 15000);
        await WaitFor(() => Vm.Rows.Count(r => r.R.MatTime is not null) > 20, 30000);
        await rt.DisconnectAllAsync();               // ölçüm sırasında canlı akış tabloyu değiştirmesin
        await rt.FlushAsync(TimeSpan.FromSeconds(10));
        rt.RecalculateNow();
        await Task.Delay(1500);
        Pump();
        _view?.Refresh();
        Renumber();

        // ---- 1) Seçim kutuları kaldırıldı, Sıra sütunu en solda
        bool noCheck = AthleteGrid.Columns.All(c => c.Header is not CheckBox && c is not DataGridCheckBoxColumn);
        var first = AthleteGrid.Columns.OrderBy(c => c.DisplayIndex).First();
        Ok(noCheck, $"Seçim kutusu sütunu yok ({AthleteGrid.Columns.Count} sütun).");
        Ok(first.SortMemberPath == RankKey && (first.Header as string) == "Sıra" && first.Width.Value <= 50 && !first.CanUserSort,
            $"En soldaki sütun \"{first.Header}\" (genişlik {first.Width.Value}, sıralanamaz).");

        // ---- 2) Geçiş Süreleri: yalnızca kendi mesafesinin parkuru
        var engine = rt.Engine;
        var points = engine.Points.ToDictionary(p => p.Id);
        foreach (var race in engine.Races.Where(r => r.DistanceM > 0))
        {
            var layout = engine.GetCourseLayout(race.Id);
            var rows = Vm.Rows.Where(r => r.A.RaceId == race.Id && !r.A.IsUnregistered).ToList();
            bool own = layout.All(p => p.Kind != PointKind.Checkpoint || p.DistanceM < race.DistanceM);
            bool lengths = rows.All(r => r.Passes.Count == layout.Count && (r.R.CoursePasses?.Length ?? layout.Count) == layout.Count);
            Ok(own && lengths && rows.Count > 0,
                $"{race.Name}: {rows.Count} sporcu, Geçiş Süreleri {layout.Count} nokta — {string.Join(", ", layout.Select(p => p.Name))}");
        }
        var k10 = engine.Races.FirstOrDefault(r => r.Name == "10K");
        if (k10 is not null)
        {
            var names = engine.GetCourseLayout(k10.Id).Select(p => p.Name).ToList();
            Ok(names.SequenceEqual(["Start", "5K", "Finish"]), $"10K sporcusu: yalnızca {string.Join(", ", names)} (15K / 20K … yok).");
        }

        // ---- 3) Eksik geçiş: yerinde "--:--:--", sonraki değerler kaymaz
        int gaps = 0, gapOk = 0;
        foreach (var r in Vm.Rows)
        {
            if (r.R.CoursePasses is not { } values) continue;
            var cells = r.Passes;
            for (int i = 0; i < values.Length - 1; i++)
            {
                if (values[i] is not null || !values.Skip(i + 1).Any(v => v is not null)) continue;
                gaps++;
                bool ok = cells.Count == values.Length && cells[i].Text.StartsWith(AthleteRow.NotPassed, StringComparison.Ordinal)
                          && cells.Select((c, j) => values[j] is null ? c.Text.StartsWith(AthleteRow.NotPassed, StringComparison.Ordinal) : c.Text.StartsWith(AthleteRow.PassText(values[j]), StringComparison.Ordinal)).All(x => x);
                if (ok) gapOk++;
                break;
            }
        }
        Ok(gaps == gapOk, gaps > 0
            ? $"Ara noktası eksik {gaps} sporcuda eksik yer \"--:--:--\" ile korunuyor, sonraki değerler kendi yerinde."
            : "Ara noktası eksik sporcu yok (simülasyonda); tüm satırlarda değer sayısı parkur nokta sayısına eşit.");

        // ---- 4) Mat Time / Gun Time sıralamasında Sıra numarası
        void CheckTimeRank(int comboIndex, string label, Func<AthleteRow, TimeSpan?> time)
        {
            SortCombo.SelectedIndex = comboIndex;
            Renumber();
            var rows = VisibleRows();
            bool consecutive = rows.Select((r, i) => r.Rank == i + 1).All(x => x);
            // Revizyon 57: gruplu görünümde (farklı parkurlar) sıralama her mesafe grubunun içinde.
            bool ascending = true, emptyBottom = true, bestFirst = true;
            int validTotal = 0;
            foreach (var seg in ViewSegments().Where(s => s.Count > 0))
            {
                var segValid = seg.TakeWhile(r => r.StatusValue == AthleteStatus.Finished && time(r) is not null).ToList();
                validTotal += segValid.Count;
                ascending &= segValid.Zip(segValid.Skip(1)).All(p => time(p.First) <= time(p.Second));
                var segBest = seg.Where(r => r.StatusValue == AthleteStatus.Finished && time(r) is not null).Select(time).Min();
                bestFirst &= segBest is null || time(seg[0]) == segBest;
                int fe = seg.FindIndex(r => time(r) is null);
                emptyBottom &= fe < 0 || seg.Skip(fe).All(r => time(r) is null);
            }
            var valid = rows.TakeWhile(r => r.StatusValue == AthleteStatus.Finished && time(r) is not null).ToList();
            int firstEmpty = rows.FindIndex(r => time(r) is null);
            Ok(consecutive && ascending && validTotal > 2 && bestFirst && emptyBottom,
                $"{label}: Sıra 1 = {rows[0].Bib} ({time(rows[0])}), 2 = {rows[1].Bib} ({time(rows[1])}), 3 = {rows[2].Bib} ({time(rows[2])}); " +
                $"{validTotal} geçerli süre artan sırada (gruplu görünümde her mesafe grubunda ayrı; ilk bölümde {valid.Count}), süresizler grubunun altında; numaralar 1…{rows.Count} kesintisiz.");
        }
        CheckTimeRank(2, "Mat Time", r => r.R.MatTime);
        CheckTimeRank(1, "Gun Time", r => r.R.GunTime);

        // ---- 5) Süzgeç: numara 1'den başlar
        var race10 = Vm.Races.FirstOrDefault(c => c.IsRace && c.Name == "10K") ?? Vm.Races.First(c => c.IsRace);
        Vm.SelectedRace = race10;
        Vm.StatusFilter = 1; // FINISHED
        RefreshFilter();
        SortCombo.SelectedIndex = 2; // Mat Time
        Renumber();
        var filtered = VisibleRows();
        Ok(filtered.Count > 0 && filtered.All(r => r.A.RaceId == race10.Id && r.StatusValue == AthleteStatus.Finished)
           && filtered.Select((r, i) => r.Rank == i + 1).All(x => x) && Vm.Rows.Where(r => !filtered.Contains(r)).All(r => r.Rank == 0),
            $"Süzgeç ({race10.Name} + FINISHED, Mat Time): {filtered.Count} satır, Sıra 1…{filtered.Count}; gizli satırlarda numara yok.");
        int gender = Vm.GenderOptions.FindIndex(g => g == "K");
        if (gender > 0)
        {
            Vm.GenderFilter = gender;
            RefreshFilter();
            Renumber();
            var women = VisibleRows();
            Ok(women.All(r => r.Gender == "K") && women.Select((r, i) => r.Rank == i + 1).All(x => x) && (women.Count == 0 || women[0].Rank == 1),
                $"Süzgeç + kadınlar: {women.Count} satır, Sıra yeniden 1'den.");
            Vm.GenderFilter = 0;
        }
        Vm.StatusFilter = 0;
        Vm.SelectedRace = Vm.Races.First();
        RefreshFilter();
        Renumber();

        // ---- 6) Resmi sonuçlar değişmedi
        var sample = Vm.Rows.Where(r => r.R.GunTime is not null).Take(300).ToList();
        Ok(sample.All(r => engine.GetResult(r.A.Id) is { } res && res.GunTime == r.R.GunTime && res.MatTime == r.R.MatTime),
            $"Gun / Mat Time motorla aynı ({sample.Count} sporcu); Sıra yalnızca görünüm.");

        // Görüntü: tüm sporcular, Mat Time sıralaması (tablo çizilene kadar beklenir).
        SortCombo.SelectedIndex = 2;
        Renumber();
        Pump();
        await Task.Delay(800);
        Pump();
        var shown = VisibleRows();
        Ok(shown.Count > 0 && shown[0].Rank == 1 && AthleteGrid.Items.Count == shown.Count,
            $"Görüntü öncesi tablo: {AthleteGrid.Items.Count} satır, sıralama \"{SortCombo.SelectedItem}\", ilk satır Sıra {shown.FirstOrDefault()?.Rank}.");
        SaveWindowImage(this, Path.Combine(outDir, "r27-sonuclar.png"));
        return report.ToString();
    }
}
