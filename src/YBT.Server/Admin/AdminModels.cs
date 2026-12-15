namespace Ybt.Server.Admin;

/// <summary>Revizyon 58: Web Admin kullanıcı rolü. Yönetici her işlemi yapar; İzleyici yalnızca okur.</summary>
public enum UserRole
{
    Viewer = 0,
    Admin = 1,
}

/// <summary>Revizyon 58: Web Admin kullanıcısı. Parola yalnızca <see cref="PasswordHash"/> (PBKDF2) olarak tutulur.</summary>
public sealed record AdminUser(
    long Id,
    string UserName,
    string DisplayName,
    UserRole Role,
    string PasswordHash,
    bool Enabled,
    int FailedLogins,
    DateTime? LockedUntilUtc,
    bool MustChangePassword,
    DateTime CreatedUtc,
    string CreatedBy,
    DateTime? LastLoginUtc,
    DateTime PasswordChangedUtc);

/// <summary>Revizyon 58: sunucu tarafı oturum. Tarayıcıdaki çerez rastgele belirteçtir; veritabanında yalnızca SHA-256 özeti (<see cref="TokenHash"/>) saklanır.</summary>
public sealed record SessionRecord(
    string TokenHash,
    long UserId,
    DateTime CreatedUtc,
    DateTime LastSeenUtc,
    DateTime ExpiresUtc,
    DateTime? RevokedUtc,
    string ClientIp,
    string UserAgent);

/// <summary>Revizyon 58: işlem kaydı (kim, ne zaman, ne yaptı). Kayıtlar silinmez / değiştirilmez.</summary>
public sealed record AuditEntry(
    long Id,
    DateTime AtUtc,
    string UserName,
    string Action,
    string Target,
    string Detail,
    string ClientIp,
    bool Success);

/// <summary>
/// Revizyon 58: reader'ın bağlantı yöntemi. <see cref="Unset"/> = henüz tanımlanmadı (başlangıç kayıtları; değer uydurulmaz). Diğerleri ileride desteklenecek
/// yolların kaydıdır; bu revizyonda hiçbiri bağlantı kurmaz.
/// </summary>
public enum ConnectionMethod
{
    Unset = 0,
    /// <summary>Ana makineye doğrudan Ethernet.</summary>
    DirectEthernet = 1,
    /// <summary>Saha bilgisayarı üzerinden (bilgisayar seçimi zorunlu).</summary>
    FieldComputer = 2,
    /// <summary>SIM kartlı router ve VPN üzerinden.</summary>
    SimVpn = 3,
}

/// <summary>
/// Revizyon 58: cihazın bağlantı durumu. Bu revizyonda cihazlardan durum bildiren bir bileşen (YBT Agent) YOKTUR; bütün kayıtlar
/// <see cref="Unknown"/> kalır. Doğrulanmamış bağlantı "bağlı" gösterilmez.
/// </summary>
public enum DeviceState
{
    Unknown = 0,
    Online = 1,
    Offline = 2,
}

/// <summary>Revizyon 58: reader saat eşitleme durumu. Bildiren bileşen olmadığından <see cref="Unknown"/> (doğrulanmadı).</summary>
public enum ClockSyncState
{
    Unknown = 0,
    Verified = 1,
    OutOfTolerance = 2,
}

/// <summary>Revizyon 58: merkezi envanterdeki bilgisayar. <paramref name="Address"/> boş = henüz girilmedi (sahte değer üretilmez).</summary>
public sealed record Computer(
    long Id,
    string Name,
    string DeviceUid,
    string Address,
    string Description,
    bool Enabled,
    DeviceState State,
    DateTime? LastSeenUtc,
    int RowVersion,
    DateTime CreatedUtc,
    DateTime UpdatedUtc);

/// <summary>Revizyon 58: merkezi envanterdeki reader. IP / port boş = henüz girilmedi. <paramref name="ComputerId"/> null = bilgisayara atanmadı.</summary>
public sealed record Reader(
    long Id,
    string Name,
    string DeviceUid,
    string Ip,
    int? TcpPort,
    long? ComputerId,
    ConnectionMethod Method,
    DeviceState State,
    ClockSyncState ClockSync,
    DateTime? LastSeenUtc,
    string Description,
    bool Enabled,
    int RowVersion,
    DateTime CreatedUtc,
    DateTime UpdatedUtc)
{
    /// <summary>
    /// Revizyon 98: IPICO kontrol (saat) portu — saat okuma, NTP eşitleme ve cihaz komutları. <see cref="TcpPort"/> HAM CHIP VERİ portudur
    /// (boş = IPICO varsayılanı 10000). İkisi aynı olamaz.
    /// </summary>
    public int ControlPort { get; init; } = InventoryService.IpicoControlPort;

    /// <summary>Revizyon 98: chip okumasının bağlandığı veri portu (boş kayıt = IPICO varsayılanı).</summary>
    public int DataPort => TcpPort ?? InventoryService.IpicoDataPort;
}

