using System.IO;
using System.Text;
using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r75, --demo ile): EVRENSEL MANUEL DERECE GİRİŞ STANDARDI. Geçişi olmayan yeni bir sporcuya Manuel Derece Girişi
    /// penceresinden yalnızca YARIŞ DERECESİ girilir (saat kutusu yok; varsayılan referans Gun Time, Mat ayrı); iki parçalı belirsiz değer
    /// reddedilir; kayıt Gun derecesi olarak saklanır ve geri alınır. Toplu Derece arıza aralığı da resmi starttan geçen süredir. Ham okumalar
    /// hiçbir adımda değişmez. Yalnızca SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision75DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => Vm.Races.Any(c => c.IsRace) && Vm.Rows.Count > 0, 15000);
        var engine = rt.Engine;
        var race = engine.Races.Where(r => r.GunTime is not null).OrderByDescending(r => engine.GetCourseSlots(r.Id).Count).First();
        var template = engine.Athletes.First(a => a.RaceId == race.Id);
        long rawBefore = rt.Db.StreamTagReads((_, _, _) => { });

        // ---- 1) Manuel Derece Girişi: yalnızca derece (SS:dd:ss[.fff]), Gun Time referansı
        string bib = "R75" + DateTime.Now.ToString("HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        rt.SaveAthlete(new Athlete(0, bib, "", "Tanılama", "Derece", race.Id, template.Country, "", "E", template.AgeCategory, null));
        var athlete = engine.Athletes.Single(a => a.Bib == bib);
        var gun = engine.GetOfficialStart(athlete.Id);
        Ok(gun is not null, $"Yeni sporcu {bib} ({race.Name}); resmi start {gun:HH:mm:ss.fff}.");
        var mw = OpsWindows.ShowManualEntry(this, bib)!;
        Pump();
        await Task.Delay(300);
        var sheet = mw.SheetForDiagnostics!;
        var cp = sheet.Rows.FirstOrDefault(r => r.Role == PointKind.Checkpoint) ?? sheet.Rows[^1];
        Ok(mw.DegreeHeaderForDiagnostics == "Derece (Gun Time)", $"Giriş sütunu başlığı: \"{mw.DegreeHeaderForDiagnostics}\" (varsayılan referans Gun Time).");
        Ok(sheet.Rows.All(r => mw.InputBoxCountForDiagnostics(r.Point.Id) <= 1) && mw.InputBoxCountForDiagnostics(cp.Point.Id) == 1,
            "Her satırda tek giriş kutusu (derece); mutlak saat kutusu yok.");
        mw.TypeForDiagnostics(cp.Point.Id, "50:03");
        Ok(!mw.Check() && mw.MessagesForDiagnostics.Contains("Geçersiz derece", StringComparison.Ordinal),
            "İki parçalı belirsiz değer (\"50:03\") reddedildi: " + mw.MessagesForDiagnostics.Split('\n')[0]);
        mw.TypeForDiagnostics(cp.Point.Id, "11:50:03");
        bool clockLike = mw.Check();
        Ok(!clockLike || rt.CheckManualInputs(sheet, [new ManualInput(cp.Point.Id, ManualInputMode.GunDegree, "11:50:03", cp.Index)]).Entries
                .All(e => e.Time == gun!.Value + new TimeSpan(11, 50, 3)),
            "\"11:50:03\" günün saati olarak DEĞİL, resmi starttan 11 saat 50 dakika olarak yorumlanır.");
        var degree = new TimeSpan(0, 0, 20, 3, 250);
        mw.TypeForDiagnostics(cp.Point.Id, "00:20:03.250");
        mw.SetFormForDiagnostics("Tanılama", "Tanılama: derece standardı", true);
        Ok(mw.Check() && mw.NotesForDiagnostics[cp.Index].Contains("Gun 00:20:03.250", StringComparison.Ordinal),
            "Geçerli derece: satırda hesaplanan mutlak zaman ve Gun derecesi gösterildi: " + mw.NotesForDiagnostics[cp.Index]);
        SaveWindowImage(mw, Path.Combine(outDir, "r75-01-manuel-derece-girisi.png"));
        var saved = mw.Save();
        var entry = rt.Db.GetManualEntries().Where(m => m.Bib == bib && !m.Cancelled).ToList();
        Ok(saved is { Saved: true } && entry.Count == 1 && entry[0].Time == gun!.Value + degree && entry[0].InputMode == (int)ManualInputMode.GunDegree
           && entry[0].InputText == "00:20:03.250",
            $"Kaydedildi: mutlak zaman resmi start + derece ({TimeFormat.Clock(entry.FirstOrDefault()?.Time)}), Gun derecesi olarak saklandı. {saved?.Message}");
        mw.SetDegreeModeForDiagnostics(ManualInputMode.MatDegree);
        Pump();
        Ok(mw.DegreeHeaderForDiagnostics == "Derece (Mat Time)", "Mat referansı ayrı seçilir: başlık \"" + mw.DegreeHeaderForDiagnostics + "\".");
        mw.SetDegreeModeForDiagnostics(ManualInputMode.GunDegree);
        var undo = rt.UndoLast();
        Ok(undo.Done && rt.Db.GetManualEntries().Where(m => m.Bib == bib).All(m => m.Cancelled), "Geri Al: manuel derece geri alındı. " + undo.Message);
        mw.Close();

        // ---- 2) Toplu Derece Hesaplama: arıza aralığı resmi starttan geçen süre
        var tp = engine.GetCourseSlots(race.Id).FirstOrDefault(s => s.Role == PointKind.Checkpoint);
        if (tp is not null)
        {
            var bw = OpsWindows.ShowBatchEstimate(this)!;
            Pump();
            bw.SelectForDiagnostics(race.Id, tp.Point.Id);
            Pump();
            bw.SetFormForDiagnostics("Tanılama", faultFrom: "09:40", faultTo: "");
            var badReq = bw.BuildRequest(out string err);
            Ok(badReq is null && err.Contains("SS:dd:ss", StringComparison.Ordinal), "Arıza aralığında saat biçimi (\"09:40\") reddedildi: " + err);
            bw.SetFormForDiagnostics("Tanılama", faultFrom: "00:10:00", faultTo: "00:25:30.5");
            var req = bw.BuildRequest(out err);
            Ok(req is not null && req.FaultFrom == race.GunTime!.Value.AddMinutes(10) && req.FaultTo == race.GunTime.Value + new TimeSpan(0, 0, 25, 30, 500),
                $"Arıza aralığı 00:10:00–00:25:30.5 → resmi starttan mutlak zaman ({TimeFormat.Clock(req?.FaultFrom)}–{TimeFormat.Clock(req?.FaultTo)}). {err}");
            SaveWindowImage(bw, Path.Combine(outDir, "r75-02-toplu-derece.png"));
            bw.Close();
        }

        rt.UndoLast();   // sporcu ekleme
        Pump();
        long rawAfter = rt.Db.StreamTagReads((_, _, _) => { });
        Ok(rawAfter >= rawBefore && engine.Athletes.All(a => a.Bib != bib), $"Ham chip okumaları değişmedi / silinmedi (önce {rawBefore}, sonra {rawAfter}); tanılama sporcusu geri alındı.");
        return report.ToString();
    }
}
