namespace Ybt.Server.Admin;

/// <summary>İşlemi yapan (işlem kaydına yazılır).</summary>
public sealed record Actor(string UserName, long? UserId, UserRole Role, string ClientIp)
{
    /// <summary>Sunucu konsolundan (yonetici-olustur.sh) yapılan işlem.</summary>
    public static Actor ServerConsole => new("sunucu-konsolu", null, UserRole.Admin, "yerel");
}

/// <summary>Revizyon 58: oturum ve kilit süreleri.</summary>
public sealed record AuthOptions
{
    /// <summary>Hareketsiz kalan oturum bu süre sonunda kapanır.</summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(60);
    /// <summary>Oturum en çok bu kadar açık kalır.</summary>
    public TimeSpan AbsoluteTimeout { get; init; } = TimeSpan.FromHours(12);
    /// <summary>Art arda bu kadar hatalı parola → hesap geçici kilit.</summary>
    public int MaxFailedLogins { get; init; } = 5;
    public TimeSpan LockoutDuration { get; init; } = TimeSpan.FromMinutes(15);
    /// <summary>Oturumun son görülme zamanı en çok bu sıklıkta yazılır.</summary>
    public TimeSpan TouchInterval { get; init; } = TimeSpan.FromMinutes(1);
}

/// <summary>Giriş sonucu. Başarısızsa <see cref="Error"/> genel bir metindir (kullanıcı adının var olup olmadığını belli etmez).</summary>
public sealed record LoginResult(bool Success, string? Token, AdminUser? User, string? Error);

/// <summary>Doğrulanmış oturum.</summary>
public sealed record SessionPrincipal(AdminUser User, SessionRecord Session);

/// <summary>
/// Revizyon 58: Web Admin kimlik doğrulaması ve kullanıcı yönetimi.
/// <list type="bullet">
/// <item>Varsayılan / sabit yönetici YOKTUR. İlk yönetici yalnızca sunucu konsolundan (<see cref="CreateAdminFromConsoleAsync"/>; deploy/yonetici-olustur.sh) oluşturulur.</item>
/// <item>Parolalar <see cref="PasswordHasher"/> (PBKDF2-SHA256) özetiyle saklanır; açık parola günlüğe / işlem kaydına yazılmaz.</item>
/// <item>Art arda <see cref="AuthOptions.MaxFailedLogins"/> hatalı giriş → <see cref="AuthOptions.LockoutDuration"/> kilit.</item>
/// <item>Oturum = rastgele belirteç (çerez), veritabanında SHA-256 özeti; hareketsizlik ve mutlak süre sınırı, çıkışta / parola değişiminde / kullanıcı devre dışı bırakılınca kapanır.</item>
/// <item>Son etkin yönetici devre dışı bırakılamaz / rolü düşürülemez; kullanıcı kendini devre dışı bırakamaz.</item>
/// </list>
/// </summary>
public sealed class AuthService(IAdminStore store, PasswordHasher hasher, TimeProvider time, AuthOptions options, ILogger<AuthService> log)
{
    public const string GenericLoginError = "Kullanıcı adı veya parola hatalı ya da hesap geçici olarak kilitli.";

    public AuthOptions Options => options;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private static AuditEntry Audit(Actor actor, string action, string target, string detail, bool success = true, DateTime? at = null) =>
        new(0, at ?? DateTime.UtcNow, actor.UserName, action, target, detail, actor.ClientIp, success);

    // ===================================================================== giriş / oturum

