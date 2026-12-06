using System.IO;
using System.Text;
using System.Windows;
using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r34): Manuel Derece Girişi ve Toplu Derece Hesaplama pencereleri. Yalnızca --demo SİMÜLASYON yarışında çalışır.
    /// En uzak ara noktanın sanal reader'ları kesilir (eksik geçiş oluşur); tek sporcuya pencereden manuel derece girilir (hatalı değer
    /// reddedilir, geçerli değer sonuca mavi işlenir); toplu hesaplama ödül kuralları ve korumayla önizlenir / uygulanır / geri alınır.
    /// Ham okumalar hiçbir adımda değişmez.
    /// </summary>
    public async Task<string> RunRevision34DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => Vm.Races.Any(c => c.IsRace) && Vm.Rows.Count > 0, 15000);
        var engine = rt.Engine;
        var cp = engine.Races.SelectMany(r => engine.GetCourseLayout(r.Id)).Where(p => p.Kind == PointKind.Checkpoint).DistinctBy(p => p.Id)
            .OrderByDescending(p => p.DistanceM).First();
        foreach (var r in rt.Readers.Where(r => r.Config.PointId == cp.Id).ToList()) await rt.DisconnectAsync(r.Config.Id);
        await WaitFor(() => rt.Assistant.MissingAt(cp, null).Count >= 8, 60000);
        await rt.DisconnectAllAsync();
        await rt.FlushAsync(TimeSpan.FromSeconds(10));
        rt.RecalculateNow();
        await Task.Delay(1000);
        Pump();
        var missing = rt.Assistant.MissingAt(cp, null);
        Ok(missing.Count > 0, $"Kesinti benzetimi: \"{cp.Name}\" noktasında okunmayan {missing.Count} sporcu.");
        if (missing.Count == 0) return report.ToString();
        long raw = rt.Db.StreamTagReads((_, _, _) => { });

        // ---- 1) Manuel Derece Girişi: sporcunun kendi parkuru satır satır
        var (athlete, race) = missing[0];
        var layout = engine.GetCourseSlots(race.Id);
        int idx = layout.ToList().FindIndex(s => s.Point.Id == cp.Id);
        ShowManualTime(athlete.Bib);
        var mw = OpsWindows.ShowManualEntry(this, athlete.Bib)!;
        Pump();
        await Task.Delay(300);
        Ok(mw.SheetForDiagnostics?.Athlete.Id == athlete.Id && mw.RowCountForDiagnostics == layout.Count,
            $"#{athlete.Bib} ({race.Name}): Enter ile yüklendi; parkurun {layout.Count} noktası satır satır (açılır liste yok).");
        Ok(mw.ResizeMode == ResizeMode.CanResize && mw.SheetForDiagnostics!.Rows.All(r => layout.Any(l => l.Point.Id == r.Point.Id)),
            "Pencere boyutlandırılabilir; yalnızca sporcunun kendi parkurundaki noktalar.");
        Ok(mw.SheetForDiagnostics!.Rows.Where(r => r.Source == PassSource.Real).All(r => !r.CanEnter) && mw.SheetForDiagnostics.Rows[idx].CanEnter,
            $"Gerçek ölçümler kilitli; eksik \"{cp.Name}\" satırı düzenlenebilir ({mw.EditableRowsForDiagnostics} düzenlenebilir satır).");
        SaveWindowImage(mw, Path.Combine(outDir, "r34-manuel-yuklendi.png"));

        var slots = rt.RealSlotsOf(athlete);
        var prev = slots.Take(idx).LastOrDefault(s => s.Real is not null);
        var next = slots.Skip(idx + 1).FirstOrDefault(s => s.Real is not null);
        var gun = engine.GetOfficialStart(athlete.Id)!.Value;
        // Hatalı: önceki noktadan erken → kaydedilmez. Revizyon 49: tanılama duvar saatine bağlıydı — simülasyon (400 kat hız) gece yarısını
        // geçince saat kutusuna yazılan "00:44" yarış gününe yerleşip "starttan önce" kuralına takılıyordu (saat girişi tasarım gereği yarış günüdür,
        // gün tahmin edilmez). Gün değiştiyse aynı değer Gun derecesiyle girilir; aynı gündeyse saat kutusu yolu sınanır.
        var early = prev.Real!.Value.AddSeconds(-30);
        bool sameDay = early.Date == gun.Date;
        mw.TypeForDiagnostics(cp.Id, sameDay ? TimeFormat.Clock(early) : "", sameDay ? "" : TimeFormat.Duration(early - gun));
        mw.SetFormForDiagnostics("Tanılama", "Tanılama: reader kesintisi", false);
        var bad = mw.Save();
        Ok(bad is null && rt.Db.GetManualEntries().Count == 0 && mw.NotesForDiagnostics[idx].Contains("erken", StringComparison.Ordinal),
            "Önceki noktadan erken değer reddedildi, satırda açıklandı; sonuca işlenmedi: " + mw.NotesForDiagnostics[idx] +
            $" (girilen {TimeFormat.Clock(early)}, önceki gerçek geçiş {TimeFormat.Clock(prev.Real!.Value)}, resmi start {TimeFormat.Clock(gun)})");
        // Geçerli: Gun derecesiyle, önceki ile sonraki gerçek geçişin ortası.
        var mid = prev.Real!.Value + (next.Real!.Value - prev.Real.Value) / 2;
        mw.SetDegreeModeForDiagnostics(ManualInputMode.GunDegree);
        mw.TypeForDiagnostics(cp.Id, "", TimeFormat.Duration(mid - gun));
        var saved = mw.Save();
        Ok(saved is { Saved: true } && engine.GetResult(athlete.Id)!.CourseManual is { } cm && cm[idx],
            $"Gun derecesi {TimeFormat.Duration(mid - gun)} kaydedildi: {saved?.Message}");
        await WaitFor(() => Vm.Rows.First(r => r.A.Id == athlete.Id).Passes[idx].Manual, 10000);
        var cell = Vm.Rows.First(r => r.A.Id == athlete.Id).Passes[idx];
        Ok(cell.Manual && ReferenceEquals(cell.Brush, Theme.Brush("InfoBrush")) && cell.Tip.Contains("Tanılama: reader kesintisi", StringComparison.Ordinal),
            $"Geçiş Süreleri'nde manuel değer mavi; ipucunda kaynak / neden / tarih ({cell.Text.TrimEnd(',')}).");
        Ok(rt.Db.StreamTagReads((_, _, _) => { }) == raw, $"Ham okumalar değişmedi ({raw:N0}).");
        Pump();
        SaveWindowImage(mw, Path.Combine(outDir, "r34-manuel-kaydedildi.png"));

        // ---- 2) Toplu Derece Hesaplama
        var bw = OpsWindows.ShowBatchEstimate(this)!;
        Pump();
        bw.SelectForDiagnostics(race.Id, cp.Id);
        Pump();
        var names = bw.PointNamesForDiagnostics;
        Ok(names.Count > 0 && names.All(n => layout.Any(l => l.Role == PointKind.Checkpoint && n.StartsWith(l.Point.Name, StringComparison.Ordinal))),
            $"Kontrol noktası listesi yalnızca mesafenin ara noktaları: {string.Join(", ", names)}.");
        rt.RemoveAwardRules(race.Id);
        bw.SetFormForDiagnostics("Tanılama: reader kesintisi");
        var p0 = bw.RunPreview();
        Ok(p0?.Blocker is not null && !bw.ApplyEnabledForDiagnostics, "Ödül kuralı tanımsızken uygulanamaz: " + p0?.Blocker);
        rt.SaveAwardRules(new AwardRules(race.Id, 3, 3, 3, 1, 0, 0));
        var p1 = bw.RunPreview()!;
        Ok(p1.Blocker is null && p1.MissingTotal == p1.Computable + p1.Protected + p1.Insufficient && p1.MissingTotal > 0,
            $"Önizleme: {p1.Summary}");
        Ok(p1.Rows.All(r => r.Athlete.Id != athlete.Id), $"Manuel girilen #{athlete.Bib} eksik sayılmadı (üzerine yazılmaz).");
        Ok(bw.ProtectedRowsForDiagnostics == p1.Protected && bw.ComputableRowsForDiagnostics == p1.Computable && rt.Db.GetEstimates(activeOnly: false).Count == 0,
            $"Listeler: {p1.Computable} hesaplanacak, {p1.Protected} ödül adayı (manuel inceleme); önizleme hiçbir şey yazmadı.");
        Pump();
        await Task.Delay(300);
        SaveWindowImage(bw, Path.Combine(outDir, "r34-toplu-onizleme.png"));
        if (p1.CanApply)
        {
            var applied = bw.Apply(p1)!;
            var est = rt.Db.GetEstimates(activeOnly: true);
            var protectedIds = p1.Rows.Where(r => r.State == BatchRowState.AwardProtected).Select(r => r.Athlete.Id).ToHashSet();
            Ok(applied.Applied && est.Count == applied.Added && est.All(e => !protectedIds.Contains(e.AthleteId)),
                $"Uygulandı: {applied.Added} tahmin; ödül adaylarına tahmin yazılmadı.");
            Ok(rt.Db.StreamTagReads((_, _, _) => { }) == raw, "Ham okumalar değişmedi.");
            await WaitFor(() => AthleteRow.Estimates.Count == est.Count, 10000);
            Pump();
            SaveWindowImage(bw, Path.Combine(outDir, "r34-toplu-uygulandi.png"));
            var undo = rt.UndoPassOperation(applied.OperationId);
            Ok(rt.Db.GetEstimates(activeOnly: true).Count == 0 && undo.Estimates == applied.Added, "Toplu işlem tek grup olarak geri alındı: " + undo.Message);
        }
        else
        {
            Ok(false, "Hesaplanabilir sporcu yok; uygulama adımı denetlenemedi.");
        }

        // ---- 3) Manuel işlemin geri alınması
        var opId = rt.Db.GetManualEntries().Single().OperationId;
        rt.UndoPassOperation(opId);
        Ok(engine.GetResult(athlete.Id)!.CourseTimes![idx] is null && rt.Db.GetManualEntries().Single().Cancelled,
            "Manuel derece geri alındı (kayıt silinmedi, iptal); nokta yeniden eksik.");
        Ok(rt.Db.StreamTagReads((_, _, _) => { }) == raw, "Tüm adımlardan sonra ham okumalar değişmedi.");
        mw.Close();
        bw.Close();
        return report.ToString();
    }
}
