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

    public async Task RefreshAsync()
    {
        if (!await _refreshing.WaitAsync(0).ConfigureAwait(true)) return;
        try
        {
            Service = await Task.Run(() => ServiceControl.Query(ServiceName)).ConfigureAwait(true);
            var (status, error) = await Pipe.StatusAsync().ConfigureAwait(true);
            if (status is not null) Status = status;
            Error = error;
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
