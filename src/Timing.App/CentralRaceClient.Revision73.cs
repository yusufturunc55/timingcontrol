using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Timing.App;

public sealed record CentralPlanReader(string Uid, string Name);

/// <summary>Kontrol noktasının cihaz görevi. <paramref name="ComputerUid"/> boş = ana makine (sunucudan bağımsız, doğrudan bağlı).</summary>
public sealed record CentralAssignmentUpload(string PointUid, string ComputerUid, string ComputerName, IReadOnlyList<CentralPlanReader> Readers);

/// <summary>Revizyon 73: yarışı gönder + saha görevlerini dağıt (tek istek). Okuma / sonuç içermez; Revizyon 103'ten beri yalnızca chip listesi (<see cref="ChipMap"/>).</summary>
public sealed record CentralRacePublish(string Name, string Date, string Organization, IReadOnlyList<CentralDistanceUpload> Distances,
    IReadOnlyList<CentralAssignmentUpload> Assignments, bool OfficialStart, bool CheckOnly)
{
    /// <summary>
    /// Revizyon 103: sporcu ↔ chip listesi (saha bilgisayarı GEÇEN SPORCU sayacını kendi okumalarından bununla sayar). Ad, göğüs no, telefon,
    /// e-posta, doğum tarihi YOK — yalnızca iç sporcu kimliği, mesafe, resmi startı ayrı grup adı ve chip'ler.
    /// </summary>
    public IReadOnlyList<CentralChipAthlete>? ChipMap { get; init; }
}

/// <summary>Revizyon 103: chip listesindeki sporcu. <paramref name="Key"/> = YBT'nin iç sporcu kimliği.</summary>
public sealed record CentralChipAthlete(string Key, string DistanceUid, string? Group, IReadOnlyList<string> Chips);

/// <summary>Gönderimi engelleyen sorun. <paramref name="Where"/> = mesafe / kontrol noktası / cihaz.</summary>
public sealed record RaceSendProblem(string Where, string Text);

/// <summary>Sunucudaki aynı kimlikli önceki kayıt.</summary>
public sealed record CentralExistingRace(string Name, string Date, string State, int Revision);

public sealed record RacePublishResult(bool Ok, int Status, string Message, bool Changed, int Revision, IReadOnlyList<RaceSendProblem> Problems, CentralExistingRace? Existing);

/// <param name="Task">received = saha bilgisayarı ALDI (Agent onayı); sent = iletildi, onay bekleniyor; waiting = henüz iletilmedi.</param>
public sealed record CentralTaskStatus(string ComputerUid, string Name, string Connection, string Task, DateTime? LastHeartbeatUtc);

public sealed record CentralRaceStatus(bool Ok, int Code, string Message, string State, int Revision, bool Published, IReadOnlyList<CentralTaskStatus> Computers, DateTime CheckedUtc);

/// <summary>
/// Revizyon 73: yarış gönderme / görev dağıtma. Yetki AYRIDIR (<c>races:publish</c>): envanter okuma anahtarı yarış gönderemez. Anahtar aynı şifreli
/// depoda (Windows DPAPI) ayrı kayıtta tutulur. İstek tekrarlanabilir (aynı kimlik + aynı içerik mükerrer kayıt / revizyon üretmez).
/// </summary>
public static partial class CentralRaceClient
{
    /// <summary>Yarış gönderme anahtarının şifreli depodaki kaydı (envanter anahtarından ayrı).</summary>
    public static string SendKeySlot(string normalizedServer) => normalizedServer + "#yaris-gonderme";

    /// <summary>Revizyon 87: yarış yayımlama kimliği var mı (yönetim eşleştirmesi ya da eski yarış gönderme anahtarı).</summary>
    public static bool HasSendKey(CentralInventorySync sync, string serverUrl) =>
        CentralServer.TryParse(serverUrl, out var a, out _) && a is not null && CentralCredentials.HasPublish(sync.Secrets, CentralServer.Normalize(a));

