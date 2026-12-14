using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 02 — bağımsız operasyon pencereleri. Bu pencereler ana pencereye bağlı (owned) değildir: ayrı olarak
/// büyütülüp küçültülebilir, görev çubuğunda ayrı görünür ve başka bir monitöre taşınabilir. Her tür pencereden
/// (dashboard'larda reader başına) yalnızca bir tane açılır; ana pencere kapanınca hepsi kapanır.
/// </summary>
public static class OpsWindows
{
    private static readonly Dictionary<string, Window> Open = [];
    private static readonly Dictionary<string, (Rect Bounds, WindowState State)> LastPlacement = [];

    internal static T ShowSingle<T>(string key, Func<T> create) where T : Window
    {
        if (Open.TryGetValue(key, out var existing))
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return (T)existing;
        }
        var w = create();
        // Aynı oturumda kapatılıp yeniden açılan pencere, son konumunda (ör. ikinci monitörde) açılır.
        if (LastPlacement.TryGetValue(key, out var p))
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = p.Bounds.Left;
            w.Top = p.Bounds.Top;
            w.Width = p.Bounds.Width;
            w.Height = p.Bounds.Height;
            if (p.State == WindowState.Maximized) w.Loaded += (_, _) => w.WindowState = WindowState.Maximized;
        }
        Open[key] = w;
        w.Closing += (_, _) =>
        {
            var bounds = w.WindowState == WindowState.Normal ? new Rect(w.Left, w.Top, w.Width, w.Height) : w.RestoreBounds;
            if (!bounds.IsEmpty) LastPlacement[key] = (bounds, w.WindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal);
        };
        w.Closed += (_, _) => Open.Remove(key);
        w.Show();
        return w;
    }

    public static IReadOnlyList<Window> OpenWindows => [.. Open.Values];

    public static void CloseAll()
    {
        foreach (var w in Open.Values.ToList()) w.Close();
    }

    /// <summary>
    /// Tanılama (--ops): bağımsız pencereleri açar, canlı veriyle güncellenmelerini bekler, görüntülerini kaydeder ve
    /// içeriklerini sonuç motoruyla karşılaştırır. Hiçbir veri değiştirmez.
    /// </summary>
    internal static async Task<string> RunDiagnosticsAsync(MainWindow main, EventRuntime rt, string dir)
    {
        System.IO.Directory.CreateDirectory(dir);
        var sb = new System.Text.StringBuilder();
        ShowReaderManager(main);
        ShowLivePasses(main);
        ShowAllDashboard(main);
        var finishReader = rt.Readers.FirstOrDefault(r => rt.Engine.Points.FirstOrDefault(p => p.Id == r.Config.PointId)?.Kind == PointKind.Finish) ?? rt.Readers[0];
        ShowReaderDashboard(main, finishReader.Config.Id);
        int expected = 4;
        if (rt.GetReaderGroups().FirstOrDefault(g => g.IsFinish) is { } finishGroup)
        {
            ShowPointDashboard(main, finishGroup.Key);   // Revizyon 25: Finish nokta dashboard'u
            expected = 5;
        }
        sb.AppendLine($"Açık bağımsız pencere: {Open.Count} (beklenen {expected}). Sahipli (owned) değil: {Open.Values.All(w => w.Owner is null)}; görev çubuğunda: {Open.Values.All(w => w.ShowInTaskbar)}; boyutlandırılabilir: {Open.Values.All(w => w.ResizeMode == ResizeMode.CanResize)}.");
        // İkinci kez açma isteği yeni pencere açmamalı.
        ShowLivePasses(main);
        ShowReaderManager(main);
        sb.AppendLine(Open.Count == expected ? "[OK] Her pencereden yalnızca bir tane açılıyor." : $"[HATA] Pencere sayısı {Open.Count}.");
        await Task.Delay(TimeSpan.FromSeconds(4));
        // Görüntüler veri akarken (reader'lar bağlıyken) alınır.
        int n = 0;
        foreach (var (key, w) in Open.ToList())
        {
            if (w.WindowState == WindowState.Minimized) continue;
            MainWindow.SaveWindowImage(w, System.IO.Path.Combine(dir, $"ops{++n}-{key.Replace(':', '-')}.png"));
        }
        // Doğrulama için bağlantılar kesilir ve kuyruk boşaltılır; pencereler son durumu gösterir.
        await rt.DisconnectAllAsync();
        await rt.FlushAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        sb.AppendLine($"{n} pencere görüntüsü kaydedildi.");
        if (Open.GetValueOrDefault("readers") is ReaderManagerWindow rm)
        {
            sb.AppendLine("— Reader Yönetimi");
            sb.Append(rm.SelfCheck());
        }
        if (Open.GetValueOrDefault("live") is LivePassesWindow lp)
        {
            sb.AppendLine("— Canlı Geçişler");
            sb.Append(lp.SelfCheck());
        }
        CloseAll();
        sb.AppendLine(Open.Count == 0 ? "[OK] Pencereler kapatıldı." : "[HATA] Pencere kapanmadı.");
        return sb.ToString();
    }

    public static void ShowReaderManager(MainWindow main)
    {
        if (main.NeedEvent()) ShowSingle("readers", () => new ReaderManagerWindow(main));
    }

    public static void ShowLivePasses(MainWindow main)
    {
        if (main.NeedEvent()) ShowSingle("live", () => new LivePassesWindow(main));
    }

    /// <summary>Revizyon 34: Manuel Derece Girişi (tek pencere; göğüs no verilirse o sporcu yüklenir).</summary>
    public static ManualEntryWindow? ShowManualEntry(MainWindow main, string? bib = null)
    {
        if (!main.NeedEvent()) return null;
        var w = ShowSingle("manual-entry", () => new ManualEntryWindow(main));
        if (!string.IsNullOrWhiteSpace(bib))
        {
            if (w.IsLoaded) w.LoadBib(bib);
            else w.Loaded += (_, _) => w.LoadBib(bib);
        }
        return w;
    }

    /// <summary>Revizyon 34: Toplu Derece Hesaplama (tek pencere).</summary>
    public static BatchEstimateWindow? ShowBatchEstimate(MainWindow main) =>
        main.NeedEvent() ? ShowSingle("batch-estimate", () => new BatchEstimateWindow(main)) : null;

    private static int _speakerCount;

    /// <summary>
    /// Revizyon 33: Spiker Ekranı. Diğer pencerelerden farklı olarak her seçimde YENİ bir pencere açılır: birden çok spiker ekranı
    /// farklı süzgeçlerle (ör. 15K Finish, 21K Finish) aynı anda çalışabilir. Yeni pencere öncekinin biraz sağ altında açılır.
    /// </summary>
    public static SpeakerWindow? ShowSpeaker(MainWindow main)
    {
        if (!main.NeedEvent()) return null;
        int n = ++_speakerCount;
        int open = Open.Keys.Count(k => k.StartsWith("speaker:", StringComparison.Ordinal));
        return ShowSingle("speaker:" + n, () =>
        {
            var w = new SpeakerWindow(main, n);
            if (open > 0)
            {
                w.WindowStartupLocation = WindowStartupLocation.Manual;
                var area = SystemParameters.WorkArea;
                w.Left = area.Left + Math.Max(0, (area.Width - w.Width) / 2) + 36 * open;
                w.Top = area.Top + Math.Max(0, (area.Height - w.Height) / 2) + 36 * open;
            }
            return w;
        });
    }

    public static void ShowReaderDashboard(MainWindow main, int readerId)
    {
        if (main.NeedEvent()) ShowSingle("dash:" + readerId, () => new ReaderDashboardWindow(main, readerId));
    }

    /// <summary>Revizyon 25: ölçüm noktası dashboard'u (alt kaynaklar ayrı ayrı).</summary>
    public static void ShowPointDashboard(MainWindow main, string groupKey)
    {
        if (main.NeedEvent()) ShowSingle("point:" + groupKey, () => new PointDashboardWindow(main, groupKey));
    }

    public static void ShowAllDashboard(MainWindow main)
    {
        if (main.NeedEvent()) ShowSingle("dash:all", () => new AllReadersDashboardWindow(main));
    }

    /// <summary>Revizyon 79: Tüm Reader Dashboard (tek pencere; bütün reader'lar ayrıntılı kart olarak).</summary>
    public static ReaderWallWindow? ShowReaderWall(MainWindow main) =>
        main.NeedEvent() ? ShowSingle("dash:wall", () => new ReaderWallWindow(main)) : null;

    /// <summary>Revizyon 61: merkezi envanter penceresi (salt okunur; açık yarış GEREKMEZ, tek pencere).</summary>
    /// <summary>Revizyon 73: yarış hazırlık kontrolü.</summary>
    public static RaceReadinessWindow ShowReadiness(MainWindow main) => ShowSingle("readiness", () => new RaceReadinessWindow(main));

    public static InventoryWindow ShowInventory(MainWindow main) => ShowSingle("inventory", () => new InventoryWindow(main));

    /// <summary>Revizyon 91: Web Servisleri (yarıştan bağımsız tek pencere).</summary>
    public static WebServicesWindow ShowWebServices(MainWindow main) => ShowSingle("webservices", () => new WebServicesWindow(main));

    /// <summary>Revizyon 83: Parkur Takibi (tek pencere; ikinci monitöre taşınabilir, tam ekran).</summary>
    public static CourseTrackingWindow? ShowTracking(MainWindow main) => main.NeedEvent() ? ShowSingle("tracking", () => new CourseTrackingWindow(main)) : null;
}

