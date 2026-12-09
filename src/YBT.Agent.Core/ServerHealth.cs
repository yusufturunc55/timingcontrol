using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;

namespace Ybt.Agent.Core;

public enum ServerHealthState
{
    /// <summary>Sunucu adresi girilmedi.</summary>
    NotConfigured,

    /// <summary>Adres kurala uymuyor (<see cref="ServerAddressPolicy"/>).</summary>
    InvalidAddress,

    /// <summary>YBT.Server /health/ready 200 + "ready" yanıtı verdi (sunucu ve veritabanı hazır).</summary>
    Ready,

    /// <summary>YBT.Server yanıt verdi ama hazır değil (ör. veritabanı yok, 503).</summary>
    NotReady,

    /// <summary>Bağlantı kurulamadı / zaman aşımı / TLS hatası.</summary>
    Unreachable,

    /// <summary>Yanıt geldi ama YBT.Server sağlık yanıtı değil (başka bir web sunucusu, yönlendirme vb.).</summary>
    NotYbtServer,
}

/// <summary>Gerçek sağlık denetiminin sonucu. Denenmemiş durum uydurulmaz.</summary>
public sealed record ServerHealthResult(ServerHealthState State, string Url, int? HttpStatus, string? ServerVersion, DateTime CheckedUtc, long ElapsedMs, string Message)
{
    public bool Ready => State == ServerHealthState.Ready;
}

/// <summary>
/// Revizyon 62: merkezi sunucu sağlık denetimi (yalnızca okur): <c>GET /health/ready</c> (sunucu + veritabanı) ve sürüm için
/// <c>GET /health/live</c>. Yönlendirme izlenmez (başka adrese gidilmez). Kimlik bilgisi GÖNDERİLMEZ. Hata fırlatmaz; nedeni metinle döner.
/// </summary>
public static class ServerHealth
{
    public static async Task<ServerHealthResult> CheckAsync(string? url, bool allowDevelopmentHttp, TimeSpan timeout,
        HttpMessageHandler? handler = null, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        if (string.IsNullOrWhiteSpace(url)) return new(ServerHealthState.NotConfigured, "", null, null, now, 0, "Merkezi sunucu adresi girilmedi.");
        var check = ServerAddressPolicy.Check(url, allowDevelopmentHttp);
        if (!check.Valid) return new(ServerHealthState.InvalidAddress, url.Trim(), null, null, now, 0, check.Problem!);

        var sw = Stopwatch.StartNew();
        using var client = handler is null
            ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = timeout })
            : new HttpClient(handler, disposeHandler: false);
        client.Timeout = timeout;
        client.DefaultRequestHeaders.UserAgent.ParseAdd("YBT-Agent/" + AgentVersion.Text);
        try
        {
            using var response = await client.GetAsync(new Uri(check.Address!, "health/ready"), ct).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            int code = (int)response.StatusCode;
            string? status = StatusOf(body);
            if (status is null)
            {
                return new(ServerHealthState.NotYbtServer, check.Normalized, code, null, now, sw.ElapsedMilliseconds,
                    $"Adres yanıt verdi (HTTP {code}) ama YBT.Server sağlık yanıtı değil. Adresi denetleyin.");
            }
            string? version = await VersionAsync(client, check.Address!, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode && status == "ready")
            {
                return new(ServerHealthState.Ready, check.Normalized, code, version, now, sw.ElapsedMilliseconds,
                    $"Sunucu hazır (HTTP {code}{(version is null ? "" : ", YBT.Server " + version)}, {sw.ElapsedMilliseconds} ms).");
            }
            return new(ServerHealthState.NotReady, check.Normalized, code, version, now, sw.ElapsedMilliseconds,
                $"Sunucu yanıt verdi ama hazır değil (HTTP {code}, durum \"{status}\"; veritabanı bağlı olmayabilir).");
        }
        catch (HttpRequestException ex)
        {
            return new(ServerHealthState.Unreachable, check.Normalized, null, null, now, sw.ElapsedMilliseconds, "Sunucuya ulaşılamadı: " + ex.Message);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(ServerHealthState.Unreachable, check.Normalized, null, null, now, sw.ElapsedMilliseconds,
                $"Sunucu {timeout.TotalSeconds:0} sn içinde yanıt vermedi (zaman aşımı).");
        }
    }

    private static string? StatusOf(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String
                ? st.GetString()
                : null;
        }
        catch (JsonException)
        {
            // JSON olmayan yanıt: YBT.Server değil (çağıran NotYbtServer döndürür).
            return null;
        }
    }

    private static async Task<string?> VersionAsync(HttpClient client, Uri root, CancellationToken ct)
    {
        try
        {
            using var response = await client.GetAsync(new Uri(root, "health/live"), ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            return doc.RootElement.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            // Sürüm yalnızca bilgi; alınamazsa gösterilmez (sağlık sonucu /health/ready'den).
            return null;
        }
    }
}
