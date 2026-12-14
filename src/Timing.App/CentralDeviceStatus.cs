using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Timing.Clock;

namespace Timing.App;

/// <summary>Revizyon 70: merkezi bilgisayarın canlı bağlantısı (YBT Agent heartbeat'inden; sunucu hesaplar).</summary>
public enum CentralDeviceConnection
{
    Unpaired,
    Online,
    Offline,
}

/// <summary>Bir merkezi bilgisayarın eşleşen cihaz bilgisi. Değerler yalnızca gerçek heartbeat'ten (yoksa null).</summary>
public sealed record CentralDeviceLink(
    string ComputerUid,
    CentralDeviceConnection Connection,
    string? MachineName,
    string? LocalIps,
    string? AgentVersion,
    DateTime? LastHeartbeatUtc);

/// <summary>Durum isteğinin sonucu. <see cref="Ok"/> false ise <see cref="Links"/> boştur — eski durum ÇEVRİMİÇİ gösterilmez.</summary>
public sealed record CentralDeviceStatusResult(bool Ok, string Message, IReadOnlyDictionary<string, CentralDeviceLink> Links, DateTime CheckedUtc)
{
    /// <summary>Revizyon 71: merkezi reader kimliği → bildirilen durum (READER RENK STANDARDI). Eski sunucuda / hatada boş.</summary>
    public IReadOnlyDictionary<string, CentralReaderState> Readers { get; init; } = new Dictionary<string, CentralReaderState>(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Revizyon 71: <paramref name="Current"/> false ise bildirim eski / yoktur; ışık siyahtır.</summary>
public sealed record CentralReaderState(string ReaderUid, bool Current, ReaderLight Light);

/// <summary>
/// Revizyon 70: <c>GET /api/v1/inventory/status</c> — merkezi bilgisayarların canlı bağlantı durumu (salt okunur, aynı <c>inventory:read</c>
/// anahtarı). Önbelleğe ALINMAZ (eski "çevrimiçi" bilgisi gösterilmesin); envanter anlık görüntüsünden (ETag) ayrıdır. Hata fırlatmaz.
/// </summary>
public static class CentralDeviceStatus
{
    public const string StatusPath = "api/v1/inventory/status";

    public static async Task<CentralDeviceStatusResult> FetchAsync(CentralInventorySync sync, string serverUrl, TimeSpan? timeout = null,
        Func<HttpMessageHandler>? handlerFactory = null, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var empty = new Dictionary<string, CentralDeviceLink>(StringComparer.OrdinalIgnoreCase);
        if (!CentralServer.TryParse(serverUrl, out var address, out string? problem) || address is null)
            return new(false, problem ?? "Merkezi sunucu adresi tanımlı değil.", empty, now);
        string normalized = CentralServer.Normalize(address);
        string? key;
        string? keyProblem;
        try
        {
            key = CentralCredentials.InventoryKey(sync.Secrets, normalized, out keyProblem);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            key = null;
            keyProblem = "Anahtar dosyası okunamadı: " + ex.Message;
        }
        if (key is null) return new(false, keyProblem ?? "Bu bilgisayar merkezi sunucuyla eşleştirilmedi.", empty, now);
        var factory = handlerFactory ?? sync.HandlerFactory;
        using var client = factory is null ? new HttpClient() : new HttpClient(factory(), disposeHandler: true);
        client.Timeout = timeout ?? TimeSpan.FromSeconds(8);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(address, StatusPath));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        try
        {
            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            int code = (int)response.StatusCode;
            if (response.StatusCode == HttpStatusCode.NotFound)
                return new(false, "Sunucu cihaz durumu API'sini sunmuyor (HTTP 404) — sunucu bu özellikten (Revizyon 70) eski olabilir.", empty, now);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new(false, $"Merkezi sunucu kimliği geçersiz ya da yetkisiz (HTTP {code}).", empty, now);
            if (!response.IsSuccessStatusCode) return new(false, $"Sunucu cihaz durumunu veremedi (HTTP {code}).", empty, now);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            var links = new Dictionary<string, CentralDeviceLink>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in doc.RootElement.GetProperty("computers").EnumerateArray())
            {
                string uid = c.GetProperty("deviceUid").GetString() ?? "";
                if (uid.Length == 0) continue;
                var l = c.GetProperty("link");
                var connection = Str(l, "connection") switch
                {
                    "online" => CentralDeviceConnection.Online,
                    "offline" => CentralDeviceConnection.Offline,
                    _ => CentralDeviceConnection.Unpaired,
                };
                DateTime? last = l.TryGetProperty("lastHeartbeatUtc", out var lh) && lh.ValueKind == JsonValueKind.String && lh.TryGetDateTime(out var d)
                    ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null;
                links[uid] = new(uid, connection, Str(l, "machineName"), Str(l, "localIps"), Str(l, "agentVersion"), last);
            }
            var readers = new Dictionary<string, CentralReaderState>(StringComparer.OrdinalIgnoreCase);
            if (doc.RootElement.TryGetProperty("readers", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var r in list.EnumerateArray())
                {
                    if (Str(r, "deviceUid") is not { } uid || !r.TryGetProperty("status", out var s) || s.ValueKind != JsonValueKind.Object) continue;
                    bool current = s.TryGetProperty("current", out var cur) && cur.ValueKind == JsonValueKind.True;
                    var color = current ? ReaderStatusStandard.Parse(Str(s, "color")) : ReaderLightColor.Black;
                    readers[uid] = new(uid, current, new(color, ReaderStatusStandard.Name(color), Str(s, "detail") ?? ""));
                }
            }
            return new(true, $"Cihaz durumu alındı ({links.Values.Count(x => x.Connection == CentralDeviceConnection.Online)} çevrimiçi).", links, now) { Readers = readers };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(false, "Sunucu cihaz durumu için yanıt vermedi (zaman aşımı).", empty, now);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return new(false, "Cihaz durumu alınamadı: " + ex.Message, empty, now);
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
}
