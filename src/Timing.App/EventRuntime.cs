using System.Collections.Concurrent;
using System.Globalization;
using System.Threading.Channels;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Simulator;
using Timing.Storage;

namespace Timing.App;

public sealed class RuntimeOptions
{
    /// <summary>Yarış dosyasında kayıtlı değer yoksa kullanılacak tag cooldown.</summary>
    public TimeSpan CrossingGap { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>Revizyon 36: yeni yarışın genel Start Geçiş Penceresi (Ayarlar → Genel; varsayılan 15:00). Açılan yarışta YBT.db değeri kullanılır.</summary>
    public TimeSpan StartWindow { get; init; } = TimeSpan.FromMinutes(15);
    /// <summary>Satır çözümleme iş parçacığı sayısı (diske yazma her zaman tek ve sıralıdır).</summary>
    public int TagThreads { get; init; } = 3;
    public bool ReadOnly { get; init; }
    public bool AutoReconnect { get; init; } = true;
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public IReadOnlyList<TimeSpan>? Backoff { get; init; }
    /// <summary>Simülasyon yarışlarında saatin hızlanma katsayısı (60 = 1 saniyede 1 dakika).</summary>
    public double SimSpeed { get; init; } = 60;
    public int SimSeed { get; init; } = 2026;
    /// <summary>Revizyon 21: yarış klasörü servisleri (ReaderData izleme, metin dosyaları, QuickExport, klasör yedeği). Toplu aktarım / kurtarma sırasında kapalı.</summary>
    public bool FolderServices { get; init; } = true;
    /// <summary>Revizyon 21: yarış klasörünün Backup klasörüne otomatik yedek sıklığı (dakika; 0 = kapalı).</summary>
    public int BackupIntervalMinutes { get; init; } = 10;
    public int BackupKeep { get; init; } = 5;
    /// <summary>Revizyon 21: QuickExport.csv en sık bu aralıkla yeniden yazılır (her okumada değil).</summary>
    public TimeSpan QuickExportInterval { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>Revizyon 21: açık yarışın klasörü bulunamazken canlı ham kayıtların geçici klasörü (yarış arşivinde DEĞİL). Boşsa uygulama verisi altında "Gecici".</summary>
    public string? TempRoot { get; init; }

    internal RuntimeOptions WithoutFolderServices() => new()
    {
        CrossingGap = CrossingGap, StartWindow = StartWindow, TagThreads = TagThreads, ReadOnly = ReadOnly, AutoReconnect = AutoReconnect, ConnectTimeout = ConnectTimeout,
        Backoff = Backoff, SimSpeed = SimSpeed, SimSeed = SimSeed, FolderServices = false, BackupIntervalMinutes = BackupIntervalMinutes,
        BackupKeep = BackupKeep, QuickExportInterval = QuickExportInterval, TempRoot = TempRoot,
    };
}

public sealed record LiveRead(DateTime PcUtc, string ReaderName, int PointId, ParsedLine Parsed, string? Bib, string? Name);

/// <summary>Reader'a ait bağlantı/hata olayı (yalnızca bu oturumda, bellekte tutulur; ayrıntı genel hata kaydında da vardır).</summary>
public sealed record ReaderEvent(DateTime Utc, bool IsError, string Message);

/// <summary>Bir reader'ın çalışma anındaki durumu.</summary>
public sealed class ReaderRuntime(ReaderConfig config)
{
    private const int MaxEvents = 300;
    private long _lines;
    private long _tagReads;
    private readonly ConcurrentQueue<ReaderEvent> _events = new();

    /// <summary>Bu reader'dan kaydedilmiş toplam chip okuma sayısı (açılışta ham kayıtlardan sayılır).</summary>
    public long TagReads => Interlocked.Read(ref _tagReads);
    /// <summary>Son chip okumasının bilgisayara ulaştığı an (UTC).</summary>
    public DateTime? LastTagPcUtc { get; internal set; }
    /// <summary>Son chip okumasında reader'ın kendi ürettiği zaman (reader saati, değiştirilmeden).</summary>
    public DateTime? LastTagReaderTime { get; internal set; }
    public string? LastTagId { get; internal set; }
    public IReadOnlyList<ReaderEvent> Events => [.. _events];
    internal void AddTagRead(DateTime pcUtc, DateTime? readerTime, string tagId)
    {
        Interlocked.Increment(ref _tagReads);
        LastTagPcUtc = pcUtc;
        LastTagReaderTime = readerTime;
        LastTagId = tagId;
    }
    internal void InitTagReads(long count, StoredRead? last)
    {
        Interlocked.Exchange(ref _tagReads, count);
        if (last is null) return;
        LastTagPcUtc = last.PcReceivedUtc;
        LastTagReaderTime = last.ReaderTime;
        LastTagId = last.TagId;
    }
    internal void AddEvent(bool isError, string message)
    {
        _events.Enqueue(new ReaderEvent(DateTime.UtcNow, isError, message));
        while (_events.Count > MaxEvents && _events.TryDequeue(out _))
        {
        }
    }

    public ReaderConfig Config { get; internal set; } = config;
    public ConnectionState State { get; internal set; } = ConnectionState.Disconnected;
    public string? Detail { get; internal set; }
    public string? LastError { get; internal set; }
    public DateTime? LastReadUtc { get; internal set; }
    /// <summary>Son başarılı bağlantı anı (UTC).</summary>
    public DateTime? LastConnectedUtc { get; internal set; }
    /// <summary>Bu oturumda görülen bağlantı hatası / kopma sayısı.</summary>
    public int ErrorCount { get; internal set; }
    internal ScenarioTransport? SimTransport { get; set; }
    public long Lines => Interlocked.Read(ref _lines);
    internal ReaderSession? Session { get; set; }

    /// <summary>Revizyon 54: bağlantı oturumu açık mı (bağlı ya da bağlanmaya çalışıyor).</summary>
    public bool HasSession => Session is not null;
    internal void AddLines(int n) => Interlocked.Add(ref _lines, n);
}

/// <summary>
/// Açık bir yarışın çalışma katmanı: veritabanı, sonuç motoru, reader bağlantıları ve veri işleme hattı.
/// Arayüzden bağımsızdır; ileride Windows servisi (Timing Agent) ya da sunucu tarafından aynen kullanılabilir.
///
/// Veri hattı: reader'lar → kuyruk → (çözümle → diske yaz → sonuç motoruna uygula). Bir okuma diske
/// yazılmadan sonuçlara yansımaz. Sonuçlar arka planda, kısa aralıklarla yeniden hesaplanır.
/// </summary>
public sealed partial class EventRuntime : IAsyncDisposable
{
    private readonly AppLog _log;
    private readonly RuntimeOptions _options;
    private readonly Channel<(ReaderRuntime Reader, ReceivedLine Line)> _channel =
        Channel.CreateUnbounded<(ReaderRuntime, ReceivedLine)>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _cts = new();
    private int _disposed;
    private readonly Lock _applyGate = new();
    private readonly List<ReaderRuntime> _readers = [];
    private readonly Task _ingestTask;
    private readonly Task _recalcTask;
    private readonly SimClock? _simClock;
    private Dictionary<int, int> _readerPoint = [];
    private long _lastRecordUtcTicks;
    private RaceLock? _raceLock; // Revizyon 49: aynı yarış iki örnekte açılamaz
    private long _invalidLines;
    private readonly Dictionary<int, int> _invalidByReader = []; // Revizyon 49: reader başına hatalı paket sayısı (_applyGate altında)
    private int _unknownWarnings;
    private long _enqueued;
    private long _done;
    private volatile bool _dbOk = true;

    private EventRuntime(EventDatabase db, AppLog log, RuntimeOptions options)
    {
        Db = db;
        _log = log;
        _options = options;
        int stored = int.TryParse(db.GetSetting(CooldownKey), out int s) ? s : 0;
        Engine = new RaceEngine(stored > 0 ? TimeSpan.FromSeconds(stored) : options.CrossingGap);
        TagThreads = options.TagThreads;
        ReadOnly = options.ReadOnly;
        LoadStartWindow();
        if (db.DataClass == DataClass.Sim) _simClock = new SimClock(options.SimSpeed);
        foreach (var r in db.GetReaders())
        {
            var runtime = new ReaderRuntime(r);
            runtime.InitTagReads(db.CountTagReadsForReader(r.Id), db.LatestTagReadsForReader(r.Id, 1).FirstOrDefault());
            _readers.Add(runtime);
        }
        Rebuild();
        _ingestTask = Task.Run(IngestLoopAsync);
        _recalcTask = Task.Run(RecalcLoopAsync);
    }

    public EventDatabase Db { get; }
    public RaceEngine Engine { get; }
    public DataClass DataClass => Db.DataClass;
    public string Name => Db.Name;

    /// <summary>Uygulama kaydına bilgi satırı yazar (dışa aktarma gibi yardımcı işlemler için).</summary>
    public void LogInfo(string message) => _log.Info(message);

    private int _bulk;

    /// <summary>
    /// Toplu veri işlemi (sporcu listesi kaydı, Tag List onayı, sonuçların ham okumalardan yeniden kurulması) sürüyor mu?
    /// Bu işlemler veritabanı ve sonuç motoru kilitlerini uzun süre tutar; arayüzün periyodik yenilemesi bu sırada
    /// kilit beklememek (donmamak) için okuma yapmaz. Ham okumalar kanalda bekler, kaybolmaz.
    /// </summary>
    public bool IsBulkUpdating => Volatile.Read(ref _bulk) > 0;

    private BulkScope BeginBulk()
    {
        Interlocked.Increment(ref _bulk);
        return new BulkScope(this);
    }

    private readonly struct BulkScope(EventRuntime owner) : IDisposable
    {
        public void Dispose() => Interlocked.Decrement(ref owner._bulk);
    }

    public void LogWarn(string message, string? detail = null) => _log.Warn(message, detail);

    /// <summary>Hata ayrıntısı (istisna türü, ileti ve yığın izi) yarışın hata kaydına yazılır.</summary>
    public void LogError(string message, Exception? ex) => _log.Error(message, ex);

    private const string CooldownKey = "cooldown_seconds";

    /// <summary>Satır çözümleme iş parçacığı sayısı; çalışırken değiştirilebilir.</summary>
    public int TagThreads { get; set; }

    /// <summary>Salt okunur mod: reader bağlanamaz, hiçbir kayıt değiştirilemez; yalnız görüntüleme ve dışa aktarma.</summary>
    public bool ReadOnly { get; set; }

    /// <summary>En az bir reader bağlı ya da bağlanmaya çalışıyor (yarış "etkin").</summary>
    public bool HasActiveReaders => Readers.Any(r => r.Session is not null);

    /// <summary>Bu yarışın varsayılan tag cooldown süresi (saniye).</summary>
    public int CooldownSeconds => (int)Engine.CrossingGap.TotalSeconds;

    private void EnsureWritable()
    {
        if (ReadOnly) throw new InvalidOperationException("Salt okunur mod açık; değişiklik yapılamaz (Ayarlar → Genel).");
    }
    public ConcurrentQueue<LiveRead> LiveReads { get; } = new();

    /// <summary>Yarışın "şimdi"si: gerçek yarışta bilgisayar saati, simülasyonda hızlandırılmış simülasyon saati.</summary>
    public DateTime Now => _simClock?.Now ?? DateTime.Now;

    public double ClockSpeed => _simClock?.Speed ?? 1;
    public bool DatabaseOk => _dbOk;
    public long InvalidLines => Interlocked.Read(ref _invalidLines);
    /// <summary>Alınmış ama henüz diske yazılıp işlenmemiş satır sayısı.</summary>
    public long PendingLines => Interlocked.Read(ref _enqueued) - Interlocked.Read(ref _done);

    public DateTime? LastRecordUtc
    {
        get
        {
            long t = Interlocked.Read(ref _lastRecordUtcTicks);
            return t == 0 ? null : new DateTime(t, DateTimeKind.Utc);
        }
    }

    public IReadOnlyList<ReaderRuntime> Readers
    {
        get { lock (_readers) return [.. _readers]; }
    }

    public event Action<IReadOnlyList<AthleteResult>>? ResultsChanged;

    /// <summary>
    /// Revizyon 33 (Spiker Ekranı): bağlı bir reader'dan CANLI gelen ve bir sporcuya eşleşen chip okuması sonuç motoruna işlendikten
    /// hemen sonra çağrılır (chip, nokta, reader zamanı). Yalnızca reader bağlantı döngüsünden çağrılır: sonradan içe aktarılan
    /// dosyalar (USB / Çevrimdışı Dosya, ReaderData, FSLS klasörü) ve açılıştaki yeniden kurulum bu olayı TETİKLEMEZ.
    /// Dinleyici okuma akışını yavaşlatmamalıdır (yalnızca kuyruğa ekler); dinleyici hatası akışı durdurmaz.
    /// </summary>
    public event Action<string, int, DateTime>? LiveTagApplied;

    public event Action? StructureChanged;
    public event Action<ReaderRuntime>? ReaderChanged;

    // ---------------- oluşturma / açma ----------------
    public static EventRuntime CreateNew(string path, string name, DataClass dataClass, AppLog log, RuntimeOptions options, SampleData.Set? sample = null)
    {
        if (sample is not null && dataClass != DataClass.Sim)
        {
            throw new InvalidOperationException("Örnek (sahte) veri yalnızca simülasyon yarışına yüklenebilir.");
        }
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } dir) Directory.CreateDirectory(dir); // yeni yarışın klasörü (EventDatabase.Create de oluşturur)
        var raceLock = RaceLock.Acquire(path); // Revizyon 49: yarış aynı anda tek örnekte açık
        EventDatabase db;
        try
        {
            db = EventDatabase.Create(path, name, dataClass);
        }
        catch
        {
            raceLock.Dispose();
            throw;
        }
        // Tag cooldown yarışa özeldir: oluşturulurken yarış dosyasına yazılır; genel varsayılan sonradan değişse de bu yarış etkilenmez.
        db.SetSetting(CooldownKey, ((int)options.CrossingGap.TotalSeconds).ToString(CultureInfo.InvariantCulture));
        // Revizyon 29: yeni yarış (eski program aktarımı dahil) güncel kurallarla işlenir; ilk açılışta gereksiz yeniden işleme / yedek yapılmaz.
        db.SetSetting(ProcessingVersionKey, ProcessingVersion.ToString(CultureInfo.InvariantCulture));
        // Revizyon 77: yeni yarış (eski program aktarımı dahil) e-posta / telefonu içe aktarmada alır; açılış tamamlaması gerekmez (sonradan elle
        // silinen alan yeniden doldurulmaz).
        db.SetSetting(ContactsR77Key, "1");
        // Revizyon 36: yeni yarış genel ayardaki Start Geçiş Penceresini alır (sonradan genel ayar değişse de bu yarış etkilenmez).
        db.SetSetting(StartWindowKey, ((int)options.StartWindow.TotalSeconds).ToString(CultureInfo.InvariantCulture));
        try
        {
            if (sample is not null)
            {
                foreach (var r in sample.Races) db.SaveRace(r);
                foreach (var g in sample.Groups) db.SaveGroup(g);
                foreach (var p in sample.Points) db.SavePoint(p);
                foreach (var r in sample.Readers) db.SaveReader(r);
                db.SaveAthletes(sample.Athletes);
            }
            else
            {
                // Revizyon 15-B düzeltmesi: yalnızca Finish (Ana Makine) kendiliğinden oluşur; Start ve ara TP'leri kullanıcı ekler.
                db.SavePoint(new TimingPoint(0, "Finish", PointKind.Finish, 99, 0));
            }
            log.Info($"Yeni yarış oluşturuldu: \"{name}\" [{ClassLabel(dataClass)}] → {path} (kimlik {db.EventId})");
            var created = new EventRuntime(db, log, options);
            created._raceLock = raceLock;
            if (options.FolderServices && !created.ReadOnly)
            {
                created.StartFolderServices();
                // Revizyon 21: klasör ya da başlangıç dosyaları oluşturulamadıysa yarış "oluşturuldu" sayılmaz.
                if (created.RaceFolderPath is { } folder && RaceFolder.MissingParts(folder) is { Count: > 0 } missing)
                {
                    created.DisposeAsync().AsTask().GetAwaiter().GetResult();
                    log.Error($"Yeni yarışın klasörü tamamlanamadı: {folder}. Eksik: {string.Join(", ", missing)}");
                    throw new IOException($"Yarış klasörü oluşturulamadı ({folder}). Eksik: {string.Join(", ", missing)}. Yarış oluşturulmadı sayılır; ayrıntılar hata kayıtlarında.");
                }
            }
            return created;
        }
        catch
        {
            db.Dispose();
            raceLock.Dispose();
            throw;
        }
    }