/// <summary>
/// Reader ve saha bilgisayarı durumları. İki durum birbirinden bağımsızdır.
/// Doğrulanmamış hiçbir bağlantı "Online" gösterilmez.
/// </summary>
/// <summary>Revizyon 71: siyah reader ışığının yazısı koyu zeminde okunsun (gösterge siyah, yazı metin renginde).</summary>
public sealed class ReaderText : System.Windows.Data.IValueConverter
{
    public static ReaderText Instance { get; } = new();

    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is Brush b ? OpsStatus.TextBrush(b) : value;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Revizyon 71: siyah reader ışığına ince açık çerçeve (diğer renklerde çerçeve dolgu ile aynı).</summary>
public sealed class ReaderOutline : System.Windows.Data.IValueConverter
{
    public static ReaderOutline Instance { get; } = new();

    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Brush b && ReferenceEquals(b, Theme.Brush("ReaderBlackBrush")) ? Theme.Brush("ReaderOutlineBrush") : value;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

internal static class OpsStatus
{
    private static HashSet<string>? _localIps;

    private static bool En => Loc.Instance.Language == "en";

    /// <summary>
    /// Revizyon 71: reader durumu YALNIZCA ortak ışıktan (<see cref="EventRuntime.GetReaderLight"/>, READER RENK STANDARDI) — siyah: bağlı değil;
    /// kırmızı: bağlı, saat eşit değil ya da doğrulanmadı; yeşil: bağlı ve saat doğrulandı. "Online" yalnızca yeşilde yazılır.
    /// </summary>
    public static (string Text, Brush Brush, string Tip) Reader(ReaderRuntime r, EventRuntime rt)
    {
        var light = rt.GetReaderLight(r);
        string text = light.Color switch
        {
            ReaderLightColor.Green => "Online",
            ReaderLightColor.Red => rt.DataClass == DataClass.Sim ? (En ? "Connected (virtual)" : "Bağlı (sanal)") : (En ? "Connected · clock?" : "Bağlı · saat ?"),
            _ => r.State is ConnectionState.Connecting or ConnectionState.Reconnecting ? (En ? "Connecting" : "Bağlanıyor") : light.Text == "IP yok" ? (En ? "No IP" : "IP yok")
                 : EventRuntime.IsFileReader(r.Config) ? ReaderGroupText.L("Dosya kaynağı", "File source") : "Offline",
        };
        return (text, LightBrush(light.Color), light.Detail);
    }

