using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ybt.Agent.Core.Ipc;
using Ybt.Agent.Core.Pairing;
using Ybt.Agent.Core.Readers;
using Ybt.Agent.Core.Service;

namespace Ybt.Agent.Core;

/// <summary>
/// Revizyon 96 (2. aşama): Web Admin "Uzaktan Yönetim" komutlarının Agent tarafı.
/// <list type="bullet">
/// <item>Komutlar mevcut güvenli heartbeat bağlantısıyla gelir (Agent sunucuya bağlanır; yeni port AÇILMAZ).</item>
/// <item>YALNIZCA <see cref="AllowedCommands"/> listesi; serbest komut / betik / PowerShell / CMD çalıştırılmaz.</item>
/// <item>Sıra: sunucuya "alındı" → sunucu <c>execute: true</c> derse (süresi dolmamış, iptal edilmemiş) "uygulanıyor" → uygula → sonuç.
/// Süresi dolan / iptal edilen eski komut sonradan UYGULANMAZ.</item>
/// <item>Mükerrer yok: uygulanmaya başlanan komut kimliği diske yazılır (Agent yeniden başlasa da ikinci kez uygulanmaz).</item>
/// <item>Sonuç bildirilemezse kalıcı kutuda bekler ve bağlantı gelince gönderilir; "başarılı" yalnızca işlem gerçekten tamamlanınca bildirilir.</item>
/// </list>
/// </summary>
public sealed partial class AgentRuntime
{
    /// <summary>Uzaktan "Agent'ı yeniden başlat" ile servisin düzgün kapanış kodu (Windows hata eylemi servisi yeniden başlatır).</summary>
    public const int ExitRemoteRestart = 7;

    public static readonly IReadOnlySet<string> AllowedCommands = new HashSet<string>(StringComparer.Ordinal)
    {
        "reader.status", "reader.connect", "reader.disconnect", "reader.reconnect", "reader.test-data", "reader.test-control", "reader.read-clock",
        "reader.sync-clock", "reader.last-reads", "ntp.check", "agent.status", "agent.restart", "agent.tasks", "agent.resend", "agent.server-test",
        "agent.network-test", "agent.logs", "agent.versions", "client.status", "client.open", "client.restart",
    };

    /// <summary>Riskli komutlar: Web Admin'de açık onay alınmadan (Confirmed) UYGULANMAZ.</summary>
    public static readonly IReadOnlySet<string> RiskyCommands = new HashSet<string>(StringComparer.Ordinal)
    {
        "reader.disconnect", "reader.reconnect", "reader.sync-clock", "agent.restart", "client.restart",
    };

    /// <summary>Client "çalışıyor" sayılması için son bildiriminin en eski olabileceği süre.</summary>
    public static readonly TimeSpan ClientAliveWindow = TimeSpan.FromSeconds(10);

    private readonly ConcurrentQueue<RemoteCommandInfo> _commandQueue = new();
    private readonly HashSet<string> _commandQueued = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _commandSignal = new(0);
    private readonly Lock _ledgerGate = new();
    private CommandLedger _ledger = new([], []);
    private Task? _commandLoop;
    private MachineHealth? _machineHealth;

    private sealed record LedgerResult(string Uid, string State, string Message, string? Result);

    private sealed record CommandLedger(List<string> Done, List<LedgerResult> Outbox);

    private sealed record RestartMarker(string Uid, DateTime RequestedUtc, string RequestedBy);

    private string LedgerFile => Path.Combine(Paths.Config, "uzaktan-komutlar.json");
    private string PausedFile => Path.Combine(Paths.Config, "uzaktan-kesilen-readerlar.json");
    private string RestartMarkerFile => Path.Combine(Paths.Config, "uzaktan-yeniden-baslatma.json");

    // ===================================================================== açılış

