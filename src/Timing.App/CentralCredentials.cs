using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 87: bu sunucu için YBT.exe yetkilendirme durumu.</summary>
public enum CentralAuthKind
{
    /// <summary>Sunucu adresi yok ya da hiçbir kimlik kayıtlı değil.</summary>
    None,
    /// <summary>Tek seferlik yönetim eşleştirmesi yapılmış (kuruluma özgü yönetim anahtarı, DPAPI).</summary>
    Paired,
    /// <summary>Yalnızca Revizyon 60 / 73 elle girilmiş eski API anahtarları var (çalışmaya devam eder; eşleştirme önerilir).</summary>
    Legacy,
}

/// <summary>
/// Revizyon 87: YBT.exe'nin merkezi sunucu kimliği TEK KAYNAKTAN. Öncelik: tek seferlik eşleştirmeyle alınan yönetim anahtarı
/// (<see cref="ManagementSlot"/>), yoksa önceki sürümlerde elle girilmiş eski anahtarlar (envanter: sunucu kaydı; yarış:
/// <see cref="CentralRaceClient.SendKeySlot"/>). Eski anahtarlar eşleştirme sunucuda DOĞRULANINCAYA kadar silinmez. Bütün kimlikler aynı
/// şifreli depoda (Windows DPAPI, kullanıcıya özgü). Anahtar metni günlüğe / ayarlara / yarışa YAZILMAZ.
/// </summary>
public static class CentralCredentials
{
    public static string ManagementSlot(string normalizedServer) => normalizedServer + "#yonetim";

    private static string? Read(CentralSecretStore s, string slot, ref string? problem)
    {
        string? v = s.Read(slot, out string? p);
        if (v is null && p is not null) problem ??= p;
        return v;
    }

    /// <summary>Envanter okuma kimliği (yönetim → eski envanter anahtarı).</summary>
    public static string? InventoryKey(CentralSecretStore s, string normalizedServer, out string? problem)
    {
        problem = null;
        return Read(s, ManagementSlot(normalizedServer), ref problem) ?? Read(s, normalizedServer, ref problem);
    }

    /// <summary>Yarış yayımlama kimliği (yönetim → eski yarış gönderme anahtarı).</summary>
    public static string? PublishKey(CentralSecretStore s, string normalizedServer, out string? problem)
    {
        problem = null;
        return Read(s, ManagementSlot(normalizedServer), ref problem) ?? Read(s, CentralRaceClient.SendKeySlot(normalizedServer), ref problem);
    }

    /// <summary>Yarış aktarma / bildirme kimliği (yönetim → eski yarış gönderme → eski envanter anahtarı; Revizyon 73 sırası korunur).</summary>
    public static string? RaceKey(CentralSecretStore s, string normalizedServer, out string? problem)
    {
        problem = null;
        return Read(s, ManagementSlot(normalizedServer), ref problem)
            ?? Read(s, CentralRaceClient.SendKeySlot(normalizedServer), ref problem)
            ?? Read(s, normalizedServer, ref problem);
    }

    public static bool HasInventory(CentralSecretStore s, string normalizedServer) => s.Has(ManagementSlot(normalizedServer)) || s.Has(normalizedServer);

    public static bool HasPublish(CentralSecretStore s, string normalizedServer) => s.Has(ManagementSlot(normalizedServer)) || s.Has(CentralRaceClient.SendKeySlot(normalizedServer));

    public static CentralAuthKind KindOf(CentralSecretStore s, string normalizedServer)
    {
        if (normalizedServer.Length == 0) return CentralAuthKind.None;
        if (s.Has(ManagementSlot(normalizedServer))) return CentralAuthKind.Paired;
        return s.Has(normalizedServer) || s.Has(CentralRaceClient.SendKeySlot(normalizedServer)) ? CentralAuthKind.Legacy : CentralAuthKind.None;
    }

