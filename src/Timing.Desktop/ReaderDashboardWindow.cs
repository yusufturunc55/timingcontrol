using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;

namespace Timing.Desktop;

/// <summary>
/// Tek bir reader'ın bağımsız dashboard penceresi: kimlik ve bağlantı bilgileri, son chip okumaları (ham kayıtlardan),
/// toplam okuma, hata/bağlantı olay kaydı. Reader saati ve anten/mat durumu, cihazda doğrulanmış bir komut olmadığı için
/// "doğrulanmadı" olarak gösterilir; uydurulmaz.
/// </summary>
public sealed class ReaderDashboardWindow : OpsWindow
{
    private readonly int _readerId;
    private readonly Dictionary<string, TextBlock> _values = [];
    private readonly DataGrid _reads = NewGrid();
    private readonly DataGrid _events = NewGrid();
    private readonly Button _toggle;
    private readonly WrapPanel _actions = new() { Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _actionResult = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private long _shownReads = -1;
    private int _shownEvents = -1;
    private ReaderEvent? _lastEvent;
    private bool _simActions;

    public ReaderDashboardWindow(MainWindow main, int readerId)
        : base(main, L("Reader Dashboard", "Reader Dashboard") + $" #{readerId}", 1180, 760, TimeSpan.FromSeconds(1))
    {
        _readerId = readerId;
        var info = new Grid();
        info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(165) });
        info.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var (key, label) in new[]
                 {
                     ("id", "Reader ID"), ("name", L("Reader adı", "Reader name")), ("kind", L("Tür", "Type")),
                     ("ip", "Reader IP"), ("port", L("TCP port", "TCP port")), ("pc", L("Bağlı bilgisayar", "Connected computer")),
                     ("pcip", L("Bilgisayar IP", "Computer IP")), ("point", L("Kilometre / kontrol n.", "Km / checkpoint")),
                     ("race", L("Atanan yarış", "Assigned race")), ("rstate", L("Reader durumu", "Reader status")),
                     ("pcstate", L("Bilgisayar durumu", "Computer status")), ("connected", L("Son bağlantı", "Last connected")),
                     ("lastpc", L("Son chip (PC alış)", "Last chip (PC received)")), ("lastreader", L("Son chip (reader saati)", "Last chip (reader clock)")),
                     ("lastchip", L("Son chip ID", "Last chip ID")), ("total", L("Toplam chip okuma", "Total chip reads")),
                     ("lines", L("Toplam alınan satır", "Total lines received")), ("errors", L("Bağlantı hatası", "Connection errors")),
                     ("clock", L("Reader saati", "Reader clock")), ("mats", L("Anten / mat durumu", "Antenna / mat status")),
                 })
        {
            int r = info.RowDefinitions.Count;
            info.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var k = new TextBlock { Text = label, Style = (Style)FindResource("Small"), Margin = new Thickness(0, 4, 10, 4) };
            var v = new TextBlock { FontFamily = new FontFamily("Consolas"), Margin = new Thickness(0, 4, 0, 4), TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(k, r);
            Grid.SetRow(v, r);
            Grid.SetColumn(v, 1);
            info.Children.Add(k);
            info.Children.Add(v);
            _values[key] = v;
        }

        _toggle = new Button { Margin = new Thickness(0, 0, 6, 6), MinWidth = 110 };
        _toggle.Click += (_, _) =>
        {
            if (Reader is { } r) _ = Main.ToggleReaderAsync(r, this);
        };
        _actions.Children.Add(_toggle);
        _actions.Children.Add(ActionButton(L("Ayarlar…", "Settings…"), () =>
        {
            if (Reader is not { } r) return;
            if (r.State != ConnectionState.Disconnected) throw new InvalidOperationException(Loc.T("Reader.BusyEdit"));
            Main.EditReader(r, this);
        }));

        var left = new StackPanel();
        left.Children.Add(Section(L("Reader bilgileri", "Reader details")));
        left.Children.Add(info);
        left.Children.Add(_actions);
        left.Children.Add(_actionResult);
        var leftCard = Card(new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        _reads.Columns.Add(TextColumn(L("SIRA", "SEQ"), "Seq", 64, mono: true));
        _reads.Columns.Add(TextColumn("CHIP ID", "Chip", 120, mono: true));
        _reads.Columns.Add(TextColumn("BIB", "Bib", 60, mono: true));
        _reads.Columns.Add(TextColumn(L("AD SOYAD", "NAME"), "Name", 130));
        _reads.Columns.Add(TextColumn(L("READER SAATİ", "READER CLOCK"), "ReaderTime", 120, mono: true));
        _reads.Columns.Add(TextColumn(L("PC ALIŞ", "PC RECEIVED"), "PcTime", 110, mono: true));
        _reads.Columns.Add(TextColumn("LRC", "Lrc", double.NaN));
        _events.Columns.Add(TextColumn(L("ZAMAN", "TIME"), "Time", 110, mono: true));
        _events.Columns.Add(TextColumn(L("TÜR", "TYPE"), "Kind", 80));
        _events.Columns.Add(TextColumn(L("OLAY", "EVENT"), "Message", double.NaN));

        var right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
        var t1 = Section(L("Son chip okumaları (ham kayıtlardan, en yeni üstte)", "Recent chip reads (from raw records, newest first)"));
        var t2 = Section(L("Bağlantı ve hata kaydı (bu oturum)", "Connection and error log (this session)"));
        t2.Margin = new Thickness(0, 12, 0, 6);
        Grid.SetRow(_reads, 1);
        Grid.SetRow(t2, 2);
        Grid.SetRow(_events, 3);
        right.Children.Add(t1);
        right.Children.Add(_reads);
        right.Children.Add(t2);
        right.Children.Add(_events);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(440) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        var rightCard = Card(right);
        rightCard.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(rightCard, 1);
        body.Children.Add(leftCard);
        body.Children.Add(rightCard);
        SetLayout("", null, body);
    }

    private ReaderRuntime? Reader => Rt?.Readers.FirstOrDefault(r => r.Config.Id == _readerId);

    private Button ActionButton(string text, Action click)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 6) };
        b.Click += (_, _) => Run(click);
        return b;
    }

    internal static TextBlock Section(string text) => new()
    {
        Text = text, Style = (Style)Application.Current.Resources["SectionTitle"], Margin = new Thickness(0, 0, 0, 6),
    };

    internal static Border Card(UIElement child) => new()
    {
        Background = Theme.Brush("PanelBrush"), BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(4), Padding = new Thickness(14), Child = child,
    };

    protected override void OnBind(EventRuntime rt)
    {
        _shownReads = -1;
        _shownEvents = -1;
        _simActions = false;
    }

    protected override void OnTick()
    {
        if (Rt is not { } rt || Reader is not { } r)
        {
            StatusText.Text = Rt is null ? L("Yarış açık değil.", "No event is open.") : L("Bu reader artık tanımlı değil.", "This reader is no longer defined.");
            _toggle.IsEnabled = false;
            return;
        }
        bool sim = rt.DataClass == DataClass.Sim;
        var c = r.Config;
        Title = $"{c.Name} — {L("Reader Dashboard", "Reader Dashboard")} — YBT";
        void V(string key, string text, Brush? brush = null)
        {
            _values[key].Text = text;
            _values[key].Foreground = brush ?? Theme.Brush("TextBrush");
        }
        V("id", c.Id.ToString(CultureInfo.InvariantCulture));
        V("name", c.Name);
        V("kind", sim ? L("SANAL reader (simülasyon)", "VIRTUAL reader (simulation)") : L("Fiziksel reader (TCP, yalnızca dinleme)", "Physical reader (TCP, listen only)"),
            Theme.Brush(sim ? "AmberBrush" : "TextBrush"));
        V("ip", sim ? "—" : c.Host.Length > 0 ? c.Host : "—");
        V("port", sim || c.Port <= 0 ? "—" : c.Port.ToString(CultureInfo.InvariantCulture));
        bool main = rt.IsMainMachineReader(c);
        V("pc", OpsStatus.ComputerLabel(rt, c) is { Length: > 0 } pcLabel ? pcLabel : "—");
        V("pcip", !main && c.ComputerIp.Length > 0 ? c.ComputerIp : "—");
        V("point", Vm.PointName(c.PointId));
        V("race", OpsStatus.RaceName(rt, c.RaceId));
        var (rs, rb, rtip) = OpsStatus.Reader(r, rt);
        V("rstate", rs, OpsStatus.TextBrush(rb));
        _values["rstate"].ToolTip = rtip;
        var (ps, pb, ptip) = OpsStatus.Computer(c, sim, main);
        V("pcstate", ps, pb);
        _values["pcstate"].ToolTip = ptip;
        V("connected", r.LastConnectedUtc is DateTime lc ? TimeFormat.ShowDateClock(Vm.ToDisplayZone(lc)) : "—");
        V("lastpc", r.LastTagPcUtc is DateTime lp ? TimeFormat.ShowDateClock(Vm.ToDisplayZone(lp)) : "—");
        V("lastreader", TimeFormat.ShowDateClock(r.LastTagReaderTime) is { Length: > 0 } rtime ? rtime : "—");
        V("lastchip", r.LastTagId ?? "—");
        V("total", r.TagReads.ToString("N0", CultureInfo.CurrentCulture));
        V("lines", r.Lines.ToString("N0", CultureInfo.CurrentCulture));
        V("errors", r.ErrorCount.ToString(CultureInfo.InvariantCulture) + (r.LastError is { } le ? $" — {le}" : ""), Theme.Brush(r.ErrorCount > 0 ? "AmberBrush" : "TextBrush"));
        // Revizyon 54: reader saati canlı okumalardan ölçülür (saat sorgu komutu gönderilmez) ve referans saatle (NTP) karşılaştırılır.
        var clock = rt.GetReaderClock(r);
        V("clock", EventRuntime.ClockText(clock) + " — " + clock.Reason, OpsStatus.TextBrush(rb));
        V("mats", L("Doğrulanmadı — alıcı/mat durumu için doğrulanmış bir protokol kaydı yok.",
                    "Not verified — there is no verified protocol record for receiver/mat status."), Theme.Brush("MutedBrush"));
        _values["clock"].FontFamily = _values["mats"].FontFamily = new FontFamily("Segoe UI");

        _toggle.IsEnabled = true;
        _toggle.Content = Loc.T(r.State == ConnectionState.Disconnected ? "Right.Connect" : "Right.Disconnect");
        if (!_simActions)
        {
            _simActions = true;
            if (sim)
            {
                _actions.Children.Add(ActionButton(L("Bağlantı kesintisi simüle et", "Simulate disconnection"), () => rt.SimulateDisconnect(_readerId)));
                _actions.Children.Add(ActionButton(L("5 bilinmeyen chip üret", "Generate 5 unknown chips"), () => rt.InjectUnknownChips(_readerId, 5)));
            }
            else
            {
                Button? test = null;
                test = ActionButton(L("Bağlantı testi", "Connection test"), async () =>
                {
                    if (Reader is not { } rr) return;
                    test!.IsEnabled = false;
                    _actionResult.Foreground = Theme.Brush("MutedBrush");
                    _actionResult.Text = L("deneniyor…", "testing…");
                    var (ok, message) = await EventRuntime.TestConnectionAsync(rr.Config.Host, rr.Config.Port, TimeSpan.FromSeconds(rr.Config.ConnectTimeoutSeconds));
                    _actionResult.Foreground = Theme.Brush(ok ? "GreenBrush" : "RedBrush");
                    _actionResult.Text = message;
                    test.IsEnabled = true;
                });
                _actions.Children.Add(test);
            }
        }

        // Son okumalar yalnızca sayaç değişince veritabanından okunur.
        if (r.TagReads != _shownReads)
        {
            _shownReads = r.TagReads;
            var reads = rt.Db.LatestTagReadsForReader(_readerId, 300);
            _reads.ItemsSource = reads.Select(x =>
            {
                var a = x.TagId is null ? null : rt.Engine.FindByChip(x.TagId);
                return new
                {
                    Seq = x.Seq.ToString(CultureInfo.InvariantCulture), Chip = x.TagId ?? "", Bib = a?.Bib ?? "", Name = a?.DisplayName ?? (x.TagId is null ? "" : L("(bilinmeyen chip)", "(unknown chip)")),
                    ReaderTime = TimeFormat.ShowClock(x.ReaderTime), PcTime = TimeFormat.ShowClock(Vm.ToDisplayZone(x.PcReceivedUtc)),
                    Lrc = x.LrcOk ? "OK" : L("HATALI", "BAD"),
                };
            }).ToList();
        }
        var events = r.Events;
        var newest = events.Count > 0 ? events[^1] : null;
        if (events.Count != _shownEvents || !ReferenceEquals(newest, _lastEvent))
        {
            _shownEvents = events.Count;
            _lastEvent = newest;
            _events.ItemsSource = events.Reverse().Select(e => new
            {
                Time = TimeFormat.ShowClock(Vm.ToDisplayZone(e.Utc)), Kind = e.IsError ? L("HATA", "ERROR") : L("bilgi", "info"), e.Message,
            }).ToList();
        }
        StatusText.Foreground = Theme.Brush("MutedBrush");
        StatusText.Text = L("Reader zamanları (reader saati) ile bilgisayarın veriyi aldığı zaman ayrı gösterilir. Program cihaza komut göndermez.",
                            "Reader times (reader clock) are shown separately from when the computer received the data. The program sends no commands to the device.");
    }
}

