using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r78, --demo ile): TÜM MANUEL DERECELERİN DÜZENLENMESİ. Bitirmiş bir simülasyon sporcusunun Manuel Derece Ekle penceresi:
    /// altı sütun (Kontrol Noktası, Mesafe, Mevcut Derece, Yeni Derece, Fark, Kaynak), bütün satırlarda Saat / Dakika / Saniye kutuları mevcut
    /// dereceyle dolu, FINISH değişince ara dereceler etap oranıyla (turuncu), tek ara nokta elle (Manuel, sabit referans), yetkili onayı,
    /// tek atomik kayıt, Gun Time / sıralama güncellemesi, Vazgeç, tek Geri Al, Kaydet / Vazgeç düğmelerinin küçük pencerede görünmesi ve ham chip
    /// okumalarının korunması. Yalnızca SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision78DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => Vm.Races.Any(c => c.IsRace) && Vm.Rows.Count > 0, 15000);
        var engine = rt.Engine;
        // Bitirmiş, bütün parkur noktalarında geçişi olan, kilitli satırı olmayan sporcu (çok turlu / ortak halı mesafesi hariç).
        ManualSheet? sheet = null;
        await WaitFor(() =>
        {
            foreach (var a in engine.Athletes)
            {
                var r = engine.GetResult(a.Id);
                if (r?.GunTime is null || r.CourseTimes is not { Length: >= 3 } ct || ct.Any(t => t is null)) continue;
                var sh = rt.GetManualSheet(a.Bib, out _);
                if (sh is null || sh.Rows.Count < 3 || sh.Rows.Any(x => x.Source != PassSource.Real || ManualDegreePlanner.LockReason(sh, x) is not null)) continue;
                if (sh.Rows.Count(x => x.Role == PointKind.Checkpoint) == 0) continue;
                sheet = sh;
                return true;
            }
            return false;
        }, 60000);
        if (sheet is null)
        {
            Ok(false, "Bütün noktalarda gerçek geçişi olan bitirmiş sporcu bulunamadı.");
            return report.ToString();
        }
        string bib = sheet.Athlete.Bib;
        int id = sheet.Athlete.Id;
        var gun = sheet.OfficialStart!.Value;
        var original = sheet.Rows.Select(r => r.Time!.Value).ToList();
        int finishIdx = sheet.Rows.Count - 1;
        long rawBefore = rt.Db.StreamTagReads((_, _, _) => { });
        Ok(true, $"Sporcu #{bib} ({sheet.Race.Name}); {sheet.Rows.Count} nokta, hepsi gerçek chip; Gun Time {TimeFormat.Duration(engine.GetResult(id)!.GunTime)}.");

        // ---- 1) Pencere: altı sütun, bütün satırlar düzenlenebilir, mevcut dereceler kutularda
        var w = new ManualDegreeWindow(this, rt, bib) { Modeless = true };
        w.Show();
        await WaitFor(() => w.IsLoaded, 5000);
        Pump();
        Ok(w.Grid.Columns.Select(c => c.Header?.ToString()).SequenceEqual(["KONTROL NOKTASI", "MESAFE", "MEVCUT DERECE", "YENİ DERECE (SAAT : DAKİKA : SANİYE)", "FARK", "KAYNAK"]),
            "Sütunlar: Kontrol Noktası, Mesafe, Mevcut Derece, Yeni Derece (Saat : Dakika : Saniye), Fark, Kaynak.");
        var compact = FindAll<CompactDegreeBoxes>(w.Grid).Where(b => b.IsVisible).ToList();
        Ok(w.Items.All(i => i.Editable && !i.Locked) && compact.Count == w.Items.Count,
            $"START, bütün ara noktalar ve FINISH düzenlenebilir: {compact.Count} / {w.Items.Count} satırda Saat / Dakika / Saniye kutuları (chip satırları dahil).");
        bool prefilled = w.Items.All(i => i.Degree == RaceDegree.WholeSeconds(original[i.Index] - gun) && i.Current == RaceDegree.Text(original[i.Index] - gun));
        Ok(prefilled && w.Items.All(i => i.Diff.Length == 0 && i.Source == "Chip"),
            "Mevcut dereceler kutulara geldi (tam saniye); Mevcut Derece sütunu milisaniyesiyle salt okunur: " + string.Join(" · ", w.Items.Select(i => $"{i.Point} {i.Current}")));
        Ok(w.FinishBox.Value == RaceDegree.WholeSeconds(original[finishIdx] - gun), $"Üstteki FINISH kutusu mevcut dereceyle dolu ({w.FinishBox.DegreeText}).");

        // ---- 2) Kaydet / Vazgeç düğmeleri en küçük pencere boyutunda da tamamen görünür
        w.Width = w.MinWidth;
        w.Height = w.MinHeight;
        Pump();
        await Task.Delay(200);
        Pump();
        bool InsideWindow(Button b)
        {
            if (!b.IsVisible || w.Content is not FrameworkElement root) return false;
            var p = b.TransformToAncestor(root).Transform(new Point(0, 0));
            return p.Y >= 0 && p.X >= 0 && p.Y + b.ActualHeight <= root.ActualHeight + 0.5 && p.X + b.ActualWidth <= root.ActualWidth + 0.5;
        }
        Ok(InsideWindow(w.SaveButton) && InsideWindow(w.CancelButton),
            $"En küçük boyutta ({w.ActualWidth:0}×{w.ActualHeight:0}) Kaydet ve Vazgeç düğmeleri pencere içinde tamamen görünür.");
        var work = SystemParameters.WorkArea;
        Ok(w.Height <= work.Height && w.MinHeight <= work.Height, $"Pencere çalışma alanına sığıyor (yükseklik {w.Height:0} ≤ {work.Height:0}).");
        w.Width = Math.Min(1020, work.Width - 40);
        w.Height = Math.Min(720, work.Height - 40);
        Pump();

        // ---- 3) FINISH değişince bütün ara dereceler etap oranıyla yeniden hesaplanır
        var oldS = original[0];
        var oldF = original[finishIdx];
        var newFDegree = RaceDegree.WholeSeconds(oldF - gun) - TimeSpan.FromSeconds(90);
        var newF = gun + newFDegree;
        w.FinishBox.SetParts(((int)newFDegree.TotalHours).ToString(), newFDegree.Minutes.ToString(), newFDegree.Seconds.ToString());
        Pump();
        var plan = w.Plan!;
        bool formula = true;
        for (int i = 1; i < finishIdx; i++)
        {
            long expected = oldS.Ticks + (long)Math.Round((newF.Ticks - oldS.Ticks) * ((double)(original[i].Ticks - oldS.Ticks) / (oldF.Ticks - oldS.Ticks)));
            formula &= plan.Rows[i].Time!.Value.Ticks == expected && plan.Rows[i].Source == DegreeSource.Estimated && w.Items[i].Estimated;
        }
        Ok(!plan.HasErrors && plan.Rows[finishIdx] is { Source: DegreeSource.Manual } && plan.Rows[finishIdx].Time == newF && plan.Rows[0].Time == oldS && formula,
            $"FINISH −00:01:30 → START değişmedi, {finishIdx - 1} ara derece yeni = START + (eski − START) · (yeni F − START) / (eski F − START) ile yeniden hesaplandı (turuncu).");
        Ok(w.Items[finishIdx].Diff.StartsWith('−') && w.Items[finishIdx].Source == "Manuel" && w.Items.Skip(1).Take(finishIdx - 1).All(i => i.Source == "Tahmini (otomatik)" && i.Diff.Length > 0),
            $"Fark ve Kaynak sütunları: FINISH {w.Items[finishIdx].Diff} (Manuel), ara noktalar Tahmini (otomatik).");

        // ---- 4) Tek ara nokta elle: Manuel + sabit referans; diğerleri referanslar arasında
        var cpItem = w.Items[1];
        var cpBox = compact.FirstOrDefault(b => ReferenceEquals(b.DataContext, cpItem));
        var cpDegree = RaceDegree.WholeSeconds(plan.Rows[1].Time!.Value - gun) + TimeSpan.FromSeconds(20);
        cpBox?.SetParts(((int)cpDegree.TotalHours).ToString(), cpDegree.Minutes.ToString(), cpDegree.Seconds.ToString());
        Pump();
        var plan2 = w.Plan!;
        Ok(cpBox is not null && plan2.Rows[1] is { Source: DegreeSource.Manual } p1 && p1.Time == gun + cpDegree && plan2.Rows[finishIdx].Time == newF && !plan2.HasErrors,
            $"Ara nokta ({cpItem.Point}) tablodaki kutudan değiştirildi → Manuel, sabit referans; FINISH korunur.");
        if (finishIdx > 2)
        {
            var c1 = gun + cpDegree;
            long expected = c1.Ticks + (long)Math.Round((newF.Ticks - c1.Ticks) * ((double)(original[2].Ticks - original[1].Ticks) / (oldF.Ticks - original[1].Ticks)));
            Ok(plan2.Rows[2].Time!.Value.Ticks == expected && plan2.Rows[2].Source == DegreeSource.Estimated,
                $"Sonraki ara nokta ({plan2.Rows[2].Name}) elle değiştirilen nokta ile FINISH arasında yeniden hesaplandı.");
        }
        SaveWindowImage(w, Path.Combine(outDir, "r78-01-manuel-derece-ekle.png"));

        // ---- 5) Yetkili onayı zorunlu; Kaydet tek atomik işlem
        int undoBefore = rt.Db.GetUndoHistory().Count;
        w.ReasonBox.Text = "Tanılama: fotofiniş kaydı";
        w.AcceptWarnings.IsChecked = true;
        var noApprover = w.Save();
        Ok(noApprover is { Saved: false } && rt.Db.GetUndoHistory().Count == undoBefore && w.IsVisible,
            "Mevcut chip ölçümü değişiyor: yetkili onayı olmadan Kaydet reddedildi, hiçbir şey yazılmadı: " + noApprover?.Message);
        w.ApproverBox.Text = "Tanılama hakemi";
        int changes = w.Plan!.Changes.Count();
        var saved = w.Save();
        Pump();
        IReadOnlyList<Timing.Storage.ManualEntryRecord> stored = saved is { Saved: true } ? rt.Db.GetManualEntriesOf(saved.OperationId) : [];
        var res = engine.GetResult(id);
        Ok(saved is { Saved: true } && !w.IsVisible && stored.Count == changes && rt.Db.GetUndoHistory().Count == undoBefore + 1,
            $"Kaydet: {changes} derece tek işlemde (#{saved?.OperationId}), tek geri alma kaydı. {saved?.Message}");
        Ok(res?.GunTime == newF - gun && res.CourseManual is { } cm && cm[finishIdx] && cm[1] && !cm[0] && engine.GetOfficialStart(id) == gun,
            $"Gun Time {TimeFormat.Duration(res?.GunTime)} güncellendi; değişen dereceler sonuçta manuel (gerçek geçiş / kanıt değil), START gerçek; resmi start değişmedi.");
        Ok(stored.Count(m => m.InputMode == (int)ManualInputMode.Recalculated) == changes - 2 && stored.All(m => m.Kind == Timing.Storage.ManualEntryKind.Correction),
            $"Ayrı düzeltme kayıtları: {stored.Count(m => m.InputMode == (int)ManualInputMode.GunDegree)} manuel, {stored.Count(m => m.InputMode == (int)ManualInputMode.Recalculated)} otomatik.");
        Ok(engine.GetCrossings(id).Any(c => c.PointId == sheet.Rows[finishIdx].Point.Id && c.RealReads > 0 && c.First == oldF),
            "Gerçek FINISH chip geçişi motorda aynen duruyor (ham kayıt değişmedi; sonuç düzeltme kaydını kullanır).");

        // ---- 6) Vazgeç: hiçbir şey kaydedilmez
        var w2 = new ManualDegreeWindow(this, rt, bib) { Modeless = true };
        w2.Show();
        await WaitFor(() => w2.IsLoaded, 5000);
        Pump();
        Ok(w2.Items.Skip(2).Take(finishIdx - 2).All(i => i.Source == "Otomatik (kayıtlı)") && w2.Items[1].Source == "Düzeltilmiş (yetkili)"
           && w2.Items[finishIdx].Source == "Düzeltilmiş (yetkili)" && w2.Items[0].Source == "Chip",
            $"Yeniden açılan pencerede kaynaklar ayrı: START Chip, {w2.Items[1].Point} ve FINISH Düzeltilmiş (yetkili, elle), diğer ara noktalar Otomatik (kayıtlı).");
        w2.FinishBox.SetParts("0", "1", "0");
        Pump();
        int undoMid = rt.Db.GetUndoHistory().Count;
        w2.CancelButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        w2.Close();
        Pump();
        Ok(rt.Db.GetUndoHistory().Count == undoMid && engine.GetResult(id)?.GunTime == newF - gun, "Vazgeç: değiştirilen FINISH kaydedilmedi; sonuç aynı.");

        // ---- 7) Geri Al: bütün dereceler tek seferde önceki durumuna döner
        Vm.RefreshUndo();
        Pump();
        UndoConfirm.AutoAnswer = (_, _) => true;   // Revizyon 80: onay penceresi "Evet, Geri Al" (pencere --r80'de sınanır)
        UndoButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        UndoConfirm.AutoAnswer = null;
        Pump();
        var back = rt.GetManualSheet(bib, out _)!;
        Ok(back.Rows.Select(r => r.Time!.Value).SequenceEqual(original) && back.Rows.All(r => r.Source == PassSource.Real) && engine.GetResult(id)?.GunTime == oldF - gun,
            "Geri Al: bütün dereceler tek seferde gerçek chip değerlerine (milisaniyesiyle) döndü. " + LastUndoMessage);
        long rawAfter = rt.Db.StreamTagReads((_, _, _) => { });
        Ok(rawAfter >= rawBefore, $"Ham chip okumaları silinmedi / değişmedi (önce {rawBefore}, sonra {rawAfter}; simülasyon okumaları sürüyor).");
        return report.ToString();
    }
}