    /// <summary>StartCore'dan (reader'lar uygulanmadan ÖNCE) çağrılır.</summary>
    private void InitRemote()
    {
        _machineHealth = new MachineHealth(Paths.Root);
        _ = _machineHealth.Sample(); // işlemci ölçümünün ilk noktası
        try
        {
            if (File.Exists(LedgerFile) && JsonSerializer.Deserialize<CommandLedger>(File.ReadAllText(LedgerFile)) is { } l)
                _ledger = new([.. l.Done ?? []], [.. l.Outbox ?? []]);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Bozuk kayıt: komut geçmişi bilinmiyor. Eski komutları yeniden uygulamamak için sunucunun "execute" kararına güvenilir (yalnızca
            // süresi dolmamış, cihaza ulaşmamış komut uygulanır); dosya değiştirilmeden yenisi yazılır.
            Log.Warn("Uzaktan komut kaydı okunamadı: " + ex.Message);
        }
        try
        {
            if (File.Exists(PausedFile) && JsonSerializer.Deserialize<List<string>>(File.ReadAllText(PausedFile)) is { Count: > 0 } paused)
            {
                _manager.LoadPaused(paused);
                Log.Info($"Web Admin'den kesilmiş {paused.Count} reader bağlantısı kapalı tutuluyor.");
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warn("Kesilen reader listesi okunamadı (bütün reader'lara bağlanılacak): " + ex.Message);
        }
        _manager.PausedChanged += SavePaused;
        try
        {
            if (File.Exists(RestartMarkerFile))
            {
                var marker = JsonSerializer.Deserialize<RestartMarker>(File.ReadAllText(RestartMarkerFile));
                File.Delete(RestartMarkerFile);
                if (marker is not null)
                {
                    AddResult(marker.Uid, "succeeded", $"Agent servisi yeniden başladı (istek {marker.RequestedUtc:HH:mm:ss} UTC, yeni başlangıç {StartedUtc:HH:mm:ss} UTC).",
                        new { requestedUtc = marker.RequestedUtc, startedUtc = StartedUtc, version = AgentVersion.Text });
                    Log.Info($"UZAKTAN İŞLEM: Agent yeniden başlatma tamamlandı ({marker.RequestedBy}).");
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warn("Yeniden başlatma işareti okunamadı: " + ex.Message);
        }
    }

    private void SavePaused(IReadOnlyList<string> paused)
    {
        try
        {
            AtomicFile.WriteJson(PausedFile, paused);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Kesilen reader listesi kaydedilemedi (Agent yeniden başlarsa reader'a yeniden bağlanabilir)", ex);
        }
    }

    private void SaveLedger()
    {
        // _ledgerGate içinde çağrılır.
        if (_ledger.Done.Count > 500) _ledger.Done.RemoveRange(0, _ledger.Done.Count - 500);
        try
        {
            AtomicFile.WriteJson(LedgerFile, _ledger);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Uzaktan komut kaydı yazılamadı", ex);
        }
    }

    private bool IsDone(string uid)
    {
        lock (_ledgerGate) return _ledger.Done.Contains(uid);
    }

    private void MarkDone(string uid)
    {
        lock (_ledgerGate)
        {
            if (!_ledger.Done.Contains(uid)) _ledger.Done.Add(uid);
            SaveLedger();
        }
    }

    private void AddResult(string uid, string state, string message, object? result)
    {
        string? json = result is null ? null : JsonSerializer.Serialize(result, IpcJson.Options);
        if (json is { Length: > 48 * 1024 }) json = JsonSerializer.Serialize(new { kesildi = true, uzunluk = json.Length });
        lock (_ledgerGate)
        {
            if (!_ledger.Done.Contains(uid)) _ledger.Done.Add(uid);
            _ledger.Outbox.RemoveAll(o => o.Uid == uid);
            _ledger.Outbox.Add(new LedgerResult(uid, state, message.Length > 900 ? message[..900] + "…" : message, json));
            SaveLedger();
        }
        _commandSignal.Release();
    }

    // ===================================================================== heartbeat

    private HealthReport CurrentHealth()
    {
        var s = _machineHealth?.Sample();
        DateTime? seen;
        string? clientVersion, clientUser;
        lock (_gate)
        {
            seen = _clientSeenUtc;
            clientVersion = _clientVersion;
            clientUser = _clientUser;
        }
        clientVersion ??= InstalledClientVersion();
        return new HealthReport(RuntimeInformation.OSDescription, AgentVersion.Text, AgentVersion.Revision(typeof(AgentRuntime).Assembly), clientVersion,
            seen is { } t && DateTime.UtcNow - t <= ClientAliveWindow, seen, clientUser, _options.ConsoleMode, _options.ServiceName, s?.CpuPercent,
            s?.MemoryTotalMb, s?.MemoryUsedMb, s?.DiskTotalMb, s?.DiskFreeMb, s?.DiskDrive, StartedUtc, Math.Round(_options.Machine.Uptime.TotalSeconds),
            _manager.PausedReaders);
    }

    /// <summary>Heartbeat yanıtındaki komutları kuyruğa alır (önceden uygulanan / kuyrukta olan atlanır).</summary>
    private void TakeCommands(IReadOnlyList<RemoteCommandInfo>? commands)
    {
        foreach (var c in commands ?? [])
        {
            if (string.IsNullOrWhiteSpace(c.Uid) || IsDone(c.Uid)) continue;
            lock (_commandQueued)
            {
                if (!_commandQueued.Add(c.Uid)) continue;
            }
            _commandQueue.Enqueue(c);
        }
        _commandSignal.Release();
    }

    // ===================================================================== işleyici

    private async Task CommandLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await FlushResultsAsync(ct).ConfigureAwait(false);
                while (_commandQueue.TryDequeue(out var cmd))
                {
                    try
                    {
                        await ProcessCommandAsync(cmd, ct).ConfigureAwait(false);
                    }
                    finally
                    {
                        lock (_commandQueued) _commandQueued.Remove(cmd.Uid);
                    }
                    await FlushResultsAsync(ct).ConfigureAwait(false);
                }
                await _commandSignal.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Düzgün kapanış; bildirilemeyen sonuçlar diskte bekler.
        }
        catch (Exception ex)
        {
            // Komut işleyicisi durursa veri toplama sürer (reader ve aktarım döngüleri ayrı); yalnızca uzaktan komut alınmaz.
            Log.Error("Uzaktan komut işleyicisi beklenmedik hatayla durdu (chip okuma ve aktarım sürüyor)", ex);
        }
    }

    private (AgentConfig Config, string? Key, bool Paired) Credentials()
    {
        lock (_gate)
        {
            var config = _config.Clone();
            return (config, _deviceKey, PairingStateOf(config) == PairingStateKind.Paired && _deviceKey is not null);
        }
    }

    private async Task FlushResultsAsync(CancellationToken ct)
    {
        List<LedgerResult> pending;
        lock (_ledgerGate) pending = [.. _ledger.Outbox];
        if (pending.Count == 0) return;
        var (config, key, paired) = Credentials();
        if (!paired) return;
        foreach (var o in pending)
        {
            JsonNode? result = null;
            try
            {
                result = o.Result is null ? null : JsonNode.Parse(o.Result);
            }
            catch (JsonException)
            {
                // Bozuk sonuç gönderilmez; durum ve ileti yeterli.
            }
            var r = await CentralDeviceClient.ReportCommandAsync(config.ServerUrl, config.AllowDevelopmentHttp, key!, o.Uid, o.State, o.Message, result,
                _options.CentralTimeout, _options.CentralHandler, ct).ConfigureAwait(false);
            if (r.State is CentralCallState.Unreachable) return; // bağlantı yok: sonra yeniden denenir
            lock (_ledgerGate)
            {
                // Sunucu kabul etti ya da kesin reddetti (komut yok / zaten bitmiş): kutudan çıkar.
                _ledger.Outbox.RemoveAll(x => x.Uid == o.Uid);
                SaveLedger();
            }
            if (r.State != CentralCallState.Ok) Log.Warn($"Uzaktan komut sonucu sunucuca kabul edilmedi ({o.Uid[..Math.Min(8, o.Uid.Length)]}): {r.Message}");
        }
    }

    private async Task<CentralCall<CommandReportReply>> ReportAsync(string uid, string state, string message, CancellationToken ct)
    {
        var (config, key, _) = Credentials();
        return await CentralDeviceClient.ReportCommandAsync(config.ServerUrl, config.AllowDevelopmentHttp, key ?? "", uid, state, message, null,
            _options.CentralTimeout, _options.CentralHandler, ct).ConfigureAwait(false);
    }

    private async Task ProcessCommandAsync(RemoteCommandInfo cmd, CancellationToken ct)
    {
        if (IsDone(cmd.Uid)) return;
        if (!Credentials().Paired) return;
        // 1) Alındı: sunucu yeniden denetler (süre / iptal / durum). execute=false ise UYGULANMAZ.
        var received = await ReportAsync(cmd.Uid, "received", "", ct).ConfigureAwait(false);
        if (received.State == CentralCallState.Unreachable) return; // kuyruktan düşer; sonraki heartbeat yeniden verir (süresi içinde)
        if (received.State != CentralCallState.Ok || received.Value?.Execute != true)
        {
            MarkDone(cmd.Uid);
            Log.Info($"Uzaktan komut UYGULANMADI ({cmd.Command}): sunucu izin vermedi ({received.Value?.State ?? received.Message}).");
            return;
        }
        string by = string.IsNullOrWhiteSpace(cmd.RequestedBy) ? "Web Admin" : "Web Admin: " + cmd.RequestedBy;
        // 2) Agent'ın kendi denetimi (sunucuya güvenmeden).
        string? refuse = !AllowedCommands.Contains(cmd.Command) ? $"Agent bu komutu tanımıyor ({cmd.Command}); yalnızca önceden tanımlı YBT komutları uygulanır."
            : RiskyCommands.Contains(cmd.Command) && !cmd.Confirmed ? "Riskli işlem Web Admin'de onaylanmadan gönderilmiş; uygulanmadı."
            : cmd.Command.StartsWith("reader.", StringComparison.Ordinal) && string.IsNullOrWhiteSpace(cmd.ReaderUid) ? "Reader belirtilmedi."
            : null;
        if (refuse is not null)
        {
            Log.Warn($"Uzaktan komut REDDEDİLDİ ({cmd.Command}, {by}): {refuse}");
            AddResult(cmd.Uid, "failed", refuse, null);
            return;
        }
        // 3) Uygulanıyor. Kimlik ÖNCE diske yazılır: uygulama sırasında Agent kapanırsa komut ikinci kez uygulanmaz.
        MarkDone(cmd.Uid);
        await ReportAsync(cmd.Uid, "running", "", ct).ConfigureAwait(false);
        Log.Info($"UZAKTAN İŞLEM başladı: {cmd.Command}{(cmd.ReaderUid is { Length: > 0 } r ? " (reader " + ReaderName(r) + ")" : "")} — {by}.");
        RemoteResult result;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(90));
            result = await ExecuteAsync(cmd, by, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            result = new RemoteResult(false, "İşlem 90 sn içinde tamamlanmadı.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error($"Uzaktan komut uygulanırken hata: {cmd.Command}", ex);
            result = new RemoteResult(false, "İşlem hatayla sonlandı: " + ex.Message);
        }
        if (result.Message == RestartPending) return; // sonuç yeniden başladıktan sonra bildirilir
        Log.Info($"UZAKTAN İŞLEM {(result.Ok ? "tamamlandı" : "BAŞARISIZ")}: {cmd.Command} — {result.Message}");
        AddResult(cmd.Uid, result.Ok ? "succeeded" : "failed", result.Message, result.Data);
    }

    private const string RestartPending = "\u0000restart";

    private string ReaderName(string uid)
    {
        lock (_gate) return _readers?.FirstOrDefault(r => string.Equals(r.DeviceUid, uid, StringComparison.OrdinalIgnoreCase))?.Name ?? uid;
    }

    private async Task<RemoteResult> ExecuteAsync(RemoteCommandInfo cmd, string by, CancellationToken ct)
    {
        string uid = cmd.ReaderUid?.Trim() ?? "";
        switch (cmd.Command)
        {
            case "reader.status":
                return _manager.Status(uid);
            case "reader.connect":
                return await _manager.ResumeAsync(uid, by, TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
            case "reader.disconnect":
                return await _manager.PauseAsync(uid, by).ConfigureAwait(false);
            case "reader.reconnect":
                return await _manager.ReconnectAsync(uid, by, TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
            case "reader.test-data":
                return await _manager.TestDataAsync(uid, ct).ConfigureAwait(false);
            case "reader.test-control":
                return await _manager.ReadClockAsync(uid, controlTestOnly: true, ct).ConfigureAwait(false);
            case "reader.read-clock":
                return await _manager.ReadClockAsync(uid, controlTestOnly: false, ct).ConfigureAwait(false);
            case "reader.sync-clock":
            {
                // Mevcut güvenli yol: yarış sürüyorsa / durum doğrulanamıyorsa / NTP yoksa reddedilir.
                var (ok, message) = await _manager.SyncAsync(uid, by, ct).ConfigureAwait(false);
                return new RemoteResult(ok, message);
            }
            case "reader.last-reads":
            {
                if (!_manager.Status(uid).Ok) return _manager.Status(uid);
                var reads = Store.LastReadsOf(uid, 30);
                return new RemoteResult(true, reads.Count == 0 ? "Bu reader'dan yerel depoda chip okuması yok." : $"Son {reads.Count} chip okuması (en yeni önce).",
                    new { reads });
            }
            case "ntp.check":
                return await _manager.CheckNtpAsync(ct).ConfigureAwait(false);
            case "agent.status":
                return AgentStatusResult();
            case "agent.restart":
                return RequestRestart(cmd, by);
            case "agent.tasks":
                return await RefreshTasksAsync(ct).ConfigureAwait(false);
            case "agent.resend":
                return await ResendAsync(ct).ConfigureAwait(false);
            case "agent.server-test":
            {
                var (config, _, _) = Credentials();
                var h = await CheckConfiguredAsync(config, ct).ConfigureAwait(false);
                return new RemoteResult(h.Ready, h.Message, new { url = h.Url, state = h.State.ToString(), httpStatus = h.HttpStatus, serverVersion = h.ServerVersion, elapsedMs = h.ElapsedMs });
            }
            case "agent.network-test":
                return await NetworkTestAsync(ct).ConfigureAwait(false);
            case "agent.logs":
            {
                var lines = Log.Tail(200).ToList();
                while (lines.Count > 1 && lines.Sum(l => l.Length + 1) > 40 * 1024) lines.RemoveAt(0);
                return new RemoteResult(true, $"Agent günlüğünün son {lines.Count} satırı.", new { file = Path.GetFileName(Log.CurrentFile), lines });
            }
            case "agent.versions":
            {
                string? client;
                lock (_gate) client = _clientVersion;
                string? cv = client ?? InstalledClientVersion();
                return new RemoteResult(true, $"Agent {AgentVersion.Text}" + (cv is not null ? $", Client {cv}" : ", Client sürümü bilinmiyor") + ".", new
                {
                    agentVersion = AgentVersion.Text,
                    agentRevision = AgentVersion.Revision(typeof(AgentRuntime).Assembly),
                    clientReported = client,
                    clientInstalled = InstalledClientVersion(),
                    os = RuntimeInformation.OSDescription,
                    dotnet = RuntimeInformation.FrameworkDescription,
                    note = "Yazılım güncellemesi bu aşamada yoktur (onay bekliyor).",
                });
            }
            case "client.status":
                return ClientStatusResult();
            case "client.open":
                return await ClientRequestAsync(cmd.Uid, "open", ct).ConfigureAwait(false);
            case "client.restart":
                return await ClientRequestAsync(cmd.Uid, "restart", ct).ConfigureAwait(false);
            default:
                return new RemoteResult(false, "Agent bu komutu tanımıyor.");
        }
    }

    private RemoteResult AgentStatusResult()
    {
        var st = BuildStatus();
        var svc = _options.ConsoleMode ? null : ServiceControl.Query(_options.ServiceName);
        return new RemoteResult(true, _options.ConsoleMode ? "Agent konsol kipinde çalışıyor (Windows servisi değil)." : $"Agent servisi: {svc!.Text}.", new
        {
            st.AgentVersion, st.AgentRevision, st.ConsoleMode, st.ServiceName, serviceState = svc?.Text, st.AgentStartedUtc, st.MachineUptimeSeconds,
            st.WindowsComputerName, st.PairingState, heartbeat = st.Heartbeat, raceState = st.RaceState, task = st.Task?.RaceName, st.ChipCount, st.SentCount,
            st.PendingCount, st.RejectedCount, st.LastTransferUtc, st.TransferMessage, store = st.Store, st.TimeServiceState,
            readers = st.Readers.Select(r => new { r.Name, r.Color, r.StatusText }),
        });
    }

    /// <summary>
    /// Güvenli yeniden başlatma: konsol kipinde yapılmaz. Servis kipinde işaret dosyası yazılır, Agent düzgün kapanır (reader bağlantıları kapatılır, yerel
    /// kayıtlar diskte kalır) ve kapanış koduyla Windows servis hata eylemi servisi yeniden başlatır. Sonuç yeni süreçten bildirilir.
    /// </summary>
    private RemoteResult RequestRestart(RemoteCommandInfo cmd, string by)
    {
        if (_options.ConsoleMode)
            return new RemoteResult(false, "Agent konsol kipinde çalışıyor (geliştirme / test); Windows servisi olmadığı için uzaktan yeniden başlatılamaz.");
        var actions = ServiceControl.QueryFailureActions(_options.ServiceName);
        if (actions is not { RestartDelaysMs.Count: > 0 })
            return new RemoteResult(false, "Servisin Windows hata eylemi (otomatik yeniden başlatma) okunamadı ya da tanımlı değil; Agent durdurulursa kendiliğinden başlamayabilir. İşlem yapılmadı.");
        try
        {
            AtomicFile.WriteJson(RestartMarkerFile, new RestartMarker(cmd.Uid, DateTime.UtcNow, by));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new RemoteResult(false, "Yeniden başlatma işareti yazılamadı; işlem yapılmadı: " + ex.Message);
        }
        Log.Warn($"UZAKTAN İŞLEM: Agent servisi yeniden başlatılıyor ({by}). Yerel kayıtlar ve bekleyen veriler diskte korunur.");
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(1.5)).ConfigureAwait(false);
            FatalExitCode = ExitRemoteRestart;
            Faulted?.Invoke();
        });
        return new RemoteResult(true, RestartPending);
    }

    private async Task<RemoteResult> RefreshTasksAsync(CancellationToken ct)
    {
        var start = DateTime.UtcNow;
        lock (_gate) _readersRevision = -1; // reader listesi de yeniden alınsın
        WakeHeartbeat();
        var until = start + TimeSpan.FromSeconds(20);
        while (DateTime.UtcNow < until)
        {
            await Task.Delay(300, ct).ConfigureAwait(false);
            lock (_gate)
            {
                if (_heartbeat?.LastOkUtc is { } ok && ok >= start && _readersRevision >= 0) break;
            }
        }
        RaceTask? task;
        int readers;
        bool fresh;
        lock (_gate)
        {
            task = _task;
            readers = _readers?.Count ?? 0;
            fresh = _heartbeat?.LastOkUtc is { } ok && ok >= start;
        }
        if (!fresh) return new RemoteResult(false, "Görev yenilenemedi: merkezi sunucudan 20 sn içinde yanıt alınamadı.");
        return new RemoteResult(true, task is null ? $"Görev yenilendi: bu bilgisayara etkin yarış görevi yok; {readers} atanmış reader."
            : $"Görev yenilendi: {task.RaceName} (revizyon {task.Revision}); {task.Points.Count} nokta, {readers} atanmış reader.",
            new { race = task?.RaceName, revision = task?.Revision, points = task?.Points, readers });
    }

    private async Task<RemoteResult> ResendAsync(CancellationToken ct)
    {
        var before = Store.PendingTransfer(1).Count;
        DateTime start = DateTime.UtcNow;
        WakeTransfer();
        var until = start + TimeSpan.FromSeconds(25);
        while (DateTime.UtcNow < until)
        {
            await Task.Delay(300, ct).ConfigureAwait(false);
            DateTime? ok;
            lock (_gate) ok = _lastTransferOkUtc;
            if (Store.PendingTransfer(1).Count == 0 || ok >= start) break;
        }
        RaceTask? task;
        lock (_gate) task = _task;
        string attempt = AttemptOf(task);
        var t = TransferSummary(task?.RaceUid ?? "", attempt);
        bool empty = Store.PendingTransfer(1).Count == 0;
        string msg = before == 0 ? "Gönderilmeyi bekleyen okuma yoktu."
            : empty ? "Bekleyen okumalar merkeze aktarıldı."
            : "Bekleyen okumalar henüz aktarılamadı: " + (t.Message ?? "nedeni bilinmiyor") + " Agent denemeyi sürdürüyor.";
        // Reddedilen okumalar yeniden GÖNDERİLMEZ (sunucu kalıcı olarak reddetti; nedeni günlükte).
        return new RemoteResult(empty, msg + (t.Counts.Rejected > 0 ? $" ({t.Counts.Rejected} okuma sunucuca reddedilmişti; yeniden gönderilmez, neden Agent günlüğünde.)" : ""),
            new { sent = t.Counts.Sent, pending = t.Counts.Pending, rejected = t.Counts.Rejected, lastTransferUtc = t.LastOkUtc, message = t.Message });
    }

    private async Task<RemoteResult> NetworkTestAsync(CancellationToken ct)
    {
        IReadOnlyList<AssignedReader> readers;
        lock (_gate) readers = _readers ?? [];
        var cards = _manager.Cards();
        var rows = new List<object>();
        int bad = 0;
        foreach (var r in readers.Take(20))
        {
            string ip = r.Ip.Trim();
            long? pingMs = null;
            string ping = "IP tanımlı değil";
            if (System.Net.IPAddress.TryParse(ip, out var addr) && !addr.Equals(System.Net.IPAddress.Any))
            {
                try
                {
                    using var p = new Ping();
                    var reply = await p.SendPingAsync(addr, TimeSpan.FromSeconds(1), cancellationToken: ct).ConfigureAwait(false);
                    ping = reply.Status == IPStatus.Success ? "yanıt verdi" : reply.Status.ToString();
                    if (reply.Status == IPStatus.Success) pingMs = reply.RoundtripTime;
                }
                catch (PingException ex)
                {
                    ping = "ping yapılamadı: " + ex.Message;
                }
            }
            var card = cards.FirstOrDefault(c => string.Equals(c.DeviceUid, r.DeviceUid, StringComparison.OrdinalIgnoreCase));
            if (pingMs is null || card?.Connected != true) bad++;
            rows.Add(new { reader = r.Name, ip, ping, pingMs, dataLink = card?.ConnectionText ?? "bilinmiyor", connected = card?.Connected ?? false });
        }
        var (config, _, _) = Credentials();
        var server = await CheckConfiguredAsync(config, ct).ConfigureAwait(false);
        var addresses = _options.Machine.Addresses().Select(a => new { a.Adapter, a.Address }).ToList();
        string msg = $"Sunucu: {server.Message}. Reader: {readers.Count - bad}/{readers.Count} yanıt veriyor ve bağlı."
            + " (Ping yanıtı chip verisinin geldiğini kanıtlamaz; veri bağlantısı sütununa bakın.)";
        return new RemoteResult(server.Ready && bad == 0, msg, new { server = new { server.Url, ready = server.Ready, server.Message, server.ElapsedMs }, readers = rows, addresses });
    }

    private static string? InstalledClientVersion()
    {
        try
        {
            string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "YBT.Client.exe"));
            if (!File.Exists(path)) return null;
            var v = FileVersionInfo.GetVersionInfo(path);
            string? text = v.ProductVersion ?? v.FileVersion;
            return text is null ? null : text.Split('+')[0];
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            // Dosya okunamadı: sürüm bilinmiyor.
            return null;
        }
    }

