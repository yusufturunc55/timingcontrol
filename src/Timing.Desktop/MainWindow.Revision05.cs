using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r05): Revizyon 05 akışını gerçek pencerelerle sürer — 25.000 göğüs numaralı Tag List onayı ("Kayıtsız"
    /// satırlar), Kayıtsız chip geçişi, Excel başlangıç listesinin içe aktarılması (Tag List'te olmayanlar eklenmez),
    /// aynı listenin tekrar içe aktarılması, ana tablo ve Koşu Listesi'nde Chip ID sütunu olmaması ve arayüzün yanıt vermesi.
    /// Yalnızca --demo SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision05DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        using var watchdog = new UiWatchdog(Dispatcher);
        using var driver = new R04Driver { Watchdog = watchdog };
        const long Smooth = 500;
        const int N = 25_000;
        static string ChipOf(int bib) => "05E0" + bib.ToString("D8");

        // ---- Tag List (TagMap biçimi: Tag / Num başlıkları). Hatalı dosya: 30001..55000 karışık sırada, 500 tekrar okuma,
        //      99999 iki chipe atanmış (çakışma) → onaylanamaz. Düzeltilmiş dosya: aynı numaralar birer kez + 99999 tek chip.
        string tagPath = Path.Combine(outDir, "r05-taglist-25000-hatali.csv");
        string fixedTagPath = Path.Combine(outDir, "r05-taglist-25000-duzeltilmis.csv");
        string startList = Path.Combine(outDir, "r05-baslangic-listesi.xlsx");
        await Task.Run(() =>
        {
            var rnd = new Random(5);
            var bibs = Enumerable.Range(30_001, N).OrderBy(_ => rnd.Next()).ToList();
            var sb = new StringBuilder("Tag;Num\n");
            foreach (int b in bibs) sb.Append(ChipOf(b)).Append(';').Append(b).Append('\n');
            var clean = new StringBuilder(sb.ToString()).Append("05E099999991;99999\n\n\n"); // dosya sonundaki boş satırlar sayılmaz
            foreach (int b in bibs.Take(500)) sb.Append(ChipOf(b)).Append(';').Append(b).Append('\n'); // tekrar okunanlar
            sb.Append("05E099999991;99999\n05E099999992;99999\n");
            File.WriteAllText(tagPath, sb.ToString(), new UTF8Encoding(false));
            File.WriteAllText(fixedTagPath, clean.ToString(), new UTF8Encoding(false));

            // Başlangıç listesi: 30001..50000 (30001 iki kez → tekrarlanan) + Tag List'te olmayan 5 sporcu.
            string[] header = ["Göğüs No", "Ad", "Soyad", "Cinsiyet", "Kategori", "Mesafe", "Ülke", "Kulüp"];
            var rows = Enumerable.Range(30_001, 20_000)
                .Select(i => (IReadOnlyList<string>)[i.ToString(), "Ad" + i, "Soyad" + i, i % 2 == 0 ? "K" : "E", i % 2 == 0 ? "K30-34" : "E30-34", "10K", "TUR", "Kulüp " + (i % 40)])
                .Append(["30001", "Tekrar", "Kişi", "E", "E30-34", "10K", "TUR", ""])
                .Concat(Enumerable.Range(70_001, 5).Select(i => (IReadOnlyList<string>)[i.ToString(), "Listede", "Yok" + i, "E", "", "10K", "TUR", ""]));
            Xlsx.Write(startList, "Başlangıç", header, rows);
        });
        int athletes0 = rt.Engine.AthleteCount;

        // Karşılaştırma: aynı pencerenin Tag List'ten ÖNCE (yalnızca demo kayıtlarıyla) açılış süresi.
        var swBase = Stopwatch.StartNew();
        var baseLive = new LivePassesWindow(this);
        baseLive.Show();
        long baseShowMs = swBase.ElapsedMilliseconds;
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        long baseTotalMs = swBase.ElapsedMilliseconds;
        baseLive.Close();
        report.AppendLine($"[BİLGİ] Karşılaştırma: Canlı Geçişler penceresi {athletes0:N0} kayıtla açılış {baseShowMs} ms (ilk çizim dahil {baseTotalMs} ms).");
        long raw0 = rt.Db.RawCount;

        // ---- 1) Tag List veri kontrolü penceresi → Onayla (arka planda, ilerleme penceresiyle)
        var tOpen = DateTime.Now;
        var (file, inspection) = await Task.Run(() => rt.AttachTagList(tagPath));
        _ = inspection;
        var tagWindow = new TagListImportWindow(this, rt, file);
        ShowModalForDiagnostics(tagWindow);
        await WaitFor(() => tagWindow.IsVisible, 10000);
        await tagWindow.AnalysisTask;
        Pump();
        SaveWindowImage(tagWindow, Path.Combine(outDir, "r05-01-taglist-kontrol.png"));
        await Task.Delay(300);
        long openBlock = watchdog.MaxBlockBetween(tOpen, DateTime.Now, overlapping: true);
        var an = tagWindow.AnalysisForDiagnostics!;
        Ok(openBlock < Smooth, $"Tag List penceresi açılıp otomatik analiz edilirken (25.502 satır) en uzun arayüz beklemesi {openBlock} ms.");
        // Revizyon 08: tekrar okuma ve çakışma varken onay kesinlikle kapalı; düğme yoluyla da, doğrudan çalışma zamanı çağrısıyla da onay verilmez.
        Ok(an.TotalRecords == N + 502 && an.UniqueChips == N + 2 && an.MultiReadChips == 500 && !an.CanApprove && !tagWindow.ApproveEnabledForDiagnostics
           && tagWindow.DetectionForDiagnostics?.Mapping is { HasHeader: true, ChipColumn: 0, BibColumn: 1 },
            $"Hatalı Tag List (Tag/Num otomatik tanındı): toplam {an.TotalRecords:N0}, benzersiz {an.UniqueChips:N0}, tekrar okunan {an.MultiReadChips:N0} → onay düğmesi kapalı. Durum: \"{tagWindow.StatusForDiagnostics}\"");
        await tagWindow.ApproveForDiagnostics();
        bool runtimeRefused = false;
        try { rt.ApproveTagList(file.Id, tagWindow.DetectionForDiagnostics!.Mapping!); }
        catch (InvalidOperationException) { runtimeRefused = true; }
        Ok(tagWindow.Result is null && runtimeRefused && rt.Engine.AthleteCount == athletes0,
            $"Tekrar okumalı Tag List hiçbir yoldan onaylanamadı (düğme ve doğrudan çağrı); kayıt sayısı değişmedi ({rt.Engine.AthleteCount:N0}).");

        // Kullanıcı dosyayı düzeltip aynı pencereden yeniden yükler (tekrarlar otomatik silinmez; düzeltilmiş dosya yeni kayıt olarak saklanır).
        await tagWindow.ReloadForDiagnostics(fixedTagPath);
        Pump();
        SaveWindowImage(tagWindow, Path.Combine(outDir, "r05-01b-taglist-duzeltilmis.png"));
        an = tagWindow.AnalysisForDiagnostics!;
        Ok(an.CanApprove && an.TotalRecords == N + 1 && an.UniqueChips == N + 1 && an.MultiReadChips == 0 && tagWindow.ApproveEnabledForDiagnostics
           && an.BibRows.Count == N + 1 && an.BibRows[0].Bib == "30001" && an.BibRows[^1].Bib == "99999" && tagWindow.PreviewRowsForDiagnostics == N + 1,
            $"Düzeltilmiş Tag List: {an.BibRows.Count:N0} göğüs numarası ({an.BibRows[0].Bib} … {an.BibRows[^1].Bib}); dosya sonundaki boş satırlar sayılmadı; onay açık. Durum: \"{tagWindow.StatusForDiagnostics}\"");
        var sw = Stopwatch.StartNew();
        var t0 = DateTime.Now;
        await tagWindow.ApproveForDiagnostics();
        long approveMs = sw.ElapsedMilliseconds;
        driver.Sync();
        var result = tagWindow.Result;
        long block = watchdog.MaxBlockBetween(t0, DateTime.Now);
        Ok(result is { Created: N + 1, Linked: N + 1 } && rt.Engine.AthleteCount == athletes0 + N + 1 && driver.MaxProgress == 100 && driver.WorkBlockMs < Smooth,
            $"Onay: {result?.Created:N0} 'Kayıtsız' satır eklendi ({result?.Linked:N0} satıra chip bağlandı); {approveMs} ms, " +
            $"ilerleme %{driver.MaxProgress}; iş sırasında en uzun arayüz beklemesi {driver.WorkBlockMs} ms (toplam {block} ms).");
        if (tagWindow.IsVisible) tagWindow.Close();
        var created = rt.Engine.Athletes.Where(a => a.Id > 0 && int.TryParse(a.Bib, out int b) && b >= 30_001 && b <= 99_999).ToList();
        Ok(created.All(a => a.IsUnregistered && a.DisplayName == "Kayıtsız" && a.Country == "" && a.Club == "" && a.AgeCategory == ""),
            "Tüm yeni satırlarda Ad Soyad = \"Kayıtsız\"; kategori, ülke, kulüp boş (bilgi uydurulmadı).");
        var ordered = created.OrderBy(a => a.Id).Select(a => a.Bib).ToList();
        Ok(ordered.SequenceEqual(ordered.OrderBy(b => b, BibComparer.Instance)), "Satırlar göğüs numarasına göre küçükten büyüğe oluşturuldu (Tag List'teki karışık sıra kullanılmadı).");
        Ok(rt.Engine.FindByBib("29999") is null && rt.Engine.FindByBib("55001") is null, "Tag List'te olmayan numara kendiliğinden oluşturulmadı.");
        Ok(rt.Engine.FindByBib("30500")!.ChipId == ChipOf(30_500) && rt.Engine.FindByBib("99999")!.ChipId == "05E099999991",
            "Chip ID arka planda satıra bağlandı (düzeltilmiş dosyadaki tek chip).");

        // ---- 2) Ana tablo ve Koşu Listesi: Chip ID sütunu yok, Kayıtsız gösterilir, mesafe boş
        await WaitFor(() => Vm.Rows.Count == rt.Engine.AthleteCount, 15000);
        var headers = AthleteGrid.Columns.Select(c => c.Header?.ToString() ?? "").ToList();
        var mainRow = Vm.Rows.FirstOrDefault(r => r.Bib == "50001");
        Ok(!headers.Contains(Loc.T("Col.Chip")) && mainRow is { Name: "Kayıtsız", RaceName: "" },
            $"Ana sporcu tablosu: Chip ID sütunu yok ({string.Join(", ", headers.Where(h => h.Length > 0).Take(8))} …); 50001 → \"{mainRow?.Name}\", mesafe \"{mainRow?.RaceName}\".");
        var tLive = DateTime.Now;
        var swLive = Stopwatch.StartNew();
        var live = new LivePassesWindow(this);
        long ctorMs = swLive.ElapsedMilliseconds;
        live.Show();
        long showMs = swLive.ElapsedMilliseconds - ctorMs;
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        long renderMs = swLive.ElapsedMilliseconds - ctorMs - showMs;
        await WaitFor(() => live.RunRowsForDiagnostics.Count == rt.Engine.AthleteCount, 15000);
        await Task.Delay(300);
        long liveBlock = watchdog.MaxBlockBetween(tLive, DateTime.Now, overlapping: true);
        report.AppendLine((liveBlock < Smooth ? "[OK] " : "[BİLGİ] ") + $"Canlı Geçişler penceresi {rt.Engine.AthleteCount:N0} satırlık Koşu Listesi ile açıldı; en uzun arayüz beklemesi {liveBlock} ms (düzeltmeden önce ~10 sn). Açılış adımları: oluşturma {ctorMs} ms, gösterme {showMs} ms, ilk çizim {renderMs} ms; bağlama: {live.BindTimingForDiagnostics}.");
        live.SelectTab(0);
        Pump();
        SaveWindowImage(live, Path.Combine(outDir, "r05-02-kosu-listesi-kayitsiz.png"));
        var runHeaders = live.RunColumnHeadersForDiagnostics;
        var runRow = live.RunRowsForDiagnostics.FirstOrDefault(r => r.A.Bib == "50001");
        Ok(!runHeaders.Any(h => h.Contains("CHIP ID")) && runRow is { Name: "Kayıtsız", Race: "" },
            $"Koşu Listesi: Chip ID sütunu yok ({string.Join(", ", runHeaders)}); 50001 → \"{runRow?.Name}\".");
        report.Append(live.RunListSelfCheck());

        // ---- 3) Kayıtsız chip geçişi (sanal reader kaydı): göğüs no + "Kayıtsız"
        var racePoint = rt.Engine.Points;
        int startReader = (rt.Readers.FirstOrDefault(r => racePoint.FirstOrDefault(p => p.Id == r.Config.PointId)?.Kind == PointKind.Start) ?? rt.Readers[0]).Config.Id;
        var now = rt.Now;
        long seq = 0;
        RawRead Raw(int reader, string chip, DateTime time)
        {
            var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, time));
            return new RawRead(reader, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, ++seq);
        }
        rt.Db.AppendReads([Raw(startReader, ChipOf(30_002), now.AddSeconds(5)), Raw(startReader, ChipOf(50_001), now.AddSeconds(6))]);
        rt.Rebuild();
        var passes = new LivePassTracker(rt.Engine).Initialize(5000);
        var unreg = passes.FirstOrDefault(p => p.Bib == "50001");
        Ok(unreg is { Name: "Kayıtsız", RaceName: "" }, $"Kayıtsız chip geçişi: göğüs no {unreg?.Bib}, ad \"{unreg?.Name}\" (chip arka plandaki bağlantıdan bulundu).");

        // ---- 4) Veri → İçe Aktar: başlangıç listesi (Excel) → eşleştirme raporu → kaydet
        var w = new AthleteImportWindow(this, rt);
        ShowModalForDiagnostics(w);
        await WaitFor(() => w.IsVisible, 10000);
        sw.Restart();
        t0 = DateTime.Now;
        bool loaded = await w.LoadFileAsync(startList);
        bool matched = loaded && await w.MatchForDiagnostics();
        var plan = w.PlanForDiagnostics;
        w.SelectReportTabForDiagnostics("Tag List'te Bulunamayan");
        Pump();
        SaveWindowImage(w, Path.Combine(outDir, "r05-03-eslestirme-raporu-tag-listte-yok.png"));
        Ok(matched && plan is { RestrictedToTagList: true, NotInTagList.Count: 5 } && plan.MatchedToRunList == 19_999 && plan.DuplicateBibs.Count == 2,
            $"Eşleştirme raporu: Tag List kaydı {plan?.RunListCount:N0}, içe aktarılan {plan?.TotalAthletes:N0}, eşleşen {plan?.MatchedToRunList:N0}, " +
            $"Tag List'te bulunamayan {plan?.NotInTagList.Count} ({string.Join(", ", plan?.NotInTagList.Select(i => i.Row.Bib) ?? [])}), tekrarlanan {plan?.DuplicateBibs.Count}, " +
            $"kayıtsız kalacak {plan?.UnregisteredRemaining.Count:N0}.");
        driver.ConfirmYes = true;
        int msgs = driver.Messages.Count;
        await w.SaveForDiagnostics();
        await WaitFor(() => !w.IsVisible, 10000);
        long importMs = sw.ElapsedMilliseconds;
        driver.Sync();
        block = watchdog.MaxBlockBetween(t0, DateTime.Now);
        int unregistered = rt.Engine.Athletes.Count(a => a.Bib.Length > 0 && a.IsUnregistered);
        Ok(w.Saved is { Added: 0, Updated: 19_999 } && rt.Engine.AthleteCount == athletes0 + N + 1 && rt.Engine.FindByBib("70001") is null && driver.WorkBlockMs < 2 * Smooth,
            $"Kaydedildi: {w.Saved?.Added} yeni, {w.Saved?.Updated:N0} Kayıtsız satır güncellendi; satır sayısı değişmedi ({rt.Engine.AthleteCount:N0}); " +
            $"Tag List'te olmayanlar eklenmedi; {importMs} ms; kayıt sırasında en uzun arayüz beklemesi {driver.WorkBlockMs} ms (toplam {block} ms; kayıt bitince ana tablo ve açık Koşu Listesi bir kez yeniden yüklenir).");
        string summary = driver.Messages.Skip(msgs).LastOrDefault(m => m.Contains("Eşleştirme kontrolü")) ?? "";
        Ok(summary.Contains("Toplam Tag List kaydı") && summary.Contains("Kayıtsız kalan göğüs no: " + unregistered.ToString("N0")) && summary.Contains("70001"),
            $"İçe aktarma sonunda kontrol bilgisi gösterildi → \"{Trim(summary, 400)}\"");
        var ad = rt.Engine.FindByBib("30002")!;
        Ok(ad is { FullName: "Ad30002 Soyad30002", Gender: "K", AgeCategory: "K30-34", Country: "TUR", Club: "Kulüp 2" } && ad.ChipId == ChipOf(30_002)
           && rt.Engine.Races.Single(r => r.Id == ad.RaceId).Name == "10K",
            "Eşleşen satır: Kayıtsız yerine ad soyad, mesafe, cinsiyet, kategori, ülke, kulüp yazıldı; Chip ID bağlantısı korundu.");
        Ok(rt.Engine.FindByBib("30001")!.IsUnregistered && rt.Engine.FindByBib("50001")!.IsUnregistered,
            "Tekrarlanan (30001) ve listede olmayan (50001) numaralar Kayıtsız kaldı.");

        // ---- 5) Canlı Geçişler / Koşu Listesi otomatik güncellendi; önceki geçiş sporcuya bağlandı; ham kayıt korundu
        var tAuto = DateTime.Now;
        await WaitFor(() => live.RunRowsForDiagnostics.FirstOrDefault(r => r.A.Bib == "30002")?.Name == "Ad30002 Soyad30002", 10000);
        await Task.Delay(500);
        long autoBlock = watchdog.MaxBlockBetween(tAuto.AddSeconds(-3), DateTime.Now, overlapping: true);
        report.AppendLine($"[BİLGİ] Kayıttan sonra ana tablo ve açık Koşu Listesi'nin otomatik yenilenmesi sırasında en uzun arayüz beklemesi {autoBlock} ms.");
        var runAfter = live.RunRowsForDiagnostics.FirstOrDefault(r => r.A.Bib == "30002");
        var passAfter = live.PassRowsForDiagnostics.FirstOrDefault(r => r.Bib == "30002");
        Ok(runAfter is { Name: "Ad30002 Soyad30002", Race: "10K" } && passAfter?.Name == "Ad30002 Soyad30002",
            $"Koşu Listesi ve Canlı Geçişler otomatik güncellendi: 30002 → \"{runAfter?.Name}\"; içe aktarmadan ÖNCE yapılmış geçiş artık sporcuya bağlı (\"{passAfter?.Name}\").");
        live.SelectTab(0);
        Pump();
        SaveWindowImage(live, Path.Combine(outDir, "r05-04-kosu-listesi-iceri-aktarildi.png"));
        live.Close();
        Ok(rt.Db.RawCount >= raw0 + 2, $"Ham okumalar korundu ve artmaya devam etti: {raw0:N0} → {rt.Db.RawCount:N0}.");

        // ---- 6) Aynı başlangıç listesi tekrar: mükerrer kayıt yok
        var w2 = new AthleteImportWindow(this, rt);
        ShowModalForDiagnostics(w2);
        await WaitFor(() => w2.IsVisible, 10000);
        await w2.LoadFileAsync(startList);
        await w2.MatchForDiagnostics();
        await w2.SaveForDiagnostics();
        await WaitFor(() => !w2.IsVisible, 10000);
        Ok(w2.Saved is { Added: 0 } && rt.Engine.AthleteCount == athletes0 + N + 1 && rt.Engine.Athletes.Count(a => a.FullName == "Ad30002 Soyad30002") == 1,
            $"Aynı liste ikinci kez: {w2.Saved?.Added} yeni, {w2.Saved?.Updated:N0} güncelleme; mükerrer sporcu yok.");

        // ---- 7) Kalıcılık: kayıtlar yerel veritabanında
        var stored = rt.Db.GetAthletes();
        Ok(stored.Count == rt.Engine.AthleteCount && stored.Single(a => a.Bib == "30002").FullName == "Ad30002 Soyad30002" && stored.Single(a => a.Bib == "30002").ChipId == ChipOf(30_002),
            $"Yerel veritabanı: {stored.Count:N0} kayıt; eşleştirmeler ve chip bağlantıları kaydedildi.");

        await WaitFor(() => Vm.Rows.Count == rt.Engine.AthleteCount, 15000);
        Pump();
        SaveWindowImage(this, Path.Combine(outDir, "r05-05-ana-tablo.png"));
        report.AppendLine($"200 ms üstü arayüz beklemeleri: {watchdog.Blocks.Count}");
        File.WriteAllLines(Path.Combine(outDir, "olaylar.txt"), driver.Events.Concat(["--- 200 ms üstü arayüz beklemeleri"]).Concat(watchdog.Blocks));
        return report.ToString();

        // Gerçek kullanımdaki gibi modal (ShowDialog) açılır; tanılama, iç ileti döngüsü sırasında devam eder.
        void ShowModalForDiagnostics(Window window) => Dispatcher.BeginInvoke(() => window.ShowDialog());

        static string Trim(string s, int max) => s.Length <= max ? s : s[..max] + "…";
    }
}