    public static async Task<RacePublishResult> PublishAsync(CentralInventorySync sync, string serverUrl, string raceUid, CentralRacePublish body, CancellationToken ct = default)
    {
        static RacePublishResult Fail(int code, string message) => new(false, code, message, false, 0, [], null);
        (int Code, string Text, string? Problem) r = (0, "", null);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            r = await SendKeyAsync(sync, serverUrl, HttpMethod.Post, $"api/v1/races/{raceUid}/publish", body, ct).ConfigureAwait(false);
            // Yanıtı kaybolan istek sunucuya ulaşmış olabilir: aynı istek bir kez yinelenir (sunucu mükerrer kayıt üretmez).
            if (r.Code != 0 || r.Problem is null || !r.Problem.StartsWith("Merkezi sunucu", StringComparison.Ordinal)) break;
        }
        if (r.Problem is not null) return Fail(r.Code, r.Problem);
        try
        {
            using var doc = JsonDocument.Parse(r.Text);
            var e = doc.RootElement;
            if (e.TryGetProperty("problems", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                var problems = list.EnumerateArray().Select(p => new RaceSendProblem(p.GetProperty("where").GetString() ?? "", p.GetProperty("text").GetString() ?? "")).ToList();
                var old = e.TryGetProperty("existing", out var x) && x.ValueKind == JsonValueKind.Object
                    ? new CentralExistingRace(x.GetProperty("name").GetString() ?? "", x.GetProperty("date").GetString() ?? "", x.GetProperty("state").GetString() ?? "", x.GetProperty("revision").GetInt32()) : null;
                return new(r.Code is >= 200 and < 300 && problems.Count == 0, r.Code, problems.Count == 0 ? "" : "Yarış gönderilemedi; sorunları giderin.",
                    e.GetProperty("changed").GetBoolean(), e.GetProperty("revision").GetInt32(), problems, old);
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return Fail(r.Code, "Sunucunun yanıtı doğrulanamadı.");
        }
        return Fail(r.Code, ErrorText(r.Text) ?? $"Sunucu isteği kabul etmedi (HTTP {r.Code}).");
    }

    /// <summary>Gönderilmiş yarışın sunucudaki ve sahadaki gerçek durumu.</summary>
    public static async Task<CentralRaceStatus> RaceStatusAsync(CentralInventorySync sync, string serverUrl, string raceUid, CancellationToken ct = default)
    {
        static CentralRaceStatus Fail(int code, string message) => new(false, code, message, "", 0, false, [], DateTime.UtcNow);
        var r = await SendKeyAsync(sync, serverUrl, HttpMethod.Get, $"api/v1/races/{raceUid}/status", null, ct).ConfigureAwait(false);
        if (r.Problem is not null) return Fail(r.Code, r.Problem);
        if (r.Code is < 200 or >= 300) return Fail(r.Code, ErrorText(r.Text) ?? $"HTTP {r.Code}");
        try
        {
            using var doc = JsonDocument.Parse(r.Text);
            var e = doc.RootElement;
            static string S(JsonElement x, string n) => x.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            var pcs = e.GetProperty("computers").EnumerateArray().Select(c => new CentralTaskStatus(S(c, "computerUid"), S(c, "name"), S(c, "connection"), S(c, "task"),
                c.TryGetProperty("lastHeartbeatUtc", out var h) && h.ValueKind == JsonValueKind.String && h.TryGetDateTime(out var t) ? DateTime.SpecifyKind(t, DateTimeKind.Utc) : null)).ToList();
            return new(true, r.Code, "", S(e, "state"), e.GetProperty("revision").GetInt32(), e.GetProperty("published").GetBoolean(), pcs, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return Fail(r.Code, "Sunucunun yanıtı doğrulanamadı.");
        }
    }

    private static async Task<(int Code, string Text, string? Problem)> SendKeyAsync(CentralInventorySync sync, string serverUrl, HttpMethod method, string path, object? body, CancellationToken ct)
    {
        if (!CentralServer.TryParse(serverUrl, out var address, out string? problem) || address is null)
            return (0, "", problem ?? "Sunucu adresi tanımlı değil (Ayarlar → Merkezi Sunucu).");
        string? key;
        try
        {
            key = CentralCredentials.PublishKey(sync.Secrets, CentralServer.Normalize(address), out string? keyProblem);
            if (key is null)
                return (0, "", keyProblem ?? "Bu bilgisayar merkezi sunucuyla eşleştirilmedi — yarış göndermek için Ayarlar → Merkezi Sunucu → Sunucuyla Eşleştir (bir kez).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (0, "", "Anahtar dosyası okunamadı: " + ex.Message);
        }
        using var client = sync.HandlerFactory is { } factory ? new HttpClient(factory(), disposeHandler: true) : new HttpClient();
        client.Timeout = TimeSpan.FromSeconds(15);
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
                HttpStatusCode.Forbidden => (code, text, "Bu kimliğin yarış gönderme yetkisi yok (HTTP 403). Ayarlar → Merkezi Sunucu → Sunucuyla Eşleştir ile yeniden eşleştirin."),
                HttpStatusCode.NotFound when ErrorText(text) is null => (code, text, "Sunucu yarış göndermeyi desteklemiyor (HTTP 404) — merkezi sunucunun güncellenmesi gerekir."),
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
