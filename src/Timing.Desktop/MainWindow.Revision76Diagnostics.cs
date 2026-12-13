using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r76, --demo ile): STANDART MANUEL DERECE GİRİŞ BİLEŞENİ (Revizyon 75 tanılamasının yerine). Ortak <see cref="DegreeBoxes"/>:
    /// üç kutu Saat / Dakika / Saniye (salise yok), varsayılan 00:00:00, harf / eksi / 59'dan büyük dakika-saniye engellenir, saat 24'ü aşar,
    /// TAB ile geçiş, kutudan çıkınca iki hane. Manuel Derece Girişi, Manuel Derece Ekle (START / FINISH + tablo satırları) ve Toplu Derece
    /// arıza aralığı bu bileşeni kullanır. Ham okumalar değişmez. Yalnızca SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision76DiagnosticsAsync(string outDir)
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

        // ---- 1) Manuel Derece Girişi: her düzenlenebilir satırda ortak bileşen
        string bib = "R76" + DateTime.Now.ToString("HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        rt.SaveAthlete(new Athlete(0, bib, "", "Tanılama", "Kutular", race.Id, template.Country, "", "E", template.AgeCategory, null));
        var athlete = engine.Athletes.Single(a => a.Bib == bib);
        var gun = engine.GetOfficialStart(athlete.Id);
        Ok(gun is not null, $"Yeni sporcu {bib} ({race.Name}); resmi start {gun:HH:mm:ss.fff}.");
        var mw = OpsWindows.ShowManualEntry(this, bib)!;
        Pump();
        await Task.Delay(300);
        var sheet = mw.SheetForDiagnostics!;
        var cp = sheet.Rows.FirstOrDefault(r => r.Role == PointKind.Checkpoint) ?? sheet.Rows[^1];
        var boxes = mw.DegreeBoxesForDiagnostics(cp.Point.Id)!;
        var parts = boxes.PartBoxes;
        var heads = FindAll<TextBlock>(boxes).Select(t => t.Text).Where(t => t is "Saat" or "Dakika" or "Saniye").ToList();
        Ok(parts.Count == 3 && heads.SequenceEqual(["Saat", "Dakika", "Saniye"]) && FindAll<TextBox>(boxes).Count() == 3,
            "Üç ayrı kutu, Türkçe etiketler Saat / Dakika / Saniye; salise / milisaniye kutusu yok.");
        Ok(boxes.Parts == ("00", "00", "00") && !boxes.IsEdited, $"Varsayılan 00 : 00 : 00 ve \"girilmedi\" ({boxes.Parts}).");
        Ok(mw.DegreeHeaderForDiagnostics == "Derece (Gun Time)", $"Sütun başlığı: \"{mw.DegreeHeaderForDiagnostics}\" (yarış derecesi, varsayılan Gun Time).");
        // Klavye süzgeci: harf, eksi, 59'dan büyük dakika / saniye yazılamaz; saat 24'ü aşar.
        parts[1].Text = "";
        bool letter = DegreeBoxes.AcceptsForDiagnostics(parts[1], "a", 59), minus = DegreeBoxes.AcceptsForDiagnostics(parts[1], "-", 59);
        bool over = DegreeBoxes.AcceptsForDiagnostics(parts[1], "75", 59), okMin = DegreeBoxes.AcceptsForDiagnostics(parts[1], "45", 59);
        parts[0].Text = "";
        bool hours150 = DegreeBoxes.AcceptsForDiagnostics(parts[0], "150", DurationInput.MaxDegreeHours);
        Ok(!letter && !minus && !over && okMin && hours150, "Harf, eksi işareti ve 59'dan büyük dakika reddedildi; 45 dakika ve 150 saat kabul edildi (saat 24 ile sınırlı değil).");
        // Gerçek WPF metin girişi olayıyla: "x" yazılamaz.
        parts[2].Text = "";
        var input = new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, parts[2], "x")) { RoutedEvent = TextCompositionManager.PreviewTextInputEvent };
        parts[2].RaiseEvent(input);
        Ok(input.Handled, "Saniye kutusuna harf girişi olayı engellendi (PreviewTextInput).");
        // TAB sırası: Saat → Dakika → Saniye.
        parts[0].Focus();
        Pump();
        parts[0].MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        Pump();
        bool toMinutes = parts[1].IsKeyboardFocused;
        parts[1].MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        Pump();
        Ok(toMinutes && parts[2].IsKeyboardFocused, "TAB ile Saat → Dakika → Saniye kutularına geçildi.");
        boxes.SetParts("0", "20", "3");
        parts[0].Focus();
        parts[1].Focus();
        Pump();
        Ok(parts[0].Text == "00" && boxes.DegreeText == "00:20:03" && boxes.IsEdited, $"Kutudan çıkınca iki haneye tamamlandı; derece HH:mm:ss: {boxes.DegreeText}.");
        mw.SetFormForDiagnostics("Tanılama", "Tanılama: derece kutuları", true);
        Ok(mw.Check(), "Yalnızca yazılan satır doğrulandı (dokunulmayan satırlar 00:00:00 olarak kaydedilmez).");
        SaveWindowImage(mw, Path.Combine(outDir, "r76-01-manuel-derece-girisi.png"));
        var saved = mw.Save();
        var entries = rt.Db.GetManualEntries().Where(m => m.Bib == bib && !m.Cancelled).ToList();
        Ok(saved is { Saved: true } && entries.Count == 1 && entries[0].Time == gun!.Value + new TimeSpan(0, 20, 3) && entries[0].InputText == "00:20:03"
           && entries[0].InputMode == (int)ManualInputMode.GunDegree,
            $"Kaydedildi: tek satır, resmi start + 00:20:03 (kesirli saniye 0), Gun derecesi. {saved?.Message}");
        var undo = rt.UndoLast();
        Ok(undo.Done, "Geri Al: manuel derece geri alındı. " + undo.Message);
        mw.Close();

        // ---- 2) Manuel Derece Ekle: START / FINISH ve tablo satırları aynı bileşen
        var w = new ManualDegreeWindow(this, rt, bib) { Modeless = true };
        w.Show();
        await WaitFor(() => w.IsLoaded, 5000);
        Pump();
        var compact = FindAll<CompactDegreeBoxes>(w.Grid).Where(b => b.IsVisible).ToList();
        int editable = w.Items.Count(i => i.Editable);
        Ok(w.StartBox.Parts == ("00", "00", "00") && w.FinishBox.Parts == ("00", "00", "00") && compact.Count == editable && editable > 0,
            $"START / FINISH kutuları 00:00:00; tablodaki {editable} düzenlenebilir satırda Saat / Dakika / Saniye kutuları.");
        w.StartBox.SetParts("0", "0", "15");
        w.FinishBox.SetParts("30", "5", "9");   // 24 saati aşan derece
        Pump();
        Ok(w.Plan?.Start == gun!.Value.AddSeconds(15) && w.Plan?.Finish == gun.Value + new TimeSpan(30, 5, 9) && w.TotalText.Text == "30:04:54",
            $"START 00:00:15, FINISH 30:05:09 → mutlak zaman resmi starttan; toplam {w.TotalText.Text}.");
        var est = w.Items.FirstOrDefault(i => i.Estimated);
        var estBox = compact.FirstOrDefault(b => ReferenceEquals(b.DataContext, est));
        if (est is not null && estBox is not null)
        {
            Ok(estBox.Value == est.Degree && est.Degree.Milliseconds == 0, $"Tahmini satır kutularda tam saniye ({estBox.DegreeText}); hesaplanan değer kendi hassasiyetinde ({est.Time}).");
            estBox.SetParts("10", "0", "0");
            Pump();
            Ok(w.Plan!.Rows[est.Index] is { Source: DegreeSource.Manual } r && r.Time == gun.Value + TimeSpan.FromHours(10),
                $"Tablodaki kutuya yazılan derece satırı \"Manuel\" yaptı ({est.Point} 10:00:00).");
        }
        SaveWindowImage(w, Path.Combine(outDir, "r76-02-manuel-derece-ekle.png"));
        w.Close();

        // ---- 3) Toplu Derece: arıza aralığı kutuları
        var tp = engine.GetCourseSlots(race.Id).FirstOrDefault(s => s.Role == PointKind.Checkpoint);
        if (tp is not null)
        {
            var bw = OpsWindows.ShowBatchEstimate(this)!;
            Pump();
            bw.SelectForDiagnostics(race.Id, tp.Point.Id);
            Pump();
            int degreeGroups = FindAll<DegreeBoxes>(bw).Count();
            bw.SetFormForDiagnostics("Tanılama");
            var none = bw.BuildRequest(out string err0);
            Ok(degreeGroups == 2 && none is { FaultFrom: null, FaultTo: null }, $"Arıza aralığı: iki ortak derece bileşeni; işaretlenmeyen uçta sınır yok. {err0}");
            bw.SetFormForDiagnostics("Tanılama", faultFrom: "0:10:00", faultTo: "0:25:30");
            var req = bw.BuildRequest(out string err);
            Ok(req is not null && req.FaultFrom == race.GunTime!.Value.AddMinutes(10) && req.FaultTo == race.GunTime.Value + new TimeSpan(0, 25, 30),
                $"Arıza aralığı 00:10:00–00:25:30 → resmi starttan mutlak zaman ({TimeFormat.Clock(req?.FaultFrom)}–{TimeFormat.Clock(req?.FaultTo)}). {err}");
            SaveWindowImage(bw, Path.Combine(outDir, "r76-03-toplu-derece.png"));
            bw.Close();
        }

        rt.UndoLast();   // sporcu ekleme
        Pump();
        long rawAfter = rt.Db.StreamTagReads((_, _, _) => { });
        Ok(rawAfter >= rawBefore && engine.Athletes.All(a => a.Bib != bib), $"Ham chip okumaları değişmedi / silinmedi (önce {rawBefore}, sonra {rawAfter}); tanılama sporcusu geri alındı.");
        return report.ToString();
    }
}
