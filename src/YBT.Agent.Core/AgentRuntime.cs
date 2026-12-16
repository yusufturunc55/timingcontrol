using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Ybt.Agent.Core.Ipc;
using Ybt.Agent.Core.Pairing;
using Ybt.Agent.Core.Security;
using Ybt.Agent.Core.Service;

namespace Ybt.Agent.Core;

/// <summary>Agent çalıştırma seçenekleri. Varsayılanlar üretim kurulumudur; testler / yalıtılmış kurulum kök, boru ve servis adını değiştirir.</summary>
public sealed record AgentOptions
{
    public string Root { get; init; } = AgentPaths.DefaultRoot;
    public string PipeName { get; init; } = AgentOps.DefaultPipeName;
    public string ServiceName { get; init; } = ServiceControl.DefaultName;

    /// <summary>Konsol (geliştirme / test) kipi: servis olmadan çalışır; yönetim işlemlerine Agent'ı başlatan kullanıcı da yetkilidir.</summary>
    public bool ConsoleMode { get; init; }

    public IMachineInfo Machine { get; init; } = new WindowsMachineInfo();
    public TimeSpan HealthTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Revizyon 70: merkezi cihaz uç noktaları zaman aşımı.</summary>
    public TimeSpan CentralTimeout { get; init; } = CentralDeviceClient.DefaultTimeout;

    /// <summary>Revizyon 70: testte sahte HTTP işleyicisi (null = gerçek ağ).</summary>
    public System.Net.Http.HttpMessageHandler? CentralHandler { get; init; }

    /// <summary>Revizyon 70: heartbeat aralığı (null = sunucunun bildirdiği, varsayılan 10 sn). Yalnızca testler kısaltır.</summary>
    public TimeSpan? HeartbeatInterval { get; init; }

