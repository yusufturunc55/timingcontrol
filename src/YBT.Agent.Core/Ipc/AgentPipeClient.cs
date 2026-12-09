using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ybt.Agent.Core.Ipc;

/// <summary>
/// Revizyon 62: Client tarafı IPC. Her istek ayrı bağlantı (kısa ömürlü). Agent çalışmıyorsa hata fırlatmaz; "Agent'a bağlanılamadı"
/// yanıtı döner (Client sahte durum göstermez). Kimlik yalnızca TANIMLAMA düzeyinde verilir (Agent, Client adına işlem yapamaz).
/// </summary>
public sealed class AgentPipeClient(string pipeName = AgentOps.DefaultPipeName)
{
    public string PipeName { get; } = pipeName;

    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(2);

    public TimeSpan ResponseTimeout { get; init; } = TimeSpan.FromSeconds(20);

    public async Task<AgentResponse> SendAsync(string op, object? args = null, CancellationToken ct = default)
    {
        var request = new AgentRequest(op, args is null ? null : JsonSerializer.SerializeToNode(args, IpcJson.Options) as JsonObject);
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(ConnectTimeout, ct).ConfigureAwait(false);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ResponseTimeout);
            await PipeLines.WriteLineAsync(pipe, JsonSerializer.Serialize(request, IpcJson.Options), timeout.Token).ConfigureAwait(false);
            string? line = await PipeLines.ReadLineAsync(pipe, timeout.Token).ConfigureAwait(false);
            if (line is null) return AgentResponse.Fail("Agent yanıt vermedi.");
            return JsonSerializer.Deserialize<AgentResponse>(line, IpcJson.Options) ?? AgentResponse.Fail("Agent yanıtı okunamadı.");
        }
        catch (TimeoutException)
        {
            return AgentResponse.Fail(NotRunning);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return AgentResponse.Fail("Agent zamanında yanıt vermedi.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return AgentResponse.Fail(NotRunning + " (" + ex.Message + ")");
        }
    }

    public const string NotRunning = "YBT Agent servisine bağlanılamadı (servis çalışmıyor olabilir).";

    public async Task<(AgentStatus? Status, string? Error)> StatusAsync(CancellationToken ct = default)
    {
        var r = await SendAsync(AgentOps.Status, null, ct).ConfigureAwait(false);
        return r.Ok ? (r.DataAs<AgentStatus>(), null) : (null, r.Error);
    }
}