    // ===================================================================== Client köprüsü

    private sealed record ClientRequest(string Uid, string Action, DateTime CreatedUtc);

    private DateTime? _clientSeenUtc;
    private string? _clientVersion;
    private string? _clientUser;
    private bool? _clientVisible;
    private ClientRequest? _clientRequest;
    private TaskCompletionSource<(bool Ok, string Message)>? _clientAck;
    private TaskCompletionSource<bool>? _clientRestarted;

    private bool ClientAlive()
    {
        lock (_gate) return _clientSeenUtc is { } t && DateTime.UtcNow - t <= ClientAliveWindow;
    }

    private RemoteResult ClientStatusResult()
    {
        DateTime? seen;
        string? version, user;
        bool? visible;
        lock (_gate)
        {
            seen = _clientSeenUtc;
            version = _clientVersion;
            user = _clientUser;
            visible = _clientVisible;
        }
        bool alive = ClientAlive();
        return new RemoteResult(true, alive
                ? $"Client çalışıyor ({(visible == true ? "pencere açık" : "sistem tepsisinde")}; v{version})."
                : seen is null ? "Client bu Agent başladığından beri bağlanmadı (çalışmıyor ya da eski sürüm)." : $"Client {(DateTime.UtcNow - seen.Value).TotalSeconds:0} sn'dir bildirimde bulunmuyor (kapalı).",
            new { running = alive, seenUtc = seen, version, user, visible, installed = InstalledClientVersion() });
    }

