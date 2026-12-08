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
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, AuthService auth, ApiKeyService keys)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "YbtOturum";
    public const string CookieName = "ybt_oturum";
    public const string KindClaim = "ybt:tur";
    public const string SessionClaim = "ybt:oturum";
    public const string MustChangeClaim = "ybt:parola-degismeli";
    public const string ScopeClaim = "ybt:kapsam";
    private const string DatabaseProblemKey = "ybt:veritabani-sorunu";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        try
        {
            string header = Request.Headers.Authorization.ToString();
            if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                var key = await keys.ValidateAsync(header["Bearer ".Length..].Trim(), ApiKeyService.InventoryReadScope, Context.RequestAborted).ConfigureAwait(false);
                if (key is null) return AuthenticateResult.Fail("Geçersiz anahtar.");
                var identity = new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.Name, "anahtar:" + key.Name),
                    new Claim(KindClaim, "anahtar"),
                    new Claim(ScopeClaim, key.Scope),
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

    public static void AddPolicies(Microsoft.AspNetCore.Authorization.AuthorizationOptions o)
    {
        o.AddPolicy(SessionPolicy, p => p.RequireAuthenticatedUser().RequireClaim(KindClaim, "oturum"));
        o.AddPolicy(ReadPolicy, p => p.RequireAuthenticatedUser().RequireClaim(KindClaim, "oturum").RequireClaim(MustChangeClaim, "0"));
        o.AddPolicy(AdminPolicy, p => p.RequireAuthenticatedUser().RequireClaim(KindClaim, "oturum").RequireClaim(MustChangeClaim, "0").RequireRole("admin"));
        o.AddPolicy(InventoryPolicy, p => p.RequireAuthenticatedUser().RequireAssertion(c =>
            (c.User.HasClaim(KindClaim, "oturum") && c.User.HasClaim(MustChangeClaim, "0"))
            || (c.User.HasClaim(KindClaim, "anahtar") && c.User.HasClaim(ScopeClaim, ApiKeyService.InventoryReadScope))));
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
