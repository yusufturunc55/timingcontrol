using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Timing.App;
using Timing.App.Speaker;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 33 — Canlı Spiker Ekranı. Bağımsız pencere (ikinci monitöre taşınabilir, tam ekran, yeniden boyutlandırılabilir); ana ekran
/// aynı anda kullanılabilir; birden çok pencere farklı süzgeçlerle açılabilir. Son 10 canlı geçişi büyük kutucuklarda gösterir
/// (varsayılan 2 sütun × 5 satır; yazılar pencere boyutuna göre ölçeklenir). YALNIZCA GÖRÜNTÜLEME: sporcu, ham okuma ve resmi sonuç
/// değiştirilmez; okuma akışı <see cref="SpeakerFeed"/> kuyruğu üzerinden izlenir (reader akışını bekletmez).
/// </summary>
public sealed class SpeakerWindow : OpsWindow
{
    private const int TileCount = 10;
    private const int GridColumns = 2;
    private const int GridRows = 5;

    internal enum ViewMode
    {
        Live,
        Paused,
        History,
        Search,
    }

    private readonly UniformGrid _grid = new() { Columns = GridColumns, Rows = GridRows };
    private readonly SpeakerTileView[] _tiles = new SpeakerTileView[TileCount];
    private readonly TextBlock _empty = new()
    {
        TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center, FontSize = 22, Margin = new Thickness(40), Foreground = Theme.DarkBrush("MutedBrush"),
    };
    private readonly ComboBox _raceBox = new() { MinWidth = 150, Margin = new Thickness(6, 0, 12, 4), VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _pointBox = new() { MinWidth = 200, Margin = new Thickness(6, 0, 12, 4), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _bibBox = new() { Width = 90, Margin = new Thickness(6, 0, 6, 4), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _modeBadge = new() { CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 12, 4), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _modeText = new() { FontWeight = FontWeights.Bold, FontSize = 15 };
    private Button _pauseButton = null!;
    private Button _newerButton = null!;
    private Button _liveButton = null!;
    private Button _timeButton = null!;
    private Button _fullButton = null!;

    private SpeakerSubscription? _sub;
    private SpeakerFilter _filter = SpeakerFilter.Default;
    private ViewMode _mode = ViewMode.Live;
    private long _pauseSeq;
    private IReadOnlyList<SpeakerEntry> _history = [];
    private int _historyPage;
    private IReadOnlyList<SpeakerEntry> _search = [];
    private SpeakerEntry? _searchPlaceholder;
    private string _searchBib = "";
    private string _notice = "";
    private double _scale = 1.0;
    private bool _gunPrimary;
    private bool _fullScreen;
    private (WindowStyle Style, ResizeMode Resize, WindowState State) _restore;
    private volatile bool _structureDirty;
    private Action? _structureHandler;
    private bool _fillingBoxes;
    private DateTime _lastFinalCheck;
    private bool _final;
    private IReadOnlyList<SpeakerEntry> _shown = [];
    private int _newCount;

    public SpeakerWindow(MainWindow main, int number)
        : base(main, L("Spiker Ekranı", "Speaker Screen") + (number > 1 ? " " + number.ToString(CultureInfo.InvariantCulture) : ""), 1400, 860, TimeSpan.FromMilliseconds(250))
    {
        Number = number;
        Background = Theme.DarkBrush("BgBrush");
        for (int i = 0; i < TileCount; i++)
        {
            _tiles[i] = new SpeakerTileView();
            _grid.Children.Add(_tiles[i].Root);
        }
        var body = new Grid { Background = Theme.DarkBrush("BgBrush") };
        body.Children.Add(_grid);
        body.Children.Add(_empty);
        _grid.SizeChanged += (_, _) => ApplySizes();

        _modeBadge.Child = _modeText;
        var bar = new WrapPanel { Orientation = Orientation.Horizontal };
        bar.Children.Add(_modeBadge);
        bar.Children.Add(Label(L("Mesafe", "Distance")));
        bar.Children.Add(_raceBox);
        bar.Children.Add(Label(L("Nokta", "Point")));
        bar.Children.Add(_pointBox);
        _pauseButton = ToolbarButton("", L("Durdur", "Pause"), TogglePause);
        bar.Children.Add(_pauseButton);
        bar.Children.Add(ToolbarButton("", L("Önceki", "Earlier"), Older));
        _newerButton = ToolbarButton("", L("Sonraki", "Later"), Newer);
        bar.Children.Add(_newerButton);
        _liveButton = ToolbarButton("", L("Son 10 (canlı)", "Last 10 (live)"), BackToLive, primary: true);
        bar.Children.Add(_liveButton);
        bar.Children.Add(ToolbarButton("", "A−", () => Zoom(-0.1)));
        bar.Children.Add(ToolbarButton("", "A+", () => Zoom(+0.1)));
        _timeButton = ToolbarButton("", "", ToggleTime);
        bar.Children.Add(_timeButton);
        _fullButton = ToolbarButton("", "", ToggleFullScreen);
        bar.Children.Add(_fullButton);
        bar.Children.Add(Label(L("Göğüs no", "Bib")));
        bar.Children.Add(_bibBox);
        bar.Children.Add(ToolbarButton("", L("Ara", "Find"), () => SearchBib(_bibBox.Text)));
        SetLayout("", bar, body);
        UpdateButtons();

        _raceBox.SelectionChanged += (_, _) => FilterChanged();
        _pointBox.SelectionChanged += (_, _) => FilterChanged();
        _bibBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            Run(() => SearchBib(_bibBox.Text));
            e.Handled = true;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F11 || (e.Key == Key.Escape && _fullScreen))
            {
                ToggleFullScreen();
                e.Handled = true;
            }
        };
    }

    internal int Number { get; }

    // ---------------- bağlama ----------------

    protected override void OnBind(EventRuntime rt)
    {
        _sub = new SpeakerSubscription(rt);
        _structureHandler = () => _structureDirty = true;
        rt.StructureChanged += _structureHandler;
        _mode = ViewMode.Live;
        _filter = SpeakerFilter.Default;
        _history = [];
        _search = [];
        FillBoxes();
        _lastFinalCheck = DateTime.MinValue;
    }

    protected override void OnUnbind(EventRuntime rt)
    {
        if (_structureHandler is not null) rt.StructureChanged -= _structureHandler;
        _structureHandler = null;
        _sub?.Dispose();
        _sub = null;
        _shown = [];
    }

    private SpeakerFeed? Feed => _sub?.Feed;

    // ---------------- güncelleme ----------------

    protected override void OnTick()
    {
        if (Rt is not { } rt || Feed is not { } feed)
        {
            StatusText.Text = L("Yarış açık değil.", "No event is open.");
            return;
        }
        feed.Process();
        if (_structureDirty)
        {
            _structureDirty = false;
            FillBoxes();
        }
        if (DateTime.UtcNow - _lastFinalCheck > TimeSpan.FromSeconds(5))
        {
            _lastFinalCheck = DateTime.UtcNow;
            _final = rt.ResultsFinal;
        }

        _shown = _mode switch
        {
            ViewMode.Live => feed.Live(_filter, 0, TileCount),
            ViewMode.Paused => [.. feed.Live(_filter).Where(e => e.Seq <= _pauseSeq).Take(TileCount)],
            ViewMode.History => [.. _history.Skip(_historyPage * TileCount).Take(TileCount)],
            _ => _search.Count > 0 ? [.. _search.Take(TileCount)] : _searchPlaceholder is { } p ? [p] : [],
        };
        _newCount = _mode == ViewMode.Live ? 0 : feed.CountSince(_pauseSeq, _filter);
        bool highlightNewest = _mode is ViewMode.Live or ViewMode.Paused;
        for (int i = 0; i < TileCount; i++)
        {
            var tile = i < _shown.Count ? feed.BuildTile(_shown[i]) : null;
            _tiles[i].Show(tile, newest: highlightNewest && i == 0 && tile is not null, _gunPrimary, _final, _filter.Mode == SpeakerPointMode.Checkpoint);
        }
        _empty.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _empty.Text = _mode switch
        {
            ViewMode.History => L("Bu süzgeçte geçmiş geçiş yok.", "No past passes for this filter."),
            ViewMode.Search => _notice,
            _ => L("Pencere açıldığından beri bu süzgece uyan canlı geçiş yok.\nÖnceki geçişler için \"Önceki\" düğmesini kullanın (geçmiş inceleme).",
                   "No live passes for this filter since the window was opened.\nUse \"Earlier\" to review past passes."),
        };
        UpdateMode();
        StatusText.Foreground = Theme.Brush("MutedBrush");
        StatusText.Text = L("Yalnızca görüntüleme: sporcu, ham okuma ve resmi sonuçlar değiştirilmez. Canlı = bağlı reader'dan gelen geçiş; sonradan içe aktarılan dosyalar canlı akışa düşmez. Sıra = gerçek geçiş zamanı.",
                            "Display only: athletes, raw reads and official results are not changed. Live = pass from a connected reader; files imported later are not shown as live. Order = actual pass time.");
    }

    private void UpdateMode()
    {
        (string text, string brush) = _mode switch
        {
            ViewMode.Live => (L("● CANLI", "● LIVE"), "GreenBrush"),
            ViewMode.Paused => (L("❚❚ DURDURULDU", "❚❚ PAUSED") + NewSuffix(), "AmberBrush"),
            ViewMode.History => (L("GEÇMİŞ İNCELEME", "PAST REVIEW") + $" · {PageRange()}" + NewSuffix(), "InfoBrush"),
            _ => (L("ARAMA", "SEARCH") + $" · {_searchBib}" + NewSuffix(), "InfoBrush"),
        };
        _modeText.Text = text;
        _modeText.Foreground = Brushes.Black;
        _modeBadge.Background = Theme.DarkBrush(brush);
    }

    private string NewSuffix() =>
        _newCount > 0 ? " · " + (En ? $"{_newCount} new pass(es)" : $"{_newCount} yeni geçiş") : "";

    private string PageRange()
    {
        if (_history.Count == 0) return "0";
        int from = _historyPage * TileCount + 1;
        int to = Math.Min(_history.Count, from + TileCount - 1);
        return $"{from}–{to} / {_history.Count}";
    }

    // ---------------- süzgeç ----------------

    private void FillBoxes()
    {
        if (Rt is not { } rt || Feed is not { } feed) return;
        _fillingBoxes = true;
        try
        {
            var races = rt.Engine.Races;
            _raceBox.Items.Clear();
            _raceBox.Items.Add(new ComboBoxItem { Content = L("Tüm mesafeler", "All distances"), Tag = 0 });
            foreach (var r in races) _raceBox.Items.Add(new ComboBoxItem { Content = r.Name, Tag = r.Id });
            _raceBox.SelectedItem = _raceBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == _filter.RaceId) ?? _raceBox.Items[0];

            _pointBox.Items.Clear();
            foreach (var o in feed.PointOptions())
            {
                string text = o.Mode switch
                {
                    SpeakerPointMode.AllFinish => L("Tüm Finish noktaları", "All Finish points"),
                    SpeakerPointMode.Finish => "Finish: " + o.PointName,
                    _ => L("Kontrol noktası: ", "Checkpoint: ") + o.PointName,
                };
                _pointBox.Items.Add(new ComboBoxItem { Content = text, Tag = o });
            }
            _pointBox.SelectedItem = _pointBox.Items.Cast<ComboBoxItem>()
                .FirstOrDefault(i => i.Tag is SpeakerPointOption o && o.Mode == _filter.Mode && o.PointId == _filter.PointId) ?? _pointBox.Items[0];
        }
        finally
        {
            _fillingBoxes = false;
        }
        FilterChanged();
    }

