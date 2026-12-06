using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>Canlı Geçişler satırı. Sıralama ve durum, sonuç motorundan saniyede bir tazelenir.</summary>
public sealed class LivePassRow(LivePass pass) : ObservableObject
{
    private string _rank = "";
    private string _status = "";
    private bool _isNew;

    public LivePass Pass { get; } = pass;
    public string Bib => Pass.Bib;
    public string Name => Pass.Name;
    public string Chip => Pass.ChipId;
    public string Race => Pass.RaceName;
    public string Category => Pass.Category;
    public string Point => Pass.PointName + (Pass.Manual ? " (M)" : "");
    public string PassClock => TimeFormat.ShowClock(Pass.PassTime);
    public string Gun => Pass.GunTime is null ? "—" : TimeFormat.Gun(Pass.GunTime);
    /// <summary>Start matı okuması yoksa "—" (Revizyon 09: Gun Time'a eşitlenmez).</summary>
    public string MatTime => Pass.MatTime is null ? "—" : TimeFormat.Mat(Pass.MatTime);
    public bool IsFinish => Pass.IsValidFinish;
    public string Rank { get => _rank; set => Set(ref _rank, value); }
    public string Status { get => _status; set => Set(ref _status, value); }
    public bool IsNew { get => _isNew; set => Set(ref _isNew, value); }
    public DateTime NewUntilUtc { get; set; }
    /// <summary>Ekrana eklenme sırası (büyük = daha yeni).</summary>
    public long Order { get; init; }
}

/// <summary>Koşu Listesi satırı: yarışın kayıt listesindeki bir kayıt (Tag List chip'i ve varsa sporcu bilgisi).</summary>
public sealed class RunListRow(Athlete a, string race) : ObservableObject
{
    private string _status = "", _gun = "", _mat = "", _rank = "";

    public Athlete A { get; } = a;
    public string Bib => A.Bib.Length > 0 ? A.Bib : "—";
    /// <summary>Chip ID arka planda saklanır; koşu listesinde sütun olarak gösterilmez (aramada kullanılabilir).</summary>
    public string Chip => A.ChipId.Length > 0 ? A.ChipId : "—";
    /// <summary>Sporcu bilgisi yüklenmemişse uydurulmaz: "Kayıtsız".</summary>
    public string Name => A.DisplayName;
    public string Gender => A.Gender;
    public string Category => A.AgeCategory;
    public string Race { get; } = a.IsUnregistered ? "" : race;
    public string Club => A.Club;
    public string Country => A.Country;
    public bool NoInfo => A.IsUnregistered;
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string Gun { get => _gun; private set => Set(ref _gun, value); }
    public string MatTime { get => _mat; private set => Set(ref _mat, value); }
    public string Rank { get => _rank; private set => Set(ref _rank, value); }

    public void Update(AthleteResult? r)
    {
        if (r is null) return;
        Status = r.Status switch
        {
            AthleteStatus.Finished => "FINISHED",
            AthleteStatus.Started => "Yarışta",
            AthleteStatus.Dns => "DNS",
            AthleteStatus.Dnf => "DNF",
            AthleteStatus.Dsq => "DSQ",
            _ => "Kayıtlı",
        };
        Gun = TimeFormat.Gun(r.GunTime);
        MatTime = TimeFormat.Mat(r.MatTime);
        Rank = r.OverallRank?.ToString(CultureInfo.InvariantCulture) ?? "";
    }
}

/// <summary>
/// Canlı Geçişler — bağımsız pencere (ikinci monitörde açık kalabilir).
/// Sekmeler: Koşu Listesi (yarışın tüm kayıtları), Canlı Geçişler (yalnızca gerçekleşen chip geçişleri), Bilinmeyen Chipler.
///  • Satırlar geçiş başınadır: aynı geçişin tekrar eden ham okumaları yeni satır üretmez (ham okumalar saklanır).
///  • FINISHED yalnızca sonuç motorunun kabul ettiği geçerli finish için gösterilir; sıralama hemen görünür.
///  • Gun Time = geçiş − resmi start; Mat Time = geçiş − sporcunun start matı geçişi. Start matı yoksa Mat Time boş (Revizyon 09).
///  • Tablolar Excel benzeri görünümdedir (ince ızgara çizgileri, kalın başlık, turuncu seçili satır).
///  • En yeni geçiş en üsttedir; yeni finish satırları birkaç saniye vurgulanır.
/// </summary>
public sealed class LivePassesWindow : OpsWindow
{
    private const int MaxRows = 2000;
    private static readonly TimeSpan HighlightFor = TimeSpan.FromSeconds(6);