/// <summary>
/// Revizyon 58: YBT (Windows) entegrasyon anahtarı. Anahtarın kendisi yalnızca oluşturulduğunda bir kez gösterilir; veritabanında SHA-256 özeti
/// (<see cref="KeyHash"/>) ve tanıma için ilk karakterleri (<see cref="Prefix"/>) saklanır.
/// </summary>
public sealed record ApiKey(
    long Id,
    string Name,
    string Prefix,
    string KeyHash,
    string Scope,
    DateTime CreatedUtc,
    string CreatedBy,
    DateTime? LastUsedUtc,
    DateTime? RevokedUtc);

/// <summary>Revizyon 58: veritabanı şemasının (migration) durumu.</summary>
public enum SchemaState
{
    /// <summary>Henüz denetlenmedi (veritabanına bağlanılmadı).</summary>
    Unknown,
    /// <summary>Bütün migration'lar uygulandı.</summary>
    Current,
    /// <summary>Veritabanında bu sürümün bilmediği daha yeni migration var (eski sürüme geri dönüldü). Ek tablolar kullanılmaz, silinmez.</summary>
    Newer,
    /// <summary>Migration uygulanamadı (yetki, bağlantı, checksum uyuşmazlığı) — Web Admin verisi kullanılamaz.</summary>
    Failed,
    /// <summary>Veritabanı yapılandırılmadı.</summary>
    NotConfigured,
}

/// <summary>Revizyon 58: şema durumu (yanıtta parola / bağlantı metni yoktur).</summary>
public sealed record SchemaStatus(SchemaState State, int AppliedVersion, int LatestVersion, string Message, DateTime CheckedUtc)
{
    public bool Usable => State is SchemaState.Current or SchemaState.Newer;
}

/// <summary>Kayıt bulunamadı.</summary>
public sealed class StoreNotFoundException(string message) : Exception(message);

/// <summary>Kayıt başka bir kullanıcı tarafından değiştirildi (sürüm uyuşmazlığı). Sayfa yenilenip yeniden denenmeli.</summary>
public sealed class StoreConflictException(string message) : Exception(message);

/// <summary>Benzersiz olması gereken alan zaten kullanılıyor.</summary>
public sealed class StoreDuplicateException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}

/// <summary>Veritabanı kullanılamıyor (yapılandırılmadı, ulaşılamıyor ya da şema uygulanamadı).</summary>
public sealed class StoreUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>İş kuralı ihlali (doğrulama hatası). Mesaj kullanıcıya gösterilir.</summary>
public sealed class AdminValidationException(string message) : Exception(message);

/// <summary>
/// Revizyon 70: tek kullanımlık cihaz eşleştirme kodu. Kodun kendisi saklanmaz; yalnızca PBKDF2 özeti (<see cref="CodeHash"/>). Kod yalnızca
/// <see cref="ComputerId"/> bilgisayar kaydı için geçerlidir; kullanılınca (<see cref="UsedUtc"/>), süresi dolunca ya da aynı bilgisayar için yeni kod
/// üretilince / eşleştirme kaldırılınca (<see cref="RevokedUtc"/>) geçersizdir.
/// </summary>
public sealed record PairingCode(long Id, long ComputerId, string CodeHash, DateTime CreatedUtc, DateTime ExpiresUtc, DateTime? UsedUtc, DateTime? RevokedUtc, string CreatedBy)
{
    public bool IsActive(DateTime nowUtc) => UsedUtc is null && RevokedUtc is null && ExpiresUtc > nowUtc;
}

/// <summary>
/// Revizyon 70: eşleştirilmiş cihazın (YBT Agent) kimlik bilgisi. Anahtarın kendisi yalnızca eşleştirme yanıtında bir kez Agent'a verilir; burada
/// SHA-256 özeti (<see cref="KeyHash"/>) ve tanıma için ilk karakterleri (<see cref="KeyPrefix"/>) saklanır. Bilgisayar başına ve Agent başına en çok
/// bir etkin kayıt. Cihaz kimliği IP adresinden bağımsızdır (<see cref="LastIp"/> yalnızca bilgi).
/// </summary>
public sealed record DeviceCredential(long Id, long ComputerId, string AgentId, string KeyPrefix, string KeyHash, DateTime CreatedUtc, DateTime? RevokedUtc,
    DateTime? LastHeartbeatUtc, string MachineName, string LocalIps, string AgentVersion, string OsVersion, string LastIp);

/// <summary>Revizyon 70: Agent'ın eşleştirme / heartbeat isteğinde bildirdiği bilgiler (gizli değer yok).</summary>
public sealed record DeviceReport(string AgentId, string MachineName, string LocalIps, string AgentVersion, string OsVersion, string RemoteIp);
