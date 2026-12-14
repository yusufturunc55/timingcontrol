using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Timing.App;
using Timing.Clock;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 79: Tüm Reader Dashboard — açık yarışın bütün reader'ları tek pencerede kart olarak (Reader Yönetimi → "Tüm Reader Dashboard").
/// Bağımsız, büyütülebilir, ikinci monitöre taşınabilir pencere (<see cref="OpsWindows.ShowSingle{T}"/>); F11 tam ekran. Veri YALNIZCA
/// <see cref="EventRuntime.GetReaderDashboard"/>'dan (salt okunur; yeni bağlantı / komut / veritabanı sorgusu yok). Renkler READER RENK STANDARDI
/// (<see cref="OpsStatus.LightBrush"/>). Karta çift tıklama mevcut tekil Reader Dashboard'u açar; "Zamanı Eşitle" yalnızca gerektiğinde ve yarış
/// güvenliği izin verdiğinde görünür ve mevcut eşitleme penceresini (<see cref="MainWindow.ShowSyncClock"/>) açar.
/// </summary>
public sealed class ReaderWallWindow : OpsWindow
{
    /// <summary>Kart tasarım boyutu; kart, yerleşimin verdiği boyuta <see cref="Viewbox"/> ile ölçeklenir (yazılar uzaktan okunur kalır).</summary>
    internal const double DesignWidth = 372, DesignHeight = 276;

    private readonly ReaderRateTracker _rates = new();
    private readonly WrapPanel _cards = new();
    private readonly ScrollViewer _scroll;
    private readonly Dictionary<string, TextBlock> _sum = [];
    private readonly List<CardView> _views = [];
    private readonly Button _fullButton;
    private string _signature = "";
    private bool _fullScreen;
    private (WindowStyle Style, ResizeMode Resize, WindowState State) _restore;

    public ReaderWallWindow(MainWindow main)
        : base(main, L("Tüm Reader Dashboard", "All Reader Dashboard"), 1500, 900, TimeSpan.FromSeconds(1))
    {
        var toolbar = new DockPanel { LastChildFill = false };
        _fullButton = ToolbarButton("", L("Tam Ekran (F11)", "Full Screen (F11)"), ToggleFullScreen);
        DockPanel.SetDock(_fullButton, Dock.Left);
        toolbar.Children.Add(_fullButton);
        var legend = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (text, color) in new[]
                 {
                     (L("YEŞİL: bağlı · saat eşit", "GREEN: connected · clock OK"), ReaderLightColor.Green),
                     (L("KIRMIZI: bağlı · saat eşit değil / doğrulanmadı", "RED: connected · clock not verified"), ReaderLightColor.Red),
                     (L("SİYAH: bağlı değil / doğrulanamıyor", "BLACK: not connected / not verifiable"), ReaderLightColor.Black),
                 })
        {
            legend.Children.Add(Dot(color, 10, new Thickness(14, 0, 6, 0)));
            legend.Children.Add(new TextBlock { Text = text, Foreground = Theme.Brush("MutedBrush"), VerticalAlignment = VerticalAlignment.Center });
        }
        DockPanel.SetDock(legend, Dock.Right);
        toolbar.Children.Add(legend);