/// <summary>Genel Dashboard: tüm reader'lar kutucuk olarak; kutucuğa tıklayınca o reader'ın dashboard'u açılır.</summary>
public sealed class AllReadersDashboardWindow : OpsWindow
{
    private readonly WrapPanel _tiles = new();
    private string _signature = "";
    private readonly List<Action> _updaters = [];

    public AllReadersDashboardWindow(MainWindow main)
        : base(main, L("Genel Dashboard — Tüm Reader'lar", "Overall Dashboard — All Readers"), 1400, 820, TimeSpan.FromSeconds(1))
    {
        SetLayout("", null, new ScrollViewer { Content = _tiles, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
    }

    protected override void OnBind(EventRuntime rt) => _signature = "";

    protected override void OnTick()
    {
        if (Rt is not { } rt)
        {
            _tiles.Children.Clear();
            _updaters.Clear();
            StatusText.Text = L("Yarış açık değil.", "No event is open.");
            return;
        }
        var readers = rt.Readers;
        string sig = string.Join(",", readers.Select(r => r.Config.Id));
        if (sig != _signature)
        {
            _signature = sig;
            _tiles.Children.Clear();
            _updaters.Clear();
            foreach (var r in readers) _tiles.Children.Add(BuildTile(rt, r));
        }
        foreach (var u in _updaters) u();
        int online = readers.Count(r => r.State == ConnectionState.Connected);
        StatusText.Foreground = Theme.Brush("MutedBrush");
        StatusText.Text = L($"{readers.Count} reader · {online} online · toplam {readers.Sum(r => r.TagReads):N0} chip okuma. Ayrıntı için kutucuğa tıklayın.",
                            $"{readers.Count} readers · {online} online · {readers.Sum(r => r.TagReads):N0} chip reads in total. Click a tile for details.");
    }

    private Border BuildTile(EventRuntime rt, ReaderRuntime r)
    {
        bool sim = rt.DataClass == DataClass.Sim;
        var name = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var point = new TextBlock { Foreground = Theme.Brush("AccentBrush"), Margin = new Thickness(0, 2, 0, 8) };
        var readerDot = new Ellipse { Width = 9, Height = 9, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        var readerText = new TextBlock();
        var pcDot = new Ellipse { Width = 9, Height = 9, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        var pcText = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        var last = new TextBlock { FontFamily = new FontFamily("Consolas"), Foreground = Theme.Brush("MutedBrush"), Margin = new Thickness(0, 8, 0, 0) };
        var total = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 20, Margin = new Thickness(0, 2, 0, 0) };

        StackPanel Line(string label, Ellipse dot, TextBlock text)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            p.Children.Add(new TextBlock { Text = label, Width = 74, Style = (Style)FindResource("Small") });
            p.Children.Add(dot);
            p.Children.Add(text);
            return p;
        }
        var stack = new StackPanel();
        stack.Children.Add(name);
        stack.Children.Add(point);
        stack.Children.Add(Line("Reader", readerDot, readerText));
        stack.Children.Add(Line(L("Bilgisayar", "Computer"), pcDot, pcText));
        stack.Children.Add(last);
        stack.Children.Add(total);
        var tile = new Border
        {
            Width = 255, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(14, 12, 14, 12), Background = Theme.Brush("PanelBrush"),
            BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(1, 1, 1, 1), CornerRadius = new CornerRadius(4), Child = stack, Cursor = Cursors.Hand,
        };
        int id = r.Config.Id;
        tile.MouseLeftButtonUp += (_, _) => OpsWindows.ShowReaderDashboard(Main, id);
        _updaters.Add(() =>
        {
            var c = r.Config;
            name.Text = c.Name;
            point.Text = Vm.PointName(c.PointId) + " · " + OpsStatus.RaceName(rt, c.RaceId);
            var (rs, rb, rtip) = OpsStatus.Reader(r, rt);
            readerText.Text = rs;
            readerDot.Fill = rb;
            readerDot.Stroke = ReferenceEquals(rb, OpsStatus.LightBrush(ReaderLightColor.Black)) ? Theme.Brush("ReaderOutlineBrush") : rb;
            readerText.Foreground = OpsStatus.TextBrush(rb);
            readerText.ToolTip = rtip;
            bool mainPc = rt.IsMainMachineReader(c);
            var (ps, pb, ptip) = OpsStatus.Computer(c, sim, mainPc);
            pcText.Text = (!mainPc && c.ComputerName.Length > 0 ? c.ComputerName + " · " : "") + ps;
            pcText.Foreground = pcDot.Fill = pb;
            pcText.ToolTip = ptip;
            last.Text = L("Son chip: ", "Last chip: ") + (r.LastTagPcUtc is DateTime t ? TimeFormat.ShowClock(Vm.ToDisplayZone(t)) : "—");
            total.Text = r.TagReads.ToString("N0", CultureInfo.CurrentCulture) + L(" okuma", " reads");
            tile.BorderBrush = rb;
            tile.BorderThickness = new Thickness(3, 1, 1, 1);
        });
        return tile;
    }
}
