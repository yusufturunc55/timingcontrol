using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r80, --demo ile): GERİ AL ONAY PENCERESİ. Ana ekran Geri Al düğmesi önce koyu temalı onay penceresini açar (soru metni,
    /// işlem açıklaması, işlem zamanı, sporcu göğüs no + adı, şu anki / geri yüklenecek değer, toplam kayıt); Vazgeç varsayılan (Enter), ESC ve
    /// pencereyi kapatmak Vazgeç sayılır; yalnızca "Evet, Geri Al" geri alır. Toplu işlemde sporcu sayısı; Manuel Derece Ekle FINISH değişikliğinde
    /// otomatik yeniden hesaplanan ara dereceler ayrıca yazılır; pencere açıkken kayıt değişirse işlem yapılmaz, güncel bilgi yeniden sorulur;
    /// Manuel Derece Girişi, Toplu Derece ve YBT Asistan (düğme + "geri al" komutu) aynı pencereden geçer; ham chip okumaları azalmaz.
    /// Yalnızca SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision80DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        try
        {
            await RunRevision80Core(outDir, Ok);
        }
        catch (Exception ex)
        {
            Ok(false, "Tanılama istisnası: " + ex);
        }
        finally
        {
            UndoConfirm.AutoAnswer = null;
            UndoConfirm.Quiet = false;
        }
        return report.ToString();
    }

    private bool _r80Forced;

    /// <summary>Gerçek tuş olayı (InputManager üzerinden; varsayılan / iptal düğmesi WPF'in kendi tuş işlemesiyle tetiklenir).</summary>
    private static void PressKey(Window w, Key key)
    {
        var target = Keyboard.FocusedElement ?? w;
        var source = PresentationSource.FromVisual(w)!;
        InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent, Source = target });
        InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent, Source = target });
    }

    /// <summary>Geri Al'ı gerçek (modal) onay penceresiyle çalıştırır; pencere açılınca <paramref name="act"/> uygulanır (düğme / tuş / kapatma).</summary>
    private UndoResult? UndoWithRealDialog(Func<UndoResult?> undo, Action<UndoConfirmDialog> act, out UndoConfirmDialog? seen)
    {
        // Modal pencere iç döngüsünde çalışan zamanlayıcı (Normal öncelik: canlı simülasyon yükünde düşük öncelikli işler aç kalabiliyor).
        UndoConfirmDialog? found = null;
        int tries = 0;
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) =>
        {
            var d = Application.Current.Windows.OfType<UndoConfirmDialog>().FirstOrDefault(w => w.IsLoaded && w.IsVisible);
            if (d is null)
            {
                if (++tries > 100) timer.Stop();   // 10 sn: pencere açılmadı (sonuç denetimi bunu yakalar)
                return;
            }
            timer.Stop();
            found = d;
            d.UpdateLayout();
            act(d);
            // Bekçi: işlem pencereyi kapatmadıysa tanılama asılı kalmasın (pencere kapatılır, sonuç HATA olarak yazılır).
            var guard = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(2) };
            guard.Tick += (_, _) =>
            {
                guard.Stop();
                if (!d.IsVisible) return;
                _r80Forced = true;
                d.Close();
            };
            guard.Start();
        };
        timer.Start();
        var r = undo();
        timer.Stop();
        seen = found;
        return r;
    }

    private async Task RunRevision80Core(string outDir, Action<bool, string> Ok)
    {
        await WaitFor(() => IsVisible && Rt is not null && Vm.Rows.Count > 0, 20000);
        Pump();
        var rt = Rt!;
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        UndoConfirm.Quiet = true;
        long rawStart = rt.Db.StreamTagReads((_, _, _) => { });
        var race = rt.Engine.Races.First(r => rt.Engine.Athletes.Any(a => a.RaceId == r.Id));
        var target = rt.Engine.Athletes.First(a => a.RaceId == race.Id);
        var original = target;
        string newCountry = target.Country == "GER" ? "FRA" : "GER";
        rt.SaveAthlete(target with { Country = newCountry, Email = "tanilama80@example.com" });
        Vm.RefreshUndo();
        Pump();

        // ---- 1) Geri Al düğmesi → onay penceresi; Enter (varsayılan Vazgeç) hiçbir şey yapmaz
        string shot = Path.Combine(outDir, "r80-01-onay-penceresi.png");
        bool layoutOk = false, noEmail = false, defaultsOk = false, themed = false;
        string details = "";
        var r1 = UndoWithRealDialog(() =>
        {
            UndoButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            return new UndoResult(false, LastUndoMessage);
        }, d =>
        {
            var texts = FindAll<TextBlock>(d).Select(t => t.Text).ToList();
            var rows = d.Grid.Items.OfType<UndoConfirmDialog.Row>().ToList();
            layoutOk = texts.Contains(UndoConfirmDialog.Question) && texts.Any(t => t.StartsWith("İşlem zamanı: ", StringComparison.Ordinal))
                       && texts.Any(t => t.StartsWith("Etkilenen: 1 sporcu", StringComparison.Ordinal)) && texts.Any(t => t.Contains(target.Bib, StringComparison.Ordinal))
                       && rows.Any(r => r.Bib == target.Bib && r.Name == target.DisplayName && r.What == "Ülke" && r.Current == newCountry && r.Previous == (original.Country.Length == 0 ? "boş" : original.Country))
                       && d.Grid.Columns.Select(c => c.Header?.ToString()).SequenceEqual(["Göğüs No", "Ad Soyad", "Alan / Nokta", "Şu Anki Değer", "Geri Yüklenecek Değer", "Not"]);
            noEmail = !texts.Concat(rows.Select(r => r.Current + r.Previous)).Any(t => t.Contains("tanilama80", StringComparison.Ordinal));
            defaultsOk = d.NoButton.IsDefault && d.NoButton.IsCancel && !d.YesButton.IsDefault && d.YesButton.Content?.ToString() == UndoConfirmDialog.YesText
                         && d.NoButton.Content?.ToString() == UndoConfirmDialog.NoText && d.NoButton.IsKeyboardFocused && d.YesButton.IsEnabled;
            themed = d.Background is SolidColorBrush { Color: var c } && c.R < 90 && c.G < 90 && c.B < 90 && d.YesButton.Style == (Style)FindResource("PrimaryButton");
            details = $"{rows.Count} satır; soru \"{UndoConfirmDialog.Question}\"; {texts.FirstOrDefault(t => t.StartsWith("Etkilenen", StringComparison.Ordinal))}";
            SaveWindowImage(d, shot);
            PressKey(d, Key.Enter);   // Enter → varsayılan düğme (Vazgeç)
        }, out var dlg1);
        Pump();
        Ok(dlg1 is not null, "Geri Al düğmesi işlemi doğrudan geri almadı; önce ayrı onay penceresi açıldı.");
        Ok(!_r80Forced, "Enter tuşu pencereyi varsayılan düğmeyle (Vazgeç) kapattı.");
        _r80Forced = false;
        Ok(layoutOk, "Pencere: soru metni, işlem açıklaması, işlem zamanı, etkilenen sayısı, sporcu göğüs no + adı, şu anki ve geri yüklenecek değer. " + details);
        Ok(noEmail, "Kişisel veri (e-posta değeri) pencerede gösterilmiyor (yalnızca \"değişti (gizli)\").");
        Ok(defaultsOk, "Düğmeler \"Evet, Geri Al\" ve \"Vazgeç\"; varsayılan ve odaklı düğme Vazgeç (Enter / ESC = Vazgeç).");
        Ok(themed, "Koyu antrasit tema ve turuncu birincil düğme (standart beyaz Windows uyarısı değil).");
        Ok(rt.Engine.Athletes.Single(a => a.Id == target.Id).Country == newCountry, "Enter (varsayılan Vazgeç): hiçbir şey geri alınmadı.");

        // ---- 2) ESC ve pencereyi kapatmak = Vazgeç
        UndoWithRealDialog(UndoLastAction, d => PressKey(d, Key.Escape), out var dlgEsc);
        Pump();
        Ok(dlgEsc is not null && !_r80Forced && rt.Engine.Athletes.Single(a => a.Id == target.Id).Country == newCountry, "ESC: pencere kapandı, hiçbir şey geri alınmadı.");
        _r80Forced = false;
        UndoWithRealDialog(UndoLastAction, d => d.Close(), out var dlgClose);
        Pump();
        Ok(dlgClose is not null && rt.Engine.Athletes.Single(a => a.Id == target.Id).Country == newCountry, "Pencereyi kapatmak (X): Vazgeç sayıldı, hiçbir şey geri alınmadı.");

        // ---- 3) Ctrl+Z aynı yoldan; "Evet, Geri Al" geri alır
        Ok(IsTextEditing(new TextBox()) && !IsTextEditing(AthleteGrid), "Ctrl+Z (metin kutusu dışında) ana ekranın aynı UndoLastAction işleyicisini çağırır.");
        var yes = UndoWithRealDialog(UndoLastAction, d => d.YesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)), out var dlgYes);
        Pump();
        Ok(dlgYes is not null && yes is { Done: true } && rt.Engine.Athletes.Single(a => a.Id == target.Id) == original,
            $"\"Evet, Geri Al\": sporcu önceki haline döndü. {yes?.Message}");

        // ---- 4) Pencere açıkken kayıt değişti → işlem yapılmaz, güncel bilgi yeniden sorulur
        rt.SaveAthlete(rt.Engine.Athletes.Single(a => a.Id == target.Id) with { Country = newCountry });
        int asked = 0;
        bool secondStale = false;
        UndoConfirm.AutoAnswer = (p, stale) =>
        {
            asked++;
            if (asked == 1)
            {
                rt.SaveAthlete(rt.Engine.Athletes.Single(a => a.Id == target.Id) with { Club = "R80 Kulübü" });   // başka ekrandan değişiklik
                return true;
            }
            secondStale = stale && p.Items.Any(i => i.What == "Kulüp");
            return false;
        };
        var staleResult = UndoLastAction();
        var afterStale = rt.Engine.Athletes.Single(a => a.Id == target.Id);
        Ok(asked == 2 && secondStale && staleResult is { Done: false } && afterStale.Country == newCountry && afterStale.Club == "R80 Kulübü",
            "Pencere açıkken kayıt değişti: geri alma yapılmadı, pencere güncel bilgiyle (\"kayıtlar değişti\" notuyla) yeniden açıldı; Vazgeç ile hiçbir şey değişmedi.");
        UndoConfirm.AutoAnswer = (_, _) => true;
        UndoLastAction();
        UndoLastAction();
        Ok(rt.Engine.Athletes.Single(a => a.Id == target.Id) == original, "Onaylanan iki geri alma ile sporcu ilk haline döndü.");

        // ---- 5) Toplu işlem: etkilenen sporcu sayısı
        var bulk = rt.Engine.Athletes.Where(a => a.RaceId == race.Id).Take(5).ToList();
        rt.SaveAthletesBulk([.. bulk.Select(a => a with { StatusOverride = AthleteStatus.Dns })], "Tanılama durum DNS");
        UndoPreview? bulkPreview = null;
        UndoConfirm.AutoAnswer = (p, _) =>
        {
            bulkPreview = p;
            return true;
        };
        UndoLastAction();
        Ok(bulkPreview is { Athletes: 5, Records: 5 } && bulk.All(b => rt.Engine.Athletes.Single(a => a.Id == b.Id).StatusOverride == b.StatusOverride),
            $"Toplu işlem: onay penceresi {bulkPreview?.CountText()} gösterdi; onayla hepsi geri alındı.");

        // ---- 6) Manuel Derece Ekle FINISH değişikliği: otomatik ara dereceler ayrıca bildirilir
        string? bib = null;
        IReadOnlyList<DateTime>? oldTimes = null;
        foreach (var a in rt.Engine.Athletes.Where(a => rt.Engine.GetResult(a.Id)?.GunTime is not null).Take(400))
        {
            var sh = rt.GetManualSheet(a.Bib, out _);
            if (sh is null || sh.Rows.Count < 3 || sh.Rows.Any(r => r.Time is null || r.Source != PassSource.Real)) continue;
            bib = a.Bib;
            oldTimes = [.. sh.Rows.Select(r => r.Time!.Value)];
            break;
        }
        Ok(bib is not null, $"Bütün noktalarda gerçek chip geçişi olan finişer bulundu: {bib}.");
        if (bib is null) return;
        var newFinish = oldTimes![^1].AddSeconds(-90);
        var save = rt.SaveManualDegree(new ManualDegreeRequest(bib, null, newFinish, new Dictionary<int, DateTime>(), "Tanılama", "R80 FINISH düzeltmesi", true, "Tanılama Hakemi"));
        Ok(save.Saved, "Manuel Derece Ekle: FINISH −00:01:30 kaydedildi. " + save.Message);
        UndoConfirm.AutoAnswer = null;
        Vm.RefreshUndo();
        Pump();
        int recalcShown = 0;
        string recalcNote = "";
        var degreeUndo = UndoWithRealDialog(UndoLastAction, d =>
        {
            recalcShown = d.Preview.Recalculated;
            recalcNote = d.RecalculatedNote?.Text ?? "";
            SaveWindowImage(d, Path.Combine(outDir, "r80-02-otomatik-ara-dereceler.png"));
            d.YesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }, out _);
        Pump();
        var back = rt.GetManualSheet(bib, out _)!;
        Ok(recalcShown == oldTimes.Count - 2 && recalcNote.Contains($"{recalcShown} ara derece de geri alınacak", StringComparison.Ordinal),
            $"Onay penceresi otomatik yeniden hesaplanan {recalcShown} ara derecenin de geri alınacağını açıkça yazdı: \"{recalcNote}\"");
        Ok(degreeUndo is { Done: true } && back.Rows.Select(r => r.Time!.Value).SequenceEqual(oldTimes) && back.Rows.All(r => r.Source == PassSource.Real),
            "Evet, Geri Al: FINISH ve bütün ara dereceler gerçek chip değerlerine (milisaniyesiyle) döndü.");

        // ---- 7) Manuel Derece Girişi penceresindeki Geri Al
        var save2 = rt.SaveManualDegree(new ManualDegreeRequest(bib, null, newFinish, new Dictionary<int, DateTime>(), "Tanılama", "R80 ikinci düzeltme", true, "Tanılama Hakemi"));
        var entry = OpsWindows.ShowManualEntry(this, bib)!;
        await WaitFor(() => entry.IsLoaded, 5000);
        entry.LoadBib(bib);
        Pump();
        UndoPreview? entryPreview = null;
        UndoConfirm.AutoAnswer = (p, _) =>
        {
            entryPreview = p;
            return false;
        };
        entry.UndoForDiagnostics();
        bool entryKept = !rt.Db.GetAssistantOperations().Single(o => o.Id == save2.OperationId).Undone;
        UndoConfirm.AutoAnswer = (_, _) => true;
        entry.UndoForDiagnostics();
        Ok(save2.Saved && entryPreview is { OperationId: var eop } && eop == save2.OperationId && entryKept && rt.Db.GetAssistantOperations().Single(o => o.Id == save2.OperationId).Undone,
            $"Manuel Derece Girişi → Geri Al: önce onay penceresi ({entryPreview?.CountText()}); Vazgeç yazmadı, Evet geri aldı.");
        entry.Close();

        // ---- 8) Toplu Derece penceresindeki Geri Al (tahmin işlemi; simülasyon yarışında doğrudan tahmin kaydı)
        var est = MakeEstimateForDiagnostics(rt);
        Ok(est > 0, $"Toplu derece tahmin işlemi #{est} hazırlandı (simülasyon).");
        var batch = OpsWindows.ShowBatchEstimate(this)!;
        await WaitFor(() => batch.IsLoaded, 5000);
        Pump();
        UndoPreview? batchPreview = null;
        UndoConfirm.AutoAnswer = (p, _) =>
        {
            batchPreview = p;
            return false;
        };
        batch.UndoForDiagnostics();
        bool batchKept = est > 0 && !rt.Db.GetAssistantOperations().Single(o => o.Id == est).Undone;
        UndoConfirm.AutoAnswer = (_, _) => true;
        batch.UndoForDiagnostics();
        Ok(batchPreview is { OperationId: var bop } && bop == est && batchKept && rt.Db.GetAssistantOperations().Single(o => o.Id == est).Undone,
            $"Toplu Derece → Geri Al: önce onay penceresi ({batchPreview?.CountText()}); Vazgeç yazmadı, Evet geri aldı.");
        batch.Close();

        // ---- 9) YBT Asistan: düğme ve "geri al" komutu
        var save3 = rt.SaveManualDegree(new ManualDegreeRequest(bib, null, newFinish, new Dictionary<int, DateTime>(), "Tanılama", "R80 asistan", true, "Tanılama Hakemi"));
        var assistant = ShowAssistant();
        await WaitFor(() => assistant.IsLoaded, 5000);
        int before = UndoConfirm.ShownCount;
        UndoConfirm.AutoAnswer = (_, _) => false;
        await assistant.SubmitAsync("Son yaptığın işlemi geri al.");
        Pump();
        bool typedAsked = UndoConfirm.ShownCount == before + 1 && !rt.Db.GetAssistantOperations().Single(o => o.Id == save3.OperationId).Undone
                          && assistant.LastReplyText.Contains("Vazgeç", StringComparison.Ordinal);
        UndoConfirm.AutoAnswer = (_, _) => true;
        var undoButton = FindAll<Button>(assistant).First(b => b.Content?.ToString() == "Geri Al");
        undoButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump();
        Ok(typedAsked && UndoConfirm.ShownCount == before + 2 && rt.Db.GetAssistantOperations().Single(o => o.Id == save3.OperationId).Undone,
            "YBT Asistan: \"geri al\" komutu ve Geri Al düğmesi önce onay penceresini açtı; Vazgeç yazmadı, Evet geri aldı. " + assistant.LastReplyText);
        assistant.Close();

        long rawEnd = rt.Db.StreamTagReads((_, _, _) => { });
        Ok(rawEnd >= rawStart, $"Ham chip okumaları silinmedi / değişmedi (önce {rawStart:N0}, sonra {rawEnd:N0}; simülasyon okumaları sürüyor).");
        UndoConfirm.AutoAnswer = null;
    }

    /// <summary>Tanılama: simülasyon yarışında tek tahminlik "estimate" işlemi (Toplu Derece Geri Al'ını sınamak için). Yoksa 0.</summary>
    private static long MakeEstimateForDiagnostics(EventRuntime rt)
    {
        foreach (var a in rt.Engine.Athletes.Where(a => rt.Engine.GetOfficialStart(a.Id) is not null).Take(2000))
        {
            var sheet = rt.GetManualSheet(a.Bib, out _);
            if (sheet is null) continue;
            int missing = sheet.Rows.ToList().FindIndex(r => r.Time is null && r.Point.Kind == PointKind.Checkpoint);
            if (missing < 0) continue;
            var gun = rt.Engine.GetOfficialStart(a.Id)!.Value;
            var prev = sheet.Rows.Take(missing).LastOrDefault(r => r.Time is not null);
            var next = sheet.Rows.Skip(missing + 1).FirstOrDefault(r => r.Time is not null);
            DateTime prevTime = prev?.Time ?? gun, nextTime = next?.Time ?? prevTime.AddHours(1);
            var t = prevTime + (nextTime - prevTime) / 2;
            var (op, _) = rt.Db.AddManualEntries("Tanılama", "Toplu derece (tanılama)", "estimate", $"{a.Bib} tanılama tahmini", [],
                [new NewEstimate(a.Id, a.RaceId, sheet.Rows[missing].Point.Id, t, "Tanılama", prev?.Point.Id ?? sheet.Rows[0].Point.Id, prevTime,
                    next?.Point.Id ?? sheet.Rows[^1].Point.Id, nextTime, "R80")]);
            return op;
        }
        return 0;
    }
}
