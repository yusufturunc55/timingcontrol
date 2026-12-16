using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Timing.App;

public sealed record CentralPointUpload(string Uid, string Name, string Role, double Meters);

public sealed record CentralDistanceUpload(string Uid, string Name, double Meters, IReadOnlyList<CentralPointUpload> Points)
{
    /// <summary>Revizyon 73: START / FINISH aynı fiziksel yerde.</summary>
    public bool SharedStartFinish { get; init; }

    /// <summary>Revizyon 73: verilmiş resmi start (yalnızca bilgi; yoksa null).</summary>
    public string? OfficialStart { get; init; }

    /// <summary>Revizyon 103: En Kısa Geçerli Derece (Min Lap, saniye; 0 = kapalı). Saha sayacı ortak halıda START / FINISH ayrımı için kullanır.</summary>
    public int MinLapSeconds { get; init; }
}

public sealed record CentralRaceUpload(string Name, string Date, string Organization, IReadOnlyList<CentralDistanceUpload> Distances);

public sealed record CentralReaderReport(string DeviceUid, bool Connected, bool ClockVerified, double? DriftMs, double? UncertaintyMs, string Detail);

public sealed record CentralCallResult(bool Ok, int Status, string Message);

/// <summary>
/// Revizyon 71: YBT.exe → merkezi sunucu yarış çağrıları (kayıtlı API anahtarı; <c>races:write</c> yetkisi gerekir). Hata FIRLATMAZ: sunucu yokken
/// yarış zamanlaması ve doğrudan bağlı reader'lar etkilenmez. Anahtar günlüğe / mesaja yazılmaz.
/// </summary>
public static partial class CentralRaceClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Task<CentralCallResult> UploadAsync(CentralInventorySync sync, string serverUrl, string raceUid, CentralRaceUpload body, CancellationToken ct = default) =>
        SendAsync(sync, serverUrl, HttpMethod.Put, "api/v1/races/" + raceUid, body, ct);

    /// <summary>Resmi start bildirimi: merkezde ETKİN olan yarış "sürüyor" olur (saha saat eşitlemesi kilitlenir). Ok + "changed" = durum değişti.</summary>
    public static async Task<(bool Ok, bool Changed)> StartedAsync(CentralInventorySync sync, string serverUrl, string raceUid, CancellationToken ct = default)
    {
        var r = await SendAsync(sync, serverUrl, HttpMethod.Post, $"api/v1/races/{raceUid}/started", new { }, ct).ConfigureAwait(false);
        return (r.Ok, r.Ok && r.Message.Contains("\"changed\":true", StringComparison.Ordinal));
    }

    public static Task<CentralCallResult> ReportReadersAsync(CentralInventorySync sync, string serverUrl, IReadOnlyList<CentralReaderReport> readers, CancellationToken ct = default) =>
        SendAsync(sync, serverUrl, HttpMethod.Post, "api/v1/readers/status", new { readers }, ct);

    private static async Task<CentralCallResult> SendAsync(CentralInventorySync sync, string serverUrl, HttpMethod method, string path, object body, CancellationToken ct)
    {
        if (!CentralServer.TryParse(serverUrl, out var address, out string? problem) || address is null)
            return new(false, 0, problem ?? "Merkezi sunucu adresi tanımlı değil (Ayarlar → Merkezi Sunucu).");
        string? key;
        try
        {
            // Revizyon 87: yönetim kimliği; yoksa eski yarış gönderme / envanter anahtarı (Revizyon 73 sırası).
            string server = CentralServer.Normalize(address);
            key = CentralCredentials.RaceKey(sync.Secrets, server, out string? keyProblem);
            if (key is null) return new(false, 0, keyProblem ?? "Bu bilgisayar merkezi sunucuyla eşleştirilmedi (Ayarlar → Merkezi Sunucu → Sunucuyla Eşleştir).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(false, 0, "Anahtar dosyası okunamadı: " + ex.Message);
        }
        using var client = sync.HandlerFactory is { } factory ? new HttpClient(factory(), disposeHandler: true) : new HttpClient();
        client.Timeout = TimeSpan.FromSeconds(10);
        using var request = new HttpRequestMessage(method, new Uri(address, path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Headers.Add("X-YBT-Istek", "1");
        request.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
        try
        {
            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            int code = (int)response.StatusCode;
            string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return new(true, code, text);
            return new(false, code, response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Merkezi sunucu kimliği geçersiz ya da iptal edilmiş (HTTP 401). Ayarlar → Merkezi Sunucu → Sunucuyla Eşleştir.",
                HttpStatusCode.Forbidden => "Bu kimliğin yarış aktarma yetkisi yok (HTTP 403). Ayarlar → Merkezi Sunucu → Sunucuyla Eşleştir ile yeniden eşleştirin.",
                HttpStatusCode.NotFound => "Sunucu bu işlemi desteklemiyor (HTTP 404) — merkezi sunucunun güncellenmesi gerekir.",
                _ => ErrorText(text) ?? $"Sunucu isteği kabul etmedi (HTTP {code}).",
            });
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(false, 0, "Merkezi sunucu yanıt vermedi (zaman aşımı).");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            return new(false, 0, "Merkezi sunucuya ulaşılamadı: " + ex.Message);
        }
    }

    private static string? ErrorText(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : null;
        }
        catch (JsonException)
        {
            return null;   // JSON olmayan hata gövdesi (ör. vekil sayfası): genel metin kullanılır
        }
    }
}