    /// <summary>Revizyon 70: sunucu son heartbeat'ten bu süre sonra cihazı çevrimdışı sayar; Client'taki "bağlı" göstergesi aynı kuralı kullanır.</summary>
    public TimeSpan OnlineWindow { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Revizyon 71: yarış durumu bu süreden eskiyse "belirlenemedi" sayılır (reader saati değiştirilmez).</summary>
    public TimeSpan RaceStateValidFor { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Revizyon 71: reader bağlantısı / saat denetimi seçenekleri (testler değiştirir).</summary>
    public Readers.AgentReaderOptions Readers { get; init; } = new();
}

/// <summary>Aynı bilgisayarda (aynı boru adıyla) ikinci Agent örneği.</summary>
public sealed class AgentAlreadyRunningException(string message) : Exception(message);

/// <summary>
/// Revizyon 62: YBT Agent'ın çalışma zamanı — arka plan işlerinin TEK sahibi. Sorumluluklar (bu revizyon): tek örnek kilidi, veri
/// klasörü, kalıcı kimlik, yapılandırma, yerel SQLite deposu, yerel IPC sunucusu, merkezi sunucu sağlık denetimi (düzenli + istek
/// üzerine) ve Revizyon 70'ten beri güvenli cihaz eşleştirme + 10 sn'lik kimliği doğrulanmış heartbeat + atanmış reader listesi.
/// Revizyon 71: merkezden gelen yarış görevi, atanmış reader bağlantıları, ham chip kaydı ve saat denetimi
/// (<see cref="Readers.AgentReaderManager"/>). Geliştirilmeyen (merkeze chip aktarımı) durumda açıkça bildirilir. Client kapansa da, internet kesilse de Agent çalışmayı sürdürür (Client'a bağımlı değildir).
/// </summary>
public sealed partial class AgentRuntime : IServiceWork, IAsyncDisposable
{
    public const int ExitAlreadyRunning = 3;
    public const int ExitStartFailed = 4;

    private readonly AgentOptions _options;
    private readonly object _gate = new();
    private FileStream? _instance;
    private AgentPipeServer? _pipe;
    private CancellationTokenSource? _cts;
    private Task? _healthLoop;
    private AgentConfig _config = new();
    private bool _configCorrupt;
    private string? _configProblem;
    private AgentIdentityResult? _identity;
    private ServerHealthResult? _lastHealth;
    private readonly SemaphoreSlim _healthSignal = new(0);

    // Revizyon 70: güvenli eşleştirme + heartbeat.
    private PairingInfo? _pairing;
    private string? _deviceKey;
    private string? _pairingProblem;
    private HeartbeatStatus? _heartbeat;
    private IReadOnlyList<AssignedReader>? _readers;
    private DateTime? _readersUtc;
    private long _readersRevision = -1;
    private Task? _heartbeatLoop;
    private readonly SemaphoreSlim _heartbeatSignal = new(0);
    private readonly SemaphoreSlim _pairGate = new(1, 1);
    private string? _lastPairError;

    // Revizyon 71: yarış görevi + reader'lar.
    private readonly Readers.AgentReaderManager _manager;
    private bool _managerStopped;
    private RaceTask? _task;
    private bool _taskSaved;
    private string? _raceState;
    private DateTime? _raceStateUtc;

    public AgentRuntime(AgentOptions options)
    {
        _options = options;
        Paths = new AgentPaths(options.Root);
        Log = new AgentLog(Paths.Logs);
        Store = new LocalStore(Paths);
        var readerOptions = options.Readers.CapabilityFile is null
            ? options.Readers with { CapabilityFile = Path.Combine(Paths.Config, Timing.Clock.ReaderCapabilityStore.FileName) }   // Revizyon 107
            : options.Readers;
        _manager = new Readers.AgentReaderManager(readerOptions, Store, Log, ClockChangeBlocker, CurrentRaceUid, CurrentPointUid, CurrentAttempt);
        _manager.Changed += WakeHeartbeat;
        _manager.ReadsStored += WakeTransfer; // Revizyon 92
    }

    public AgentPaths Paths { get; }
    public AgentLog Log { get; }
    public LocalStore Store { get; }
    public DateTime StartedUtc { get; private set; }
    public int? FatalExitCode { get; private set; }
    public event Action? Faulted;

    public AgentIdentityResult? Identity => _identity;

    public void Start()
    {
        try
        {
            StartCore();
        }
        catch (AgentAlreadyRunningException ex)
        {
            FatalExitCode = ExitAlreadyRunning;
            Log.Warn(ex.Message);
            ReleaseInstance();
            throw;
        }
        catch (Exception ex)
        {
            FatalExitCode = ExitStartFailed;
            Log.Error("Agent başlatılamadı", ex);
            ReleaseInstance();
            throw;
        }
    }

    private void StartCore()
    {
        // Tek örnek (iki katman): (1) veri klasörü kilidi — aynı klasörü kullanan ikinci Agent başlamaz (süreç sonlanınca Windows kilidi
        // bırakır; bayat kilit dosyası sorun olmaz); (2) IPC borusu FirstPipeInstance — aynı boru adıyla ikinci Agent / taklitçi başlamaz.
        Directory.CreateDirectory(Paths.Root);
        try
        {
            _instance = new FileStream(Path.Combine(Paths.Root, "agent.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (IOException)
        {
            throw new AgentAlreadyRunningException($"İkinci Agent örneği engellendi: \"{Paths.Root}\" veri klasörünü kullanan bir Agent zaten çalışıyor.");
        }

        Paths.EnsureFolders();
        StartedUtc = DateTime.UtcNow;
        Log.Info($"YBT Agent başladı (v{AgentVersion.Text}, {(_options.ConsoleMode ? "konsol kipi" : "servis " + _options.ServiceName)}, veri {Paths.Root}).");

        _identity = AgentIdentityStore.LoadOrCreate(Paths, _options.Machine, Log);
        var load = AgentConfigStore.Load(Paths);
        _config = load.Config;
        _configProblem = load.Problem;
        _configCorrupt = load.Problem is not null;
        if (load.Problem is not null) Log.Warn(load.Problem + " Varsayılan yapılandırmayla çalışılıyor; dosya değiştirilmedi.");

        var store = Store.Initialize();
        Log.Info($"Yerel veritabanı: {store.Message}");
        LoadPairing();

        _cts = new CancellationTokenSource();
        _pipe = new AgentPipeServer(_options.PipeName, _options.ConsoleMode, Log, HandleAsync);
        try
        {
            _pipe.Start();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new AgentAlreadyRunningException($"IPC borusu \"{_options.PipeName}\" açılamadı (başka bir süreç aynı adı kullanıyor olabilir): {ex.Message}");
        }
        InitRemote(); // Revizyon 96 (2. aşama): kesilen reader'lar, komut kaydı, yeniden başlatma sonucu (reader'lar uygulanmadan önce)
        _manager.Start();
        ApplyReaders();
        _healthLoop = Task.Run(() => HealthLoopAsync(_cts.Token));
        _heartbeatLoop = Task.Run(() => HeartbeatLoopAsync(_cts.Token));
        _transferLoop = Task.Run(() => TransferLoopAsync(_cts.Token)); // Revizyon 92
        _commandLoop = Task.Run(() => CommandLoopAsync(_cts.Token)); // Revizyon 96 (2. aşama)
    }

    // ===================================================================== Revizyon 70: eşleştirme ve heartbeat

    private DeviceKeyStore Keys => new(Paths);

    private string TaskCacheFile => Path.Combine(Paths.Config, "gorev.json");

    private sealed record TaskCache(DateTime Utc, string ComputerUid, RaceTask? Task);

    private string CurrentRaceUid()
    {
        lock (_gate) return _task?.RaceUid ?? "";
    }

    /// <summary>Revizyon 73: reader'ın şimdiki görevdeki kontrol noktası (bilinmiyorsa boş).</summary>
    private string CurrentPointUid(string readerUid)
    {
        lock (_gate) return _task?.ReaderPoints?.FirstOrDefault(p => string.Equals(p.ReaderUid, readerUid, StringComparison.OrdinalIgnoreCase))?.PointUid ?? "";
    }

    /// <summary>Alındı onayı: YALNIZCA yerel diske kaydedilmiş görev için (kaydedilemediyse merkezde "alındı" görünmez).</summary>
    private TaskAck? CurrentAck()
    {
        lock (_gate) return _taskSaved && _task is { } t ? new TaskAck(t.RaceUid, t.Revision) : null;
    }

    private void WakeHeartbeat()
    {
        // Reader durumu değişti: merkez eski rengi göstermesin diye sıradaki heartbeat beklenmeden gönderilir (en çok bir bekleyen uyarı).
        if (_heartbeatSignal.CurrentCount == 0) _heartbeatSignal.Release();
    }

    /// <summary>Reader saatini değiştirmeyi engelleyen neden. Yarış durumu güncel ve kesin değilse ENGELLENİR.</summary>
    private string? ClockChangeBlocker()
    {
        lock (_gate)
        {
            if (PairingStateOf(_config) != PairingStateKind.Paired) return "Merkezi cihaz ataması bekleniyor.";
            if (_raceState is null || _raceStateUtc is not { } t || DateTime.UtcNow - t > _options.RaceStateValidFor)
                return "Yarış durumu merkezi sunucudan doğrulanamadı; yarış güvenliği nedeniyle zaman eşitleme kapalı.";
            return _raceState switch
            {
                "none" or "active" => null,
                "running" => "Yarış sürüyor; yarış güvenliği nedeniyle zaman eşitleme kapalı.",
                _ => "Yarış durumu belirlenemedi; yarış güvenliği nedeniyle zaman eşitleme kapalı.",
            };
        }
    }

    /// <summary>Atanmış reader'ları (eşleştirme geçerliyse) bağlantı yöneticisine verir; eşleştirme yoksa hepsi kapatılır.</summary>
    private void ApplyReaders()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                IReadOnlyList<AssignedReader> list;
                lock (_gate) list = PairingStateOf(_config) == PairingStateKind.Paired ? _readers ?? [] : [];
                await _manager.ApplyAsync(list).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error("Reader atamaları uygulanamadı", ex);
            }
        });
    }

    /// <summary>_gate içinde: heartbeat yanıtındaki yarış görevi. Merkezin bildirmediği (eski sunucu) durumda görev değiştirilmez.</summary>
    private void TakeTask(HeartbeatReply reply, DateTime now)
    {
        if (reply.RaceState is not { } state) return;
        if (state != _raceState) Log.Info($"Merkezi yarış durumu: {state}" + (reply.Task is { } x ? $" ({x.RaceName})." : "."));
        _raceState = state;
        _raceStateUtc = now;
        bool same = JsonSerializer.Serialize(reply.Task) == JsonSerializer.Serialize(_task);
        // Revizyon 84: YBT.exe'de mesafe sıfırlandı (yeni yarış denemesi) — günlüğe yazılır; görev aşağıda yeniden kaydedilir.
        foreach (var a in reply.Task?.Attempts ?? [])
        {
            int before = _task?.Attempts?.FirstOrDefault(x => x.Distance == a.Distance)?.Attempt ?? 1;
            if (_task is not null && a.Attempt > before) Log.Info($"Yarış sıfırlandı: {a.Distance} — yeni deneme {a.Attempt} (önceki {before}).");
        }
        _task = reply.Task;
        if (reply.ClockCheckSeconds is { } check && reply.ClockToleranceMs is { } tol) _manager.SetClockSettings(check, tol);
        if (!same || !_taskSaved)
        {
            SaveTask(now);
            // Onay sıradaki heartbeat beklenmeden gönderilir.
            if (_taskSaved && _task is not null) WakeHeartbeat();
        }
    }

    private void SaveTask(DateTime now)
    {
        try
        {
            _taskSaved = false;
            AtomicFile.WriteJson(TaskCacheFile, new TaskCache(now, _pairing?.ComputerUid ?? "", _task));
            _taskSaved = true;
            Log.Info(_task is { } t ? $"Yarış görevi alındı: {t.RaceName} — {string.Join(", ", t.Points)}." : "Bu bilgisayar için etkin yarış görevi yok.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Yarış görevi önbelleği yazılamadı: " + ex.Message);
        }
    }

    private string ReadersCacheFile => Path.Combine(Paths.Config, "atanmis-readerlar.json");

    private sealed record ReadersCache(DateTime Utc, long Revision, string ComputerUid, IReadOnlyList<AssignedReader> Readers);

    /// <summary>Açılışta eşleştirme bilgisini ve cihaz anahtarını okur. Sorun olursa eşleştirme "kullanılamaz" sayılır; dosyalar DEĞİŞTİRİLMEZ.</summary>
    private void LoadPairing()
    {
        var load = PairingStore.Load(Paths);
        _pairing = load.Info;
        _pairingProblem = load.Problem;
        if (load.Problem is not null) Log.Warn(load.Problem + " Cihaz eşleştirilmemiş sayılıyor; dosya değiştirilmedi.");
        if (_pairing is null) return;
        string ourId = _identity?.Identity?.AgentId.ToString("D") ?? "";
        if (!string.Equals(_pairing.AgentId, ourId, StringComparison.OrdinalIgnoreCase))
        {
            _pairingProblem = "Eşleştirme bu Agent kimliğine ait değil (kimlik değişmiş ya da dosya başka bilgisayardan kopyalanmış). Yeniden eşleştirin.";
            Log.Warn(_pairingProblem);
            return;
        }
        if (_pairing.RevokedUtc is not null) return;
        try
        {
            _deviceKey = Keys.Load();
            if (_deviceKey is null) _pairingProblem = "Cihaz anahtarı bulunamadı. Yeniden eşleştirin.";
        }
        catch (CryptographicException ex)
        {
            _pairingProblem = "Cihaz anahtarı çözülemedi (başka bilgisayardan kopyalanmış ya da bozuk olabilir). Yeniden eşleştirin. Ayrıntı: " + ex.Message;
        }
        if (_pairingProblem is not null) Log.Warn(_pairingProblem);
        else Log.Info($"Eşleştirme yüklendi: merkezi bilgisayar {_pairing.ComputerName} ({_pairing.ComputerUid}), sunucu {_pairing.ServerUrl}.");
        try
        {
            if (File.Exists(ReadersCacheFile) && JsonSerializer.Deserialize<ReadersCache>(File.ReadAllText(ReadersCacheFile)) is { } cache
                && cache.ComputerUid == _pairing.ComputerUid)
            {
                _readers = cache.Readers;
                _readersUtc = cache.Utc;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warn("Atanmış reader önbelleği okunamadı (sunucudan yeniden alınacak): " + ex.Message);
        }
        try
        {
            // Çevrimdışı açılış: son doğrulanmış görev gösterilir; yarış DURUMU eski sayılır (saat değiştirme kapalı kalır).
            if (File.Exists(TaskCacheFile) && JsonSerializer.Deserialize<TaskCache>(File.ReadAllText(TaskCacheFile)) is { } task && task.ComputerUid == _pairing.ComputerUid)
            {
                _task = task.Task;
                _taskSaved = true;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warn("Yarış görevi önbelleği okunamadı (sunucudan yeniden alınacak): " + ex.Message);
        }
        LoadPassed();   // Revizyon 99
        LoadChipMap();  // Revizyon 103
    }

    private PairingStateKind PairingStateOf(AgentConfig config)
    {
        if (_pairing is null || !SameAgent()) return PairingStateKind.NotPaired;
        if (_pairing.RevokedUtc is not null) return PairingStateKind.Revoked;
        if (_deviceKey is null) return PairingStateKind.KeyMissing;
        if (!string.Equals(config.ServerUrl.TrimEnd('/'), _pairing.ServerUrl.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)) return PairingStateKind.ServerChanged;
        return PairingStateKind.Paired;
    }

    private bool SameAgent() => _pairing is not null && string.Equals(_pairing.AgentId, _identity?.Identity?.AgentId.ToString("D") ?? "", StringComparison.OrdinalIgnoreCase);

    private DeviceHello Hello() => new(
        _identity?.Identity?.AgentId.ToString("D") ?? "",
        _options.Machine.ComputerName,
        AgentVersion.Text,
        [.. _options.Machine.Addresses().Select(a => a.Address)],
        RuntimeInformation.OSDescription);

    /// <summary>Revizyon 96: heartbeat'e eklenen yerel aktarım sayaçları (görev yoksa null — sunucu eski bildirimi "başka görev" sayar).</summary>
    private TransferReport? CurrentTransfer()
    {
        RaceTask? task;
        lock (_gate) task = _task;
        if (task is null || string.IsNullOrEmpty(task.RaceUid)) return null;
        string attempt = AttemptOf(task);
        var (total, _) = ReadSummary(task.RaceUid, attempt);
        var t = TransferSummary(task.RaceUid, attempt);
        return new TransferReport(task.RaceUid, attempt, total, t.Counts.Sent, t.Counts.Pending, t.Counts.Rejected, t.Counts.LastReceivedUtc,
            t.LastOkUtc, t.Message ?? "");
    }

    private TimeSpan HeartbeatInterval() =>
        _options.HeartbeatInterval ?? TimeSpan.FromSeconds(Math.Clamp(_pairing?.HeartbeatSeconds ?? 10, 5, 300));

    private async Task HeartbeatLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                AgentConfig config;
                string? key;
                PairingStateKind state;
                lock (_gate)
                {
                    config = _config.Clone();
                    key = _deviceKey;
                    state = PairingStateOf(config);
                }
                if (state == PairingStateKind.Paired && key is not null) await HeartbeatOnceAsync(config, key, ct).ConfigureAwait(false);
                await _heartbeatSignal.WaitAsync(HeartbeatInterval(), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Düzgün kapanış.
        }
        catch (Exception ex)
        {
            Log.Error("Heartbeat döngüsü beklenmedik hatayla durdu; servis yeniden başlatılacak", ex);
            FatalExitCode = 5;
            Faulted?.Invoke();
        }
    }

    private async Task HeartbeatOnceAsync(AgentConfig config, string key, CancellationToken ct)
    {
        var r = await CentralDeviceClient.HeartbeatAsync(config.ServerUrl, config.AllowDevelopmentHttp, key, Hello() with { Readers = _manager.Reports(), TaskAck = CurrentAck(), Transfer = CurrentTransfer(), Health = CurrentHealth(), Passed = CurrentPassedReport() }, _options.CentralTimeout, _options.CentralHandler, ct)
            .ConfigureAwait(false);
        var now = DateTime.UtcNow;
        int interval = (int)HeartbeatInterval().TotalSeconds;
        bool fetchReaders = false, fetchChipMap = false;
        lock (_gate)
        {
            if (!ReferenceEquals(key, _deviceKey)) return; // bu arada yeniden eşleştirildi / iptal edildi
            var previous = _heartbeat;
            switch (r.State)
            {
                case CentralCallState.Ok:
                    _heartbeat = new HeartbeatStatus(now, now, $"Merkezi sunucuya bağlı (heartbeat {r.ElapsedMs} ms).", true, interval);
                    if (previous is null || !previous.Online || previous.LastOkUtc != previous.LastAttemptUtc) Log.Info("Heartbeat: merkezi sunucuya bağlı.");
                    if (r.Value!.ComputerName is { Length: > 0 } name && _pairing is not null && name != _pairing.ComputerName)
                    {
                        Log.Info($"Merkezi bilgisayar adı değişti: \"{_pairing.ComputerName}\" → \"{name}\".");
                        _pairing.ComputerName = name;
                        PairingStore.Save(Paths, _pairing);
                    }
                    TakeTask(r.Value, now);
                    TakePassed(r.Value, now);   // Revizyon 99
                    fetchReaders = r.Value.InventoryRevision != _readersRevision;
                    fetchChipMap = ChipMapStale();   // Revizyon 103
                    break;
                case CentralCallState.Revoked:
                    RevokeLocally(now, r.Message);
                    return;
                default:
                    _heartbeat = new HeartbeatStatus(now, previous?.LastOkUtc, r.Message, false, interval);
                    if (previous is null || previous.LastOkUtc == previous.LastAttemptUtc) Log.Warn("Heartbeat başarısız: " + r.Message);
                    break;
            }
        }
        if (fetchReaders) await RefreshReadersAsync(config, key, r.Value!.InventoryRevision, ct).ConfigureAwait(false);
        if (fetchChipMap) await RefreshChipMapAsync(config, key, ct).ConfigureAwait(false);
        if (r.State == CentralCallState.Ok) TakeCommands(r.Value!.Commands); // Revizyon 96 (2. aşama)
    }

    private void RevokeLocally(DateTime now, string reason)
    {
        // _gate içinde çağrılır. Anahtar silinir (bir daha gönderilmez); eşleştirme bilgisi iptal zamanıyla saklanır (Client neden gösterir).
        try
        {
            Keys.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("İptal edilen cihaz anahtarı silinemedi (kullanılmayacak): " + ex.Message);
        }
        _deviceKey = null;
        if (_pairing is not null)
        {
            _pairing.RevokedUtc = now;
            PairingStore.Save(Paths, _pairing);
        }
        _readers = null;
        _readersUtc = null;
        _readersRevision = -1;
        _task = null;
        _taskSaved = false;
        _raceState = null;
        _raceStateUtc = null;
        ClearPassed();   // Revizyon 99
        ClearChipMap();  // Revizyon 103
        try
        {
            if (File.Exists(TaskCacheFile)) File.Delete(TaskCacheFile);
            if (File.Exists(ReadersCacheFile)) File.Delete(ReadersCacheFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Atanmış reader önbelleği silinemedi: " + ex.Message);
        }
        ApplyReaders();
        _heartbeat = new HeartbeatStatus(now, _heartbeat?.LastOkUtc, "Eşleştirme merkezi sunucuda kaldırıldı: " + reason, false, _heartbeat?.IntervalSeconds ?? 10);
        Log.Warn($"Merkezi sunucu bu cihazın eşleştirmesini kaldırdı ya da anahtarı reddetti ({reason}). Cihaz anahtarı silindi; yeni eşleştirme kodu gerekir.");
    }

    private async Task RefreshReadersAsync(AgentConfig config, string key, long revision, CancellationToken ct)
    {
        var r = await CentralDeviceClient.ReadersAsync(config.ServerUrl, config.AllowDevelopmentHttp, key, _options.CentralTimeout, _options.CentralHandler, ct)
            .ConfigureAwait(false);
        lock (_gate)
        {
            if (!ReferenceEquals(key, _deviceKey)) return;
            if (r.State == CentralCallState.Revoked)
            {
                RevokeLocally(DateTime.UtcNow, r.Message);
                return;
            }
            if (r.State != CentralCallState.Ok)
            {
                Log.Warn("Atanmış reader listesi alınamadı (önceki liste korunuyor): " + r.Message);
                return;
            }
            _readers = r.Value!.Readers;
            _readersUtc = DateTime.UtcNow;
            _readersRevision = r.Value.InventoryRevision;
            try
            {
                AtomicFile.WriteJson(ReadersCacheFile, new ReadersCache(_readersUtc.Value, _readersRevision, _pairing?.ComputerUid ?? "", _readers));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn("Atanmış reader önbelleği yazılamadı: " + ex.Message);
            }
            Log.Info($"Atanmış reader listesi alındı: {_readers.Count} reader (envanter revizyonu {revision}).");
            ApplyReaders();
        }
    }

    private async Task<AgentResponse> PairAsync(AgentRequest request, IpcCaller caller, CancellationToken ct)
    {
        var r = await PairCoreAsync(request, caller, ct).ConfigureAwait(false);
        lock (_gate) _lastPairError = r.Ok ? null : r.Error;
        return r.Ok ? AgentResponse.Success(BuildStatus()) : r;
    }

    private async Task<AgentResponse> PairCoreAsync(AgentRequest request, IpcCaller caller, CancellationToken ct)
    {
        var args = request.Args?.Deserialize<PairArgs>(IpcJson.Options);
        if (CentralDeviceClient.CodeProblem(args?.Code) is { } codeProblem) return AgentResponse.Fail(codeProblem);
        AgentConfig config;
        lock (_gate) config = _config.Clone();
        if (config.ServerUrl.Length == 0) return AgentResponse.Fail("Önce merkezi sunucu adresini kaydedin (Adım 2).");
        var hello = Hello();
        if (hello.AgentId.Length == 0) return AgentResponse.Fail("Agent kimliği oluşturulamadı; eşleştirme yapılamaz. Agent kaydını inceleyin.");
        await _pairGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var r = await CentralDeviceClient.PairAsync(config.ServerUrl, config.AllowDevelopmentHttp, args!.Code, hello, _options.CentralTimeout, _options.CentralHandler, ct)
                .ConfigureAwait(false);
            if (r.State != CentralCallState.Ok)
            {
                // Girilen kod günlüğe YAZILMAZ.
                Log.Warn($"Cihaz eşleştirme başarısız ({caller.User}): {r.Message}");
                return AgentResponse.Fail(r.State == CentralCallState.Unreachable ? r.Message : "Eşleştirilemedi: " + r.Message);
            }
            var reply = r.Value!;
            if (!string.Equals(reply.AgentId, hello.AgentId, StringComparison.OrdinalIgnoreCase) || !reply.DeviceKey.StartsWith("ybtd_", StringComparison.Ordinal))
            {
                Log.Warn("Cihaz eşleştirme yanıtı beklenen biçimde değil; kaydedilmedi.");
                return AgentResponse.Fail("Sunucunun eşleştirme yanıtı beklenen biçimde değil; kaydedilmedi.");
            }
            var now = DateTime.UtcNow;
            var info = new PairingInfo
            {
                ServerUrl = config.ServerUrl,
                ComputerUid = reply.ComputerUid,
                ComputerName = reply.ComputerName,
                AgentId = hello.AgentId,
                PairedUtc = now,
                KeyPrefix = reply.DeviceKey[..12],
                HeartbeatSeconds = reply.HeartbeatSeconds,
            };
            lock (_gate)
            {
                Keys.Save(reply.DeviceKey);
                PairingStore.Save(Paths, info);
                _pairing = info;
                _deviceKey = reply.DeviceKey;
                _pairingProblem = null;
                _heartbeat = new HeartbeatStatus(now, now, "Eşleştirildi; heartbeat başlıyor.", true, (int)HeartbeatInterval().TotalSeconds);
                _readers = null;
                _readersUtc = null;
                _readersRevision = -1;
                _task = null;
                _taskSaved = false;
                _raceState = null;
                _raceStateUtc = null;
                _chipMap = null;   // Revizyon 103: yeni eşleştirmede liste merkezden yeniden alınır
                ApplyReaders();
            }
            Log.Info($"Cihaz eşleştirildi: merkezi bilgisayar {info.ComputerName} ({info.ComputerUid}), sunucu {info.ServerUrl} ({caller.User}). Cihaz anahtarı şifreli saklandı.");
            _heartbeatSignal.Release();
            return AgentResponse.Success(null);
        }
        finally
        {
            _pairGate.Release();
        }
    }

    private async Task HealthLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                AgentConfig config;
                lock (_gate) config = _config.Clone();
                if (config.ServerUrl.Length > 0) await CheckConfiguredAsync(config, ct).ConfigureAwait(false);
                await _healthSignal.WaitAsync(TimeSpan.FromSeconds(config.HealthIntervalSeconds), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Düzgün kapanış.
        }
        catch (Exception ex)
        {
            Log.Error("Sağlık denetimi döngüsü beklenmedik hatayla durdu; servis yeniden başlatılacak", ex);
            FatalExitCode = 5;
            Faulted?.Invoke();
        }
    }

    private async Task<ServerHealthResult> CheckConfiguredAsync(AgentConfig config, CancellationToken ct)
    {
        var result = await ServerHealth.CheckAsync(config.ServerUrl, config.AllowDevelopmentHttp, _options.HealthTimeout, ct: ct).ConfigureAwait(false);
        ServerHealthResult? previous;
        lock (_gate)
        {
            previous = _lastHealth;
            _lastHealth = result;
        }
        if (previous is null || previous.State != result.State) Log.Info($"Merkezi sunucu durumu: {result.State} — {result.Message}");
        return result;
    }

    internal async Task<AgentResponse> HandleAsync(AgentRequest request, IpcCaller caller, CancellationToken ct)
    {
        switch (request.Op)
        {
            case AgentOps.Ping:
                return AgentResponse.Success(new { pong = true, version = AgentVersion.Text });
            case AgentOps.Status:
                return AgentResponse.Success(BuildStatus());
            case AgentOps.Logs:
            {
                int max = request.Args?["max"]?.GetValue<int>() ?? 200;
                return AgentResponse.Success(Log.Tail(Math.Clamp(max, 1, 1000)));
            }
            case AgentOps.TestServer:
            {
                var args = request.Args?.Deserialize<ServerArgs>(IpcJson.Options);
                if (args is null)
                {
                    AgentConfig config;
                    lock (_gate) config = _config.Clone();
                    return AgentResponse.Success(await CheckConfiguredAsync(config, ct).ConfigureAwait(false));
                }
                // Kaydedilmemiş adres sınanır (sihirbaz); yapılandırma değişmez.
                return AgentResponse.Success(await ServerHealth.CheckAsync(args.Url, args.AllowDevelopmentHttp, _options.HealthTimeout, ct: ct).ConfigureAwait(false));
            }
            case AgentOps.SetServer:
            {
                var args = request.Args?.Deserialize<ServerArgs>(IpcJson.Options);
                if (args is null) return AgentResponse.Fail("Sunucu adresi verilmedi.");
                var check = ServerAddressPolicy.Check(args.Url, args.AllowDevelopmentHttp);
                if (!check.Valid) return AgentResponse.Fail(check.Problem!);
                string before;
                lock (_gate)
                {
                    before = _config.ServerUrl;
                    var next = _config.Clone();
                    next.ServerUrl = check.Normalized;
                    next.AllowDevelopmentHttp = args.AllowDevelopmentHttp && check.Address!.Scheme == Uri.UriSchemeHttp;
                    AgentConfigStore.Save(Paths, next, _configCorrupt);
                    _config = next;
                    _configCorrupt = false;
                    _configProblem = null;
                    _lastHealth = null;
                }
                Log.Info($"AYAR DEĞİŞTİ: merkezi sunucu adresi \"{before}\" → \"{check.Normalized}\" ({caller.User}).");
                _healthSignal.Release();
                ApplyReaders();
                return AgentResponse.Success(BuildStatus());
            }
            case AgentOps.SyncReader:
            {
                var args = request.Args?.Deserialize<SyncReaderArgs>(IpcJson.Options);
                if (string.IsNullOrWhiteSpace(args?.DeviceUid)) return AgentResponse.Fail("Reader belirtilmedi.");
                var (ok, message) = await _manager.SyncAsync(args.DeviceUid, caller.User, ct).ConfigureAwait(false);
                return ok ? AgentResponse.Success(new { message }) : AgentResponse.Fail(message);
            }
            case AgentOps.Pair:
                return await PairAsync(request, caller, ct).ConfigureAwait(false);
            case AgentOps.ClientPoll:
                return ClientPoll(request.Args); // Revizyon 96 (2. aşama)
            case AgentOps.ClientAck:
                return ClientAck(request.Args);
            case AgentOps.CompleteSetup:
            {
                lock (_gate)
                {
                    var next = _config.Clone();
                    next.SetupCompletedUtc = DateTime.UtcNow;
                    AgentConfigStore.Save(Paths, next, _configCorrupt);
                    _config = next;
                    _configCorrupt = false;
                }
                Log.Info($"İlk kurulum sihirbazı tamamlandı ({caller.User}).");
                return AgentResponse.Success(BuildStatus());
            }
            default:
                return AgentResponse.Fail($"Bilinmeyen işlem: {request.Op}");
        }
    }

    public AgentStatus BuildStatus()
    {
        AgentConfig config;
        ServerHealthResult? health;
        PairingStateKind pairing;
        PairingInfo? info;
        HeartbeatStatus? heartbeat;
        IReadOnlyList<AssignedReader>? readers;
        DateTime? readersUtc;
        string? pairingProblem;
        string? lastPairError;
        RaceTask? task;
        string? raceState;
        lock (_gate)
        {
            task = _task;
            raceState = _raceStateUtc is { } rt && DateTime.UtcNow - rt <= _options.RaceStateValidFor ? _raceState : null;
            lastPairError = _lastPairError;
            config = _config.Clone();
            health = _lastHealth;
            pairing = PairingStateOf(config);
            info = _pairing;
            heartbeat = _heartbeat;
            readers = _readers;
            readersUtc = _readersUtc;
            pairingProblem = _pairingProblem;
        }
        // Çevrimiçi göstergesi sunucuyla aynı kural: son başarılı heartbeat 30 sn içinde.
        if (heartbeat is not null) heartbeat = heartbeat with { Online = pairing == PairingStateKind.Paired && heartbeat.LastOkUtc is { } ok && DateTime.UtcNow - ok <= _options.OnlineWindow };
        string? pairingMessage = pairing switch
        {
            PairingStateKind.Revoked => "Eşleştirme merkezi sunucuda kaldırıldı. Web Admin'den yeni kod alıp yeniden eşleştirin.",
            PairingStateKind.ServerChanged => $"Eşleştirme başka bir sunucu adresi için yapılmış ({info?.ServerUrl}). Bu adresle yeniden eşleştirin.",
            PairingStateKind.KeyMissing => pairingProblem ?? "Cihaz anahtarı okunamıyor. Yeniden eşleştirin.",
            _ => pairingProblem,
        };
        var machine = _options.Machine;
        var id = _identity;
        bool paired = pairing == PairingStateKind.Paired;
        string attempt = AttemptOf(task);
        var (chipCount, lastChips) = ReadSummary(paired ? task?.RaceUid ?? "" : "", attempt);
        var transfer = TransferSummary(paired ? task?.RaceUid ?? "" : "", attempt);
        var passedNow = PassedViewFor(paired ? task : null, attempt, heartbeat?.Online == true);   // Revizyon 103: yerel sayım önce
        return new AgentStatus
        {
            AgentId = id?.Identity?.AgentId.ToString("D") ?? "",
            IdentityState = id?.State.ToString() ?? "",
            IdentityMessage = id?.Message ?? "",
            WindowsComputerName = machine.ComputerName,
            CentralComputerName = pairing == PairingStateKind.Paired ? info?.ComputerName : null,
            CentralComputerUid = pairing == PairingStateKind.Paired ? info?.ComputerUid : null,
            PairedUtc = info?.PairedUtc,
            PairedServerUrl = info?.ServerUrl,
            Heartbeat = pairing == PairingStateKind.Paired || pairing == PairingStateKind.Revoked ? heartbeat : null,
            AssignedReaders = pairing == PairingStateKind.Paired ? readers : null,
            AssignedReadersUtc = pairing == PairingStateKind.Paired ? readersUtc : null,
            PairingMessage = pairingMessage,
            LastPairingError = lastPairError,
            Addresses = machine.Addresses(),
            ServerUrl = config.ServerUrl,
            AllowDevelopmentHttp = config.AllowDevelopmentHttp,
            LastHealth = health,
            PairingState = pairing.ToString(),
            AgentVersion = AgentVersion.Text,
            AgentRevision = AgentVersion.Revision(typeof(AgentRuntime).Assembly),
            ConsoleMode = _options.ConsoleMode,
            ServiceName = _options.ServiceName,
            AgentStartedUtc = StartedUtc,
            MachineUptimeSeconds = Math.Round(machine.Uptime.TotalSeconds),
            MachineTimeUtc = DateTime.UtcNow,
            TimeZone = TimeZoneInfo.Local.DisplayName,
            TimeServiceState = ServiceControl.Query("W32Time").Text,
            DataFolder = Paths.Root,
            Store = Store.Info(),
            ConfigProblem = _configProblem,
            SetupCompletedUtc = config.SetupCompletedUtc,
            Task = paired ? task : null,
            RaceState = paired ? raceState : null,
            Readers = paired ? _manager.Cards() : [],
            ChipCount = chipCount,
            LastChips = lastChips,
            ReadersImplemented = true,
            TransferImplemented = true,
            SentCount = transfer.Counts.Sent,
            PendingCount = transfer.Counts.Pending + transfer.Counts.Rejected,
            RejectedCount = transfer.Counts.Rejected,
            LastReadUtc = transfer.Counts.LastReceivedUtc,
            LastTransferUtc = transfer.LastOkUtc,
            TransferMessage = transfer.Message,
            Attempt = paired ? attempt : "",
            PassedAthletes = passedNow.Total,
            PassedItems = passedNow.Items,
            PassedAsOfUtc = passedNow.AsOfUtc,
            PassedCurrent = passedNow.Current,
            PassedSource = passedNow.Source,
            PassedNote = passedNow.Note,
            PassedNoteWarn = passedNow.Warn,
            PassedAthletesCentral = passedNow.Central,
            PassedCentralCurrent = passedNow.CentralCurrent,
        };
    }

    private (long, IReadOnlyList<ChipView>) ReadSummary(string raceUid, string attempt)
    {
        try
        {
            return Store.Reads(raceUid, 60, attempt);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            Log.Warn("Chip okumaları okunamadı: " + ex.Message);
            return (0, []);
        }
    }

    public void Stop()
    {
        Log.Info("YBT Agent durduruluyor.");
        try
        {
            _cts?.Cancel();
            _pipe?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(6));
            _healthLoop?.Wait(TimeSpan.FromSeconds(6));
            _heartbeatLoop?.Wait(TimeSpan.FromSeconds(10));
            _transferLoop?.Wait(TimeSpan.FromSeconds(10));
            _commandLoop?.Wait(TimeSpan.FromSeconds(10));
            if (!_managerStopped)
            {
                _managerStopped = true;
                if (!_manager.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(10))) Log.Warn("Reader bağlantıları 10 sn içinde kapanmadı.");
            }
        }
        catch (AggregateException ex)
        {
            Log.Warn("Kapanışta bekleyen işler: " + ex.InnerException?.Message);
        }
        finally
        {
            ReleaseInstance();
            Log.Info("YBT Agent durdu.");
        }
    }

    private void ReleaseInstance()
    {
        _instance?.Dispose();
        _instance = null;
    }

    public ValueTask DisposeAsync()
    {
        Stop();
        _cts?.Dispose();
        return ValueTask.CompletedTask;
    }
}
