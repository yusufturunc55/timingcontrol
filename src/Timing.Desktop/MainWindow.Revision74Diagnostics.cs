using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Timing.App;
using Timing.App.Manual;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r74, --demo ile): sporcu düzenleme penceresi (Ülke aranabilir liste, E-posta / Telefon / Şehir / İlçe, Ek Bilgiler, turuncu
    /// Manuel Derece Ekle), Manuel Derece Ekle penceresi (START / FINISH → metre oranlı tahmini ara geçiş, elle düzeltme, Kaydet / Vazgeç) ve
    /// Geri Al düğmesi / Ctrl+Z (canlı simülasyon okumaları gelirken). GERÇEK WPF pencereleri; simülasyon yarışı, reader'a bağlanılmaz.
    /// </summary>
    public async Task<string> RunRevision74DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        try
        {
            await RunRevision74Core(outDir, Ok);
        }
        catch (Exception ex)
        {
            Ok(false, "Tanılama istisnası: " + ex);
        }
        return report.ToString();
    }

    private async Task RunRevision74Core(string outDir, Action<bool, string> Ok)
    {
        await WaitFor(() => IsVisible && Rt is not null && Vm.Rows.Count > 0, 20000);
        Pump();
        var rt = Rt!;
        QuietUndo = true;
        UndoConfirm.AutoAnswer = (_, _) => true;   // Revizyon 80: onay penceresi "Evet, Geri Al" (pencere --r80'de sınanır)
        Vm.RefreshUndo();
        Pump();

        // ---- 1) Geri Al düğmesi: araç çubuğunda, turuncu ok simgesi, geçmiş boşken pasif, ipucu
        var bar = UiTree.FindAncestor<WrapPanel>(UndoButton);
        Ok(bar is not null && UndoButton.Content?.ToString() == Loc.T("Menu.Undo") && UndoButton.Tag?.ToString() == "" && ToolTipService.GetShowOnDisabled(UndoButton),
            "Geri Al düğmesi araç çubuğunda (geri dönüş oku, turuncu simge; pasifken de ipucu).");
        Ok(!UndoButton.IsEnabled && Vm.UndoTip == Loc.T("Undo.None"), "Geçmiş boşken Geri Al pasif: " + Vm.UndoTip);

        // ---- 2) Sporcu penceresi: ülke listesi StartList'ten, e-posta / telefon / şehir / ilçe kaydı
        var race = rt.Engine.Races.First(r => rt.Engine.Athletes.Any(a => a.RaceId == r.Id));
        var target = rt.Engine.Athletes.First(a => a.RaceId == race.Id);
        var original = target;
        var parts = BuildAthleteDialog(target);
        parts.Dialog.Show();
        await WaitFor(() => parts.Dialog.IsLoaded, 5000);
        Pump();
        var expectedCountries = rt.Engine.Athletes.Select(a => a.Country.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        Ok(parts.CountryOptions.Count == expectedCountries && parts.CountryOptions.SequenceEqual(parts.CountryOptions.OrderBy(c => c, StringComparer.Create(new System.Globalization.CultureInfo("tr-TR"), true))),
            $"Ülke listesi yarıştaki StartList ülkelerinden, alfabetik ({parts.CountryOptions.Count}): {string.Join(", ", parts.CountryOptions.Take(8))}");
        Ok(parts.Country.Text == target.Country, $"Mevcut ülke seçili geliyor: \"{parts.Country.Text}\".");
        // Kök neden (Revizyon 74): ortak ComboBox şablonunda düzenlenebilir metin kutusu yoktu → yazılabilir kutu boş görünüyordu.
        Ok(parts.Country.Template.FindName("PART_EditableTextBox", parts.Country) is TextBox { IsVisible: true } ctb && ctb.Text == target.Country
           && parts.Age.Template.FindName("PART_EditableTextBox", parts.Age) is TextBox { IsVisible: true } atb && atb.Text == target.AgeCategory,
            $"Yazılabilir Ülke / Yaş Kategorisi kutuları değeri gösteriyor (\"{target.Country}\", \"{target.AgeCategory}\").");
        string probe = parts.CountryOptions.Count > 0 ? parts.CountryOptions[^1][..1] : "";
        parts.Country.Focus();
        parts.Country.Text = probe;
        Pump();
        var visible = SearchableCombo.Visible(parts.Country);
        Ok(probe.Length == 0 || (visible.Count > 0 && visible.All(c => c.Contains(probe, StringComparison.CurrentCultureIgnoreCase))),
            $"Ülke araması \"{probe}\" ile süzüldü: {string.Join(", ", visible.Take(6))}");
        string newCountry = parts.CountryOptions.FirstOrDefault(c => c != target.Country) ?? target.Country;
        parts.Country.Text = newCountry;
        parts.Email.Text = "tanilama@example.com";
        parts.Phone.Text = "05321234567";
        parts.City.Text = "İstanbul";
        parts.Town.Text = "Kadıköy";
        Ok(parts.ManualDegree is { } md && md.Style == (Style)FindResource("PrimaryButton") && md.Content?.ToString() == "Manuel Derece Ekle",
            "Turuncu \"Manuel Derece Ekle\" düğmesi Sporcuyu Sil / Kaydet / Vazgeç yanında.");
        Ok(parts.Dialog.ResizeMode == ResizeMode.CanResize && parts.Dialog.Width >= 880 && parts.Crossings is not null, $"Pencere büyük ve yeniden boyutlandırılabilir ({parts.Dialog.Width:0}), geçiş tablosu korunuyor.");
        Pump();
        parts.Dialog.UpdateLayout();
        SaveWindowImage(parts.Dialog, Path.Combine(outDir, "r74-01-sporcu.png"));
        string? problem = parts.Dialog.Validate!();
        parts.Dialog.Close();
        var saved = rt.Engine.Athletes.Single(a => a.Id == target.Id);
        Ok(problem is null && saved.Country == newCountry && saved.Email == "tanilama@example.com" && saved.Phone == "05321234567" && saved.City == "İstanbul" && saved.Town == "Kadıköy",
            $"Kaydet: ülke {original.Country} → {saved.Country}, e-posta / telefon (baştaki 0 korunur) / şehir / ilçe yazıldı. {problem}");
        Vm.RefreshUndo();
        Pump();
        Ok(UndoButton.IsEnabled && Vm.UndoTip.Contains($"Sporcu {saved.Bib}", StringComparison.Ordinal), "Geri Al etkin; ipucu geri alınacak işlemi söylüyor: " + Vm.UndoTip);
        Ok(!Vm.UndoTip.Contains("tanilama@", StringComparison.Ordinal) && !Vm.UndoTip.Contains("0532", StringComparison.Ordinal), "İpucu ve geçmiş açıklaması kişisel veri (e-posta / telefon) içermiyor.");

        // Ctrl+Z metin kutusundayken kutunun kendi geri almasıdır; kutu dışında yarış işlemini geri alır.
        Ok(IsTextEditing(new TextBox()) && IsTextEditing(new PasswordBox()) && !IsTextEditing(AthleteGrid), "Ctrl+Z: metin kutusunda / parola kutusunda kutunun kendisine bırakılır; tabloda yarış geri alması.");
        AthleteGrid.Focus();
        Pump();
        var keyArgs = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this)!, 0, Key.Z) { RoutedEvent = Keyboard.KeyDownEvent };
        bool ctrlDown = Keyboard.Modifiers == ModifierKeys.Control;
        if (ctrlDown) RaiseEvent(keyArgs);
        else UndoLastAction();   // Gerçek klavye durumu taklit edilemez (Keyboard.Modifiers); aynı işleyici doğrudan çağrılır.
        Pump();
        var undone = rt.Engine.Athletes.Single(a => a.Id == target.Id);
        Ok(undone == original, $"Geri Al: sporcu önceki haline döndü (ülke {undone.Country}, e-posta \"{undone.Email}\"). {LastUndoMessage}");

        // ---- 3) Manuel Derece Ekle: geçişi olmayan yeni sporcu (canlı okumalar sürerken)
        long rawBefore = rt.Db.StreamTagReads((_, _, _) => { });
        string bib = "R74" + DateTime.Now.ToString("HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        rt.SaveAthlete(new Athlete(0, bib, "", "Tanılama", "Manuel", race.Id, newCountry, "", "E", target.AgeCategory, null));
        var athlete = rt.Engine.Athletes.Single(a => a.Bib == bib);
        var gun = rt.Engine.GetOfficialStart(athlete.Id);
        Ok(gun is not null, $"Yeni sporcu {bib} ({race.Name}); resmi start {gun:HH:mm:ss}.");
        var w = new ManualDegreeWindow(this, rt, bib) { Modeless = true };
        w.Show();
        await WaitFor(() => w.IsLoaded, 5000);
        Pump();
        var sheet = rt.GetManualSheet(bib, out _)!;
        Ok(w.Items.Count == sheet.Rows.Count && w.Items.Count >= 2, $"Pencere mesafenin bütün noktalarını yarış yapılandırmasından listeledi ({w.Items.Count}): {string.Join(" · ", w.Items.Select(i => i.Point + " " + i.Metres))}");
        // Revizyon 75 / 76: girişler yarış derecesi (Gun Time referansı) — Saat / Dakika / Saniye kutuları; START varsayılanı 0 : 0 : 0.
        // Revizyon 78: Kontrol Noktası, Mesafe, Mevcut Derece, Yeni Derece (Saat : Dakika : Saniye), Fark, Kaynak.
        Ok(w.Grid.Columns.Select(c => c.Header?.ToString()).SequenceEqual(["KONTROL NOKTASI", "MESAFE", "MEVCUT DERECE", "YENİ DERECE (SAAT : DAKİKA : SANİYE)", "FARK", "KAYNAK"]),
            "Tablo sütunları: Kontrol Noktası, Mesafe, Mevcut Derece, Yeni Derece (Saat : Dakika : Saniye), Fark, Kaynak.");
        Ok(w.StartBox.Parts == ("00", "00", "00"), $"START derecesi varsayılanı 00:00:00 ({w.StartBox.Parts}).");
        // Geç start: START derecesi 0:0:12; FINISH 0:48:12. Mutlak zaman = resmi start + derece (kesirli saniye 0).
        DateTime start = gun!.Value.AddSeconds(12), finish = gun.Value + new TimeSpan(0, 0, 48, 12);
        w.StartBox.SetParts("0", "0", "12");
        w.FinishBox.SetParts("0", "48", "12");
        Pump();
        var plan = w.Plan!;
        int estimated = plan.Rows.Count(r => r.Source == DegreeSource.Estimated);
        Ok(plan.Start == start && plan.Finish == finish && plan.Total == finish - start && w.TotalText.Text == "00:48:00",
            $"START / FINISH derecesi girildi → mutlak zaman resmi starttan hesaplandı; toplam süre {w.TotalText.Text}.");
        Ok(estimated == plan.Rows.Count(r => r.Role == PointKind.Checkpoint && r.Metres > 0) && w.Items.Where(i => i.Estimated).All(i => i.Source == "Tahmini (otomatik)"),
            $"Eksik ara noktalar metre oranıyla hesaplandı ({estimated} tahmini, turuncu): " + string.Join(" · ", plan.Rows.Select(r => $"{r.Name} {ManualDegreePlanner.Text(r.Time)} {r.SourceText}")));
        var firstEst = w.Items.FirstOrDefault(i => i.Estimated);
        if (firstEst is not null)
        {
            var deg = plan.Rows[firstEst.Index].Time!.Value - gun.Value + TimeSpan.FromSeconds(7);
            deg = TimeSpan.FromSeconds(Math.Floor(deg.TotalSeconds));
            w.EditRow(firstEst, RaceDegree.Text(deg));
            Pump();
            Ok(w.Plan!.Rows[firstEst.Index] is { Source: DegreeSource.Manual } er && er.Time == gun.Value + deg && firstEst.Time == RaceDegree.Text(deg),
                $"Hesaplanan ara derece elle değiştirildi ({RaceDegree.Text(deg)}) → \"Manuel\" ({firstEst.Point}).");
            w.EditRow(firstEst, "50:03");
            Pump();
            Ok(w.Messages.Text.Contains("geçersiz derece", StringComparison.Ordinal), "İki parçalı belirsiz derece (\"50:03\") reddedildi: " + w.Messages.Text.Split('\n')[0]);
            w.EditRow(firstEst, RaceDegree.Text(deg));
            Pump();
        }
        SaveWindowImage(w, Path.Combine(outDir, "r74-02-manuel-derece.png"));
        var noReason = w.Save();
        Ok(noReason is { Saved: false } && rt.Db.GetUndoHistory().Count(e => e.Kind == Timing.Storage.UndoKinds.Passes) == 0, "Neden girilmeden Kaydet reddedildi; hiçbir şey yazılmadı: " + noReason?.Message);
        w.ReasonBox.Text = "Tanılama: reader arızası";
        w.AcceptWarnings.IsChecked = true;
        int estimatedFinal = w.Plan!.Rows.Count(r => r.Source == DegreeSource.Estimated);
        var result = w.Save();
        Pump();
        var res = rt.Engine.GetResult(athlete.Id);
        Ok(result is { Saved: true } && !w.IsVisible && res?.GunTime == finish - gun!.Value && rt.Engine.GetOfficialStart(athlete.Id) == gun,
            $"Kaydet: tek işlem (#{result?.OperationId}); Gun Time {TimeFormat.Duration(res?.GunTime)}, resmi start değişmedi. {result?.Message}");
        Ok(rt.Db.GetEstimates(activeOnly: true).Count(e => e.AthleteId == athlete.Id) == estimatedFinal, $"{estimatedFinal} tahmini geçişler ayrı (estimated_passes) kaydedildi; motora verilmedi.");
        var stored = rt.Db.GetManualEntries().Where(m => m.Bib == bib && !m.Cancelled).ToList();
        Ok(stored.Count > 0 && stored.All(m => m.InputMode == (int)ManualInputMode.GunDegree) && stored.Any(m => m.InputText == "00:48:12"),
            "Manuel girişler Gun derecesi olarak saklandı: " + string.Join(", ", stored.Select(m => m.InputText)));

        // ---- 4) Vazgeç: hiçbir şey yazılmaz
        int undoCount = rt.Db.GetUndoHistory().Count;
        var w2 = new ManualDegreeWindow(this, rt, bib) { Modeless = true };
        w2.Show();
        await WaitFor(() => w2.IsLoaded, 5000);
        w2.Close();
        Ok(rt.Db.GetUndoHistory().Count == undoCount, "Vazgeç: hiçbir şey kaydedilmedi.");

        // ---- 5) Geri Al: Manuel Derece Ekle tek işlem olarak geri alınır; canlı okumalar sürerken ham veri değişmez
        Vm.RefreshUndo();
        Pump();
        Ok(Vm.UndoTip.Contains("Manuel Derece Ekle", StringComparison.Ordinal), "İpucu: " + Vm.UndoTip);
        UndoButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump();
        var after = rt.GetManualSheet(bib, out _)!;
        long rawAfter = rt.Db.StreamTagReads((_, _, _) => { });
        Ok(after.Rows.All(r => r.Source == PassSource.Missing) && rt.Db.GetEstimates(activeOnly: true).All(e => e.AthleteId != athlete.Id) && rt.Engine.GetResult(athlete.Id)?.GunTime is null,
            "Geri Al: START, FINISH ve tahmini ara geçişlerin hepsi tek seferde geri alındı. " + LastUndoMessage);
        Ok(rawAfter >= rawBefore, $"Ham chip okumaları silinmedi (önce {rawBefore}, sonra {rawAfter}; simülasyon okumaları gelmeye devam ediyor).");
        Ok(Vm.UndoTip.Contains($"Sporcu eklendi: {bib}", StringComparison.Ordinal), "Sıradaki geri alma bir önceki işlem (sporcu ekleme): " + Vm.UndoTip);
        UndoLastAction();
        Pump();
        Ok(rt.Engine.Athletes.All(a => a.Bib != bib), "Sporcu ekleme de geri alındı (sırayla). " + LastUndoMessage);
        Vm.RefreshUndo();
        Pump();
        Ok(!UndoButton.IsEnabled, "Geri alınacak işlem kalmayınca düğme pasif.");
        SaveWindowImage(this, Path.Combine(outDir, "r74-03-ana-ekran.png"));
        QuietUndo = false;
        UndoConfirm.AutoAnswer = null;
    }
}
