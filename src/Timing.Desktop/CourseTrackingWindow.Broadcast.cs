using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Timing.App.Manual;
using Timing.App.Tracking;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 89: Parkur Takibi TAM EKRAN yayın görünümü. Menü, araç çubuğu, ayar düğmeleri, sağ sporcu paneli, teknik açıklamalar, durum
/// satırı ve pencere kenarlığı gizlenir; üstte WR · büyük kronometre · CR (mesafe ve klasman), ortada mümkün olan en geniş parkur (START,
/// FINISH, kontrol noktaları, ilk üç, WR ve CR koşucuları), altta yan yana üç sporcu kartı. Yerleşim <see cref="BroadcastLayout"/> ile her
/// çözünürlükte ekrana sığar (kaydırma çubuğu yok). F11 geçiş, ESC çıkış; fare hareketsiz kalınca imleç (oynatmada denetimler de) gizlenir.
/// Tam ekrana geçiş / çıkış yalnızca görünümü değiştirir: canlı takip ve oynatma durmaz, tahmin motoru ve yarış verisi etkilenmez.
/// </summary>
public sealed partial class CourseTrackingWindow
{
    private Border _canvasHost = null!;
    private readonly DockPanel _body = new();
    private readonly Grid _bRoot = new() { Tag = "track:broadcast" };
    private readonly RowDefinition _bTopRow = new(), _bCourseRow = new(), _bCardsRow = new();
    private readonly Border _bCourseHost = new();
    private readonly TextBlock _bClock = new()
    {
        FontSize = 78, FontWeight = FontWeights.Bold, FontFamily = new FontFamily("Consolas"), Margin = new Thickness(0, -6, 0, -4), HorizontalAlignment = HorizontalAlignment.Center, Tag = "track:b:clock",
    };
    private readonly TextBlock _bRace = new() { FontSize = 22, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Tag = "track:b:race" };
    private readonly TextBlock _bLive = new()
    {
        Text = "CANLI KONUM TAHMİNİ", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0), Tag = "track:b:estimate",
        ToolTip = "Konumlar gerçek geçişlerden hesaplanan tahmindir — GPS verisi değildir.",
    };
    private readonly Border _bSim = new()
    {
        Background = Frozen(0x5B, 0x21, 0xB6), CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(12, 2, 0, 0),
        Visibility = Visibility.Collapsed, Tag = "track:b:simulation",
        Child = new TextBlock { Text = "SİMÜLASYON", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Brushes.White },
    };
    private readonly StackPanel _bWr = new() { Tag = "track:b:wr" }, _bCr = new() { Tag = "track:b:cr" };
    private readonly UniformGrid _bCards = new() { Columns = 3, Rows = 1, Tag = "track:b:cards" };
    private readonly Border _bControls = new()
    {
        VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 24, 18), Visibility = Visibility.Collapsed, Tag = "track:b:controls",
    };
    private readonly DispatcherTimer _idleTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private bool _broadcast, _savedAutoFocus = true, _controlsShown;
    private object? _normalContent;
    private int _replayBarIndex;
    private (WindowStyle Style, ResizeMode Resize, WindowState State) _restoreWindow;
    private DateTime _lastMouseMoveUtc = DateTime.UtcNow;
    private Point? _lastMousePos;

    /// <summary>Tanılama: tam ekran yayın görünümü açık mı, kökü, imleç ve oynatma denetimi durumu.</summary>
    public bool IsBroadcast => _broadcast;
    public Grid BroadcastRoot => _bRoot;
    public bool CursorHidden => _broadcast && Cursor == Cursors.None;
    public bool BroadcastControlsVisible => _bControls.Visibility == Visibility.Visible;
    /// <summary>Tanılama: fareyi bu kadar saniye önce hareket etmiş say (gerçek fare yok).</summary>
    internal void SimulateMouseIdleForDiagnostics(double seconds)
    {
        _lastMouseMoveUtc = DateTime.UtcNow - TimeSpan.FromSeconds(seconds);
        CheckIdle();
    }

    /// <summary>Tanılama: bir sonraki fare olayı gerçek hareket sayılsın (aynı konumdaki olay yok sayıldığı için).</summary>
    internal void ResetMouseForDiagnostics() => _lastMousePos = null;

    /// <summary>
    /// Tanılama: yayın kökünü verilen ekran boyutunda (DIP) eşzamanlı ölçüp yerleştirir — 1366×768 … 3840×2160 denetimi için. Satır
    /// yükseklikleri ve parkur büyütmesi gerçek kullanımdaki <see cref="LayoutBroadcast"/> ile aynı yoldan hesaplanır; sonraki düzen turu
    /// pencerenin gerçek boyutuna geri döndürür.
    /// </summary>
    internal void ArrangeBroadcastForDiagnostics(double width, double height)
    {
        var size = new Size(width, height);
        LayoutBroadcast(width, height);
        for (int i = 0; i < 2; i++)
        {
            _bRoot.Measure(size);
            _bRoot.Arrange(new Rect(size));
        }
    }

    /// <summary>Tanılama: <see cref="ArrangeBroadcastForDiagnostics"/> sonrası yayın kökünü pencerenin gerçek boyutuna döndürür.</summary>
    internal void RestoreBroadcastLayoutForDiagnostics()
    {
        _bRoot.InvalidateMeasure();
        _bRoot.InvalidateArrange();
        UpdateLayout();
        LayoutBroadcast();
        UpdateLayout();
    }

    private void InitBroadcast()
    {
        // üst şerit — 1920 × 150 tasarım ölçüsü, Viewbox ile ölçeklenir
        var top = new Grid { Width = BroadcastLayout.DesignWidth, Height = BroadcastLayout.TopDesignHeight };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.Children.Add(RecordPanel(_bWr, WrBlue));
        var center = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _bClock.Foreground = _bRace.Foreground = Theme.DarkBrush("TextBrush");
        _bLive.Foreground = Theme.DarkBrush("MutedBrush");
        center.Children.Add(_bClock);
        center.Children.Add(_bRace);
        var badges = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        badges.Children.Add(_bLive);
        badges.Children.Add(_bSim);
        center.Children.Add(badges);
        Grid.SetColumn(center, 1);
        top.Children.Add(center);
        var cr = RecordPanel(_bCr, CrPurple);
        Grid.SetColumn(cr, 2);
        top.Children.Add(cr);

        // alt şerit — üç kart yan yana, 1920 × 250
        var cards = new Grid { Width = BroadcastLayout.DesignWidth, Height = BroadcastLayout.CardsDesignHeight };
        _bCards.Margin = new Thickness(16, 6, 16, 14);
        cards.Children.Add(_bCards);

        _bRoot.Background = Theme.DarkBrush("BgBrush");
        _bRoot.RowDefinitions.Add(_bTopRow);
        _bRoot.RowDefinitions.Add(_bCourseRow);
        _bRoot.RowDefinitions.Add(_bCardsRow);
        var topBox = new Viewbox { Stretch = Stretch.Uniform, Child = top };
        _bRoot.Children.Add(topBox);
        _bCourseHost.Margin = new Thickness(8, 0, 8, 0);
        Grid.SetRow(_bCourseHost, 1);
        _bRoot.Children.Add(_bCourseHost);
        var cardsBox = new Viewbox { Stretch = Stretch.Uniform, Child = cards };
        Grid.SetRow(cardsBox, 2);
        _bRoot.Children.Add(cardsBox);
        // oynatma denetimleri: parkurun altında, kartların üstünde geçici katman
        Grid.SetRow(_bControls, 1);
        Grid.SetRowSpan(_bControls, 2);
        _bRoot.Children.Add(_bControls);
        _bRoot.SizeChanged += (_, _) => LayoutBroadcast();

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.F11)
            {
                ToggleFullScreen();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && _broadcast)
            {
                ToggleFullScreen();
                e.Handled = true;
            }
        };
        PreviewMouseMove += (_, e) => OnBroadcastMouseMove(e.GetPosition(this));
        _idleTimer.Tick += (_, _) => CheckIdle();
        Deactivated += (_, _) => ShowCursor();
        Closed += (_, _) => _idleTimer.Stop();
    }

    private static Border RecordPanel(StackPanel content, Brush color) => new()
    {
        BorderBrush = color, BorderThickness = new Thickness(0, 0, 0, 4), Background = Theme.DarkBrush("PanelBrush"), CornerRadius = new CornerRadius(8),
        Padding = new Thickness(22, 12, 22, 12), Margin = new Thickness(16, 14, 16, 10), HorizontalAlignment = HorizontalAlignment.Stretch, Child = content,
    };

    /// <summary>F11 / ESC / araç çubuğu: tam ekran yayın görünümü. Bulunduğu monitörü kaplar (ikinci monitör dahil); takip / oynatma durmaz.</summary>
    internal void ToggleFullScreen()
    {
        if (!_broadcast) EnterBroadcast();
        else ExitBroadcast();
    }

    private void EnterBroadcast()
    {
        _broadcast = true;
        _restoreWindow = (WindowStyle, ResizeMode, WindowState);
        // içerik: tuval ve oynatma çubuğu yayın köküne taşınır (aynı nesneler — hesap / oynatma kesilmez)
        _normalContent = Content;
        _canvasHost.Child = null;
        _bCourseHost.Child = _canvas;
        _replayBarIndex = _body.Children.IndexOf(_replayBar);
        if (_replayBarIndex >= 0) _body.Children.Remove(_replayBar);
        _bControls.Child = _replayBar;
        _replayBar.Margin = new Thickness(0);
        Content = _bRoot;
        _savedAutoFocus = _canvas.AutoFocus;
        _canvas.AutoFocus = false;   // bütün parkur: START ve FINISH görünür
        _canvas.Broadcast = true;
        _canvas.ResetView();
        WindowState = WindowState.Normal;   // çerçevesiz büyütme bulunduğu monitörü kaplasın
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowState = WindowState.Maximized;
        _lastMouseMoveUtc = DateTime.UtcNow;
        _controlsShown = false;
        UpdateBroadcastControls();
        _idleTimer.Start();
        LayoutBroadcast();
        if (_last is { } s) RenderBroadcast(s, s.Race);
        Focus();
    }

    private void ExitBroadcast()
    {
        _broadcast = false;
        _idleTimer.Stop();
        ShowCursor();
        _bCourseHost.Child = null;
        _canvasHost.Child = _canvas;
        _bControls.Child = null;
        _replayBar.Margin = new Thickness(0, 0, 0, 8);
        if (!_body.Children.Contains(_replayBar)) _body.Children.Insert(Math.Clamp(_replayBarIndex, 0, _body.Children.Count), _replayBar);
        _bControls.Visibility = Visibility.Collapsed;
        Content = _normalContent;
        _canvas.Broadcast = false;
        _canvas.Scale = 1;
        _canvas.AutoFocus = _savedAutoFocus;
        if (_canvas.AutoFocus) _canvas.FocusTop();
        else _canvas.ResetView();
        _focusButton.Content = _canvas.AutoFocus ? "Otomatik Odak: Açık" : "Otomatik Odak: Kapalı";
        WindowStyle = _restoreWindow.Style;
        ResizeMode = _restoreWindow.Resize;
        WindowState = _restoreWindow.State;
        UpdateReplayUi();
    }

    /// <summary>Satır yükseklikleri ve parkur büyütmesi ekran boyutundan (<see cref="BroadcastLayout"/>).</summary>
    internal void LayoutBroadcast(double? width = null, double? height = null)
    {
        double w = width ?? (_bRoot.ActualWidth > 0 ? _bRoot.ActualWidth : ActualWidth), h = height ?? (_bRoot.ActualHeight > 0 ? _bRoot.ActualHeight : ActualHeight);
        var rows = BroadcastLayout.Decide(w, h);
        // Oransal (yıldız) satırlar: sabit piksel yükseklik pencere / monitör değişince kökü eski boyutta tutabiliyordu.
        _bTopRow.Height = new GridLength(Math.Max(rows.Top, 0.001), GridUnitType.Star);
        _bCourseRow.Height = new GridLength(Math.Max(rows.Course, 0.001), GridUnitType.Star);
        _bCardsRow.Height = new GridLength(Math.Max(rows.Cards, 0.001), GridUnitType.Star);
        if (_broadcast)
        {
            _canvas.Scale = BroadcastLayout.LabelScale(h);
            _canvas.InvalidateVisual();
        }
    }

    // ---------- içerik ----------
    private void RenderBroadcast(TrackSnapshot s, TrackRace race)
    {
        _bClock.Text = _clock.Text;
        _bRace.Text = $"{race.Name} · {(s.Gender == GenderClass.Female ? "KADIN" : "ERKEK")}";
        _bSim.Visibility = _replay ? Visibility.Visible : Visibility.Collapsed;
        FillRecord(_bWr, "DÜNYA REKORU (WR)", WrBlue, s.World);
        FillRecord(_bCr, "PARKUR REKORU (CR)", CrPurple, s.Course);

        _bCards.Children.Clear();
        Brush[] medal = [Gold, Silver, Bronze];
        var leader = s.Top.FirstOrDefault();
        for (int i = 0; i < 3; i++)
        {
            if (i >= s.Top.Count)
            {
                _bCards.Children.Add(new Border
                {
                    BorderBrush = Theme.DarkBrush("BorderBrush"), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(10), Margin = new Thickness(10, 0, 10, 0),
                    Background = Theme.DarkBrush("PanelBrush"), Tag = "track:b:card:" + (i + 1),
                    Child = new TextBlock
                    {
                        Text = i == 0 && s.Message.Length > 0 ? s.Message : "—", FontSize = 22, Foreground = Theme.DarkBrush("MutedBrush"), TextWrapping = TextWrapping.Wrap,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, Margin = new Thickness(16),
                    },
                });
                continue;
            }
            _bCards.Children.Add(BroadcastCard(s, s.Top[i], i, medal[i], leader));
        }
    }

    private static void FillRecord(StackPanel p, string title, Brush color, RecordState? r)
    {
        p.Children.Clear();
        p.Children.Add(new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeights.Bold, Foreground = color });
        if (r is null)
        {
            p.Children.Add(new TextBlock { Text = "Tanımlı değil", FontSize = 26, Foreground = Theme.DarkBrush("MutedBrush"), Margin = new Thickness(0, 8, 0, 0) });
            return;
        }
        var rec = r.Runner.Record;
        p.Children.Add(new TextBlock
        {
            Text = Deg(rec.Seconds), FontSize = 44, FontWeight = FontWeights.Bold, FontFamily = new FontFamily("Consolas"), Foreground = Theme.DarkBrush("TextBrush"),
        });
        p.Children.Add(new TextBlock
        {
            Text = $"{rec.Holder} ({rec.Country}) · {Pace(rec.PaceSecondsPerKm)}/km · {(r.AtFinish ? "FINISH" : $"{r.Meters / 1000:0.00} km")}",
            FontSize = 20, Foreground = Theme.DarkBrush("MutedBrush"), TextTrimming = TextTrimming.CharacterEllipsis,
        });
    }

    private Border BroadcastCard(TrackSnapshot s, TrackState t, int i, Brush medal, TrackState? leader)
    {
        var card = new Border
        {
            Background = Theme.DarkBrush("PanelBrush"), BorderBrush = medal, BorderThickness = new Thickness(4), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(18, 10, 18, 10), Margin = new Thickness(10, 0, 10, 0), Tag = "track:b:card:" + (i + 1),
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.Children.Add(new TextBlock
        {
            Text = (i + 1).ToString(CultureInfo.InvariantCulture), FontSize = 76, FontWeight = FontWeights.Bold, Foreground = medal, Margin = new Thickness(0, -10, 16, 0),
            VerticalAlignment = VerticalAlignment.Top,
        });
        var who = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        who.Children.Add(new TextBlock { Text = t.Athlete.Name, FontSize = 32, FontWeight = FontWeights.Bold, Foreground = Theme.DarkBrush("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
        who.Children.Add(new TextBlock { Text = $"#{t.Athlete.Bib}  ·  {t.Athlete.Country}", FontSize = 22, Foreground = Theme.DarkBrush("MutedBrush") });
        Grid.SetColumn(who, 1);
        grid.Children.Add(who);

        var values = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        foreach (double star in new[] { 1.0, 1.15, 1.05, 1.25 }) values.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(star, GridUnitType.Star) });
        bool unverified = !t.Finished && t.Meters >= s.Race.Meters - LiveTracker.UnverifiedFinishGap - 0.01;
        Value(values, "TAHMİNİ KM", t.Finished ? "FINISH" : $"{t.Meters / 1000:0.00}", unverified ? Theme.DarkBrush("AmberBrush") : null,
            unverified ? "doğrulanmadı" : null);
        if (leader is null || i == 0) Value(values, "LİDERLE FARK", "LİDER", null);
        else if (t.Finished || leader.Finished) Value(values, "LİDERLE FARK", GapFinish(leader, t), null);
        else Value(values, "LİDERLE FARK", $"+{leader.Meters - t.Meters:0} m", null, t.SpeedMs > 0 ? "+" + ShortTime((leader.Meters - t.Meters) / t.SpeedMs) : null);
        double? pace = t.PaceSecondsPerKm ?? (t.SpeedMs > 0 ? 1000 / t.SpeedMs : null);
        Value(values, "PACE", pace is { } p ? Pace(p) : "—", null, pace is null ? null : "dk / km");
        Value(values, "TAHMİNİ FINISH", t.Finished ? Deg((t.Athlete.FinishTime!.Value - t.Athlete.OfficialStart!.Value).TotalSeconds)
            : t.PredictedFinishSeconds is { } pf ? Deg(pf) : "—", null, t.Finished ? "resmi" : t.PredictedFinishSeconds is null ? null : "tahmini");
        Grid.SetRow(values, 1);
        Grid.SetColumnSpan(values, 2);
        grid.Children.Add(values);
        card.Child = grid;
        return card;
    }

    /// <summary>Kısa süre: 1 saatin altında d:ss, üstünde ss:dd:ss.</summary>
    private static string ShortTime(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Round(Math.Max(0, seconds)));
        return t.TotalHours >= 1 ? Deg(seconds) : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }

    private static void Value(Grid g, string key, string value, Brush? color, string? sub = null)
    {
        var cell = new StackPanel { Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Bottom };
        Grid.SetColumn(cell, g.Children.Count);
        cell.Children.Add(new TextBlock { Text = key, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Theme.DarkBrush("MutedBrush") });
        cell.Children.Add(new TextBlock
        {
            Text = value, FontSize = 27, FontWeight = FontWeights.Bold, Foreground = color ?? Theme.DarkBrush("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = value,
        });
        // ikinci satır her hücrede yer tutar: değerler aynı hizada kalır
        cell.Children.Add(new TextBlock { Text = sub ?? " ", FontSize = 17, Foreground = color ?? Theme.DarkBrush("MutedBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
        g.Children.Add(cell);
    }

    // ---------- imleç ve oynatma denetimleri ----------
    private void OnBroadcastMouseMove(Point at)
    {
        if (!_broadcast) return;
        // Windows pencere değişiminde yerinde MouseMove üretebilir: gerçek hareket yoksa yok sayılır.
        if (_lastMousePos is { } last && (at - last).Length < 2) return;
        _lastMousePos = at;
        _lastMouseMoveUtc = DateTime.UtcNow;
        ShowCursor();
        UpdateBroadcastControls();
    }

    private void CheckIdle()
    {
        if (!_broadcast) return;
        bool idle = DateTime.UtcNow - _lastMouseMoveUtc >= BroadcastLayout.IdleHide && !_bControls.IsMouseOver && Mouse.LeftButton != MouseButtonState.Pressed;
        if (idle)
        {
            Cursor = Cursors.None;
            _canvas.Cursor = Cursors.None;
        }
        UpdateBroadcastControls();
    }

    private void ShowCursor()
    {
        ClearValue(CursorProperty);
        _canvas.Cursor = Cursors.Hand;
    }

    private void UpdateBroadcastControls()
    {
        bool idle = DateTime.UtcNow - _lastMouseMoveUtc >= BroadcastLayout.IdleHide && !_bControls.IsMouseOver && Mouse.LeftButton != MouseButtonState.Pressed;
        bool show = _broadcast && _replay && !idle;
        if (show == _controlsShown && _bControls.Visibility == (show ? Visibility.Visible : Visibility.Collapsed)) return;
        _controlsShown = show;
        _bControls.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) _replayBar.Visibility = Visibility.Visible;
    }
}
