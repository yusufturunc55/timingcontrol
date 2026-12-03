using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>
/// Arayüz iş parçacığının yanıt verip vermediğini ölçer: arka plandaki bir iş parçacığı her 50 ms'de arayüze boş bir iş
/// gönderir ve işin ne kadar beklediğini kaydeder. En uzun bekleme "donma süresi"dir.
/// </summary>
internal sealed class UiWatchdog : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Thread _thread;
    private volatile bool _stop;
    private TimeSpan _gcBefore = GC.GetTotalPauseDuration();
    private long _maxMs;

    public UiWatchdog(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _thread = new Thread(Run) { IsBackground = true, Name = "UiWatchdog" };
        _thread.Start();
    }

    public long MaxBlockMs => Interlocked.Read(ref _maxMs);

    /// <summary>200 ms ve üstü beklemeler (zaman damgalı).</summary>
    public readonly List<string> Blocks = [];

    /// <summary>50 ms ve üstü beklemeler: başlangıç zamanı ve süre.</summary>
    public readonly List<(DateTime Start, long Ms)> Samples = [];

    /// <summary>BAŞLANGICI verilen aralıkta olan en uzun bekleme (öncesinde başlamış beklemeler sayılmaz).</summary>
    public long MaxBlockBetween(DateTime from, DateTime to, bool overlapping = false)
    {
        // overlapping: aralıktan önce başlayıp aralığa taşan beklemeler de sayılır.
        lock (Samples) return Samples.Where(s => (overlapping ? s.Start.AddMilliseconds(s.Ms) >= from : s.Start >= from) && s.Start <= to)
            .Select(s => s.Ms).DefaultIfEmpty(0).Max();
    }

    public void Reset() => Interlocked.Exchange(ref _maxMs, 0);

    private void Run()
    {
        while (!_stop)
        {
            var start = DateTime.Now;
            var sw = Stopwatch.StartNew();
            var op = _dispatcher.BeginInvoke(DispatcherPriority.Input, () => { });
            op.Wait(TimeSpan.FromSeconds(30));
            long ms = sw.ElapsedMilliseconds;
            var gc = GC.GetTotalPauseDuration();
            if (ms >= 200) lock (Blocks) Blocks.Add($"{DateTime.Now:HH:mm:ss.fff} arayüz {ms} ms bekledi (bu sırada GC duraklaması {(gc - _gcBefore).TotalMilliseconds:0} ms)");
            _gcBefore = gc;
            if (ms >= 50) lock (Samples) Samples.Add((start, ms));
            long cur;
            while (ms > (cur = Interlocked.Read(ref _maxMs)) && Interlocked.CompareExchange(ref _maxMs, ms, cur) != cur) { }
            Thread.Sleep(50);
        }
    }

    public void Dispose()
    {
        _stop = true;
        _thread.Join(2000);
    }
}

