using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Timing.App;
using Timing.App.Manual;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r57, --demo ile): "NOKTALAR VE GEÇİŞ SÜRELERİ" sütunu. Her mesafe seçilince başlık kutucukları = mesafenin parkuru
    /// (boş sütun yok), satır kutucukları başlıkla aynı hizada ve genişlikte, satır yüksekliği artmadı, geçilmemiş --:--:--; Tüm
    /// Sporcular'da farklı parkurlar mesafeye göre gruplanır (grup başlığı kendi noktalarıyla hizalı, satırlar kendi grubunda), dikey
    /// kaydırmada sütun başlığı en üstteki grubun noktalarına geçer; sanallaştırma sürer; canlı okuma ve manuel derece kutucuğa
    /// anında yansır; Gun / Mat / F.Lap değerleri değişmez. Simülasyon yarışı; reader'a bağlanılmaz.
    /// </summary>
    public async Task<string> RunRevision57DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        void Info(string text) => report.AppendLine("[BİLGİ] " + text);
        try
        {
            await RunRevision57Core(outDir, Ok, Info);
        }
        catch (Exception ex)
        {
            Ok(false, "Tanılama istisnası: " + ex);
        }
        Select57(RaceCard.AllId);
        return report.ToString();
    }

    private void Select57(int id)
    {
        Vm.SelectedRace = Vm.Races.First(c => c.Id == id);
        RefreshFilter();
        Pump();
        AthleteGrid.UpdateLayout();
        // Sütun sanallaştırması: kutucukları ölçmek için sütun görünür alana kaydırılır.
        if (_passesColumn is not null && _view is { Count: > 0 } v) AthleteGrid.ScrollIntoView(v.GetItemAt(0), _passesColumn);
        Pump();
        AthleteGrid.UpdateLayout();
        Pump();
    }

    private async Task RunRevision57Core(string outDir, Action<bool, string> Ok, Action<string> Info)
    {
        await WaitFor(() => IsVisible && Rt is not null && Vm.Rows.Count > 0, 20000);
        await WaitFor(() => Vm.Rows.Count(r => r.PassedCount >= 2) > 20, 30000);
        Pump();
        var rt = Rt!;
        var head = PassesHeaderForDiagnostics!;
        var passes = AthleteGrid.Columns.Single(c => c.SortMemberPath == ColumnDef.PassesKey);

        static List<Border> CellBoxes(DependencyObject root) => [.. FindAll<Border>(root).Where(b => b.DataContext is PassCell && b.Width == PassBoxWidth)];
        static List<Border> HeadBoxes(DependencyObject root) => [.. FindAll<Border>(root).Where(b => b.DataContext is PassSlot && b.Width == PassBoxWidth)];
        double X(FrameworkElement e) => e.TranslatePoint(new Point(0, 0), AthleteGrid).X;
        List<DataGridRow> RealizedRows() => [.. FindAll<DataGridRow>(AthleteGrid).Where(r => r.IsVisible && r.Item is AthleteRow)];
        void Select(int id) => Select57(id);

        // ---- 1) Başlık metni
        Ok(head.ToString() == Loc.T("Col.Passes") && Loc.T("Col.Passes") == (Loc.Instance.Language == "en" ? "CHECKPOINTS AND SPLIT TIMES" : "NOKTALAR VE GEÇİŞ SÜRELERİ")
           && ReferenceEquals(passes.Header, head) && !AthleteGrid.Columns.Any(c => c.SortMemberPath.StartsWith("Split", StringComparison.Ordinal)),
            $"Ana sütun başlığı \"{head}\" (tek sütun; nokta başına ayrı DataGrid sütunu yok).");
        var flap = AthleteGrid.Columns.Single(c => c.SortMemberPath == ColumnDef.FirstLapKey);
        Ok(passes.DisplayIndex == flap.DisplayIndex + 1, $"Sütun F.Lap'tan hemen sonra (sıra {passes.DisplayIndex}).");

        // ---- 2) Her mesafe: başlık = parkur, satırlar hizalı, boş sütun yok, satır yüksekliği aynı
        var gunBefore = Vm.Rows.ToDictionary(r => r.A.Id, r => (r.GunTime, r.MatTime, r.FirstLap));
        foreach (var race in rt.Engine.Races.Where(r => Vm.Rows.Any(x => x.A.RaceId == r.Id)).ToList())
        {
            Select(race.Id);
            var layout = AthleteRow.Layouts[race.Id];
            var slots = rt.Engine.GetCourseSlots(race.Id);
            var hb = HeadBoxes(head);
            Ok(!PassesGrouped && head.Slots.Count == slots.Count && head.Slots.Select(s => s.PointId).SequenceEqual(slots.Select(s => s.Point.Id))
               && hb.Count == slots.Count && hb.Select(b => ((PassSlot)b.DataContext).Name).SequenceEqual(layout.Select(l => l.Name)),
                $"{race.Name}: başlık kutucukları parkurdan ({slots.Count}): {string.Join(" | ", hb.Select(b => ((PassSlot)b.DataContext).Name))}.");
            Ok(passes.ActualWidth >= hb.Count * PassBoxWidth && passes.ActualWidth <= Math.Max(hb.Count * PassBoxWidth + 40, head.TitleWidth() + 40),
                $"{race.Name}: sütun genişliği {passes.ActualWidth:0} px = {hb.Count} kutucuk (gereksiz boş sütun yok).");
            var rows = RealizedRows();
            var bad = new List<string>();
            int compared = 0;
            foreach (var dg in rows.Take(25))
            {
                var row = (AthleteRow)dg.Item;
                var cb = passes.GetCellContent(dg) is { } content ? CellBoxes(content) : [];
                var texts = cb.Select(b => FindAll<TextBlock>(b).FirstOrDefault()?.Text ?? "").ToList();
                bool aligned = cb.Count == hb.Count && cb.Zip(hb).All(p => Math.Abs(X(p.First) - X(p.Second)) < 0.6 && Math.Abs(p.First.ActualWidth - p.Second.ActualWidth) < 0.6);
                bool values = texts.SequenceEqual(row.Passes.Select(p => p.Text));
                if (!aligned || !values) bad.Add($"{row.Bib}: {cb.Count} kutucuk, hizalı {aligned}, değer {values}");
                compared++;
            }
            Ok(compared > 0 && bad.Count == 0, $"{race.Name}: {compared} görünür satırda kutucuk sayısı, konum ve genişlik başlıkla aynı; değerler satırın geçişleri" + (bad.Count > 0 ? " — " + string.Join("; ", bad.Take(3)) : "."));
            var notPassed = rows.Select(r => (AthleteRow)r.Item).FirstOrDefault(r => r.Passes.Any(p => !p.Passed && !p.Estimated));
            if (notPassed is not null)
            {
                Ok(notPassed.Passes.Where(p => !p.Passed && !p.Estimated).All(p => p.Text == AthleteRow.NotPassed && ReferenceEquals(p.Brush, Theme.Brush("MutedBrush"))),
                    $"{race.Name}: geçilmemiş nokta soluk {AthleteRow.NotPassed} (No {notPassed.Bib}: {notPassed.PassesText}).");
            }
            // Satır yüksekliği: sütun gizlenince ölçülen yükseklikle aynı (kutucuklar satırı büyütmüyor).
            if (rows.FirstOrDefault() is { } sample)
            {
                double with = sample.ActualHeight;
                double box = passes.GetCellContent(sample) is { } sc ? CellBoxes(sc).FirstOrDefault()?.ActualHeight ?? 0 : 0;
                passes.Visibility = Visibility.Collapsed;
                Pump();
                AthleteGrid.UpdateLayout();
                double without = RealizedRows().FirstOrDefault()?.ActualHeight ?? 0;
                passes.Visibility = Visibility.Visible;
                Pump();
                AthleteGrid.UpdateLayout();
                Ok(Math.Abs(with - without) < 0.6 && box > 0 && box < with,
                    $"{race.Name}: satır yüksekliği {with:0.#} px (sütunsuz {without:0.#} px); kutucuk {box:0.#} px satırın içinde.");
            }
        }
        SaveFullImage(this, Path.Combine(outDir, "r57-01-mesafe.png"));

        // ---- 3) Tüm Sporcular: farklı parkurlar mesafeye göre gruplanır
        Select(RaceCard.AllId);
        var signatures = Vm.Rows.Where(r => !r.A.IsUnregistered && AthleteRow.Layouts.TryGetValue(r.A.RaceId, out var l) && l.Count > 0)
            .Select(r => string.Join("|", AthleteRow.Layouts[r.A.RaceId].Select(s => s.Name))).Distinct().Count();
        Ok(PassesGrouped == signatures > 1, $"Tüm Sporcular: {signatures} farklı nokta dizisi → gruplama {(PassesGrouped ? "açık" : "kapalı")}.");
        if (PassesGrouped)
        {
            var groups = _view!.Groups!.OfType<CollectionViewGroup>().ToList();
            var wrong = groups.SelectMany(g => g.Items.OfType<AthleteRow>().Where(r => g.Name is PassGroup pg && pg.RaceId != 0 && r.A.RaceId != pg.RaceId)).Take(3).ToList();
            var order = rt.Engine.Races.Select(r => r.Id).ToList();
            var groupRaces = groups.Select(g => ((PassGroup)g.Name).RaceId).Where(id => id != 0).ToList();
            Ok(wrong.Count == 0 && groupRaces.SequenceEqual(order.Where(groupRaces.Contains)),
                $"Gruplar mesafe sırasıyla ({string.Join(", ", groups.Select(g => $"{g.Name} {g.ItemCount}"))}); her satır kendi mesafesinin grubunda.");
            var items = FindAll<GroupItem>(AthleteGrid).Where(g => g.IsVisible).ToList();
            int checkedGroups = 0;
            var problems = new List<string>();
            foreach (var gi in items)
            {
                if (gi.DataContext is not CollectionViewGroup { Name: PassGroup pg } || pg.Slots.Count == 0) continue;
                var ghb = HeadBoxes(gi).Where(b => UiTree.FindAncestor<DataGridRow>(b) is null).ToList();
                var firstRow = FindAll<DataGridRow>(gi).FirstOrDefault(r => r.IsVisible);
                var cb = firstRow is not null && passes.GetCellContent(firstRow) is { } content ? CellBoxes(content) : [];
                bool names = ghb.Select(b => ((PassSlot)b.DataContext).PointId).SequenceEqual(pg.Slots.Select(s => s.PointId));
                bool aligned = cb.Count == ghb.Count && cb.Zip(ghb).All(p => Math.Abs(X(p.First) - X(p.Second)) < 0.6);
                // Sütun başlığı bu grubun noktalarını gösteriyorsa onun kutucukları da satırlarla aynı hizada olmalı.
                if (ReferenceEquals(head.Slots, pg.Slots))
                {
                    var top = HeadBoxes(head);
                    aligned &= top.Count == cb.Count && cb.Zip(top).All(p => Math.Abs(X(p.First) - X(p.Second)) < 0.6);
                }
                if (!names || !aligned) problems.Add($"{pg.Title}: adlar {names}, hiza {aligned} ({ghb.Count}/{cb.Count})");
                checkedGroups++;
            }
            Ok(checkedGroups > 0 && problems.Count == 0, $"{checkedGroups} görünür grup başlığı kendi nokta kutucuklarıyla; grup başlığı, sütun başlığı ve satırlar aynı hizada" + (problems.Count > 0 ? ": " + string.Join("; ", problems) : "."));
            Ok(head.Slots.Count > 0 && groups.First().Name is PassGroup first && head.RaceName == first.Title && ReferenceEquals(head.Slots, first.Slots),
                $"En üstte: sütun başlığı ilk grubun noktaları ({head.RaceName}: {string.Join(" | ", head.Slots.Select(s => s.Name))}).");
            SaveFullImage(this, Path.Combine(outDir, "r57-02-tum-sporcular.png"));
            // Dikey kaydırma: son grubun ortasına inilince başlık o grubun noktalarına geçer.
            var last = groups.Last(g => g.Name is PassGroup { Slots.Count: > 0 });
            var target = last.Items.OfType<AthleteRow>().ElementAt(last.ItemCount / 2);
            AthleteGrid.ScrollIntoView(target);
            Pump();
            await Task.Delay(200);
            Pump();
            Ok(head.RaceName == ((PassGroup)last.Name).Title && ReferenceEquals(head.Slots, ((PassGroup)last.Name).Slots),
                $"Aşağı kaydırınca sütun başlığı sabit kaldı ve \"{head.RaceName}\" noktalarını gösterdi: {string.Join(" | ", head.Slots.Select(s => s.Name))}.");
            SaveFullImage(this, Path.Combine(outDir, "r57-03-kaydirma.png"));
            AthleteGrid.ScrollIntoView(groups.First().Items[0]);
            Pump();
            await Task.Delay(200);
            Pump();
            Ok(head.RaceName == ((PassGroup)groups.First().Name).Title, $"Yukarı dönünce başlık yeniden \"{head.RaceName}\".");
            int realized = FindAll<DataGridRow>(AthleteGrid).Count();
            Ok(VirtualizingPanel.GetIsVirtualizing(AthleteGrid) && VirtualizingPanel.GetIsVirtualizingWhenGrouping(AthleteGrid) && realized < Math.Max(60, _view.Count / 2),
                $"Gruplamada sanallaştırma açık: {_view.Count:N0} satırdan {realized} satır nesnesi oluşturuldu.");
        }
        else
        {
            Info("Simülasyon yarışında mesafelerin nokta dizileri aynı; gruplama gerekmedi.");
        }

        // ---- 4) Yatay kaydırma: en çok noktalı mesafede içerik genişliği
        var widest = rt.Engine.Races.OrderByDescending(r => AthleteRow.Layouts.GetValueOrDefault(r.Id)?.Count ?? 0).First();
        Select(widest.Id);
        Ok(AthleteGrid.HorizontalScrollBarVisibility == ScrollBarVisibility.Auto && passes.ActualWidth >= AthleteRow.Layouts[widest.Id].Count * PassBoxWidth,
            $"{widest.Name}: {AthleteRow.Layouts[widest.Id].Count} nokta, sütun {passes.ActualWidth:0} px; tablo yatay kaydırılabilir (otomatik kaydırma çubuğu).");

        // ---- 5) Canlı güncelleme: reader'dan gelen yeni geçiş kutucuğa kendiliğinden işlenir
        var watch = RealizedRows().Select(r => (AthleteRow)r.Item).Where(r => r.R.FinishTime is null).ToDictionary(r => r.A.Id, r => r.PassedCount);
        bool live = await WaitFor(() => RealizedRows().Any(r => r.Item is AthleteRow a && watch.TryGetValue(a.A.Id, out int c) && a.PassedCount > c), 30000);
        Pump();
        var moved = RealizedRows().FirstOrDefault(r => r.Item is AthleteRow a && watch.TryGetValue(a.A.Id, out int c) && a.PassedCount > c);
        if (live && moved is not null)
        {
            var a = (AthleteRow)moved.Item;
            var texts = (passes.GetCellContent(moved) is { } mc ? CellBoxes(mc) : []).Select(b => FindAll<TextBlock>(b).First().Text).ToList();
            Ok(texts.SequenceEqual(a.Passes.Select(p => p.Text)), $"Canlı: No {a.Bib} yeni geçişi kutucuğa işlendi ({a.PassesText}).");
        }
        else
        {
            Ok(false, "Canlı: 30 sn içinde görünür satırlarda yeni geçiş görülmedi.");
        }

        // ---- 6) Manuel derece / yetkili düzeltme kutucuğa anında yansır (mavi). Boşluk varsa manuel geçiş, yoksa bitirmiş sporcunun
        // ilk TP'sine yetkili düzeltme (simülasyon; ham okuma değişmez).
        var cand = Vm.Rows.Where(r => r.A.RaceId == widest.Id && r.R.CourseTimes is not null && r.R.CoursePasses is not null)
            .Select(r => (Row: r, Gap: Enumerable.Range(1, Math.Max(0, r.R.CoursePasses!.Length - 2))
                .FirstOrDefault(i => r.R.CoursePasses![i] is null && r.R.CourseTimes!.Take(i).Any(x => x is not null) && r.R.CourseTimes!.Skip(i + 1).Any(x => x is not null))))
            .FirstOrDefault(x => x.Gap > 0);
        var wSlots = rt.Engine.GetCourseSlots(widest.Id);
        int tp = Enumerable.Range(0, wSlots.Count).FirstOrDefault(i => wSlots[i].Role == PointKind.Checkpoint);
        var fix = cand.Row is null && tp > 0
            ? Vm.Rows.FirstOrDefault(r => r.A.RaceId == widest.Id && r.R.FinishTime is not null && r.R.CourseTimes is { } ct && ct.Length > tp && ct[tp] is not null && !(r.R.CourseManual?.Any(m => m) ?? false))
            : null;
        AthleteRow? mr = cand.Row ?? fix;
        int gap = cand.Row is not null ? cand.Gap : tp;
        if (mr is not null)
        {
            var times = mr.R.CourseTimes!;
            DateTime at = cand.Row is not null
                ? times.Take(gap).Last(x => x is not null)!.Value + (times.Skip(gap + 1).First(x => x is not null)!.Value - times.Take(gap).Last(x => x is not null)!.Value) / 2
                : times[gap]!.Value.AddSeconds(3);
            // Gun Time derecesi (resmi starttan): günün saati metni gece yarısını geçen simülasyonda tarihi kaybediyordu (kalite kapısı 23:3x).
            var gun = rt.Engine.GetOfficialStart(mr.A.Id);
            var input = gun is DateTime g0
                ? new ManualInput(wSlots[gap].Point.Id, ManualInputMode.GunDegree, RaceDegree.Text(at - g0), gap)
                : new ManualInput(wSlots[gap].Point.Id, ManualInputMode.Clock, at.ToString("HH:mm:ss"), gap);
            var res = cand.Row is not null
                ? rt.SaveManualPasses(new ManualSaveRequest(mr.Bib, [input], "R57 tanılama", "Revizyon 57 tanılama (simülasyon)", AcceptWarnings: true))
                : rt.CorrectPass(new ManualCorrectionRequest(mr.Bib, input, "R57 tanılama", "Revizyon 57 tanılama (simülasyon)", "R57 yetkili", AcceptWarnings: true));
            bool shown = await WaitFor(() => mr.Passes.Count > gap && mr.Passes[gap].Manual, 15000);
            AthleteGrid.ScrollIntoView(mr, passes);
            Pump();
            AthleteGrid.UpdateLayout();
            Pump();
            var dg = RealizedRows().FirstOrDefault(r => ReferenceEquals(r.Item, mr));
            var box = dg is not null && passes.GetCellContent(dg) is { } bc ? CellBoxes(bc).ElementAtOrDefault(gap) : null;
            var tb = box is not null ? FindAll<TextBlock>(box).First() : null;
            Ok(res.Saved && shown && tb is not null && tb.Text == mr.Passes[gap].Text && ReferenceEquals(tb.Foreground, Theme.Brush("InfoBrush")),
                $"{(cand.Row is not null ? "Manuel derece" : "Yetkili düzeltme")} No {mr.Bib} \"{wSlots[gap].Point.Name}\" kutucuğuna anında yansıdı: {tb?.Text} (mavi). {res.Message}");
        }
        else
        {
            Ok(false, "Manuel derece denemesi için uygun sporcu bulunamadı.");
        }

        // ---- 7) Hesaplar değişmedi: Gun / Mat / F.Lap yalnızca canlı akışla değişebilir; elle dokunulmayan bitirmişlerde aynı
        var finished = Vm.Rows.Where(r => r.R.FinishTime is not null && gunBefore.ContainsKey(r.A.Id) && gunBefore[r.A.Id].GunTime.Length > 0 && r.A.Id != mr?.A.Id).Take(200).ToList();
        Ok(finished.Count > 0 && finished.All(r => gunBefore[r.A.Id] == (r.GunTime, r.MatTime, r.FirstLap)),
            $"{finished.Count} bitirmiş sporcuda Gun Time, Mat Time ve F.Lap değişmedi (yalnızca görünüm değişti).");
    }
}