        var summary = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, 0, 10) };
        foreach (var (key, label) in new[]
                 {
                     ("total", L("TOPLAM READER", "TOTAL READERS")), ("connected", L("BAĞLI", "CONNECTED")), ("ready", L("YARIŞA HAZIR", "RACE READY")),
                     ("sync", L("EŞİTLEME GEREKEN", "NEEDS SYNC")), ("offline", L("BAĞLI OLMAYAN", "NOT CONNECTED")),
                     ("reads", L("TOPLAM CHIP OKUMA", "TOTAL CHIP READS")), ("pending", L("AKTARILMAYI BEKLEYEN", "PENDING TRANSFER")),
                 })
        {
            var value = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 34, FontWeight = FontWeights.Bold, Tag = "wall:sum:" + key, Text = "—" };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush("MutedBrush") });
            stack.Children.Add(value);
            summary.Children.Add(new Border
            {
                Background = Theme.Brush("PanelBrush"), BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
                Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 8, 0), Child = stack,
            });
            _sum[key] = value;
        }
        _sum["ready"].Foreground = OpsStatus.LightBrush(ReaderLightColor.Green);
        _sum["sync"].Foreground = OpsStatus.LightBrush(ReaderLightColor.Red);
        _sum["pending"].ToolTip = L("Merkezi sunucuya chip aktarımı henüz geliştirilmedi; değer uydurulmaz.", "Chip transfer to the central server is not developed yet; no value is invented.");

        _scroll = new ScrollViewer { Content = _cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _scroll.SizeChanged += (_, _) => Arrange();
        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(_scroll, 1);
        body.Children.Add(summary);
        body.Children.Add(_scroll);
        SetLayout("", toolbar, body);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F11 || (e.Key == Key.Escape && _fullScreen))
            {
                ToggleFullScreen();
                e.Handled = true;
            }
        };
    }

    // ---------------------------------------------------------------- bağlama / güncelleme

    protected override void OnBind(EventRuntime rt)
    {
        _signature = "";
        _rates.Reset();
    }

    protected override void OnUnbind(EventRuntime rt)
    {
        _cards.Children.Clear();
        _views.Clear();
        _signature = "";
        _rates.Reset();
    }

    protected override void OnTick()
    {
        if (Rt is not { } rt)
        {
            _cards.Children.Clear();
            _views.Clear();
            _signature = "";
            foreach (var v in _sum.Values) v.Text = "—";
            StatusText.Text = L("Yarış açık değil.", "No event is open.");
            return;
        }
        var snap = rt.GetReaderDashboard(_rates);
        Last = snap;
        string sig = string.Join(",", snap.Cards.Select(c => c.ReaderId));
        if (sig != _signature)
        {
            _signature = sig;
            _cards.Children.Clear();
            _views.Clear();
            foreach (var c in snap.Cards)
            {
                var view = new CardView(this, c.ReaderId);
                _views.Add(view);
                _cards.Children.Add(view.Root);
            }
            Arrange();
        }
        for (int i = 0; i < snap.Cards.Count; i++) _views[i].Update(snap.Cards[i]);
        var s = snap.Summary;
        _sum["total"].Text = N(s.Total);
        _sum["connected"].Text = N(s.Connected);
        _sum["ready"].Text = N(s.Ready);
        _sum["sync"].Text = N(s.NeedsSync);
        _sum["offline"].Text = N(s.NotConnected);
        _sum["reads"].Text = N(s.TotalReads);
        _sum["pending"].Text = s.PendingTransfer is long p ? N(p) : "—";
        StatusText.Foreground = Theme.Brush("MutedBrush");
        StatusText.Text = (snap.Cards.Count == 0 ? L("Bu yarışta reader tanımlı değil. ", "No readers are defined in this event. ") : "")
            + (s.FileSources > 0 ? L($"{s.FileSources} dosya kaynağı (geçmiş içe aktarma) canlı reader olarak gösterilmez. ", $"{s.FileSources} file sources (past imports) are not shown as live readers. ") : "")
            + L("Canlı, saniyede bir güncellenir; program reader'a komut göndermez. Ayrıntı için karta çift tıklayın. Chip aktarımı henüz yok: aktarım değerleri \"—\".",
                "Live, updated every second; the program sends no commands to readers. Double-click a card for details. Chip transfer not available yet: transfer values \"—\".");
    }

    private static string N(long v) => v.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>Kartları pencere boyutuna göre yerleştirir (<see cref="ReaderCardLayout"/>; reader sayısı sabit değil).</summary>
    private void Arrange()
    {
        double w = _scroll.ActualWidth - 4, h = _scroll.ActualHeight - 4;
        if (w <= 0 || h <= 0 || _views.Count == 0) return;
        var layout = ReaderCardLayout.Decide(_views.Count, w, h);
        if (layout.Scroll) layout = ReaderCardLayout.Decide(_views.Count, w - SystemParameters.VerticalScrollBarWidth, h);   // dikey kaydırma çubuğu yer kaplar
        Layout = layout;
        foreach (var v in _views)
        {
            v.Root.Width = layout.CardWidth;
            v.Root.Height = layout.CardHeight;
            v.Root.Margin = new Thickness(0, 0, ReaderCardLayout.Gap, ReaderCardLayout.Gap);
        }
        _cards.Width = layout.Columns * (layout.CardWidth + ReaderCardLayout.Gap);
        _cards.HorizontalAlignment = HorizontalAlignment.Left;
    }

    internal void ToggleFullScreen()
    {
        if (!_fullScreen)
        {
            _restore = (WindowStyle, ResizeMode, WindowState);
            WindowState = WindowState.Normal;   // çerçevesiz büyütme bulunduğu monitörü kaplasın
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            _fullScreen = true;
        }
        else
        {
            WindowStyle = _restore.Style;
            ResizeMode = _restore.Resize;
            WindowState = _restore.State;
            _fullScreen = false;
        }
    }

    private void OpenDetail(int readerId) => OpsWindows.ShowReaderDashboard(Main, readerId);

    private void Sync(int readerId)
    {
        Main.ShowSyncClock(readerId);
        OnTick();
    }

    internal static Ellipse Dot(ReaderLightColor color, double size, Thickness margin) => new()
    {
        Width = size, Height = size, Margin = margin, VerticalAlignment = VerticalAlignment.Center, Fill = OpsStatus.LightBrush(color),
        Stroke = color == ReaderLightColor.Black ? Theme.Brush("ReaderOutlineBrush") : OpsStatus.LightBrush(color), StrokeThickness = 1.5,
    };

    /// <summary>Durum yazısı (yalnızca ortak ışıktan; "Online" yalnızca yeşilde).</summary>
    internal static string StatusOf(ReaderCard c, bool sim) => c.Light.Color switch
    {
        ReaderLightColor.Green => L("Online · saat eşit", "Online · clock OK"),
        ReaderLightColor.Red => sim ? L("Bağlı (sanal)", "Connected (virtual)") : L("Bağlı · saat eşit değil / doğrulanmadı", "Connected · clock not verified"),
        _ => c.Light.Text,
    };

    internal static string OriginText(ReaderCardOrigin o) => o switch
    {
        ReaderCardOrigin.MainMachine => L("Ana makine · doğrudan", "Main PC · direct"),
        ReaderCardOrigin.FieldAgent => L("Saha · YBT Agent", "Field · YBT Agent"),
        ReaderCardOrigin.FieldComputer => L("Saha bilgisayarı", "Field computer"),
        _ => L("Sanal (simülasyon)", "Virtual (simulation)"),
    };

    // ---------------------------------------------------------------- tanılama

    internal ReaderDashboardSnapshot? Last { get; private set; }
    internal ReaderCardLayout.Result? Layout { get; private set; }
    internal bool IsFullScreen => _fullScreen;
    internal IReadOnlyList<CardView> Views => _views;
    internal string SummaryText(string key) => _sum[key].Text;
    internal void TickForDiagnostics() => OnTick();
    internal void OpenDetailForDiagnostics(int readerId) => OpenDetail(readerId);

    /// <summary>Bir reader kartı. Görsel ağaç bir kez kurulur, her saniye yerinde güncellenir.</summary>
    internal sealed class CardView
    {
        private readonly ReaderWallWindow _owner;
        private readonly TextBlock _name = T(26, bold: true), _origin = T(12), _point = T(21, bold: true), _races = T(13), _status = T(17, bold: true), _pc = T(14);
        private readonly TextBlock _readerClock = T(27, mono: true, bold: true), _ntp = T(27, mono: true, bold: true), _clockNote = T(12);
        private readonly TextBlock _total = T(27, mono: true, bold: true), _minute = T(27, mono: true, bold: true), _minuteLabel = Label("");
        private readonly TextBlock _lastChip = T(15, mono: true), _lastTime = T(15, mono: true), _transfer = T(12);
        private readonly Ellipse _dot = new() { Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, StrokeThickness = 1.5 };
        private readonly Button _sync;

        public CardView(ReaderWallWindow owner, int readerId)
        {
            _owner = owner;
            ReaderId = readerId;
            _point.Foreground = Theme.Brush("AccentBrush");
            foreach (var t in new[] { _origin, _races, _pc, _clockNote, _transfer }) t.Foreground = Theme.Brush("MutedBrush");
            _sync = new Button
            {
                Content = L("Zamanı Eşitle", "Synchronise Time"), Style = (Style)Application.Current.Resources["PrimaryButton"], Padding = new Thickness(10, 3, 10, 3),
                FontSize = 13, Tag = "wall:sync:" + readerId, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Right,
            };
            _sync.Click += (_, e) =>
            {
                e.Handled = true;
                _owner.Run(() => _owner.Sync(ReaderId));
            };

            var g = new Grid { Width = DesignWidth, Height = DesignHeight };
            for (int i = 0; i < 7; i++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            var head = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(_dot, Dock.Left);
            DockPanel.SetDock(_origin, Dock.Right);
            _origin.VerticalAlignment = VerticalAlignment.Center;
            _origin.Margin = new Thickness(6, 0, 0, 0);
            head.Children.Add(_dot);
            head.Children.Add(_origin);
            head.Children.Add(_name);
            Place(g, head, 0);
            var where = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            where.Children.Add(_point);
            _races.Margin = new Thickness(8, 0, 0, 2);
            _races.VerticalAlignment = VerticalAlignment.Bottom;
            where.Children.Add(_races);
            Place(g, where, 1);
            _status.Margin = new Thickness(0, 4, 0, 0);
            Place(g, _status, 2);
            Place(g, _pc, 3);
            Place(g, Pair(L("READER SAATİ", "READER CLOCK"), _readerClock, L("NTP SAATİ", "NTP TIME"), _ntp, new Thickness(0, 6, 0, 0)), 4);
            _clockNote.Margin = new Thickness(0, 1, 0, 0);
            Place(g, _clockNote, 5);
            var counts = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            for (int i = 0; i < 3; i++) counts.ColumnDefinitions.Add(new ColumnDefinition());
            counts.Children.Add(Stack(Label(L("TOPLAM OKUMA", "TOTAL READS")), _total, 0));
            counts.Children.Add(Stack(_minuteLabel, _minute, 1));
            var last = new StackPanel();
            last.Children.Add(Label(L("SON CHIP", "LAST CHIP")));
            last.Children.Add(_lastChip);
            last.Children.Add(_lastTime);
            Grid.SetColumn(last, 2);
            counts.Children.Add(last);
            Place(g, counts, 6);
            var foot = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Bottom };
            DockPanel.SetDock(_sync, Dock.Right);
            foot.Children.Add(_sync);
            _transfer.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(_transfer);
            Place(g, foot, 7);

            Root = new Border
            {
                Background = Theme.Brush("PanelBrush"), BorderThickness = new Thickness(6, 2, 2, 2), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8, 12, 8),
                Cursor = Cursors.Hand, Tag = "wall:card:" + readerId,
                Child = new Viewbox { Stretch = Stretch.Uniform, Child = g },
            };
            Root.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2)
                {
                    e.Handled = true;
                    _owner.OpenDetail(ReaderId);
                }
            };
        }

        public int ReaderId { get; }
        public Border Root { get; }
        public ReaderCard? Card { get; private set; }
        public Button SyncButton => _sync;
        public TextBlock StatusBlock => _status;

        public void Update(ReaderCard c)
        {
            Card = c;
            bool sim = c.Origin == ReaderCardOrigin.Simulation;
            var light = OpsStatus.LightBrush(c.Light.Color);
            Root.BorderBrush = c.Light.Color == ReaderLightColor.Black ? Theme.Brush("ReaderOutlineBrush") : light;
            _dot.Fill = light;
            _dot.Stroke = c.Light.Color == ReaderLightColor.Black ? Theme.Brush("ReaderOutlineBrush") : light;
            _name.Text = c.Name;
            _origin.Text = OriginText(c.Origin);
            _point.Text = c.PointName;
            _races.Text = c.Races;
            _status.Text = StatusOf(c, sim);
            _status.Foreground = OpsStatus.TextBrush(light);
            _status.ToolTip = c.Light.Detail;
            _pc.Text = (c.ComputerName.Length > 0 ? c.ComputerName : "—") + "  ·  IP " + (c.Ip ?? "—");
            _readerClock.Text = c.ReaderClockNow is DateTime rc ? rc.ToString("HH:mm:ss", CultureInfo.InvariantCulture) : "--:--:--";
            _readerClock.Foreground = OpsStatus.TextBrush(light);
            _ntp.Text = c.NtpNow is DateTime n ? n.ToString("HH:mm:ss", CultureInfo.InvariantCulture) : "--:--:--";
            _clockNote.Text = c.Light.Detail;
            _clockNote.ToolTip = c.ClockText + "\n" + c.Light.Detail;
            _total.Text = c.TotalReads is long t ? N(t) : "—";
            _total.ToolTip = c.TotalReads is null ? L("Saha bilgisayarındaki (Agent) reader'ın chip verisi bu bilgisayara aktarılmıyor; sayı bilinmiyor.",
                                                      "The chip data of the field (Agent) reader is not transferred to this computer; the count is unknown.") : null;
            _minute.Text = c.ReadsLastMinute is long m ? N(m) : "—";
            _minuteLabel.Text = c.MinuteCoverage >= ReaderRateTracker.Window || c.ReadsLastMinute is null
                ? L("SON 1 DAKİKA", "LAST 1 MIN")
                : L($"SON {Math.Max(1, (int)c.MinuteCoverage.TotalSeconds)} SN", $"LAST {Math.Max(1, (int)c.MinuteCoverage.TotalSeconds)} S");
            _lastChip.Text = c.LastChip ?? "—";
            _lastTime.Text = c.LastChipReaderTime is DateTime lr ? lr.ToString("HH:mm:ss.ff", CultureInfo.InvariantCulture)
                : c.LastChipPcUtc is DateTime lp ? _owner.Vm.ToDisplayZone(lp).ToString("HH:mm:ss", CultureInfo.InvariantCulture) : "—";
            _transfer.Text = L("Sunucuya aktarılan: ", "Sent to server: ") + (c.Transferred is long tr ? N(tr) : "—")
                + L("  ·  Bekleyen: ", "  ·  Pending: ") + (c.PendingTransfer is long pd ? N(pd) : "—");
            _transfer.ToolTip = L("Merkezi sunucuya chip aktarımı henüz geliştirilmedi; değer uydurulmaz.", "Chip transfer to the central server is not developed yet; no value is invented.");
            _sync.Visibility = c.CanSync ? Visibility.Visible : Visibility.Collapsed;
            Root.ToolTip = c.SyncBlocker is { } why && c.Light.Color == ReaderLightColor.Red ? L("Zamanı Eşitle kullanılamıyor: ", "Synchronise is unavailable: ") + why : null;
        }

        private static TextBlock T(double size, bool bold = false, bool mono = false) => new()
        {
            FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
            FontFamily = mono ? new FontFamily("Consolas") : new FontFamily("Segoe UI"), Foreground = Theme.Brush("TextBrush"),
        };

        private static TextBlock Label(string text) => new() { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush("MutedBrush") };

        private static void Place(Grid g, UIElement e, int row)
        {
            Grid.SetRow(e, row);
            g.Children.Add(e);
        }

        private static StackPanel Stack(TextBlock label, TextBlock value, int column)
        {
            var s = new StackPanel();
            s.Children.Add(label);
            s.Children.Add(value);
            Grid.SetColumn(s, column);
            return s;
        }

        private static Grid Pair(string l1, TextBlock v1, string l2, TextBlock v2, Thickness margin)
        {
            var g = new Grid { Margin = margin };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(Stack(Label(l1), v1, 0));
            g.Children.Add(Stack(Label(l2), v2, 1));
            return g;
        }
    }
}
