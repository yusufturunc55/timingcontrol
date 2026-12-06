using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>Tanılama yardımcıları (yalnızca komut satırı tanılama seçenekleriyle kullanılır; normal kullanımda çalışmaz).</summary>
public partial class MainWindow
{
    /// <summary>Tanılama: verilen sütuna göre sıralar ve süreyi (ms) döner.</summary>
    public long MeasureSort(string key)
    {
        var sw = Stopwatch.StartNew();
        SortByKey(key, false);
        return sw.ElapsedMilliseconds;
    }

    /// <summary>Tanılama: süzgeci yeniler ve süreyi (ms) döner.</summary>
    public long MeasureFilter()
    {
        var sw = Stopwatch.StartNew();
        RefreshFilter();
        return sw.ElapsedMilliseconds;
    }

    private void Pump() => Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void SaveImage(FrameworkElement content, Brush background, string path)
    {
        var visual = new DrawingVisual();
        var rect = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
        using (var ctx = visual.RenderOpen())
        {
            ctx.DrawRectangle(background, null, rect);
            ctx.DrawRectangle(new VisualBrush(content), null, rect);
        }
        var bitmap = new RenderTargetBitmap((int)rect.Width, (int)rect.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    internal static void SaveWindowImage(Window w, string path)
    {
        if (w.Content is FrameworkElement content) SaveImage(content, w.Background, path);
    }

    /// <summary>Tanılama: ana penceredeki beş sekmenin görüntüsünü kaydeder (Sporcu Detayı için ilk finisher seçilir).</summary>
    public int CaptureTabs(string outDir)
    {
        Directory.CreateDirectory(outDir);
        if (Rt is { } rt && Vm.Rows.FirstOrDefault(r => r.StatusValue == AthleteStatus.Finished) is { } finisher)
        {
            AthleteGrid.SelectedItem = finisher;
        }
        for (int i = 0; i < 5; i++)
        {
            Vm.SelectedTab = i;
            Pump();
            if (i == 3) LoadRawRows(null);
            Pump();
            SaveWindowImage(this, Path.Combine(outDir, $"sekme{i + 1}.png"));
        }
        Vm.SelectedTab = 1;
        Pump();
        return 5;
    }

    /// <summary>
    /// Tanılama: Ayarlar penceresini açar, her kategorinin görüntüsünü kaydeder, ardından gerçek kullanım yolunu sınar.
    /// </summary>
    public async Task<string> RunSettingsSmokeTestAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new System.Text.StringBuilder();
        var window = new SettingsWindow(Vm, this);
        window.Show();
        for (int i = 0; i < window.CategoryCount; i++)
        {
            window.SelectCategory(i);
            Pump();
            SaveWindowImage(window, Path.Combine(outDir, $"ayarlar{i + 1:00}.png"));
        }
        report.AppendLine($"{window.CategoryCount} kategori görüntülendi.");
        report.Append(await window.RunSelfTestAsync());
        window.Close();
        return report.ToString();
    }

    /// <summary>
    /// Tanılama (--r03): Revizyon 03 pencerelerini GERÇEK kullanım yoluyla açar, görüntülerini kaydeder ve sonuçları denetler.
    /// Yalnızca --demo ile oluşturulan geçici SİMÜLASYON yarışında çalıştırılır.
    /// </summary>
    public async Task<string> RunRevision03DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new System.Text.StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        void Shot(Window w, string name)
        {
            Pump();
            SaveWindowImage(w, Path.Combine(outDir, name));
        }

        // 1) Tag List (TagMap biçimi: Num = göğüs no, Tag = Chip ID). Önce hatalı dosya: tekrar okuma, çakışma, geçersiz chip,
        //    boş chip ve boş satır → onay kapalı. Sonra düzeltilmiş dosya aynı pencereden yüklenir: mevcut 3 + 6 yeni chip.
        var known = rt.Engine.Athletes.Where(a => a.ChipId.Length > 0).Take(3).ToList();
        var tl = new System.Text.StringBuilder("Num;Tag\n");
        foreach (var a in known) tl.Append(a.Bib).Append(';').Append(a.ChipId).Append('\n');
        var fixedTl = new System.Text.StringBuilder(tl.ToString())
            .Append("09001;05F000009001\n09002;05F000009002\n09003;05F000009003\n09010;05F000009004\n09020;05F000009005\n09030;05F000009006\n\n");
        tl.Append("09001;05F000009001\n09001;05F000009001\n09001;05F000009001\n"); // 3 kez okutulmuş
        tl.Append("09002;05F000009002\n09003;05F000009003\n");
        tl.Append("09010;05F000009004\n09011;05F000009004\n");                    // aynı chip → iki göğüs no
        tl.Append("09020;05F000009005\n09020;05F000009006\n");                    // aynı göğüs no → iki chip
        tl.Append("09030;XYZ\n\n09031;\n");                                       // geçersiz + boş satır + chip boş
        string tagPath = Path.Combine(outDir, "ornek-taglist-hatali.txt");
        string fixedPath = Path.Combine(outDir, "ornek-taglist-duzeltilmis.txt");
        File.WriteAllText(tagPath, tl.ToString(), new System.Text.UTF8Encoding(false));
        File.WriteAllText(fixedPath, fixedTl.ToString(), new System.Text.UTF8Encoding(false));
        int before = rt.Engine.AthleteCount;
        var (file, _) = rt.AttachTagList(tagPath);
        var tagWindow = new TagListImportWindow(this, rt, file);
        tagWindow.Show();
        await tagWindow.AnalysisTask;
        Shot(tagWindow, "r03-01-taglist-tekrar-okuma.png");
        var det = tagWindow.DetectionForDiagnostics;
        Ok(det?.Mapping is { HasHeader: true, ChipColumn: 1, BibColumn: 0 }, $"Num / Tag sütunları otomatik tanındı (sütun seçimi yok): {det?.Description} {det?.Problem}");
        var an = tagWindow.AnalysisForDiagnostics!;
        Ok(an.TotalRecords == 13 && an.UniqueChips == 9 && an.MultiReadChips == 2 && an.InvalidChips == 1 && an.ChipEmptyRecords == 1 && tagWindow.PreviewRowsForDiagnostics == 14,
            $"Tag List kontrolü (başlık satırı ve boş satır sayılmadı): {an.Summary()}");
        Ok(!an.CanApprove && !tagWindow.ApproveEnabledForDiagnostics && an.ChipToManyBibs.Count == 1 && an.BibToManyChips.Count == 1,
            $"Tekrar okuma / çakışma / geçersiz chip varken onay kapalı. Durum: \"{tagWindow.StatusForDiagnostics}\"");
        bool refused = false;
        try { rt.ApproveTagList(file.Id, det!.Mapping!); }
        catch (InvalidOperationException) { refused = true; }
        Ok(refused && rt.Engine.AthleteCount == before, "Hatalı Tag List doğrudan çalışma zamanı çağrısıyla da onaylanamadı; kayıt eklenmedi.");

        await tagWindow.ReloadForDiagnostics(fixedPath);
        Shot(tagWindow, "r03-02-taglist-temiz.png");
        an = tagWindow.AnalysisForDiagnostics!;
        Ok(an.CanApprove && tagWindow.ApproveEnabledForDiagnostics && an.TotalRecords == 9 && an.UniqueChips == 9,
            $"Düzeltilmiş dosya yeniden yüklendi: onay açık. Durum: \"{tagWindow.StatusForDiagnostics}\"");
        var fixedFile = rt.Db.GetTagListFiles().Last();
        var mapping = tagWindow.DetectionForDiagnostics!.Mapping!;
        tagWindow.Close();
        var approval = rt.ApproveTagList(fixedFile.Id, mapping);
        Ok(approval.Created == 6 && approval.AlreadyRegistered == 3 && rt.Engine.AthleteCount == before + 6,
            $"Onay: {approval.Created} chip eklendi, {approval.AlreadyRegistered} zaten kayıtlı; kayıt sayısı {before} → {rt.Engine.AthleteCount}.");
        Ok(File.ReadAllText(tagPath) == tl.ToString() && File.ReadAllText(fixedPath) == fixedTl.ToString(), "Özgün Tag List dosyaları değişmedi.");

        // 2) Sporcu listesi: 9001/9002 eşleşir, 9003 listede yok, 9040 chipsiz, tekrarlı göğüs no ve geçersiz chip.
        string athletePath = Path.Combine(outDir, "ornek-sporcular.csv");
        File.WriteAllText(athletePath,
            "Göğüs No;Ad;Soyad;Cinsiyet;Doğum Yılı;Kategori;Mesafe;Ülke;Kulüp;Chip ID\n" +
            "09001;Şükrü;Çağlayan;E;1988;E35-39;10K;TUR;İzmir Koşu;\n" +
            "09002;Ayşe;Işık;K;1992;K30-34;10K;TUR;;\n" +
            "09040;Gül;Öztürk;K;2001;K20-24;10K;TUR;;\n" +
            "09050;Can;Er;E;1990;E35-39;10K;TUR;;\n09050;Cem;Er;E;1991;E30-34;10K;TUR;;\n" +
            "09060;Ali;Kaya;E;1980;E45-49;10K;TUR;;BAD\n", new System.Text.UTF8Encoding(false));
        var importWindow = new AthleteImportWindow(this, rt);
        importWindow.Show();
        await importWindow.LoadFileAsync(athletePath);
        Shot(importWindow, "r03-06-ice-aktar-sutun-eslestirme.png");
        await importWindow.MatchForDiagnostics();
        Shot(importWindow, "r03-07-ice-aktar-eslestirme-sonucu.png");
        importWindow.Close();
        var data = TabularReader.Read(File.ReadAllBytes(athletePath));
        var sheet = AthleteSheet.Parse(data, true, AthleteSheet.SuggestColumns(data.Rows[0].Cells));
        var plan = rt.PlanAthleteMatch(sheet.Rows);
        // Revizyon 05: Tag List onaylı → 09040 Tag List'te yok, listeye eklenmez (önceden "chipsiz yeni kayıt" idi).
        Ok(plan.MatchedCount == 2 && plan.NotInTagList.Count == 1 && plan.DuplicateBibs.Count == 2 && plan.Invalid.Count == 1,
            $"Eşleştirme planı: {plan.Summary()}");
        var applied = rt.ApplyAthleteMatch(plan);
        var sukru = rt.Engine.FindByBib("09001");
        Ok(sukru is { FirstName: "Şükrü", ChipId: "05F000009001" }, $"Kaydedildi: {applied.Added} yeni, {applied.Updated} güncellendi; 09001 → {sukru?.FullName} / {sukru?.ChipId}.");
        Ok(rt.Engine.Athletes.Count(a => ChipIds.Key(a.ChipId) == "05F000009001") == 1, "Aynı chip koşu listesinde bir kez.");

        // 3) Canlı Geçişler penceresi: üç sekme (sanal reader'da bilinmeyen chip okumaları da üretilir).
        rt.InjectUnknownChips(rt.Readers[0].Config.Id, 5);
        var live = new LivePassesWindow(this);
        live.Show();
        await Task.Delay(2500);
        string[] tabNames = ["kosu-listesi", "canli-gecisler", "bilinmeyen-chipler"];
        for (int i = 0; i < 3; i++)
        {
            live.SelectTab(i);
            await Task.Delay(400);
            Shot(live, $"r03-{8 + i:00}-canli-{tabNames[i]}.png");
        }
        report.Append(live.RunListSelfCheck());
        live.Close();

        // 4) Dışa aktarma: Excel + PDF (dikey ve yatay) ve dışa aktarma penceresi.
        var ids = ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.All));
        int nx = ResultExporter.WriteXlsx(rt, Path.Combine(outDir, "r03-sonuclar.xlsx"), ids);
        int np = ResultExporter.WritePdf(rt, Path.Combine(outDir, "r03-sonuclar-dikey.pdf"), ids, new PdfExportOptions(false, "Tüm yarış sonuçları", null, ""));
        int nl = ResultExporter.WritePdf(rt, Path.Combine(outDir, "r03-sonuclar-yatay.pdf"), ids, new PdfExportOptions(true, "Tüm yarış sonuçları", null, ""));
        var fin = ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.Finishers));
        int nf = ResultExporter.WritePdf(rt, Path.Combine(outDir, "r03-sonuclar-finisher.pdf"), fin, new PdfExportOptions(false, "Sadece finish yapan sporcular", null, ""));
        Ok(nx == ids.Count && np == ids.Count && nl == ids.Count && nf == fin.Count, $"Dışa aktarıldı: Excel {nx}, PDF dikey {np}, PDF yatay {nl}, PDF finisher {nf} sporcu.");

        int shots = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        timer.Tick += (_, _) =>
        {
            foreach (var w in OwnedWindows.Cast<Window>().ToList())
            {
                if (!w.IsLoaded) continue;
                SaveWindowImage(w, Path.Combine(outDir, $"r03-{11 + shots++:00}-pencere.png"));
                w.Close();
            }
        };
        timer.Start();
        try
        {
            await ExportDialog.ShowAsync(this, Vm, rt, [.. VisibleRows().Select(r => r.A.Id)]);
            Data_Click(this, new RoutedEventArgs());
        }
        finally
        {
            timer.Stop();
        }
        Ok(shots == 2, $"Dışa Aktar ve Veri pencereleri açıldı ({shots}).");
        return report.ToString();
    }

    /// <summary>
    /// Tanılama: tüm iletişim pencerelerini sırayla açar, görüntüsünü kaydeder ve kapatır.
    /// Pencerelerin hatasız kurulduğunu doğrulamak içindir; Kaydet'e basılmaz, hiçbir veri değiştirilmez.
    /// </summary>
    public int RunDialogSmokeTest(string outDir)
    {
        Directory.CreateDirectory(outDir);
        int shots = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        timer.Tick += (_, _) =>
        {
            foreach (var w in OwnedWindows.Cast<Window>().ToList())
            {
                if (!w.IsLoaded) continue;
                SaveWindowImage(w, Path.Combine(outDir, $"pencere{++shots:00}.png"));
                w.Close();
            }
        };
        timer.Start();
        try
        {
            var args = new RoutedEventArgs();
            var rt = Rt!;
            AddReader_Click(this, args);
            Data_Click(this, args);
            ShowManualTime("");   // Revizyon 34: menü yerine Manuel Derece Girişi doğrudan (menü bloklamaz ama görüntülenemez)
            ManualStart_Click(this, args);
            UnknownTags_Click(this, args);
            EditRace(null);
            EditRace(rt.Engine.Races[0]);
            AddCheckpoint();
            var finisher = rt.Engine.Athletes.FirstOrDefault(a => rt.Engine.GetResult(a.Id)?.Status == AthleteStatus.Finished) ?? rt.Engine.Athletes[0];
            ShowAthleteDialog(finisher);
            ShowAthleteDialog(null);
            ShowDistanceManager();
            ShowReports();
            EditReader(rt.Readers[0]);
            NewEvent_Click(this, args);
            // Tag List özet penceresi: örnek içerikle (dosyaya yazılmaz, yarışa bağlanmaz).
            ShowTagListSummary("ornek-taglist.txt", TagListInspector.Inspect(System.Text.Encoding.UTF8.GetBytes("0001\n0002\n0001\n\n0003\n")));
            ShowSimulationTestModule();
            OpenEvent_Click(this, args);
            // Son açılan modeless pencereler de yakalansın.
            var until = DateTime.UtcNow.AddSeconds(2);
            while (OwnedWindows.Count > 0 && DateTime.UtcNow < until) Pump();
        }
        finally
        {
            timer.Stop();
        }
        return shots;
    }
}