    private void FilterChanged()
    {
        if (_fillingBoxes) return;
        int raceId = _raceBox.SelectedItem is ComboBoxItem { Tag: int id } ? id : 0;
        var o = _pointBox.SelectedItem is ComboBoxItem { Tag: SpeakerPointOption opt } ? opt : null;
        var next = new SpeakerFilter(raceId, o?.Mode ?? SpeakerPointMode.AllFinish, o?.PointId ?? 0);
        if (next == _filter) return;
        _filter = next;
        if (_mode == ViewMode.History && Feed is { } feed)
        {
            _history = feed.History(_filter);
            _historyPage = 0;
        }
        else if (_mode == ViewMode.Search)
        {
            SearchBib(_searchBib);
        }
    }

    /// <summary>Tanılama / test: süzgeci açılır kutular üzerinden seçer (kullanıcının yaptığı gibi).</summary>
    internal bool SelectFilter(int raceId, SpeakerPointMode mode, int pointId)
    {
        var race = _raceBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == raceId);
        var point = _pointBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag is SpeakerPointOption o && o.Mode == mode && o.PointId == pointId);
        if (race is null || point is null) return false;
        _raceBox.SelectedItem = race;
        _pointBox.SelectedItem = point;
        return _filter == new SpeakerFilter(raceId, mode, pointId);
    }

    // ---------------- spiker kontrolleri ----------------

    internal void TogglePause()
    {
        if (Feed is not { } feed) return;
        if (_mode == ViewMode.Live)
        {
            _pauseSeq = feed.LastSeq;
            _mode = ViewMode.Paused;
        }
        else
        {
            BackToLive();
            return;
        }
        UpdateButtons();
    }

    internal void Older()
    {
        if (Feed is not { } feed) return;
        if (_mode != ViewMode.History)
        {
            if (_mode == ViewMode.Live) _pauseSeq = feed.LastSeq;
            _history = feed.History(_filter);
            _historyPage = _history.Count > TileCount ? 1 : 0;
            _mode = ViewMode.History;
        }
        else if ((_historyPage + 1) * TileCount < _history.Count)
        {
            _historyPage++;
        }
        UpdateButtons();
    }

    private void Newer()
    {
        if (_mode != ViewMode.History) return;
        if (_historyPage > 0) _historyPage--;
        else BackToLive();
        UpdateButtons();
    }

    internal void BackToLive()
    {
        _mode = ViewMode.Live;
        _history = [];
        _search = [];
        _searchPlaceholder = null;
        UpdateButtons();
    }

    internal bool SearchBib(string text)
    {
        if (Feed is not { } feed) return false;
        string bib = text.Trim();
        if (bib.Length == 0) return false;
        var found = feed.Search(bib, _filter);
        if (found is not { } f)
        {
            FormDialog.Info(this, L("Spiker Ekranı", "Speaker Screen"), L($"Göğüs no {bib} bu yarışta bulunamadı.", $"Bib {bib} was not found in this event."));
            return false;
        }
        if (_mode == ViewMode.Live) _pauseSeq = feed.LastSeq;
        _searchBib = bib;
        _search = f.Entries;
        var role = _filter.Mode == SpeakerPointMode.Checkpoint ? PointKind.Checkpoint : PointKind.Finish;
        _searchPlaceholder = f.Entries.Count == 0 ? new SpeakerEntry(0, f.Athlete.Id, f.Athlete.RaceId, _filter.PointId, role, DateTime.MinValue, false) : null;
        _notice = L($"Göğüs no {bib}: bu süzgeçte geçiş yok.", $"Bib {bib}: no pass for this filter.");
        _mode = ViewMode.Search;
        UpdateButtons();
        return true;
    }

    private void ToggleTime()
    {
        _gunPrimary = !_gunPrimary;
        UpdateButtons();
    }

    private void Zoom(double delta)
    {
        _scale = Math.Clamp(Math.Round(_scale + delta, 1), 0.6, 2.0);
        ApplySizes();
    }

    internal void ToggleFullScreen()
    {
        if (!_fullScreen)
        {
            _restore = (WindowStyle, ResizeMode, WindowState);
            WindowState = WindowState.Normal; // çerçevesiz büyütme bulunduğu monitörü kaplasın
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
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        SetButtonText(_pauseButton, _mode == ViewMode.Live ? "" : "", _mode == ViewMode.Live ? L("Durdur", "Pause") : L("Devam", "Resume"));
        _newerButton.IsEnabled = _mode == ViewMode.History;
        _liveButton.IsEnabled = _mode != ViewMode.Live;
        SetButtonText(_timeButton, "", _gunPrimary ? L("Büyük süre: Gun Time", "Large time: Gun Time") : L("Büyük süre: Mat Time", "Large time: Mat Time"));
        SetButtonText(_fullButton, _fullScreen ? "" : "", _fullScreen ? L("Tam ekrandan çık (Esc)", "Exit full screen (Esc)") : L("Tam ekran (F11)", "Full screen (F11)"));
    }

    private static void SetButtonText(Button b, string glyph, string text)
    {
        if (b.Content is StackPanel panel && panel.Children.Count == 2 && panel.Children[0] is TextBlock icon && panel.Children[1] is TextBlock label)
        {
            icon.Text = glyph;
            label.Text = text;
        }
    }

    private void ApplySizes()
    {
        double h = _grid.ActualHeight / GridRows;
        double w = _grid.ActualWidth / GridColumns;
        if (h <= 0 || w <= 0) return;
        foreach (var t in _tiles) t.ApplySizes(h, w, _scale);
    }

    private TextBlock Label(string text) => new()
    {
        Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4), Foreground = Theme.Brush("MutedBrush"),
    };

    // ---------------- tanılama ----------------

    internal ViewMode Mode => _mode;
    internal SpeakerFilter Filter => _filter;
    internal IReadOnlyList<SpeakerEntry> Shown => _shown;
    internal int NewCount => _newCount;
    internal bool IsFullScreen => _fullScreen;
    internal double Scale => _scale;
    internal bool GunPrimary => _gunPrimary;
    internal SpeakerFeed? FeedForDiagnostics => Feed;
    internal IReadOnlyList<SpeakerTileView> Tiles => _tiles;

    internal void ToggleTimeForDiagnostics() => ToggleTime();

    internal void ZoomForDiagnostics(double delta) => Zoom(delta);

    internal void TickForDiagnostics() => OnTick();
}

