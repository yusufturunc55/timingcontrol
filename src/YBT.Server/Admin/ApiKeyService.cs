namespace Ybt.Server.Admin;

/// <summary>Yeni oluşturulan anahtar: <see cref="Secret"/> yalnızca bu yanıtta bir kez gösterilir, hiçbir yerde saklanmaz.</summary>
public sealed record CreatedApiKey(ApiKey Key, string Secret);

/// <summary>
/// Revizyon 58: YBT (Windows) entegrasyon anahtarları — ileride yarış kurulum sihirbazının merkezi envanteri okuması için hazırlık. Şimdilik tek
/// yetki kapsamı vardır: <see cref="InventoryReadScope"/> (yalnızca envanter anlık görüntüsünü okur; yazamaz, Web Admin'e giremez). Anahtar
/// <c>ybt_</c> önekli 256 bit rastgele değerdir; veritabanında yalnızca SHA-256 özeti ve ilk 12 karakteri (tanıma için) saklanır.
/// </summary>
public sealed class ApiKeyService(IAdminStore store, TimeProvider time)
{
    public const string InventoryReadScope = "inventory:read";

    /// <summary>Revizyon 71: YBT.exe'nin yarış aktarması / kendi reader durumunu bildirmesi. Etkinleştirme ve atama YALNIZCA Web Admin'de.</summary>
    public const string RacesWriteScope = "races:write";

    /// <summary>Revizyon 73: yarış gönderme + saha görevlerini yayımlama + dağıtım durumunu okuma. Mevcut anahtarlara EKLENMEZ; envanter okuyamaz.</summary>
    public const string RacesPublishScope = "races:publish";
    public const string KeyPrefix = "ybt_";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public Task<IReadOnlyList<ApiKey>> ListAsync(CancellationToken ct) => store.ListApiKeysAsync(ct);

    public async Task<CreatedApiKey> CreateAsync(Actor actor, string? name, CancellationToken ct, bool allowRaces = false, bool publishOnly = false)
    {
        AuthService.RequireAdmin(actor);
        string n = AuthService.Clean(name, 64, "Anahtar adı");
        if (n.Length == 0) throw new AdminValidationException("Anahtar adı boş olamaz (ör. \"Ana makine YBT\").");
        string secret = KeyPrefix + Tokens.New();
        var now = Now;
        var key = new ApiKey(0, n, secret[..12], Tokens.Sha256(secret), publishOnly ? RacesPublishScope : allowRaces ? InventoryReadScope + " " + RacesWriteScope : InventoryReadScope, now, actor.UserName, null, null);
        var created = await store.CreateApiKeyAsync(key, new AuditEntry(0, now, actor.UserName, "anahtar-olusturuldu", n,
            $"Kapsam: {key.Scope}; önek {key.Prefix}…", actor.ClientIp, true), ct).ConfigureAwait(false);
        return new CreatedApiKey(created, secret);
    }

    public async Task RevokeAsync(Actor actor, long id, CancellationToken ct)
    {
        AuthService.RequireAdmin(actor);
        var key = (await store.ListApiKeysAsync(ct).ConfigureAwait(false)).FirstOrDefault(k => k.Id == id) ?? throw new StoreNotFoundException("Anahtar bulunamadı.");
        var now = Now;
        await store.RevokeApiKeyAsync(id, now, new AuditEntry(0, now, actor.UserName, "anahtar-iptal", key.Name, $"Önek {key.Prefix}… iptal edildi.", actor.ClientIp, true), ct).ConfigureAwait(false);
    }

    /// <summary>Bearer anahtarını doğrular (iptal edilmemiş, kapsamı uygun). Kullanım zamanı en çok dakikada bir yazılır.</summary>
    public async Task<ApiKey?> ValidateAsync(string? secret, string? scope, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(secret) || !secret.StartsWith(KeyPrefix, StringComparison.Ordinal) || secret.Length > 128) return null;
        var key = await store.FindApiKeyAsync(Tokens.Sha256(secret), ct).ConfigureAwait(false);
        if (key is null || key.RevokedUtc is not null || (scope is not null && !key.Scope.Split(' ').Contains(scope, StringComparer.Ordinal))) return null;
        var now = Now;
        if (key.LastUsedUtc is null || now - key.LastUsedUtc.Value >= TimeSpan.FromMinutes(1)) await store.TouchApiKeyAsync(key.Id, now, ct).ConfigureAwait(false);
        return key;
    }
}