    private readonly ObservableCollection<LivePassRow> _rows = [];
    private readonly ListCollectionView _view;
    private readonly DataGrid _grid = NewGrid();
    private readonly ConcurrentQueue<int> _changed = new();
    private readonly ComboBox _race = new() { MinWidth = 180, Margin = new Thickness(6, 0, 12, 4), VerticalAlignment = VerticalAlignment.Center };
    private readonly List<Button> _filters = [];
    private readonly TextBlock _counts = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Brush("MutedBrush"), Margin = new Thickness(4, 0, 0, 4) };
    private LivePassTracker? _tracker;
    private Action<IReadOnlyList<AthleteResult>>? _handler;
    private string _filter = "all";
    private int _raceFilter;
    private string _raceSignature = "";
    private DateTime _lastRankRefresh;
    private long _order;

    // Koşu Listesi ve Bilinmeyen Chipler
    private readonly TabControl _tabs = new();
    private List<RunListRow> _runRows = [];
    private ListCollectionView _runView;
    private readonly Dictionary<int, RunListRow> _runById = [];
    private readonly DataGrid _runGrid = NewGrid();
    private readonly TextBox _runSearch = new() { Width = 220, Margin = new Thickness(6, 0, 12, 4), VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _runRace = new() { MinWidth = 160, Margin = new Thickness(6, 0, 12, 4), VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _runNoInfo = new() { Content = "Yalnızca Kayıtsız olanlar", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 4) };
    private readonly TextBlock _runCounts = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Brush("MutedBrush"), Margin = new Thickness(4, 0, 0, 4) };
    private readonly ConcurrentQueue<int> _runChanged = new();
    private readonly DataGrid _unknownGrid = NewGrid();
    private readonly TextBlock _unknownInfo = new() { TextWrapping = TextWrapping.Wrap, Foreground = Theme.Brush("MutedBrush"), Margin = new Thickness(0, 0, 0, 6) };
    private Action? _structureHandler;
    private volatile bool _structureDirty;
    private DateTime _lastUnknownRefresh;
    private int _runRaceFilter;

    public LivePassesWindow(MainWindow main)
        : base(main, L("Canlı Geçişler", "Live Passings"), 1500, 820, TimeSpan.FromMilliseconds(250))
    {
        _view = new ListCollectionView(_rows) { Filter = o => Matches((LivePassRow)o) };
        _grid.ItemsSource = _view;
        _grid.RowHeight = 26;
        _grid.CanUserSortColumns = false; // en yeni geçiş her zaman en üstte
        _grid.Columns.Add(TextColumn("BIB", "Bib", 70, mono: true));
        _grid.Columns.Add(TextColumn(L("AD SOYAD", "NAME"), "Name", 200));
        _grid.Columns.Add(TextColumn("CHIP ID", "Chip", 130, mono: true));
        _grid.Columns.Add(TextColumn(L("YARIŞ MESAFESİ", "RACE DISTANCE"), "Race", 130));
        _grid.Columns.Add(TextColumn(L("KATEGORİ", "CATEGORY"), "Category", 100));
        _grid.Columns.Add(TextColumn(L("GEÇİŞ NOKTASI", "TIMING POINT"), "Point", 120));
        _grid.Columns.Add(TimeColumn(L("GEÇİŞ SAATİ", "PASS TIME"), "PassClock", 120));
        var gun = TimeColumn("GUN TIME", "Gun", 110);
        gun.HeaderStyle = TipHeader(L("Gun Time = geçiş − yarış grubunun resmi start zamanı. Resmi start yoksa boş.", "Gun Time = pass − official start of the race group. Blank without an official start."));
        _grid.Columns.Add(gun);
        var mat = TimeColumn("MAT TIME", "MatTime", 110);
        mat.HeaderStyle = TipHeader(L("Mat Time = geçiş − sporcunun kendi start matı geçişi. Start matı okuması yoksa boş.", "Mat Time = pass − the athlete's own start mat crossing. Blank without a start mat read."));
        _grid.Columns.Add(mat);
        _grid.Columns.Add(TextColumn(L("SIRALAMA", "RANK"), "Rank", 80, mono: true));
        _grid.Columns.Add(TextColumn(L("YARIŞ DURUMU", "RACE STATUS"), "Status", double.NaN));
        _grid.AlternationCount = 2;
        _grid.RowStyle = BuildRowStyle();
        GridLook.Apply(_grid);

        var toolbar = new WrapPanel();
        foreach (var (key, text) in new[]
                 {
                     ("all", L("Tüm Geçişler", "All Passings")), ("start", "Start"), ("finish", "Finish"), ("check", L("Kontrol Noktaları", "Checkpoints")),
                 })
        {
            var b = new Button { Content = text, Tag = key, Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(14, 5, 14, 5), MinWidth = 90 };
            if (key == "all") b.Style = (Style)FindResource("PrimaryButton");
            b.Click += (_, _) =>
            {
                _filter = key;
                foreach (var f in _filters) f.Style = ReferenceEquals(f, b) ? (Style)FindResource("PrimaryButton") : (Style)FindResource(typeof(Button));
                _view.Refresh();
                UpdateCounts();
            };
            _filters.Add(b);
            toolbar.Children.Add(b);
        }
        toolbar.Children.Add(new TextBlock { Text = L("Yarış / Mesafe:", "Race / Distance:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 4) });
        _race.SelectionChanged += (_, _) =>
        {
            _raceFilter = _race.SelectedValue is int id ? id : 0;
            _view.Refresh();
            UpdateCounts();
        };
        toolbar.Children.Add(_race);
        toolbar.Children.Add(_counts);
        var passesPanel = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        passesPanel.Children.Add(toolbar);
        passesPanel.Children.Add(_grid);

        // Koşu Listesi: yarışın tüm kayıtları (Tag List chipleri + sporcu bilgileri). Tag List yüklemesi geçiş sayılmaz.
        _runView = new ListCollectionView(_runRows) { Filter = o => RunMatches((RunListRow)o) };
        _runGrid.ItemsSource = _runView;
        _runGrid.Columns.Add(TextColumn("BIB", "Bib", 70, mono: true));
        _runGrid.Columns.Add(TextColumn(L("AD SOYAD", "NAME"), "Name", 210));
        _runGrid.Columns.Add(TextColumn(L("CİNS.", "SEX"), "Gender", 56));
        _runGrid.Columns.Add(TextColumn(L("KATEGORİ", "CATEGORY"), "Category", 100));
        _runGrid.Columns.Add(TextColumn(L("YARIŞ MESAFESİ", "RACE DISTANCE"), "Race", 130));
        _runGrid.Columns.Add(TextColumn(L("KULÜP", "CLUB"), "Club", 150));
        _runGrid.Columns.Add(TextColumn(L("ÜLKE", "COUNTRY"), "Country", 60));
        _runGrid.Columns.Add(TextColumn(L("DURUM", "STATUS"), "Status", 90));
        _runGrid.Columns.Add(TimeColumn("GUN TIME", "Gun", 110));
        _runGrid.Columns.Add(TimeColumn("MAT TIME", "MatTime", 110));
        _runGrid.Columns.Add(TextColumn(L("SIRA", "RANK"), "Rank", double.NaN, mono: true));
        // Koyu tema: satır zemini açıkça verilir (Canlı Geçişler tablosuyla aynı); bilgisi olmayan kayıtlar soluk yazılır.
        var noInfoStyle = new Style(typeof(DataGridRow));
        noInfoStyle.Setters.Add(new Setter(BackgroundProperty, Theme.Brush("PanelBrush")));
        noInfoStyle.Setters.Add(new Setter(ForegroundProperty, Theme.Brush("TextBrush")));
        var runAlt = new Trigger { Property = ItemsControl.AlternationIndexProperty, Value = 1 };
        runAlt.Setters.Add(new Setter(BackgroundProperty, Theme.Brush("RowAltBrush")));
        noInfoStyle.Triggers.Add(runAlt);
        var noInfo = new DataTrigger { Binding = new Binding(nameof(RunListRow.NoInfo)), Value = true };
        noInfo.Setters.Add(new Setter(ForegroundProperty, Theme.Brush("MutedBrush")));
        noInfoStyle.Triggers.Add(noInfo);
        _runGrid.AlternationCount = 2;
        _runGrid.RowHeight = 24;
        _runGrid.RowStyle = noInfoStyle;
        GridLook.Apply(_runGrid);
        var runBar = new WrapPanel();
        runBar.Children.Add(new TextBlock { Text = L("Ara (bib / ad / chip):", "Search (bib / name / chip):"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) });
        runBar.Children.Add(_runSearch);
        runBar.Children.Add(new TextBlock { Text = L("Mesafe:", "Distance:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) });
        runBar.Children.Add(_runRace);
        runBar.Children.Add(_runNoInfo);
        runBar.Children.Add(_runCounts);
        _runSearch.TextChanged += (_, _) => RefreshRunView();
        _runNoInfo.Checked += (_, _) => RefreshRunView();
        _runNoInfo.Unchecked += (_, _) => RefreshRunView();
        _runRace.SelectionChanged += (_, _) =>
        {
            _runRaceFilter = _runRace.SelectedValue is int id ? id : 0;
            RefreshRunView();
        };
        var runPanel = new DockPanel();
        DockPanel.SetDock(runBar, Dock.Top);
        runPanel.Children.Add(runBar);
        runPanel.Children.Add(_runGrid);

        // Bilinmeyen Chipler: yarış listesinde olmayan chiplerin okumaları (ham kayıtlar saklanır).
        _unknownGrid.Columns.Add(TextColumn("CHIP ID", "TagId", 140, mono: true));
        _unknownGrid.Columns.Add(TextColumn(L("İLK GÖRÜLME", "FIRST SEEN"), "First", 130, mono: true));
        _unknownGrid.Columns.Add(TextColumn(L("SON GÖRÜLME", "LAST SEEN"), "Last", 130, mono: true));
        _unknownGrid.Columns.Add(TextColumn(L("OKUMA", "READS"), "Count", 80, mono: true));
        _unknownGrid.Columns.Add(TextColumn(L("SON NOKTA", "LAST POINT"), "Point", double.NaN));
        var unknownStyle = new Style(typeof(DataGridRow));
        unknownStyle.Setters.Add(new Setter(BackgroundProperty, Theme.Brush("PanelBrush")));
        unknownStyle.Setters.Add(new Setter(ForegroundProperty, Theme.Brush("AmberBrush")));
        _unknownGrid.RowStyle = unknownStyle;
        _unknownGrid.RowHeight = 28;
        _unknownInfo.Text = L("Bu chipler yarışın koşu listesinde (Tag List / sporcu listesi) yok. Ham okumaları saklanır; eşleştirme sonradan düzeltilirse geçişler yeniden değerlendirilir.",
                              "These chips are not in the run list. Their raw reads are kept and re-evaluated when matching is corrected later.");
        var unknownPanel = new DockPanel();
        DockPanel.SetDock(_unknownInfo, Dock.Top);
        unknownPanel.Children.Add(_unknownInfo);
        unknownPanel.Children.Add(_unknownGrid);

        _tabs.Items.Add(new TabItem { Header = L("Koşu Listesi", "Run List"), Content = runPanel });
        _tabs.Items.Add(new TabItem { Header = L("Canlı Geçişler", "Live Passings"), Content = passesPanel });
        _tabs.Items.Add(new TabItem { Header = L("Bilinmeyen Chipler", "Unknown Chips"), Content = unknownPanel });
        _tabs.SelectedIndex = 1;
        SetLayout("", null, _tabs);
    }

    /// <summary>Gösterilecek sekme (0 Koşu Listesi, 1 Canlı Geçişler, 2 Bilinmeyen Chipler).</summary>
    internal void SelectTab(int index) => _tabs.SelectedIndex = index;

    /// <summary>Yalnızca tanılama: Koşu Listesi sütun başlıkları ve satırları; Canlı Geçişler satırları.</summary>
    internal IReadOnlyList<string> RunColumnHeadersForDiagnostics => [.. _runGrid.Columns.Select(c => c.Header?.ToString() ?? "")];

    internal IReadOnlyList<RunListRow> RunRowsForDiagnostics => _runRows;

    /// <summary>Yalnızca tanılama (Revizyon 14): yapı değişikliğinden (ör. parkur kaydı) sonra Koşu Listesi kaç kez yeniden kuruldu.</summary>
    internal int RunListRebuildsForDiagnostics { get; private set; }

    internal IReadOnlyList<LivePassRow> PassRowsForDiagnostics => _rows;

    private bool RunMatches(RunListRow row)
    {
        if (_runRaceFilter != 0 && row.A.RaceId != _runRaceFilter) return false;
        if (_runNoInfo.IsChecked == true && !row.NoInfo) return false;
        string q = _runSearch.Text.Trim();
        if (q.Length == 0) return true;
        return row.A.Bib.Contains(q, StringComparison.OrdinalIgnoreCase) || row.A.ChipId.Contains(q, StringComparison.OrdinalIgnoreCase)
               || row.A.FullName.Contains(q, StringComparison.CurrentCultureIgnoreCase);
    }

    private void RefreshRunView()
    {
        _runView.Refresh();
        int noInfo = _runRows.Count(r => r.NoInfo);
        int noChip = _runRows.Count(r => r.A.ChipId.Length == 0);
        _runCounts.Text = L($"Gösterilen: {_runView.Count:N0} · Toplam kayıt: {_runRows.Count:N0} · Kayıtsız: {noInfo:N0} · chipsiz: {noChip:N0}",
                            $"Shown: {_runView.Count:N0} · Total: {_runRows.Count:N0} · without athlete info: {noInfo:N0} · without chip: {noChip:N0}");
    }

    /// <summary>Koşu listesini sonuç motorundaki kayıtlardan yeniden kurar (Tag List / sporcu listesi değişince otomatik).</summary>
    private void RebuildRunList(EventRuntime rt)
    {
        _structureDirty = false;
        RunListRebuildsForDiagnostics++;
        var races = rt.Engine.Races.ToDictionary(r => r.Id, r => r.Name);
        var order = rt.Engine.Races.ToDictionary(r => r.Id, r => r.SortOrder);
        // Satırlar önce listede kurulur, görünüm bir kez bağlanır (25.000+ satırı tek tek eklemek görünümü her satırda
        // güncelliyor ve pencereyi saniyelerce donduruyordu — Revizyon 05). Kayıtsız satırlar mesafe boş olduğu için
        // sıralama kayıt mesafesine değil, göğüs numarasına göre yapılır (küçükten büyüğe).
        var rows = new List<RunListRow>(rt.Engine.AthleteCount);
        _runById.Clear();
        foreach (var a in rt.Engine.Athletes
                     .OrderBy(a => a.IsUnregistered ? int.MaxValue : order.GetValueOrDefault(a.RaceId, int.MaxValue))
                     .ThenBy(a => a.Bib.Length == 0)
                     .ThenBy(a => a.Bib, BibComparer.Instance)
                     .ThenBy(a => a.ChipId, StringComparer.OrdinalIgnoreCase))
        {
            var row = new RunListRow(a, races.GetValueOrDefault(a.RaceId, ""));
            row.Update(rt.Engine.GetResult(a.Id));
            rows.Add(row);
            _runById[a.Id] = row;
        }
        _runRows = rows;
        _runView = new ListCollectionView(_runRows) { Filter = o => RunMatches((RunListRow)o) };
        _runGrid.ItemsSource = _runView;
        var items = new List<KeyValuePair<string, int>> { new(L("Tüm mesafeler", "All distances"), 0) };
        items.AddRange(rt.Engine.Races.Select(r => new KeyValuePair<string, int>(r.Name, r.Id)));
        int keep = _runRaceFilter;
        _runRace.DisplayMemberPath = "Key";
        _runRace.SelectedValuePath = "Value";
        _runRace.ItemsSource = items;
        _runRace.SelectedValue = items.Any(i => i.Value == keep) ? keep : 0;
        RefreshRunView();
    }

    private void RefreshUnknown(EventRuntime rt)
    {
        _lastUnknownRefresh = DateTime.UtcNow;
        var points = rt.Engine.Points.ToDictionary(p => p.Id, p => p.Name);
        _unknownGrid.ItemsSource = rt.Engine.GetUnknownTags().Take(5000).Select(u => new
        {
            u.TagId, First = TimeFormat.ShowClock(u.First), Last = TimeFormat.ShowClock(u.Last), u.Count, Point = points.GetValueOrDefault(u.LastPointId, "—"),
        }).ToList();
        if (_tabs.Items[2] is TabItem tab) tab.Header = L($"Bilinmeyen Chipler ({rt.Engine.UnknownTagCount:N0})", $"Unknown Chips ({rt.Engine.UnknownTagCount:N0})");
    }

    /// <summary>Tanılama: koşu listesinin sonuç motoruyla tutarlılığı.</summary>
    internal string RunListSelfCheck()
    {
        if (Rt is not { } rt) return "Yarış açık değil.";
        var sb = new System.Text.StringBuilder();
        int engine = rt.Engine.AthleteCount;
        sb.AppendLine(_runRows.Count == engine ? $"[OK] Koşu listesi {engine:N0} kaydın tamamını gösteriyor." : $"[HATA] Koşu listesi {_runRows.Count:N0}, motor {engine:N0}.");
        bool invented = _runRows.Any(r => r.A.IsUnregistered && r.Name != Athlete.UnregisteredLabel);
        sb.AppendLine(!invented ? "[OK] Sporcu bilgisi olmayan kayıtlarda isim uydurulmadı (\"Kayıtsız\")." : "[HATA] Bilgisi olmayan kayıtta isim gösterildi!");
        int dupChips = _runRows.Where(r => r.A.ChipId.Length > 0).GroupBy(r => ChipIds.Key(r.A.ChipId)).Count(g => g.Count() > 1);
        sb.AppendLine(dupChips == 0 ? "[OK] Koşu listesinde aynı chip birden fazla kez yok." : $"[HATA] {dupChips} chip birden fazla kayıtta!");
        return sb.ToString();
    }

    /// <summary>Zaman sütunu: eşit genişlikli yazı, sağa hizalı (Revizyon 09).</summary>
    private static DataGridTextColumn TimeColumn(string header, string path, double width)
    {
        var col = TextColumn(header, path, width, mono: true);
        col.ElementStyle = GridLook.TimeText;
        return col;
    }

    private static Style TipHeader(string tip)
    {
        var style = new Style(typeof(DataGridColumnHeader), Application.Current.TryFindResource("ExcelHeader") as Style);
        style.Setters.Add(new Setter(ToolTipProperty, tip));
        return style;
    }

    private static Style BuildRowStyle()
    {
        // Satır zemini açıkça verilir (koyu tema); almaşık satırlar ve yeni finish vurgusu tetikleyicilerle.
        var style = new Style(typeof(DataGridRow));
        style.Setters.Add(new Setter(BackgroundProperty, Theme.Brush("PanelBrush")));
        style.Setters.Add(new Setter(ForegroundProperty, Theme.Brush("TextBrush")));
        var alt = new Trigger { Property = ItemsControl.AlternationIndexProperty, Value = 1 };
        alt.Setters.Add(new Setter(BackgroundProperty, Theme.Brush("RowAltBrush")));
        style.Triggers.Add(alt);
        var finish = new DataTrigger { Binding = new Binding(nameof(LivePassRow.IsFinish)), Value = true };
        finish.Setters.Add(new Setter(FontWeightProperty, FontWeights.SemiBold));
        style.Triggers.Add(finish);
        var fresh = new DataTrigger { Binding = new Binding(nameof(LivePassRow.IsNew)), Value = true };
        fresh.Setters.Add(new Setter(BackgroundProperty, Theme.Brush("AccentDimBrush")));
        fresh.Setters.Add(new Setter(ForegroundProperty, Theme.Brush("AccentBrush")));
        style.Triggers.Add(fresh);
        return style;
    }

    private bool Matches(LivePassRow row)
    {
        var p = row.Pass;
        if (_raceFilter != 0 && p.RaceId != _raceFilter) return false;
        return _filter switch
        {
            "start" => p.PointKind == PointKind.Start,
            "finish" => p.PointKind == PointKind.Finish,
            "check" => p.PointKind == PointKind.Checkpoint,
            _ => true,
        };
    }

    protected override void OnBind(EventRuntime rt)
    {
        _rows.Clear();
        _raceSignature = "";
        _tracker = new LivePassTracker(rt.Engine);
        _handler = changed =>
        {
            foreach (var r in changed)
            {
                _changed.Enqueue(r.AthleteId);
                _runChanged.Enqueue(r.AthleteId);
            }
        };
        rt.ResultsChanged += _handler; // önce abone ol, sonra mevcut geçişleri oku: arada gelenler izleyicide tekrar sayılmaz
        _structureHandler = () => _structureDirty = true;
        rt.StructureChanged += _structureHandler;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var passes = _tracker.Initialize(1000);
        long tInit = sw.ElapsedMilliseconds;
        foreach (var p in passes) _rows.Insert(0, NewRow(p, highlight: false));
        long tRows = sw.ElapsedMilliseconds;
        RefreshRanks(rt);
        UpdateCounts();
        long tRanks = sw.ElapsedMilliseconds;
        RebuildRunList(rt);
        long tRun = sw.ElapsedMilliseconds;
        RefreshUnknown(rt);
        BindTimingForDiagnostics = $"izleyici {tInit} ms, geçiş satırları {tRows - tInit} ms, sıralama {tRanks - tRows} ms, koşu listesi {tRun - tRanks} ms, bilinmeyen {sw.ElapsedMilliseconds - tRun} ms";
    }

    internal string BindTimingForDiagnostics { get; private set; } = "";

    protected override void OnUnbind(EventRuntime rt)
    {
        if (_handler is not null) rt.ResultsChanged -= _handler;
        if (_structureHandler is not null) rt.StructureChanged -= _structureHandler;
        _structureHandler = null;
        _runRows = [];
        _runView = new ListCollectionView(_runRows) { Filter = o => RunMatches((RunListRow)o) };
        _runGrid.ItemsSource = _runView;
        _runById.Clear();
        while (_runChanged.TryDequeue(out _))
        {
        }
        _handler = null;
        _tracker = null;
        _rows.Clear();
        while (_changed.TryDequeue(out _))
        {
        }
    }

    private LivePassRow NewRow(LivePass p, bool highlight)
    {
        var row = new LivePassRow(p) { Order = ++_order };
        if (highlight && p.IsValidFinish)
        {
            row.IsNew = true;
            row.NewUntilUtc = DateTime.UtcNow + HighlightFor;
        }
        return row;
    }

    protected override void OnTick()
    {
        if (Rt is not { } rt || _tracker is null)
        {
            StatusText.Text = L("Yarış açık değil.", "No event is open.");
            return;
        }
        SyncRaces(rt);

        var ids = new HashSet<int>();
        while (ids.Count < 50000 && _changed.TryDequeue(out int id)) ids.Add(id);
        bool added = false;
        if (ids.Count > 0)
        {
            foreach (var p in _tracker.Update(ids))
            {
                // Revizyon 35: aynı sporcunun düzeltilmiş finish satırı eskisinin yerine geçer (mükerrer finish satırı olmaz).
                if (p.Supersedes is long old)
                {
                    for (int i = _rows.Count - 1; i >= 0; i--) if (_rows[i].Pass.Seq == old) _rows.RemoveAt(i);
                }
                _rows.Insert(0, NewRow(p, highlight: true));
                added = true;
            }
            while (_rows.Count > MaxRows) _rows.RemoveAt(_rows.Count - 1);
        }

        var now = DateTime.UtcNow;
        foreach (var row in _rows)
        {
            if (!row.IsNew) continue;
            if (row.NewUntilUtc <= now) row.IsNew = false;
        }
        if (added || ids.Count > 0 || now - _lastRankRefresh > TimeSpan.FromSeconds(1)) RefreshRanks(rt);
        if (added) _grid.ScrollIntoView(_view.Count > 0 ? _view.GetItemAt(0) : null);
        UpdateCounts();

        // Koşu listesi: yapı değiştiyse (Tag List / sporcu listesi) yeniden kurulur; sonuçlar değişen kayıtlarda güncellenir.
        if (_structureDirty)
        {
            RebuildRunList(rt);
            _tracker = new LivePassTracker(rt.Engine); // eşleştirme değişince geçişler yeniden değerlendirilir
            _rows.Clear();
            foreach (var p in _tracker.Initialize(1000)) _rows.Insert(0, NewRow(p, highlight: false));
            RefreshRanks(rt);
            UpdateCounts();
        }
        var runIds = new HashSet<int>();
        while (runIds.Count < 50000 && _runChanged.TryDequeue(out int rid)) runIds.Add(rid);
        foreach (int rid in runIds)
        {
            if (_runById.TryGetValue(rid, out var runRow)) runRow.Update(rt.Engine.GetResult(rid));
        }
        if (now - _lastUnknownRefresh > TimeSpan.FromSeconds(2)) RefreshUnknown(rt);
        StatusText.Foreground = Theme.Brush("MutedBrush");
        StatusText.Text = L("Geçiş saati = reader'ın ürettiği zaman. Tekrar eden ham okumalar yeni satır oluşturmaz (ham kayıtlar saklanır). FINISHED yalnızca geçerli finish için gösterilir. Gun Time = geçiş − resmi start; Mat Time = geçiş − start matı (start matı yoksa boş).",
                            "Pass time = time produced by the reader. Repeated raw reads do not create new rows (raw records are kept). FINISHED is shown only for a valid finish. Gun Time = pass − official start; Mat Time = pass − start mat (blank without a start mat read).");
    }

    /// <summary>Sıralama ve durum sonuç motorundan okunur (ör. daha hızlı biri sonradan gelince sıra değişir).</summary>
    private void RefreshRanks(EventRuntime rt)
    {
        _lastRankRefresh = DateTime.UtcNow;
        foreach (var row in _rows)
        {
            var result = rt.Engine.GetResult(row.Pass.AthleteId);
            row.Rank = row.Pass.IsValidFinish && result?.Status == AthleteStatus.Finished && result.OverallRank is int rank
                ? rank.ToString(CultureInfo.InvariantCulture)
                : "";
            row.Status = StatusLabel(result, row.Pass);
        }
    }

    private static string StatusLabel(AthleteResult? result, LivePass pass)
    {
        if (result is null) return "";
        return result.Status switch
        {
            // FINISHED yalnızca geçerli finish satırında; diğer satırlarda sporcunun o andaki durumu yazılır.
            AthleteStatus.Finished => pass.IsValidFinish ? "FINISHED" : L("Bitirdi", "Completed"),
            AthleteStatus.Started => pass.PointKind == PointKind.Finish ? L("Yarışta — finish geçerli değil", "Racing — finish not valid") : L("Yarışta", "Racing"),
            AthleteStatus.Dns => "DNS",
            AthleteStatus.Dnf => "DNF",
            AthleteStatus.Dsq => "DSQ",
            _ => pass.PointKind == PointKind.Finish ? L("Finish geçerli değil", "Finish not valid") : L("Kayıtlı", "Registered"),
        };
    }

    private void SyncRaces(EventRuntime rt)
    {
        var races = rt.Engine.Races;
        string sig = string.Join("|", races.Select(r => r.Id + ":" + r.Name));
        if (sig == _raceSignature) return;
        _raceSignature = sig;
        int keep = _raceFilter;
        var items = new List<KeyValuePair<string, int>> { new(L("Tüm mesafeler", "All distances"), 0) };
        items.AddRange(races.Select(r => new KeyValuePair<string, int>(r.Name, r.Id)));
        _race.DisplayMemberPath = "Key";
        _race.SelectedValuePath = "Value";
        _race.ItemsSource = items;
        _race.SelectedValue = items.Any(i => i.Value == keep) ? keep : 0;
    }

    /// <summary>Tanılama: pencerenin gösterdiği satırları sonuç motoruyla karşılaştırır.</summary>
    internal string SelfCheck()
    {
        var sb = new System.Text.StringBuilder();
        if (Rt is not { } rt) return "Yarış açık değil.";
        var rows = _rows.ToList();
        var finishRows = rows.Where(r => r.Pass.IsValidFinish).ToList();
        int distinct = finishRows.Select(r => r.Pass.AthleteId).Distinct().Count();
        sb.AppendLine($"Satır: {rows.Count}, geçerli finish satırı: {finishRows.Count}, farklı sporcu: {distinct}, motordaki finisher: {rt.Engine.FinishedCount}");
        sb.AppendLine(distinct == finishRows.Count ? "[OK] Her finisher için tek finish satırı (tekrar okumalar yeni finish üretmedi)." : "[HATA] Aynı sporcuya birden çok finish satırı!");
        sb.AppendLine(finishRows.Count == rt.Engine.FinishedCount || rows.Count >= MaxRows ? "[OK] Finish satırı sayısı motordaki finisher sayısıyla aynı." : "[HATA] Finish satırı sayısı motordan farklı.");
        bool badFinished = rows.Any(r => !r.Pass.IsValidFinish && r.Status == "FINISHED");
        sb.AppendLine(!badFinished ? "[OK] Geçerli finish olmayan satırda FINISHED yok." : "[HATA] Geçerli finish olmayan satırda FINISHED var!");
        int missingStart = finishRows.Count(r => rt.Engine.GetResult(r.Pass.AthleteId)?.ChipStartMissing == true);
        bool chipMismatch = finishRows.Any(r =>
        {
            var res = rt.Engine.GetResult(r.Pass.AthleteId);
            return res is null || r.Pass.GunTime != res.GunTime || r.Pass.MatTime != res.MatTime || r.Pass.ChipStartMissing != res.ChipStartMissing
                   || (res.ChipStartMissing && r.Pass.MatTime is not null);
        });
        sb.AppendLine(!chipMismatch ? $"[OK] Gun Time ve Mat Time sonuç tablosuyla aynı (start matı okuması olmayan finisher: {missingStart}, Mat Time boş)." : "[HATA] Gun Time / Mat Time sonuç tablosundan farklı!");
        bool ranksOk = finishRows.All(r => r.Rank == (rt.Engine.GetResult(r.Pass.AthleteId)?.OverallRank?.ToString(CultureInfo.InvariantCulture) ?? ""));
        sb.AppendLine(ranksOk ? "[OK] Finish satırlarındaki sıralama motorla aynı." : "[HATA] Sıralama motordan farklı.");
        bool ordered = rows.Zip(rows.Skip(1)).All(p => p.First.Order > p.Second.Order);
        sb.AppendLine(ordered ? "[OK] En yeni geçiş en üstte." : "[HATA] Satır sırası yanlış.");
        return sb.ToString();
    }

    private void UpdateCounts()
    {
        int finishes = _rows.Count(r => r.Pass.IsValidFinish);
        _counts.Text = L($"Gösterilen: {_view.Count:N0} · Toplam: {_rows.Count:N0} geçiş · {finishes:N0} geçerli finish",
                         $"Shown: {_view.Count:N0} · Total: {_rows.Count:N0} passings · {finishes:N0} valid finishes");
    }
}
