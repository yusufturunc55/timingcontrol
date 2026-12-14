using System.Security.Claims;
using System.Text.RegularExpressions;

namespace Ybt.Server.Admin;

/// <summary>Revizyon 87: YBT.exe (ana yönetim uygulaması) tek seferlik eşleştirme isteği. Parola yalnızca bu istekte kullanılır, saklanmaz.</summary>
public sealed record ManagementPairRequest(string? UserName, string? Password, string? InstallId, string? MachineName);

/// <summary>Eşleştirme sonucu: <see cref="Secret"/> yalnızca bu yanıtta bir kez döner (sunucuda yalnızca SHA-256 özeti).</summary>
public sealed record ManagementPairResult(string Secret, string Name, string Prefix, string Scope, int Replaced);

/// <summary>
/// Revizyon 87: ana YBT.exe'nin merkezi sunucuyla bir defalık güvenli eşleştirmesi. Kullanıcı Web Admin'de ayrıca API anahtarı oluşturmaz /
/// kopyalamaz: YBT.exe Web Admin YÖNETİCİ bilgileriyle bir kez istek gönderir; sunucu normal giriş kurallarıyla (hatalı giriş sayacı, kilit,
/// işlem kaydı) doğrular, açılan oturumu hemen kapatır ve BU KURULUMA ÖZGÜ rastgele bir yönetim anahtarı üretir (mevcut API anahtarı altyapısı:
/// <c>ybt_</c> önek, veritabanında yalnızca özet, Web Admin → API Anahtarları'nda adıyla görünür ve iptal edilebilir). Kapsam yalnızca YBT.exe'nin
/// kullandığı uç noktalar: envanter okuma + yarış aktarma / yayımlama / bildirme — Web Admin'e giriş, kullanıcı / envanter yönetimi YOK.
/// Saha Client / Agent bu yolu kullanmaz (cihaz anahtarı <c>ybtd_</c>, ayrı politika). Aynı kurulum yeniden eşleşirse önceki yönetim anahtarı
/// iptal edilir (tek etkin anahtar). Taşıma: HTTPS ya da yalnızca açıkça izinli yerel ağ HTTP'si (cihaz uç noktalarıyla aynı kural).
/// </summary>
public sealed partial class ManagementPairingService(AuthService auth, IAdminStore store, TimeProvider time)
{
    public const string Scope = ApiKeyService.InventoryReadScope + " " + ApiKeyService.RacesWriteScope + " " + ApiKeyService.RacesPublishScope;
    public const string NamePrefix = "YBT Yönetim";

    [GeneratedRegex("^[0-9a-fA-F]{8}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{12}$")]
    private static partial Regex InstallIdPattern();

    /// <summary>Anahtar adındaki kurulum etiketi (Web Admin'de hangi bilgisayara ait olduğu görünsün; yeniden eşleştirmede eskisi bulunsun).</summary>
    public static string InstallTag(string installId) => "[kurulum " + installId.Replace("-", "", StringComparison.Ordinal).ToLowerInvariant()[..12] + "]";

