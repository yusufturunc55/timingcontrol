using System.IO;
using System.Text;
using System.Windows;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r15): Mesafe Düzenle penceresindeki yeni alanlar (Gun Time, Durum, Select Lap Type, başlangıç, Min / Max
    /// Lap Time, Lap Distance), ana tablodaki F.Lap sütunu (Gun, Mat, F.Lap, ara süreler), Cumulative / Lap Time / Mat başlangıcı
    /// değerleri, şüpheli etap işareti ve resmi Gun / Mat Time'ın değişmediği. Yalnızca --demo SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision15DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => Vm.Races.Any(c => c.IsRace), 15000);
        var race = rt.Engine.Races.Where(r => r.DistanceM > 0).OrderByDescending(r => r.DistanceM).First();
        var cps = rt.Engine.Checkpoints.ToList();
        int i5 = cps.FindIndex(p => p.Name == "5K"), i10 = cps.FindIndex(p => p.Name == "10K");
        // Simülasyon akmaya devam eder; karşılaştırma için 5K ve 10K'yı geçmiş, start matı okunmuş bir sporcu seçilir.
        await WaitFor(() => PickRunner() is not null, 20000);
        int athleteId = PickRunner()!.Value;
        int? PickRunner() => rt.Engine.Athletes.Where(a => a.RaceId == race.Id).Select(a => a.Id)
            .FirstOrDefault(id => rt.Engine.GetResult(id) is { } r && r.Splits[i5] is not null && r.Splits[i10] is not null && rt.Engine.GetChipStart(id) is not null) is int x and > 0 ? x : null;
        var official = rt.Engine.Races.Where(r => r.Id == race.Id).Select(r => r).Single();

        // ---- 1) Ana tablo: Gun, Mat, F.Lap, ara süreler; varsayılan Cumulative (önceki değerler)
        Pump();
        var headers = AthleteGrid.Columns.Where(c => c.Visibility == Visibility.Visible).OrderBy(c => c.DisplayIndex).Select(c => c.Header?.ToString() ?? "").ToList();
        int gunAt = headers.IndexOf(Loc.T("Col.Gun")), matAt = headers.IndexOf(Loc.T("Col.MatTime")), flapAt = headers.IndexOf("F.LAP");
        Ok(gunAt >= 0 && matAt == gunAt + 1 && flapAt == matAt + 1 && headers[flapAt + 1] == Loc.T("Col.Passes"), // Revizyon 17: ara süreler tek Geçiş Süreleri sütununda
            $"Ana tablo sütun sırası: {string.Join(" | ", headers.Skip(Math.Max(0, gunAt)).Take(5))} …");
        var r0 = rt.Engine.GetResult(athleteId)!;
        var chipStart = rt.Engine.GetChipStart(athleteId)!.Value;
        var gun = official.GunTime!.Value;
        var row = Vm.Rows.Single(x => x.A.Id == athleteId);
        Ok(official.LapType == LapType.Cumulative && official.SplitBase == SplitBase.Gun && row[i10] == TimeFormat.Lap(r0.Splits[i10]),
            $"Varsayılan Cumulative (Gun): {row.Bib} 5K {row[i5]}, 10K {row[i10]} — önceki ara süreyle aynı.");
        var expectedFirst = gun + r0.Splits[i5]!.Value - chipStart;
        Ok(r0.FirstLap == expectedFirst && row.FirstLap == TimeFormat.Lap(expectedFirst),
            $"F.Lap = start matı ({chipStart:HH:mm:ss.ff}) → ilk TP (5K) = {row.FirstLap}.");

        // ---- 2) Pencere: yeni alanlar; Lap Time + Mat başlangıcı + Max Lap Time kaydı
        var w = ShowDistanceEditor(race.Id, modal: false);
        await WaitFor(() => w.IsVisible, 10000);
        Pump();
        Ok(w.LapTypeValue == LapType.Cumulative && w.SplitBaseValue == SplitBase.Gun && w.MinLapText == "00:00:00" && w.MaxLapText == "00:00:00"
           && w.LapDistanceText == "0" && w.GunText == gun.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
            $"Pencere: Gun Time {w.GunText}, Lap Type {w.LapTypeValue}, başlangıç {w.SplitBaseValue}, Min {w.MinLapText}, Max {w.MaxLapText}, Lap Distance {w.LapDistanceText} (varsayılanlar).");
        SaveWindowImage(w, Path.Combine(outDir, "r15-01-pencere.png"));

        w.MaxLapText = "-01:00";
        string? bad = w.SaveForDiagnostics();
        w.MaxLapText = "00:10:00";
        w.MinLapText = "00:20:00";
        string? bad2 = w.SaveForDiagnostics();
        Ok(bad is not null && bad2 is not null && rt.Engine.Races.Single(r => r.Id == race.Id) == official,
            $"Hatalı değerler kaydedilmedi: \"{bad}\" / \"{bad2}\".");

        w.LapTypeValue = LapType.LapTime;
        Ok(!w.SplitBaseEnabled && w.SplitBaseValue == SplitBase.Gun, "Zaman referansı Gun Time (resmi start); Mat seçilemez (Revizyon 85).");
        w.MinLapText = "00:00:00";
        var leg10 = r0.Splits[i10]!.Value - r0.Splits[i5]!.Value;
        int maxSeconds = (int)Math.Floor(leg10.TotalSeconds) - 1; // 10K etabını şüpheli yapacak sınır
        w.MaxLapText = MainWindowDuration(maxSeconds);
        w.LapDistanceText = "1000";
        Pump();
        string? saved = w.SaveForDiagnostics();
        Pump();
        var now = rt.Engine.Races.Single(r => r.Id == race.Id);
        Ok(saved is null && now.LapType == LapType.LapTime && now.SplitBase == SplitBase.Gun && now.MaxLapSeconds == maxSeconds && now.LapDistanceM == 1000
           && now.GunTime == official.GunTime && now.DistanceM == official.DistanceM,
            $"Kaydedildi: Lap Time, Gun başlangıcı, Max {MainWindowDuration(maxSeconds)}, Lap Distance 1000 m (resmi start ve uzunluk aynı).");
        SaveWindowImage(w, Path.Combine(outDir, "r15-02-kaydedildi.png"));
        w.CloseForDiagnostics();

        rt.RecalculateNow();
        await WaitFor(() => Vm.Rows.Single(x => x.A.Id == athleteId)[i10] == TimeFormat.Lap(leg10) + AthleteRow.SuspectMark, 10000);
        Pump();
        var r1 = rt.Engine.GetResult(athleteId)!;
        row = Vm.Rows.Single(x => x.A.Id == athleteId);
        var leg5 = r0.Splits[i5]!.Value;   // Revizyon 85: ilk etap resmi starttan
        Ok(row[i5].StartsWith(TimeFormat.Lap(leg5), StringComparison.Ordinal) && row[i10] == TimeFormat.Lap(leg10) + AthleteRow.SuspectMark,
            $"Lap Time (Gun başlangıcı): {row.Bib} 5K {row[i5]} (resmi starttan), 10K {row[i10]} (5K → 10K; Max sınırını aşıyor → ⚠).");
        Ok(r1.GunTime == r0.GunTime && r1.MatTime == r0.MatTime && r1.Status == r0.Status && r1.Splits[i10] == r0.Splits[i10],
            $"Resmi Gun Time / Mat Time / durum ve motorun ara geçişleri değişmedi (Gun {TimeFormat.Gun(r1.GunTime)}).");
        var other = rt.Engine.Races.First(r => r.Id != race.Id && r.DistanceM > 0);
        Ok(other.LapType == LapType.Cumulative && other.MaxLapSeconds == 0,
            $"Ayarlar mesafe başına bağımsız: \"{other.Name}\" hâlâ Cumulative, sınır yok.");
        SaveWindowImage(this, Path.Combine(outDir, "r15-03-ana-tablo.png"));

        // ---- 3) Geri al (simülasyon dosyası): Cumulative, sınır yok
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { LapType = LapType.Cumulative, SplitBase = SplitBase.Gun, MaxLapSeconds = 0, LapDistanceM = 0 });
        rt.RecalculateNow();
        await WaitFor(() => Vm.Rows.Single(x => x.A.Id == athleteId)[i10] == TimeFormat.Lap(rt.Engine.GetResult(athleteId)!.Splits[i10]), 10000);
        Ok(Vm.Rows.Single(x => x.A.Id == athleteId)[i10] == TimeFormat.Lap(r0.Splits[i10]), "Cumulative'e dönünce tablo önceki değerleri gösteriyor.");
        return report.ToString();
    }

    private static string MainWindowDuration(int seconds) => DistanceEditorWindow.DurationText(seconds);
}