    public async Task<LoginResult> LoginAsync(string? userName, string? password, string clientIp, string userAgent, CancellationToken ct)
    {
        string name = (userName ?? "").Trim();
        password ??= "";
        var now = Now;
        var user = name.Length is > 0 and <= 64 ? await store.FindUserAsync(name, ct).ConfigureAwait(false) : null;
        if (user is null)
        {
            // Kullanıcı yokken de özet hesaplanır (yanıt süresi kullanıcı adını belli etmez).
            PasswordHasher.Verify(password, hasher.DummyHash);
            await store.AddAuditAsync(new AuditEntry(0, now, Clip(name, 64), "giris-basarisiz", "", "Bilinmeyen kullanıcı adı.", clientIp, false), ct).ConfigureAwait(false);
            return new LoginResult(false, null, null, GenericLoginError);
        }
        if (user.LockedUntilUtc is { } locked && locked > now)
        {
            await store.AddAuditAsync(Audit(new Actor(user.UserName, user.Id, user.Role, clientIp), "giris-basarisiz", user.UserName,
                $"Hesap kilitli ({locked:yyyy-MM-dd HH:mm} UTC'ye kadar).", false, now), ct).ConfigureAwait(false);
            return new LoginResult(false, null, null, GenericLoginError);
        }
        bool ok = PasswordHasher.Verify(password, user.PasswordHash);
        var actor = new Actor(user.UserName, user.Id, user.Role, clientIp);
        if (!ok || !user.Enabled)
        {
            int failed = ok ? user.FailedLogins : user.FailedLogins + 1;
            DateTime? lockUntil = failed >= options.MaxFailedLogins ? now + options.LockoutDuration : null;
            string detail = !user.Enabled ? "Kullanıcı devre dışı." : lockUntil is null ? $"Hatalı parola ({failed}. deneme)." : $"Hatalı parola ({failed}. deneme); hesap {options.LockoutDuration.TotalMinutes:0} dakika kilitlendi.";
            await store.UpdateUserAsync(user with { FailedLogins = lockUntil is null ? failed : 0, LockedUntilUtc = lockUntil ?? user.LockedUntilUtc },
                Audit(actor, "giris-basarisiz", user.UserName, detail, false, now), ct).ConfigureAwait(false);
            if (lockUntil is not null) log.LogWarning("Web Admin: {User} hesabı art arda hatalı parola nedeniyle kilitlendi ({Ip}).", user.UserName, clientIp);
            return new LoginResult(false, null, null, GenericLoginError);
        }

        string token = Tokens.New();
        var session = new SessionRecord(Tokens.Sha256(token), user.Id, now, now, now + options.AbsoluteTimeout, null, Clip(clientIp, 64), Clip(userAgent, 256));
        await store.CreateSessionAsync(session, ct).ConfigureAwait(false);
        var updated = user with { FailedLogins = 0, LockedUntilUtc = null, LastLoginUtc = now };
        await store.UpdateUserAsync(updated, Audit(actor, "giris", user.UserName, "Oturum açıldı.", true, now), ct).ConfigureAwait(false);
        log.LogInformation("Web Admin: {User} oturum açtı ({Ip}).", user.UserName, clientIp);
        return new LoginResult(true, token, updated, null);
    }