/// <summary>Revizyon 33: spiker kutucuğu. Göğüs no turuncu, ad beyaz, süre yeşil; en yeni geçiş turuncu çerçeveli.</summary>
internal sealed class SpeakerTileView
{
    private static readonly Brush Panel = Theme.DarkBrush("PanelBrush");
    private static readonly Brush Line = Theme.DarkBrush("BorderBrush");
    private static readonly Brush Accent = Theme.DarkBrush("AccentBrush");
    private static readonly Brush White = Theme.DarkBrush("TextBrush");
    private static readonly Brush Muted = Theme.DarkBrush("MutedBrush");
    private static readonly Brush Green = Theme.DarkBrush("GreenBrush");
    private static readonly Brush Amber = Theme.DarkBrush("AmberBrush");
    private static readonly Brush Red = Theme.DarkBrush("RedBrush");
    private static readonly FontFamily Ui = new("Segoe UI");

    private readonly TextBlock _bib = Text(Accent, FontWeights.Bold);
    private readonly TextBlock _name = Text(White, FontWeights.SemiBold);
    private readonly TextBlock _info = Text(Muted, FontWeights.Normal);
    private readonly TextBlock _extra = Text(Muted, FontWeights.Normal);
    private readonly TextBlock _primaryLabel = Text(Muted, FontWeights.SemiBold);
    private readonly TextBlock _primary = Text(Green, FontWeights.Bold);
    private readonly TextBlock _secondary = Text(Muted, FontWeights.Normal);