    /// <summary>Ortak ışık renkleri (bütün ekranlarda aynı; gösterge / nokta dolgusu).</summary>
    public static Brush LightBrush(ReaderLightColor color) => Theme.Brush(color switch
    {
        ReaderLightColor.Green => "ReaderGreenBrush",
        ReaderLightColor.Red => "ReaderRedBrush",
        _ => "ReaderBlackBrush",
    });

    /// <summary>Durum YAZISI rengi: siyah durumda yazı normal metin renginde (koyu zeminde okunur), gösterge siyah kalır.</summary>
    public static Brush TextBrush(Brush light) => ReferenceEquals(light, Theme.Brush("ReaderBlackBrush")) ? Theme.Brush("TextBrush") : light;

    /// <summary>
    /// Saha bilgisayarı durumu. Timing Agent henüz olmadığı için uzak bilgisayar DOĞRULANAMAZ; yalnızca bilgisayar
    /// bu programın çalıştığı bilgisayarsa "Online" gösterilir.
    /// </summary>
    public static (string Text, Brush Brush, string Tip) Computer(ReaderConfig c, bool sim, bool mainMachine = false)
    {
        // Revizyon 15-B: Finish reader'ı her zaman ana makineye (programın çalıştığı bilgisayar) Ethernet ile bağlıdır.
        if (mainMachine)
        {
            return sim
                ? (En ? "Main PC (simulation)" : "Ana Makine (simülasyon)", Theme.Brush("MutedBrush"), En ? "Finish reader of the main computer; simulation." : "Ana makinenin Finish reader'ı; simülasyon.")
                : (En ? "Main PC" : "Ana Makine", Theme.Brush("GreenBrush"),
                   En ? "The Finish reader is connected to this main computer over Ethernet; the program runs here." : "Finish reader'ı bu ana bilgisayara Ethernet ile bağlıdır; program bu bilgisayarda çalışıyor.");
        }
        if (c.ComputerName.Length == 0 && c.ComputerIp.Length == 0)
        {
            return (En ? "Not configured" : "Henüz yapılandırılmadı", Theme.Brush("MutedBrush"), En ? "No computer entered for this reader." : "Bu reader için bilgisayar girilmedi.");
        }
        if (sim)
        {
            return (En ? "Virtual (simulation)" : "Sanal (simülasyon)", Theme.Brush("MutedBrush"),
                En ? "Simulation computer name; there is no real device." : "Simülasyon bilgisayar adı; gerçek bir cihaz yoktur.");
        }
        if (IsThisComputer(c))
        {
            return (En ? "Online (this PC)" : "Online (bu bilgisayar)", Theme.Brush("GreenBrush"),
                En ? "The program is running on this computer." : "Program bu bilgisayarda çalışıyor.");
        }
        return (En ? "Not verified" : "Doğrulanamıyor", Theme.Brush("MutedBrush"),
            En ? "Timing Agent is not developed yet; the remote computer's status cannot be verified." : "Timing Agent henüz geliştirilmedi; uzak bilgisayarın durumu doğrulanamaz.");
    }