    /// <summary>Çerezdeki belirteci doğrular: kapatılmamış, süresi dolmamış, hareketsizlik sınırı aşılmamış ve kullanıcı etkin. Değilse null.</summary>
    public async Task<SessionPrincipal?> ValidateAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 128) return null;
        string hash = Tokens.Sha256(token);
        var session = await store.FindSessionAsync(hash, ct).ConfigureAwait(false);
        var now = Now;
        if (session is null || session.RevokedUtc is not null || session.ExpiresUtc <= now || now - session.LastSeenUtc > options.IdleTimeout) return null;
        var user = await store.GetUserAsync(session.UserId, ct).ConfigureAwait(false);
        if (user is null || !user.Enabled) return null;
        if (now - session.LastSeenUtc >= options.TouchInterval)
        {
            await store.TouchSessionAsync(hash, now, ct).ConfigureAwait(false);
            session = session with { LastSeenUtc = now };
        }
        return new SessionPrincipal(user, session);
    }

    public async Task LogoutAsync(SessionPrincipal principal, string clientIp, CancellationToken ct)
    {
        await store.RevokeSessionAsync(principal.Session.TokenHash, Now, ct).ConfigureAwait(false);
        await store.AddAuditAsync(Audit(new Actor(principal.User.UserName, principal.User.Id, principal.User.Role, clientIp), "cikis", principal.User.UserName, "Oturum kapatıldı.", true, Now), ct).ConfigureAwait(false);
    }

    /// <summary>Kendi parolasını değiştirir (mevcut parola zorunlu). Diğer oturumlar kapanır, bu oturum açık kalır.</summary>
    public async Task ChangeOwnPasswordAsync(SessionPrincipal principal, string? current, string? newPassword, string clientIp, CancellationToken ct)
    {
        var user = await store.GetUserAsync(principal.User.Id, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Kullanıcı bulunamadı.");
        if (!PasswordHasher.Verify(current ?? "", user.PasswordHash)) throw new AdminValidationException("Mevcut parola hatalı.");
        if (PasswordHasher.Problem(newPassword, user.UserName) is { } problem) throw new AdminValidationException(problem);
        if (PasswordHasher.Verify(newPassword!, user.PasswordHash)) throw new AdminValidationException("Yeni parola eskisiyle aynı olamaz.");
        var now = Now;
        await store.UpdateUserAsync(user with { PasswordHash = hasher.Hash(newPassword!), MustChangePassword = false, PasswordChangedUtc = now },
            Audit(new Actor(user.UserName, user.Id, user.Role, clientIp), "parola-degisti", user.UserName, "Kullanıcı kendi parolasını değiştirdi; diğer oturumlar kapatıldı.", true, now), ct).ConfigureAwait(false);
        await store.RevokeUserSessionsAsync(user.Id, now, principal.Session.TokenHash, ct).ConfigureAwait(false);
    }

    // ===================================================================== kullanıcı yönetimi

    public static string? UserNameProblem(string? name)
    {
        string n = (name ?? "").Trim();
        if (n.Length is < 3 or > 64) return "Kullanıcı adı 3–64 karakter olmalı.";
        if (!n.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '-')) return "Kullanıcı adında yalnızca İngilizce harf, rakam, nokta, alt çizgi ve tire kullanılabilir.";
        return null;
    }

    /// <summary>Yönetici yeni kullanıcı ekler. Başlangıç parolasını yönetici belirler; kullanıcı ilk girişte değiştirmek zorundadır.</summary>
    public async Task<AdminUser> CreateUserAsync(Actor actor, string? userName, string? displayName, UserRole role, string? password, CancellationToken ct)
    {
        RequireAdmin(actor);
        string name = (userName ?? "").Trim();
        if (UserNameProblem(name) is { } np) throw new AdminValidationException(np);
        if (PasswordHasher.Problem(password, name) is { } pp) throw new AdminValidationException(pp);
        string display = Clean(displayName, 100, "Görünen ad");
        var now = Now;
        var user = new AdminUser(0, name, display, role, hasher.Hash(password!), true, 0, null, MustChangePassword: true, now, actor.UserName, null, now);
        return await store.CreateUserAsync(user, Audit(actor, "kullanici-eklendi", name, $"Rol: {AdminCodes.RoleName(role)}; ilk girişte parola değişimi zorunlu.", true, now), ct).ConfigureAwait(false);
    }

    /// <summary>Görünen ad, rol ve etkinlik. Kendini devre dışı bırakma ve son etkin yöneticiyi kaybetme engellenir. Devre dışı → oturumları kapanır.</summary>
    public async Task<AdminUser> UpdateUserAsync(Actor actor, long id, string? displayName, UserRole role, bool enabled, CancellationToken ct)
    {
        RequireAdmin(actor);
        var user = await store.GetUserAsync(id, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Kullanıcı bulunamadı.");
        if (actor.UserId == id && !enabled) throw new AdminValidationException("Kendi hesabınızı devre dışı bırakamazsınız.");
        if (actor.UserId == id && role != UserRole.Admin) throw new AdminValidationException("Kendi yönetici rolünüzü kaldıramazsınız.");
        bool losesAdmin = user.Role == UserRole.Admin && user.Enabled && (role != UserRole.Admin || !enabled);
        if (losesAdmin)
        {
            var users = await store.ListUsersAsync(ct).ConfigureAwait(false);
            if (users.Count(u => u.Role == UserRole.Admin && u.Enabled && u.Id != id) == 0) throw new AdminValidationException("Son etkin yönetici devre dışı bırakılamaz ya da rolü değiştirilemez.");
        }
        string display = Clean(displayName, 100, "Görünen ad");
        var changes = new List<string>();
        if (display != user.DisplayName) changes.Add($"Görünen ad: '{user.DisplayName}' → '{display}'");
        if (role != user.Role) changes.Add($"Rol: {AdminCodes.RoleName(user.Role)} → {AdminCodes.RoleName(role)}");
        if (enabled != user.Enabled) changes.Add(enabled ? "Etkinleştirildi" : "Devre dışı bırakıldı");
        if (changes.Count == 0) return user;
        var now = Now;
        var updated = user with { DisplayName = display, Role = role, Enabled = enabled };
        await store.UpdateUserAsync(updated, Audit(actor, "kullanici-guncellendi", user.UserName, string.Join("; ", changes), true, now), ct).ConfigureAwait(false);
        if (!enabled || role != user.Role) await store.RevokeUserSessionsAsync(id, now, null, ct).ConfigureAwait(false);
        return updated;
    }

    /// <summary>Yönetici başka bir kullanıcının parolasını sıfırlar: kilit kalkar, oturumlar kapanır, ilk girişte değişim zorunlu.</summary>
    public async Task ResetPasswordAsync(Actor actor, long id, string? password, CancellationToken ct)
    {
        RequireAdmin(actor);
        var user = await store.GetUserAsync(id, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Kullanıcı bulunamadı.");
        if (actor.UserId == id) throw new AdminValidationException("Kendi parolanızı \"Parolamı Değiştir\" ile değiştirin.");
        if (PasswordHasher.Problem(password, user.UserName) is { } pp) throw new AdminValidationException(pp);
        var now = Now;
        await store.UpdateUserAsync(user with { PasswordHash = hasher.Hash(password!), MustChangePassword = true, FailedLogins = 0, LockedUntilUtc = null, PasswordChangedUtc = now },
            Audit(actor, "parola-sifirlandi", user.UserName, "Yönetici parolayı sıfırladı; oturumlar kapatıldı, ilk girişte değişim zorunlu.", true, now), ct).ConfigureAwait(false);
        await store.RevokeUserSessionsAsync(id, now, null, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Sunucu konsolundan yönetici oluşturur (deploy/yonetici-olustur.sh; parola sunucu terminalinde gizli girilir). Aynı ad varsa hata.
    /// Web arayüzünde "ilk kullanıcı" oluşturma yoktur.
    /// </summary>
    public async Task<AdminUser> CreateAdminFromConsoleAsync(string? userName, string? password, CancellationToken ct)
    {
        string name = (userName ?? "").Trim();
        if (UserNameProblem(name) is { } np) throw new AdminValidationException(np);
        if (PasswordHasher.Problem(password, name) is { } pp) throw new AdminValidationException(pp);
        if (await store.FindUserAsync(name, ct).ConfigureAwait(false) is not null) throw new AdminValidationException($"\"{name}\" kullanıcısı zaten var. Parolasını sıfırlamak için --parola-sifirla kullanın.");
        var now = Now;
        var user = new AdminUser(0, name, name, UserRole.Admin, hasher.Hash(password!), true, 0, null, false, now, Actor.ServerConsole.UserName, null, now);
        var created = await store.CreateUserAsync(user, Audit(Actor.ServerConsole, "yonetici-olusturuldu", name, "Sunucu konsolundan yönetici oluşturuldu.", true, now), ct).ConfigureAwait(false);
        log.LogInformation("Web Admin: sunucu konsolundan yönetici oluşturuldu: {User}", name);
        return created;
    }

    /// <summary>Sunucu konsolundan parola sıfırlama (erişimi kaybeden yönetici için): kilit kalkar, hesap etkinleşir, oturumlar kapanır.</summary>
    public async Task ResetPasswordFromConsoleAsync(string? userName, string? password, CancellationToken ct)
    {
        string name = (userName ?? "").Trim();
        var user = await store.FindUserAsync(name, ct).ConfigureAwait(false) ?? throw new AdminValidationException($"\"{name}\" kullanıcısı yok.");
        if (PasswordHasher.Problem(password, user.UserName) is { } pp) throw new AdminValidationException(pp);
        var now = Now;
        await store.UpdateUserAsync(user with { PasswordHash = hasher.Hash(password!), Enabled = true, FailedLogins = 0, LockedUntilUtc = null, MustChangePassword = false, PasswordChangedUtc = now },
            Audit(Actor.ServerConsole, "parola-sifirlandi", user.UserName, "Sunucu konsolundan parola sıfırlandı; hesap etkin, oturumlar kapatıldı.", true, now), ct).ConfigureAwait(false);
        await store.RevokeUserSessionsAsync(user.Id, now, null, ct).ConfigureAwait(false);
    }

    internal static void RequireAdmin(Actor actor)
    {
        if (actor.Role != UserRole.Admin) throw new UnauthorizedAccessException("Bu işlem için yönetici yetkisi gerekir.");
    }

    /// <summary>Metni kırpar, denetim karakterlerini reddeder.</summary>
    internal static string Clean(string? value, int max, string label)
    {
        string v = (value ?? "").Trim();
        if (v.Length > max) throw new AdminValidationException($"{label} en çok {max} karakter olabilir.");
        if (v.Any(char.IsControl)) throw new AdminValidationException($"{label} denetim karakteri içeremez.");
        return v;
    }

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..max];
}