    /// <summary>
    /// Kimlik bilgisi (parola) bu adrese gönderilebilir mi: HTTPS her zaman; şifresiz HTTP yalnızca bu bilgisayar (loopback) ya da özel yerel ağ
    /// adresi (10/8, 172.16/12, 192.168/16, fc00::/7, fe80::/10). Uzak sunucuda HTTPS zorunlu (sunucu da aynı kuralı uygular).
    /// </summary>
    public static string? TransportProblem(Uri address)
    {
        if (address.Scheme == Uri.UriSchemeHttps) return null;
        if (address.IsLoopback) return null;
        if (IPAddress.TryParse(address.Host.Trim('[', ']'), out var ip) && IsPrivate(ip)) return null;
        return "Uzak sunucuyla eşleştirme yalnızca HTTPS ile yapılır (parola şifresiz gönderilmez). Sunucu adresini https:// ile girin.";
    }

    private static bool IsPrivate(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            byte[] b = ip.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
        }
        return ip.IsIPv6LinkLocal || (ip.GetAddressBytes()[0] & 0xFE) == 0xFC;
    }
}

/// <summary>Revizyon 87: eşleştirme sonucu. <see cref="Message"/> kullanıcıya gösterilir (anahtar / parola içermez).</summary>
public sealed record CentralPairResult(bool Ok, int HttpStatus, string Message, string? KeyName, bool LegacyRemoved);

/// <summary>
/// Revizyon 87: YBT.exe → merkezi sunucu tek seferlik yönetim eşleştirmesi. Web Admin yönetici bilgileri YALNIZCA bu istekte gönderilir,
/// hiçbir yere kaydedilmez / günlüğe yazılmaz. Dönen kuruluma özgü anahtar DPAPI ile <see cref="CentralCredentials.ManagementSlot"/>'a yazılır,
/// sonra sunucuda doğrulanır (kapsam + envanter okuma). Doğrulama başarılıysa eski elle girilmiş anahtarlar kaldırılır; başarısızsa yeni kayıt
/// geri alınır ve çalışan eski yetkilendirme olduğu gibi kalır.
/// </summary>
public static class CentralManagementPairing
{
    public const string PairPath = "api/v1/management/pair";
    public const string MePath = "api/v1/management/me";
    private static readonly string[] RequiredScopes = ["inventory:read", "races:write", "races:publish"];

    public static async Task<CentralPairResult> PairAsync(CentralInventorySync sync, string serverUrl, string userName, string password, string installId,
        string machineName, AppLog? log, CancellationToken ct = default)
    {
        if (!CentralServer.TryParse(serverUrl, out var address, out string? problem) || address is null)
            return new(false, 0, problem ?? "Sunucu adresi tanımlı değil (Ayarlar → Merkezi Sunucu).", null, false);
        if (CentralCredentials.TransportProblem(address) is { } tp) return new(false, 0, tp, null, false);
        if (userName.Trim().Length == 0 || password.Length == 0) return new(false, 0, "Web Admin yönetici adı ve parolası gerekli (yalnızca bu eşleştirmede kullanılır, kaydedilmez).", null, false);
        string server = CentralServer.Normalize(address);
        string slot = CentralCredentials.ManagementSlot(server);
        var store = sync.Secrets;
        // Önceki yönetim anahtarı (yeniden eşleştirme) doğrulama başarısızsa geri konur.
        string? previous = store.Read(slot, out _);

        using var client = sync.HandlerFactory is null ? new HttpClient() : new HttpClient(sync.HandlerFactory(), disposeHandler: true);
        client.Timeout = TimeSpan.FromSeconds(20);
        client.MaxResponseContentBufferSize = 64 * 1024;
        string secret;
        string? keyName;
        try
        {
            string json = JsonSerializer.Serialize(new { userName = userName.Trim(), password, installId, machineName });
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(address, PairPath)) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            request.Headers.Add("X-YBT-Istek", "1");
            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            int code = (int)response.StatusCode;
            string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                string msg = ErrorOf(text) ?? $"Sunucu eşleştirmeyi reddetti (HTTP {code}).";
                if (response.StatusCode == HttpStatusCode.NotFound) msg = "Sunucu bu sürümde yönetim eşleştirmesini desteklemiyor (HTTP 404) — sunucuyu güncelleyin.";
                log?.Warn($"Merkezi yönetim eşleştirmesi reddedildi ({address.Authority}): HTTP {code} — {msg}");
                return new(false, code, msg, null, false);
            }
            using var doc = JsonDocument.Parse(text);
            secret = doc.RootElement.GetProperty("secret").GetString() ?? "";
            keyName = doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (!secret.StartsWith("ybt_", StringComparison.Ordinal) || secret.Length > 128) return new(false, code, "Sunucunun eşleştirme yanıtı doğrulanamadı.", null, false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            log?.Warn($"Merkezi yönetim eşleştirmesi yapılamadı ({address.Authority}): {ex.Message}");
            return new(false, 0, "Sunucuya ulaşılamadı ya da yanıt geçersiz: " + ex.Message, null, false);
        }