    public static EventRuntime Open(string path, AppLog log, RuntimeOptions options)
    {
        // Revizyon 49: yarış aynı anda tek örnekte açık (şema yükseltmesinden de önce). Dosya yoksa kilit alınmaz; EventDatabase.Open eskisi gibi
        // FileNotFoundException verir ve taşınmış / silinmiş yarışın klasörü YENİDEN OLUŞTURULMAZ.
        var raceLock = File.Exists(path) ? RaceLock.Acquire(path) : null;
        EventDatabase db;
        try
        {
            db = EventDatabase.Open(path);
        }
        catch
        {
            raceLock?.Dispose();
            throw;
        }
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var runtime = new EventRuntime(db, log, options);
            runtime._raceLock = raceLock;
            runtime.EnsureMainFinish(); // Revizyon 15-B: Finish her yarışta bulunur (eski dosyada yoksa eklenir)
            try
            {
                runtime.UpgradeLegacyRaceIfNeeded(); // Revizyon 23: daha önce dönüştürülmüş eski yarış (bir kez, önce yedek alınır)
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                log.Error($"Eski yarış yeni kurallarla yeniden işlenemedi; yedek Backup klasöründe, bir sonraki açılışta yeniden denenecek: {path}", ex);
            }
            try
            {
                runtime.NormalizeReaderRecordsIfNeeded(); // Revizyon 25: "(dosya)" adları ve ham kaydı olmayan yapay reader kayıtları (bir kez, önce yedek)
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                log.Error($"Reader kayıtları düzeltilemedi; ham okumalar ve sonuçlar değişmedi, bir sonraki açılışta yeniden denenecek: {path}", ex);
            }
            try
            {
                runtime.NormalizeSharedStarts(); // Revizyon 52: ortak Start / Finish mesafesinde kalmış ayrı Start'lar parkurdan çıkar (nokta / okuma silinmez)
                runtime.AuditSharedCourses(); // Revizyon 53: ortak halılı her mesafede Start (0 m) + Finish satırı; yalnızca denetler, yazmaz
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                log.Error($"Ortak Start / Finish parkurları düzeltilemedi; parkurlar ve ham okumalar değişmedi, bir sonraki açılışta yeniden denenecek: {path}", ex);
            }
            try
            {
                runtime.ReprocessIfNeeded(); // Revizyon 29: işleme motoru sürümü eskiyse yeni kurallarla yeniden işleme (bir kez, önce yedek)
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
            {
                log.Error($"Yarış yeni kurallarla yeniden işlenemedi; ham okumalar değişmedi, yedek Backup klasöründe, bir sonraki açılışta yeniden denenecek: {path}", ex);
            }
            try
            {
                runtime.BackfillContactsIfNeeded(); // Revizyon 77: eksik e-posta / telefon yarış klasöründeki StartList / eski sporcu dosyasından (bir kez, önce yedek)
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
            {
                log.Error($"E-posta / telefon tamamlanamadı; sporcu kayıtları değişmedi, bir sonraki açılışta yeniden denenecek: {path}", ex);
            }
            log.Info($"Yarış açıldı: \"{db.Name}\" [{ClassLabel(db.DataClass)}], {runtime.Engine.AthleteCount} sporcu, {db.RawCount} ham kayıt, {sw.ElapsedMilliseconds} ms.");
            if (options.FolderServices) runtime.StartFolderServices();
            return runtime;
        }
        catch
        {
            db.Dispose();
            raceLock?.Dispose();
            throw;
        }
    }

    public static string ClassLabel(DataClass dataClass) => dataClass == DataClass.Sim ? "SİMÜLASYON" : "GERÇEK";

    /// <summary>
    /// Veri sınıfına göre taşıyıcı seçer. Gerçek yarış yalnızca TCP reader'a, simülasyon yarışı yalnızca
    /// sahte reader'a bağlanır; ikisi hiçbir koşulda karışmaz.
    /// </summary>
    public ILineTransport CreateTransport(ReaderConfig config)
    {
        if (DataClass == DataClass.Real)
        {
            // Revizyon 63: reader ile aynı alt ağda yerel adres varsa bağlantı oradan açılır (Ethernet'teki reader'a Wi-Fi üzerinden gidilmez).
            var local = System.Net.IPAddress.TryParse(config.Host.Trim(), out var ip) ? LocalRoute.SameSubnet(LocalAddresses(), ip).FirstOrDefault()?.Address : null;
            return new TcpLineTransport(config.Host, config.Port, TimeSpan.FromSeconds(Math.Clamp(config.ConnectTimeoutSeconds, 1, 60)), local);
        }
        var point = Engine.Points.FirstOrDefault(p => p.Id == config.PointId)
            ?? new TimingPoint(0, "?", PointKind.Checkpoint, 0, int.MaxValue);
        int salt;
        lock (_readers) salt = _readers.Where(r => r.Config.PointId == config.PointId).TakeWhile(r => r.Config.Id != config.Id).Count();
        var transport = new ScenarioTransport(config.Name, point, () => Engine.Races, () => Engine.Athletes, () => Now, _options.SimSeed, salt);
        lock (_readers)
        {
            if (_readers.FirstOrDefault(r => r.Config.Id == config.Id) is { } owner) owner.SimTransport = transport;
        }
        return transport;
    }

    // ---------------- yarış grupları ----------------
    private volatile IReadOnlyList<RaceGroup> _groups = [];

    /// <summary>Yarış grupları (Genel, Elite, Wheelchair…), sıralı. Parkur mesafesinden ve yaş kategorisinden bağımsızdır.</summary>
    public IReadOnlyList<RaceGroup> Groups => _groups;

    // ---------------- yeniden kurma ----------------
    /// <summary>Sonuç motorunu veritabanındaki tanımlardan ve tüm ham okumalardan baştan kurar.</summary>
    public void Rebuild() => Rebuild(null);

    /// <param name="progress">İsteğe bağlı ilerleme (yüzde): okunan ham kayıt / toplam ham kayıt. Ham kayıtlar yalnızca okunur.</param>
    public void Rebuild(IProgress<int>? progress)
    {
        using var bulk = BeginBulk();
        lock (_applyGate)
        {
            Engine.Load(Db.GetRaces(), Db.GetPoints(), Db.GetAthletes());
            PushCourses();
            _groups = Db.GetGroups();
            Engine.SetGroupStarts(_groups);
            lock (_readers) _readerPoint = _readers.ToDictionary(r => r.Config.Id, r => r.Config.PointId);
            var map = _readerPoint;
            long total = progress is null ? 0 : Db.RawCount, done = 0;
            var percent = new PercentReporter(progress, 0, 95);
            Db.StreamTagReads((readerId, tag, time) =>
            {
                Engine.ApplyRead(tag, map.GetValueOrDefault(readerId), time);
                if (progress is not null && (++done & 4095) == 0) percent.Report(done, total);
            });
            ApplyManualRecords(Db.GetManualEntries());   // Revizyon 34: manuel geçişler ve yetkili düzeltmeler
            Engine.Recalculate();
            progress?.Report(100);
        }
    }

    /// <summary>Revizyon 15: kayıtlı parkur sıralarını sonuç motoruna verir (Lap Time, F.Lap ve şüpheli etap için).</summary>
    private void PushCourses()
    {
        var map = Db.GetCoursePoints().GroupBy(c => c.RaceId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<int>)[.. g.OrderBy(c => c.SortOrder).ThenBy(c => c.PointId).Select(c => c.PointId)]);
        Engine.SetCourses(map);
    }

    // ---------------- reader yönetimi ----------------
    public ReaderRuntime SaveReader(ReaderConfig config)
    {
        EnsureWritable();
        if (config.Name.Trim().Length == 0) throw new ArgumentException("Reader adı boş olamaz.");
        if (DataClass == DataClass.Real)
        {
            // Revizyon 45: envanterden atanan reader'ın IP adresi henüz tanımlanmamış olabilir (sahte IP üretilmez) — kayıt geçerli, bağlantı kurulmaz.
            bool inventoryNoAddress = InventoryKeyOf(config) is not null && HasNoAddress(config);
            if (inventoryNoAddress)
            {
                config = config with { Host = "", Port = 0 };
            }
            else
            {
                if (config.Host.Trim().Length == 0 || Uri.CheckHostName(config.Host.Trim()) == UriHostNameType.Unknown)
                {
                    throw new ArgumentException("Geçerli bir reader IP adresi girin.");
                }
                if (config.Port is < 1 or > 65535) throw new ArgumentException("Port 1 ile 65535 arasında olmalı.");
                config = config with { Host = config.Host.Trim() };
            }
            // Revizyon 45: aynı envanter reader'ı yarışta tek kayıttır (iki bilgisayara / iki noktaya eş zamanlı atanamaz).
            if (InventoryKeyOf(config) is { } invKey
                && Readers.FirstOrDefault(r => r.Config.Id != config.Id && string.Equals(InventoryKeyOf(r.Config), invKey, StringComparison.OrdinalIgnoreCase)) is { } twin)
            {
                throw new ArgumentException($"\"{twin.Config.Name}\" ({invKey}) bu yarışta zaten kayıtlı; aynı reader ikinci kez atanamaz.");
            }
            // Revizyon 44: aynı bilgisayarda aynı IP:port ikinci cihaz kaydı olamaz (mükerrer cihaz). Farklı saha bilgisayarlarında aynı yerel IP olabilir.
            if (!IsFileReader(config) && !inventoryNoAddress)
            {
                string key = ComputerKey(config);
                var same = Readers.FirstOrDefault(r => r.Config.Id != config.Id && !IsFileReader(r.Config) && ComputerKey(r.Config) == key
                    && string.Equals(r.Config.Host.Trim(), config.Host, StringComparison.OrdinalIgnoreCase) && r.Config.Port == config.Port);
                if (same is not null)
                {
                    throw new ArgumentException($"Bu bilgisayarda {config.Host}:{config.Port} adresli reader zaten var (\"{same.Config.Name}\"). Aynı cihaz için ikinci kayıt açılmaz; " +
                                                "başka mesafede kullanmak için \"Ortak cihaz kullan\" seçin.");
                }
            }
        }
        else
        {
            config = config with { Host = "simülatör", Port = 0 };
        }

        ReaderRuntime? existing;
        lock (_readers) existing = _readers.FirstOrDefault(r => r.Config.Id == config.Id && config.Id != 0);
        if (existing is { Session: not null }) throw new InvalidOperationException("Bağlıyken reader ayarı değiştirilemez. Önce bağlantıyı kesin.");

        var saved = Db.SaveReader(config with { Name = config.Name.Trim() });
        bool pointChanged = existing is not null && existing.Config.PointId != saved.PointId;
        ReaderRuntime runtime;
        lock (_readers)
        {
            if (existing is null) _readers.Add(runtime = new ReaderRuntime(saved));
            else (runtime = existing).Config = saved;
            _readerPoint = _readers.ToDictionary(r => r.Config.Id, r => r.Config.PointId);
        }
        _log.Info($"Reader kaydedildi: {saved.Name} ({saved.Host}:{saved.Port})");
        if (pointChanged || existing is null) InvalidatePointRaw();
        if (pointChanged) Rebuild();
        StructureChanged?.Invoke();
        return runtime;
    }

