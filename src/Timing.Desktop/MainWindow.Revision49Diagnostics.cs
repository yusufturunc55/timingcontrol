using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r49, --demo ile): "System.Windows.Documents.Run bir Visual veya Visual3D değil" hatasının program genelinde regresyon taraması.
    /// Bütün pencereler açılır; her pencerede görünen bütün metin parçalarına (Run / Hyperlink / Span — görsel öğe OLMAYAN içerik öğeleri) gerçek
    /// fare olaylarıyla aynı yönlendirilmiş olaylar (PreviewMouseLeftButtonDown / Up, MouseLeftButtonDown / Up, MouseDoubleClick) gönderilir; olayın
    /// kaynağı metin parçasıdır — gerçek fareyle metnin üzerine tıklandığında olduğu gibi. Hiçbir işleyici hata fırlatmamalıdır. Düğme içindeki metne
    /// olay gönderilmez (eylem tetiklenmesin). Tıklamaların açtığı pencereler ve ileti kutuları ("Hayır" / "İptal" ile) kendiliğinden kapatılır.
    /// Simülasyon yarışı; reader'a bağlanılmaz.
    /// </summary>
    public async Task<string> RunRevision49DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        void Info(string text) => report.AppendLine("[BİLGİ] " + text);
        await WaitFor(() => IsVisible && Rt is not null, 20000);
        await Task.Delay(1500);
        Pump();
        var rt = Rt!;

        // İşleyicinin zaman uyumsuz (Dispatcher üzerinden) fırlattığı hatalar da yakalanır.
        var asyncErrors = new List<string>();
        void OnUnhandled(object? s, DispatcherUnhandledExceptionEventArgs e)
        {
            asyncErrors.Add(e.Exception.GetType().Name + ": " + e.Exception.Message);
            e.Handled = true; // tarama sürsün; hata rapora [HATA] olarak yazılır
        }
        Dispatcher.UnhandledException += OnUnhandled;

        // Tıklamaların açtığı pencere / ileti kutusu kapatıcı (taranan pencere hariç).
        var keep = new HashSet<Window>();
        bool sweeping = false; // kapatıcı yalnızca tarama sırasında çalışır (taranacak pencereler açılırken değil)
        var closer = new DispatcherTimer(TimeSpan.FromMilliseconds(120), DispatcherPriority.Normal, (_, _) => { if (sweeping) CloseStrays(keep); }, Dispatcher);
        closer.Start();
        int totalRuns = 0, totalEvents = 0;
        var syncErrors = new List<string>();

        try
        {
            async Task Settle() { Pump(); await Task.Delay(200); Pump(); }

            async Task SweepWindow(Window w, string name, bool close)
            {
                await WaitFor(() => w.IsLoaded, 5000);
                await Settle();
                keep.Clear();
                foreach (var open in Application.Current.Windows.OfType<Window>()) keep.Add(open);
                sweeping = true;
                var inlines = VisibleInlines(w).ToList();
                int events = 0, errors = 0, doubles = 0;
                foreach (var inline in inlines)
                {
                    if (!w.IsVisible) break;
                    bool dbl = doubles < 25;
                    if (dbl) doubles++;
                    foreach (var (routed, clicks) in ClickEvents(dbl))
                    {
                        var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = routed, Source = inline };
                        if (clicks > 1) SetClickCount(args, clicks);
                        try { inline.RaiseEvent(args); }
                        catch (Exception ex)
                        {
                            errors++;
                            if (syncErrors.Count < 20) syncErrors.Add($"{name} / {routed.Name} / \"{(inline as Run)?.Text}\": {ex.GetType().Name}: {ex.Message}");
                        }
                        events++;
                    }
                }
                await Settle();
                sweeping = false;
                if (Vm.SelectedTab != 0) Vm.SelectedTab = 0;
                totalRuns += inlines.Count;
                totalEvents += events;
                Ok(errors == 0 && inlines.Count > 0, $"{name}: {inlines.Count} metin parçasına {events} fare olayı gönderildi, hata {errors}.");
                if (close && w.IsVisible) { w.Close(); await Settle(); }
            }

            async Task SweepOps<T>(string name) where T : Window
            {
                Pump();
                await Task.Delay(200);
                if (OpsWindows.OpenWindows.OfType<T>().FirstOrDefault() is { } w) await SweepWindow(w, name, close: true);
                else Ok(false, name + " açılamadı.");
            }

            // ---- 1) Ana pencere — özellikle sağ paneldeki Reader listesi (0.10.5'e kadar hatanın görüldüğü yer)
            var readerRuns = VisibleInlines(ReaderList).Count();
            Ok(readerRuns > 0, $"Sağ paneldeki Reader listesinde {readerRuns} metin parçası (Run) bulundu — eski hatanın kaynağı kapsamda.");
            await SweepWindow(this, "Ana pencere", close: false);

            // ---- 2) Bağımsız pencereler
            OpsWindows.ShowReaderManager(this);
            await SweepOps<ReaderManagerWindow>("Reader Yönetimi");
            OpsWindows.ShowReaderDashboard(this, rt.Readers.First().Config.Id);
            await SweepOps<ReaderDashboardWindow>("Reader Dashboard");
            if (Vm.Readers.FirstOrDefault() is { } firstRow)
            {
                OpsWindows.ShowPointDashboard(this, firstRow.Key);
                await SweepOps<PointDashboardWindow>("Nokta Dashboard");
            }
            OpsWindows.ShowAllDashboard(this);
            await SweepOps<AllReadersDashboardWindow>("Tüm Reader'lar Dashboard");
            OpsWindows.ShowLivePasses(this);
            await SweepOps<LivePassesWindow>("Canlı Geçişler");
            if (OpsWindows.ShowSpeaker(this) is { } speaker) await SweepWindow(speaker, "Spiker Ekranı", close: true);
            if (OpsWindows.ShowManualEntry(this) is { } manual) await SweepWindow(manual, "Manuel Derece", close: true);
            if (OpsWindows.ShowBatchEstimate(this) is { } batch) await SweepWindow(batch, "Toplu Derece", close: true);
            await SweepWindow(ShowAssistant(), "YBT Asistan", close: true);
            await SweepWindow(ShowControlCenter(), "YBT Kontrol", close: true);

            // ---- 3) Diğer pencereler
            var settings = new SettingsWindow(Vm, this);
            settings.Show();
            await SweepWindow(settings, "Ayarlar", close: true);
            var import = new AthleteImportWindow(this, rt);
            import.Show();
            await SweepWindow(import, "Sporcu İçe Aktar", close: true);
            try
            {
                await SweepWindow(ShowDistanceEditor(rt.Engine.Races.First().Id, modal: false), "Mesafe Düzenle", close: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                Info("Mesafe Düzenle simülasyon yarışında açılmadı: " + ex.Message);
            }
            var clock = new ClockSyncWindow(rt, this);
            clock.Show();
            await SweepWindow(clock, "Saat Senkronizasyonu", close: true);
            if (ShowSetupWizard() is { } wizard)
            {
                wizard._skipQuestions = true;
                await SweepWindow(wizard, "Kurulum Sihirbazı", close: true);
            }

            await Settle();
        }
        finally
        {
            closer.Stop();
            Dispatcher.UnhandledException -= OnUnhandled;
        }

        // ---- 4) Sporcu arama kutusu ve durum süzgeci (ana tablo). Metin, kullanıcının yazdığı gibi SearchBox'a verilir (bağlama → süzgeç).
        Vm.SelectedTab = 1;
        // Tarama (1–3) mesafe kartlarına / açılır kutulara da tıkladığı için süzgeçler önce "Tümü"ne alınır.
        Vm.SelectedRace = Vm.Races.FirstOrDefault();
        Vm.CategoryFilter = 0;
        Vm.GenderFilter = 0;
        Vm.StatusFilter = 0;
        Vm.SearchText = "";
        await WaitFor(() => AthleteGrid.Items.Count >= rt.Engine.AthleteCount && rt.Engine.AthleteCount > 1, 8000);
        Pump();
        int all = AthleteGrid.Items.Count;
        Ok(all == rt.Engine.AthleteCount, $"Süzgeçler kaldırıldı: tabloda {all:N0} satır (yarışta {rt.Engine.AthleteCount:N0} sporcu).");
        var target = rt.Engine.Athletes.First(a => a.Bib.Length > 0 && a.RaceId > 0 && a.ChipId.Length > 0);
        string query = target.ChipId; // chip numarası benzersiz (kısa göğüs no, ör. "1", bütün chip numaralarında da geçebilir)
        SearchBox.Text = query;
        await WaitFor(() => AthleteGrid.Items.Count < all, 5000);
        Pump();
        var shown = AthleteGrid.Items.OfType<AthleteRow>().ToList();
        Ok(all > 1 && shown.Count > 0 && shown.Count < all && shown.Any(r => r.A.Id == target.Id)
            && shown.All(r => r.Bib.Contains(query, StringComparison.OrdinalIgnoreCase) || r.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) || r.ChipId.Contains(query, StringComparison.OrdinalIgnoreCase)),
            $"Arama kutusuna #{target.Bib} sporcusunun chip numarası yazıldı: tablo {all:N0} satırdan {shown.Count:N0} satıra süzüldü, aranan sporcu listede, her satır aranan metni içeriyor.");
        SearchBox.Text = "bu-metinle-eslesen-sporcu-yok-r49";
        await WaitFor(() => AthleteGrid.Items.Count == 0, 5000);
        Ok(AthleteGrid.Items.Count == 0, "Eşleşmeyen arama: tablo boş.");
        SearchBox.Text = "";
        await WaitFor(() => AthleteGrid.Items.Count == all, 5000);
        Ok(AthleteGrid.Items.Count == all, $"Arama temizlendi: tablo yeniden {all:N0} satır.");
        int expectedFinished = AthleteGrid.Items.OfType<AthleteRow>().Count(r => r.StatusValue == Timing.Racing.AthleteStatus.Finished);
        Vm.StatusFilter = 1; // FINISHED
        await WaitFor(() => AthleteGrid.Items.OfType<AthleteRow>().All(r => r.StatusValue == Timing.Racing.AthleteStatus.Finished), 5000);
        Pump();
        var finished = AthleteGrid.Items.OfType<AthleteRow>().ToList();
        Vm.StatusFilter = 0;
        await WaitFor(() => AthleteGrid.Items.Count == all, 5000);
        Pump();
        // Demo simülasyonu canlı: süzgeç uygulanırken yeni sporcular bitirebilir. Süzülmüş sayı, süzgeçten önceki ve sonraki bitirmiş sayısı arasında olmalı.
        int finishedAfter = AthleteGrid.Items.OfType<AthleteRow>().Count(r => r.StatusValue == Timing.Racing.AthleteStatus.Finished);
        Ok(finished.Count >= expectedFinished && finished.Count <= finishedAfter && finished.All(r => r.StatusValue == Timing.Racing.AthleteStatus.Finished),
            $"Durum süzgeci \"Finished\": {finished.Count:N0} satır (önce {expectedFinished:N0}, sonra {finishedAfter:N0} bitirmiş), hepsi bitirmiş.");
        Ok(AthleteGrid.Items.Count == all, "Durum süzgeci kaldırıldı: tüm satırlar geri geldi.");

        // ---- 5) Yarış değişince bağımsız pencerelerde önceki yarışın durumu kalmaz (denetim bulgusu: Manuel Derece eski sayfayla yeni yarışa
        //         yazabiliyordu; Toplu Derece ödül korumasını kapatan yetkili onayını yeni yarışa taşıyordu).
        var me = OpsWindows.ShowManualEntry(this)!;
        var be = OpsWindows.ShowBatchEstimate(this)!;
        await Task.Delay(300);
        Pump();
        var bibA = rt.Engine.Athletes.First(a => a.Bib.Length > 0 && a.RaceId > 0).Bib;
        me.LoadBib(bibA);
        var sheetA = me.SheetForDiagnostics;
        if (sheetA?.Rows.FirstOrDefault(r => r.Time is null) is { } open) me.TypeForDiagnostics(open.Point.Id, "23:59:00", null);
        be.SetProtectionOffForDiagnostics("Tanılama yetkilisi");
        be.SetFormForDiagnostics("Tanılama nedeni");
        be.RunPreview();
        Ok(sheetA is not null && be.ProtectionForDiagnostics.OffBy.Length > 0, $"Önceki yarışta #{bibA} sayfası yüklendi, Toplu Derece'de ödül koruması yetkiliyle kapatıldı.");
        await Vm.NewEventAsync("R49 ikinci simülasyon", Timing.Protocol.DataClass.Sim, 500);
        var rtB = Rt;
        await WaitFor(() => rtB is not null && me.SheetForDiagnostics is null && be.ProtectionForDiagnostics.Checked, 8000);
        Pump();
        Ok(rtB is not null && !ReferenceEquals(rtB, rt), "İkinci simülasyon yarışı açıldı.");
        Ok(me.SheetForDiagnostics is null && me.RowCountForDiagnostics == 0 && me.Save() is null,
            "Manuel Derece: yarış değişince önceki sporcu sayfası ve yazılmış giriş temizlendi; Kaydet yeni yarışa hiçbir şey yazmadı.");
        var prot = be.ProtectionForDiagnostics;
        Ok(prot.Checked && prot.OffBy.Length == 0 && prot.Reason.Length == 0 && be.CurrentForDiagnostics is null,
            "Toplu Derece: yarış değişince ödül koruması yeniden açık, yetkili onayı / neden / önizleme taşınmadı.");
        Ok(rtB is not null && rtB.Db.GetManualEntries().Count == 0, "Yeni yarışta manuel geçiş kaydı yok (0).");
        me.Close();
        be.Close();

        foreach (var e in syncErrors) report.AppendLine("    " + e);
        Ok(asyncErrors.Count == 0, $"Zaman uyumsuz işlenmemiş hata yok ({asyncErrors.Count}).");
        foreach (var e in asyncErrors.Take(20)) report.AppendLine("    " + e);
        Ok(!syncErrors.Concat(asyncErrors).Any(e => e.Contains("Visual", StringComparison.OrdinalIgnoreCase)),
            "\"… bir Visual veya Visual3D değil\" hatası hiçbir pencerede oluşmadı.");
        Info($"Toplam {totalRuns} metin parçası, {totalEvents} olay. Olaylar yönlendirilmiş olay olarak gönderildi (gerçek fare imleci hareket ettirilmedi); " +
             "düğme içindeki metinler eylem tetiklememesi için taranmadı.");
        return report.ToString();

    }

    /// <summary>
    /// Gerçek farenin ürettiği olaylar: WPF, sol tuşa özel olayları (MouseLeftButtonDown / Up ve Preview eşleri — "direct" olaylar) Mouse.MouseDown / Up
    /// olayının yolundaki HER öğede kendisi üretir; çift tıklamayı (Control.MouseDoubleClick) ise ClickCount = 2 olan MouseDown'dan üretir. Bu yüzden
    /// yalnızca genel olaylar gönderilir — sol tuş olaylarını doğrudan metin parçasında göndermek ataların işleyicilerine ULAŞMAZ.
    /// </summary>
    private static IEnumerable<(RoutedEvent Event, int Clicks)> ClickEvents(bool withDouble)
    {
        yield return (Mouse.PreviewMouseDownEvent, 1);
        yield return (Mouse.MouseDownEvent, 1);
        yield return (Mouse.PreviewMouseUpEvent, 1);
        yield return (Mouse.MouseUpEvent, 1);
        if (!withDouble) yield break;
        yield return (Mouse.PreviewMouseDownEvent, 2);
        yield return (Mouse.MouseDownEvent, 2);
        yield return (Mouse.PreviewMouseUpEvent, 2);
        yield return (Mouse.MouseUpEvent, 2);
    }

    /// <summary>ClickCount'un ayarlayıcısı WPF içinde "internal"; yalnızca tanılamada yansıma ile ayarlanır.</summary>
    private static void SetClickCount(MouseButtonEventArgs args, int count) =>
        typeof(MouseButtonEventArgs).GetProperty(nameof(MouseButtonEventArgs.ClickCount))!.GetSetMethod(nonPublic: true)!.Invoke(args, [count]);

    /// <summary>Görünen TextBlock'lardaki metin parçaları (iç içe Span / Hyperlink dahil); düğme / menü içindekiler hariç.</summary>
    private static IEnumerable<Inline> VisibleInlines(DependencyObject root)
    {
        foreach (var tb in FindAll<TextBlock>(root))
        {
            if (!tb.IsVisible || UiTree.FindAncestor<ButtonBase>(tb) is not null || UiTree.FindAncestor<MenuItem>(tb) is not null) continue;
            foreach (var inline in Flatten(tb.Inlines)) yield return inline;
        }

        static IEnumerable<Inline> Flatten(InlineCollection items)
        {
            foreach (var i in items.ToList())
            {
                yield return i;
                if (i is Span span) foreach (var inner in Flatten(span.Inlines)) yield return inner;
            }
        }
    }

    private static void CloseStrays(HashSet<Window> keep)
    {
        foreach (var w in Application.Current.Windows.OfType<Window>().ToList())
            if (!keep.Contains(w) && w.IsVisible && w is not MainWindow) w.Close();
        // Win32 ileti kutuları: önce "Hayır", sonra "İptal", en son "Tamam" (yıkıcı bir soruya asla "Evet" denmez).
        R49EnumThreadWindows(R49GetCurrentThreadId(), (hwnd, _) =>
        {
            var cls = new StringBuilder(64);
            R49GetClassName(hwnd, cls, cls.Capacity);
            if (cls.ToString() == "#32770" && R49IsWindowVisible(hwnd))
            {
                R49PostMessage(hwnd, 0x0111, (IntPtr)7, IntPtr.Zero);
                R49PostMessage(hwnd, 0x0111, (IntPtr)2, IntPtr.Zero);
                R49PostMessage(hwnd, 0x0111, (IntPtr)1, IntPtr.Zero);
            }
            return true;
        }, IntPtr.Zero);
    }

    private delegate bool R49EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll", EntryPoint = "EnumThreadWindows")] private static extern bool R49EnumThreadWindows(uint threadId, R49EnumProc proc, IntPtr lParam);
    [DllImport("kernel32.dll", EntryPoint = "GetCurrentThreadId")] private static extern uint R49GetCurrentThreadId();
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)] private static extern int R49GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32.dll", EntryPoint = "IsWindowVisible")] private static extern bool R49IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool R49PostMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
}
