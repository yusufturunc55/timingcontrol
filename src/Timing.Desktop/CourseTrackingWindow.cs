using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Timing.App;
using Timing.App.Manual;
using Timing.App.Tracking;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 83: Canlı Parkur Takibi. Yalnızca görüntüleme ve tahmin: veri kaynağı yarışın mevcut geçişleri (doğrudan reader + merkezi /
/// Agent zinciriyle gelen okumalar aynı motor sonucundan), ayrı chip toplama YOK. Tahmini konum hiçbir yere kaydedilmez. İşaretçi renkleri
/// (altın / gümüş / bronz / mavi WR / mor CR) reader renk standardından bağımsızdır.
/// </summary>
public sealed partial class CourseTrackingWindow : OpsWindow
{
    private static TrackingHistoryService? s_history;

    internal static TrackingHistoryService History(MainViewModel vm) => s_history ??= new TrackingHistoryService(vm.Paths.Root, vm.Paths.RacesRoot, vm.Log);

    public static readonly Brush Gold = Frozen(0xFF, 0xC8, 0x3D), Silver = Frozen(0xC9, 0xCE, 0xD6), Bronze = Frozen(0xCD, 0x7F, 0x32),
        WrBlue = Frozen(0x3B, 0x82, 0xF6), CrPurple = Frozen(0xA8, 0x55, 0xF7), PriorGrey = Frozen(0x8B, 0x93, 0x9E);

    private readonly ComboBox _raceBox = new() { MinWidth = 150 };
    private readonly ComboBox _genderBox = new() { MinWidth = 100 };
    private readonly ComboBox _speedBox = new() { MinWidth = 70 };
    private readonly CourseCanvas _canvas = new();
    private readonly TextBlock _clock = Big(46, true);
    private readonly TextBlock _clockSub = Small();
    private readonly TextBlock _wrText = Big(15, false), _crText = Big(15, false);
    private readonly TextBlock _alert = Big(18, true);
    private readonly TextBlock _info = Small();
    private readonly StackPanel _cards = new();
    private readonly Border _replayBar = new() { Visibility = Visibility.Collapsed, Padding = new Thickness(0, 8, 0, 0) };
    private readonly Border _banner = new()
    {
        Visibility = Visibility.Collapsed, Background = Frozen(0x5B, 0x21, 0xB6), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 0, 8),
        Child = new TextBlock { Text = "GEÇMİŞ YARIŞ SİMÜLASYONU — canlı sonuçlar değişmez", FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center },
    };
    private readonly Slider _slider = new() { Minimum = 0, Maximum = 1, MinWidth = 300 };
    private readonly TextBlock _replayText = Small();
    private Button _playButton = null!, _pauseButton = null!, _stopButton = null!, _restartButton = null!, _focusButton = null!;
    private Button _liveButton = null!, _historyButton = null!;
    // Revizyon 86: geçmiş yarış oynatma — kaynak seçimi (açık yarış / arşiv), kronometre ve oynatıcı (saf durum; veri yazmaz).
    private readonly ComboBox _sourceBox = new() { MinWidth = 240 };
    private readonly TextBlock _elapsedText = Big(20, true);
    private readonly ReplayPlayer _player = new();
    private bool _sourceSync;
    private readonly LiveTracker _tracker = new();

    private bool _replay, _computing, _sliderSync;
    private TrackingRaceData? _replayData;
    /// <summary>Revizyon 90: seçili mesafede derece incelemesi gereken sporcu sayısı (ortak kural; tahmine verilmeyen geçişler).</summary>
    private volatile int _reviewCount;
    private string? _replayKey, _replayName;
    private DateTime _lastTickUtc = DateTime.UtcNow;
    private TrackingRaceData? _cutCache, _cutSource;
    private DateTime _cutClock;
    private TrackSnapshot? _last;
    private (int RaceId, bool Replay, string? Gpx) _courseKey = (-1, false, null);
    private (object? Analysis, double Meters, GenderClass G, string? Ex) _modelKey;
    private DistanceModel? _model;

    /// <summary>Tanılama: son hesaplanan anlık görüntü.</summary>
    public TrackSnapshot? LastSnapshot => _last;
    public CourseCanvas Canvas => _canvas;
    public bool ReplayMode => _replay;
    /// <summary>Tanılama: oynatıcı ve seçili mesafe.</summary>
    public ReplayPlayer Player => _player;
    public int SelectedRaceId => RaceId;
    public string ClockText => _clock.Text;
    public string ElapsedText => _elapsedText.Text;
    public int CardCount => _cards.Children.Count;
    public int ComputeCount { get; private set; }

    public CourseTrackingWindow(MainWindow main)
        : base(main, "Parkur Takibi", 1500, 920, TimeSpan.FromMilliseconds(250))
    {
        Background = Theme.DarkBrush("BgBrush");
        Foreground = Theme.DarkBrush("TextBrush");
        _genderBox.Items.Add(new ComboBoxItem { Content = "Erkek", Tag = GenderClass.Male });
        _genderBox.Items.Add(new ComboBoxItem { Content = "Kadın", Tag = GenderClass.Female });
        _genderBox.SelectedIndex = 0;
        _genderBox.Tag = "track:gender";
        _raceBox.Tag = "track:race";
        foreach (int s in new[] { 1, 2, 5, 10, 20, 50 }) _speedBox.Items.Add(new ComboBoxItem { Content = s + "x", Tag = s });
        _speedBox.SelectedIndex = 0;
        _speedBox.Tag = "track:speed";
        _speedBox.SelectionChanged += (_, _) =>
        {
            if ((_speedBox.SelectedItem as ComboBoxItem)?.Tag is int sp) _player.SetSpeed(sp);
            UpdateReplayUi();
        };
        _sourceBox.Tag = "track:source";
        _sourceBox.SelectionChanged += (_, _) => OnSourceChanged();
        _raceBox.SelectionChanged += (_, _) =>
        {
            if (_replay) LoadPlayer();   // Revizyon 86: mesafe değişince oynatma o mesafenin resmi START'ına (00:00:00) döner
            Recompute(resetCourse: true);
        };
        _genderBox.SelectionChanged += (_, _) => Recompute(resetCourse: false);
        _canvas.MarkerDoubleClick += m =>
        {
            if (m.Key.StartsWith("a:", StringComparison.Ordinal) && _last?.Top.FirstOrDefault(t => "a:" + t.Athlete.Id == m.Key) is { } st) ShowDetail(st);
        };
        _canvas.AutoFocusChanged += () => _focusButton.Content = _canvas.AutoFocus ? "Otomatik Odak: Açık" : "Otomatik Odak: Kapalı";
        _alert.Foreground = Theme.DarkBrush("AccentBrush");
        _clockSub.Text = "";

        var bar = new WrapPanel();
        // Revizyon 86: iki mod — Canlı Yarış / Geçmiş Yarış (seçili mod turuncu).
        _liveButton = Tool("Canlı Yarış", "track:mode:live", () => SetMode(false));
        _historyButton = Tool("Geçmiş Yarış", "track:mode:history", () => SetMode(true));
        _liveButton.FontWeight = _historyButton.FontWeight = FontWeights.SemiBold;
        bar.Children.Add(_liveButton);
        bar.Children.Add(_historyButton);
        bar.Children.Add(Label("Mesafe"));
        bar.Children.Add(_raceBox);
        bar.Children.Add(Label("Klasman"));
        bar.Children.Add(_genderBox);
        bar.Children.Add(Tool("GPX Yükle", "track:gpx", LoadGpx));
        bar.Children.Add(Tool("Rekor Ayarları", "track:records", ShowRecordSettings));
        bar.Children.Add(Tool("Geçmiş Analizi", "track:history", ShowHistory));
        _focusButton = Tool("Otomatik Odak: Açık", "track:focus", () =>
        {
            _canvas.AutoFocus = !_canvas.AutoFocus;
            if (!_canvas.AutoFocus) _canvas.ResetView();
            _focusButton.Content = _canvas.AutoFocus ? "Otomatik Odak: Açık" : "Otomatik Odak: Kapalı";
        });
        bar.Children.Add(_focusButton);
        bar.Children.Add(Tool("Tam Ekran", "track:fullscreen", ToggleFullScreen));

        // üst şerit: kronometre, WR, CR, uyarı
        var top = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition());
        var clockStack = new StackPanel { Margin = new Thickness(0, 0, 24, 0) };
        clockStack.Children.Add(_clock);
        clockStack.Children.Add(_clockSub);
        top.Children.Add(Panel(clockStack));
        var wr = Panel(RecordBox("DÜNYA REKORU (WR)", WrBlue, _wrText));
        Grid.SetColumn(wr, 1);
        top.Children.Add(wr);
        var cr = Panel(RecordBox("PARKUR REKORU (CR)", CrPurple, _crText));
        Grid.SetColumn(cr, 2);
        top.Children.Add(cr);

        var center = new Grid();
        center.ColumnDefinitions.Add(new ColumnDefinition());
        center.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(430) });
        _canvasHost = new Border { BorderBrush = Theme.DarkBrush("BorderBrush"), BorderThickness = new Thickness(1), Child = _canvas, Margin = new Thickness(0, 0, 10, 0) };
        center.Children.Add(_canvasHost);
        var cardScroll = new ScrollViewer { Content = _cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetColumn(cardScroll, 1);
        center.Children.Add(cardScroll);

        // Revizyon 86: geçmiş yarış oynatma çubuğu (üstte, her zaman görünür kontroller): yarış kaynağı, Oynat / Duraklat / Durdur /
        // Baştan Başlat, zaman çubuğu, kronometre, hız.
        var rb = new StackPanel();
        var row1 = new WrapPanel();
        row1.Children.Add(Label("Yarış"));
        row1.Children.Add(_sourceBox);
        _playButton = Tool("▶  Oynat", "track:play", () => PlayerAction(_player.Play));
        _pauseButton = Tool("❚❚  Duraklat", "track:pause", () => PlayerAction(_player.Pause));
        _stopButton = Tool("■  Durdur", "track:stop", () => PlayerAction(_player.Stop));
        _restartButton = Tool("⟲  Baştan Başlat", "track:restart", () => PlayerAction(_player.Restart));
        row1.Children.Add(_playButton);
        row1.Children.Add(_pauseButton);
        row1.Children.Add(_stopButton);
        row1.Children.Add(_restartButton);
        row1.Children.Add(Label("Hız"));
        row1.Children.Add(_speedBox);
        rb.Children.Add(row1);
        var row2 = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        _elapsedText.Margin = new Thickness(10, 0, 12, 0);
        _elapsedText.VerticalAlignment = VerticalAlignment.Center;
        _elapsedText.Foreground = Theme.DarkBrush("AccentBrush");
        DockPanel.SetDock(_elapsedText, Dock.Left);
        row2.Children.Add(_elapsedText);
        _replayText.Margin = new Thickness(12, 0, 0, 0);
        _replayText.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(_replayText, Dock.Right);
        row2.Children.Add(_replayText);
        _slider.Tag = "track:timeline";
        _slider.VerticalAlignment = VerticalAlignment.Center;
        _slider.IsMoveToPointEnabled = true;
        row2.Children.Add(_slider);
        rb.Children.Add(row2);
        _replayBar.Child = rb;
        _replayBar.Background = Theme.DarkBrush("PanelBrush");
        _replayBar.BorderBrush = Theme.DarkBrush("AccentBrush");
        _replayBar.BorderThickness = new Thickness(1);
        _replayBar.CornerRadius = new CornerRadius(6);
        _replayBar.Padding = new Thickness(8, 8, 12, 8);
        _replayBar.Margin = new Thickness(0, 0, 0, 8);
        _slider.ValueChanged += (_, e) =>
        {
            if (_sliderSync || !_player.HasRange) return;
            _player.Seek(e.NewValue);   // ileri / geri: bütün konumlar seçilen ana göre yeniden hesaplanır
            _cutCache = null;
            UpdateReplayUi();
            Recompute(false);
        };

        var body = _body;
        DockPanel.SetDock(_banner, Dock.Top);
        body.Children.Add(_banner);
        DockPanel.SetDock(_replayBar, Dock.Top);
        body.Children.Add(_replayBar);
        DockPanel.SetDock(top, Dock.Top);
        body.Children.Add(top);
        var alertRow = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
        alertRow.Children.Add(_alert);
        alertRow.Children.Add(_info);
        DockPanel.SetDock(alertRow, Dock.Top);
        body.Children.Add(alertRow);
        body.Children.Add(center);
        SetLayout("", bar, body);
        InitBroadcast();   // Revizyon 89: F11 / ESC, imleç gizleme, yayın görünümü
        var hist = History(Vm);
        hist.Changed += OnHistoryChanged;
        Closed += (_, _) => hist.Changed -= OnHistoryChanged;
    }

    private void OnHistoryChanged() => Dispatcher.BeginInvoke(() =>
    {
        _modelKey = default;
        StatusText.Text = History(Vm).Status;
    });

    protected override void OnBind(EventRuntime rt)
    {
        _replay = false;
        _replayData = null;
        _replayKey = null;
        _cutCache = null;
        UpdateReplayUi();
        FillRaces(rt.TrackingSnapshot(force: true));
        var hist = History(Vm);
        StatusText.Text = hist.Analysis is { } a
            ? $"Geçmiş analiz: {a.RaceCount} yarış, {a.RunnerCount} gerçek geçişli bitiren. {a.Backtest?.Note}"
            : "Geçmiş yarış analizi yapılmadı — \"Geçmiş Analizi\" ile arşiv yarışlarını analiz edin (tahminler yalnızca canlı geçişlerden yapılır).";
    }

    protected override void OnUnbind(EventRuntime rt)
    {
        _last = null;
        _cards.Children.Clear();
    }

    private void FillRaces(TrackingRaceData data)
    {
        int keep = (_raceBox.SelectedItem as ComboBoxItem)?.Tag is int id ? id : -1;
        string? keepName = (_raceBox.SelectedItem as ComboBoxItem)?.Content as string;
        _raceBox.Items.Clear();
        foreach (var r in data.Races.Where(r => r.Meters > 0)) _raceBox.Items.Add(new ComboBoxItem { Content = r.Name, Tag = r.Id });
        var again = _raceBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == keep && (string)i.Content == keepName)
                    ?? _raceBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Race.NameKey((string)i.Content) == Race.NameKey(keepName ?? ""));
        _raceBox.SelectedItem = again ?? _raceBox.Items.OfType<ComboBoxItem>().FirstOrDefault();
        _courseKey = (-1, false, null);
    }

    private int RaceId => (_raceBox.SelectedItem as ComboBoxItem)?.Tag is int id ? id : -1;
    private GenderClass Gender => (_genderBox.SelectedItem as ComboBoxItem)?.Tag is GenderClass g ? g : GenderClass.Male;

    protected override void OnTick()
    {
        if (Rt is null) return;
        var nowUtc = DateTime.UtcNow;
        double dt = (nowUtc - _lastTickUtc).TotalSeconds;
        _lastTickUtc = nowUtc;
        // Revizyon 86: oynatma saati gerçek geçen süre × hız kadar ilerler (kronometre, sporcular, rekor koşucuları, geçişler aynı saatle).
        if (_replay && _player.Advance(TimeSpan.FromSeconds(Math.Max(0, dt))))
        {
            _cutCache = null;
            UpdateReplayUi();
        }
        Recompute(false);
    }

    /// <summary>Revizyon 86: seçili mesafenin oynatma aralığı (resmi START → son gerçek geçiş + 1 dk).</summary>
    private (DateTime From, DateTime To)? ReplayRange()
    {
        var src = _replayData ?? Rt?.TrackingSnapshot();
        return src is null || RaceId < 0 ? null : ReplayPlayer.RangeFor(src, RaceId);
    }

    /// <summary>Hesap arka planda (arayüz kilitlenmez); önceki hesap sürüyorsa bu tur atlanır.</summary>
    private void Recompute(bool resetCourse)
    {
        var rt = Rt;
        if (rt is null || _computing || RaceId < 0) return;
        if (resetCourse) _courseKey = (-1, false, null);
        int raceId = RaceId;
        var gender = Gender;
        bool replay = _replay;
        var replayData = _replayData;
        var clock = _player.Clock;
        var hist = History(Vm);
        string? exclude = replay ? _replayKey ?? FolderKey(rt) : FolderKey(rt);
        string appRoot = Vm.Paths.Root;
        _computing = true;
        // Anlık görüntü (sonuç değişince en çok saniyede bir yeniden kurulur), model ve hesap arka planda: arayüz kilitlenmez.
        Task.Run(() =>
        {
            TrackingRaceData data;
            DateTime now;
            if (replay)
            {
                var full = replayData ?? rt.TrackingSnapshot();
                if (_cutCache is null || _cutClock != clock || !ReferenceEquals(_cutSource, full))
                {
                    _cutCache = full.Until(clock);   // yalnızca bu ana kadarki geçişler — gelecek veri sızmaz
                    _cutClock = clock;
                    _cutSource = full;
                }
                data = _cutCache;
                now = clock;
            }
            else
            {
                data = rt.TrackingSnapshot();
                now = rt.TrackingNow();
            }
            var race = data.Races.FirstOrDefault(r => r.Id == raceId);
            if (race is null) return ((TrackSnapshot?)null, (TrackRace?)null);
            _reviewCount = data.Athletes.Count(a => a.RaceId == raceId && a.Gender == gender && a.UnderReview && !a.Out);
            var analysis = hist.Analysis;
            if (!Equals(_modelKey, ((object?)analysis, race.Meters, gender, exclude)))
            {
                _modelKey = (analysis, race.Meters, gender, exclude);
                _model = analysis?.ModelFor(race.Meters, gender, exclude is null ? null : new HashSet<string> { exclude });
            }
            _tracker.Method = analysis?.Backtest?.Best ?? PredictionMethod.WeightedSegments;
            var wr = RecordStore.WorldFor(RecordStore.LoadWorldCached(appRoot), race.Meters, gender, WomenRecordCategory.Mixed);
            var cr = rt.CourseRecordFor(race.Name, gender);
            return ((TrackSnapshot?)_tracker.Compute(data, raceId, gender, now, _model, wr, cr), (TrackRace?)race);
        }).ContinueWith(t =>
        {
            _computing = false;
            if (t.Exception is { } ex)
            {
                Vm.Log.Error("Parkur Takibi hesap hatası (yarış verisi etkilenmedi)", ex.InnerException ?? ex);
                return;
            }
            if (!IsLoaded || raceId != RaceId || t.Result.Item1 is not { } snap || !ReferenceEquals(rt, Rt)) return;
            ComputeCount++;
            Apply(snap, rt, t.Result.Item2!);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private static string? FolderKey(EventRuntime rt) => rt.RaceFolderPath is { } f ? Path.GetFullPath(f).TrimEnd('\\').ToUpperInvariant() : null;

    private void Apply(TrackSnapshot s, EventRuntime rt, TrackRace race)
    {
        _last = s;
        // parkur (GPX: açık yarışın aynı adlı mesafesi)
        int gpxRace = rt.Engine.Races.FirstOrDefault(r => r.Id == race.Id && !_replay || Race.NameKey(r.Name) == Race.NameKey(race.Name))?.Id ?? -1;
        string? gpxPath = gpxRace >= 0 ? rt.CourseGpxPath(gpxRace) : null;
        if (_courseKey != (race.Id, _replay, gpxPath))
        {
            _courseKey = (race.Id, _replay, gpxPath);
            GpxCourse? gpx = null;
            try
            {
                gpx = gpxRace >= 0 ? rt.LoadCourseGpx(gpxRace) : null;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException or UnauthorizedAccessException)
            {
                Vm.Log.Warn("Parkur Takibi: GPX okunamadı, şematik parkur gösteriliyor.", ex.Message);
            }
            _canvas.SetCourse(race, gpx);
        }

        // kronometre
        _clock.Text = _replay && _player.HasRange ? RaceDegree.Text(TimeSpan.FromSeconds(Math.Floor(Math.Max(0, (s.Now - _player.From).TotalSeconds))))
            : s.Start is null ? "--:--:--" : RaceDegree.Text(TimeSpan.FromSeconds(Math.Floor(Math.Max(0, s.ElapsedSeconds))));
        _clockSub.Text = s.Start is null ? s.Message : $"{race.Name} · {(s.Gender == GenderClass.Female ? "Kadın" : "Erkek")} · resmi START {s.Start:HH:mm:ss} · {s.Tracked} sporcu izleniyor";
        _wrText.Text = RecordText(s.World);
        _crText.Text = RecordText(s.Course);
        _alert.Text = s.Alert.Length > 0 ? s.Alert : s.Message;
        _info.Text = $"Tahmin yöntemi: {TrackingBacktest.Name(s.Method)}{(s.HasPrior ? " · geçmiş yarış profili var" : " · geçmiş yarış verisi yok")} · tahmini konumlar kaydedilmez, resmi sonuç değildir"
            + (_reviewCount > 0 ? $" · {_reviewCount} sporcunun şüpheli derece / geçişi tahminde kullanılmadı (YBT Kontrol → inceleme)" : "");

        // işaretçiler
        var markers = new List<CourseMarker>();
        Brush[] medal = [Gold, Silver, Bronze];
        for (int i = 0; i < s.Top.Count; i++)
        {
            var t = s.Top[i];
            // Revizyon 88: gerçek FINISH kaydı olmadan bitiş çizgisinin önüne gelen sporcu FINISH gösterilmez.
            string sub = t.Finished ? "FINISH" : t.Meters >= s.Race.Meters - LiveTracker.UnverifiedFinishGap - 0.01 ? "bitiş doğrulanmadı" : $"{t.Meters / 1000:0.00} km";
            markers.Add(new CourseMarker("a:" + t.Athlete.Id, (i + 1).ToString(CultureInfo.InvariantCulture), $"{t.Athlete.Bib} {t.Athlete.Name}  {sub}", t.Meters, medal[i],
                t.Confidence != TrackConfidence.Good, Tip(t, i + 1)));
        }
        if (s.World is { } w) markers.Add(new CourseMarker("r:wr", "WR", RecordLabel(w), w.Meters, WrBlue, w.Runner.Modeled, RecordTip(w)));
        if (s.Course is { } c) markers.Add(new CourseMarker("r:cr", "CR", RecordLabel(c), c.Meters, CrPurple, c.Runner.Modeled, RecordTip(c)));
        if (s.PriorLeaderMeters is { } pm)
        {
            markers.Add(new CourseMarker("p:leader", "?", "Tahmini favoriler (geçmiş yarışlar)", pm, PriorGrey, true,
                "Gerçek geçiş henüz yok. Konum geçmiş yarış kazananlarının medyan temposundan hesaplanır; kişi / sıra bilgisi değildir."));
        }
        _canvas.SetMarkers(markers);
        RenderCards(s);
        if (_broadcast) RenderBroadcast(s, race);
        UpdateReplayUi();
    }

    // ---------- kartlar ----------
    private void RenderCards(TrackSnapshot s)
    {
        _cards.Children.Clear();
        Brush[] medal = [Gold, Silver, Bronze];
        var leader = s.Top.FirstOrDefault();
        for (int i = 0; i < s.Top.Count; i++)
        {
            var t = s.Top[i];
            s.Gaps.TryGetValue(t.Athlete.Id, out var gap);
            var card = new Border
            {
                Background = Theme.DarkBrush("PanelBrush"), BorderBrush = medal[i], BorderThickness = new Thickness(3, 3, 3, 3), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 10), Tag = "track:card:" + (i + 1), Cursor = Cursors.Hand,
            };
            var st = new StackPanel();
            var head = new DockPanel();
            head.Children.Add(new TextBlock { Text = (i + 1).ToString(CultureInfo.InvariantCulture), FontSize = 34, FontWeight = FontWeights.Bold, Foreground = medal[i], Margin = new Thickness(0, 0, 12, 0) });
            var who = new StackPanel();
            who.Children.Add(new TextBlock { Text = t.Athlete.Name, FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Theme.DarkBrush("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            who.Children.Add(new TextBlock { Text = $"#{t.Athlete.Bib}  {t.Athlete.Country}" + (t.RealRank is { } rr ? $"  ·  gerçek nokta sırası {rr}" : ""), FontSize = 13, Foreground = Theme.DarkBrush("MutedBrush") });
            head.Children.Add(who);
            st.Children.Add(head);
            if (t.Note.Length > 0) st.Children.Add(new TextBlock { Text = t.Note, Foreground = Theme.DarkBrush("AmberBrush"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) });
            var grid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 4, 0, 0) };
            void Row(string k, string v, Brush? b = null)
            {
                var cell = new StackPanel { Margin = new Thickness(0, 3, 8, 3) };
                cell.Children.Add(new TextBlock { Text = k, FontSize = 11, Foreground = Theme.DarkBrush("MutedBrush") });
                cell.Children.Add(new TextBlock { Text = v, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = b ?? Theme.DarkBrush("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
                grid.Children.Add(cell);
            }
            Row(t.Finished ? "Durum" : "Tahmini konum", t.Finished ? "FINISH (gerçek)" : $"{t.Meters / 1000:0.00} km");
            Row("Tahmini hız", t.SpeedMs > 0 ? $"{t.SpeedMs * 3.6:0.0} km/sa" : "—");
            Row("Ortalama pace", t.PaceSecondsPerKm is { } p ? Pace(p) + " /km" : "—");
            Row("Son gerçek nokta", t.LastPass is { } lp ? $"{PointName(s.Race, lp)} · {Deg(t.LastPassSeconds)}" : "—");
            Row("Son gerçek etap", LastSplit(t) ?? "—");
            Row(t.NextPointName is null ? "Sonraki nokta" : "→ " + t.NextPointName, t.SecondsToNext is { } n ? "~" + Deg(n) : "—");
            Row("Finişe kalan", t.Finished ? "—" : t.RemainingSeconds is { } rem ? "~" + Deg(rem) : "—");
            Row("Tahmini bitiriş", t.Finished ? Deg((t.Athlete.FinishTime!.Value - t.Athlete.OfficialStart!.Value).TotalSeconds) : t.PredictedFinishSeconds is { } pf ? "~" + Deg(pf) : "—");
            if (leader is not null && i > 0)
            {
                double dm = leader.Meters - t.Meters;
                Row("Lidere fark", t.Finished || leader.Finished ? GapFinish(leader, t) : $"{dm:0} m · ~{(t.SpeedMs > 0 ? Deg(dm / t.SpeedMs) : "—")}");
            }
            else
            {
                Row("Lidere fark", "LİDER");
            }
            Row("WR farkı (anlık)", gap?.WrMeters is { } wm ? Signed(wm, gap.WrSeconds) : "—", Color(gap?.WrMeters));
            Row("CR farkı (anlık)", gap?.CrMeters is { } cm ? Signed(cm, gap.CrSeconds) : "—", Color(gap?.CrMeters));
            Row("Bitiriş − WR", gap?.FinishVsWr is { } fw ? SignedSec(fw) : "—", ColorFinish(gap?.FinishVsWr));
            Row("Bitiriş − CR", gap?.FinishVsCr is { } fc ? SignedSec(fc) : "—", ColorFinish(gap?.FinishVsCr));
            st.Children.Add(grid);
            card.Child = st;
            var state = t;
            card.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2) ShowDetail(state);
            };
            _cards.Children.Add(card);
        }
        if (s.Top.Count == 0)
        {
            _cards.Children.Add(new TextBlock { Text = s.Message.Length > 0 ? s.Message : "Henüz gerçek geçiş yok.", FontSize = 16, TextWrapping = TextWrapping.Wrap, Foreground = Theme.DarkBrush("MutedBrush"), Margin = new Thickness(4) });
        }
    }

    private static string GapFinish(TrackState leader, TrackState t)
    {
        if (leader.Finished && t.Finished) return "+" + Deg((t.Athlete.FinishTime!.Value - leader.Athlete.FinishTime!.Value).TotalSeconds);
        return $"{leader.Meters - t.Meters:0} m";
    }

    private static string? LastSplit(TrackState t)
    {
        var start = t.Athlete.OfficialStart!.Value;
        var ps = t.Athlete.Passes.Where(p => p.Time > start).OrderBy(p => p.Meters).ToList();
        if (ps.Count == 0) return null;
        var last = ps[^1];
        var prev = ps.Count > 1 ? ps[^2] : null;
        double sec = (last.Time - (prev?.Time ?? start)).TotalSeconds;
        double m = last.Meters - (prev?.Meters ?? 0);
        return m > 0 && sec > 0 ? $"{Deg(sec)} ({Pace(sec / (m / 1000))}/km)" : Deg(sec);
    }

    private static string PointName(TrackRace race, TrackPass p) =>
        race.Points.FirstOrDefault(x => x.Index == p.Slot)?.Name is { } n ? (p.Meters >= race.Meters ? "FINISH" : n) : $"{p.Meters / 1000:0.0} km";

    private string Tip(TrackState t, int rank) =>
        $"{rank}. {t.Athlete.Name} (#{t.Athlete.Bib}, {t.Athlete.Country})\nTahmini konum: {t.Meters / 1000:0.00} km (tahmin — GPS / chip değil)\n" +
        $"Son gerçek geçiş: {(t.LastPass is { } lp ? $"{lp.Meters / 1000:0.0} km, {Deg(t.LastPassSeconds)}" : "yok")}\n" +
        $"Güvenilirlik: {t.Confidence switch { TrackConfidence.Good => "iyi", TrackConfidence.Reduced => "düşük", TrackConfidence.Stale => "veri yok", _ => "yalnızca geçmiş" }}" +
        (t.Note.Length > 0 ? "\n" + t.Note : "") + "\nÇift tıklayın: etap analizi";

    private static string RecordLabel(RecordState r) => $"{r.Runner.Record.Holder}{(r.AtFinish ? "  FINISH" : $"  {r.Meters / 1000:0.00} km")}";

    private static string RecordTip(RecordState r) =>
        $"{(r.Runner.Record.Kind == RecordScope.World ? "Dünya rekoru" : "Parkur rekoru")}: {r.Runner.Record.Holder} ({r.Runner.Record.Country}) {Deg(r.Runner.Record.Seconds)}\n" +
        $"Kaynak: {r.Runner.Record.Source}\n" + (r.Runner.Modeled ? "Gerçek ara geçiş yok — ortalama rekor temposuyla modellenmiş." : "Rekor sahibinin gerçek ara geçişleriyle.") +
        "\nSanal koşucu: sıralamaya girmez.";

    private static string RecordText(RecordState? r)
    {
        if (r is null) return "Tanımlı değil — Rekor Ayarları";
        var rec = r.Runner.Record;
        string verified = rec.Verified ? $"kontrol: {rec.VerifiedOn}" : "güncelliği DOĞRULANMADI";
        return $"{Deg(rec.Seconds)}  {rec.Holder} ({rec.Country}) {rec.Date}\npace {Pace(rec.PaceSecondsPerKm)}/km · {rec.AverageSpeed * 3.6:0.0} km/sa · " +
               $"{(r.Runner.Modeled ? "modellenmiş tempo" : "gerçek ara geçişler")} · {verified}\nKaynak: {rec.Source}";
    }

    // ---------- yardımcılar ----------
    internal static string Deg(double? seconds) => seconds is { } s ? RaceDegree.Text(TimeSpan.FromSeconds(Math.Round(Math.Max(0, s)))) : "—";
    internal static string Pace(double secPerKm) => secPerKm > 0 && secPerKm < 3600 ? $"{(int)(secPerKm / 60)}:{(int)(secPerKm % 60):00}" : "—";
    private static string SignedSec(double s) => (s < 0 ? "−" : "+") + Deg(Math.Abs(s));
    private static string Signed(double m, double? s) => $"{(m >= 0 ? "+" : "−")}{Math.Abs(m):0} m" + (s is { } x ? $" · {(x <= 0 ? "−" : "+")}{Deg(Math.Abs(x))}" : "");
    private static Brush Color(double? metersAhead) => metersAhead is null ? Theme.DarkBrush("TextBrush") : metersAhead >= 0 ? Theme.DarkBrush("GreenBrush") : Theme.DarkBrush("RedBrush");
    private static Brush ColorFinish(double? diff) => diff is null ? Theme.DarkBrush("TextBrush") : diff < 0 ? Theme.DarkBrush("GreenBrush") : Theme.DarkBrush("RedBrush");

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    private static TextBlock Big(double size, bool bold) => new()
    {
        FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.SemiBold, Foreground = Theme.DarkBrush("TextBrush"), TextWrapping = TextWrapping.Wrap,
        FontFamily = size > 30 ? new FontFamily("Consolas") : new FontFamily("Segoe UI"),
    };

    private static TextBlock Small() => new() { FontSize = 12.5, Foreground = Theme.DarkBrush("MutedBrush"), TextWrapping = TextWrapping.Wrap };

    private static TextBlock Label(string s) => new() { Text = s, Margin = new Thickness(10, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.DarkBrush("MutedBrush") };

    private static Border Panel(UIElement child) => new()
    {
        Background = Theme.DarkBrush("PanelBrush"), BorderBrush = Theme.DarkBrush("BorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
        Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 10, 0), Child = child,
    };

    private static StackPanel RecordBox(string title, Brush color, TextBlock text)
    {
        var st = new StackPanel();
        st.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.Bold, Foreground = color });
        st.Children.Add(text);
        return st;
    }

    private Button Tool(string text, string tag, Action click)
    {
        var b = new Button { Content = text, Tag = tag, Margin = new Thickness(6, 0, 0, 4), Padding = new Thickness(10, 4, 10, 4) };
        b.Click += (_, _) =>
        {
            try
            {
                click();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or System.Xml.XmlException or UnauthorizedAccessException or ArgumentException)
            {
                Vm.Log.Warn("Parkur Takibi: " + text + " yapılamadı.", ex.Message);
                ThemedMessage.Show(this, "Parkur Takibi", ex.Message, error: true);
            }
        };
        return b;
    }

    // ---------- yeniden oynatma ----------
    /// <summary>
    /// Revizyon 86: Canlı Yarış / Geçmiş Yarış modu. Geçmiş modda kaynak varsayılan olarak açık yarıştır; kronometre seçili mesafenin resmi
    /// START'ında (00:00:00) bekler. Oynatma yalnızca okur — gerçek kayıt, resmi derece, ham okuma ve merkezi sunucu etkilenmez.
    /// </summary>
    private void SetMode(bool history)
    {
        if (history != _replay)
        {
            _replay = history;
            _player.Pause();
            _cutCache = null;
            if (history)
            {
                FillSources();
                LoadPlayer();
            }
            else
            {
                _replayData = null;
                _replayKey = null;
                _replayName = null;
                if (Rt is { } rt) FillRaces(rt.TrackingSnapshot(force: true));
            }
            Recompute(true);
        }
        UpdateReplayUi();
    }

    /// <summary>Seçili mesafeyi oynatıcıya yükler: saat resmi START'ta, oynatma durur.</summary>
    private void LoadPlayer()
    {
        _player.Load(ReplayRange());
        _cutCache = null;
        UpdateReplayUi();
    }

    private void PlayerAction(Action action)
    {
        action();
        _cutCache = null;
        UpdateReplayUi();
        Recompute(false);
    }

    /// <summary>Tanılama / test: Geçmiş Yarış moduna geçer ve saati ayarlar (gerçek düğmelerle aynı yol).</summary>
    public void ReplayAt(DateTime clock)
    {
        SetMode(true);
        _player.SeekTo(clock);
        _cutCache = null;
        UpdateReplayUi();
        Recompute(false);
    }

    private void UpdateReplayUi()
    {
        _banner.Visibility = _replay ? Visibility.Visible : Visibility.Collapsed;
        _replayBar.Visibility = _replay ? Visibility.Visible : Visibility.Collapsed;
        MarkMode(_liveButton, !_replay);
        MarkMode(_historyButton, _replay);
        if (!_replay) return;
        _sliderSync = true;
        _slider.Value = _player.Fraction;
        _sliderSync = false;
        _slider.IsEnabled = _player.HasRange;
        _playButton.IsEnabled = _player.HasRange && !_player.Playing;
        _pauseButton.IsEnabled = _player.Playing;
        _stopButton.IsEnabled = _player.HasRange;
        _restartButton.IsEnabled = _player.HasRange;
        _elapsedText.Text = _player.HasRange
            ? $"{RaceDegree.Text(TimeSpan.FromSeconds(Math.Floor(_player.Elapsed.TotalSeconds)))} / {RaceDegree.Text(TimeSpan.FromSeconds(Math.Ceiling(_player.Length.TotalSeconds)))}"
            : "--:--:--";
        string state = _player.Playing ? $"oynatılıyor {_player.Speed}x" : _player.AtEnd ? "bitti" : _player.Elapsed == TimeSpan.Zero ? "START'ta bekliyor" : "duraklatıldı";
        _replayText.Text = _player.HasRange
            ? $"{_replayName ?? Rt?.Name} · resmi START {_player.From:HH:mm:ss} · saat {_player.Clock:HH:mm:ss} · {state}"
            : "Bu mesafeye resmi START verilmemiş — oynatılacak kayıt yok.";
    }

    private static void MarkMode(Button b, bool active)
    {
        if (active)
        {
            b.Background = Theme.DarkBrush("AccentBrush");
            b.Foreground = Brushes.Black;
        }
        else
        {
            b.ClearValue(BackgroundProperty);
            b.ClearValue(ForegroundProperty);
        }
    }

    /// <summary>Kaynak listesi: açık yarış + arşiv klasörlerindeki yarışlar (geçici kopyadan okunur).</summary>
    private void FillSources()
    {
        _sourceSync = true;
        _sourceBox.Items.Clear();
        if (Rt is { } rt) _sourceBox.Items.Add(new ComboBoxItem { Content = "Açık yarış: " + rt.Name, Tag = "" });
        string? open = Rt is { } r2 ? FolderKey(r2) : null;
        foreach (var f in HistoryAnalysis.FindRaces(History(Vm).Roots()))
        {
            if (Path.GetFullPath(f).TrimEnd('\\').ToUpperInvariant() == open) continue;
            _sourceBox.Items.Add(new ComboBoxItem { Content = "Arşiv: " + Path.GetFileName(f), Tag = f });
        }
        _sourceBox.SelectedIndex = _sourceBox.Items.Count > 0 ? 0 : -1;
        _sourceSync = false;
    }

    private void OnSourceChanged()
    {
        if (_sourceSync || !_replay || (_sourceBox.SelectedItem as ComboBoxItem)?.Tag is not string tag) return;
        _player.Pause();
        if (tag.Length == 0)
        {
            _replayData = null;
            _replayKey = null;
            _replayName = null;
            if (Rt is { } rt) FillRaces(rt.TrackingSnapshot(force: true));
            LoadPlayer();
            Recompute(true);
            return;
        }
        StatusText.Text = "Arşiv yarışı geçici kopyadan açılıyor…";
        _ = LoadArchiveAsync(tag);
    }

    /// <summary>Tanılama / test: kaynağı arşiv klasörü olarak seçer (gerçek seçimle aynı yol).</summary>
    public Task SelectArchiveAsync(string folder) => LoadArchiveAsync(folder);

    private async Task LoadArchiveAsync(string folder)
    {
        try
        {
            var (data, key) = await History(Vm).LoadArchiveRaceAsync(folder);
            _replayData = data;
            _replayKey = key;
            _replayName = data.EventName;
            _cutCache = null;
            FillRaces(data);
            LoadPlayer();
            StatusText.Text = $"{data.EventName}: yeniden oynatma hazır (bu yarış geçmiş analiz modelinden çıkarıldı).";
            Recompute(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException or Timing.Storage.RaceLockedException)
        {
            Vm.Log.Warn("Parkur Takibi: arşiv yarışı açılamadı.", ex.Message);
            ThemedMessage.Show(this, "Parkur Takibi", "Yarış açılamadı: " + ex.Message, error: true);
        }
    }

    // ---------- GPX ----------
    private void LoadGpx()
    {
        if (Rt is not { } rt || RaceId < 0) return;
        if (_replay && _replayData is not null)
        {
            ThemedMessage.Show(this, "Parkur Takibi", "GPX açık yarışın mesafesine yüklenir. Arşiv oynatmasından çıkıp canlı takipte yükleyin.");
            return;
        }
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "GPX parkur (*.gpx)|*.gpx", Title = "Mesafe için GPX dosyası" };
        if (dlg.ShowDialog(this) != true) return;
        var fit = rt.SaveCourseGpx(RaceId, dlg.FileName);
        _courseKey = (-1, false, null);
        ThemedMessage.Show(this, "GPX yüklendi", fit.Text + (fit.Suspicious ? "\n\nUYARI: uzunluk farkı çok büyük — dosyanın bu mesafeye ait olduğunu kontrol edin. Resmi kontrol noktası metreleri esas alınır." : fit.Warning ? "\n\nUzunluk farkı %3'ten büyük; resmi metreler esas alınır, GPX ölçeklenir." : ""), error: fit.Suspicious);
        Recompute(true);
    }

    // ---------- geçmiş analizi ----------
    private void ShowHistory()
    {
        var hist = History(Vm);
        var dlg = new FormDialog("Geçmiş Yarış Analizi", this, 640, "Analizi Başlat");
        dlg.AddNote("Arşiv klasörlerindeki YBT yarışları GEÇİCİ KOPYADAN okunur; kaynak dosyalara yazılmaz. Yalnızca gerçek chip geçişleri kullanılır (elle / tahmini geçiş hariç). Sporcular yarışlar arasında kimlikle eşleştirilmez; benzer seviyedeki sporcuların tempo dağılımı kullanılır.");
        var roots = dlg.AddText("Arşiv klasörleri (her satıra bir klasör)", string.Join(Environment.NewLine, hist.Roots()));
        roots.AcceptsReturn = true;
        roots.MinHeight = 70;
        roots.Tag = "track:roots";
        if (hist.Analysis is { } a)
        {
            dlg.AddNote($"Son analiz: {a.CreatedUtc.ToLocalTime():dd.MM.yyyy HH:mm} — {a.RaceCount} yarış, {a.RunnerCount} gerçek geçişli bitiren.");
            if (a.Backtest is { } bt)
            {
                var rows = bt.Scores.Select(s => new
                {
                    Yontem = TrackingBacktest.Name(s.Method) + (s.Method == bt.Best ? "  ✔" : ""),
                    Ortalama = Deg(s.MeanAbsError), En = Deg(s.MaxAbsError), Finis = Deg(s.FinishMeanAbsError),
                    Ilk3 = s.Top3Checks > 0 ? $"{s.Top3SetAccuracy:P0} / {s.Top3OrderAccuracy:P0}" : "—", Tahmin = s.Predictions,
                }).ToList();
                dlg.AddNote(bt.Note + " (Hatalar kontrol noktalarına varış süresidir; iki reader arası gerçek konum GPS olmadan ölçülemez.)");
                dlg.AddElement(FormDialog.MakeGrid(rows, ("Yöntem", "Yontem", double.NaN, false), ("Ort. hata", "Ortalama", 80, true), ("En büyük", "En", 80, true),
                    ("Finiş hata", "Finis", 80, true), ("İlk 3 küme / sıra", "Ilk3", 110, true), ("Tahmin", "Tahmin", 70, true)));
            }
        }
        if (hist.Busy) dlg.AddNote("Analiz sürüyor: " + hist.Status);
        if (dlg.ShowDialog() != true) return;
        hist.SaveRoots(roots.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var skip = Rt is { } rt && FolderKey(rt) is { } k ? new HashSet<string> { k } : null;   // açık (canlı) yarış okunmaz
        _ = hist.AnalyzeAsync(skip);
        StatusText.Text = "Geçmiş yarış analizi arka planda başladı…";
    }

    // ---------- rekor ayarları ----------
    private void ShowRecordSettings()
    {
        if (Rt is not { } rt) return;
        var race = (_last?.Race) ?? rt.TrackingSnapshot().Races.FirstOrDefault(r => r.Id == RaceId);
        if (race is null) return;
        var gender = Gender;
        RecordSettingsDialog.Show(this, rt, Vm.Paths.Root, race, gender, History(Vm).Analysis, Vm.Log);
        RecordStore.InvalidateWorldCache();
        Recompute(false);
    }

    // ---------- etap analizi ----------
    private void ShowDetail(TrackState t)
    {
        if (_last is not { } s) return;
        var start = t.Athlete.OfficialStart!.Value;
        var rows = new List<object>();
        double prevM = 0, prevS = 0;
        foreach (var p in s.Race.Points.Where(p => p.Role != PointKind.Start).OrderBy(p => p.Meters))
        {
            double m = p.Meters <= 0 && p.Role == PointKind.Finish ? s.Race.Meters : p.Meters;
            var real = t.Athlete.Passes.Where(x => Math.Abs(x.Meters - m) < 0.5 && x.Time > start).OrderBy(x => x.Time).FirstOrDefault();
            if (real is not null)
            {
                double sec = (real.Time - start).TotalSeconds;
                double dm = m - prevM, ds = sec - prevS;
                rows.Add(new { Nokta = p.Name, Km = (m / 1000).ToString("0.000", CultureInfo.InvariantCulture), Gecis = Deg(sec), Etap = Deg(ds), Pace = dm > 0 && ds > 0 ? Pace(ds / (dm / 1000)) : "—", Hiz = dm > 0 && ds > 0 ? $"{dm / ds * 3.6:0.0}" : "—", Kaynak = "Gerçek chip" });
                (prevM, prevS) = (m, sec);
            }
            else
            {
                rows.Add(new { Nokta = p.Name, Km = (m / 1000).ToString("0.000", CultureInfo.InvariantCulture), Gecis = "—", Etap = "—", Pace = "—", Hiz = "—", Kaynak = t.Finished ? "geçiş yok" : "bekleniyor" });
            }
        }
        var dlg = new FormDialog($"Etap analizi — {t.Athlete.Bib} {t.Athlete.Name}", this, 760, showCancel: false);
        dlg.AddNote("Yalnızca gerçek chip geçişleri (elle girilen / tahmini dereceler bu analize girmez). Tahmini konum ve varışlar kaydedilmez.");
        dlg.AddElement(FormDialog.MakeGrid(rows, ("Nokta", "Nokta", double.NaN, false), ("Km", "Km", 70, true), ("Geçiş", "Gecis", 80, true), ("Etap", "Etap", 80, true),
            ("Pace /km", "Pace", 70, true), ("km/sa", "Hiz", 60, true), ("Kaynak", "Kaynak", 100, false)));
        if (t.PredictedFinishSeconds is { } pf && !t.Finished) dlg.AddNote($"Tahmini bitiriş: ~{Deg(pf)} (yöntem: {TrackingBacktest.Name(s.Method)}; tahmin, resmi sonuç değildir).");
        dlg.ShowDialog();
    }
}
