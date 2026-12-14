using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Timing.App;

/// <summary>Revizyon 91: sunucudaki bir yarışın web durumu (Web Servisleri listesi). Sayılar sonuç hiç gönderilmediyse null.</summary>
public sealed record WebRaceRow(long? WebId, string RaceUid, string Name, string Date, string Organization, IReadOnlyList<string> Distances,
    int? Athletes, int? Started, int? Finished, string State, string StateName, string Publication, string PublicationName, long ResultsRevision,
    DateTime? ResultsUtc, DateTime? UpdatedUtc);

public sealed record WebListResult(bool Ok, string Problem, IReadOnlyList<WebRaceRow> Races);

/// <summary>Sonuç gönderimi: <see cref="Accepted"/> false = sunucudaki revizyon daha yeni (bu gönderim eski; üzerine yazılmadı).</summary>
public sealed record WebSendResult(bool Ok, string Problem, long? WebId, bool Accepted, bool DefinitionUploaded, int Athletes);

/// <summary>Herkese açık bağlantının gerçekten erişilebilir olup olmadığı (yalnızca ölçülen; uydurma "çalışıyor" yok).</summary>
public enum WebLinkState
{
    Unknown,
    Reachable,
    NotPublished,
    Unreachable,
    NotConfigured,
}

/// <summary>
/// Revizyon 91: Web Servisleri çağrıları. Kimlik Revizyon 87 yönetim eşleştirmesiyle (yalnızca <c>inventory:read races:write races:publish</c>); manuel API
/// anahtarı istenmez. Hata FIRLATMAZ. Kimlik / sporcu kişisel bilgisi günlüğe yazılmaz.
/// </summary>
public static partial class CentralRaceClient
{
    /// <summary>Gönderim revizyonu: zaman damgası, aynı yarışta her zaman bir öncekinden büyük (eski gönderim yenisinin üzerine yazılamaz).</summary>
    private static readonly Dictionary<string, long> LastRevision = new(StringComparer.Ordinal);

    public static long NextRevision(string raceUid)
    {
        lock (LastRevision)
        {
            long next = Math.Max(DateTime.UtcNow.Ticks, LastRevision.GetValueOrDefault(raceUid) + 1);
            LastRevision[raceUid] = next;
            return next;
        }
    }

    /// <summary>Herkese açık sonuç bağlantısı: (web adresi ya da sunucu adresi) + "/" + sayısal kimlik. Adres tanımlı değilse null.</summary>
    public static string? PublicLink(string serverUrl, string webBaseUrl, long? webId)
    {
        if (webId is null) return null;
        string web = (webBaseUrl ?? "").Trim();
        string root = web.Length > 0 ? web : (serverUrl ?? "").Trim();
        if (!CentralServer.TryParse(root, out var a, out _) || a is null) return null;
        return CentralServer.Normalize(a) + "/" + webId.Value.ToString(CultureInfo.InvariantCulture);
    }