    /// <summary>Reader'ın bilgisayar adı: Finish reader'ı için "Ana Makine", diğerlerinde girilen ad (boşsa boş metin).</summary>
    public static string ComputerLabel(EventRuntime rt, ReaderConfig c) =>
        rt.IsMainMachineDevice(c) ? (En ? "Main PC" : "Ana Makine") : c.ComputerName;   // Revizyon 55: gerçekten atanmış bilgisayar (uzak Finish'te saha bilgisayarı)

    public static bool IsThisComputer(ReaderConfig c)
    {
        if (c.ComputerName.Length > 0 && string.Equals(c.ComputerName, Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return true;
        if (c.ComputerIp.Length == 0 || !IPAddress.TryParse(c.ComputerIp, out var ip)) return false;
        try
        {
            _localIps ??= [.. NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address.ToString())];
        }
        catch
        {
            _localIps = [];
        }
        return _localIps.Contains(ip.ToString());
    }

    public static string RaceName(EventRuntime rt, int raceId) =>
        raceId == 0 ? (En ? "All distances" : "Tüm mesafeler") : rt.Engine.Races.FirstOrDefault(r => r.Id == raceId)?.Name ?? "?";
}

/// <summary>Operasyon pencerelerinin ortak iskeleti: başlık, veri sınıfı rozeti, araç çubuğu, gövde, durum satırı.</summary>
public abstract class OpsWindow : Window
{
    private readonly DispatcherTimer _timer;
    private EventRuntime? _bound;
    private readonly TextBlock _eventText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
    private readonly TextBlock _badgeText = new() { FontWeight = FontWeights.SemiBold, FontSize = 11 };
    private readonly Border _badge = new() { CornerRadius = new CornerRadius(3), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    protected readonly TextBlock StatusText = new() { Foreground = Theme.Brush("MutedBrush"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

    protected OpsWindow(MainWindow main, string title, double width, double height, TimeSpan tick)
    {
        Main = main;
        Heading = title;
        Title = title + " — YBT";
        Width = width;
        Height = height;
        MinWidth = 560;
        MinHeight = 320;
        ShowInTaskbar = true;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Theme.Brush("BgBrush");
        Foreground = Theme.Brush("TextBrush");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12.5;
        UseLayoutRounding = true;
        WindowFrame.Apply(this); // Revizyon 47: ortak özel başlık çubuğu
        Icon = main.Icon;
        Language = main.Language;
        _timer = new DispatcherTimer(tick, DispatcherPriority.Background, (_, _) => SafeTick(), Dispatcher);
        Loaded += (_, _) =>
        {
            SafeTick();
            _timer.Start();
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            if (_bound is not null) OnUnbind(_bound);
            _bound = null;
        };
    }

    protected MainWindow Main { get; }
    protected string Heading { get; }
    protected MainViewModel Vm => (MainViewModel)Main.DataContext;
    protected EventRuntime? Rt => _bound;
    protected bool Sim => _bound?.DataClass == DataClass.Sim;
    protected static bool En => Loc.Instance.Language == "en";
    protected static string L(string tr, string en) => En ? en : tr;

    /// <summary>Pencere düzeni: başlık şeridi, (isteğe bağlı) araç çubuğu, gövde, durum satırı.</summary>
    protected void SetLayout(string glyph, FrameworkElement? toolbar, FrameworkElement body, FrameworkElement? footerExtra = null)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = new DockPanel { LastChildFill = true };
        head.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 18, Foreground = Theme.Brush("AccentBrush"), VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(new TextBlock { Text = Heading, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        _badge.Child = _badgeText;
        if (ShowsEvent)
        {
            head.Children.Add(_badge);
            head.Children.Add(_eventText);
        }
        foreach (UIElement child in head.Children) DockPanel.SetDock(child, Dock.Left);
        head.Children.Add(new Border());
        root.Children.Add(new Border
        {
            Background = Theme.Brush("PanelBrush"), BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 10, 16, 10), Child = head,
        });

        if (toolbar is not null)
        {
            var bar = new Border { Padding = new Thickness(16, 10, 16, 6), Child = toolbar };
            Grid.SetRow(bar, 1);
            root.Children.Add(bar);
        }
        var bodyHost = new Border { Padding = new Thickness(16, 6, 16, 8), Child = body };
        Grid.SetRow(bodyHost, 2);
        root.Children.Add(bodyHost);

        var foot = new DockPanel { LastChildFill = true };
        if (footerExtra is not null)
        {
            DockPanel.SetDock(footerExtra, Dock.Right);
            foot.Children.Add(footerExtra);
        }
        foot.Children.Add(StatusText);
        var footer = new Border
        {
            Background = Theme.Brush("PanelBrush"), BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(16, 6, 16, 6), Child = foot,
        };
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);
        Content = root;
    }

    private void SafeTick()
    {
        try
        {
            var rt = Vm.Runtime;
            if (!ReferenceEquals(rt, _bound))
            {
                if (_bound is not null) OnUnbind(_bound);
                _bound = rt;
                (_badgeText.Text, _badge.Background, _badgeText.Foreground) = rt is null
                    ? (L("YARIŞ AÇIK DEĞİL", "NO EVENT OPEN"), Theme.Brush("Panel2Brush"), Theme.Brush("MutedBrush"))
                    : rt.DataClass == DataClass.Sim
                        ? (L("SİMÜLASYON", "SIMULATION"), Theme.Brush("AmberBrush"), (Brush)Brushes.Black)
                        : (L("GERÇEK VERİ", "REAL DATA"), Theme.Brush("GreenBrush"), (Brush)Brushes.Black);
                _eventText.Text = rt?.Name ?? "";
                if (rt is not null) OnBind(rt);
            }
            if (rt is { IsBulkUpdating: true }) return; // toplu kayıt sürüyor: kilit bekleyip donmamak için bu tur atlanır
            OnTick();
        }
        catch (Exception ex)
        {
            Trace.WriteLine(ex);
            StatusText.Foreground = Theme.Brush("RedBrush");
            StatusText.Text = L("Güncelleme hatası: ", "Refresh error: ") + ex.Message;
        }
    }

    /// <summary>Revizyon 61: başlıkta yarış rozeti / adı gösterilir mi (yarıştan bağımsız pencerelerde — ör. Envanter — gösterilmez).</summary>
    protected virtual bool ShowsEvent => true;

    protected virtual void OnBind(EventRuntime rt)
    {
    }

    protected virtual void OnUnbind(EventRuntime rt)
    {
    }

    protected abstract void OnTick();

    // ---------------- ortak yardımcılar ----------------
    protected Button ToolbarButton(string glyph, string text, Action click, bool primary = false)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new TextBlock { Text = text, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var b = new Button { Content = content, Margin = new Thickness(0, 0, 8, 4), Padding = new Thickness(12, 5, 12, 5) };
        if (primary) b.Style = (Style)FindResource("PrimaryButton");
        b.Click += (_, _) => Run(click);
        return b;
    }

    protected void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            FormDialog.Error(this, ex.Message);
        }
    }