        store.Save(slot, secret);
        // Doğrulama: yeni kimlik sunucuda gerekli kapsamlara sahip ve envanteri okuyabiliyor mu.
        string? verifyProblem = await VerifyAsync(client, address, secret, ct).ConfigureAwait(false);
        if (verifyProblem is not null)
        {
            if (previous is not null) store.Save(slot, previous); else store.Remove(slot);
            log?.Warn($"Merkezi yönetim eşleştirmesi doğrulanamadı ({address.Authority}): {verifyProblem}. Önceki yetkilendirme korunuyor.");
            return new(false, 0, "Eşleştirme doğrulanamadı: " + verifyProblem + " Önceki yetkilendirme olduğu gibi korunuyor.", keyName, false);
        }
        // Geçiş tamam: eski elle girilmiş anahtarlar artık gerekmez.
        bool removed = store.Remove(server) | store.Remove(CentralRaceClient.SendKeySlot(server));
        log?.Info($"Merkezi sunucu yönetim eşleştirmesi tamamlandı ({address.Authority}; anahtar adı \"{keyName}\"; eski anahtarlar {(removed ? "kaldırıldı" : "yoktu")}). Anahtar ve parola günlüğe yazılmaz.");
        sync.Refresh(server);
        return new(true, 200, removed
            ? "Bu bilgisayar merkezi sunucuyla eşleştirildi. Eski API anahtarları kaldırıldı; envanter ve yarış gönderme yeni kimlikle çalışır."
            : "Bu bilgisayar merkezi sunucuyla eşleştirildi. Envanter ve yarış gönderme için ayrıca anahtar gerekmez.", keyName, removed);
    }

    private static async Task<string?> VerifyAsync(HttpClient client, Uri address, string secret, CancellationToken ct)
    {
        try
        {
            using var me = new HttpRequestMessage(HttpMethod.Get, new Uri(address, MePath));
            me.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
            using var r1 = await client.SendAsync(me, ct).ConfigureAwait(false);
            if (!r1.IsSuccessStatusCode) return $"kimlik sunucuda kabul edilmedi (HTTP {(int)r1.StatusCode}).";
            using var doc = JsonDocument.Parse(await r1.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            var scopes = doc.RootElement.GetProperty("scopes").EnumerateArray().Select(e => e.GetString()).ToHashSet(StringComparer.Ordinal);
            if (RequiredScopes.FirstOrDefault(s => !scopes.Contains(s)) is { } missing) return $"kimlikte \"{missing}\" yetkisi yok.";
            using var inv = new HttpRequestMessage(HttpMethod.Get, new Uri(address, CentralInventorySync.SnapshotPath));
            inv.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
            using var r2 = await client.SendAsync(inv, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            return r2.IsSuccessStatusCode ? null : $"envanter okunamadı (HTTP {(int)r2.StatusCode}).";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return ex.Message;
        }
    }

    private static string? ErrorOf(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