    public bool DeleteReader(int readerId)
    {
        EnsureWritable();
        ReaderRuntime? runtime;
        lock (_readers) runtime = _readers.FirstOrDefault(r => r.Config.Id == readerId);
        if (runtime is null) return true;
        if (runtime.Session is not null) throw new InvalidOperationException("Bağlı reader silinemez. Önce bağlantıyı kesin.");
        if (!Db.DeleteReader(readerId)) return false;
        lock (_readers) _readers.Remove(runtime);
        InvalidatePointRaw();
        StructureChanged?.Invoke();
        return true;
    }

    /// <summary>Ham veri dosyasından oluşturulan bağlantısız reader kaydı (eski yarış kaynağı ya da ReaderData dosya reader'ı; adres 0.0.0.0).</summary>
    public static bool IsFileReader(ReaderConfig c) =>
        c.Host == "0.0.0.0" || (c.DeviceId?.StartsWith(SourceReaderPrefix, StringComparison.Ordinal) ?? false);

    /// <summary>Reader kayıtlarının geçmiş bilgilerini (kayıtlı chip okuma sayısı, son okuma) veritabanından yeniler (dosya içe aktarımından sonra).</summary>
    internal void RefreshReaderHistory()
    {
        foreach (var r in Readers) r.InitTagReads(Db.CountTagReadsForReader(r.Config.Id), Db.LatestTagReadsForReader(r.Config.Id, 1).FirstOrDefault());
    }

    public void Connect(int readerId)
    {
        ReaderRuntime? runtime;
        lock (_readers) runtime = _readers.FirstOrDefault(r => r.Config.Id == readerId);
        if (runtime is null || runtime.Session is not null) return;
        EnsureWritable();
        if (IsRemovedReader(readerId))
        {
            // Revizyon 54: yarıştan kaldırılmış reader (ham okumaları korunan kayıt) bağlanmaz; yeniden eklemek için "Reader Ekle".
            runtime.AddEvent(true, "Reader yarıştan kaldırıldı; bağlantı kurulmadı (yeniden eklemek için Reader Ekle).");
            return;
        }
        if (DataClass == DataClass.Real && IsFileReader(runtime.Config))
        {
            // Revizyon 23: eski yarışın kaynak dosyası / dosya reader'ı — bağlantı bilgisi doğrulanmadı; geçmiş bilgilerle bağlantı kurulmaz.
            runtime.AddEvent(true, "Bu kayıt ham veri dosyasından oluşturuldu; IP / port doğrulanmadı, cihaza bağlanılmaz.");
            _log.Warn($"Reader bağlantısı yapılmadı: \"{runtime.Config.Name}\" ham veri dosyasından oluşturulmuş kayıt (IP / port doğrulanmadı).");
            return;
        }

        if (DataClass == DataClass.Real && HasNoAddress(runtime.Config))
        {
            // Revizyon 45: envanterde IP adresi henüz tanımlanmamış reader — adres uydurulmaz, bağlantı kurulmaz.
            runtime.AddEvent(true, "Reader IP adresi henüz tanımlanmadı (cihaz envanteri); bağlantı kurulmadı.");
            _log.Warn($"Reader bağlantısı yapılmadı: \"{runtime.Config.Name}\" — IP adresi tanımlanmadı (cihaz envanteri).");
            return;
        }

        if (SameAddressSession(runtime) is { } other)
        {
            // Revizyon 44: farklı saha bilgisayarlarında aynı yerel IP olabilir; bu bilgisayardan aynı adrese ikinci bağlantı açılmaz (mükerrer okuma olmaz).
            string why = $"{runtime.Config.Host}:{runtime.Config.Port} adresine \"{other.Config.Name}\" ile zaten bağlantı var; ikinci bağlantı açılmadı.";
            runtime.AddEvent(true, why);
            _log.Warn($"Reader bağlantısı yapılmadı: \"{runtime.Config.Name}\" — {why}");
            return;
        }

        var config = runtime.Config;
        var options = new ReaderSessionOptions
        {
            AutoReconnect = _options.AutoReconnect && config.AutoReconnect,
            Backoff = _options.Backoff ?? new ReaderSessionOptions().Backoff,
        };
        var session = new ReaderSession(() => CreateTransport(config), options);
        session.StatusChanged += status =>
        {
            bool wasConnected = runtime.State == ConnectionState.Connected;
            runtime.State = status.State;
            // Revizyon 71: kopma / yeniden bağlanmada eski saat ölçümüyle yeşil gösterilmez; saat yeniden doğrulanır.
            if (wasConnected != (status.State == ConnectionState.Connected)) ForgetReaderClock(config.Id);
            runtime.Detail = status.RetryIn is TimeSpan wait
                ? string.Create(CultureInfo.InvariantCulture, $"deneme {status.Attempt}, {wait.TotalSeconds:0.#} sn")
                : status.Detail;
            if (status.State == ConnectionState.Connected)
            {
                runtime.LastError = null;
                bool again = runtime.LastConnectedUtc is not null;
                runtime.LastConnectedUtc = DateTime.UtcNow;
                _log.Info(again ? $"Reader yeniden bağlandı: {config.Name}" : $"Reader bağlandı: {config.Name}");
                runtime.AddEvent(false, again ? "Yeniden bağlandı" : "Bağlandı");
            }
            else if (status.State == ConnectionState.Connecting)
            {
                runtime.AddEvent(false, "Bağlanıyor" + (runtime.Detail is { Length: > 0 } d ? $" ({d})" : ""));
            }
            else if (status.State == ConnectionState.Disconnected)
            {
                runtime.AddEvent(false, "Bağlantı kapalı");
            }
            if (status.State == ConnectionState.Disconnected && ReferenceEquals(runtime.Session, session))
            {
                runtime.Session = null; // Otomatik yeniden bağlanma kapalıyken kendiliğinden bitti.
            }
            ReaderChanged?.Invoke(runtime);
        };
        session.ErrorOccurred += message =>
        {
            runtime.LastError = message;
            runtime.ErrorCount++;
            runtime.AddEvent(true, message);
            _log.Warn($"Reader bağlantı sorunu: {config.Name}", message);
            ReaderChanged?.Invoke(runtime);
        };
        session.LineReceived += line =>
        {
            Interlocked.Increment(ref _enqueued);
            if (!_channel.Writer.TryWrite((runtime, line)))
            {
                Interlocked.Increment(ref _done);
                _log.Error("Yarış kapanırken gelen satır işlenemedi", line.Raw);
            }
        };
        runtime.Session = session;
        session.Start();
    }

    public async Task DisconnectAsync(int readerId)
    {
        ReaderRuntime? runtime;
        lock (_readers) runtime = _readers.FirstOrDefault(r => r.Config.Id == readerId);
        var session = runtime?.Session;
        if (runtime is null || session is null) return;
        runtime.Session = null;
        await session.StopAsync().ConfigureAwait(false);
        runtime.State = ConnectionState.Disconnected;
        runtime.Detail = null;
        runtime.AddEvent(false, "Bağlantı operatör tarafından kesildi");
        _log.Info($"Reader bağlantısı kesildi: {runtime.Config.Name}");
        ReaderChanged?.Invoke(runtime);
    }

    /// <summary>
    /// Etkin reader'lara bağlanır. Revizyon 49: aynı IP:port birden çok bilgisayarda tanımlıysa (Revizyon 44: farklı saha ağlarında aynı yerel
    /// adres olabilir) YALNIZCA bu bilgisayarın kaydıyla bağlanılır — önceden en küçük Id'li kayıt bağlanıyor, başka noktanın okumaları yanlış noktaya
    /// yazılabiliyordu (<see cref="PlanConnectAll"/>).
    /// </summary>
    public void ConnectAll()
    {
        var (connect, skipped) = PlanConnectAll();
        foreach (var (reader, why) in skipped)
        {
            reader.AddEvent(true, why);
            _log.Warn($"Reader bağlantısı yapılmadı: \"{reader.Config.Name}\" — {why}");
        }
        foreach (var r in connect) Connect(r.Config.Id);
    }

    public Task DisconnectAllAsync() => Task.WhenAll(Readers.Select(r => DisconnectAsync(r.Config.Id)));

    public int ConnectedCount => Readers.Count(r => r.State == ConnectionState.Connected);

