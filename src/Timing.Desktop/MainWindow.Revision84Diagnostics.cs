using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Timing.App;
using Timing.Clock;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r84, --demo ile): fiziksel START ve Yarışı Sıfırla. Simülasyon reader'ı gerçek Time Stamp girişi olmadığından zaman damgası kaydı
    /// (belgedeki "ab..0a2c" biçimi) servis yoluna doğrudan verilir — gerçek düğme doğrulaması DEĞİLDİR (sahada ayrıca yapılır). Işık
    /// <see cref="EventRuntime.StartPrepLightOverride"/> ile (yalnızca simülasyonda). Yalnızca SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision84DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        _skipReaderQuestions = true;
        try
        {
            await WaitFor(() => rt.Readers.Count > 0 && rt.ConnectedCount == rt.Readers.Count, 30000);
            var reader = rt.CardReaders().FirstOrDefault(rt.HasStartRole);
            if (reader is null && rt.Engine.Points.FirstOrDefault(p => rt.StartRoleRacesAt(p.Id).Count > 0) is { } startPoint)
            {
                ShowAddReader("simülatör", startPoint.Id, 10000);
                reader = LastAddedReader?.Reader;
                if (reader is not null) await WaitFor(() => reader.State == Timing.Reader.ConnectionState.Connected, 10000);
            }
            Ok(reader is not null, $"START noktasında reader var: {reader?.Config.Name ?? "YOK"}.");
            if (reader is null) return report.ToString();
            var races = rt.StartRoleRacesAt(reader.Config.PointId).ToList();
            foreach (var race in races.Where(r => r.GunTime is not null)) rt.SetGun(race.Id, null, "r84 tanılama");   // yalnızca sanal veri
            Ok(races.Count >= 2, $"START reader'ını kullanan mesafeler: {string.Join(", ", races.Select(r => r.Name))}.");
            if (races.Count < 2) return report.ToString();
            var light = ReaderLightColor.Green;
            rt.StartPrepLightOverride = _ => new ReaderLight(light, light.ToString(), "tanılama");
            await WaitFor(() => Vm.Races.Count(c => c.IsRace) == rt.Engine.Races.Count, 5000);
            RefreshStartSelection();
            Pump();
            RaceCard? CardOf(Race r) => Vm.Races.FirstOrDefault(c => c.Id == r.Id);
            DateTime? GunOf(Race r) => rt.Engine.Races.Single(x => x.Id == r.Id).GunTime;
            await WaitFor(() => races.All(r => CardOf(r)?.ClockText == "--:--:--"), 5000);
            Pump();
            int pressNo = 0;
            PhysicalStartEvent PressAt(DateTime t)
            {
                // Aynı basış penceresi (3 sn reader zamanı) her basışta aşılsın diye zaman damgası ileri kaydırılmaz; her basış ayrı reader zamanı.
                pressNo++;
                string body = string.Create(CultureInfo.InvariantCulture, $"010a2c{t:yyMMdd}{(int)t.DayOfWeek:00}{t:HHmmss}{t.Millisecond / 10:x2}3182");
                string raw = "ab" + body + Lrc.Compute(body).ToString("x2");
                Ok(IpicoTimestamp.TryParse(raw, out var stamp), $"Basış {pressNo}: zaman damgası kaydı {raw} belgedeki biçimde.");
                var ev = rt.HandlePhysicalStart(reader.Config.Id, stamp!, DateTime.UtcNow);
                Pump();
                OnPhysicalStartHandled(ev);
                Pump();
                return ev;
            }
            DateTime lastPress = DateTime.MinValue;
            DateTime NextPressTime()
            {
                var t = rt.StartClockNow();
                if (t - lastPress < EventRuntime.SamePressWindow + TimeSpan.FromSeconds(1)) t = lastPress + EventRuntime.SamePressWindow + TimeSpan.FromSeconds(1);
                lastPress = t;
                return t;
            }

            // ---- 1) Sıfırla düğmesi: YARIŞ START'ın sağında, küçük, kırmızı, başlamış yarış yokken pasif
            var dock = (DockPanel)RaceStartButton.Parent;
            int iStart = dock.Children.IndexOf(RaceStartButton), iReset = dock.Children.IndexOf(RaceResetButton);
            Ok(DockPanel.GetDock(RaceResetButton) == Dock.Right && iReset >= 0 && iReset < iStart,
                "Yarışı Sıfırla düğmesi araç çubuğunda YARIŞ START'ın sağında.");
            Ok(RaceResetButton.Visibility == Visibility.Visible && !RaceResetButton.IsEnabled && (string)RaceResetButton.ToolTip == "Yarışı Sıfırla"
               && ReferenceEquals(RaceResetButton.Background, Theme.Brush("RedBrush")) && RaceResetButton.Width <= 40,
                "Düğme küçük, kırmızı, ipucu \"Yarışı Sıfırla\"; başlamış yarış yokken pasif.");

            // ---- 2) Hazırlık yokken fiziksel START: reddedilir, hiçbir şey başlamaz
            var none = PressAt(NextPressTime());
            Ok(!none.Accepted && none.Reason.Contains("seçili", StringComparison.Ordinal) && races.All(r => GunOf(r) is null),
                $"Hazır mesafe yokken fiziksel START reddedildi: {none.Reason}.");

            // ---- 3) Kırmızı ışıkta fiziksel START: reddedilir, neden bildirilir
            var a = races[0];
            var b = races[1];
            rt.SelectStartTarget(new StartPrepTarget(a.Id, 0, a.Name), "tanılama");
            light = ReaderLightColor.Red;
            var red = PressAt(NextPressTime());
            Ok(!red.Accepted && red.Reason.Contains("zamanı doğrulanmamış", StringComparison.Ordinal) && GunOf(a) is null,
                $"Reader zamanı doğrulanmamışken fiziksel START engellendi: {red.Reason}.");
            light = ReaderLightColor.Green;

            // ---- 4) Eski / yeniden gönderilen paket yeni yarış başlatmaz
            var staleAt = rt.StartClockNow().AddMinutes(-5);
            var stale = PressAt(staleAt);
            Ok(!stale.Accepted && stale.Reason.Contains("Eski ya da yeniden gönderilmiş", StringComparison.Ordinal) && GunOf(a) is null,
                "Geçmişten kalan zaman damgası (5 dk önce) START vermedi.");

            // ---- 5) Fiziksel START: yalnızca hazır mesafe, resmi Gun Start = reader zaman damgası, fare ile aynı arayüz sonucu
            RefreshStartSelection();
            var at = NextPressTime();
            var ok = PressAt(at);
            var expected = new DateTime(at.Year, at.Month, at.Day, at.Hour, at.Minute, at.Second).AddMilliseconds(at.Millisecond / 10 * 10);
            Ok(ok.Accepted && GunOf(a) == expected && GunOf(b) is null,
                $"Fiziksel START kabul edildi: {a.Name} resmi Gun Start {TimeFormat.DateClock(GunOf(a))} = reader zaman damgası; {b.Name} başlamadı.");
            await WaitFor(() => CardOf(a)?.ClockText is { } c && c != "--:--:--", 5000);
            Ok(CardOf(a)!.ClockText != "--:--:--" && (string)RaceStartButton.Content == "YARIŞ BAŞLADI",
                $"Kart kronometresi çalışıyor ({CardOf(a)!.ClockText}), araç çubuğu: {RaceStartButton.Content}.");
            Ok(RaceResetButton.IsEnabled, "Yarış başladı: Yarışı Sıfırla düğmesi etkin.");
            Ok(LastPhysicalStartShown?.Accepted == true, "Arayüz fiziksel START'ı aldı (kartlar / düğmeler yenilendi).");
            // İkinci basış resmi startı değiştirmez.
            var again = PressAt(NextPressTime());
            Ok(!again.Accepted && GunOf(a) == expected, $"İkinci basış başlamış yarışın resmi startını değiştirmedi ({again.Reason}).");
            SaveWindowImage(this, Path.Combine(outDir, "r84-01-fiziksel-start.png"));

            // ---- 6) İkinci mesafe fareyle; iki başlamış mesafe
            await Task.Delay(30);
            rt.SelectStartTarget(new StartPrepTarget(b.Id, 0, b.Name), "tanılama");
            RefreshStartSelection();
            var mouse = GiveRaceStartFromToolbar();
            Ok(mouse is not null && GunOf(b) == mouse.GunTime && GunOf(a) == expected, $"{b.Name} fareyle YARIŞ START: {TimeFormat.DateClock(GunOf(b))}; {a.Name} değişmedi.");

            // ---- 7) Onay penceresi (koyu tema, iki mesafe seçimi, Vazgeç varsayılan)
            var preview = rt.PreviewRaceReset();
            var dialog = new RaceResetDialog(this, preview, null, false);
            dialog.Show();
            Pump();
            Ok(dialog.Title.Contains("Yarışı Sıfırla", StringComparison.Ordinal) && ReferenceEquals(dialog.Background, Theme.Brush("PanelBrush")),
                "Onay penceresi koyu temalı (standart beyaz Windows uyarısı değil).");
            var texts = FindAll<TextBlock>(dialog).Select(t => t.Text).ToList();
            Ok(texts.Contains(RaceResetDialog.Question), "Soru: \"Yarışı sıfırlamak istediğinizden emin misiniz?\"");
            Ok((string)dialog.YesButton.Content == "Evet, Yarışı Sıfırla" && (string)dialog.NoButton.Content == "Vazgeç" && dialog.NoButton.IsDefault && dialog.NoButton.IsCancel
               && !dialog.YesButton.IsDefault, "Düğmeler \"Evet, Yarışı Sıfırla\" / \"Vazgeç\"; varsayılan ve ESC = Vazgeç.");
            Ok(dialog.Checks.Count == 2 && dialog.Checks.Values.All(c => c.IsEnabled && c.IsChecked == true),
                "Birden çok mesafe başladı: her mesafe için seçim kutusu.");
            Ok(texts.Any(t => t.StartsWith("Resmi start:", StringComparison.Ordinal)) && texts.Any(t => t.StartsWith("Geçen süre:", StringComparison.Ordinal))
               && texts.Any(t => t.StartsWith("Start alan sporcu:", StringComparison.Ordinal)) && texts.Any(t => t.StartsWith("Sıfırlanacak sonuçlar:", StringComparison.Ordinal)),
                "Pencere resmi start, geçen süre, start alan / finish yapan sporcu ve sıfırlanacak sonuçları gösteriyor.");
            SaveWindowImage(dialog, Path.Combine(outDir, "r84-02-sifirla-onay.png"));
            dialog.Close();

            // ---- 8) Vazgeç: hiçbir şey değişmez
            RaceResetConfirm.AutoAnswer = (_, _) => null;
            var cancel = ResetRaceFromToolbar();
            Ok(cancel is { Done: false } && GunOf(a) == expected && GunOf(b) == mouse!.GunTime, "Vazgeç: resmi startlar ve sonuçlar değişmedi.");

            // ---- 9) Yalnızca seçilen mesafe sıfırlanır
            long tagsBefore = reader.TagReads;
            RaceResetConfirm.AutoAnswer = (p, _) => [a.Id];
            var reset = ResetRaceFromToolbar();
            Pump();
            Ok(reset is { Done: true } && GunOf(a) is null && GunOf(b) == mouse!.GunTime,
                $"Yalnızca {a.Name} sıfırlandı; {b.Name} etkilenmedi.");
            await WaitFor(() => CardOf(a)?.ClockText == "--:--:--", 5000);
            Ok(CardOf(a)!.ClockText == "--:--:--", "Sıfırlanan mesafenin kronometresi durdu ve sıfırlandı.");
            Ok(rt.AttemptOf(a.Id).Attempt == 2 && rt.AttemptOf(a.Id).History.Single().Gun == expected, "Eski resmi start geçmişe alındı, yeni deneme 2.");
            Ok(reader.State == Timing.Reader.ConnectionState.Connected && reader.TagReads >= tagsBefore, "Reader bağlantısı kesilmedi, veri toplama sürüyor.");
            RefreshStartSelection();
            Ok(rt.IsStartPrepared(new StartPrepTarget(a.Id, 0, a.Name)) && CardOf(a)!.StartStateText == "START VERMEYE HAZIR",
                "Reader yeşil: sıfırlanan mesafe yeniden START bekliyor (turuncu).");
            rt.RecalculateNow();
            var athletes = rt.Engine.Athletes.Where(x => x.RaceId == a.Id).ToList();
            Ok(athletes.Count > 0 && athletes.All(x => rt.Engine.GetResult(x.Id) is { GunTime: null, OverallRank: null }),
                $"{a.Name}: {athletes.Count} sporcunun Gun Time / sıralaması boş; sporcular ve chip eşleştirmeleri duruyor.");
            SaveWindowImage(this, Path.Combine(outDir, "r84-03-sifirlandi.png"));

            // ---- 10) Sıfırlamadan sonra fiziksel START ile yeniden başlatma
            var restart = PressAt(NextPressTime());
            Ok(restart.Accepted && GunOf(a) == restart.Gun && restart.Gun > expected, $"Sıfırlamadan sonra fiziksel START: yeni resmi start {TimeFormat.DateClock(restart.Gun)}.");

            // ---- 11) Yeniden sıfırla, fareyle başlat
            RaceResetConfirm.AutoAnswer = (_, _) => [a.Id];
            var reset2 = ResetRaceFromToolbar();
            Pump();
            RefreshStartSelection();
            var mouse2 = GiveRaceStartFromToolbar();
            Ok(reset2 is { Done: true } && mouse2 is not null && GunOf(a) == mouse2.GunTime && rt.AttemptOf(a.Id).Attempt == 3,
                $"İkinci sıfırlamadan sonra fareyle START: deneme 3, resmi start {TimeFormat.DateClock(mouse2?.GunTime)}.");
        }
        catch (Exception ex)
        {
            report.AppendLine("[HATA] Tanılama hatası: " + ex);
        }
        finally
        {
            RaceResetConfirm.AutoAnswer = null;
            rt.StartPrepLightOverride = null;
            _skipReaderQuestions = false;
        }
        return report.ToString();
    }
}