    public static async Task<WebListResult> WebRacesAsync(CentralInventorySync sync, string serverUrl, CancellationToken ct = default)
    {
        var r = await SendWebAsync(sync, serverUrl, HttpMethod.Get, "api/v1/web/races", null, write: false, TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
        if (r.Problem is not null) return new(false, r.Problem, []);
        if (r.Code is < 200 or >= 300) return new(false, ErrorText(r.Text) ?? $"Sunucu isteği kabul etmedi (HTTP {r.Code}).", []);
        try
        {
            using var doc = JsonDocument.Parse(r.Text);
            static string S(JsonElement x, string n) => x.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            static int? I(JsonElement x, string n) => x.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
            static DateTime? D(JsonElement x, string n) => x.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String && v.TryGetDateTime(out var t)
                ? DateTime.SpecifyKind(t, DateTimeKind.Utc) : null;
            var list = doc.RootElement.EnumerateArray().Select(x => new WebRaceRow(
                x.TryGetProperty("webId", out var w) && w.ValueKind == JsonValueKind.Number ? w.GetInt64() : null,
                S(x, "raceUid"), S(x, "name"), S(x, "date"), S(x, "organization"),
                x.TryGetProperty("distances", out var d) && d.ValueKind == JsonValueKind.Array ? [.. d.EnumerateArray().Select(e => e.GetString() ?? "")] : [],
                I(x, "athletes"), I(x, "started"), I(x, "finished"), S(x, "state"), S(x, "stateName"), S(x, "publication"), S(x, "publicationName"),
                x.TryGetProperty("resultsRevision", out var rv) && rv.ValueKind == JsonValueKind.Number ? rv.GetInt64() : 0, D(x, "resultsUtc"), D(x, "updatedUtc"))).ToList();
            return new(true, "", list);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return new(false, "Sunucunun yanıtı doğrulanamadı.", []);
        }
    }

    /// <summary>
    /// Açık yarışın StartList'ini ve geçerli derecelerini gönderir. Yarış sunucuda yoksa önce yarış tanımı "kayıtlı" olarak aktarılır (saha görevi
    /// DEĞİŞMEZ — geçmiş yarış gönderimi sahadaki aktif yarışı etkilemez). Yarışın sayısal web kimliği sunucuda verilir ve korunur.
    /// </summary>
    public static async Task<WebSendResult> SendResultsAsync(EventRuntime rt, CentralInventorySync sync, string serverUrl, CancellationToken ct = default)
    {
        var (uid, definition, problem) = rt.BuildCentralUpload();
        if (uid is null || definition is null) return new(false, problem ?? "Yarış gönderilemiyor.", null, false, false, 0);
        IReadOnlyCollection<Timing.Storage.EstimatedPass> estimates;
        try
        {
            estimates = rt.Db.GetEstimates(activeOnly: true);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            rt.LogError("Tahmini geçişler okunamadı (web sonuçları tahminsiz gönderilir)", ex);
            estimates = [];
        }
        var body = WebResultsBuilder.Build(rt, uid, NextRevision(uid), estimates) with { Name = definition.Name, Date = definition.Date, Organization = definition.Organization };
        bool uploaded = false;
        var r = await SendWebAsync(sync, serverUrl, HttpMethod.Put, $"api/v1/races/{uid}/results", body, write: true, TimeSpan.FromSeconds(90), ct).ConfigureAwait(false);
        if (r.Problem is null && r.Code == 404 && ErrorText(r.Text) is { } missing && missing.Contains("önce yarış tanımı", StringComparison.Ordinal))
        {
            var def = await UploadAsync(sync, serverUrl, uid, definition, ct).ConfigureAwait(false);
            if (!def.Ok) return new(false, "Yarış tanımı gönderilemedi: " + def.Message, null, false, false, 0);
            uploaded = true;
            r = await SendWebAsync(sync, serverUrl, HttpMethod.Put, $"api/v1/races/{uid}/results", body with { Revision = NextRevision(uid) }, write: true,
                TimeSpan.FromSeconds(90), ct).ConfigureAwait(false);
        }
        if (r.Problem is not null) return new(false, r.Problem, null, false, uploaded, 0);
        if (r.Code == 404 && ErrorText(r.Text) is null)
            return new(false, "Sunucu web sonuçlarını desteklemiyor (HTTP 404) — merkezi sunucunun güncellenmesi gerekir.", null, false, uploaded, 0);
        if (r.Code is < 200 or >= 300) return new(false, ErrorText(r.Text) ?? $"Sunucu isteği kabul etmedi (HTTP {r.Code}).", null, false, uploaded, 0);
        try
        {
            using var doc = JsonDocument.Parse(r.Text);
            var e = doc.RootElement;
            return new(true, "", e.GetProperty("webId").GetInt64(), e.GetProperty("accepted").GetBoolean(), uploaded, body.Athletes.Count);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return new(false, "Sunucunun yanıtı doğrulanamadı.", null, false, uploaded, 0);
        }
    }

    /// <summary>Yayın durumu: hidden (yayından kaldır), provisional (geçici), final (kesin). Kayıtlar silinmez.</summary>
    public static async Task<CentralCallResult> SetPublicationAsync(CentralInventorySync sync, string serverUrl, long webId, string publication, CancellationToken ct = default)
    {
        var r = await SendWebAsync(sync, serverUrl, HttpMethod.Post, $"api/v1/web/races/{webId.ToString(CultureInfo.InvariantCulture)}/publication",
            new { publication }, write: false, TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
        if (r.Problem is not null) return new(false, r.Code, r.Problem);
        return r.Code is >= 200 and < 300 ? new(true, r.Code, r.Text) : new(false, r.Code, ErrorText(r.Text) ?? $"Sunucu isteği kabul etmedi (HTTP {r.Code}).");
    }

    /// <summary>
    /// Herkese açık bağlantının gerçek durumu: kimlik bilgisi GÖNDERMEDEN bağlantının ana adresindeki herkese açık API'ye sorulur. Yanıt alınamayan adres
    /// "erişilemedi" gösterilir (çalışan bağlantı gibi gösterilmez).
    /// </summary>
    public static async Task<WebLinkState> CheckPublicAsync(string? link, HttpMessageHandler? handler = null, CancellationToken ct = default)
    {
        if (link is null || !Uri.TryCreate(link, UriKind.Absolute, out var uri)) return WebLinkState.NotConfigured;
        string id = uri.AbsolutePath.Trim('/');
        if (id.Length == 0 || !id.All(char.IsAsciiDigit)) return WebLinkState.NotConfigured;
        using var client = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        client.Timeout = TimeSpan.FromSeconds(6);
        try
        {
            using var res = await client.GetAsync(new Uri(uri, "/api/v1/public/races/" + id), ct).ConfigureAwait(false);
            return res.StatusCode switch
            {
                HttpStatusCode.OK => WebLinkState.Reachable,
                HttpStatusCode.NotFound => WebLinkState.NotPublished,
                _ => WebLinkState.Unreachable,
            };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return WebLinkState.Unreachable;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            return WebLinkState.Unreachable;
        }
    }

    private static async Task<(int Code, string Text, string? Problem)> SendWebAsync(CentralInventorySync sync, string serverUrl, HttpMethod method, string path, object? body,
        bool write, TimeSpan timeout, CancellationToken ct)
    {
        if (!CentralServer.TryParse(serverUrl, out var address, out string? problem) || address is null)
            return (0, "", problem ?? "Merkezi sunucu adresi tanımlı değil (Ayarlar → Merkezi Sunucu).");
        string? key;
        try
        {
            string server = CentralServer.Normalize(address);
            // Sonuç yazma races:write, liste / yayın races:publish (Revizyon 87 yönetim kimliği ikisini de taşır).
            key = write ? CentralCredentials.RaceKey(sync.Secrets, server, out string? p1) is { } k1 ? k1 : null
                        : CentralCredentials.PublishKey(sync.Secrets, server, out string? p2) is { } k2 ? k2 : null;
            if (key is null) return (0, "", "Bu bilgisayar merkezi sunucuyla eşleştirilmedi — Web Servisleri için bir kez \"Sunucuyla Eşleştir\" gerekir.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (0, "", "Anahtar dosyası okunamadı: " + ex.Message);
        }
        using var client = sync.HandlerFactory is { } factory ? new HttpClient(factory(), disposeHandler: true) : new HttpClient();
        client.Timeout = timeout;
        using var request = new HttpRequestMessage(method, new Uri(address, path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        if (body is not null)
        {
            request.Headers.Add("X-YBT-Istek", "1");
            request.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
        }
        try
        {
            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            int code = (int)response.StatusCode;
            string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => (code, text, "Merkezi sunucu kimliği geçersiz ya da iptal edilmiş (HTTP 401). Ayarlar → Merkezi Sunucu → Sunucuyla Eşleştir."),
                HttpStatusCode.Forbidden => (code, text, "Bu kimliğin web sonuçları yetkisi yok (HTTP 403). Ayarlar → Merkezi Sunucu → Sunucuyla Eşleştir ile yeniden eşleştirin."),
                _ => (code, text, null),
            };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (0, "", "Merkezi sunucu yanıt vermedi (zaman aşımı).");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            return (0, "", "Merkezi sunucuya ulaşılamadı: " + ex.Message);
        }
    }
}