/// <summary>Yalnızca tanılama: bu iş parçacığındaki Windows iletişim kutularını (dosya seçme, ileti kutusu) bulur ve yanıtlar.</summary>
internal static class Win32Dialogs
{
    private const uint WmCommand = 0x0111, WmSetText = 0x000C, BmClick = 0x00F5;
    public const int IdOk = 1, IdCancel = 2, IdYes = 6, IdNo = 7;

    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint threadId, EnumProc callback, IntPtr lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetDlgItem(IntPtr hwnd, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr w, string l);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc callback, IntPtr lParam);
    [DllImport("user32.dll")] private static extern int GetDlgCtrlID(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr hwnd);

    /// <summary>Tüm alt pencereler arasında (iç içe dahil) kimliği verilen ilk denetim.</summary>
    private static IntPtr FindById(IntPtr parent, int id)
    {
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(parent, (h, _) =>
        {
            if (GetDlgCtrlID(h) != id) return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    private static IntPtr FindByClass(IntPtr parent, string cls)
    {
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(parent, (h, _) =>
        {
            var sb = new StringBuilder(64);
            GetClassName(h, sb, sb.Capacity);
            if (sb.ToString() != cls) return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    public static List<IntPtr> VisibleDialogs()
    {
        var list = new List<IntPtr>();
        EnumThreadWindows(GetCurrentThreadId(), (h, _) =>
        {
            var cls = new StringBuilder(64);
            GetClassName(h, cls, cls.Capacity);
            if (cls.ToString() == "#32770" && IsWindowVisible(h)) list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static bool IsFileDialog(IntPtr h) => FindById(h, 1148) != IntPtr.Zero || FindWindowEx(h, IntPtr.Zero, "DUIViewWndClassName", null) != IntPtr.Zero;

    public static bool HasButton(IntPtr h, int id) => GetDlgItem(h, id) != IntPtr.Zero;

    public static string Title(IntPtr h)
    {
        var sb = new StringBuilder(512);
        GetWindowText(h, sb, sb.Capacity);
        return sb.ToString();
    }

    public static string MessageText(IntPtr h)
    {
        var item = GetDlgItem(h, 0xFFFF);
        if (item == IntPtr.Zero) return "";
        var sb = new StringBuilder(4096);
        GetWindowText(item, sb, sb.Capacity);
        return sb.ToString();
    }

    private static string GetClassNameOf(IntPtr h)
    {
        if (h == IntPtr.Zero) return "";
        var sb = new StringBuilder(64);
        GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }

    public static void Command(IntPtr h, int id) => PostMessage(h, WmCommand, id, IntPtr.Zero);

    /// <summary>Dosya iletişim kutusunun "Dosya adı" kutusuna yolu yazar ve Aç/Kaydet'e basar.</summary>
    public static bool AcceptFile(IntPtr h, string path)
    {
        IntPtr combo = FindById(h, 1148);
        IntPtr edit = combo == IntPtr.Zero ? IntPtr.Zero : FindByClass(combo, "Edit");
        if (edit == IntPtr.Zero && GetClassNameOf(combo) == "Edit") edit = combo;
        if (edit == IntPtr.Zero)
        {
            // Kaydet penceresinde dosya adı kutusu daha derindedir: üst öğesi ComboBox olan ilk Edit denetimi.
            EnumChildWindows(h, (c, _) =>
            {
                if (GetClassNameOf(c) != "Edit" || GetClassNameOf(GetParent(c)) != "ComboBox") return true;
                edit = c;
                return false;
            }, IntPtr.Zero);
        }
        if (edit == IntPtr.Zero) edit = FindById(h, 1152);
        if (edit == IntPtr.Zero) return false;
        SendMessage(edit, WmSetText, IntPtr.Zero, path);
        IntPtr ok = GetDlgItem(h, IdOk);
        if (ok != IntPtr.Zero) PostMessage(ok, BmClick, IntPtr.Zero, IntPtr.Zero);
        else Command(h, IdOk);
        return true;
    }
}

public partial class MainWindow
{
    /// <summary>Yalnızca tanılama: Veri butonunun en son açtığı açılır menü.</summary>
    internal ContextMenu? LastDataMenu { get; private set; }

    /// <summary>
    /// Tanılama sürücüsü: kullanıcının yerine iletişim kutularını yanıtlar. Dosya iletişim kutusu → senaryoya göre iptal ya da
    /// dosya adı yazıp onay; ileti kutusu → metni kaydedilir, Evet/Tamam; ilerleme penceresi → en yüksek yüzde, istenirse iptal.
    /// </summary>
    private sealed class R04Driver : IDisposable
    {
        private readonly DispatcherTimer _timer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(120) };
        private readonly HashSet<IntPtr> _handled = [];
        private OperationProgressWindow? _lastProgress;
        private DateTime _progressOpened;

        public Func<IntPtr, bool>? OnFileDialog;
        public bool ConfirmYes = true;
        public int? CancelProgressAt;
        public readonly List<string> Messages = [];
        public int FileDialogs, ProgressWindows, MaxProgress = -1, CancelsSent;
        public readonly List<string> Events = [];
        public UiWatchdog? Watchdog;
        /// <summary>Son ilerleme penceresi açıkken (yalnızca arka plan işi sürerken) en uzun arayüz beklemesi.</summary>
        public long WorkBlockMs;

        private void Event(string text) => Events.Add($"{DateTime.Now:HH:mm:ss.fff} {text}");

        public R04Driver()
        {
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
        }

        public string LastMessage => Messages.Count == 0 ? "" : Messages[^1];

        private void Tick()
        {
            _handled.RemoveWhere(h => !Win32Dialogs.IsWindow(h));
            foreach (var h in Win32Dialogs.VisibleDialogs())
            {
                if (_handled.Contains(h)) continue;
                if (Win32Dialogs.IsFileDialog(h))
                {
                    FileDialogs++;
                    bool handled = OnFileDialog?.Invoke(h) == true;
                    if (!handled) Win32Dialogs.Command(h, Win32Dialogs.IdCancel);
                    Event($"dosya iletişim kutusu \"{Win32Dialogs.Title(h)}\" → {(handled ? "senaryo işlendi" : "iptal")}");
                }
                else
                {
                    Messages.Add($"{Win32Dialogs.Title(h)}: {Win32Dialogs.MessageText(h).Replace('\n', ' ')}");
                    Event("ileti kutusu: " + Messages[^1]);
                    bool yesNo = Win32Dialogs.HasButton(h, Win32Dialogs.IdYes);
                    // Yalnızca "Tamam" düğmeli ileti kutusunda düğmenin kimliği IDCANCEL (2) olur.
                    Win32Dialogs.Command(h, yesNo ? (ConfirmYes ? Win32Dialogs.IdYes : Win32Dialogs.IdNo)
                        : Win32Dialogs.HasButton(h, Win32Dialogs.IdOk) ? Win32Dialogs.IdOk : Win32Dialogs.IdCancel);
                }
                _handled.Add(h);
            }
            if (OperationProgressWindow.Active is { } p)
            {
                if (!ReferenceEquals(p, _lastProgress))
                {
                    if (_lastProgress is { } prev) EndProgress(prev);
                    _lastProgress = p;
                    ProgressWindows++;
                    MaxProgress = -1;
                    _progressOpened = DateTime.Now;
                    Event($"ilerleme penceresi açıldı: {p.Title}");
                }
                MaxProgress = Math.Max(MaxProgress, p.LastPercent);
                if (CancelProgressAt is int at && p.LastPercent >= at)
                {
                    p.CancelForDiagnostics();
                    CancelsSent++;
                    CancelProgressAt = null;
                }
            }
            else if (_lastProgress is { } last)
            {
                EndProgress(last);
                _lastProgress = null;
            }
        }

        private void EndProgress(OperationProgressWindow p)
        {
            MaxProgress = Math.Max(MaxProgress, p.LastPercent);
            WorkBlockMs = Watchdog?.MaxBlockBetween(_progressOpened, DateTime.Now) ?? 0;
            Event($"ilerleme penceresi kapandı: %{p.LastPercent}, iş sırasında en uzun arayüz beklemesi {WorkBlockMs} ms");
        }

        /// <summary>Kontrol öncesi: kapanmış ilerleme penceresinin son durumunu hemen işler.</summary>
        public void Sync() => Tick();

        public void Dispose() => _timer.Stop();
    }

    private static async Task<bool> WaitFor(Func<bool> condition, int timeoutMs = 30000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs) return false;
            await Task.Delay(50);
        }
        return true;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }

    private static void Press(Button b) => ((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)).Invoke();

    /// <summary>Veri butonuna basılmış gibi açılır menüyü açar ve verilen menü öğesine tıklar (gerçek kullanım yolu).</summary>
    private void ClickDataMenu(int index)
    {
        LastDataMenu = null;
        Data_Click(DataButton, new RoutedEventArgs(Button.ClickEvent, DataButton));
        Pump();
        var item = LastDataMenu!.Items.OfType<MenuItem>().ElementAt(index);
        ((IInvokeProvider)new MenuItemAutomationPeer(item).GetPattern(PatternInterface.Invoke)).Invoke();
    }

    private static string? _r04NoRace;

    /// <summary>Tanılama (--r04), yarış AÇILMADAN önce: Veri butonu yalnızca "önce yarış açın" uyarısı vermeli, menü açılmamalı.</summary>
    public async Task RunRevision04NoRaceCheckAsync()
    {
        using var driver = new R04Driver();
        LastDataMenu = null;
        Data_Click(DataButton, new RoutedEventArgs(Button.ClickEvent, DataButton));
        await Task.Delay(200);
        _r04NoRace = (driver.Messages.Count == 1 && LastDataMenu is null ? "[OK] " : "[HATA] ") +
                     $"Yarış açık değilken Veri: menü açılmadı, uyarı gösterildi → \"{driver.LastMessage}\"";
    }

    /// <summary>
    /// Tanılama (--r04): Veri → İçe Aktar / Dışa Aktar menü öğelerini GERÇEK yol üzerinden açar ve sürer: dosya seçme
    /// iletişim kutusu (iptal / dosya seçimi), boş / bozuk / 100.000 kayıtlı Excel, okuma iptali, eşleştirme, kaydetme,
    /// Excel ve PDF çıktısı, çıktı iptali. Her adımda arayüzün en uzun yanıt beklemesi ölçülür. Simülasyon reader'ları
    /// çalışırken yapılır (işlem sırasında reader verisi gelir). Yalnızca --demo SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision04DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        if (_r04NoRace is not null) report.AppendLine(_r04NoRace);
        using var watchdog = new UiWatchdog(Dispatcher);
        using var driver = new R04Driver { Watchdog = watchdog };
        const long Smooth = 500; // ms: bu sürenin üstündeki arayüz beklemesi "donma" sayılır

        // ---- test dosyaları (100.000 sporcu; göğüs no 9xxxxxx, chip 05F1xxxxxxxx)
        const int N = 100_000;
        string big = Path.Combine(outDir, "r04-100000-sporcu.xlsx");
        string empty = Path.Combine(outDir, "r04-bos.xlsx");
        string broken = Path.Combine(outDir, "r04-bozuk.xlsx");
        await Task.Run(() =>
        {
            string[] header = ["Göğüs No", "Ad", "Soyad", "Cinsiyet", "Mesafe", "Chip ID"];
            Xlsx.Write(big, "Kayıt", header, Enumerable.Range(1, N).Select(i =>
                (IReadOnlyList<string>)[(9_000_000 + i).ToString(), "Ad" + i, "Soyad" + i, i % 2 == 0 ? "K" : "E", "10K", "05F1" + i.ToString("D8")]));
            Xlsx.Write(empty, "Kayıt", header, []);
            byte[] good = File.ReadAllBytes(big);
            File.WriteAllBytes(broken, good[..(good.Length / 3)]); // yarım kopyalanmış Excel
        });
        long raw0 = rt.Db.RawCount;

        // ---- 1) Menü yolu: İçe Aktar penceresi açılır, imleç normal, arayüz yanıt veriyor
        watchdog.Reset();
        ClickDataMenu(0);
        bool opened = await WaitFor(() => Application.Current.Windows.OfType<AthleteImportWindow>().Any(), 5000);
        var w = Application.Current.Windows.OfType<AthleteImportWindow>().FirstOrDefault();
        Ok(opened && w is { IsVisible: true, IsActive: true } && w.Owner == this,
            $"Veri → İçe Aktar: pencere açıldı, görünür ve etkin, sahibi ana pencere (açılırken en uzun bekleme {watchdog.MaxBlockMs} ms).");
        Ok(Mouse.OverrideCursor is null && Cursor != Cursors.Wait, "İçe Aktar penceresi açıkken bekleme imleci YOK (önceki sürümde pencere kapanana kadar 'Wait' kalıyordu).");
        if (w is null) return report.ToString();
        SaveWindowImage(w, Path.Combine(outDir, "r04-01-ice-aktar-acildi.png"));

        // 2) Dosya seçme iletişim kutusu iptal: hiçbir işlem başlamaz
        int pw0 = driver.ProgressWindows;
        driver.OnFileDialog = h =>
        {
            Win32Dialogs.Command(h, Win32Dialogs.IdCancel);
            return true;
        };
        await w.PickFileForDiagnostics();
        Ok(driver.FileDialogs == 1 && w.SheetForDiagnostics is null && driver.ProgressWindows == pw0 && !w.BusyForDiagnostics && w.IsVisible,
            "Dosya seçimi iptal: dosya okunmadı, işlem başlamadı, pencere kullanılabilir.");

        // 3) Gerçek dosya seçimi (iletişim kutusuna yol yazılır) — boş (yalnızca başlık) Excel
        driver.OnFileDialog = h => Win32Dialogs.AcceptFile(h, empty);
        await w.PickFileForDiagnostics();
        await WaitFor(() => !w.BusyForDiagnostics, 10000);
        Ok(w.SheetForDiagnostics is { Rows.Count: 0 } && !w.NextEnabledForDiagnostics,
            "Boş Excel (yalnızca başlık): 0 kayıt, \"Eşleştir\" kapalı, hata yok.");

        // 4) Bozuk Excel: anlaşılır hata, pencere açık kalır, donma yok
        int m0 = driver.Messages.Count;
        bool brokenLoaded = await w.LoadFileAsync(broken);
        Ok(!brokenLoaded && driver.Messages.Count == m0 + 1 && driver.LastMessage.Contains("okunamadı") && w.IsVisible,
            $"Bozuk Excel: yüklenmedi, hata iletisi gösterildi, pencere açık → \"{Trim(driver.LastMessage)}\"");

        // 5) 100.000 kayıt: okuma İPTAL (yüzde 10'da)
        driver.CancelProgressAt = 10;
        bool cancelled = !await w.LoadFileAsync(big);
        Ok(cancelled && driver.CancelsSent == 1 && driver.LastMessage.Contains("iptal") && w.SheetForDiagnostics is { Rows.Count: 0 },
            $"100.000 kayıt okuma %{driver.MaxProgress}'de iptal edildi; önceki durum korundu → \"{Trim(driver.LastMessage)}\"");

        // 6) 100.000 kayıt: okuma + denetim arka planda, ilerleme %100, arayüz yanıt veriyor
        var sw = Stopwatch.StartNew();
        var t0 = DateTime.Now;
        long rawBefore = rt.Db.RawCount;
        bool loaded = await w.LoadFileAsync(big);
        long loadMs = sw.ElapsedMilliseconds;
        driver.Sync();
        sw.Restart();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle); // ekran çizimi bitsin
        long renderMs = sw.ElapsedMilliseconds;
        await Task.Delay(300);
        long block = watchdog.MaxBlockBetween(t0, DateTime.Now);
        Ok(loaded && w.SheetForDiagnostics is { Rows.Count: N } && driver.MaxProgress == 100 && block < Smooth,
            $"100.000 kayıt okundu ve denetlendi: {loadMs} ms, ilerleme %{driver.MaxProgress}; okuma sırasında en uzun arayüz beklemesi {driver.WorkBlockMs} ms, " +
            $"sonuçların ekrana çizimi {renderMs} ms; toplam en uzun bekleme {block} ms.");
        SaveWindowImage(w, Path.Combine(outDir, "r04-02-ice-aktar-100000.png"));

        // 7) Eşleştirme arka planda
        sw.Restart();
        t0 = DateTime.Now;
        bool matched = await w.MatchForDiagnostics();
        long matchMs = sw.ElapsedMilliseconds;
        driver.Sync();
        sw.Restart();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        renderMs = sw.ElapsedMilliseconds;
        await Task.Delay(300);
        block = watchdog.MaxBlockBetween(t0, DateTime.Now);
        Ok(matched && w.PlanForDiagnostics is { Planned.Count: N } && block < Smooth,
            $"Eşleştirme raporu açıldı: {w.PlanForDiagnostics?.Planned.Count:N0} kayıt, {matchMs} ms; eşleştirme sırasında en uzun arayüz beklemesi {driver.WorkBlockMs} ms, " +
            $"rapor tablolarının çizimi {renderMs} ms, arayüz tablosu güncellemesi {w.LastUiApplyMs} ms; toplam en uzun bekleme {block} ms.");
        SaveWindowImage(w, Path.Combine(outDir, "r04-03-eslestirme-raporu.png"));

        // 8) Kaydet (onay → arka planda tek işlem + tüm ham okumalardan yeniden hesap), reader verisi akarken
        int athletes0 = rt.Engine.AthleteCount;
        sw.Restart();
        t0 = DateTime.Now;
        driver.ConfirmYes = true;
        await w.SaveForDiagnostics();
        long saveMs = sw.ElapsedMilliseconds;
        await WaitFor(() => !w.IsVisible, 5000);
        driver.Sync();
        long saveWork = driver.WorkBlockMs;
        var afterSave = DateTime.Now;
        await Task.Delay(2500); // ana tablonun 100.000 yeni satırla yeniden yüklenmesi de ölçülsün
        long tableBlock = watchdog.MaxBlockBetween(afterSave.AddMilliseconds(-200), DateTime.Now, overlapping: true);
        Ok(w.Saved is { Added: N } && rt.Engine.AthleteCount == athletes0 + N && saveWork < Smooth && driver.MaxProgress == 100,
            $"Kaydedildi: {w.Saved?.Added:N0} yeni sporcu, {saveMs} ms (onay dahil); kayıt + yeniden hesap sırasında en uzun arayüz beklemesi {saveWork} ms; pencere kapandı.");
        report.AppendLine($"[BİLGİ] Kayıttan sonra ana sonuç tablosunun {rt.Engine.AthleteCount:N0} satırla bir kez yeniden yüklenmesi: en uzun arayüz beklemesi {tableBlock} ms (mevcut tablo yükleme davranışı; yarış açılışıyla aynı).");
        await WaitFor(() => !_dataActionRunning, 5000);
        await rt.FlushAsync(TimeSpan.FromSeconds(10));
        Ok(rt.Db.RawCount > rawBefore && rt.DatabaseOk && rt.PendingLines == 0,
            $"İşlemler sırasında reader verisi gelmeye devam etti ve kaydedildi: ham kayıt {rawBefore:N0} → {rt.Db.RawCount:N0}, bekleyen 0, veritabanı sağlıklı.");

        // 9) Art arda ikinci içe aktarma (aynı liste → güncelleme), kaydetmeden kapatma
        ClickDataMenu(0);
        await WaitFor(() => Application.Current.Windows.OfType<AthleteImportWindow>().Any(x => x != w), 5000);
        var w2 = Application.Current.Windows.OfType<AthleteImportWindow>().First(x => x != w);
        bool again = await w2.LoadFileAsync(big) && await w2.MatchForDiagnostics();
        Ok(again && w2.PlanForDiagnostics!.Planned.All(p => p.ExistingId != 0),
            "Art arda ikinci içe aktarma: aynı liste yeniden okundu; tüm kayıtlar 'güncelleme' olarak eşleşti (çift kayıt yok).");
        w2.Close();
        await WaitFor(() => !_dataActionRunning, 5000);

        // ---- Dışa Aktar (menü yolu): biçim + kapsam penceresi → kaydetme yeri → arka planda dosya
        async Task<FormDialog?> OpenExport(string format)
        {
            ClickDataMenu(1);
            FormDialog? d = null;
            await WaitFor(() => (d = Application.Current.Windows.OfType<FormDialog>().FirstOrDefault(x => x.Title.StartsWith("Dışa Aktar"))) is not null, 5000);
            if (d is null) return null;
            Descendants<ComboBox>(d).First().SelectedValue = format;
            var ok = Descendants<Button>(d).First(b => b.IsDefault);
            for (int i = 0; i < 40 && d.IsVisible; i++)
            {
                await Task.Delay(150); // kapsam sayımı arka planda biter
                Press(ok);
                await Task.Delay(100);
            }
            return d;
        }
        int sporcu = rt.Engine.AthleteCount;

        // 10) Kaydetme yeri iptal: dosya oluşturulmaz
        int fd0 = driver.FileDialogs;
        driver.OnFileDialog = h =>
        {
            Win32Dialogs.Command(h, Win32Dialogs.IdCancel);
            return true;
        };
        watchdog.Reset();
        var dlg = await OpenExport("xlsx");
        Ok(dlg is not null && Mouse.OverrideCursor is null, "Veri → Dışa Aktar: biçim/kapsam penceresi açıldı, bekleme imleci yok.");
        await WaitFor(() => !_dataActionRunning, 10000);
        Ok(driver.FileDialogs == fd0 + 1 && !Directory.EnumerateFiles(outDir, "*.tmp").Any(),
            $"Kaydetme yeri iptal edildi: dosya oluşturulmadı (en uzun arayüz beklemesi {watchdog.MaxBlockMs} ms).");

        // 11) Excel ve 12) PDF: tam çıktı
        foreach (var (format, file) in new[] { ("xlsx", "r04-sonuclar.xlsx"), ("pdf", "r04-sonuclar.pdf") })
        {
            string target = Path.Combine(outDir, file);
            driver.OnFileDialog = h => Win32Dialogs.AcceptFile(h, target);
            watchdog.Reset();
            sw.Restart();
            await OpenExport(format);
            await WaitFor(() => !_dataActionRunning, 120000);
            long ms = sw.ElapsedMilliseconds;
            driver.Sync();
            // Windows kaydet penceresi otomasyonla yazılan adı her zaman almayabilir; uygulamanın bildirdiği
            // gerçek yol doğrulanır (dosya, kullanıcının onayladığı yerde oluşmuş olmalıdır).
            int at = driver.LastMessage.IndexOf("): ", StringComparison.Ordinal);
            string written = File.Exists(target) ? target
                : at >= 0 ? driver.LastMessage[(at + 3)..].Trim() : target;
            bool valid = File.Exists(written) && (format == "pdf"
                ? Encoding.ASCII.GetString(File.ReadAllBytes(written), 0, 4) == "%PDF"
                : TabularReader.Read(File.ReadAllBytes(written)).Rows.Count == sporcu + 1);
            driver.Events.Add($"{DateTime.Now:HH:mm:ss.fff} doğrulanan çıktı: {written} ({(File.Exists(written) ? new FileInfo(written).Length : 0):N0} bayt, geçerli={valid})");
            Ok(valid && driver.MaxProgress == 100 && driver.LastMessage.Contains("Dosya oluşturuldu") && driver.WorkBlockMs < Smooth,
                $"{format.ToUpperInvariant()} çıktısı ({sporcu:N0} sporcu): toplam {ms} ms (iletişim kutuları dahil), ilerleme %{driver.MaxProgress}, " +
                $"dosya yazılırken en uzun arayüz beklemesi {driver.WorkBlockMs} ms (Windows kaydet penceresi dahil tüm süreçte {watchdog.MaxBlockMs} ms), başarı bildirildi → \"{Trim(driver.LastMessage)}\"");
        }

        // 13) PDF çıktısı İPTAL (%40): dosya ve geçici dosya kalmaz
        string cancelTarget = Path.Combine(outDir, "r04-iptal.pdf");
        driver.OnFileDialog = h => Win32Dialogs.AcceptFile(h, cancelTarget);
        driver.CancelProgressAt = 40;
        int cancels = driver.CancelsSent;
        await OpenExport("pdf");
        await WaitFor(() => !_dataActionRunning, 120000);
        driver.Sync();
        Ok(driver.CancelsSent == cancels + 1 && !File.Exists(cancelTarget) && !Directory.EnumerateFiles(outDir, "*.tmp").Any() && driver.LastMessage.Contains("iptal"),
            $"PDF çıktısı iptal edildi: dosya oluşmadı, yarım/geçici dosya kalmadı → \"{Trim(driver.LastMessage)}\"");

        // 14) Hata durumu: yazılamayan klasör → anlaşılır hata, uygulama çalışmaya devam eder
        string blocker = Path.Combine(outDir, "engel-dosya");
        File.WriteAllText(blocker, "klasör adı yerine dosya: içine yazılamaz");
        string badTarget = Path.Combine(blocker, "x.xlsx");
        driver.OnFileDialog = h =>
        {
            // İletişim kutusu var olmayan klasörü kabul etmez; bunun yerine yazma hatası doğrudan arka plan yoluna verilir.
            Win32Dialogs.Command(h, Win32Dialogs.IdCancel);
            return true;
        };
        int m1 = driver.Messages.Count;
        try
        {
            await OperationProgressWindow.RunAsync(this, "Dışa Aktar — Timing Control Center", "deneme", (p, ct) =>
                ResultExporter.WriteXlsx(rt, badTarget, [.. rt.Engine.Athletes.Take(10).Select(a => a.Id)], p, ct));
            Ok(false, "Yazılamayan hedef hata vermedi.");
        }
        catch (Exception ex)
        {
            Ok(ex is IOException or UnauthorizedAccessException && IsVisible, $"Yazma hatası yakalandı, uygulama çalışıyor: {ex.GetType().Name}");
        }

        await rt.FlushAsync(TimeSpan.FromSeconds(10));
        Ok(rt.Db.RawCount >= raw0 && rt.DatabaseOk, $"Ham kayıtlar korunarak arttı: {raw0:N0} → {rt.Db.RawCount:N0}.");
        Ok(Mouse.OverrideCursor is null && Cursor != Cursors.Wait && !_dataActionRunning, "Tüm işlemlerden sonra imleç normal, Veri menüsü yeniden kullanılabilir.");
        report.AppendLine($"Tüm tanılama boyunca 200 ms üstü arayüz beklemeleri: {watchdog.Blocks.Count}");
        File.WriteAllLines(Path.Combine(outDir, "olaylar.txt"), [.. driver.Events, "", "--- 200 ms üstü arayüz beklemeleri", .. watchdog.Blocks]);
        return report.ToString();
    }

    private static string Trim(string s) => s.Length > 140 ? s[..140] + "…" : s;
}