    public async Task<ManagementPairResult> PairAsync(ManagementPairRequest req, string clientIp, string userAgent, CancellationToken ct)
    {
        string install = (req.InstallId ?? "").Trim();
        if (!InstallIdPattern().IsMatch(install)) throw new AdminValidationException("Kurulum kimliği geçersiz.");
        string machine = AuthService.Clean(req.MachineName, 40, "Bilgisayar adı");
        if (machine.Length == 0) machine = "bilinmeyen bilgisayar";

        var login = await auth.LoginAsync(req.UserName, req.Password, clientIp, userAgent, ct).ConfigureAwait(false);
        if (!login.Success) throw new ManagementPairDeniedException(login.Error ?? AuthService.GenericLoginError, StatusCodes.Status401Unauthorized);
        // Doğrulama için açılan oturum hemen kapatılır: YBT.exe oturum çerezi tutmaz.
        if (await auth.ValidateAsync(login.Token, ct).ConfigureAwait(false) is { } principal) await auth.LogoutAsync(principal, clientIp, ct).ConfigureAwait(false);

        var user = login.User!;
        if (user.MustChangePassword) throw new ManagementPairDeniedException("Önce Web Admin'e girip parolanızı değiştirin; sonra eşleştirmeyi yeniden deneyin.", StatusCodes.Status403Forbidden);
        if (user.Role != UserRole.Admin) throw new ManagementPairDeniedException("Eşleştirme için Web Admin YÖNETİCİ hesabı gerekir.", StatusCodes.Status403Forbidden);
        var actor = new Actor(user.UserName, user.Id, user.Role, clientIp);

        string tag = InstallTag(install);
        var now = time.GetUtcNow().UtcDateTime;
        int replaced = 0;
        foreach (var old in (await store.ListApiKeysAsync(ct).ConfigureAwait(false)).Where(k => k.RevokedUtc is null && k.Name.EndsWith(tag, StringComparison.Ordinal)))
        {
            await store.RevokeApiKeyAsync(old.Id, now, new AuditEntry(0, now, actor.UserName, "yonetim-eslestirme-yenilendi", old.Name,
                $"Aynı YBT.exe kurulumu yeniden eşleşti; önceki yönetim anahtarı (önek {old.Prefix}…) iptal edildi.", clientIp, true), ct).ConfigureAwait(false);
            replaced++;
        }
        string name = $"{NamePrefix} — {machine} {tag}";
        if (name.Length > 64) name = $"{NamePrefix} {tag}";
        string secret = ApiKeyService.KeyPrefix + Tokens.New();
        var key = new ApiKey(0, name, secret[..12], Tokens.Sha256(secret), Scope, now, actor.UserName, null, null);
        var created = await store.CreateApiKeyAsync(key, new AuditEntry(0, now, actor.UserName, "yonetim-eslestirme", name,
            $"YBT.exe yönetim eşleştirmesi; kapsam: {Scope}; önek {key.Prefix}…", clientIp, true), ct).ConfigureAwait(false);
        return new ManagementPairResult(secret, created.Name, created.Prefix, created.Scope, replaced);
    }

    /// <summary>Uç noktaları bağlar: <c>POST /api/v1/management/pair</c> (anonim + taşıma kuralı) ve <c>GET /api/v1/management/me</c> (anahtarın kapsamı).</summary>
    public static void Map(RouteGroupBuilder api)
    {
        var group = api.MapGroup("/management").AddEndpointFilter(async (context, next) =>
        {
            var devices = context.HttpContext.RequestServices.GetRequiredService<DeviceService>();
            if (devices.TransportProblem(context.HttpContext) is { } problem)
            {
                return Results.Json(new { error = problem.Replace("Cihaz bağlantısı", "Yönetim eşleştirmesi", StringComparison.Ordinal), code = "https-required" }, statusCode: StatusCodes.Status403Forbidden);
            }
            return await next(context).ConfigureAwait(false);
        });

        group.MapPost("/pair", async (ManagementPairRequest req, HttpContext http, ManagementPairingService svc, CancellationToken ct) =>
        {
            try
            {
                var r = await svc.PairAsync(req, SessionAuthHandler.ClientIp(http), http.Request.Headers.UserAgent.ToString(), ct).ConfigureAwait(false);
                return Results.Ok(new { secret = r.Secret, name = r.Name, prefix = r.Prefix, scope = r.Scope, replaced = r.Replaced });
            }
            catch (ManagementPairDeniedException ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: ex.Status);
            }
        }).AllowAnonymous();

        group.MapGet("/me", (HttpContext http) =>
        {
            var scopes = http.User.FindAll(SessionAuthHandler.ScopeClaim).Select(c => c.Value).ToArray();
            return Results.Ok(new { name = http.User.Identity?.Name, scopes });
        }).RequireAuthorization(SessionAuthHandler.InventoryPolicy);
    }
}

/// <summary>Eşleştirme reddi (giriş hatası 401, yetkisiz hesap 403). İleti kullanıcı adının varlığını belli etmez.</summary>
public sealed class ManagementPairDeniedException(string message, int status) : Exception(message)
{
    public int Status { get; } = status;
}