    /// <summary>
    /// "Client aç / yeniden başlat": yalnızca kullanıcı oturumunda çalışan Client'a iletilir. Agent bir Windows servisidir ve güvenlik gereği kullanıcı
    /// oturumunda program BAŞLATMAZ; Client çalışmıyorsa işlem başarısız bildirilir (Client oturum açılışında Başlangıç kısayoluyla kendiliğinden açılır).
    /// </summary>
    private async Task<RemoteResult> ClientRequestAsync(string uid, string action, CancellationToken ct)
    {
        if (!ClientAlive())
            return new RemoteResult(false, "Client şu an çalışmıyor. Agent bir Windows servisidir ve güvenlik gereği kullanıcı oturumunda program başlatmaz; "
                + "Client, saha bilgisayarında Windows oturumu açılınca kendiliğinden başlar (Başlangıç kısayolu). Chip okuma ve aktarım Agent'ta sürüyor.");
        var ack = new TaskCompletionSource<(bool, string)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var restarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _clientRequest = new ClientRequest(uid, action, DateTime.UtcNow);
            _clientAck = ack;
            _clientRestarted = action == "restart" ? restarted : null;
        }
        try
        {
            var first = await Task.WhenAny(ack.Task, Task.Delay(TimeSpan.FromSeconds(15), ct)).ConfigureAwait(false);
            if (first != ack.Task) return new RemoteResult(false, "Client isteği 15 sn içinde almadı.");
            var (ok, message) = ack.Task.Result;
            if (!ok || action != "restart") return new RemoteResult(ok, message);
            // Yeniden başlatma: yeni Client örneğinin bu kimlikle bildirimde bulunması beklenir.
            var second = await Task.WhenAny(restarted.Task, Task.Delay(TimeSpan.FromSeconds(45), ct)).ConfigureAwait(false);
            return second == restarted.Task
                ? new RemoteResult(true, "Client kapanıp yeniden açıldı ve Agent'a bağlandı.")
                : new RemoteResult(false, "Client kapandı ama 45 sn içinde yeniden bağlanmadı. Saha bilgisayarını kontrol edin (chip okuma Agent'ta sürüyor).");
        }
        finally
        {
            lock (_gate)
            {
                if (_clientRequest?.Uid == uid) _clientRequest = null;
                _clientAck = null;
                _clientRestarted = null;
            }
        }
    }

    private sealed record ClientPollArgs(string? Version, string? User, bool? Visible, string? RestartedFrom);

    private sealed record ClientAckArgs(string? Uid, bool Ok, string? Message);

    private AgentResponse ClientPoll(JsonObject? args)
    {
        var a = args?.Deserialize<ClientPollArgs>(IpcJson.Options);
        ClientRequest? request;
        lock (_gate)
        {
            _clientSeenUtc = DateTime.UtcNow;
            _clientVersion = Clip(a?.Version, 40);
            _clientUser = Clip(a?.User, 100);
            _clientVisible = a?.Visible;
            if (a?.RestartedFrom is { Length: > 0 } from && _clientRequest is { Action: "restart" } pending && pending.Uid == from) _clientRestarted?.TrySetResult(true);
            request = _clientRequest is { } r && (r.Action != "restart" || _clientAck is { Task.IsCompleted: false }) ? r : null;
        }
        return AgentResponse.Success(new { request = request is null ? null : new { uid = request.Uid, action = request.Action } });
    }

    private AgentResponse ClientAck(JsonObject? args)
    {
        var a = args?.Deserialize<ClientAckArgs>(IpcJson.Options);
        if (a?.Uid is not { Length: > 0 } uid) return AgentResponse.Fail("İstek kimliği yok.");
        lock (_gate)
        {
            if (_clientRequest?.Uid != uid) return AgentResponse.Fail("Bu istek artık beklenmiyor.");
            _clientAck?.TrySetResult((a.Ok, Clip(a.Message, 300) ?? (a.Ok ? "Tamam." : "Client işlemi yapamadı.")));
        }
        return AgentResponse.Success(new { ok = true });
    }

    private static string? Clip(string? v, int max) => v is null ? null : v.Trim() is var t && t.Length > max ? t[..max] : v.Trim();
}
