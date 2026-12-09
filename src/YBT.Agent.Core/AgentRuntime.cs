using System.Text.Json;
using Ybt.Agent.Core.Ipc;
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
}

/// <summary>Aynı bilgisayarda (aynı boru adıyla) ikinci Agent örneği.</summary>
public sealed class AgentAlreadyRunningException(string message) : Exception(message);

/// <summary>
/// Revizyon 62: YBT Agent'ın çalışma zamanı — arka plan işlerinin TEK sahibi. Sorumluluklar (bu revizyon): tek örnek kilidi, veri
/// klasörü, kalıcı kimlik, yapılandırma, yerel SQLite deposu, yerel IPC sunucusu ve merkezi sunucu sağlık denetimi (düzenli + istek
/// üzerine). Geliştirilmeyenler (reader TCP, chip toplama, aktarım, eşleştirme, heartbeat) YOK ve durumda "geliştirilmedi" olarak
/// bildirilir. Client kapansa da, internet kesilse de Agent çalışmayı sürdürür (Client'a bağımlı değildir).
/// </summary>
public sealed class AgentRuntime : IServiceWork, IAsyncDisposable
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

    public AgentRuntime(AgentOptions options)
    {
        _options = options;
        Paths = new AgentPaths(options.Root);
        Log = new AgentLog(Paths.Logs);
        Store = new LocalStore(Paths);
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
        _healthLoop = Task.Run(() => HealthLoopAsync(_cts.Token));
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
                return AgentResponse.Success(BuildStatus());
            }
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
        lock (_gate)
        {
            config = _config.Clone();
            health = _lastHealth;
        }
        var machine = _options.Machine;
        var id = _identity;
        return new AgentStatus
        {
            AgentId = id?.Identity?.AgentId.ToString("D") ?? "",
            IdentityState = id?.State.ToString() ?? "",
            IdentityMessage = id?.Message ?? "",
            WindowsComputerName = machine.ComputerName,
            CentralComputerName = null,
            Addresses = machine.Addresses(),
            ServerUrl = config.ServerUrl,
            AllowDevelopmentHttp = config.AllowDevelopmentHttp,
            LastHealth = health,
            PairingState = "NotPaired",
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
            ReadersImplemented = false,
            TransferImplemented = false,
        };
    }

    public void Stop()
    {
        Log.Info("YBT Agent durduruluyor.");
        try
        {
            _cts?.Cancel();
            _pipe?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(6));
            _healthLoop?.Wait(TimeSpan.FromSeconds(6));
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
