using System.IO;
using System.Text;
using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r95, --demo ile): MANUEL DERECE GİRİŞİ — gerçek kullanıcı adımları pencerenin kendisinde: göğüs no ile sporcu bulunur; START, ara
    /// noktalar ve FINISH (gerçek chip ölçümleri dahil) Saat / Dakika / Saniye kutularında mevcut dereceyle dolu ve doğrudan düzenlenebilir ("Düzelt…"
    /// düğmesi yok); FINISH değişince ara dereceler otomatik yeniden hesaplanır (turuncu); yetkili onayı olmadan kayıt yok; Kaydet tek işlem; Gun Time
    /// güncellenir; ham chip kayıtları değişmez; Geri Al (onay penceresi) eski hale döndürür; ortak START / FINISH mesafesinde satırlar "START" 0 m ve
    /// "FINISH" mesafe metresiyle (fiziksel nokta adı ayrı). Yalnızca SİMÜLASYON.
    /// </summary>
    public async Task<string> RunRevision95DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => Vm.Races.Any(c => c.IsRace) && Vm.Rows.Count > 0, 15000);
        var engine = rt.Engine;
        // Ham okuma sayısı karşılaştırılacağı için simülasyon okumaları önce durdurulur ve diske yazdırılır (yoksa sayı akış yüzünden artar).
        await WaitFor(() => engine.Athletes.Count(a => engine.GetResult(a.Id)?.GunTime is not null) >= 20, 60000);
        await rt.DisconnectAllAsync();
        await rt.FlushAsync(TimeSpan.FromSeconds(10));
        rt.RecalculateNow();
        await Task.Delay(500);
        ManualSheet? sheet = null;
        await WaitFor(() =>
        {
            foreach (var a in engine.Athletes)
            {
                var r = engine.GetResult(a.Id);
                if (r?.GunTime is null || r.CourseTimes is not { Length: >= 3 } ct || ct.Any(t => t is null)) continue;
                var sh = rt.GetManualSheet(a.Bib, out _);
                if (sh is null || sh.Rows.Any(x => x.Source != PassSource.Real || ManualDegreePlanner.LockReason(sh, x) is not null)) continue;
                if (!sh.Rows.Any(x => x.Role == PointKind.Checkpoint)) continue;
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
        int finishIdx = sheet.Rows.Count - 1;
        long raw = rt.Db.StreamTagReads((_, _, _) => { });
        var before = engine.GetResult(id)!;

        // 1) Göğüs no ile bulunur; bütün satırlar düzenlenebilir, kutular mevcut dereceyle (tam saniye) dolu; varsayılan Gun Time.
        var mw = OpsWindows.ShowManualEntry(this, bib)!;
        Pump();
        await Task.Delay(300);
        Ok(mw.SheetForDiagnostics?.Athlete.Id == id, $"Göğüs no #{bib} ile sporcu bulundu ({sheet.Race.Name}, {sheet.Rows.Count} nokta).");
        Ok(mw.DegreeHeaderForDiagnostics == "Derece (Gun Time)", "Varsayılan derece referansı Gun Time.");
        Ok(mw.EditableRowsForDiagnostics == sheet.Rows.Count,
            $"START, ara noktalar ve FINISH (hepsi gerçek chip) doğrudan düzenlenebilir: {mw.EditableRowsForDiagnostics} / {sheet.Rows.Count} satır; ayrı \"Düzelt…\" düğmesi yok.");
        Ok(FindAll<System.Windows.Controls.Button>(mw).All(b => !Equals(b.Content, "Düzelt…")), "Pencerede \"Düzelt…\" düğmesi bulunmuyor.");
        bool prefilled = Enumerable.Range(0, sheet.Rows.Count).All(i => mw.RowStateForDiagnostics(i).Value == RaceDegree.WholeSeconds(sheet.Rows[i].GunDegree!.Value));
        Ok(prefilled, "Kutular mevcut Gun derecesiyle (tam saniye) dolu; salise / milisaniye kutusu yok.");
        var box = mw.DegreeBoxesForDiagnostics(sheet.Rows[finishIdx].Point.Id)!;
        Ok(box.PartBoxes.Count == 3, "Saat / Dakika / Saniye: üç kutu (ortak DegreeBoxes).");
        SaveWindowImage(mw, Path.Combine(outDir, "r95-yuklendi.png"));

        // 2) FINISH +60 sn → ara noktalar otomatik yeniden hesaplanır, değişenler turuncu; kaydedilmedi.
        var newFinishDegree = RaceDegree.WholeSeconds(sheet.Rows[finishIdx].GunDegree!.Value) + TimeSpan.FromSeconds(60);
        mw.TypeRowForDiagnostics(finishIdx, newFinishDegree);
        Pump();
        var fin = mw.RowStateForDiagnostics(finishIdx);
        Ok(fin.Edited && fin.Orange && fin.Value == newFinishDegree, $"FINISH {RaceDegree.Text(newFinishDegree)} yazıldı: turuncu, fark {fin.Diff}.");
        var tpIdx = Enumerable.Range(0, sheet.Rows.Count).Where(i => sheet.Rows[i].Role == PointKind.Checkpoint).ToList();
        bool autoOrange = tpIdx.All(i => mw.RowStateForDiagnostics(i) is { Orange: true, Edited: false });
        // Derece metni tek biçimde (RaceDegree.Text): "00:21:29.389" — çift kesir eki ("…389.38") olmamalı.
        bool cleanText = tpIdx.All(i => !System.Text.RegularExpressions.Regex.IsMatch(mw.NotesForDiagnostics[i], @"\d\.\d+\.\d"));
        Ok(autoOrange && cleanText && tpIdx.All(i => mw.NotesForDiagnostics[i].StartsWith("Otomatik yeniden hesaplandı", StringComparison.Ordinal)),
            $"{tpIdx.Count} ara derece otomatik yeniden hesaplandı (turuncu): {mw.NotesForDiagnostics[tpIdx[0]]}");
        var start = mw.RowStateForDiagnostics(0);
        Ok(!start.Orange && !start.Edited, "START (referans) değişmedi.");
        Ok(engine.GetResult(id)!.GunTime == before.GunTime && rt.Db.GetManualEntries().All(m => m.Bib != bib), "Önizleme hiçbir şey yazmadı.");

        // 3) Yetkili onayı olmadan ölçüm değişmez; onayla tek işlemde kaydedilir.
        mw.SetFormForDiagnostics("Fotofiniş", "Tanılama: Revizyon 95", true);
        var denied = mw.Save();
        Ok(denied is { Saved: false } && engine.GetResult(id)!.GunTime == before.GunTime, "Yetkili onayı olmadan kaydedilmedi: " + denied?.Message);
        mw.TypeRowForDiagnostics(finishIdx, newFinishDegree);
        Pump();
        mw.SetFormForDiagnostics("Fotofiniş", "Tanılama: Revizyon 95", true, "Başhakem");
        var saved = mw.Save();
        var after = engine.GetResult(id)!;
        Ok(saved is { Saved: true } && after.GunTime == newFinishDegree, $"Kaydet: Gun Time {TimeFormat.Duration(after.GunTime)} (önce {TimeFormat.Duration(before.GunTime)}). {saved?.Message}");
        var ops = rt.Db.GetManualEntries().Where(m => m.Bib == bib && !m.Cancelled).Select(m => m.OperationId).Distinct().ToList();
        Ok(ops.Count == 1, $"Bütün değişiklikler tek işlemde (işlem #{ops.FirstOrDefault()}).");
        Ok(rt.Db.StreamTagReads((_, _, _) => { }) == raw, $"Ham chip kayıtları değişmedi ({raw:N0}).");
        Pump();
        Ok(mw.RowStateForDiagnostics(finishIdx).Value == newFinishDegree && !mw.RowStateForDiagnostics(finishIdx).Edited,
            "Kayıttan sonra pencere yeniden yüklendi; FINISH kutusu yeni dereceyi gösteriyor.");
        SaveWindowImage(mw, Path.Combine(outDir, "r95-kaydedildi.png"));

        // 4) Geri Al (ortak onay penceresi, Evet).
        UndoConfirm.AutoAnswer = (_, _) => true;
        try
        {
            mw.UndoForDiagnostics();
        }
        finally
        {
            UndoConfirm.AutoAnswer = null;
        }
        var undone = engine.GetResult(id)!;
        Ok(undone.GunTime == before.GunTime && undone.FinishTime == before.FinishTime, $"Geri Al: Gun Time yeniden {TimeFormat.Duration(undone.GunTime)} (chip milisaniyesiyle).");
        mw.Close();

        // 5) Ortak START / FINISH mesafesi: mantıksal adlar ve metreler.
        var main = rt.MainFinish!;
        var race = rt.SaveRace(new Race(0, "R95 Ortak 10K", 0, 10000, 1, null, 600));
        rt.SaveCourse(race.Id, [new CourseEditItem(0, "R95 4K", PointKind.Checkpoint, 4000), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 10000)]);
        rt.SetSharedStartFinish(race.Id, true);
        rt.SetGun(race.Id, gun, "tanılama");
        string sbib = "R95" + DateTime.Now.ToString("HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        rt.SaveAthlete(new Athlete(0, sbib, "", "Tanılama", "Ortak", race.Id, "TUR", "", "E", "30-34", null));
        var sw = OpsWindows.ShowManualEntry(this, sbib)!;
        Pump();
        await Task.Delay(300);
        var labels = sw.LabelsForDiagnostics;
        Ok(labels.Count == 3 && labels[0].Name == "START" && labels[0].Sub.Contains("0 m", StringComparison.Ordinal) && labels[0].Sub.Contains("nokta " + main.Name, StringComparison.Ordinal),
            $"Ortak halı START satırı: \"{labels[0].Name}\" · {labels[0].Sub}");
        Ok(labels.Count == 3 && labels[2].Name == "FINISH" && labels[2].Sub.Contains(MetreInput.Display(10000), StringComparison.Ordinal),
            $"Ortak halı FINISH satırı: \"{labels[^1].Name}\" · {labels[^1].Sub}");
        Ok(sw.EditableRowsForDiagnostics == 3, "Ortak halıda START ve FINISH satırları kilitli değil.");
        SaveWindowImage(sw, Path.Combine(outDir, "r95-ortak-hali.png"));
        sw.Close();
        return report.ToString();
    }
}
