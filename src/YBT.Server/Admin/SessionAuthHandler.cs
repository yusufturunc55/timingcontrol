using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Ybt.Server.Admin;

/// <summary>
/// Revizyon 58: Web Admin kimlik doğrulama şeması. İki yol:
/// <list type="bullet">
/// <item>Tarayıcı: <see cref="CookieName"/> çerezindeki oturum belirteci (<see cref="AuthService.ValidateAsync"/>). Çerez HttpOnly, SameSite=Strict.</item>
/// <item>YBT entegrasyonu: <c>Authorization: Bearer ybt_…</c> anahtarı — yalnızca <see cref="ApiKeyService.InventoryReadScope"/> kapsamı (Web Admin'e giremez).</item>
/// </list>
/// Yanıtlar JSON'dur (401 oturum gerekli, 403 yetki yok, 503 veritabanı kullanılamıyor).
/// </summary>
public sealed class SessionAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, AuthService auth, ApiKeyService keys, DeviceService devices)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "YbtOturum";
    public const string CookieName = "ybt_oturum";
    public const string KindClaim = "ybt:tur";
    public const string SessionClaim = "ybt:oturum";
    public const string MustChangeClaim = "ybt:parola-degismeli";
    public const string ScopeClaim = "ybt:kapsam";
    private const string DatabaseProblemKey = "ybt:veritabani-sorunu";
    public const string CredentialClaim = "ybt:cihaz-kimlik";
    private const string DeviceProblemKey = "ybt:cihaz-sorunu";
    private const string CredentialItem = "ybt:cihaz";

    /// <summary>Revizyon 70: cihaz isteğinin doğrulanmış kimlik bilgisi (yalnızca DevicePolicy uç noktalarında).</summary>
    public static DeviceCredential? CredentialOf(HttpContext context) => context.Items[CredentialItem] as DeviceCredential;

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        try
        {
            string header = Request.Headers.Authorization.ToString();
            if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                && header["Bearer ".Length..].Trim().StartsWith(DeviceService.KeyPrefix, StringComparison.Ordinal))
            {
                // Revizyon 70: cihaz (YBT Agent) anahtarı — yalnızca /api/v1/device uç noktaları (DevicePolicy); Web Admin / envantere giremez.
                var cred = await devices.AuthenticateAsync(header["Bearer ".Length..].Trim(), Context.RequestAborted).ConfigureAwait(false);
                if (cred is null)
                {
                    Context.Items[DeviceProblemKey] = true;
                    return AuthenticateResult.Fail("Cihaz anahtarı geçersiz ya da eşleştirme iptal edildi.");
                }
                var device = new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.Name, "cihaz:" + cred.AgentId),
                    new Claim(KindClaim, "cihaz"),
                    new Claim(CredentialClaim, cred.Id.ToString(CultureInfo.InvariantCulture)),
                ], SchemeName);
                Context.Items[CredentialItem] = cred;
                return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(device), SchemeName));
            }
            if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                var key = await keys.ValidateAsync(header["Bearer ".Length..].Trim(), scope: null, Context.RequestAborted).ConfigureAwait(false);
                if (key is null) return AuthenticateResult.Fail("Geçersiz anahtar.");
                var identity = new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.Name, "anahtar:" + key.Name),
                    new Claim(KindClaim, "anahtar"),
                    .. key.Scope.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(s => new Claim(ScopeClaim, s)),
                ], SchemeName);
                return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
            }
            if (!Request.Cookies.TryGetValue(CookieName, out var token)) return AuthenticateResult.NoResult();
            var principal = await auth.ValidateAsync(token, Context.RequestAborted).ConfigureAwait(false);
            if (principal is null) return AuthenticateResult.Fail("Oturum geçersiz ya da süresi doldu.");
            var user = principal.User;
            var claims = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.Name, user.UserName),
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString(CultureInfo.InvariantCulture)),
                new Claim(ClaimTypes.Role, AdminCodes.Code(user.Role)),
                new Claim(KindClaim, "oturum"),
                new Claim(SessionClaim, principal.Session.TokenHash),
                new Claim(MustChangeClaim, user.MustChangePassword ? "1" : "0"),
            ], SchemeName);
            return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(claims), SchemeName));
        }
        catch (StoreUnavailableException ex)
        {
            Context.Items[DatabaseProblemKey] = ex.Message;
            return AuthenticateResult.NoResult();
        }
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (Context.Items[DatabaseProblemKey] is string problem)
        {
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await Response.WriteAsJsonAsync(new { error = "Veritabanı kullanılamıyor: " + problem }).ConfigureAwait(false);
            return;
        }
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        if (Context.Items[DeviceProblemKey] is true)
        {
            // Agent bu yanıtı "eşleştirme geçersiz" olarak işler (yeniden kod ister).
            await Response.WriteAsJsonAsync(new { error = "Cihaz eşleştirmesi geçersiz ya da iptal edildi. Web Admin'den yeni eşleştirme kodu alın.", code = "device-revoked" }).ConfigureAwait(false);
            return;
        }
        await Response.WriteAsJsonAsync(new { error = "Oturum açmanız gerekiyor." }).ConfigureAwait(false);
    }

    protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        bool mustChange = Context.User.HasClaim(MustChangeClaim, "1");
        await Response.WriteAsJsonAsync(new { error = mustChange ? "Devam etmeden önce parolanızı değiştirmeniz gerekiyor." : "Bu işlem için yetkiniz yok." }).ConfigureAwait(false);
    }

    // ---- yetki kuralları

    public const string SessionPolicy = "Oturum";
    public const string ReadPolicy = "Okuma";
    public const string AdminPolicy = "Yonetici";
    public const string InventoryPolicy = "EnvanterOkuma";
    public const string DevicePolicy = "Cihaz";
    public const string RaceUploadPolicy = "YarisAktarma";
    /// <summary>Revizyon 73: yarış gönderme + görev yayımlama (yalnızca <c>races:publish</c> anahtarı).</summary>
    public const string RacePublishPolicy = "YarisYayimlama";
    public const string RaceStatusPolicy = "YarisDurumu";
    /// <summary>Resmi start / ana makine reader durumu bildirimi (iki yarış yetkisinden biri).</summary>
    public const string RaceReportPolicy = "YarisBildirimi";

    public static void AddPolicies(Microsoft.AspNetCore.Authorization.AuthorizationOptions o)
    {
        o.AddPolicy(SessionPolicy, p => p.RequireAuthenticatedUser().RequireClaim(KindClaim, "oturum"));
        o.AddPolicy(ReadPolicy, p => p.RequireAuthenticatedUser().RequireClaim(KindClaim, "oturum").RequireClaim(MustChangeClaim, "0"));
        o.AddPolicy(AdminPolicy, p => p.RequireAuthenticatedUser().RequireClaim(KindClaim, "oturum").RequireClaim(MustChangeClaim, "0").RequireRole("admin"));
        o.AddPolicy(InventoryPolicy, p => p.RequireAuthenticatedUser().RequireAssertion(c =>
            (c.User.HasClaim(KindClaim, "oturum") && c.User.HasClaim(MustChangeClaim, "0"))
            || (c.User.HasClaim(KindClaim, "anahtar") && c.User.HasClaim(ScopeClaim, ApiKeyService.InventoryReadScope))));
        o.AddPolicy(RaceUploadPolicy, p => p.RequireAuthenticatedUser().RequireClaim(KindClaim, "anahtar").RequireClaim(ScopeClaim, ApiKeyService.RacesWriteScope));
        static bool HasRaceKey(ClaimsPrincipal u) => u.HasClaim(KindClaim, "anahtar")
            && (u.HasClaim(ScopeClaim, ApiKeyService.RacesPublishScope) || u.HasClaim(ScopeClaim, ApiKeyService.RacesWriteScope));
        o.AddPolicy(RacePublishPolicy, p => p.RequireAuthenticatedUser().RequireClaim(KindClaim, "anahtar").RequireClaim(ScopeClaim, ApiKeyService.RacesPublishScope));
        o.AddPolicy(RaceReportPolicy, p => p.RequireAuthenticatedUser().RequireAssertion(c => HasRaceKey(c.User)));
        o.AddPolicy(RaceStatusPolicy, p => p.RequireAuthenticatedUser().RequireAssertion(c =>
            (c.User.HasClaim(KindClaim, "oturum") && c.User.HasClaim(MustChangeClaim, "0")) || HasRaceKey(c.User)));
        o.AddPolicy(DevicePolicy, p => p.RequireAuthenticatedUser().RequireClaim(KindClaim, "cihaz"));
    }

    /// <summary>İstekteki kullanıcıdan işlem kaydı kimliği.</summary>
    public static Actor ActorOf(HttpContext context)
    {
        var u = context.User;
        long? id = long.TryParse(u.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None, CultureInfo.InvariantCulture, out long v) ? v : null;
        var role = u.IsInRole("admin") ? UserRole.Admin : UserRole.Viewer;
        return new Actor(u.Identity?.Name ?? "?", id, role, ClientIp(context));
    }

    public static string ClientIp(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "";
}