    public SpeakerTileView()
    {
        var left = new Grid { VerticalAlignment = VerticalAlignment.Center };
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var head = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_bib, Dock.Left);
        _bib.Margin = new Thickness(0, 0, 14, 0);
        head.Children.Add(_bib);
        head.Children.Add(_name);
        left.Children.Add(head);
        Grid.SetRow(_info, 1);
        left.Children.Add(_info);
        Grid.SetRow(_extra, 2);
        left.Children.Add(_extra);

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 0, 0, 0) };
        foreach (var t in new[] { _primaryLabel, _primary, _secondary }) t.HorizontalAlignment = HorizontalAlignment.Right;
        _primary.TextTrimming = TextTrimming.None;
        right.Children.Add(_primaryLabel);
        right.Children.Add(_primary);
        right.Children.Add(_secondary);

        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.Children.Add(left);
        Grid.SetColumn(right, 1);
        content.Children.Add(right);
        Root = new Border
        {
            Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Margin = new Thickness(5), Padding = new Thickness(16, 6, 16, 6), Child = content, Visibility = Visibility.Hidden,
        };
    }

    public Border Root { get; }

    /// <summary>Tanılama: kutucukta görünen metinler.</summary>
    public string Bib => _bib.Text;
    public string Name => _name.Text;
    public string PrimaryText => _primary.Text;
    public string PrimaryLabel => _primaryLabel.Text;
    public string SecondaryText => _secondary.Text;
    public bool IsNewest { get; private set; }

    private static TextBlock Text(Brush brush, FontWeight weight) => new()
    {
        Foreground = brush, FontWeight = weight, FontFamily = Ui, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap,
    };

    public void Show(SpeakerTile? t, bool newest, bool gunPrimary, bool final, bool checkpointFilter)
    {
        IsNewest = newest;
        if (t is null)
        {
            Root.Visibility = Visibility.Hidden;
            return;
        }
        Root.Visibility = Visibility.Visible;
        Root.BorderBrush = newest ? Accent : Line;
        Root.BorderThickness = new Thickness(newest ? 3 : 1);
        _bib.Text = t.Bib;
        _name.Text = t.Name;
        _info.Text = string.Join("  ·  ", new[] { t.RaceName, t.Country, t.Gender, t.AgeCategory, t.Club }.Where(s => !string.IsNullOrWhiteSpace(s)));

        bool noPass = t.Entry.PassTime == DateTime.MinValue;
        if (t.FinishStatus is { } status)
        {
            // Finish geçişi artık geçerli finish değil (ör. sonradan DSQ / düzeltme) ya da aramada henüz finish yok: süre gösterilmez.
            _extra.Text = (En ? "Status: " : "Durum: ") + AthleteRow.StatusLabel(status);
            _extra.Foreground = status is AthleteStatus.Dsq or AthleteStatus.Dnf ? Red : Amber;
        }
        else if (t.Entry.Role == PointKind.Checkpoint || checkpointFilter)
        {
            _extra.Text = noPass
                ? (En ? $"{t.PointName}: no pass yet" : $"{t.PointName}: henüz geçiş yok")
                : $"{t.PointName}  ·  {TimeFormat.ShowClock(t.PassTime, withFraction: false)}";
            _extra.Foreground = Muted;
        }
        else
        {
            var parts = new List<string>();
            if (t.OverallRank is int o) parts.Add((En ? "Overall " : "Genel ") + o.ToString(CultureInfo.InvariantCulture));
            if (t.CategoryRank is int c) parts.Add((En ? "Category " : "Kategori ") + c.ToString(CultureInfo.InvariantCulture));
            if (parts.Count > 0 && !final) parts.Add(En ? "provisional" : "geçici");
            _extra.Text = string.Join("  ·  ", parts);
            _extra.Foreground = Amber;
        }

        // Büyük süre: seçilen tür; yoksa diğeri (etiketiyle). Hiçbiri yoksa "—" (sahte zaman gösterilmez).
        var (big, bigLabel, small, smallLabel) = gunPrimary
            ? (t.GunTime, "GUN TIME", t.MatTime, "MAT")
            : (t.MatTime, "MAT TIME", t.GunTime, "GUN");
        if (big is null && small is not null)
        {
            (big, small) = (small, null);
            bigLabel = gunPrimary ? "MAT TIME" : "GUN TIME";
        }
        _primaryLabel.Text = bigLabel;
        _primary.Text = big is { } b ? (bigLabel.StartsWith("GUN", StringComparison.Ordinal) ? TimeFormat.Gun(b) : TimeFormat.Mat(b)) : "—";
        _primary.Foreground = big is null ? Muted : Green;
        _secondary.Text = small is { } s ? $"{smallLabel} {(smallLabel == "GUN" ? TimeFormat.Gun(s) : TimeFormat.Mat(s))}" : "";
    }

    public void ApplySizes(double tileHeight, double tileWidth, double scale)
    {
        double h = Math.Max(40, tileHeight - 22);
        double big = Math.Min(h * 0.30, tileWidth * 0.065) * scale;
        _bib.FontSize = big;
        _name.FontSize = big;
        _info.FontSize = Math.Max(10, h * 0.15 * scale);
        _extra.FontSize = Math.Max(10, h * 0.14 * scale);
        _primaryLabel.FontSize = Math.Max(9, h * 0.10 * scale);
        _primary.FontSize = Math.Min(h * 0.36, tileWidth * 0.075) * scale;
        _secondary.FontSize = Math.Max(10, h * 0.15 * scale);
    }

    private static bool En => Loc.Instance.Language == "en";
}
