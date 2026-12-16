using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Ana pencerenin durumu (MVVM). Yarışın iş kuralları <see cref="EventRuntime"/> içindedir; burada yalnızca gösterim vardır.
/// Arka plandan gelen sonuç ve okuma bildirimleri kuyruklanır, arayüz iş parçacığında 250 ms'de bir toplu uygulanır.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private const int MaxPasses = 500;
    private const int MaxLogRows = 2000;

    private readonly AppLog _log;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly ConcurrentQueue<AthleteResult> _resultQueue = new();
    private readonly Dictionary<int, AthleteRow> _rowsById = [];
    private volatile bool _structureDirty;
    private volatile bool _readersDirty;
    private bool _filterDirty;
    private DateTime _filterDirtySince;
    private Brush _ok = Theme.Brush("GreenBrush");
    private Brush _err = Theme.Brush("RedBrush");
    private DateTime _lastLiveUtc = DateTime.UtcNow;
    private DateTime _lastBackupUtc = DateTime.UtcNow;
    private long _rawAtLastBackup = -1;
    private bool _backupRunning;
    private TimeZoneInfo _displayZone = TimeZoneInfo.Local;
    private int? _visibleCount;

    private static Brush Muted => Theme.Brush("MutedBrush");
    private static Brush Amber => Theme.Brush("AmberBrush");
    private static Brush Info => Theme.Brush("InfoBrush");
    private static Brush TextBrush => Theme.Brush("TextBrush");
    private static bool En => Loc.Instance.Language == "en";

    public MainViewModel(DataPaths paths, AppLog log, Dispatcher dispatcher)
    {
        Paths = paths;
        _log = log;
        _dispatcher = dispatcher;
        Settings = AppSettings.Load(paths.SettingsPath);
        Loc.Instance.SetLanguage(Settings.Language);
        ApplyDisplayOptions();
        _rightPanelVisible = Settings.RightPanelVisible;
        _navExpanded = Settings.NavExpanded;
        Loc.Instance.LanguageChanged += OnLanguageChanged;
        _log.EntryAdded += OnLogEntry;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Tick(), dispatcher);
        _timer.Start();
        BuildStatusFilters();
        ResetFilterLists();
        _statusMessage = Loc.T("Msg.Ready");
        _log.Info($"Uygulama başladı (v{Version}). Program: {Program.ReportTag}. Veri klasörü: {paths.DataRoot}");
        StartCentralSyncAtStartup();
    }

    public DataPaths Paths { get; }

    public AppSettings Settings { get; private set; }
    public EventRuntime? Runtime { get; private set; }

    /// <summary>Çalışan EXE'nin sürüm bilgisi (Revizyon 38; sabit metin yok — <see cref="ProgramVersion"/>).</summary>
    public static ProgramVersion Program => ProgramVersion.Current;

    public static string Version => Program.Version;

    /// <summary>Ana ekranda logonun yanındaki küçük gri sürüm etiketi ("v1.2.3").</summary>
    public string ProgramVersionText => Program.Short;

    public string ProgramVersionToolTip => Program.ReportTag;

    // ---- Görünümün dinlediği olaylar ----
    /// <summary>Satır listesi baştan kuruldu (yarış açıldı ya da yapı değişti); tablo yeniden bağlanmalı.</summary>
    public event Action? RowsReloaded;
    /// <summary>Revizyon 21: yarış açıldı / oluşturuldu (pencere yarış olaylarına abone olur).</summary>
    public event Action<EventRuntime>? RuntimeAttached;

    /// <summary>Revizyon 43: yarış kapatılmadan hemen önce (runtime henüz açık).</summary>
    public event Action<EventRuntime>? RuntimeClosing;
    /// <summary>Süzgeç ölçütü değişti; tablo görünümü yenilenmeli.</summary>
    public event Action? FilterChanged;
    /// <summary>Ayarlar uygulandı; pencere düzeni (ölçek, satır yüksekliği, paneller, tam ekran) yenilenmeli.</summary>
    public event Action? SettingsApplied;

    // ---- Listeler ----
    public List<AthleteRow> Rows { get; private set; } = [];
    public ObservableCollection<RaceCard> Races { get; } = [];
    /// <summary>Var olan mesafe kimlikleri ("Mesafesi Atanmamış" süzgeci için).</summary>
    private HashSet<int> _raceIds = [];
    public ObservableCollection<ReaderRow> Readers { get; } = [];
    /// <summary>Canlı Geçişler sekmesi (son 500).</summary>
    public ObservableCollection<PassRow> Passes { get; } = [];
    /// <summary>Sağ paneldeki Son Chip Geçişleri (Ayarlar → LiveView Items kadar).</summary>
    public ObservableCollection<PassRow> RecentPasses { get; } = [];
    public ObservableCollection<LogRow> Warnings { get; } = [];
    public ObservableCollection<LogRow> LogRows { get; } = [];
    public ObservableCollection<string> StatusFilters { get; } = [];
    // Süzgeç listeleri her yüklemede yeni nesne olarak atanır: aynı listeyi temizleyip doldurmak, WPF açılır kutusunda
    // seçili metnin boş görünmesine yol açıyor (seçim 0 kalıyor ama görüntü yenilenmiyor).
    public List<string> CategoryOptions { get; private set; } = [];
    public List<string> GenderOptions { get; private set; } = [];
    public List<string> CountryOptions { get; private set; } = [];

    // ---- Başlık ----
    public bool HasEvent => Runtime is not null;
    public Visibility NoEventVisibility => Runtime is null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility EventVisibility => Runtime is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility SimBannerVisibility => Runtime?.DataClass == DataClass.Sim ? Visibility.Visible : Visibility.Collapsed;
    public string EventName => Runtime?.Name ?? Loc.T("App.NoEvent");
    public string ClassText => Runtime is null ? "" : Loc.T(Runtime.DataClass == DataClass.Sim ? "Class.Sim" : "Class.Real")
        + (Runtime.ReadOnly ? (En ? "  ·  READ ONLY" : "  ·  SALT OKUNUR") : "");
    public Brush ClassBrush => Runtime?.DataClass == DataClass.Sim ? Amber : Theme.Brush("GreenBrush");
    public ImageSource? LogoSource { get; private set; }
    public Visibility LogoVisibility => LogoSource is null ? Visibility.Collapsed : Visibility.Visible;

    // ---- Navigasyon ve sekmeler ----
    private bool _navExpanded;
    public bool NavExpanded
    {
        get => _navExpanded;
        set
        {
            if (!Set(ref _navExpanded, value)) return;
            Settings.NavExpanded = value;
            SaveSettings();
            Raise(nameof(NavLabelVisibility));
            Raise(nameof(NavWidth));
        }
    }

    public Visibility NavLabelVisibility => _navExpanded ? Visibility.Visible : Visibility.Collapsed;
    public double NavWidth => _navExpanded ? 176 : 52;

    private int _selectedTab = 1;
    /// <summary>0 Canlı Geçişler · 1 Sonuçlar · 2 Sporcu Detayı · 3 Ham Chip Verileri · 4 Log Kayıtları.</summary>
    public int SelectedTab { get => _selectedTab; set => Set(ref _selectedTab, value); }

    // ---- Süzgeç ----
    private string _searchText = "";
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value)) MarkFilterDirty();
        }
    }

    private int _statusFilter;
    public int StatusFilter
    {
        get => _statusFilter;
        set
        {
            // Liste yenilenirken açılır kutu geçici olarak -1 bildirir; seçimi koru ve kutuyu yeniden eşitle.
            if (value < 0)
            {
                _dispatcher.BeginInvoke(() => Raise(nameof(StatusFilter)), DispatcherPriority.Background);
                return;
            }
            if (Set(ref _statusFilter, value)) MarkFilterDirty(immediate: true);
        }
    }

    private RaceCard? _selectedRace;
    public RaceCard? SelectedRace
    {
        get => _selectedRace;
        set
        {
            if (Set(ref _selectedRace, value)) MarkFilterDirty(immediate: true);
        }
    }

    private int _categoryFilter;
    public int CategoryFilter
    {
        get => _categoryFilter;
        set
        {
            // Liste yenilenirken açılır kutu geçici olarak -1 bildirir; seçimi koru ve kutuyu yeniden eşitle.
            if (value < 0)
            {
                _dispatcher.BeginInvoke(() => Raise(nameof(CategoryFilter)), DispatcherPriority.Background);
                return;
            }
            if (Set(ref _categoryFilter, value)) MarkFilterDirty(immediate: true);
        }
    }

    private int _genderFilter;
    public int GenderFilter
    {
        get => _genderFilter;
        set
        {
            // Liste yenilenirken açılır kutu geçici olarak -1 bildirir; seçimi koru ve kutuyu yeniden eşitle.
            if (value < 0)
            {
                _dispatcher.BeginInvoke(() => Raise(nameof(GenderFilter)), DispatcherPriority.Background);
                return;
            }
            if (Set(ref _genderFilter, value)) MarkFilterDirty(immediate: true);
        }
    }

    private int _countryFilter;
    public int CountryFilter
    {
        get => _countryFilter;
        set
        {
            // Liste yenilenirken açılır kutu geçici olarak -1 bildirir; seçimi koru ve kutuyu yeniden eşitle.
            if (value < 0)
            {
                _dispatcher.BeginInvoke(() => Raise(nameof(CountryFilter)), DispatcherPriority.Background);
                return;
            }
            if (Set(ref _countryFilter, value)) MarkFilterDirty(immediate: true);
        }
    }

    private string _countText = "";
    public string CountText { get => _countText; set => Set(ref _countText, value); }

    public bool Matches(AthleteRow row)
    {
        if (_selectedRace is { IsGroup: true } groupCard && row.A.GroupId != groupCard.GroupId) return false;
        switch (_selectedRace?.Id ?? RaceCard.AllId)
        {
            case RaceCard.AllId: break;
            case RaceCard.UnregisteredId when !row.A.IsUnregistered: return false;
            case RaceCard.UnassignedId when row.A.IsUnregistered || _raceIds.Contains(row.A.RaceId): return false;
            case > 0 when row.A.RaceId != _selectedRace!.Id: return false;
        }
        switch (_statusFilter)
        {
            case 1 when row.StatusValue != AthleteStatus.Finished: return false;
            case 2 when row.StatusValue != AthleteStatus.Started: return false;
            case 3 when row.StatusValue != AthleteStatus.Registered: return false;
            case 4 when row.StatusValue != AthleteStatus.Dns: return false;
            case 5 when row.StatusValue != AthleteStatus.Dnf: return false;
            case 6 when row.StatusValue != AthleteStatus.Dsq: return false;
        }
        if (_categoryFilter > 0 && _categoryFilter < CategoryOptions.Count && row.AgeCategory != CategoryOptions[_categoryFilter]) return false;
        if (_genderFilter > 0 && _genderFilter < GenderOptions.Count && row.Gender != GenderOptions[_genderFilter]) return false;
        if (_countryFilter > 0 && _countryFilter < CountryOptions.Count && row.Country != CountryOptions[_countryFilter]) return false;
        string q = _searchText.Trim();
        if (q.Length == 0) return true;
        return row.Bib.Contains(q, StringComparison.OrdinalIgnoreCase)
            || row.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            || row.ChipId.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private void MarkFilterDirty(bool immediate = false)
    {
        _filterDirty = true;
        _filterDirtySince = immediate ? DateTime.MinValue : DateTime.UtcNow;
    }

    private void BuildStatusFilters()
    {
        int keep = _statusFilter;
        StatusFilters.Clear();
        foreach (string text in new[] { Loc.T("Filter.All"), "FINISHED", "RUNNING", "WAITING", "DNS", "DNF", "DSQ" }) StatusFilters.Add(text);
        _statusFilter = keep;
        Raise(nameof(StatusFilter));
    }

    private void ResetFilterLists()
    {
        List<string> Build(string allKey, IEnumerable<string> values) =>
            [Loc.T(allKey), .. values.Where(v => v.Length > 0).Distinct().Order(StringComparer.CurrentCulture)];
        CategoryOptions = Build("Filter.AllCategories", Rows.Select(r => r.AgeCategory));
        GenderOptions = Build("Filter.AllGenders", Rows.Select(r => r.Gender));
        CountryOptions = Build("Filter.AllCountries", Rows.Select(r => r.Country));
        Raise(nameof(CategoryOptions));
        Raise(nameof(GenderOptions));
        Raise(nameof(CountryOptions));
        _categoryFilter = _genderFilter = _countryFilter = 0;
        RaiseFilterIndexes();
    }

    private void RaiseFilterIndexes()
    {
        // Açılır kutular öğe listesi değiştikten sonra eşitlensin diye bir sonraki turda bildirilir.
        _dispatcher.BeginInvoke(() =>
        {
            Raise(nameof(CategoryFilter));
            Raise(nameof(GenderFilter));
            Raise(nameof(CountryFilter));
        }, DispatcherPriority.Background);
    }

    // ---- Sağ panel ----
    private bool _rightPanelVisible;
    public bool RightPanelVisible
    {
        get => _rightPanelVisible;
        set
        {
            if (!Set(ref _rightPanelVisible, value)) return;
            Settings.RightPanelVisible = value;
            SaveSettings();
        }
    }

    private string _sysReaders = "0 / 0";
    public string SysReaders { get => _sysReaders; set => Set(ref _sysReaders, value); }

    private Brush _sysReadersBrush = Brushes.Gray;
    public Brush SysReadersBrush { get => _sysReadersBrush; set => Set(ref _sysReadersBrush, value); }

    private string _sysLastRead = "—";
    public string SysLastRead { get => _sysLastRead; set => Set(ref _sysLastRead, value); }

    private string _sysQueue = "0";
    public string SysQueue { get => _sysQueue; set => Set(ref _sysQueue, value); }

    private int _unknownCount;
    public int UnknownCount
    {
        get => _unknownCount;
        set
        {
            if (Set(ref _unknownCount, value)) Raise(nameof(UnknownBadgeVisibility));
        }
    }

    public Visibility UnknownBadgeVisibility => _unknownCount > 0 ? Visibility.Visible : Visibility.Collapsed;

    private long _invalidCount;
    public long InvalidCount { get => _invalidCount; set => Set(ref _invalidCount, value); }

    public Visibility NoReadersVisibility => Runtime is not null && Readers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    // ---- Durum çubuğu ----
    private string _barMode = "";
    public string BarMode { get => _barMode; set => Set(ref _barMode, value); }

    private Brush _barModeBrush = Brushes.Gray;
    public Brush BarModeBrush { get => _barModeBrush; set => Set(ref _barModeBrush, value); }

    private string _barAthletes = "0";
    public string BarAthletes { get => _barAthletes; set => Set(ref _barAthletes, value); }

    private string _barMatched = "0";
    public string BarMatched { get => _barMatched; set => Set(ref _barMatched, value); }

    private string _barRaw = "0";
    public string BarRaw { get => _barRaw; set => Set(ref _barRaw, value); }

    private string _barProcessed = "0";
    public string BarProcessed { get => _barProcessed; set => Set(ref _barProcessed, value); }

    private string _barResults = "0";
    public string BarResults { get => _barResults; set => Set(ref _barResults, value); }

    private string _barLastRecord = "—";
    public string BarLastRecord { get => _barLastRecord; set => Set(ref _barLastRecord, value); }

    private string _barDb = "—";
    public string BarDb { get => _barDb; set => Set(ref _barDb, value); }

    private Brush _barDbBrush = Brushes.Gray;
    public Brush BarDbBrush { get => _barDbBrush; set => Set(ref _barDbBrush, value); }

    private string _barClockLabel = "";
    public string BarClockLabel { get => _barClockLabel; set => Set(ref _barClockLabel, value); }

    private string _barClock = "";
    public string BarClock { get => _barClock; set => Set(ref _barClock, value); }

    private string _statusMessage;
    public string StatusMessage { get => _statusMessage; set => Set(ref _statusMessage, value); }

    private Brush _statusBrush = Brushes.Gray;
    public Brush StatusBrush { get => _statusBrush; set => Set(ref _statusBrush, value); }

    public void SetStatus(string message, bool isError = false)
    {
        StatusMessage = message;
        StatusBrush = isError ? Theme.Brush("RedBrush") : Muted;
    }

    // ---- Yarış aç / kapat ----
    internal AppLog Log => _log;

    internal RuntimeOptions Options => new()
    {
        CrossingGap = TimeSpan.FromSeconds(Settings.TagCooldownSeconds),
        StartWindow = TimeSpan.FromSeconds(Settings.StartWindowSeconds),
        AutoReconnect = true,
        TagThreads = Settings.TagThreads,
        ReadOnly = Settings.ReadOnly,
        SimSpeed = SimSpeed,
        BackupIntervalMinutes = Settings.AutoBackup ? Settings.BackupIntervalMinutes : 0,
        BackupKeep = Settings.BackupKeep,
        TempRoot = Paths.TempRoot,
        ReaderCapabilityFile = System.IO.Path.Combine(Paths.Root, Timing.Clock.ReaderCapabilityStore.FileName),   // Revizyon 107
    };

    /// <summary>Simülasyon saat hızı (tanılama seçeneğiyle değiştirilebilir).</summary>
    public double SimSpeed { get; set; } = 60;

    public async Task NewEventAsync(string name, DataClass dataClass, int sampleAthletes)
    {
        await CloseEventAsync();
        // Revizyon 21: her yeni yarış kendi klasöründe (Yarislar<ad>YBT.db; aynı ad varsa "<ad> (2)").
        string path = Paths.NewRaceFolderDb(name, dataClass);
        var sample = dataClass == DataClass.Sim ? SampleData.Generate(sampleAthletes) : null;
        var options = Options;
        var runtime = await Task.Run(() => EventRuntime.CreateNew(path, name, dataClass, _log, options, sample));
        Attach(runtime, path);
    }

    /// <summary>
    /// Gerçek yarış oluşturur ve (verildiyse) Tag List dosyasını yarışa bağlar. Yarış ve Tag List kaydı aynı yarış dosyasındadır.
    /// Tag List bağlanamazsa yarış yine oluşturulmuş olur; hata çağırana iletilir.
    /// </summary>
    public async Task<(TagListFile File, TagListInspection Inspection)?> NewRaceAsync(string name, string? tagListPath)
    {
        await NewEventAsync(name, DataClass.Real, 0);
        if (string.IsNullOrWhiteSpace(tagListPath) || Runtime is not { } runtime) return null;
        return await Task.Run(() => runtime.AttachTagList(tagListPath));
    }

    /// <summary>
    /// Revizyon 41: aynı adlı yarış (klasör adı ya da yarış adı) yarış klasöründe var mı? Kurulum sihirbazı yeni yarışı bu durumda OLUŞTURMAZ
    /// (mevcut yarışın üzerine yazılmaz, "(2)" ekli klasör de sessizce açılmaz; kullanıcı başka ad girer). Bulunan klasör döner.
    /// </summary>
    public string? FindSameNamedRace(string name)
    {
        string root = Paths.RacesRoot;
        string safe = DataPaths.SafeFileName(name.Trim()).TrimEnd('.', ' ');
        if (safe.Length > 0 && Directory.Exists(Path.Combine(root, safe))) return Path.Combine(root, safe);
        string key = Race.NameKey(name);
        foreach (string folder in RaceFolder.FindRaceFolders(root))
        {
            if (RaceFolder.DbPathIn(folder) is { } db && EventDatabase.Peek(db) is { } info && Race.NameKey(info.Name) == key) return folder;
        }
        return null;
    }

    /// <summary>
    /// Revizyon 41 — kurulum sihirbazı 1. adım: gerçek yarışı kendi klasöründe oluşturur (standart klasörler + YBT.db), yarış bilgilerini yazar ve
    /// kurulumu başlatır (kurulum durumu YBT.db'de). Aynı adlı yarış varsa oluşturmaz (<see cref="FindSameNamedRace"/>).
    /// </summary>
    public async Task NewSetupRaceAsync(string name, DateTime date, string organization)
    {
        if (FindSameNamedRace(name) is { } existing) throw new InvalidOperationException($"Bu adla bir yarış zaten var:\n{existing}\n\nMevcut yarışın üzerine yazılmaz; başka bir ad girin.");
        // Revizyon 60: kurulumdaki cihaz seçimi için merkezi envanter güncellenir (kısa süre; sunucu yoksa yerel envanterle devam).
        await SyncBeforeNewRaceAsync();
        await NewEventAsync(name.Trim(), DataClass.Real, 0);
        var rt = Runtime ?? throw new InvalidOperationException("Yarış oluşturulamadı.");
        rt.SaveRaceInfo(name, date, organization);
        rt.BeginSetup();
        rt.SaveSetupProgress(SetupStep.TagList);
    }

    /// <summary>
    /// Revizyon 41: C:\YBT içindeki boş / yapılandırılmamış klasörde (<see cref="RaceFolder.IsUnconfiguredFolder"/>) YERİNDE gerçek yarış oluşturur
    /// (klasör adı = yarış adı) ve kurulumu başlatır. Klasördeki mevcut alt klasörler / dosyalar silinmez.
    /// </summary>
    public async Task CreateInFolderAsync(string folder)
    {
        if (!RaceFolder.IsUnconfiguredFolder(folder)) throw new InvalidOperationException($"Klasör boş / yapılandırılmamış bir yarış klasörü değil; dokunulmadı:\n{folder}");
        await CloseEventAsync();
        RaceFolder.EnsureStructure(folder);
        string path = Path.Combine(folder, RaceFolder.DbFileName);
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        var options = Options;
        var runtime = await Task.Run(() => EventRuntime.CreateNew(path, name, DataClass.Real, _log, options));
        runtime.BeginSetup();
        _log.Info($"Kurulmamış yarış klasöründe yarış oluşturuldu: {folder} (kurulum sihirbazı başlatıldı).");
        Attach(runtime, path);
    }

    public async Task OpenEventAsync(string path)
    {
        await CloseEventAsync();
        var options = Options;
        var runtime = await Task.Run(() => EventRuntime.Open(path, _log, options));
        Attach(runtime, path);
    }

    /// <summary>
    /// Revizyon 13: program açılışında son açık yarışı diskteki yarış dosyasından yükler. Yarış verileri her işlemde
    /// yarış dosyasına (SQLite) yazılır; önceki sürümler açılışta bu dosyayı açmadığı için program boş başlıyordu.
    /// Dosya yoksa ya da açılamazsa yeni / boş veritabanı OLUŞTURULMAZ, mevcut dosya silinmez veya değiştirilmez;
    /// durum ayrıntılı olarak günlüğe yazılır ve program boş ekranla başlar. Sonuç: açıldıysa true.
    /// </summary>
    public async Task<bool> OpenLastEventAsync()
    {
        string? path = Settings.LastEventPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            _log.Info("Açılış: son açık yarış kaydı yok; yarış seçilmeden başlandı.");
            return false;
        }
        if (!System.IO.File.Exists(path))
        {
            _log.Warn($"Açılış: son açık yarış dosyası bulunamadı: {path}. Yeni veritabanı oluşturulmadı; yarışı \"Yarış Aç\" ile seçebilirsiniz.");
            SetStatus(Loc.F("Msg.LastEventMissing", path), isError: true);
            return false;
        }
        _log.Info($"Açılış: son açık yarış otomatik açılıyor: {path}");
        try
        {
            await OpenEventAsync(path);
            return true;
        }
        catch (Exception ex)
        {
            _log.Error($"Açılış: son açık yarış açılamadı: {path}. Dosya silinmedi ve değiştirilmedi.", ex);
            SetStatus(Loc.F("Msg.LastEventFailed", System.IO.Path.GetFileName(path)), isError: true);
            throw;
        }
    }

    private void Attach(EventRuntime runtime, string path)
    {
        Runtime = runtime;
        if (runtime.DataClass == DataClass.Real) runtime.RemoteReaderStatus = RemoteReaderLight;   // Revizyon 71
        RefreshControlPorts(runtime);   // Revizyon 98: reader kontrol portları merkezi envanterden
        runtime.ResultsChanged += changed =>
        {
            foreach (var r in changed) _resultQueue.Enqueue(r);
        };
        runtime.StructureChanged += () => _structureDirty = true;
        runtime.ReaderChanged += _ => _readersDirty = true;
        AttachAssistant(runtime);   // Revizyon 26
        AttachRevision84(runtime);
        Settings.LastEventPath = path;
        SaveSettings();
        ReloadStructure();
        RaiseEventProperties();
        SetStatus(Loc.F("Msg.Opened", runtime.Name));
        RuntimeAttached?.Invoke(runtime);
    }

    public async Task CloseEventAsync()
    {
        var runtime = Runtime;
        if (runtime is null) return;
        RuntimeClosing?.Invoke(runtime);   // Revizyon 43: yarışa bağlı pencereler (kurulum sihirbazı) kapanır
        Runtime = null;
        await runtime.DisposeAsync();
        while (_resultQueue.TryDequeue(out _))
        {
        }
        Rows = [];
        _rowsById.Clear();
        Races.Clear();
        Readers.Clear();
        Passes.Clear();
        RecentPasses.Clear();
        AthleteRow.Estimates = new Dictionary<(int, int), EstimatedPass>();
        AthleteRow.ManualInfo = new Dictionary<(int, int), ManualEntryRecord>();
        ResetFilterLists();
        RowsReloaded?.Invoke();
        RaiseEventProperties();
    }

    /// <summary>Pencere kapanırken çağrılır; bekleyen kayıtların diske yazılmasını bekler.</summary>
    public void Shutdown()
    {
        _timer.Stop();
        var runtime = Runtime;
        Runtime = null;
        try
        {
            runtime?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _log.Error("Kapanış sırasında hata", ex);
        }
        _log.Info("Uygulama kapatıldı.");
    }

    private void RaiseEventProperties()
    {
        foreach (string name in new[] { nameof(HasEvent), nameof(NoEventVisibility), nameof(EventVisibility), nameof(SimBannerVisibility),
                     nameof(EventName), nameof(ClassText), nameof(ClassBrush), nameof(NoReadersVisibility) })
        {
            Raise(name);
        }
        _nextSendStateUtc = DateTime.MinValue;   // Revizyon 73: aktarım göstergesi yeni yarışa göre hemen yenilenir
    }

    // ---- Yapı (sporcular, mesafeler, reader'lar) ----
    private void ReloadStructure()
    {
        var runtime = Runtime;
        if (runtime is null) return;
        var sw = Stopwatch.StartNew();
        var engine = runtime.Engine;
        var races = engine.Races;
        var raceNames = races.ToDictionary(r => r.Id, r => r.Name);
        var groups = runtime.Groups;
        var groupNames = groups.ToDictionary(g => g.Id, g => g.Name);
        var athletes = engine.Athletes;

        AthleteRow.Layouts = BuildPassLayouts(runtime);
        AthleteRow.Estimates = LoadEstimates(runtime);   // Revizyon 26
        AthleteRow.ManualInfo = LoadManualInfo(runtime);   // Revizyon 34
        // Revizyon 24: sıralama seçenekleri için mesafe ayarları ve parkur düzeni (Geçiş Süreleri ile aynı sıra).
        AthleteRow.RaceInfo = races.ToDictionary(r => r.Id,
            r => (r, (IReadOnlyList<PointKind>)[.. engine.GetCourseSlots(r.Id).Select(s => s.Role)])); // Revizyon 32: parkurdaki rol
        var rows = new List<AthleteRow>(athletes.Count);
        _rowsById.Clear();
        foreach (var a in athletes)
        {
            var row = new AthleteRow(a, engine.GetResult(a.Id)!, raceNames.GetValueOrDefault(a.RaceId, ""), groupNames.GetValueOrDefault(a.GroupId, ""));
            rows.Add(row);
            _rowsById[a.Id] = row;
        }
        Rows = rows;

        int selectedId = _selectedRace?.Id ?? 0;
        _raceIds = races.Select(r => r.Id).ToHashSet();
        Races.Clear();
        Races.Add(new RaceCard { Id = RaceCard.AllId, Name = En ? "All Athletes" : "Tüm Sporcular" });
        // Parkur mesafeleri, sonra yarış grupları (ayrı alanlar; bir sporcu ikisinde birden sayılır).
        foreach (var r in races)
        {
            var card = new RaceCard { Id = r.Id, Name = r.Name, IsExpanded = _expandedRaces.Contains(r.Id) };
            Races.Add(card);
            if (card.IsExpanded) RefreshCourse(card);
        }
        foreach (var g in groups)
        {
            Races.Add(new RaceCard { Id = RaceCard.GroupCardId(g.Id), GroupId = g.Id, Name = g.Name });
        }
        // Revizyon 12: grup, Kayıtsız ve Mesafesi Atanmamış kartları panelde gösterilmez (PanelVisibility); süzgeç altyapısı korunur.
        Races.Add(new RaceCard { Id = RaceCard.UnregisteredId, Name = Athlete.UnregisteredLabel });
        Races.Add(new RaceCard { Id = RaceCard.UnassignedId, Name = En ? "No Distance Assigned" : "Mesafesi Atanmamış" });
        _selectedRace = Races.FirstOrDefault(c => c.Id == selectedId) ?? Races[0];
        Raise(nameof(SelectedRace));

        string category = _categoryFilter > 0 && _categoryFilter < CategoryOptions.Count ? CategoryOptions[_categoryFilter] : "";
        string gender = _genderFilter > 0 && _genderFilter < GenderOptions.Count ? GenderOptions[_genderFilter] : "";
        string country = _countryFilter > 0 && _countryFilter < CountryOptions.Count ? CountryOptions[_countryFilter] : "";
        ResetFilterLists();
        _categoryFilter = Math.Max(0, CategoryOptions.IndexOf(category));
        _genderFilter = Math.Max(0, GenderOptions.IndexOf(gender));
        _countryFilter = Math.Max(0, CountryOptions.IndexOf(country));
        RaiseFilterIndexes();

        ReloadReaders();
        UpdateRaceCards();
        RowsReloaded?.Invoke();
        if (rows.Count >= 20000) _log.Info($"Tablo yüklendi: {rows.Count:N0} satır, {sw.ElapsedMilliseconds} ms.");
    }

    /// <summary>
    /// Revizyon 17: her mesafenin Geçiş Süreleri sırası (sonuç motorunun sırasıyla aynı: Start varsa, ara noktalar, Finish) ve her
    /// değerin ipucu — nokta adı, türü, bu mesafedeki km ve hesap biçimi (Cumulative / Lap Time, Gun / Mat başlangıcı).
    /// </summary>
    private static Dictionary<int, IReadOnlyList<PassSlot>> BuildPassLayouts(EventRuntime runtime)
    {
        var result = new Dictionary<int, IReadOnlyList<PassSlot>>();
        foreach (var race in runtime.Engine.Races)
        {
            var km = runtime.GetCourse(race.Id).Points.GroupBy(e => e.Point.Id).ToDictionary(g => g.Key, g => g.First().DistanceM);
            string mode = race.LapType == LapType.LapTime
                ? (En ? "Lap Time (from the previous point)" : "Lap Time (önceki noktadan)")
                : En ? "Cumulative from the official start" : "Cumulative — resmi starttan";   // Revizyon 85: tek referans
            result[race.Id] = [.. runtime.Engine.GetCourseSlots(race.Id).Select(slot =>
            {
                var p = slot.Point;
                bool startSlot = slot.Role == PointKind.Start; // Revizyon 50: ortak halıda Start yuvası Finish noktasıdır
                string kind = startSlot ? (p.Kind == PointKind.Start ? "Start" : En ? "Start · shared mat" : "Start · ortak halı") : p.Kind switch { PointKind.Start => "Start", PointKind.Finish when p.Id == runtime.MainFinish?.Id => En ? "Finish · main PC" : "Finish · Ana Makine", PointKind.Finish => "Finish", _ => "TP" };
                string dist = startSlot ? " · 0 m" : km.TryGetValue(p.Id, out double m) && m > 0 ? " · " + MetreInput.Display(m) : "";
                string what = startSlot && race.SplitBase == SplitBase.Gun
                    ? (En ? "time from the official start to the start mat" : "resmi starttan start halısına geçen süre")
                    : mode;
                string name = PassColumnLayout.SlotName(slot);   // Revizyon 57: başlık adıyla aynı kural (ortak halıda "Start")
                return new PassSlot(p.Id, name, $"{name} ({kind}{dist}) — {what}");
            })];
        }
        return result;
    }

    private void ReloadReaders()
    {
        var runtime = Runtime;
        if (runtime is null) return;
        Readers.Clear();
        // Revizyon 25: ölçüm noktası grupları (Finish tek satır; dosya kaynakları noktanın satırında).
        foreach (var g in runtime.GetReaderGroups()) Readers.Add(new ReaderRow(g));
        _readerShape = ReaderShape(runtime);
        UpdateReaderRows();
        Raise(nameof(NoReadersVisibility));
    }

    public string PointName(int pointId) => Runtime?.Engine.Points.FirstOrDefault(p => p.Id == pointId)?.Name ?? "?";

    // ---- Periyodik güncelleme ----
    private void Tick()
    {
        CentralSyncTick();
        CentralStatusTick();   // Revizyon 71
        RaceSendTick();        // Revizyon 73
        UndoTick();            // Revizyon 74
        FieldReadsTick();      // Revizyon 92
        LiveSnapshotTick();    // Revizyon 96
        var runtime = Runtime;
        if (runtime is null)
        {
            BarMode = "";
            BarClockLabel = Loc.T("Bar.Clock");
            BarClock = DateTime.Now.ToString(Settings.DateFormat, CultureInfo.InvariantCulture) + "  " + TimeFormat.ShowClock(DateTime.Now, withFraction: false);
            return;
        }

        // Toplu kayıt (sporcu listesi, Tag List onayı, yeniden hesap) sürüyor: veritabanı ve sonuç motoru kilitleri
        // uzun süre tutulur. Arayüz bu kilitleri bekleyip donmasın diye bu tur atlanır; işlem bitince tablo yenilenir.
        if (runtime.IsBulkUpdating) return;

        if (_structureDirty)
        {
            _structureDirty = false;
            while (_resultQueue.TryDequeue(out _))
            {
            }
            ReloadStructure();
        }
        else
        {
            int applied = 0;
            while (applied < 20000 && _resultQueue.TryDequeue(out var result))
            {
                if (_rowsById.TryGetValue(result.AthleteId, out var row)) row.Update(result);
                applied++;
            }
        }

        if (_readersDirty)
        {
            _readersDirty = false;
            if (ReaderShape(runtime) != _readerShape) ReloadReaders();
        }
        TickReference(runtime);   // Revizyon 54: referans saat ve tolerans
        UpdateReaderRows();
        UpdateRaceCards();
        DrainLiveReads(runtime);
        UpdateStatus(runtime);
        TickAssistant(runtime);   // Revizyon 26
        AutoBackupIfDue(runtime);
        // Revizyon 21: ReaderData klasörü kendiliğinden işlendiğinde özet durum çubuğunda gösterilir.
        if (runtime.ReaderDataStatus is { Length: > 0 } rd && rd != _lastReaderDataStatus)
        {
            _lastReaderDataStatus = rd;
            SetStatus(rd);
        }

        if (_filterDirty && (DateTime.UtcNow - _filterDirtySince).TotalMilliseconds >= 200)
        {
            _filterDirty = false;
            FilterChanged?.Invoke();
        }
    }

    // ---- Revizyon 10: mesafe kartlarında açılır parkur ----
    private readonly HashSet<int> _expandedRaces = [];
    private DateTime _lastCourseRefresh;

    /// <summary>Mesafe kartının parkur ayrıntısını açar/kapatır. Açık kartlar yeniden yüklemede açık kalır.</summary>
    public void ToggleCourse(RaceCard card)
    {
        if (!card.IsRace) return;
        card.IsExpanded = !card.IsExpanded;
        if (card.IsExpanded)
        {
            _expandedRaces.Add(card.Id);
            RefreshCourse(card);
        }
        else
        {
            _expandedRaces.Remove(card.Id);
        }
    }

    /// <summary>
    /// Kartın parkur satırlarını yeniden doldurur (Revizyon 12): nokta ikonu ve adı, geçerli geçiş yapan sporcu sayısı.
    /// Noktalar mesafenin parkur tanımından gelir (sabit km noktası üretilmez); tür, km ve reader ataması ipucundadır.
    /// </summary>
    public void RefreshCourse(RaceCard card)
    {
        if (Runtime is not { } rt || !card.IsRace) return;
        var course = rt.GetCourse(card.Id);
        // Revizyon 54: satırlar Mesafe Düzenle ile aynı kaynaktan (ortak Start / Finish'te Start satırı 0 m, Finish'ten ayrı sayaçla).
        var courseRows = rt.GetCourseRows(card.Id);
        var (starts, passes) = rt.Engine.CountAthletesAtCourse(card.Id);
        var readers = rt.Readers.Select(r => r.Config).ToList();
        var rows = courseRows.Select(e =>
        {
            var names = readers.Where(r => r.PointId == e.Point.Id).Select(r => r.Name).ToList();
            string kind = EventRuntime.KindLabel(e.Role);
            string km = e.Role == PointKind.Start ? "0 m" : e.DistanceM > 0 ? MetreInput.Display(e.DistanceM) : "—";
            string name = e.SharedMat ? "Start" : e.Point.Name;
            string reader = names.Count > 0 ? string.Join(", ", names) : (En ? "Not assigned" : "Atanmadı");
            string tip = $"{name} · {kind} · {km}" + (e.SharedMat ? (En ? $" (same place as {e.Point.Name})" : $" ({e.Point.Name} ile aynı yer)") : "") + $"\nReader: {reader}"
                         + (course.IsDefault ? (En ? "\nCourse not edited yet: all event points shown." : "\nParkur henüz düzenlenmedi: yarışın tüm noktaları gösteriliyor.") : "");
            // Segoe MDL2: Start = oynat, TP = konum, Finish = bayrak. Revizyon 55: simge rengi noktanın cihaz ışığı (READER RENK STANDARDI: siyah / kırmızı / yeşil).
            string icon = e.Role switch { PointKind.Start => "", PointKind.Finish => "", _ => "" };
            var light = rt.GetPointLight(e.Point.Id);
            var brush = OpsStatus.LightBrush(light.Color);
            tip += $"\n{(En ? "Connection" : "Bağlantı")}: {light.Text}";
            int count = e.Role == PointKind.Start ? starts : passes.GetValueOrDefault(e.Point.Id);
            return new CoursePointRow(name, kind, icon, brush, count, tip);
        }).ToList();
        // Canlı akışta yalnızca değişen satırlar yerinde güncellenir (liste baştan kurulmaz, titreme olmaz).
        if (card.CoursePoints.Count != rows.Count)
        {
            card.CoursePoints.Clear();
            foreach (var row in rows) card.CoursePoints.Add(row);
        }
        else
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (card.CoursePoints[i] != rows[i]) card.CoursePoints[i] = rows[i];
            }
        }
        card.CourseIsDefault = course.IsDefault;
    }

    /// <summary>
    /// Revizyon 12 / 71: bağlantı göstergesi (READER RENK STANDARDI). Yeşil = gerekli tüm reader'lar bağlı ve saati doğrulanmış; kırmızı = hepsi bağlı ama
    /// saat eşit değil / doğrulanmadı (simülasyon dahil); siyah = biri bile bağlı değil ya da hiç reader atanmamış.
    /// </summary>
    private void RefreshLink(RaceCard card, EventRuntime rt)
    {
        var s = rt.GetRaceLinkStatus(card.Id);
        card.LinkBrush = OpsStatus.LightBrush(s.Light);
        card.LinkTip = s.State switch
        {
            RaceLinkState.Online => En ? $"All required readers online ({s.Online}/{s.Total})" : $"Gerekli tüm reader'lar online ({s.Online}/{s.Total})",
            RaceLinkState.Offline => En ? $"A reader is offline or not verified ({s.Online}/{s.Total} online)" : $"Reader offline ya da doğrulanmamış ({s.Online}/{s.Total} online)",
            RaceLinkState.ClockUnverified => En ? $"All readers connected, but a reader clock is not verified against the reference ({s.Online}/{s.Total})" : $"Reader'lar bağlı ama bir reader'ın saati referansla doğrulanmadı ({s.Online}/{s.Total})",
            RaceLinkState.NoReaders => En ? "No reader assigned to the course points" : "Parkur noktalarına reader atanmadı",
            _ => En ? $"Simulation: virtual readers, not a real connection ({s.Online}/{s.Total})" : $"Simülasyon: sanal reader'lar, gerçek bağlantı değil ({s.Online}/{s.Total})",
        };
    }

    /// <summary>Açık tüm parkur kartlarını hemen tazeler (düzenleme kaydedildikten sonra).</summary>
    public void RefreshAllCourses()
    {
        foreach (var card in Races)
        {
            if (card.IsExpanded) RefreshCourse(card);
        }
    }

    private void UpdateRaceCards()
    {
        var runtime = Runtime;
        if (runtime is null) return;
        // Açık parkur kartlarının geçiş sayıları ve reader atamaları 2 sn'de bir tazelenir (kapalı kartlar hiç hesaplanmaz).
        if (DateTime.UtcNow - _lastCourseRefresh > TimeSpan.FromSeconds(2))
        {
            _lastCourseRefresh = DateTime.UtcNow;
            foreach (var card in Races)
            {
                if (card.IsExpanded) RefreshCourse(card);
                if (card.IsRace) RefreshLink(card, runtime);
            }
        }
        var now = runtime.Now;
        var races = runtime.Engine.Races.ToDictionary(r => r.Id);
        foreach (var card in Races)
        {
            if (!card.IsRace || !races.TryGetValue(card.Id, out var race)) continue;
            var s = runtime.Engine.GetSummary(card.Id);
            card.Registered = s.Registered;
            card.Started = s.Started;
            card.Finished = s.Finished;
            // Revizyon 12: kartın ortasında resmi starttan beri geçen süre; yarış başlamadıysa --:--:--.
            TimeSpan? elapsed = race.GunTime is DateTime gun ? now - gun : null;
            card.ClockText = elapsed is { } el && el >= TimeSpan.Zero
                ? $"{(int)el.TotalHours:00}:{el.Minutes:00}:{el.Seconds:00}"
                : "--:--:--";
            card.ClockTip = race.GunTime is DateTime g
                ? Loc.T("Left.Gun") + " " + TimeFormat.ShowClock(g, withFraction: false)
                : (En ? "Race not started" : "Yarış başlamadı");
        }
        // Tüm Sporcular / Kayıtsız / Mesafesi Atanmamış: sonuç motorundaki (veritabanından yüklenen) kayıtlardan sayılır.
        var counts = runtime.Engine.GetPanelCounts();
        foreach (var card in Races)
        {
            var s = card.Id switch
            {
                RaceCard.AllId => counts.All,
                RaceCard.UnregisteredId => counts.Unregistered,
                RaceCard.UnassignedId => counts.Unassigned,
                _ when card.IsGroup => counts.Groups.GetValueOrDefault(card.GroupId) ?? new RaceSummary(0, 0, 0, 0),
                _ => null,
            };
            if (s is null) continue;
            card.Registered = s.Registered;
            card.Started = s.Started;
            card.Finished = s.Finished;
        }
    }

    private void UpdateReaderRows()
    {
        var runtime = Runtime;
        if (runtime is null) return;
        bool sim = runtime.DataClass == DataClass.Sim;
        foreach (var row in Readers)
        {
            var g = row.Group;
            var r = g.Primary;
            row.Name = g.Name;
            int sources = g.Members.Count;
            if (r is null)
            {
                // Revizyon 25: yalnızca ham veri dosyası kaynakları — bağlanılacak cihaz yok; IP / port / bilgisayar kaynakta yok ("—").
                row.Sub = $"{PointName(g.Members[0].Config.PointId)} · {(En ? $"{sources} file source(s) · IP / port —" : $"{sources} dosya kaynağı · IP / port —")}";
                (row.StateText, row.StateBrush) = ("OFFLINE", OpsStatus.LightBrush(ReaderLightColor.Black));
                var s = runtime.GetGroupStats(g);
                row.Stats = $"{(En ? "stored" : "kayıtlı")} {s.DistinctReads:N0} · {ReaderGroupText.LastRead(s.LastReaderTime, runtime.Now)}";
                row.ActionVisibility = Visibility.Collapsed;
                continue;
            }
            string endpoint = sim ? (En ? "simulated" : "sanal") : $"{EventRuntime.KnownHost(r.Config) ?? "—"}:{EventRuntime.KnownPort(r.Config)?.ToString(CultureInfo.InvariantCulture) ?? "—"}";
            string extra = sources > 1 ? (En ? $" · {sources} sources" : $" · {sources} kaynak") : "";
            row.Sub = $"{PointName(r.Config.PointId)} · {endpoint}{extra}";
            // Revizyon 71: READER RENK STANDARDI. Grupta EN KÖTÜ durumdaki fiziksel reader gösterilir (biri bağlı değilken yeşil görünmez).
            var worst = g.Physical.Select(x => runtime.GetReaderLight(x)).OrderBy(l => l.Color).First();
            (row.StateText, row.StateBrush) = (worst.Color switch
            {
                ReaderLightColor.Green => "ONLINE",
                ReaderLightColor.Red => En ? "CLOCK?" : "SAAT ?",
                _ => r.State is ConnectionState.Connecting or ConnectionState.Reconnecting ? Loc.T("Conn.Connecting") : "OFFLINE",
            }, OpsStatus.LightBrush(worst.Color));
            long lines = g.Physical.Sum(x => x.Lines);
            if (sources == 1 && (lines > 0 || r.TagReads == 0))
            {
                string last = r.LastReadUtc is DateTime t ? TimeFormat.ShowClock(ToDisplayZone(t), withFraction: false) : "—";
                row.Stats = $"{lines:N0} · {last}";
            }
            else
            {
                // Bu oturumda canlı satır yoksa ya da birden çok kaynak varsa kayıtlı geçmiş (mükerrersiz okuma · gerçek son chip geçişi).
                var s = runtime.GetGroupStats(g);
                row.Stats = $"{(En ? "stored" : "kayıtlı")} {s.DistinctReads:N0} · {ReaderGroupText.LastRead(s.LastReaderTime, runtime.Now)}";
            }
            row.ActionVisibility = Visibility.Visible;
            row.ActionText = Loc.T(r.State == ConnectionState.Disconnected ? "Right.Connect" : "Right.Disconnect");
        }
    }

    private string _readerShape = "";

    /// <summary>Reader kayıtlarının yapısı (kimlik, nokta, kaynak türü); değişince sağ panel satırları yeniden kurulur.</summary>
    private static string ReaderShape(EventRuntime runtime) =>
        string.Join(";", runtime.Readers.Select(r => $"{r.Config.Id}:{r.Config.PointId}:{r.Config.Host}:{r.Config.Name}"));

    private void DrainLiveReads(EventRuntime runtime)
    {
        int cap = Settings.LiveViewItems;
        while (runtime.LiveReads.TryDequeue(out var read))
        {
            // Yoğun akışta yalnızca son satırlar gösterilir; hepsi veritabanındadır.
            if (runtime.LiveReads.Count > MaxPasses) continue;
            if (read.Parsed.Kind == RecordKind.ReaderReport) continue;

            PassRow row;
            string point = PointName(read.PointId);
            if (read.Parsed.Kind == RecordKind.TagRead && read.Parsed.Tag is { } tag)
            {
                bool bad = !read.Parsed.LrcOk;
                bool unknown = !bad && read.Bib is null;
                row = new PassRow(TimeFormat.ShowClock(tag.ReaderTime), tag.TagId, read.Bib ?? "", read.Name ?? "", point, read.ReaderName,
                    bad ? Loc.T("Live.BadLrc") : unknown ? Loc.T("Live.Unknown") : "",
                    bad ? Theme.Brush("RedBrush") : unknown ? Amber : TextBrush);
                if (!bad) SysLastRead = row.Time;
            }
            else
            {
                row = new PassRow(TimeFormat.ShowClock(ToDisplayZone(read.PcUtc)), "", "", read.Parsed.Raw.Length > 40 ? read.Parsed.Raw[..40] : read.Parsed.Raw,
                    point, read.ReaderName, Loc.T("Live.Unrecognized"), Theme.Brush("RedBrush"));
            }
            Passes.Insert(0, row);
            RecentPasses.Insert(0, row);
            _lastLiveUtc = DateTime.UtcNow;
        }
        while (Passes.Count > MaxPasses) Passes.RemoveAt(Passes.Count - 1);
        while (RecentPasses.Count > cap) RecentPasses.RemoveAt(RecentPasses.Count - 1);
        if (Settings.AutoClearLiveView && RecentPasses.Count > 0 && (DateTime.UtcNow - _lastLiveUtc).TotalSeconds >= Settings.AutoClearSeconds)
        {
            RecentPasses.Clear(); // Yalnızca ekran listesi; kayıtlar veritabanında durur.
            Passes.Clear();
        }
    }

    private void UpdateStatus(EventRuntime runtime)
    {
        var engine = runtime.Engine;
        bool sim = runtime.DataClass == DataClass.Sim;
        BarMode = sim ? (En ? "SIMULATION MODE" : "SİMÜLASYON MODU") : (En ? "REAL DEVICES" : "GERÇEK CİHAZ");
        BarModeBrush = sim ? Amber : _ok;
        BarAthletes = engine.AthleteCount.ToString("N0");
        BarMatched = engine.MatchedChipCount.ToString("N0");
        BarRaw = runtime.Db.RawCount.ToString("N0");
        BarProcessed = engine.ProcessedReads.ToString("N0");
        BarResults = engine.FinishedCount.ToString("N0");
        int connected = runtime.ConnectedCount, total = runtime.Readers.Count;
        SysReaders = $"{connected} / {total}";
        SysReadersBrush = OpsStatus.TextBrush(OpsStatus.LightBrush(ReaderStatusStandard.Worst(runtime.Readers.Where(x => !EventRuntime.IsFileReader(x.Config)).Select(x => runtime.GetReaderLight(x).Color))));
        SysQueue = runtime.PendingLines.ToString("N0");
        BarLastRecord = runtime.LastRecordUtc is DateTime t ? TimeFormat.ShowClock(ToDisplayZone(t), withFraction: false) : "—";
        BarDb = Loc.T(runtime.DatabaseOk ? "Bar.DbOk" : "Bar.DbError");
        BarDbBrush = runtime.DatabaseOk ? _ok : _err;
        var now = runtime.Now;
        BarClockLabel = sim ? Loc.F("Bar.SimClock", runtime.ClockSpeed) : Loc.T("Bar.Clock");
        BarClock = now.ToString(Settings.DateFormat, CultureInfo.InvariantCulture) + "  " + TimeFormat.ShowClock(now, withFraction: false);
        UnknownCount = engine.UnknownTagCount;
        InvalidCount = runtime.InvalidLines;
        CountText = Loc.F("Table.Count", _visibleCount ?? Rows.Count, Rows.Count);
        if (!runtime.DatabaseOk) SetStatus("YEREL KAYIT HATASI — veriler diske yazılamıyor! Ayrıntı: Sistem Uyarıları.", isError: true);
    }

    /// <summary>Görünüm süzüldükten sonra görünen satır sayısını bildirir.</summary>
    public void ReportVisibleCount(int count) => _visibleCount = count;

    private void OnLogEntry(LogEntry entry)
    {
        _dispatcher.BeginInvoke(() =>
        {
            string detail = string.IsNullOrEmpty(entry.Detail) ? "" : " — " + entry.Detail.Split('\n')[0].Trim();
            string time = entry.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            var (level, brush) = entry.Level switch
            {
                LogLevel.Hata => (En ? "ERROR" : "HATA", Theme.Brush("RedBrush")),
                LogLevel.Uyari => (En ? "WARN" : "UYARI", Amber),
                _ => (En ? "INFO" : "BİLGİ", TextBrush),
            };
            LogRows.Insert(0, new LogRow(time, level, entry.Message + detail, brush));
            while (LogRows.Count > MaxLogRows) LogRows.RemoveAt(LogRows.Count - 1);

            // Sistem Uyarıları: hata ve uyarılar; ayrıca yeniden bağlanma bilgisi (mavi).
            bool reconnect = entry.Level == LogLevel.Bilgi && entry.Message.Contains("yeniden bağlandı", StringComparison.Ordinal);
            if (entry.Level != LogLevel.Bilgi || reconnect)
            {
                Warnings.Insert(0, new LogRow(time, level, entry.Message + detail, reconnect ? Info : brush));
                while (Warnings.Count > 100) Warnings.RemoveAt(Warnings.Count - 1);
            }
        });
    }

    private void OnLanguageChanged()
    {
        BuildStatusFilters();
        RaiseEventProperties();
        if (Runtime is not null) _structureDirty = true;
        else RowsReloaded?.Invoke();
    }

    // ---- Ayarların uygulanması ----
    /// <summary>Ayarlar penceresinden gelen yeni genel ayarları kaydeder ve çalışan uygulamaya uygular.</summary>
    public void ApplySettings(AppSettings updated)
    {
        var old = Settings;
        updated.Normalize();
        // Pencerenin kendi yönettiği alanlar taslakta eskimiş olabilir; güncel olanı koru.
        updated.LastEventPath = old.LastEventPath;
        updated.ColumnWidths = old.ColumnWidths;
        updated.ColumnOrder = old.ColumnOrder;
        updated.SortKey = old.SortKey;
        updated.SortDescending = old.SortDescending;
        updated.ResultSortByEvent = old.ResultSortByEvent;
        updated.NavExpanded = old.NavExpanded;
        Settings = updated;
        SaveSettings();
        LogCriticalChanges(old, updated);
        OnCentralSettingsChanged(old, updated);

        ApplyDisplayOptions();
        if (Runtime is { } runtime)
        {
            runtime.TagThreads = updated.TagThreads;
            runtime.ReadOnly = updated.ReadOnly;
        }
        _rightPanelVisible = updated.RightPanelVisible;
        Raise(nameof(RightPanelVisible));
        Loc.Instance.SetLanguage(updated.Language);
        RaiseEventProperties();
        RowsReloaded?.Invoke(); // zaman biçimi, sütunlar ve cinsiyet göstergesi için tabloyu yeniden kur
        SettingsApplied?.Invoke();
    }

    private void ApplyDisplayOptions()
    {
        TimeFormat.Display = new TimeDisplayOptions
        {
            Use24Hour = Settings.Use24Hour, DateFormat = Settings.DateFormat, ClockDecimals = Settings.ClockDecimals,
            GunDecimals = Settings.GunDecimals, ChipDecimals = Settings.ChipDecimals, LapDecimals = Settings.LapDecimals,
        };
        bool colorblind = Settings.StatusColors == "colorblind";
        _ok = colorblind ? Theme.Brush("InfoBrush") : Theme.Brush("GreenBrush");
        _err = colorblind ? Theme.Brush("AccentBrush") : Theme.Brush("RedBrush");
        try
        {
            _displayZone = Settings.TimeZoneId.Length == 0 ? TimeZoneInfo.Local : TimeZoneInfo.FindSystemTimeZoneById(Settings.TimeZoneId);
        }
        catch (Exception)
        {
            _displayZone = TimeZoneInfo.Local;
        }
        LoadLogo();
    }

    /// <summary>Bilgisayarın alış zamanını (UTC) seçilen saat dilimine çevirir. Reader zamanlarına uygulanmaz.</summary>
    public DateTime ToDisplayZone(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), _displayZone);

    private void LoadLogo()
    {
        LogoSource = null;
        try
        {
            if (Settings.CompanyLogoPath is { Length: > 0 } path && System.IO.File.Exists(path))
            {
                var image = new System.Windows.Media.Imaging.BitmapImage();
                image.BeginInit();
                image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; // dosyayı kilitleme
                image.UriSource = new Uri(path);
                image.DecodePixelHeight = 96;
                image.EndInit();
                image.Freeze();
                LogoSource = image;
            }
        }
        catch (Exception ex)
        {
            _log.Warn("Şirket logosu yüklenemedi", ex.Message);
        }
        Raise(nameof(LogoSource));
        Raise(nameof(LogoVisibility));
    }

    private void LogCriticalChanges(AppSettings old, AppSettings now)
    {
        void Check<T>(string name, T before, T after)
        {
            if (!EqualityComparer<T>.Default.Equals(before, after)) _log.Warn($"AYAR DEĞİŞTİ: {name}: \"{before}\" → \"{after}\"");
        }
        Check("Yarış klasörü", old.BaseFolder ?? "", now.BaseFolder ?? "");
        Check("Varsayılan tag cooldown (sn)", old.TagCooldownSeconds, now.TagCooldownSeconds);
        Check("Yeni yarışlar için Start Geçiş Penceresi (sn)", old.StartWindowSeconds, now.StartWindowSeconds);
        Check("Tag iş parçacığı", old.TagThreads, now.TagThreads);
        Check("Salt okunur mod", old.ReadOnly, now.ReadOnly);
        Check("Katı yükleme", old.LoadStrict, now.LoadStrict);
        Check("Otomatik yedekleme", old.AutoBackup, now.AutoBackup);
        Check("Yedekleme sıklığı (dk)", old.BackupIntervalMinutes, now.BackupIntervalMinutes);
        Check("Yedekleme klasörü", old.BackupFolder ?? "", now.BackupFolder ?? "");
        Check("Saklanacak yedek sayısı", old.BackupKeep, now.BackupKeep);
        Check("Tema", old.Theme, now.Theme);
        Check("Merkezi sunucu adresi", old.CentralServerUrl, now.CentralServerUrl);
        Check("Otomatik envanter senkronizasyonu", old.CentralAutoSync, now.CentralAutoSync);
        Check("Envanter senkronizasyon aralığı (sn)", old.CentralSyncIntervalSeconds, now.CentralSyncIntervalSeconds);
    }

    /// <summary>Revizyon 21: dışa aktarma varsayılan klasörü — yarış klasöründeki yarışta &lt;yarış&gt;xport, eski .tcc yarışında genel Export.</summary>
    public string ExportDir => Runtime?.RaceFolderPath is { } raceFolder ? System.IO.Path.Combine(raceFolder, RaceFolder.ExportDir) : Paths.ExportDir;

    public string BackupDir => string.IsNullOrWhiteSpace(Settings.BackupFolder) ? Paths.DefaultBackupDir : Settings.BackupFolder!;

    private string _lastReaderDataStatus = "";

    private void AutoBackupIfDue(EventRuntime runtime)
    {
        // Revizyon 21: yarış klasöründeki yarış kendi Backup klasörüne yedeklenir (EventRuntime.FolderTick); sıklık ve sayı Ayarlar'dan.
        if (runtime.RaceFolderPath is not null)
        {
            runtime.FolderBackupMinutes = Settings.AutoBackup ? Settings.BackupIntervalMinutes : 0;
            runtime.FolderBackupKeep = Settings.BackupKeep;
            return;
        }
        if (!Settings.AutoBackup || _backupRunning) return;
        if ((DateTime.UtcNow - _lastBackupUtc).TotalMinutes < Settings.BackupIntervalMinutes) return;
        _lastBackupUtc = DateTime.UtcNow;
        long raw = runtime.Db.RawCount;
        if (raw == _rawAtLastBackup) return; // Son yedekten beri yeni veri yok.
        _rawAtLastBackup = raw;
        _ = BackupNowAsync();
    }

    /// <summary>Açık yarışın yedeğini arka planda alır; dosya yolunu (ya da hata olursa null) döner.</summary>
    public async Task<string?> BackupNowAsync()
    {
        var runtime = Runtime;
        if (runtime is null || _backupRunning) return null;
        _backupRunning = true;
        string dir = runtime.RaceFolderPath is { } raceFolder ? System.IO.Path.Combine(raceFolder, RaceFolder.BackupDir) : BackupDir;
        int keep = Settings.BackupKeep;
        try
        {
            string path = await Task.Run(() => runtime.Backup(dir, keep));
            SetStatus((En ? "Backup created: " : "Yedek alındı: ") + path);
            return path;
        }
        catch (Exception ex)
        {
            _log.Error("Yedekleme başarısız", ex);
            SetStatus("YEDEKLEME BAŞARISIZ: " + ex.Message, isError: true);
            return null;
        }
        finally
        {
            _backupRunning = false;
        }
    }

    public void SaveSettings()
    {
        try
        {
            Settings.Save(Paths.SettingsPath);
        }
        catch (Exception ex)
        {
            _log.Warn("Ayarlar kaydedilemedi", ex.Message);
        }
    }

    public void RequestRefresh()
    {
        Runtime?.RecalculateNow();
        MarkFilterDirty(immediate: true);
        SetStatus(Loc.T("Msg.Refreshed"));
    }
}