    // ---------------- veri işleme hattı ----------------
    private async Task IngestLoopAsync()
    {
        var reader = _channel.Reader;
        var batch = new List<(ReaderRuntime Reader, ReceivedLine Line)>(2048);
        var rows = new List<RawRead>(2048);
        var parsed = new List<ParsedLine>(2048);
        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            batch.Clear();
            rows.Clear();
            parsed.Clear();
            while (batch.Count < 2000 && reader.TryRead(out var item)) batch.Add(item);

            // Çözümleme birden çok iş parçacığında yapılabilir; sıra korunur. Diske yazma tek ve sıralıdır.
            var parsedArray = new ParsedLine[batch.Count];
            int threads = Math.Clamp(TagThreads, 1, 16);
            if (threads > 1 && batch.Count >= 512)
            {
                Parallel.For(0, batch.Count, new ParallelOptions { MaxDegreeOfParallelism = threads },
                    i => parsedArray[i] = IpicoLineParser.Parse(batch[i].Line.Raw));
            }
            else
            {
                for (int i = 0; i < batch.Count; i++) parsedArray[i] = IpicoLineParser.Parse(batch[i].Line.Raw);
            }

            for (int index = 0; index < batch.Count; index++)
            {
                var (r, line) = batch[index];
                var p = parsedArray[index];
                parsed.Add(p);
                rows.Add(new RawRead(r.Config.Id, line.SessionId, p.Raw, p.Kind, p.LrcOk, p.Tag?.TagId.ToLowerInvariant(),
                    p.Tag?.ReaderTime, p.Tag?.SeenFlag, line.PcReceivedUtc, line.MonotonicTicks));
            }

            // Revizyon 49 (denetim bulgusu): yazılamayan parti ATILMAZ. Önceden tek bir yazma hatasında (USB disk takıldı, disk doldu) 2000 satıra
            // kadar okuma yalnızca hata kaydına yazılıp sonuca hiç girmiyordu. Şimdi aynı parti artan beklemeyle yeniden denenir; yarış kapanırken
            // de yazılamıyorsa satırlar hata kaydına ham olarak yazılır (tek kayıp yolu, ayrıntılı kayıtlı).
            bool written = false;
            for (int attempt = 0; ; attempt++)
            {
                lock (_applyGate)
                {
                    written = TryAppendReads(rows, attempt);
                    if (written) ApplyWrittenBatch(batch, parsed, rows);
                }
                if (written) break;
                bool closing = Volatile.Read(ref _disposed) == 1;
                if (closing && attempt >= 2)
                {
                    _log.Error($"YEREL KAYIT HATASI: yarış kapanırken {rows.Count} satır {attempt + 1} denemede yazılamadı; ham satırlar aşağıda (sonuca girmedi).");
                    foreach (var row in rows) _log.Error("KAYDEDİLEMEYEN HAM SATIR", row.RawLine);
                    break;
                }
                await Task.Delay(closing ? 500 : Math.Min(10_000, 500 * (1 << Math.Min(attempt, 5)))).ConfigureAwait(false);
            }
            if (!written)
            {
                Interlocked.Add(ref _done, batch.Count);
                continue;
            }
            Interlocked.Exchange(ref _lastRecordUtcTicks, batch[^1].Line.PcReceivedUtc.Ticks);
            Interlocked.Add(ref _done, batch.Count);
            while (LiveReads.Count > 3000 && LiveReads.TryDequeue(out _))
            {
            }
        }
    }

    /// <summary>Revizyon 49: partiyi veritabanına yazmayı dener (çağıran _applyGate'i tutar). Hata ayrıntılı kaydedilir; parti atılmaz.</summary>
    private bool TryAppendReads(List<RawRead> rows, int attempt)
    {
        try
        {
            Db.AppendReads(rows);
            if (attempt > 0) _log.Info($"YEREL KAYIT yeniden denendi ve yazıldı: {rows.Count} satır ({attempt + 1}. deneme). Okuma kaybı yok.");
            _dbOk = true;
            return true;
        }
        catch (Exception ex)
        {
            _dbOk = false;
            if (attempt == 0) _log.Error($"YEREL KAYIT HATASI: {rows.Count} satır veritabanına yazılamadı; parti bellekte tutuluyor ve yeniden denenecek.", ex);
            else if (attempt % 10 == 0) _log.Error($"YEREL KAYIT HATASI sürüyor: {rows.Count} satır {attempt + 1}. denemede de yazılamadı.", ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Veritabanına yazılmış partiyi motora, canlı ReaderData dosyasına ve canlı görünüme işler (çağıran _applyGate'i tutar). Revizyon 49: bir satırın
    /// işlenmesindeki hata yalnızca o satırı etkiler ve ayrıntılı kaydedilir — önceden döngüyü sessizce durduruyordu (reader'lar "Bağlı" görünürken
    /// hiçbir okuma diske yazılmıyordu). Ham satır zaten veritabanında olduğundan yeniden hesapta sonuca girer.
    /// </summary>
    private void ApplyWrittenBatch(List<(ReaderRuntime Reader, ReceivedLine Line)> batch, List<ParsedLine> parsed, List<RawRead> rows)
    {
        var map = _readerPoint;
        var liveLog = _liveLog;
        Dictionary<int, string>? pointNames = null;
        if (liveLog is not null)
        {
            try { pointNames = Engine.Points.ToDictionary(x => x.Id, x => x.Name); }
            catch (Exception ex) { _log.Error("Canlı ReaderData kaydı için nokta adları okunamadı (okumalar veritabanında)", ex); }
        }
        for (int i = 0; i < batch.Count; i++)
        {
            var (r, line) = batch[i];
            var p = parsed[i];
            try
            {
                ApplyWrittenLine(r, line, p, rows[i], map, liveLog, pointNames);
            }
            catch (Exception ex)
            {
                _log.Error($"Okuma veritabanına kaydedildi ancak işlenemedi ({r.Config.Name}); yeniden hesapta sonuca girer.", ex);
            }
        }
        try
        {
            liveLog?.Flush();
        }
        catch (Exception ex)
        {
            _log.Error("Canlı ReaderData dosyası diske yazılamadı (okumalar veritabanında)", ex);
        }
    }

    private void ApplyWrittenLine(ReaderRuntime r, ReceivedLine line, ParsedLine p, RawRead row, Dictionary<int, int> map, ReaderDataLog? liveLog,
        Dictionary<int, string>? pointNames)
    {
        r.AddLines(1);
        r.LastReadUtc = line.PcReceivedUtc;
        // Revizyon 21: ham satır yarışın ReaderData klasörüne de eklenir ve noktanın mükerrer kümesine işlenir
        // (aynı satır sonradan USB ile gelirse tekrar eklenmez).
        int livePoint = map.GetValueOrDefault(r.Config.Id);
        RememberLiveRaw(livePoint, p.Raw);
        if (pointNames is not null) liveLog?.Append(pointNames.GetValueOrDefault(livePoint, "Nokta" + livePoint.ToString(CultureInfo.InvariantCulture)), r.Config.Name, p.Raw);
        string? bib = null, name = null;
        // Reader sayacı, veritabanındaki chip kayıtlarıyla aynı ölçütle sayılır (chip alanı çözülen her satır).
        if (row.TagId is { } readTag) r.AddTagRead(line.PcReceivedUtc, p.Tag?.ReaderTime, readTag);
        if (p.Kind == RecordKind.TagRead && p.LrcOk && p.Tag is { } tag)
        {
            string id = row.TagId!;
            ObserveClock(r.Config.Id, tag.ReaderTime, line.PcReceivedUtc);
            int unknownBefore = Engine.UnknownTagCount;
            bool matched = Engine.ApplyRead(id, map.GetValueOrDefault(r.Config.Id), tag.ReaderTime);
            if (!matched && Engine.UnknownTagCount > unknownBefore && Interlocked.Increment(ref _unknownWarnings) <= 200)
            {
                _log.Warn($"Bilinmeyen chip: {id} ({r.Config.Name})"); // chip başına bir kez; ilk 200
            }
            if (matched && Engine.FindByChip(id) is { } a)
            {
                bib = a.Bib;
                name = a.DisplayName;
            }
            if (matched && LiveTagApplied is { } liveTag)
            {
                try
                {
                    liveTag(id, map.GetValueOrDefault(r.Config.Id), tag.ReaderTime);
                }
                catch (Exception ex)
                {
                    _log.Error("Canlı geçiş dinleyicisi hatası (okuma kaydedildi ve işlendi)", ex);
                }
            }
        }
        else if (p.Kind != RecordKind.ReaderReport || !p.LrcOk)
        {
            Interlocked.Increment(ref _invalidLines);
            // Revizyon 49: hatalı paket uyarısı reader BAŞINA ilk 100 (önceden yarış genelinde 100'dü; sabahki gürültü sonraki arızayı gizliyordu).
            int seen = _invalidByReader.TryGetValue(r.Config.Id, out int n) ? n + 1 : 1;
            _invalidByReader[r.Config.Id] = seen;
            if (seen <= 100)
            {
                r.AddEvent(true, $"Hatalı veri paketi: {p.Note}");
                _log.Warn($"Hatalı veri paketi ({r.Config.Name}): {p.Note}", p.Raw.Length > 80 ? p.Raw[..80] : p.Raw);
            }
            else if (seen % 1000 == 0)
            {
                _log.Warn($"Hatalı veri paketi sürüyor ({r.Config.Name}): toplam {seen:N0}.");
            }
        }
        LiveReads.Enqueue(new LiveRead(line.PcReceivedUtc, r.Config.Name, map.GetValueOrDefault(r.Config.Id), p, bib, name));
    }


    private async Task RecalcLoopAsync()
    {
        try
        {
            int tick = 0;
            while (!_cts.IsCancellationRequested)
            {
                await Task.Delay(300, _cts.Token).ConfigureAwait(false);
                RecalculateNow();
                if (++tick % 20 == 0) CheckClockDrift(); // yaklaşık 6 sn'de bir
            }
        }
        catch (OperationCanceledException)
        {
            // Beklenen: yarış kapatılırken hesap döngüsü iptal edilir.
        }
    }

    /// <summary>Bekleyen değişiklikleri hemen hesaplar ve dinleyicilere bildirir.</summary>
    public void RecalculateNow()
    {
        try
        {
            var changed = Engine.Recalculate();
            if (changed.Count > 0) ResultsChanged?.Invoke(changed);
        }
        catch (Exception ex)
        {
            _log.Error("Sonuç hesaplama hatası", ex);
        }
    }

    /// <summary>Kuyruktaki tüm satırlar diske yazılıp işlenene kadar bekler (test ve kapanış için).</summary>
    public async Task FlushAsync(TimeSpan timeout)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (PendingLines > 0 && sw.Elapsed < timeout) await Task.Delay(20).ConfigureAwait(false);
        RecalculateNow();
    }

    // ---------------- mesafeler, noktalar, sporcular ----------------
    /// <summary>Parkur mesafesi ekler/günceller. Aynı adda (büyük/küçük harf ve boşluk farkı gözetilmez) ikinci mesafe oluşturulamaz.</summary>
    public Race SaveRace(Race race) => SaveRace(race, approveFinal: false);

    /// <param name="requireMinLapForShared">Revizyon 23: eski yarış aktarımında ortak halı içerikle doğrulandığında Min Lap Time kaynakta yoksa
    /// uydurulmaz (false); start / finish ayrımını motor resmi start, geçiş sırası ve ara nokta geçişleriyle yapar.</param>
    private Race SaveRaceCore(Race race, bool requireMinLapForShared)
    {
        EnsureWritable();
        string name = string.Join(' ', race.Name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (name.Length == 0) throw new ArgumentException("Mesafe adı boş olamaz.");
        if (race.DistanceM < 0) throw new ArgumentException("Uzunluk negatif olamaz.");
        if (race.MinLapSeconds < 0 || race.MaxLapSeconds < 0) throw new ArgumentException("Min / Max Lap Time negatif olamaz.");
        if (race.MinLapSeconds > 0 && race.MaxLapSeconds > 0 && race.MaxLapSeconds <= race.MinLapSeconds)
        {
            throw new ArgumentException("Max Lap Time, Min Lap Time'dan büyük olmalı.");
        }
        if (race.LapDistanceM < 0) throw new ArgumentException("Lap Distance negatif olamaz.");
        if (requireMinLapForShared && race.Layout == StartFinishLayout.Shared && race.MinLapSeconds <= 0)
        {
            throw new ArgumentException("Start ve Finish aynı lokasyondaysa Min Lap Time zorunludur (start halısındaki tekrar okumaların finish sayılmaması için). Ör. 00:05:00.");
        }
        if (Engine.Races.FirstOrDefault(r => r.Id != race.Id && Race.NameKey(r.Name) == Race.NameKey(name)) is { } same)
        {
            throw new ArgumentException($"\"{same.Name}\" adında bir mesafe zaten var.");
        }
        var old = race.Id == 0 ? null : Engine.Races.FirstOrDefault(r => r.Id == race.Id);
        if (race.Id == 0 && race.SortOrder == 0) race = race with { SortOrder = Engine.Races.Count + 1 };
        var saved = Db.SaveRace(race with { Name = name, Laps = Math.Max(1, race.Laps) });
        Engine.UpsertRace(saved);
        if (old is null) InitNewRaceCourse(saved);
        else SyncCourseFinishKm(old, saved);
        if (old is not null && old.Layout != saved.Layout)
        {
            _log.Info($"Start / Finish yerleşimi değişti: \"{saved.Name}\" → {(saved.Layout == StartFinishLayout.Shared ? "aynı lokasyon (ortak halı)" : "farklı lokasyonlar")}. Sonuçlar ham okumalardan yeniden hesaplanır.");
        }
        _log.Info(old is null
            ? $"Parkur mesafesi oluşturuldu: \"{saved.Name}\" ({(saved.DistanceM > 0 ? MetreInput.Display(saved.DistanceM) : "uzunluk belirtilmedi")})."
            : $"Parkur mesafesi güncellendi: \"{old.Name}\" → \"{saved.Name}\" ({(saved.DistanceM > 0 ? MetreInput.Display(saved.DistanceM) : "uzunluk belirtilmedi")}).");
        StructureChanged?.Invoke();
        return saved;
    }

    /// <summary>Yarış grubu ekler/günceller (ad değiştirme). Aynı adda ikinci grup oluşturulamaz. Sonuçlar etkilenmez.</summary>
    public RaceGroup SaveGroup(RaceGroup group)
    {
        EnsureWritable();
        string name = string.Join(' ', group.Name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (name.Length == 0) throw new ArgumentException("Yarış grubu adı boş olamaz.");
        var groups = _groups;
        if (groups.FirstOrDefault(g => g.Id != group.Id && Race.NameKey(g.Name) == Race.NameKey(name)) is { } same)
        {
            throw new ArgumentException($"\"{same.Name}\" adında bir yarış grubu zaten var.");
        }
        var old = group.Id == 0 ? null : groups.FirstOrDefault(g => g.Id == group.Id);
        if (group.Id == 0 && group.SortOrder == 0) group = group with { SortOrder = groups.Count == 0 ? 1 : groups.Max(g => g.SortOrder) + 1 };
        // Grubun resmi startı yalnızca SetGroupGun ile değişir (ad / sıra kaydı startı silmez).
        var saved = Db.SaveGroup(group with { Name = name, GunTime = old?.GunTime });
        _groups = Db.GetGroups();
        Engine.SetGroupStarts(_groups);
        _log.Info(old is null ? $"Yarış grubu oluşturuldu: \"{saved.Name}\"." : $"Yarış grubu güncellendi: \"{old.Name}\" → \"{saved.Name}\".");
        StructureChanged?.Invoke();
        return saved;
    }

    /// <summary>
    /// Yarış grubunu siler. Sporcular, parkur mesafeleri, chip bağlantıları ve ham okumalar SİLİNMEZ; o gruptaki sporcuların
    /// grubu boş olur (başka gruba aktarılmaz). Grubu boşalan sporcu sayısını döner.
    /// </summary>
    public int DeleteGroup(int groupId)
    {
        EnsureWritable();
        var group = _groups.FirstOrDefault(g => g.Id == groupId) ?? throw new ArgumentException("Yarış grubu bulunamadı.");
        int moved;
        lock (_applyGate)
        {
            var members = Engine.Athletes.Where(a => a.GroupId == groupId).Select(a => a.Id).ToList();
            moved = Db.DeleteGroupKeepAthletes(groupId);
            Engine.SetGroups(members, RaceGroup.None);
            _groups = Db.GetGroups();
        }
        _log.Info($"Yarış grubu silindi: \"{group.Name}\". {moved} sporcu silinmedi, grubu boş kaldı; parkur mesafesi, chip ve ham kayıtlar korundu.");
        StructureChanged?.Invoke();
        return moved;
    }

    /// <summary>
    /// Seçilen sporcuların yarış grubunu değiştirir (toplu atama). <paramref name="groupId"/> = 0 → grup kaldırılır.
    /// Parkur mesafesi, yaş kategorisi, göğüs no ve chip değişmez; sonuçlar etkilenmez. Değişen sporcu sayısını döner.
    /// </summary>
    public int AssignGroup(IReadOnlyCollection<int> athleteIds, int groupId, IProgress<int>? progress = null)
    {
        EnsureWritable();
        progress?.Report(0);
        var group = groupId == RaceGroup.None ? null : _groups.FirstOrDefault(g => g.Id == groupId) ?? throw new ArgumentException("Yarış grubu bulunamadı.");
        var ids = athleteIds.ToHashSet();
        var change = Engine.Athletes.Where(a => ids.Contains(a.Id) && a.GroupId != groupId).Select(a => a with { GroupId = groupId }).ToList();
        if (change.Count > 0)
        {
            using (BeginBulk())
            {
                lock (_applyGate)
                {
                    var byId = Engine.Athletes.ToDictionary(a => a.Id);
                    Db.ApplyAthleteChanges(change, [], AthleteUndo($"Toplu yarış grubu ataması: {change.Count} sporcu → {(group is null ? "grup kaldırıldı" : group.Name)}"),
                        s => AthleteUndoPayload([.. s.Select(a => ((Athlete?)byId[a.Id], (Athlete?)a))]));
                    progress?.Report(80);
                    Engine.SetGroups([.. change.Select(a => a.Id)], groupId);
                }
            }
            _log.Info($"Toplu yarış grubu ataması: {change.Count} sporcu → {(group is null ? "grup kaldırıldı" : "\"" + group.Name + "\"")}. Parkur mesafesi, göğüs no, chip ve ham kayıtlar değişmedi.");
            StructureChanged?.Invoke();
            UndoChanged?.Invoke();
        }
        progress?.Report(100);
        return change.Count;
    }

    /// <summary>
    /// Mesafeyi siler. Sporcular, chip bağlantıları ve ham okumalar SİLİNMEZ: o mesafedeki sporcular "mesafesi atanmamış" olur
    /// (başka mesafeye kendiliğinden aktarılmaz). Sonuçlar ham okumalardan yeniden kurulur. Mesafesi boşalan sporcu sayısını döner.
    /// </summary>
    public int DeleteRace(int raceId, IProgress<int>? progress = null)
    {
        EnsureWritable();
        var race = Engine.Races.FirstOrDefault(r => r.Id == raceId) ?? throw new ArgumentException("Mesafe bulunamadı.");
        int moved;
        using (BeginBulk())
        {
            lock (_applyGate)
            {
                moved = Db.DeleteRaceKeepAthletes(raceId);
                progress?.Report(10);
                Rebuild(PercentReporter.Range(progress, 10, 98));
            }
        }
        _log.Info($"Mesafe silindi: \"{race.Name}\". {moved} sporcu silinmedi, \"mesafesi atanmamış\" oldu; chip ve ham kayıtlar korundu.");
        RecalculateNow();
        StructureChanged?.Invoke();
        progress?.Report(100);
        return moved;
    }

    /// <summary>
    /// Seçilen sporcuların mesafesini değiştirir (toplu atama). <paramref name="raceId"/> = 0 → mesafe kaldırılır (atanmamış).
    /// Göğüs no, chip ve diğer bilgiler değişmez; ham okumalar silinmez, sonuçlar yeniden hesaplanır. Değişen sporcu sayısını döner.
    /// </summary>
    public int AssignRace(IReadOnlyCollection<int> athleteIds, int raceId, IProgress<int>? progress = null)
    {
        EnsureWritable();
        progress?.Report(0);
        var race = raceId == Race.Unassigned ? null : Engine.Races.FirstOrDefault(r => r.Id == raceId) ?? throw new ArgumentException("Mesafe bulunamadı.");
        var ids = athleteIds.ToHashSet();
        var change = Engine.Athletes.Where(a => ids.Contains(a.Id) && a.RaceId != raceId).Select(a => a with { RaceId = raceId }).ToList();
        if (change.Count == 0)
        {
            progress?.Report(100);
            return 0;
        }
        using (BeginBulk())
        {
            lock (_applyGate)
            {
                var byId = Engine.Athletes.ToDictionary(a => a.Id);
                Db.ApplyAthleteChanges(change, [], AthleteUndo($"Toplu mesafe ataması: {change.Count} sporcu → {(race is null ? "mesafe kaldırıldı" : race.Name)}"),
                    s => AthleteUndoPayload([.. s.Select(a => ((Athlete?)byId[a.Id], (Athlete?)a))]));
                progress?.Report(20);
                if (change.Count <= 200)
                {
                    // Az sporcu: yalnızca onların geçişleri yeniden uygulanır (tüm yarış yeniden kurulmaz).
                    foreach (var a in change) ReapplyAthlete(a);
                }
                else
                {
                    Rebuild(PercentReporter.Range(progress, 20, 98));
                }
            }
        }
        _log.Info($"Toplu mesafe ataması: {change.Count} sporcu → {(race is null ? "mesafe kaldırıldı (atanmamış)" : "\"" + race.Name + "\"")}. Göğüs no, chip ve ham kayıtlar değişmedi.");
        RecalculateNow();
        StructureChanged?.Invoke();
        UndoChanged?.Invoke();
        progress?.Report(100);
        return change.Count;
    }

    /// <summary>Sporcuyu motorda yeniler ve geçişlerini ham okumalardan (ve manuel zamanlardan) yeniden uygular. _applyGate tutulmalıdır.</summary>
    private void ReapplyAthlete(Athlete athlete)
    {
        Engine.UpsertAthlete(athlete);
        if (athlete.ChipId.Length > 0)
        {
            var map = _readerPoint;
            foreach (var r in Db.ReadsForTag(athlete.ChipId, int.MaxValue))
            {
                if (r.Kind == RecordKind.TagRead && r.LrcOk && r.ReaderTime is DateTime t)
                {
                    Engine.ApplyRead(athlete.ChipId, map.GetValueOrDefault(r.ReaderId), t);
                }
            }
        }
        ApplyManualRecords(Db.GetManualEntries().Where(m => m.Bib == athlete.Bib));
    }

    /// <summary>Mesafenin start (gun) zamanını ayarlar ya da (null ile) kaldırır. İşlem kayıt altına alınır.</summary>
    public void SetGun(int raceId, DateTime? gunTime, string source)
    {
        EnsureWritable();
        var race = Engine.Races.FirstOrDefault(r => r.Id == raceId) ?? throw new ArgumentException("Mesafe bulunamadı.");
        var saved = Db.SaveRace(race with { GunTime = gunTime });
        Engine.UpsertRace(saved);
        _log.Info(gunTime is DateTime g
            ? $"START verildi: {race.Name} → {TimeFormat.DateClock(g)} ({source}). Önceki değer: {TimeFormat.DateClock(race.GunTime)}"
            : $"START kaldırıldı: {race.Name} ({source}). Önceki değer: {TimeFormat.DateClock(race.GunTime)}");
        StructureChanged?.Invoke();
    }

    /// <summary>
    /// Revizyon 21: yarış grubunun kendi resmi start zamanını ayarlar ya da (null ile) kaldırır. Kaldırılınca gruptaki sporcular
    /// mesafelerinin startını kullanır. Ham okumalar değişmez; sonuçlar yeniden hesaplanır. İşlem kayıt altına alınır.
    /// </summary>
    public void SetGroupGun(int groupId, DateTime? gunTime, string source)
    {
        EnsureWritable();
        var group = _groups.FirstOrDefault(g => g.Id == groupId) ?? throw new ArgumentException("Yarış grubu bulunamadı.");
        Db.SaveGroup(group with { GunTime = gunTime });
        _groups = Db.GetGroups();
        Engine.SetGroupStarts(_groups);
        _log.Info(gunTime is DateTime g
            ? $"START verildi (yarış grubu): {group.Name} → {TimeFormat.DateClock(g)} ({source}). Önceki değer: {TimeFormat.DateClock(group.GunTime)}"
            : $"START kaldırıldı (yarış grubu): {group.Name} ({source}); sporcular mesafelerinin startını kullanır. Önceki değer: {TimeFormat.DateClock(group.GunTime)}");
        RecalculateNow();
        StructureChanged?.Invoke();
    }

    public TimingPoint SavePoint(TimingPoint point)
    {
        EnsureWritable();
        if (point.Name.Trim().Length == 0) throw new ArgumentException("Nokta adı boş olamaz.");
        var old = point.Id > 0 ? Engine.Points.FirstOrDefault(p => p.Id == point.Id) : null;
        CheckFinishRule(old, point.Kind, Engine.Points, point.Name);
        // Revizyon 32: yeni nokta ya da türü / km'si / sırası değişen nokta, parkuru hiç kaydedilmemiş (varsayılan kurallı) mesafelere
        // kendiliğinden eklenmesin / onlarda yer değiştirmesin diye önce bu mesafelerin o anki parkuru sabitlenir (mesafeler bağımsızdır).
        if (old is null || old.Kind != point.Kind || old.DistanceM != point.DistanceM || old.SortOrder != point.SortOrder) FreezeDefaultCourses(0);
        var saved = Db.SavePoint(point with { Name = point.Name.Trim() });
        Rebuild();
        StructureChanged?.Invoke();
        return saved;
    }

    public bool DeletePoint(int pointId)
    {
        EnsureWritable();
        // Revizyon 31: ana Finish ve bir mesafenin parkurunda kullanılan Finish noktası silinemez; kullanılmayan ek Finish noktası silinebilir.
        if (Engine.Points.FirstOrDefault(p => p.Id == pointId) is { Kind: PointKind.Finish } finish && FinishDeleteProblem(finish) is { } problem)
        {
            throw new InvalidOperationException(problem);
        }
        if (!Db.DeletePoint(pointId)) return false;
        Rebuild();
        StructureChanged?.Invoke();
        return true;
    }

    /// <param name="undoDescription">Revizyon 74: geri alma geçmişindeki açıklama (null = varsayılan "Sporcu bilgisi değişti …").</param>
    public Athlete SaveAthlete(Athlete athlete, string? undoDescription = null)
    {
        EnsureWritable();
        if (athlete.Bib.Trim().Length == 0) throw new ArgumentException("Göğüs numarası boş olamaz.");
        string chip = athlete.ChipId.Trim().ToLowerInvariant();
        if (Engine.FindByBib(athlete.Bib.Trim()) is { } sameBib && sameBib.Id != athlete.Id)
        {
            throw new ArgumentException($"Göğüs numarası {athlete.Bib} başka bir sporcuda kayıtlı.");
        }
        if (chip.Length > 0 && Engine.FindByChip(chip) is { } sameChip && sameChip.Id != athlete.Id)
        {
            throw new ArgumentException($"Chip {chip}, {sameChip.Bib} numaralı sporcuya kayıtlı.");
        }

        Athlete saved;
        var before = athlete.Id == 0 ? null : Engine.Athletes.FirstOrDefault(a => a.Id == athlete.Id);
        lock (_applyGate)
        {
            saved = Db.SaveAthletes([athlete], undo: AthleteUndo(undoDescription ?? DescribeAthleteChange(before, athlete)),
                undoPayload: s => AthleteUndoPayload([(before, s[0])]))[0];
            ReapplyAthlete(saved);
        }
        RecalculateNow();
        StructureChanged?.Invoke();
        UndoChanged?.Invoke();
        return saved;
    }

    public void DeleteAthlete(int athleteId)
    {
        EnsureWritable();
        var before = Engine.Athletes.FirstOrDefault(a => a.Id == athleteId);
        if (before is null) Db.DeleteAthlete(athleteId);
        else Db.DeleteAthlete(athleteId, AthleteUndo($"Sporcu silindi: {before.Bib} {before.DisplayName}") with { Payload = AthleteUndoPayload([(before, null)]) });
        Engine.RemoveAthlete(athleteId);
        UndoChanged?.Invoke();
        RecalculateNow();
        StructureChanged?.Invoke();
    }

    /// <summary>CSV'den okunan sporcuları ekler; göğüs numarası eşleşenleri günceller. Eklenen ve güncellenen sayısını döner.</summary>
    public (int Added, int Updated) ImportAthletes(IReadOnlyList<ImportedAthlete> imported)
    {
        EnsureWritable();
        var races = RacesByNameKey();
        var existing = Engine.Athletes.ToDictionary(a => a.Bib, StringComparer.OrdinalIgnoreCase);
        var toSave = new List<Athlete>(imported.Count);
        int added = 0, updated = 0;
        foreach (var i in imported)
        {
            // Mesafe yazılmamışsa kendiliğinden atanmaz (Revizyon 06): yeni kayıt atanmamış kalır, mevcut kaydın mesafesi korunur.
            // Revizyon 43-B: hatalı değer (#N/A, "-") mesafe oluşturmaz; boş gibi davranılır.
            int? raceId = StartListDistance.Classify(i.RaceName) == DistanceValueKind.Valid ? FindOrCreateRace(races, i.RaceName).Id : null;
            if (existing.TryGetValue(i.Bib, out var old))
            {
                toSave.Add(old with
                {
                    ChipId = i.ChipId.Length > 0 ? i.ChipId : old.ChipId, FirstName = i.FirstName, LastName = i.LastName, RaceId = raceId ?? old.RaceId,
                    Country = i.Country, Club = i.Club, Gender = i.Gender, AgeCategory = i.AgeCategory,
                });
                updated++;
            }
            else
            {
                toSave.Add(new Athlete(0, i.Bib, i.ChipId, i.FirstName, i.LastName, raceId ?? Race.Unassigned, i.Country, i.Club, i.Gender, i.AgeCategory, null));
                added++;
            }
        }
        Db.SaveAthletes(toSave);
        Rebuild();
        _log.Info($"Sporcu içe aktarma: {added} eklendi, {updated} güncellendi.");
        StructureChanged?.Invoke();
        return (added, updated);
    }

    // ---------------- yarışa özel ayarlar, yedekleme, bağlantı testi ----------------
    /// <summary>
    /// Yarışın varsayılan tag cooldown süresini değiştirir ve sonuçları ham okumalardan yeniden kurar.
    /// Ham okumalar değişmez. Reader bağlıyken yapılamaz (yeniden kurma sırasında veri akışı bekletilmesin diye).
    /// </summary>
    public void SetCooldown(int seconds)
    {
        EnsureWritable();
        if (seconds is < 1 or > 3600) throw new ArgumentException("Tag cooldown 1 ile 3600 saniye arasında olmalı.");
        if (seconds == CooldownSeconds) return;
        if (HasActiveReaders) throw new InvalidOperationException("Reader bağlıyken tag cooldown değiştirilemez. Önce bağlantıları kesin.");
        int old = CooldownSeconds;
        Db.SetSetting(CooldownKey, seconds.ToString(CultureInfo.InvariantCulture));
        Engine.CrossingGap = TimeSpan.FromSeconds(seconds);
        Rebuild();
        _log.Warn($"AYAR DEĞİŞTİ: tag cooldown {old} sn → {seconds} sn (yarış: {Name}). Sonuçlar ham okumalardan yeniden hesaplandı.");
        StructureChanged?.Invoke();
    }

    /// <summary>Yarışın tutarlı bir yedeğini alır (kayıt sürerken de çalışır), eski yedekleri seyreltir ve dosya yolunu döner.</summary>
    public string Backup(string backupDir, int keep)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string path = BackupManager.Create(Db, backupDir, DateTime.Now);
        int pruned = BackupManager.Prune(Db, backupDir, keep, protect: path);
        _log.Info($"Yedek alındı: {path} ({new FileInfo(path).Length / 1048576.0:0.0} MB, {sw.ElapsedMilliseconds} ms). Silinen eski yedek: {pruned}.");
        return path;
    }

    /// <summary>
    /// Revizyon 49: veriyi toplu değiştiren işlemden (yeniden işleme, eski yarış yükseltmesi, reader kayıt düzeni) önce alınan güvenlik yedeği.
    /// Düzenli yedek seyreltmesi bu yedekleri silmez (<see cref="BackupManager.SafetyMarker"/>).
    /// </summary>
    public string SafetyBackup(string backupDir)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string path = BackupManager.Create(Db, backupDir, DateTime.Now, safety: true);
        _log.Info($"İşlem öncesi güvenlik yedeği alındı (seyreltmeyle silinmez): {path} ({new FileInfo(path).Length / 1048576.0:0.0} MB, {sw.ElapsedMilliseconds} ms).");
        return path;
    }

    /// <summary>
    /// Reader adresine TCP bağlantısı kurulup kurulamadığını dener ve hemen kapatır.
    /// Cihaza hiçbir veri göndermez, hiçbir veri okumaz.
    /// </summary>
    public static async Task<(bool Ok, string Message)> TestConnectionAsync(string host, int port, TimeSpan timeout)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using var client = new System.Net.Sockets.TcpClient();
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await client.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
            return (true, string.Create(CultureInfo.InvariantCulture, $"Bağlantı kuruldu ({sw.ElapsedMilliseconds} ms). Port açık."));
        }
        catch (OperationCanceledException)
        {
            return (false, string.Create(CultureInfo.InvariantCulture, $"{timeout.TotalSeconds:0.#} sn içinde yanıt yok. Adres, kablo ve ağ ayarını kontrol edin."));
        }
        catch (Exception ex)
        {
            return (false, "Bağlanılamadı: " + ex.Message);
        }
    }

    // ---------------- simülasyon senaryoları (yalnız SİMÜLASYON yarışında) ----------------
    private ScenarioTransport SimTransportOf(int readerId)
    {
        if (DataClass != DataClass.Sim) throw new InvalidOperationException("Senaryolar yalnızca simülasyon yarışında kullanılabilir.");
        ReaderRuntime? runtime;
        lock (_readers) runtime = _readers.FirstOrDefault(r => r.Config.Id == readerId);
        if (runtime?.Session is null || runtime.SimTransport is null) throw new InvalidOperationException("Önce sanal reader'ı bağlayın.");
        return runtime.SimTransport;
    }

    /// <summary>Sanal reader'da bağlantı kesintisi benzetimi yapar; otomatik yeniden bağlanma devreye girer.</summary>
    public void SimulateDisconnect(int readerId)
    {
        SimTransportOf(readerId).RequestFault();
        _log.Info($"SİMÜLASYON SENARYOSU: bağlantı kesintisi (reader {readerId}).");
    }

    /// <summary>Sanal reader'da hiçbir sporcuya kayıtlı olmayan chip okumaları üretir.</summary>
    public void InjectUnknownChips(int readerId, int count)
    {
        SimTransportOf(readerId).RequestUnknownChips(count);
        _log.Info($"SİMÜLASYON SENARYOSU: {count} bilinmeyen chip (reader {readerId}).");
    }

    // ---------------- Tag List ----------------
    /// <summary>
    /// Tag List dosyasını yarışa bağlar: dosya yalnızca okunur (özgün dosyaya dokunulmaz), içeriği bayt bayt yarış dosyasına
    /// kaydedilir ve biçimden bağımsız ön inceleme sonucu döner. Biçim henüz tanımlı olmadığı için chip numaraları sporculara
    /// atanmaz; bu adım örnek dosya paylaşıldıktan sonra eklenecek.
    /// </summary>
    public (TagListFile File, TagListInspection Inspection) AttachTagList(string sourcePath)
    {
        EnsureWritable();
        var info = new FileInfo(sourcePath);
        if (!info.Exists) throw new FileNotFoundException("Tag List dosyası bulunamadı.", sourcePath);
        if (info.Length == 0) throw new InvalidDataException("Tag List dosyası boş.");
        if (info.Length > TagListInspector.MaxSizeBytes) throw new InvalidDataException("Tag List dosyası çok büyük (en fazla 64 MB).");

        byte[] content;
        using (var stream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            content = new byte[stream.Length];
            stream.ReadExactly(content);
        }
        var inspection = TagListInspector.Inspect(content);
        var saved = Db.SaveTagListFile(sourcePath, content, inspection.Sha256);
        _log.Info($"Tag List yüklendi: {saved.FileName} ({content.Length:N0} bayt, SHA-256 {inspection.Sha256[..12]}…) → {inspection.RecordCount:N0} kayıt satırı, " +
                  $"{inspection.DuplicateLines.Count} yinelenen, {inspection.InvalidLines.Count} okunamayan, {inspection.EmptyLines} boş satır. Kodlama: {inspection.Encoding}.");
        if (inspection.DuplicateLines.Count > 0) _log.Warn($"Tag List: {inspection.DuplicateLines.Count} yinelenen satır", $"ilk: satır {inspection.DuplicateLines[0].LineNo}");
        if (inspection.InvalidLines.Count > 0) _log.Warn($"Tag List: {inspection.InvalidLines.Count} okunamayan satır", $"ilk: satır {inspection.InvalidLines[0].LineNo} — {inspection.InvalidLines[0].Reason}");
        CopySourceToImport(sourcePath);
        return (saved, inspection);
    }

    /// <summary>Saklanan Tag List dosyasını verilen ayırıcıyla tablo olarak okur (özgün baytlar değişmez).</summary>
    public TabularData ReadTagListTable(int fileId, char? delimiter) => TabularReader.Read(Db.GetTagListContent(fileId), delimiter);

    /// <summary>Saklanan Tag List dosyasını okur ve biçimini (TagMap: Num / Tag başlıkları) tanır. Tahmin yapılmaz.</summary>
    public (TabularData Data, TagListDetection Detection) ReadTagMap(int fileId) => TagListFormatDetector.Read(Db.GetTagListContent(fileId));

    public bool IsTagListApproved(int fileId) => Db.GetTagListApprovals().Any(a => a.FileId == fileId);

    /// <summary>
    /// Tag List'i onaylar ve yarışın koşu listesini GÖĞÜS NUMARALARINDAN oluşturur (Revizyon 05). Analiz, saklanan özgün dosyadan YENİDEN yapılır.
    ///  • Tag List'teki her farklı göğüs numarası için bir "Kayıtsız" satır (küçükten büyüğe). Eksik numara üretilmez, tahmin edilmez.
    ///  • Chip ID arka planda satıra bağlanır; yalnızca numaraya açıkça ve çakışmasız bağlıysa. Çakışmalar raporlanır, düzeltilmez.
    ///  • Ad/soyad, mesafe, kategori, ülke, kulüp boş kalır (sporcu bilgisi uydurulmaz). Tag List yüklenmesi geçiş sayılmaz.
    ///  • Göğüs numarası yazılmamış chipler satır oluşturmaz; Tag List kaydında saklanır ve raporlanır.
    ///  • Zaten var olan göğüs numaraları ve başka kayda bağlı chipler değiştirilmez (chipi boş mevcut satıra yalnızca chip bağlanır).
    /// </summary>
    /// <param name="progress">İsteğe bağlı ilerleme (yüzde). Kayıt tek veritabanı işlemidir.</param>
    public TagListApprovalResult ApproveTagList(int fileId, TagListMapping mapping, IProgress<int>? progress = null) =>
        ApproveTagListCore(fileId, mapping, progress, legacyPartial: false);

    /// <summary>
    /// Revizyon 29: ESKİ PROGRAM yarışının TagMap'i (tamamlanmış yarışın kendi chip listesi) — onayı engelleyen sorun olsa da ÇAKIŞMASIZ satırlar
    /// bağlanır. Çakışan göğüs numaraları / chipler, geçersiz chipler ve okunamayan satırlar BAĞLANMAZ (tahmin yapılmaz), nedenleriyle raporlanır ve
    /// yarış denetiminde "çözülemeyen" olarak görünür. Etkileşimli Tag List ekranının kuralı değişmez (Revizyon 08: sorun varsa onay yok).
    /// </summary>
    public TagListApprovalResult BindLegacyTagList(int fileId, TagListMapping mapping, IProgress<int>? progress = null) =>
        ApproveTagListCore(fileId, mapping, progress, legacyPartial: true);

    /// <summary>Revizyon 29: kısmi bağlamada bağlanmayan satırların nedenleri ("Tag List kısmi: …"), Tag List kaydında saklanır.</summary>
    public const string PartialTagListPrefix = "kısmi (eski yarış): ";

    private TagListApprovalResult ApproveTagListCore(int fileId, TagListMapping mapping, IProgress<int>? progress, bool legacyPartial)
    {
        EnsureWritable();
        progress?.Report(0);
        var data = ReadTagListTable(fileId, mapping.Delimiter);
        var analysis = TagListAnalyzer.Analyze(data, mapping);
        // Revizyon 08: tekrar okunan chip, geçersiz chip, hatalı/çakışan göğüs numarası, okunamayan kayıt ya da boş dosya
        // varsa onay HİÇBİR YOLDAN verilmez (ekrandaki düğme de kapalıdır). Kayıtlar otomatik silinmez/düzeltilmez.
        // Revizyon 29: eski program yarışında yalnızca çakışmasız satırlar bağlanır (BindLegacyTagList); engelleyen sorunlar raporlanır.
        if (!analysis.CanApprove && legacyPartial && analysis.TotalRecords > 0 && analysis.HasBibColumn)
        {
            _log.Warn($"Tag List (eski yarış, dosya {fileId}) kısmi bağlanıyor: {string.Join("; ", analysis.BlockingReasons)}. Çakışmasız satırlar bağlanır, " +
                      "sorunlu satırlar bağlanmaz ve raporlanır.", analysis.Summary());
        }
        else if (!analysis.CanApprove)
        {
            string reasons = string.Join("; ", analysis.BlockingReasons);
            _log.Warn($"Tag List onayı reddedildi (dosya {fileId}): {reasons}", analysis.Summary());
            throw new InvalidOperationException($"Tag List onaylanamaz: {reasons}. Tag List dosyasını düzeltip yeniden yükleyin.");
        }
        if (analysis.Entries.Count == 0) throw new InvalidOperationException("Tag List'te geçerli chip bulunamadı; koşu listesi oluşturulmadı.");
        if (!analysis.HasBibColumn) throw new InvalidOperationException("Koşu listesi göğüs numaralarından oluşturulur: Tag List'te göğüs no sütununu seçin.");
        if (analysis.BibRows.Count == 0) throw new InvalidOperationException("Tag List'te göğüs numarası bulunamadı; koşu listesi oluşturulmadı.");
        progress?.Report(10);

        var athletes = Engine.Athletes;
        var chipOwner = new Dictionary<string, Athlete>(StringComparer.Ordinal);
        foreach (var a in athletes.Where(a => a.ChipId.Length > 0)) chipOwner.TryAdd(ChipIds.Key(a.ChipId), a);
        var byBib = new Dictionary<string, Athlete>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in athletes.Where(a => a.Bib.Length > 0)) byBib.TryAdd(a.Bib, a);
        var create = new List<Athlete>();
        var link = new List<Athlete>();
        var notes = new List<string>();
        int existing = 0, conflicts = 0;
        foreach (var row in analysis.BibRows)
        {
            if (legacyPartial && !BibNumbers.IsValid(row.Bib))
            {
                notes.Add($"göğüs no \"{row.Bib}\" kurala uymuyor ({BibNumbers.RuleText}) — satır oluşturulmadı, chip bağlanmadı");
                continue;
            }
            string chip = row.ChipId;
            if (row.Conflict.Length > 0)
            {
                conflicts++;
                notes.Add($"göğüs no {row.Bib}: {row.Conflict} — chip bağlanmadı");
            }
            if (chip.Length > 0 && chipOwner.TryGetValue(ChipIds.Key(chip), out var owner) && !string.Equals(owner.Bib, row.Bib, StringComparison.OrdinalIgnoreCase))
            {
                notes.Add($"göğüs no {row.Bib}: chip {chip} zaten {(owner.Bib.Length > 0 ? "göğüs no " + owner.Bib : "başka bir kayıt")} ile eşli — chip bağlanmadı");
                chip = "";
            }
            if (byBib.TryGetValue(row.Bib, out var current))
            {
                existing++;
                if (current.ChipId.Length == 0 && chip.Length > 0)
                {
                    link.Add(current with { ChipId = chip });
                    chipOwner[ChipIds.Key(chip)] = current;
                }
                else if (chip.Length > 0 && ChipIds.Key(current.ChipId) != ChipIds.Key(chip))
                {
                    notes.Add($"göğüs no {row.Bib}: kayıtta chip {current.ChipId} var, Tag List'te {chip} — değiştirilmedi");
                }
                continue;
            }
            create.Add(new Athlete(0, row.Bib, chip, "", "", Race.Unassigned, "", "", "", "", null)); // mesafe kendiliğinden atanmaz
            byBib[row.Bib] = create[^1];
            if (chip.Length > 0) chipOwner[ChipIds.Key(chip)] = create[^1];
        }
        progress?.Report(20);

        List<Athlete> saved;
        using var bulk = BeginBulk();
        lock (_applyGate)
        {
            string summary = analysis.CanApprove ? analysis.Summary() : PartialTagListPrefix + string.Join("; ", analysis.BlockingReasons) + " — " + analysis.Summary();
            Db.SaveTagListApproval(fileId, mapping.Describe(data), summary, analysis.Entries, create, out saved);
            if (link.Count > 0) Db.ApplyAthleteChanges(link, []);
            progress?.Report(40);
            Rebuild(PercentReporter.Range(progress, 40, 98)); // ham okumalar yeniden değerlendirilir: önceden "bilinmeyen" chipler satıra bağlanır
        }
        _log.Info($"Tag List onaylandı (dosya {fileId}): {saved.Count} göğüs numarası 'Kayıtsız' satır olarak koşu listesine eklendi, {existing} numara zaten vardı " +
                  $"({link.Count} mevcut satıra chip bağlandı), {conflicts} çakışmalı numara chipsiz, {analysis.ChipsWithoutBib} chip göğüs numarasız (satır oluşturmadı). " +
                  $"{analysis.Summary()}. Eşleştirme: {mapping.Describe(data)}");
        foreach (string n in notes.Take(50)) _log.Warn("Tag List: " + n);
        StructureChanged?.Invoke();
        progress?.Report(100);
        return new TagListApprovalResult(analysis, saved.Count, existing, notes)
        {
            Linked = saved.Count(a => a.ChipId.Length > 0) + link.Count,
            ConflictedBibs = conflicts,
            ChipsWithoutBib = analysis.ChipsWithoutBib,
            Partial = !analysis.CanApprove,
        };
    }

    /// <summary>Mevcut mesafeler, ad anahtarına göre (<see cref="Race.NameKey"/>).</summary>
    private Dictionary<string, Race> RacesByNameKey()
    {
        var map = new Dictionary<string, Race>(StringComparer.Ordinal);
        foreach (var r in Engine.Races) map.TryAdd(Race.NameKey(r.Name), r);
        return map;
    }

    /// <summary>
    /// Başlangıç listesindeki mesafe/grup adına karşılık gelen mesafeyi bulur; yoksa listedeki yazımıyla oluşturur.
    /// Aynı ad (büyük/küçük harf ve boşluk farkı gözetilmeden) ikinci kez oluşturulmaz.
    /// </summary>
    private Race FindOrCreateRace(Dictionary<string, Race> races, string name)
    {
        string key = Race.NameKey(name);
        if (races.TryGetValue(key, out var race)) return race;
        string clean = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        // Revizyon 43-B: uzunluk yalnızca ad "sayı + K / KM" ise addan alınır; aksi halde boş kalır ve kurulumda kullanıcıdan doğrulanır.
        bool exact = StartListDistance.TryExactMeters(clean, out int meters);
        race = Db.SaveRace(new Race(0, clean, races.Count == 0 ? 1 : races.Values.Max(r => r.SortOrder) + 1, exact ? meters : 0, 1, null, 0));
        Engine.UpsertRace(race);
        races[key] = race;
        _log.Info($"Mesafe başlangıç listesinden oluşturuldu: \"{race.Name}\"" +
                  (exact ? $" (uzunluk addan: {meters / 1000.0:0.###} km)." : " (uzunluk addan çıkarılamadı; kullanıcı doğrulayacak)."));
        InitNewRaceCourse(race);
        return race;
    }

    /// <summary>
    /// Başlangıç listesindeki yarış grubu adına karşılık gelen grubu bulur; yoksa listedeki yazımıyla oluşturur.
    /// Aynı ad (büyük/küçük harf ve boşluk farkı gözetilmeden) ikinci kez oluşturulmaz.
    /// </summary>
    private RaceGroup FindOrCreateGroup(Dictionary<string, RaceGroup> groups, string name)
    {
        string key = Race.NameKey(name);
        if (groups.TryGetValue(key, out var group)) return group;
        string clean = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        group = Db.SaveGroup(new RaceGroup(0, clean, groups.Count == 0 ? 1 : groups.Values.Max(g => g.SortOrder) + 1));
        groups[key] = group;
        _log.Info($"Yarış grubu başlangıç listesinden oluşturuldu: \"{group.Name}\".");
        return group;
    }

    /// <summary>Yarışın mevcut kayıtlarıyla eşleştirme planı üretir (hiçbir şey kaydetmez).</summary>
    /// <remarks>Revizyon 05: yarışta onaylı Tag List varsa yalnızca koşu listesindeki göğüs numaraları güncellenir; listede olmayan sporcu eklenmez.</remarks>
    public MatchPlan PlanAthleteMatch(IReadOnlyList<SheetAthlete> rows) => AthleteMatcher.Plan(Engine.Athletes, rows, restrictToExisting: HasApprovedTagList);

    /// <summary>Yarışta en az bir Tag List onaylanmış mı (koşu listesi Tag List göğüs numaralarından oluşturuldu).</summary>
    public bool HasApprovedTagList => Db.GetTagListApprovals().Count > 0;

    /// <summary>Son kaydedilen içe aktarmada başlangıç listesinden oluşturulan yeni mesafe sayısı.</summary>
    public int LastImportCreatedRaces { get; private set; }

    /// <summary>Son kaydedilen içe aktarmada başlangıç listesinden oluşturulan yeni yarış grubu sayısı.</summary>
    public int LastImportCreatedGroups { get; private set; }

    /// <summary>
    /// Onaylanan eşleştirmeyi yerel veritabanına kaydeder (tek işlem) ve sonuçları TÜM ham okumalardan yeniden kurar;
    /// böylece düzeltilen chip–sporcu eşleşmeleri geçmiş geçişlere de uygulanır. Uygulanmayan (sorunlu) satırlar kaydedilmez.
    /// </summary>
    /// <param name="progress">İsteğe bağlı ilerleme (yüzde). Kayıt tek veritabanı işlemidir: ya tamamı yazılır ya hiçbiri.</param>
    public (int Added, int Updated, int Merged) ApplyAthleteMatch(MatchPlan plan, IProgress<int>? progress = null)
    {
        EnsureWritable();
        progress?.Report(0);
        var races = RacesByNameKey();
        int racesBefore = races.Count;
        var groups = new Dictionary<string, RaceGroup>(StringComparer.Ordinal);
        foreach (var g in _groups) groups.TryAdd(Race.NameKey(g.Name), g);
        int groupsBefore = groups.Count;
        var byId = Engine.Athletes.ToDictionary(a => a.Id);
        var save = new List<Athlete>(plan.Planned.Count);
        var delete = new List<int>();
        int added = 0, updated = 0;
        var emptyBibs = new List<string>();
        var invalid = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var p in plan.Planned)
        {
            var s = p.Source;
            // Mesafe/grup Excel'deki gerçek bilgiden oluşturulur. Yazılmamışsa kendiliğinden atanmaz:
            // mevcut kaydın mesafesi korunur, yeni kayıt "mesafesi atanmamış" kalır.
            // Revizyon 43-B: hatalı mesafe değeri (ör. #N/A, "-") mesafe OLUŞTURMAZ; boş ve hatalı değerler kullanıcıya bildirilir.
            var kind = StartListDistance.Classify(s.Distance);
            if (kind == DistanceValueKind.Empty) emptyBibs.Add(s.Bib);
            else if (kind == DistanceValueKind.Invalid)
            {
                string v = s.Distance.Trim();
                if (!invalid.TryGetValue(v, out var bibs)) invalid[v] = bibs = [];
                bibs.Add(s.Bib);
            }
            int raceId = kind == DistanceValueKind.Valid
                ? FindOrCreateRace(races, s.Distance).Id
                : p.ExistingId != 0 && byId.TryGetValue(p.ExistingId, out var old) ? old.RaceId : Race.Unassigned;
            // Yarış grubu ayrı sütundan; parkur mesafesinden ya da yaş kategorisinden çıkarılmaz. Boşsa mevcut değer korunur.
            int groupId = s.Group.Trim().Length > 0
                ? FindOrCreateGroup(groups, s.Group).Id
                : p.ExistingId != 0 && byId.TryGetValue(p.ExistingId, out var oldG) ? oldG.GroupId : RaceGroup.None;

            if (p.ExistingId != 0 && byId.TryGetValue(p.ExistingId, out var current))
            {
                // Revizyon 74: StartList'te sütunu olmayan iletişim / konum / ek bilgi mevcut kayıttan korunur (elle girilen değer silinmez).
                save.Add(current with
                {
                    Bib = s.Bib, ChipId = p.ChipId, FirstName = s.FirstName, LastName = s.LastName, RaceId = raceId, Country = s.Country,
                    Club = s.Club, Gender = s.Gender, AgeCategory = s.AgeCategory, BirthDate = s.Birth, GroupId = groupId,
                    // Revizyon 77: StartList'te boş hücre dolu e-posta / telefonu SİLMEZ (elle girilen değer korunur).
                    Email = string.IsNullOrWhiteSpace(s.Email) ? current.Email : s.Email.Trim(),
                    Phone = string.IsNullOrWhiteSpace(s.Phone) ? current.Phone : s.Phone.Trim(), City = s.City ?? current.City, Town = s.Town ?? current.Town,
                    Extra = s.Extra ?? current.Extra,
                });
                updated++;
            }
            else
            {
                save.Add(new Athlete(0, s.Bib, p.ChipId, s.FirstName, s.LastName, raceId, s.Country, s.Club, s.Gender, s.AgeCategory, null, s.Birth, groupId,
                    s.Email ?? "", s.Phone ?? "", s.City ?? "", s.Town ?? "", s.Extra ?? ""));
                added++;
            }
            if (p.MergedChipOnlyId != 0) delete.Add(p.MergedChipOnlyId);
        }
        progress?.Report(5);
        using var bulk = BeginBulk();
        lock (_applyGate)
        {
            Db.ApplyAthleteChanges(save, delete);
            progress?.Report(20);
            Rebuild(PercentReporter.Range(progress, 20, 95));
        }
        _log.Info($"Sporcu eşleştirmesi kaydedildi: {added} yeni, {updated} güncellendi, {delete.Count} göğüs numarasız Tag List kaydı sporcuyla birleştirildi, {races.Count - racesBefore} yeni parkur mesafesi, {groups.Count - groupsBefore} yeni yarış grubu oluşturuldu. {plan.Summary()}");
        LastImportCreatedRaces = races.Count - racesBefore;
        LastImportCreatedGroups = groups.Count - groupsBefore;
        SaveStartListDistanceIssues(new StartListDistanceIssues(emptyBibs.Count, [.. emptyBibs.Take(50)],
            [.. invalid.Select(kv => new InvalidDistanceValue(kv.Key, kv.Value.Count, [.. kv.Value.Take(20)]))]));
        if (plan.NotInTagList.Count > 0)
        {
            _log.Warn($"Sporcu eşleştirmesi: Tag List'te bulunamayan {plan.NotInTagList.Count} sporcu listeye EKLENMEDİ.",
                "göğüs no: " + string.Join(", ", plan.NotInTagList.Take(100).Select(i => i.Row.Bib)) + (plan.NotInTagList.Count > 100 ? ", …" : ""));
        }
        int problems = plan.NotAppliedCount - plan.NotInTagList.Count;
        if (problems > 0) _log.Warn($"Sporcu eşleştirmesi: {problems} sorunlu satır uygulanmadı (tekrarlanan göğüs no / çakışan chip / geçersiz).");
        RecalculateNow();
        StructureChanged?.Invoke();
        progress?.Report(100);
        return (added, updated, delete.Count);
    }

    // ---------------- manuel zaman ----------------
    public ManualTime AddManualTime(string bib, int pointId, DateTime time, string note)
    {
        EnsureWritable();
        bib = bib.Trim();
        var athlete = Engine.FindByBib(bib) ?? throw new ArgumentException($"{bib} numaralı sporcu bulunamadı.");
        if (Engine.Points.All(p => p.Id != pointId)) throw new ArgumentException("Zaman noktası bulunamadı.");
        var saved = Db.AddManualTime(bib, pointId, time, note);
        Engine.ApplyManual(bib, pointId, time);
        _log.Info($"MANUEL ZAMAN: {bib} ({athlete.FullName}) → {TimeFormat.DateClock(time)}, nokta {pointId}. Not: {note}");
        RecalculateNow();
        return saved;
    }

    // ---------------- dışa aktarma ----------------

    /// <summary>
    /// Revizyon 32: dışa aktarılacak sporcular mesafe bölümlerine ayrılır (verilen sıradaki ilk görünüşe göre; bölüm içinde verilen sıra).
    /// Her bölümün ara nokta sütunları ("ara_&lt;nokta&gt;") yalnızca o mesafenin kendi parkurundaki TP'lerdir; değerler
    /// <see cref="AthleteResult.CourseSplits"/>. Başka mesafenin noktası için sütun / boş alan açılmaz.
    /// </summary>
    private List<(string Distance, List<string> Header, List<List<string>> Rows)> ExportSections(
        IEnumerable<(Athlete A, AthleteResult R)> athletes, IReadOnlyList<string> baseHeader, Func<Athlete, AthleteResult, string, List<string>> baseCells)
    {
        var races = Engine.Races.ToDictionary(r => r.Id);
        var sections = new List<(string Distance, List<string> Header, List<List<string>> Rows)>();
        var slotsOf = new List<int[]>();
        var byRace = new Dictionary<int, int>();
        foreach (var (a, r) in athletes)
        {
            int raceId = a.IsUnregistered || !races.ContainsKey(a.RaceId) ? Race.Unassigned : a.RaceId;
            if (!byRace.TryGetValue(raceId, out int si))
            {
                var tps = raceId == Race.Unassigned ? [] : Engine.GetCourseSlots(raceId).Select((s, i) => (s, i)).Where(x => x.s.Role == PointKind.Checkpoint).ToList();
                var header = new List<string>(baseHeader);
                header.AddRange(tps.Select(x => "ara_" + x.s.Point.Name));
                header.Add("tur_sureleri");
                si = sections.Count;
                byRace[raceId] = si;
                sections.Add((races.TryGetValue(raceId, out var race) ? race.Name : "", header, []));
                slotsOf.Add([.. tps.Select(x => x.i)]);
            }
            var f = baseCells(a, r, sections[si].Distance);
            foreach (int slot in slotsOf[si]) f.Add(TimeFormat.Duration(r.CourseSplits is { } cs && slot < cs.Length ? cs[slot] : null));
            f.Add(string.Join(" | ", r.Laps.Select(l => TimeFormat.Duration(l))));
            sections[si].Rows.Add(f);
        }
        return sections;
    }

    /// <summary>CSV: tek mesafe → tek başlık; birden çok mesafe → her mesafe kendi başlık satırıyla, aralarında boş satır (Revizyon 32).</summary>
    private static int WriteSectionsCsv(string path, IReadOnlyList<string> emptyHeader, List<(string Distance, List<string> Header, List<List<string>> Rows)> sections)
    {
        using var w = Csv.CreateWriter(path);
        if (sections.Count == 0) Csv.WriteRow(w, emptyHeader);
        int count = 0;
        for (int i = 0; i < sections.Count; i++)
        {
            if (i > 0) w.WriteLine();
            Csv.WriteRow(w, sections[i].Header);
            foreach (var row in sections[i].Rows)
            {
                Csv.WriteRow(w, row);
                count++;
            }
        }
        return count;
    }

    private static readonly string[] ResultCsvHeader =
    [
        "veri_sinifi", "mesafe", "genel_sira", "kategori_sira", "gogus_no", "chip_id", "ad", "soyad", "ulke", "kulup", "cinsiyet",
        "yas_kategorisi", "durum", "gun_time", "mat_time", "ilk_gecis", "son_gecis",
    ];

    public int ExportResultsCsv(string path)
    {
        var races = Engine.Races.ToDictionary(r => r.Id);
        var rows = Engine.Athletes
            .Select(a => (A: a, R: Engine.GetResult(a.Id)!))
            .OrderBy(x => races.TryGetValue(x.A.RaceId, out var r) ? r.SortOrder : int.MaxValue)
            .ThenBy(x => x.R.OverallRank ?? int.MaxValue)
            .ThenBy(x => x.A.Bib, StringComparer.Ordinal)
            .ToList();
        string cls = DataClass == DataClass.Sim ? "SIMULASYON" : "GERCEK";
        var sections = ExportSections(rows, ResultCsvHeader, (a, r, distance) =>
        [
            cls, distance, r.OverallRank?.ToString(CultureInfo.InvariantCulture) ?? "",
            r.CategoryRank?.ToString(CultureInfo.InvariantCulture) ?? "", a.Bib, a.ChipId, a.FirstName, a.LastName, a.Country, a.Club, a.Gender,
            a.AgeCategory, StatusCode(r.Status), TimeFormat.Duration(r.GunTime), TimeFormat.Duration(r.MatTime),
            TimeFormat.DateClock(r.FirstPass), TimeFormat.DateClock(r.LastPass),
        ]);
        int count = WriteSectionsCsv(path, [.. ResultCsvHeader, "tur_sureleri"], sections);
        _log.Info($"Sonuçlar dışa aktarıldı: {count} sporcu, {sections.Count} mesafe bölümü → {path}");
        return count;
    }

    /// <summary>
    /// Verilen sporcuları, verilen sırayla dışa aktarır (ekrandaki süzülmüş/sıralanmış görünüm ya da seçim).
    /// Uzantı .xlsx ise Excel (birden çok mesafede mesafe başına bir sayfa), değilse CSV yazar. Süreler her zaman tam çözünürlüktedir.
    /// Ara nokta sütunları mesafenin kendi parkurundandır (Revizyon 32).
    /// </summary>
    public int ExportAthletes(string path, IReadOnlyList<int> athleteIds)
    {
        var byId = Engine.Athletes.ToDictionary(a => a.Id);
        string[] baseHeader = [.. ResultCsvHeader, "finish"];
        string cls = DataClass == DataClass.Sim ? "SIMULASYON" : "GERCEK";
        var list = athleteIds.Where(byId.ContainsKey).Select(id => (A: byId[id], R: Engine.GetResult(id))).Where(x => x.R is not null).Select(x => (x.A, x.R!)).ToList();
        var sections = ExportSections(list, baseHeader, (a, r, distance) =>
        [
            cls, distance, r.OverallRank?.ToString(CultureInfo.InvariantCulture) ?? "",
            r.CategoryRank?.ToString(CultureInfo.InvariantCulture) ?? "", a.Bib, a.ChipId, a.FirstName, a.LastName, a.Country, a.Club, a.Gender,
            a.AgeCategory, StatusCode(r.Status), TimeFormat.Duration(r.GunTime), TimeFormat.Duration(r.MatTime),
            TimeFormat.DateClock(r.FirstPass), TimeFormat.DateClock(r.LastPass), TimeFormat.DateClock(r.FinishTime),
        ]);

        int count;
        if (path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            List<XlsxSheet> sheets = sections.Count <= 1
                ? [new XlsxSheet(Name, sections.Count == 0 ? [.. baseHeader, "tur_sureleri"] : sections[0].Header, sections.Count == 0 ? [] : sections[0].Rows)]
                : [.. sections.Select(s => new XlsxSheet(s.Distance.Length > 0 ? s.Distance : "Mesafesiz", s.Header, s.Rows))];
            Xlsx.Write(path, sheets);
            count = sections.Sum(s => s.Rows.Count);
        }
        else
        {
            count = WriteSectionsCsv(path, [.. baseHeader, "tur_sureleri"], sections);
        }
        _log.Info($"Sporcu/sonuç dışa aktarma: {count} kayıt, {sections.Count} mesafe bölümü → {path}");
        return count;
    }

    public long ExportRawCsv(string path)
    {
        var readers = Readers.ToDictionary(r => r.Config.Id, r => r.Config.Name);
        using var w = Csv.CreateWriter(path);
        Csv.WriteRow(w, ["sira_no", "veri_sinifi", "reader", "kayit_turu", "chip_id", "reader_tarih_saat", "isaret", "lrc_dogru", "pc_alis_utc", "ham_satir"]);
        string cls = DataClass == DataClass.Sim ? "SIMULASYON" : "GERCEK";
        long after = 0, count = 0;
        while (true)
        {
            var batch = Db.ReadsAfter(after, 20000);
            if (batch.Count == 0) break;
            foreach (var r in batch)
            {
                Csv.WriteRow(w,
                [
                    r.Seq.ToString(CultureInfo.InvariantCulture), cls, readers.GetValueOrDefault(r.ReaderId, r.ReaderId.ToString(CultureInfo.InvariantCulture)),
                    r.Kind switch { RecordKind.TagRead => "chip", RecordKind.ReaderReport => "reader_rapor", _ => "taninmadi" },
                    r.TagId ?? "", r.ReaderTime?.ToString("yyyy-MM-dd HH:mm:ss.ff", CultureInfo.InvariantCulture) ?? "", r.SeenFlag ?? "",
                    r.LrcOk ? "evet" : "hayir", r.PcReceivedUtc.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture), r.RawLine,
                ]);
                count++;
            }
            after = batch[^1].Seq;
        }
        _log.Info($"Ham okumalar dışa aktarıldı: {count} kayıt → {path}");
        return count;
    }

    public static string StatusCode(AthleteStatus status) => status switch
    {
        AthleteStatus.Finished => "FINISHED",
        AthleteStatus.Started => "STARTED",
        AthleteStatus.Dns => "DNS",
        AthleteStatus.Dnf => "DNF",
        AthleteStatus.Dsq => "DSQ",
        _ => "",
    };

    public async ValueTask DisposeAsync()
    {
        // İkinci çağrı (ör. hem açık kapatma hem "await using") hiçbir şey yapmaz; ObjectDisposedException fırlatmaz.
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        try
        {
            await DisconnectAllAsync().ConfigureAwait(false);
            await CloseControlSessionsAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Error("Reader bağlantıları kapatılırken hata", ex);
        }
        _channel.Writer.TryComplete();
        await _ingestTask.ConfigureAwait(false);
        try
        {
            await StopFolderServicesAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Error("Yarış klasörü servisleri kapatılırken hata", ex);
        }
        _cts.Cancel();
        await _recalcTask.ConfigureAwait(false);
        _cts.Dispose();
        Db.Dispose();
        _raceLock?.Dispose(); // Revizyon 49: yarış kilidi veritabanı kapandıktan sonra bırakılır
        _log.Info($"Yarış kapatıldı: \"{Name}\".");
    }
}

