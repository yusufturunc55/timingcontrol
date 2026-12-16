using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace Ybt.Server.Admin;

/// <summary>Revizyon 70: cihaz eşleştirme / heartbeat ayarları (<c>Ybt:Devices</c>).</summary>
public sealed class DeviceOptions
{
    /// <summary>Eşleştirme kodunun geçerlilik süresi (kullanıcı kuralı: 10 dakika).</summary>
    public TimeSpan CodeLifetime { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Son başarılı heartbeat'ten bu süre geçince cihaz çevrimdışı sayılır (kullanıcı kuralı: 30 sn).</summary>
    public TimeSpan OnlineWindow { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Agent'a bildirilen heartbeat aralığı (kullanıcı kuralı: 10 sn).</summary>
    public int HeartbeatSeconds { get; init; } = 10;

    /// <summary>
    /// Şifresiz HTTP ile cihaz isteği kabul edilsin mi. Varsayılan HAYIR (üretimde HTTPS zorunlu). Yalnızca yerel geliştirme / test
    /// yapılandırmasında (Docker <c>compose.yaml</c>) açıkça açılır ve o zaman da yalnızca döngü / özel ağ adresinden gelen isteğe izin verir.
    /// </summary>
    public bool AllowDevelopmentHttp { get; init; }

    /// <summary>Bir IP'den bu kadar başarısız deneme <see cref="FailureWindow"/> içinde olursa o IP kilitlenir.</summary>
    public int MaxFailuresPerAddress { get; init; } = 5;

    /// <summary>Bütün adreslerden toplam bu kadar başarısız deneme olursa eşleştirme geçici olarak kapanır (dağıtık deneme koruması).</summary>
    public int MaxFailuresTotal { get; init; } = 30;

    public TimeSpan FailureWindow { get; init; } = TimeSpan.FromMinutes(15);

    public static DeviceOptions From(IConfiguration config) => new()
    {
        AllowDevelopmentHttp = string.Equals(config["Ybt:Devices:AllowDevelopmentHttp"], "true", StringComparison.OrdinalIgnoreCase),
    };
}

/// <summary>Revizyon 70: bilgisayarın merkezi bağlantı durumu (Web Admin / YBT.exe renkleri: yeşil / kırmızı / gri).</summary>
public enum DeviceConnection
{
    /// <summary>Etkin cihaz kimlik bilgisi yok (gri).</summary>
    Unpaired = 0,
    /// <summary>Son başarılı heartbeat <see cref="DeviceOptions.OnlineWindow"/> içinde (yeşil).</summary>
    Online = 1,
    /// <summary>Eşleştirilmiş ama son heartbeat eski ya da hiç yok (kırmızı).</summary>
    Offline = 2,
}

/// <summary>Bilgisayarın eşleştirme / bağlantı görünümü. <see cref="CodeExpiresUtc"/> = etkin (kullanılmamış) kodun bitişi.</summary>
public sealed record DeviceLink(DeviceConnection Connection, DeviceCredential? Credential, DateTime? CodeExpiresUtc);

public sealed record CreatedPairingCode(string Code, DateTime ExpiresUtc, Computer Computer);

public sealed record PairingRequest(string? Code, string? AgentId, string? MachineName, string? AgentVersion, IReadOnlyList<string>? LocalIps, string? OsVersion);

public sealed record DeviceHello(string? AgentId, string? MachineName, string? AgentVersion, IReadOnlyList<string>? LocalIps, string? OsVersion,
    IReadOnlyList<ReaderStatusReport>? Readers = null, TaskAck? TaskAck = null, DeviceTransferReport? Transfer = null, DeviceHealthReport? Health = null,
    DevicePassedReport? Passed = null);

public sealed record PairingResult(string ComputerUid, string ComputerName, string AgentId, string DeviceKey, int HeartbeatSeconds);

/// <summary>Kod geçersiz / kullanılmış / süresi dolmuş: istemciye tek bir genel mesaj (hangisi olduğu tahmin ettirilmez).</summary>
public sealed class PairingRejectedException(string message) : Exception(message);

/// <summary>Çok fazla başarısız deneme (HTTP 429).</summary>
public sealed class PairingLockedException(string message) : Exception(message);

/// <summary>
/// Revizyon 70: güvenli cihaz eşleştirme ve canlı bilgisayar takibi.
/// <list type="bullet">
/// <item>Kod: Yönetici bir bilgisayar kaydı için üretir; 8 karakter (karışmayan harf / rakam, ~40 bit), 10 dk, tek kullanımlık, yalnızca o kayıt için.
/// Saklanan yalnızca PBKDF2 özeti; aynı bilgisayara yeni kod eskisini geçersiz kılar. Başarısız denemeler IP başına ve toplamda sınırlanır.</item>
/// <item>Anahtar: başarılı eşleştirmede cihaza özel 256 bit rastgele anahtar (<see cref="KeyPrefix"/>); yalnızca yanıtta bir kez, sunucuda SHA-256 özeti.
/// inventory:read anahtarı (<see cref="ApiKeyService"/>) cihaz kimliği OLARAK KULLANILAMAZ, cihaz anahtarı da envanter / Web Admin'e giremez.</item>
/// <item>Heartbeat: Agent anahtar + Agent ID ile bildirir; kimlik IP'den bağımsız (IP yalnızca bilgi). Çevrimiçi = son heartbeat ≤ 30 sn.</item>
/// <item>Eşleştirmeyi Kaldır: etkin anahtar ve kullanılmamış kodlar iptal edilir; cihazın sonraki isteği 401.</item>
/// </list>
/// Kod / anahtar hiçbir işlem kaydına ya da günlüğe yazılmaz (yalnızca anahtar öneki).
/// </summary>
public sealed class DeviceService(IAdminStore store, TimeProvider time, DeviceOptions options, RaceService races, RemoteCommandService commands,
    PassedAthleteService passed, ILogger<DeviceService> log)
{
    public const string KeyPrefix = "ybtd_";
    public const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    public const int CodeLength = 8;

    /// <summary>Kod özeti için PBKDF2 tekrar sayısı (kod 10 dk yaşar; veritabanı sızsa bile süre içinde kaba kuvvetle çözülmesin).</summary>
    public const int CodeHashIterations = 20_000;

    private static readonly PasswordHasher CodeHasher = new(CodeHashIterations);
    private readonly PairingLimiter _limiter = new(options, time);

    public DeviceOptions Options => options;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    // ===================================================================== Web Admin

    public async Task<CreatedPairingCode> CreatePairingCodeAsync(Actor actor, long computerId, CancellationToken ct)
    {
        AuthService.RequireAdmin(actor);
        var computer = await store.GetComputerAsync(computerId, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Bilgisayar bulunamadı.");
        if (!computer.Enabled) throw new AdminValidationException("Devre dışı bilgisayar için eşleştirme kodu oluşturulamaz. Önce etkinleştirin.");
        string code = NewCode();
        var now = Now;
        var expires = now + options.CodeLifetime;
        await store.CreatePairingCodeAsync(new PairingCode(0, computerId, CodeHasher.Hash(code), now, expires, null, null, actor.UserName),
            new AuditEntry(0, now, actor.UserName, "eslestirme-kodu-olusturuldu", computer.Name,
                $"Tek kullanımlık kod {options.CodeLifetime.TotalMinutes:0} dk geçerli (bitiş {expires:yyyy-MM-dd HH:mm:ss} UTC); önceki kullanılmamış kod geçersiz kılındı. Kodun kendisi kaydedilmez.",
                actor.ClientIp, true), ct).ConfigureAwait(false);
        return new CreatedPairingCode(Display(code), expires, computer);
    }

    public async Task<int> UnpairAsync(Actor actor, long computerId, CancellationToken ct)
    {
        AuthService.RequireAdmin(actor);
        var computer = await store.GetComputerAsync(computerId, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Bilgisayar bulunamadı.");
        var active = (await store.ListActiveCredentialsAsync(ct).ConfigureAwait(false)).FirstOrDefault(c => c.ComputerId == computerId);
        var now = Now;
        string detail = active is null
            ? "Etkin eşleştirme yoktu; kullanılmamış kodlar geçersiz kılındı."
            : $"Cihaz erişimi iptal edildi (Agent ID {active.AgentId}, bilgisayar adı {Show(active.MachineName)}, anahtar öneki {active.KeyPrefix}…).";
        int n = await store.RevokePairingAsync(computerId, now, new AuditEntry(0, now, actor.UserName, "eslestirme-kaldirildi", computer.Name, detail, actor.ClientIp, true), ct)
            .ConfigureAwait(false);
        log.LogInformation("Eşleştirme kaldırıldı: {Computer} ({Count} kimlik bilgisi iptal edildi).", computer.Name, n);
        return n;
    }

    /// <summary>Bütün bilgisayarların bağlantı görünümü (bilgisayar Id → görünüm). Eşleştirilmemiş bilgisayarlar sözlükte <see cref="DeviceConnection.Unpaired"/>.</summary>
    public async Task<IReadOnlyDictionary<long, DeviceLink>> LinksAsync(IEnumerable<Computer> computers, CancellationToken ct)
    {
        var now = Now;
        var creds = (await store.ListActiveCredentialsAsync(ct).ConfigureAwait(false)).ToDictionary(c => c.ComputerId);
        var codes = (await store.ListActivePairingCodesAsync(now, ct).ConfigureAwait(false)).GroupBy(c => c.ComputerId).ToDictionary(g => g.Key, g => g.Max(c => c.ExpiresUtc));
        var result = new Dictionary<long, DeviceLink>();
        foreach (var c in computers)
        {
            creds.TryGetValue(c.Id, out var cred);
            result[c.Id] = new DeviceLink(ConnectionOf(cred, now, options.OnlineWindow), cred, codes.TryGetValue(c.Id, out var exp) ? exp : null);
        }
        return result;
    }

    public static DeviceConnection ConnectionOf(DeviceCredential? cred, DateTime nowUtc, TimeSpan window) =>
        cred is null || cred.RevokedUtc is not null ? DeviceConnection.Unpaired
        : cred.LastHeartbeatUtc is { } hb && nowUtc - hb <= window ? DeviceConnection.Online
        : DeviceConnection.Offline;

    // ===================================================================== cihaz (Agent)

    public async Task<PairingResult> PairAsync(PairingRequest req, string clientIp, CancellationToken ct)
    {
        if (_limiter.LockedFor(clientIp) is { } wait)
        {
            throw new PairingLockedException($"Çok fazla hatalı eşleştirme denemesi. {Math.Ceiling(wait.TotalMinutes):0} dakika sonra yeniden deneyin.");
        }
        var report = Report(req.AgentId, req.MachineName, req.AgentVersion, req.LocalIps, req.OsVersion, clientIp);
        string? code = Normalize(req.Code);
        var now = Now;
        PairingCode? match = null;
        Computer? computer = null;
        if (code is not null)
        {
            foreach (var candidate in await store.ListActivePairingCodesAsync(now, ct).ConfigureAwait(false))
            {
                if (PasswordHasher.Verify(code, candidate.CodeHash))
                {
                    match = candidate;
                    break;
                }
            }
        }
        if (match is not null) computer = await store.GetComputerAsync(match.ComputerId, ct).ConfigureAwait(false);
        if (match is null || computer is null) await RejectAsync(report, "kod geçersiz, kullanılmış ya da süresi dolmuş", ct).ConfigureAwait(false);
        string key = KeyPrefix + Tokens.New();
        var credential = new DeviceCredential(0, computer!.Id, report.AgentId, key[..12], Tokens.Sha256(key), now, null, now, report.MachineName, report.LocalIps,
            report.AgentVersion, report.OsVersion, report.RemoteIp);
        try
        {
            await store.CompletePairingAsync(match!.Id, credential, new AuditEntry(0, now, "cihaz:" + report.AgentId, "cihaz-eslestirildi", computer.Name,
                $"Agent ID {report.AgentId}; bilgisayar adı {Show(report.MachineName)}; Agent {Show(report.AgentVersion)}; yerel IP {Show(report.LocalIps)}; anahtar öneki {credential.KeyPrefix}…",
                clientIp, true), ct).ConfigureAwait(false);
        }
        catch (StoreConflictException)
        {
            // Aynı kod aynı anda iki kez kullanıldı ya da bu arada süresi doldu / iptal edildi.
            await RejectAsync(report, "kod bu sırada kullanıldı ya da geçersiz kılındı", ct).ConfigureAwait(false);
        }
        _limiter.Success(clientIp);
        log.LogInformation("Cihaz eşleştirildi: {Computer} ← Agent {AgentId} ({Machine}).", computer.Name, report.AgentId, report.MachineName);
        return new PairingResult(computer.DeviceUid, computer.Name, report.AgentId, key, options.HeartbeatSeconds);
    }

    private async Task RejectAsync(DeviceReport report, string reason, CancellationToken ct)
    {
        _limiter.Failure(report.RemoteIp);
        await store.AddAuditAsync(new AuditEntry(0, Now, "cihaz:" + report.AgentId, "eslestirme-basarisiz", report.MachineName,
            $"Eşleştirme reddedildi: {reason}. (Girilen kod kaydedilmez.)", report.RemoteIp, false), ct).ConfigureAwait(false);
        log.LogWarning("Eşleştirme reddedildi ({Reason}); istemci {Ip}.", reason, report.RemoteIp);
        throw new PairingRejectedException("Eşleştirme kodu geçersiz, kullanılmış ya da süresi dolmuş. Web Admin'den bu bilgisayar için yeni kod alın.");
    }

    /// <summary>Bearer cihaz anahtarını doğrular: etkin kimlik bilgisi ya da null (yok / iptal).</summary>
    public async Task<DeviceCredential?> AuthenticateAsync(string? key, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(key) || !key.StartsWith(KeyPrefix, StringComparison.Ordinal) || key.Length > 128) return null;
        var cred = await store.FindCredentialAsync(Tokens.Sha256(key), ct).ConfigureAwait(false);
        return cred is { RevokedUtc: null } ? cred : null;
    }

    public async Task<object> HeartbeatAsync(DeviceCredential cred, DeviceHello hello, string clientIp, CancellationToken ct)
    {
        var report = Report(hello.AgentId, hello.MachineName, hello.AgentVersion, hello.LocalIps, hello.OsVersion, clientIp);
        // Anahtar başka bir Agent'a kopyalanmışsa reddedilir (anahtar + Agent ID birlikte kimliktir; IP değil).
        if (!string.Equals(report.AgentId, cred.AgentId, StringComparison.Ordinal)) throw new UnauthorizedAccessException("Cihaz anahtarı bu Agent'a ait değil.");
        var now = Now;
        if (!await store.RecordHeartbeatAsync(cred.Id, now, report, ct).ConfigureAwait(false)) throw new UnauthorizedAccessException("Cihaz eşleştirmesi iptal edildi.");
        // Revizyon 71: reader durumları aynı heartbeat ile gelir; yanıtta saha görevi ve saat denetimi ayarı döner.
        await races.ReportFromComputerAsync(cred.ComputerId, hello.Readers, ct).ConfigureAwait(false);
        await races.ReceiveAsync(cred, hello.TaskAck, ct).ConfigureAwait(false);
        // Revizyon 96: Agent'ın yerel aktarım sayaçları (yalnızca gösterim; eski Agent göndermez).
        if (hello.Transfer is { } tr && tr.LocalTotal >= 0 && tr.Sent >= 0 && tr.Pending >= 0 && tr.Rejected >= 0)
            await store.SaveDeviceTransferAsync(new DeviceTransferRecord(cred.ComputerId, cred.Id, now,
                Guid.TryParse(tr.RaceUid, out var rg) ? rg.ToString("D") : "", Clip(tr.Attempt, 64), tr.LocalTotal, tr.Sent, tr.Pending, tr.Rejected,
                Utc(tr.LastReadUtc), Utc(tr.LastTransferUtc), Clip(tr.Message, 500)), ct).ConfigureAwait(false);
        // Revizyon 96 (2. aşama): sağlık bildirimi (yalnızca gösterim; eski Agent göndermez → Uzaktan Yönetim "komut desteklenmiyor").
        if (hello.Health is { } health) await store.SaveDeviceHealthAsync(new DeviceHealthRecord(cred.ComputerId, now, HealthJson(health)), ct).ConfigureAwait(false);
        // Revizyon 103: Agent'ın yerel GEÇEN SPORCU sayımı (yalnızca gösterim; eski Agent göndermez).
        await races.ReportPassedAsync(cred.ComputerId, hello.Passed, ct).ConfigureAwait(false);
        var computer = await store.GetComputerAsync(cred.ComputerId, ct).ConfigureAwait(false);
        var (raceState, task) = await races.TaskForAsync(cred.ComputerId, ct).ConfigureAwait(false);
        var clock = await races.ClockSettingsAsync(ct).ConfigureAwait(false);
        // Revizyon 99: GEÇEN SPORCU — YBT.exe'nin doğrulanmış anlık görüntüsünden (sunucu sonuç hesaplamaz). Hata heartbeat'i bozmaz.
        PassedAthleteInfo? passedAthletes = null;
        try
        {
            passedAthletes = await passed.ForComputerAsync(cred.ComputerId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Geçen sporcu sayısı hesaplanamadı (bilgisayar {Computer}).", cred.ComputerId);
        }
        return new
        {
            passedAthletes,
            raceState,
            task,
            clockCheckSeconds = clock.CheckSeconds,
            clockToleranceMs = clock.ToleranceMs,
            computerUid = computer?.DeviceUid,
            computerName = computer?.Name,
            computerEnabled = computer?.Enabled,
            heartbeatSeconds = options.HeartbeatSeconds,
            inventoryRevision = await store.GetInventoryRevisionAsync(ct).ConfigureAwait(false),
            serverUtc = now,
            // Revizyon 96 (2. aşama): yalnızca önceden tanımlı YBT komutları (Agent kendi izin listesiyle yeniden denetler). Sağlık bildirmeyen
            // (eski) Agent uzaktan komut desteklemez: ona komut verilmez, komutun süresi dolunca "zaman aşımı" olur.
            commands = hello.Health is null ? Array.Empty<object>() : await commands.ForDeviceAsync(cred.ComputerId, ct).ConfigureAwait(false),
        };
    }

    /// <summary>Sağlık bildirimini sınırlayıp JSON'a çevirir (metinler kısaltılır, sayılar makul aralıkta; gizli değer yoktur).</summary>
    private static string HealthJson(DeviceHealthReport h)
    {
        static double? Pct(double? v) => v is { } d && double.IsFinite(d) ? Math.Clamp(Math.Round(d, 1), 0, 100) : null;
        static long? Pos(long? v) => v is { } n && n >= 0 ? n : null;
        static string? C(string? v, int max) => v is null ? null : Clip(v, max);
        var clean = h with
        {
            OsVersion = C(h.OsVersion, 200), AgentVersion = C(h.AgentVersion, 40), AgentRevision = C(h.AgentRevision, 40), ClientVersion = C(h.ClientVersion, 40),
            ClientUser = C(h.ClientUser, 100), ServiceName = C(h.ServiceName, 100), DiskDrive = C(h.DiskDrive, 10), CpuPercent = Pct(h.CpuPercent),
            MemoryTotalMb = Pos(h.MemoryTotalMb), MemoryUsedMb = Pos(h.MemoryUsedMb), DiskTotalMb = Pos(h.DiskTotalMb), DiskFreeMb = Pos(h.DiskFreeMb),
            ClientSeenUtc = Utc(h.ClientSeenUtc), AgentStartedUtc = Utc(h.AgentStartedUtc),
            UptimeSeconds = h.UptimeSeconds is { } u && double.IsFinite(u) && u >= 0 ? Math.Round(u) : null,
            PausedReaders = [.. (h.PausedReaders ?? []).Take(64).Select(x => Guid.TryParse(x, out var g) ? g.ToString("D") : null).OfType<string>()],
        };
        return System.Text.Json.JsonSerializer.Serialize(clean, HealthJsonOptions);
    }

    private static readonly System.Text.Json.JsonSerializerOptions HealthJsonOptions = new(System.Text.Json.JsonSerializerDefaults.Web);

    private static string Clip(string? v, int max) => (v ?? "").Trim() is var t && t.Length > max ? t[..max] : (v ?? "").Trim();

    private static DateTime? Utc(DateTime? v) => v is { } d ? (d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : DateTime.SpecifyKind(d, DateTimeKind.Utc)) : null;

    /// <summary>Yalnızca bu cihazın bilgisayarına atanmış, etkin reader'lar. Fiziksel bağlantı DOĞRULANMADI (durum her zaman "unknown").</summary>
    public async Task<object> ReadersForAsync(DeviceCredential cred, CancellationToken ct)
    {
        var computer = await store.GetComputerAsync(cred.ComputerId, ct).ConfigureAwait(false);
        var readers = (await store.ListReadersAsync(ct).ConfigureAwait(false)).Where(r => r.ComputerId == cred.ComputerId && r.Enabled).ToList();
        return new
        {
            computerUid = computer?.DeviceUid,
            computerName = computer?.Name,
            inventoryRevision = await store.GetInventoryRevisionAsync(ct).ConfigureAwait(false),
            readers = readers.Select(r => new
            {
                deviceUid = r.DeviceUid,
                name = r.Name,
                ip = r.Ip,
                tcpPort = r.TcpPort,
                dataPort = r.DataPort,
                controlPort = r.ControlPort,
                connectionMethod = AdminCodes.Code(r.Method),
                description = r.Description,
                connectionState = "unknown",
                connectionStateName = "Bağlantı doğrulanmadı",
            }),
        };
    }

    // ===================================================================== yardımcılar

    /// <summary>İstek taşıma kuralı: HTTPS ya da (açıkça izinli geliştirme HTTP'si VE döngü / özel ağ adresi). Uygunsa null, değilse neden.</summary>
    public string? TransportProblem(HttpContext http)
    {
        if (http.Request.IsHttps) return null;
        if (!options.AllowDevelopmentHttp) return "Cihaz bağlantısı yalnızca HTTPS ile kabul edilir.";
        var ip = http.Connection.RemoteIpAddress;
        if (ip is null || !IsLocalNetwork(ip)) return "Şifresiz HTTP yalnızca yerel geliştirme ağından kabul edilir; HTTPS kullanın.";
        return null;
    }

    public static bool IsLocalNetwork(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = ip.GetAddressBytes();
            return (b[0] & 0xFE) == 0xFC || ip.IsIPv6LinkLocal;
        }
        return false;
    }

    public static string NewCode()
    {
        Span<char> chars = stackalloc char[CodeLength];
        for (int i = 0; i < CodeLength; i++) chars[i] = CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)];
        return new string(chars);
    }

    /// <summary>"ABCD-EFGH" biçimi (okunabilirlik).</summary>
    public static string Display(string code) => code[..4] + "-" + code[4..];

    /// <summary>Kullanıcının yazdığı kodu karşılaştırma biçimine getirir (büyük harf, tire / boşluk atılır); biçim dışıysa null.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 32) return null;
        string s = new([.. input.ToUpperInvariant().Where(ch => ch != '-' && ch != ' ')]);
        return s.Length == CodeLength && s.All(ch => CodeAlphabet.Contains(ch, StringComparison.Ordinal)) ? s : null;
    }

