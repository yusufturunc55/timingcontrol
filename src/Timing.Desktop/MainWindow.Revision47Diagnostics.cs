using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Timing.App;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r47, --demo ile): bütün pencere türlerinde ortak özel başlık çubuğu. Her pencere açılır; çerçeve, simge, başlık, düğmeler
    /// (boyutlandırılamayan pencerede yalnızca Kapat), Windows isabet testi (başlık = sürükleme / çift tık alanı, düğmeler tıklanabilir, kenarlar
    /// boyutlandırma), açılışta çalışma alanı içinde olma, Ekranı Kapla (görev çubuğunu örtmez, taşmaz) / Önceki Boyut, Küçült, Kapat ve Windows'un
    /// kapatma komutu (Alt+F4 ile aynı yol) denetlenir. Ana pencerede tam ekran (başlık gizli, monitörü kaplar). Birden çok monitör varsa ikinci monitörde
    /// ekranı kaplama. Simülasyon yarışı; reader'a bağlanılmaz, veri değiştirilmez.
    /// </summary>
    public async Task<string> RunRevision47DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        void Info(string text) => report.AppendLine("[BİLGİ] " + text);
        await WaitFor(() => IsVisible && Rt is not null, 20000);
        await Task.Delay(1500);
        Pump();
        var rt = Rt!;

        async Task Settle()
        {
            Pump();
            await Task.Delay(250);
            Pump();
        }

        // ---- 1) Ana pencere
        await CheckWindow(this, "Ana pencere", close: false);
        Ok(Vm.ProgramVersionText.Length > 0 && FindAll<System.Windows.Controls.TextBlock>(this).Any(t => t.Text == Vm.ProgramVersionText && t.IsVisible),
            $"Ana ekranda sürüm numarası görünüyor ({Vm.ProgramVersionText}).");
        SaveFullImage(this, Path.Combine(outDir, "r47-01-ana.png"));

        // Tam ekran: başlık gizli, monitörü (görev çubuğu dahil) kaplar; çıkınca başlık geri gelir.
        SetFullScreen(true);
        await Settle();
        var fsHwnd = new WindowInteropHelper(this).Handle;
        var mon = R33Monitors().FirstOrDefault(m => m.Handle == R33MonitorFromWindow(fsHwnd, 2));
        R33GetWindowRect(fsHwnd, out var fsRect);
        var fs = WindowFrame.Describe(this);
        Ok(!fs.TitleVisible && WindowStyle == WindowStyle.None && fsRect.Left <= mon.Bounds.Left && fsRect.Top <= mon.Bounds.Top
           && fsRect.Right >= mon.Bounds.Right && fsRect.Bottom >= mon.Bounds.Bottom,
            $"Tam ekran: başlık çubuğu gizli, pencere monitörü kaplıyor ({fsRect.Left},{fsRect.Top} – {fsRect.Right},{fsRect.Bottom}).");
        SetFullScreen(false);
        await Settle();
        Ok(WindowFrame.Describe(this).TitleVisible && WindowStyle == WindowStyle.SingleBorderWindow && ResizeMode == ResizeMode.CanResize,
            "Tam ekrandan çıkış: başlık çubuğu ve üç düğme geri geldi.");

        // ---- 2) Bağımsız pencereler (OpsWindow)
        OpsWindows.ShowReaderManager(this);
        await CheckOps<ReaderManagerWindow>("Reader Yönetimi", Path.Combine(outDir, "r47-02-reader-yonetimi.png"));
        OpsWindows.ShowReaderDashboard(this, rt.Readers.First().Config.Id);
        await CheckOps<ReaderDashboardWindow>("Reader Dashboard", null);
        OpsWindows.ShowAllDashboard(this);
        await CheckOps<AllReadersDashboardWindow>("Tüm Reader'lar Dashboard", null);
        OpsWindows.ShowLivePasses(this);
        await CheckOps<LivePassesWindow>("Canlı Geçişler", null, multiMonitor: true);
        var speaker = OpsWindows.ShowSpeaker(this);
        if (speaker is not null) await CheckWindow(speaker, "Spiker Ekranı", close: true, image: Path.Combine(outDir, "r47-03-spiker.png"));
        else Ok(false, "Spiker Ekranı açılamadı.");
        var manual = OpsWindows.ShowManualEntry(this);
        if (manual is not null) await CheckWindow(manual, "Manuel Derece", close: true);
        else Ok(false, "Manuel Derece açılamadı.");
        var batch = OpsWindows.ShowBatchEstimate(this);
        if (batch is not null) await CheckWindow(batch, "Toplu Derece", close: true);
        else Ok(false, "Toplu Derece açılamadı.");
        await CheckWindow(ShowAssistant(), "YBT Asistan", close: true);
        await CheckWindow(ShowControlCenter(), "YBT Kontrol", close: true);

        // ---- 3) Diğer pencereler
        var settings = new SettingsWindow(Vm, this);
        settings.Show();
        await CheckWindow(settings, "Ayarlar", close: true, image: Path.Combine(outDir, "r47-04-ayarlar.png"));
        var import = new AthleteImportWindow(this, rt);
        import.Show();
        await CheckWindow(import, "Sporcu İçe Aktar", close: true);
        try
        {
            var editor = ShowDistanceEditor(rt.Engine.Races.First().Id, modal: false);
            await CheckWindow(editor, "Mesafe Düzenle", close: true, image: Path.Combine(outDir, "r47-05-mesafe-duzenle.png"));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            Info("Mesafe Düzenle simülasyon yarışında açılmadı: " + ex.Message);
        }
        var dialog = new FormDialog("Onay — deneme", this);
        dialog.AddNote("Bu küçük, boyutlandırılamayan bir iletişim kutusudur.");
        dialog.Show();
        await CheckWindow(dialog, "Küçük iletişim kutusu", close: false, image: Path.Combine(outDir, "r47-06-iletisim.png"));
        // Windows kapatma komutu (Alt+F4 ile aynı WM_SYSCOMMAND / SC_CLOSE yolu)
        R47SendMessage(new WindowInteropHelper(dialog).Handle, 0x0112, (IntPtr)0xF060, IntPtr.Zero);
        await Settle();
        Ok(!dialog.IsVisible && !dialog.IsLoaded, "Küçük iletişim kutusu Windows kapatma komutuyla (Alt+F4 yolu) kapandı.");
        var clock = new ClockSyncWindow(rt, this);
        clock.Show();
        await CheckWindow(clock, "Saat Senkronizasyonu", close: true);

        // İlerleme penceresi (kip içi): pencere açıkken denetlenir
        (bool Applied, IReadOnlyList<string> Buttons) progress = (false, []);
        var probe = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Normal, (s, _) =>
        {
            ((DispatcherTimer)s!).Stop();
            if (OperationProgressWindow.Active is { } a) progress = (WindowFrame.IsApplied(a), WindowFrame.Describe(a).Buttons);
        }, Dispatcher);
        probe.Start();
        await OperationProgressWindow.RunAsync(this, "İşlem — deneme", "Bekleniyor…", (_, _) => { Thread.Sleep(1200); return 0; });
        Ok(progress.Applied && progress.Buttons.SequenceEqual(["Kapat"]), "İlerleme penceresi: özel başlık, yalnızca Kapat.");

        Ok(Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible).All(WindowFrame.IsApplied),
            "Açık bütün pencerelerde özel başlık çubuğu: " + string.Join(", ", Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible).Select(w => w.GetType().Name)));
        Info("Fareyle sürükleme ve çift tıklama gerçek fareyle denenmedi; Windows isabet testiyle (başlık = HTCAPTION) doğrulandı. Görsel DPI ölçeklemesi yalnızca bu bilgisayarın ölçeğinde görüldü.");
        return report.ToString();

        async Task CheckOps<T>(string name, string? image, bool multiMonitor = false) where T : Window
        {
            await Settle();
            if (OpsWindows.OpenWindows.OfType<T>().FirstOrDefault() is { } w) await CheckWindow(w, name, close: true, image, multiMonitor);
            else Ok(false, name + " açılamadı.");
        }

        async Task CheckWindow(Window w, string name, bool close, string? image = null, bool multiMonitor = false)
        {
            await WaitFor(() => w.IsLoaded, 5000);
            await Settle();
            var d = WindowFrame.Describe(w);
            bool resizable = w.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
            string[] expected = resizable ? ["Küçült", "Ekranı Kapla", "Kapat"] : w.ResizeMode == ResizeMode.NoResize ? ["Kapat"] : ["Küçült", "Kapat"];
            var chrome = WindowChrome.GetWindowChrome(w);
            Ok(WindowFrame.IsApplied(w) && chrome is not null && chrome.GlassFrameThickness == new Thickness(0) && d.TitleVisible && d.Title == w.Title
               && w.Title.Length > 0 && w.Icon is not null && d.Buttons.SequenceEqual(expected),
                $"{name}: özel başlık (simge + \"{w.Title}\"), düğmeler: {string.Join(" / ", d.Buttons)}.");

            // Windows isabet testi: başlık = taşıma alanı, Kapat düğmesi istemci (tıklanır), sol kenar = boyutlandırma (yalnızca boyutlandırılabilir).
            var hwnd = new WindowInteropHelper(w).Handle;
            R33GetWindowRect(hwnd, out var r);
            var toDevice = PresentationSource.FromVisual(w)!.CompositionTarget!.TransformToDevice;
            int titleY = r.Top + (int)(WindowFrame.TitleHeight / 2 * toDevice.M22);
            int caption = HitTest(hwnd, r.Left + (r.Right - r.Left) / 3, titleY);
            int closeHit = HitTest(hwnd, r.Right - (int)(20 * toDevice.M11), titleY);
            int edge = HitTest(hwnd, r.Left + 1, r.Top + (r.Bottom - r.Top) / 2);
            Ok(caption == 2 && closeHit == 1 && (resizable ? edge == 10 : edge != 10),
                $"{name}: başlık sürükleme / çift tık alanı (HTCAPTION), düğme tıklanabilir, kenar {(resizable ? "boyutlandırır" : "boyutlandırmaz")} (isabet {caption} / {closeHit} / {edge}).");

            if (WindowFrame.Bounds(w) is { } b && w.WindowState == WindowState.Normal)
            {
                Ok(b.Window.Left >= b.Work.Left - 2 && b.Window.Top >= b.Work.Top - 2 && b.Window.Right <= b.Work.Right + 2 && b.Window.Bottom <= b.Work.Bottom + 2,
                    $"{name}: açılışta çalışma alanı içinde (pencere {b.Window.Left:0},{b.Window.Top:0} {b.Window.Width:0}×{b.Window.Height:0}; alan {b.Work.Width:0}×{b.Work.Height:0}).");
            }
            if (image is not null) SaveFullImage(w, image);

            if (resizable)
            {
                await MaximizeCheck(w, name);
                if (multiMonitor) await SecondMonitorCheck(w, name);
                WindowFrame.Click(w, "Küçült");
                await Settle();
                bool minimized = w.WindowState == WindowState.Minimized;
                w.WindowState = WindowState.Normal;
                await Settle();
                Ok(minimized && w.WindowState == WindowState.Normal, $"{name}: Küçült → simge durumunda; geri açıldı.");
            }
            if (close)
            {
                WindowFrame.Click(w, "Kapat");
                await Settle();
                Ok(!w.IsVisible, $"{name}: Kapat düğmesiyle kapandı.");
            }
        }

        async Task MaximizeCheck(Window w, string name)
        {
            WindowFrame.Click(w, "Ekranı Kapla");
            await Settle();
            var d = WindowFrame.Describe(w);
            bool inside = false;
            string text = "";
            if (WindowFrame.Bounds(w) is { } b)
            {
                // Görünen alan = pencere − taşma payı; çalışma alanına eşit olmalı (görev çubuğunu örtmez, kenarlar ekran dışında kalmaz).
                double l = b.Window.Left + d.Padding.Left, t = b.Window.Top + d.Padding.Top, rr = b.Window.Right - d.Padding.Right, bb = b.Window.Bottom - d.Padding.Bottom;
                inside = Math.Abs(l - b.Work.Left) <= 2 && Math.Abs(t - b.Work.Top) <= 2 && Math.Abs(rr - b.Work.Right) <= 2 && Math.Abs(bb - b.Work.Bottom) <= 2;
                text = $"görünen {l:0},{t:0} – {rr:0},{bb:0}; çalışma alanı {b.Work.Left:0},{b.Work.Top:0} – {b.Work.Right:0},{b.Work.Bottom:0}";
            }
            Ok(w.WindowState == WindowState.Maximized && inside && d.Buttons.Contains("Önceki Boyut"),
                $"{name}: Ekranı Kapla — görev çubuğunu örtmüyor, taşmıyor ({text}).");
            WindowFrame.Click(w, "Önceki Boyut");
            await Settle();
            Ok(w.WindowState == WindowState.Normal && WindowFrame.Describe(w).Buttons.Contains("Ekranı Kapla"), $"{name}: Önceki Boyut → normal.");
        }

        async Task SecondMonitorCheck(Window w, string name)
        {
            var monitors = R33Monitors();
            var hwnd = new WindowInteropHelper(w).Handle;
            var current = R33MonitorFromWindow(hwnd, 2);
            var second = monitors.FirstOrDefault(m => m.Handle != current);
            if (monitors.Count < 2 || second.Handle == IntPtr.Zero)
            {
                Info($"{name}: bu bilgisayarda {monitors.Count} monitör algılandı; ikinci monitörde ekranı kaplama DENETLENMEDİ (gerçek ortamda elle sınanmalı).");
                return;
            }
            var toDip = PresentationSource.FromVisual(w)!.CompositionTarget!.TransformFromDevice;
            var target = toDip.Transform(new Point(second.Work.Left + 40, second.Work.Top + 40));
            w.Left = target.X;
            w.Top = target.Y;
            await Settle();
            Ok(R33MonitorFromWindow(hwnd, 2) == second.Handle, $"{name}: ikinci monitöre ({second.Name}) taşındı.");
            await MaximizeCheck(w, name + " (ikinci monitör)");
        }
    }

    private static int HitTest(IntPtr hwnd, int x, int y) => (int)R47SendMessage(hwnd, 0x0084, IntPtr.Zero, (IntPtr)((y << 16) | (x & 0xFFFF)));

    /// <summary>Tanılama: pencerenin tamamı (başlık çubuğu dahil) görüntü olarak.</summary>
    internal static void SaveFullImage(Window w, string path)
    {
        var dpi = VisualTreeHelper.GetDpi(w);
        int width = (int)Math.Ceiling(w.ActualWidth * dpi.DpiScaleX), height = (int)Math.Ceiling(w.ActualHeight * dpi.DpiScaleY);
        if (width <= 0 || height <= 0) return;
        var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(w);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr R47SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
}
