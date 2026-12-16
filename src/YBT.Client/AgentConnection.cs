using Ybt.Agent.Core;
using Ybt.Agent.Core.Ipc;
using Ybt.Agent.Core.Service;

namespace Ybt.Client;

/// <summary>
/// Revizyon 62: Client'ın Agent ile tek bağlantı noktası. Durum yalnızca Agent'tan (IPC) ve Windows Hizmet Denetim Yöneticisi'nden
/// okunur; Client kendisi sunucuya bağlanmaz, dosyaya yazmaz. Agent'a ulaşılamazsa son durum "eski" olarak işaretlenir, uydurulmaz.
/// </summary>
public sealed class AgentConnection(string pipeName, string serviceName)
{
    private readonly SemaphoreSlim _refreshing = new(1, 1);

    public AgentPipeClient Pipe { get; } = new(pipeName);
    public string ServiceName { get; } = serviceName;

    /// <summary>Son başarılı Agent durumu (hiç alınamadıysa null).</summary>
    public AgentStatus? Status { get; private set; }

    /// <summary>Son yenilemede Agent'a ulaşılamadıysa nedeni.</summary>
    public string? Error { get; private set; }

    public DateTime? LastRefreshUtc { get; private set; }

    /// <summary>Windows servis durumu (gerçek).</summary>
    public ServiceStatusInfo Service { get; private set; } = new(ServiceRunState.Unknown, 0, 0, 0, "henüz okunmadı");

    public event Action? Changed;

    /// <summary>Revizyon 105: Windows hizmet sorgusu için üst sınır (SCM yanıtsız kalırsa yenileme durmaz).</summary>
    public TimeSpan ServiceQueryTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Revizyon 105: Agent durum isteği için üst sınır (boru istemcisinin kendi bağlanma + yanıt süresinden biraz uzun).</summary>
    public TimeSpan StatusTimeout { get; init; } = TimeSpan.FromSeconds(25);

    /// <summary>Revizyon 105: tanılama / test için günlük (Client'ta App.Log).</summary>
    public AgentLog? Log { get; init; }

    /// <summary>Test için: hizmet sorgusu ve durum isteği yerine geçen işlevler (null = gerçek).</summary>
    internal Func<ServiceStatusInfo>? QueryOverride { get; init; }
    internal Func<Task<(AgentStatus? Status, string? Error)>>? StatusOverride { get; init; }

    /// <summary>
    /// Revizyon 105 (kök neden: kalite kapısında Client ekranı ~70 sn güncellenmedi, günlükte tek hata yok): yenileme kilidi
    /// yalnızca bitince bırakılıyordu ve hizmet sorgusunun süre sınırı yoktu — bir adım askıda kalırsa sonraki bütün yenilemeler
    /// sessizce atlanıyor, ekran SON durumu (ör. "Merkezi sunucu: BAĞLI") süresiz gösteriyordu. Artık her adım süre sınırlı;
    /// aşılırsa günlüğe yazılır, Agent durumu "alınamadı" sayılır (eski renk / bağlantı gösterilmez) ve kilit HER ZAMAN bırakılır.
    /// </summary>
    public async Task RefreshAsync()
    {
        if (!await _refreshing.WaitAsync(0).ConfigureAwait(true)) return;
        try
        {
            var query = QueryOverride is { } q ? Task.Run(q) : Task.Run(() => ServiceControl.Query(ServiceName));
            try
            {
                Service = await query.WaitAsync(ServiceQueryTimeout).ConfigureAwait(true);
            }
            catch (TimeoutException)
            {
                Service = new ServiceStatusInfo(ServiceRunState.Unknown, 0, 0, 0, "Windows hizmet durumu zamanında okunamadı");
                Log?.Warn($"Windows hizmet durumu ({ServiceName}) {ServiceQueryTimeout.TotalSeconds:0} sn içinde okunamadı — yenileme sürdürülüyor.");
            }
            (AgentStatus? status, string? error) result;
            try
            {
                result = await (StatusOverride?.Invoke() ?? Pipe.StatusAsync()).WaitAsync(StatusTimeout).ConfigureAwait(true);
            }
            catch (TimeoutException)
            {
                result = (null, "YBT Agent durumu zamanında alınamadı — güncel durum bilinmiyor.");
                Log?.Warn($"YBT Agent durum isteği {StatusTimeout.TotalSeconds:0} sn içinde tamamlanmadı (boru {Pipe.PipeName}).");
            }
            if (result.status is not null) Status = result.status;
            Error = result.error;
            LastRefreshUtc = DateTime.UtcNow;
        }
        finally
        {
            _refreshing.Release();
        }
        Changed?.Invoke();
    }

    public Task<AgentResponse> TestServerAsync(string? url, bool allowHttp) =>
        url is null ? Pipe.SendAsync(AgentOps.TestServer) : Pipe.SendAsync(AgentOps.TestServer, new ServerArgs(url, allowHttp));

    public Task<AgentResponse> SetServerAsync(string url, bool allowHttp) => Pipe.SendAsync(AgentOps.SetServer, new ServerArgs(url, allowHttp));

    public Task<AgentResponse> CompleteSetupAsync() => Pipe.SendAsync(AgentOps.CompleteSetup);

    /// <summary>Revizyon 71: atanmış reader'ın saatini eşitler (saha personelinin tek işlemi; güvenlik denetimi Agent'ta). Ölçüm + doğrulama sürebilir.</summary>
    public Task<AgentResponse> SyncReaderAsync(string deviceUid) =>
        new AgentPipeClient(Pipe.PipeName) { ResponseTimeout = TimeSpan.FromSeconds(60) }.SendAsync(AgentOps.SyncReader, new SyncReaderArgs(deviceUid));

    /// <summary>Revizyon 70: tek kullanımlık kodla eşleştirme (kod saklanmaz / günlüğe yazılmaz).</summary>
    public Task<AgentResponse> PairAsync(string code) => Pipe.SendAsync(AgentOps.Pair, new PairArgs(code));

    public async Task<IReadOnlyList<string>?> LogsAsync(int max)
    {
        var r = await Pipe.SendAsync(AgentOps.Logs, new { max }).ConfigureAwait(true);
        return r.Ok ? r.DataAs<List<string>>() : null;
    }
}