    private static DeviceReport Report(string? agentId, string? machine, string? version, IReadOnlyList<string>? ips, string? os, string remoteIp)
    {
        if (!Guid.TryParse(agentId, out var id) || id == Guid.Empty) throw new AdminValidationException("Agent ID geçersiz.");
        var addresses = (ips ?? []).Take(16).Select(a => IPAddress.TryParse(a?.Trim(), out var ip) ? ip.ToString() : null).OfType<string>().Distinct().ToList();
        return new DeviceReport(id.ToString("D", CultureInfo.InvariantCulture), Text(machine, 64), string.Join(", ", addresses), Text(version, 32), Text(os, 128), remoteIp);
    }

    private static string Text(string? value, int max)
    {
        string s = new([.. (value ?? "").Where(ch => !char.IsControl(ch))]);
        s = s.Trim();
        return s.Length > max ? s[..max] : s;
    }

    private static string Show(string value) => value.Length == 0 ? "—" : value;
}

/// <summary>
/// Revizyon 70: başarısız eşleştirme denemesi sınırlayıcısı (bellekte; sunucu yeniden başlayınca sıfırlanır — kod 10 dk yaşadığından yeterli).
/// IP başına <see cref="DeviceOptions.MaxFailuresPerAddress"/>, toplam <see cref="DeviceOptions.MaxFailuresTotal"/> hata / pencere.
/// </summary>
internal sealed class PairingLimiter(DeviceOptions options, TimeProvider time)
{
    private readonly object _lock = new();
    private readonly Dictionary<string, List<DateTime>> _byAddress = new(StringComparer.Ordinal);
    private readonly List<DateTime> _all = [];

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>Kilitliyse kalan süre, değilse null.</summary>
    public TimeSpan? LockedFor(string address)
    {
        lock (_lock)
        {
            var now = Now;
            Prune(now);
            if (_all.Count >= options.MaxFailuresTotal) return _all[0] + options.FailureWindow - now;
            if (_byAddress.TryGetValue(address, out var list) && list.Count >= options.MaxFailuresPerAddress) return list[0] + options.FailureWindow - now;
            return null;
        }
    }

    public void Failure(string address)
    {
        lock (_lock)
        {
            var now = Now;
            _all.Add(now);
            if (!_byAddress.TryGetValue(address, out var list)) _byAddress[address] = list = [];
            list.Add(now);
        }
    }

    public void Success(string address)
    {
        lock (_lock) _byAddress.Remove(address);
    }

    private void Prune(DateTime now)
    {
        var limit = now - options.FailureWindow;
        _all.RemoveAll(t => t <= limit);
        foreach (var key in _byAddress.Keys.ToList())
        {
            _byAddress[key].RemoveAll(t => t <= limit);
            if (_byAddress[key].Count == 0) _byAddress.Remove(key);
        }
    }
}
