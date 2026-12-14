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
    /// Tanılama (--r26): YBT Asistan. Yalnızca --demo SİMÜLASYON yarışında çalışır.
    /// <list type="bullet">
    /// <item>Bir ara noktanın (TP) sanal reader'ları kesilir → o noktada eksik geçişler oluşur (gerçek kesinti benzetimi; ham okuma silinmez).</item>
    /// <item>Panel bağımsız pencere olarak açılır; komutlar arka planda işlenir; ana pencere kullanılabilir kalır.</item>
    /// <item>Eksik geçiş sorgusu → tahmin önizlemesi → "Onayla ve Uygula" → Geçiş Süreleri'nde turuncu "~" ve ipucu; Gun / Mat / ham okuma değişmez.</item>
    /// <item>"Son yaptığın işlemi geri al" → "~" kalkar; tanımsız komut işlem yapmaz; denetim raporu üretilir.</item>
    /// </list>
    /// </summary>
    public async Task<string> RunRevision26DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => Vm.Races.Any(c => c.IsRace) && Vm.Rows.Count > 0, 15000);
        var engine = rt.Engine;
        // Revizyon 34: toplu tahmin ödül kuralı tanımsızken yapılmaz; bu tanılamada ödül yok (0) olarak tanımlanır.
        foreach (var race in engine.Races) rt.SaveAwardRules(new Timing.App.Manual.AwardRules(race.Id, 0, 0, 0, 0, 0, 0));
        var courseCps = engine.Races.SelectMany(r => engine.GetCourseLayout(r.Id)).Where(p => p.Kind == PointKind.Checkpoint).DistinctBy(p => p.Id).ToList();
        // Demo süresi sonunda yavaş sporcular henüz son ara noktaya gelmemiştir: en uzak TP kesilir, sporcular Finish yaptıkça eksik geçiş oluşur.
        var cp = courseCps.OrderByDescending(p => p.DistanceM).First();
        var cut = rt.Readers.Where(r => r.Config.PointId == cp.Id).ToList();
        foreach (var r in cut) await rt.DisconnectAsync(r.Config.Id);
        Ok(cut.Count > 0, $"Kesinti benzetimi: \"{cp.Name}\" noktasının {cut.Count} sanal reader'ı bağlantısı kesildi (ham okuma silinmez).");
        await WaitFor(() => rt.Assistant.MissingAt(cp, null).Count >= 5, 60000);
        await rt.DisconnectAllAsync();
        await rt.FlushAsync(TimeSpan.FromSeconds(10));
        rt.RecalculateNow();
        await Task.Delay(1500);
        Pump();
        int missing = rt.Assistant.MissingAt(cp, null).Count;
        Ok(missing > 0, $"{cp.Name}: sonraki noktalardan geçip burada okunmayan {missing} sporcu.");
        if (missing == 0) return report.ToString();
        long raw = rt.Db.StreamTagReads((_, _, _) => { });
        var official = engine.Athletes.ToDictionary(a => a.Id, a => engine.GetResult(a.Id)!);

        // ---- 1) Düğme ve panel
        Ok(_assistantButton is { IsVisible: true } b && b.ActualWidth > 40 && b.HorizontalAlignment == HorizontalAlignment.Right && b.VerticalAlignment == VerticalAlignment.Bottom,
            "Sağ altta turuncu YBT Asistan düğmesi görünür.");
        var w = ShowAssistant();
        await Task.Delay(600);
        Pump();
        Ok(w.IsVisible && w.Owner is null && w.ResizeMode == ResizeMode.CanResize && w.ShowInTaskbar && IsEnabled,
            $"Panel bağımsız pencere (\"{w.Title}\"), boyutlandırılabilir, simge durumuna küçültülebilir; ana pencere kullanılabilir.");

        // ---- 2) Sorgular
        int ops = rt.Db.GetAssistantOperations().Count;
        await w.SubmitAsync("bugün hava nasıl olacak");
        Ok(w.LastReplyText.Contains("anlayamadım", StringComparison.Ordinal) && w.CurrentPreview is null && rt.Db.GetAssistantOperations().Count == ops,
            "Tanımsız komut: \"anlayamadım\", işlem yapılmadı.");
        await w.SubmitAsync($"{cp.Name} noktasındaki eksik geçişleri bul.");
        Ok(w.LastReplyText.Contains($"okunmayan {missing:N0} sporcu", StringComparison.Ordinal), "Eksik geçiş sorgusu: " + w.LastReplyText.Split('\n')[0]);
        await w.SubmitAsync("Yarıştaki bütün uyarıları kontrol et.");
        Ok(w.LastReplyText.StartsWith("Yarış denetimi", StringComparison.Ordinal) && w.LastReplyText.Contains(cp.Name, StringComparison.Ordinal),
            "Denetim: " + w.LastReplyText.Split('\n')[0]);
        File.WriteAllText(Path.Combine(outDir, "r26-denetim.txt"), w.LastReplyText, Encoding.UTF8);

        // ---- 3) Tahmin önizlemesi ve onay
        await w.SubmitAsync($"{cp.Name} eksik geçişlerini tahmin et");
        var preview = w.CurrentPreview;
        Ok(preview is { CanApply: true } && preview.Changes > 0 && preview.Details.Contains("Etkilenecek sporcu", StringComparison.Ordinal) && rt.Db.GetEstimates(activeOnly: false).Count == 0,
            $"Önizleme: {preview?.Title}; hesaplanamayan {preview?.NotComputable}; önizleme hiçbir şey yazmadı.");
        Pump();
        await Task.Delay(300);
        SaveWindowImage(w, Path.Combine(outDir, "r26-onizleme.png"));
        await w.ConfirmAsync();
        int active = rt.Db.GetEstimates(activeOnly: true).Count;
        Ok(active > 0 && active == preview?.Changes, $"Onaylandı: {active} tahmini geçiş eklendi ({w.LastReplyText.Split('.')[0]}).");
        await WaitFor(() => AthleteRow.Estimates.Count == active, 10000);
        Pump();

        // ---- 4) Geçiş Süreleri gösterimi
        var est = rt.Db.GetEstimates(activeOnly: true).First();
        var row = Vm.Rows.First(r => r.A.Id == est.AthleteId);
        int idx = engine.GetCourseLayout(row.A.RaceId).ToList().FindIndex(p => p.Id == est.PointId);
        var cell = row.Passes[idx];
        Ok(cell.Estimated && cell.Text.StartsWith('~') && cell.Tip.Contains("TAHMİNİ GEÇİŞ", StringComparison.Ordinal) && cell.Tip.Contains("Onaylayan", StringComparison.Ordinal)
           && ReferenceEquals(cell.Brush, Theme.Brush("AccentBrush")),
            $"{row.Bib}: Geçiş Süreleri'nde \"{cell.Text.TrimEnd(',')}\" turuncu; ipucunda yöntem / önceki / sonraki / onaylayan.");
        var times = row.R.CourseTimes!;
        var passes = row.R.CoursePasses!;
        int k = Enumerable.Range(0, passes.Length).First(i => passes[i] is not null && times[i] is not null);
        Ok(cell.Text.TrimEnd(',') == "~" + AthleteRow.PassText(est.Time - (times[k]!.Value - passes[k]!.Value)),
            $"Tahmin, mesafenin hesap biçimiyle gösteriliyor (tahmini saat {est.Time:HH:mm:ss}).");
        var others = row.Passes.Where((c, i) => i != idx).ToList();
        Ok(others.All(c => !c.Estimated) && row.Passes.Count == engine.GetCourseLayout(row.A.RaceId).Count, "Diğer noktalar gerçek değerleriyle, sıra kaymadı.");
        Ok(engine.Athletes.All(a => engine.GetResult(a.Id) is { } r && r.GunTime == official[a.Id].GunTime && r.MatTime == official[a.Id].MatTime && r.ReadCount == official[a.Id].ReadCount)
           && rt.Db.StreamTagReads((_, _, _) => { }) == raw && engine.GetResult(row.A.Id)!.CourseTimes![idx] is null,
            $"Gun / Mat Time, okuma sayaçları ve ham okumalar ({raw:N0}) değişmedi; tahmin motora verilmedi.");

        AthleteGrid.SelectedItem = row;
        AthleteGrid.ScrollIntoView(row, AthleteGrid.Columns.FirstOrDefault(c => c.SortMemberPath == ColumnDef.PassesKey));   // Geçiş Süreleri görünsün
        Pump();
        await Task.Delay(800);
        Pump();
        SaveWindowImage(this, Path.Combine(outDir, "r26-sonuclar.png"));
        SaveWindowImage(w, Path.Combine(outDir, "r26-asistan.png"));

        // ---- 5) Geri al
        UndoConfirm.AutoAnswer = (_, _) => true;   // Revizyon 80: "geri al" komutu da onay penceresinden geçer
        await w.SubmitAsync("Son yaptığın işlemi geri al.");
        UndoConfirm.AutoAnswer = null;
        Ok(UndoConfirm.ShownCount > 0, "Revizyon 80: \"geri al\" komutu önce onay penceresini açtı.");
        await WaitFor(() => AthleteRow.Estimates.Count == 0, 10000);
        Pump();
        Ok(rt.Db.GetEstimates(activeOnly: true).Count == 0 && rt.Db.GetEstimates(activeOnly: false).Count == active && !row.Passes[idx].Estimated
           && row.Passes[idx].Text.StartsWith(AthleteRow.NotPassed, StringComparison.Ordinal),
            $"Geri alındı: \"~\" kalktı, {active} tahmin geçmişte \"geri alındı\" olarak duruyor.");
        Ok(rt.Assistant.History().Count >= 10, $"Sohbet geçmişi yarış veritabanında ({rt.Assistant.History().Count} mesaj).");
        w.Close();
        return report.ToString();
    }
}