    protected static DataGrid NewGrid()
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false, SelectionMode = DataGridSelectionMode.Single,
            HeadersVisibility = DataGridHeadersVisibility.Column, EnableRowVirtualization = true, EnableColumnVirtualization = true,
            CanUserReorderColumns = true, CanUserResizeColumns = true, CanUserSortColumns = true,
        };
        VirtualizingPanel.SetVirtualizationMode(grid, VirtualizationMode.Recycling);
        return grid;
    }

    protected static DataGridTextColumn TextColumn(string header, string path, double width, bool mono = false)
    {
        var col = new DataGridTextColumn
        {
            Header = header, Binding = new Binding(path) { Mode = BindingMode.OneWay }, SortMemberPath = path,
            Width = double.IsNaN(width) ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(width),
        };
        if (mono) col.FontFamily = new FontFamily("Consolas");
        return col;
    }

    /// <summary>Renkli nokta + metin (durum sütunu).</summary>
    protected static DataGridTemplateColumn StatusColumn(string header, string textPath, string brushPath, string tipPath, double width)
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        panel.SetBinding(ToolTipProperty, new Binding(tipPath));
        var dot = new FrameworkElementFactory(typeof(Ellipse));
        dot.SetValue(WidthProperty, 9.0);
        dot.SetValue(HeightProperty, 9.0);
        dot.SetValue(MarginProperty, new Thickness(2, 0, 7, 0));
        dot.SetBinding(Shape.FillProperty, new Binding(brushPath));
        dot.SetBinding(Shape.StrokeProperty, new Binding(brushPath) { Converter = ReaderOutline.Instance });
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(textPath));
        text.SetBinding(TextBlock.ForegroundProperty, new Binding(brushPath) { Converter = ReaderText.Instance });
        panel.AppendChild(dot);
        panel.AppendChild(text);
        return new DataGridTemplateColumn { Header = header, CellTemplate = new DataTemplate { VisualTree = panel }, Width = width, SortMemberPath = textPath };
    }

    /// <summary>Satır içi simge düğmesi. Tıklama, ızgaradaki ortak Click işleyicisine Tag ile gelir.</summary>
    internal static DataGridTemplateColumn IconColumn(string header, string glyph, string tag, string tip, bool enabled)
    {
        var button = new FrameworkElementFactory(typeof(Button));
        button.SetValue(ContentProperty, glyph);
        button.SetValue(FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        button.SetValue(FontSizeProperty, 13.0);
        button.SetValue(TagProperty, tag);
        button.SetValue(ToolTipProperty, tip);
        button.SetValue(ToolTipService.ShowOnDisabledProperty, true);
        button.SetValue(IsEnabledProperty, enabled);
        button.SetValue(PaddingProperty, new Thickness(6, 2, 6, 2));
        button.SetValue(MarginProperty, new Thickness(2, 1, 2, 1));
        button.SetValue(FocusableProperty, false);
        if (Application.Current.Resources["MiniButton"] is Style style) button.SetValue(StyleProperty, style);
        return new DataGridTemplateColumn
        {
            Header = header, CellTemplate = new DataTemplate { VisualTree = button }, Width = 42, CanUserSort = false, CanUserResize = false,
        };
    }

    protected static string Clock(DateTime? value) => value is DateTime v ? TimeFormat.ShowClock(v) : "—";
}
