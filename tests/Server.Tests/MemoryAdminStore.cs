using Ybt.Server.Admin;
using Ybt.Server.Database;

namespace Server.Tests;

/// <summary>
/// Revizyon 58: testler için bellek içi <see cref="IAdminStore"/> (pakete girmez). PostgreSQL uygulamasıyla aynı sözleşme: büyük/küçük harf duyarsız
/// benzersiz ad, satır sürümüyle iyimser eşzamanlılık, değişiklik + işlem kaydı birlikte, envanter revizyonu, başlangıçta 20 bilgisayar + 20 reader
/// (adresler boş). Gerçek SQL davranışı yalnızca <c>YBT_SERVER_TEST_DB</c> tanımlıyken PostgreSQL'e karşı denetlenir.
/// </summary>
public sealed partial class MemoryAdminStore : IAdminStore
{
    private readonly object _lock = new();
    private readonly List<AdminUser> _users = [];
    private readonly List<SessionRecord> _sessions = [];
    private readonly List<AuditEntry> _audit = [];
    private readonly List<Computer> _computers = [];
    private readonly List<Reader> _readers = [];
    private readonly List<ApiKey> _keys = [];
    private readonly List<PairingCode> _codes = [];
    private readonly List<DeviceCredential> _credentials = [];
    private long _nextId = 1;
    private long _revision = 1;

    public MemoryAdminStore()
    {
        var now = DateTime.UtcNow;
        for (int i = 1; i <= 20; i++) _computers.Add(new Computer(_nextId++, $"PC{i:00}", Guid.NewGuid().ToString(), "", "", true, DeviceState.Unknown, null, 1, now, now));
        for (int i = 1; i <= 20; i++) _readers.Add(new Reader(_nextId++, $"Reader{i:00}", Guid.NewGuid().ToString(), "", null, null, ConnectionMethod.Unset, DeviceState.Unknown, ClockSyncState.Unknown, null, "", true, 1, now, now));
    }

    /// <summary>Test: veritabanı kesintisi.</summary>
    public bool Unavailable { get; set; }

    public IReadOnlyList<AuditEntry> AuditEntries { get { lock (_lock) return [.. _audit]; } }
    public IReadOnlyList<SessionRecord> Sessions { get { lock (_lock) return [.. _sessions]; } }
    public IReadOnlyList<ApiKey> Keys { get { lock (_lock) return [.. _keys]; } }
    public IReadOnlyList<PairingCode> Codes { get { lock (_lock) return [.. _codes]; } }
    public IReadOnlyList<DeviceCredential> Credentials { get { lock (_lock) return [.. _credentials]; } }

    public SchemaStatus Schema => Unavailable
        ? new SchemaStatus(SchemaState.Failed, 0, Migrations.Latest, "Test: veritabanı kesik.", DateTime.UtcNow)
        : new SchemaStatus(SchemaState.Current, Migrations.Latest, Migrations.Latest, "Bellek içi test deposu.", DateTime.UtcNow);

    public Task<SchemaStatus> EnsureSchemaAsync(CancellationToken ct) => Task.FromResult(Schema);

    private T Do<T>(Func<T> body)
    {
        if (Unavailable) throw new StoreUnavailableException("Test: veritabanı kesik.");
        lock (_lock) return body();
    }

    private Task<T> Run<T>(Func<T> body) => Task.FromResult(Do(body));
    private Task Run(Action body) => Task.FromResult(Do(() => { body(); return 0; }));

    private void AddAudit(AuditEntry? e)
    {
        if (e is not null) _audit.Add(e with { Id = _nextId++ });
    }

    // ---- kullanıcılar
    public Task<int> CountUsersAsync(CancellationToken ct) => Run(() => _users.Count);
    public Task<AdminUser?> FindUserAsync(string userName, CancellationToken ct) => Run(() => _users.FirstOrDefault(u => string.Equals(u.UserName, userName, StringComparison.OrdinalIgnoreCase)));
    public Task<AdminUser?> GetUserAsync(long id, CancellationToken ct) => Run(() => _users.FirstOrDefault(u => u.Id == id));
    public Task<IReadOnlyList<AdminUser>> ListUsersAsync(CancellationToken ct) => Run<IReadOnlyList<AdminUser>>(() => [.. _users.OrderBy(u => u.UserName.ToLowerInvariant())]);

    public Task<AdminUser> CreateUserAsync(AdminUser user, AuditEntry? audit, CancellationToken ct) => Run(() =>
    {
        if (_users.Any(u => string.Equals(u.UserName, user.UserName, StringComparison.OrdinalIgnoreCase))) throw new StoreDuplicateException("name", "Bu ad zaten kullanılıyor.");
        var created = user with { Id = _nextId++ };
        _users.Add(created);
        AddAudit(audit);
        return created;
    });

    public Task UpdateUserAsync(AdminUser user, AuditEntry? audit, CancellationToken ct) => Run(() =>
    {
        int i = _users.FindIndex(u => u.Id == user.Id);
        if (i < 0) throw new StoreNotFoundException("Kullanıcı bulunamadı.");
        _users[i] = user with { UserName = _users[i].UserName, CreatedUtc = _users[i].CreatedUtc, CreatedBy = _users[i].CreatedBy };
        AddAudit(audit);
    });

    // ---- oturumlar
    public Task CreateSessionAsync(SessionRecord session, CancellationToken ct) => Run(() => _sessions.Add(session));
    public Task<SessionRecord?> FindSessionAsync(string tokenHash, CancellationToken ct) => Run(() => _sessions.FirstOrDefault(s => s.TokenHash == tokenHash));

    public Task TouchSessionAsync(string tokenHash, DateTime lastSeenUtc, CancellationToken ct) => Run(() =>
    {
        int i = _sessions.FindIndex(s => s.TokenHash == tokenHash && s.RevokedUtc is null);
        if (i >= 0) _sessions[i] = _sessions[i] with { LastSeenUtc = lastSeenUtc };
    });

    public Task RevokeSessionAsync(string tokenHash, DateTime atUtc, CancellationToken ct) => Run(() =>
    {
        int i = _sessions.FindIndex(s => s.TokenHash == tokenHash && s.RevokedUtc is null);
        if (i >= 0) _sessions[i] = _sessions[i] with { RevokedUtc = atUtc };
    });

    public Task RevokeUserSessionsAsync(long userId, DateTime atUtc, string? exceptTokenHash, CancellationToken ct) => Run(() =>
    {
        for (int i = 0; i < _sessions.Count; i++)
        {
            var s = _sessions[i];
            if (s.UserId == userId && s.RevokedUtc is null && s.TokenHash != exceptTokenHash) _sessions[i] = s with { RevokedUtc = atUtc };
        }
    });

    public Task<int> CountActiveSessionsAsync(long userId, DateTime nowUtc, CancellationToken ct) =>
        Run(() => _sessions.Count(s => s.UserId == userId && s.RevokedUtc is null && s.ExpiresUtc > nowUtc));

    // ---- işlem kayıtları
    public Task AddAuditAsync(AuditEntry entry, CancellationToken ct) => Run(() => AddAudit(entry));

    public Task<IReadOnlyList<AuditEntry>> ListAuditAsync(int limit, string? search, CancellationToken ct) => Run<IReadOnlyList<AuditEntry>>(() =>
    [
        .. _audit.Where(a => string.IsNullOrWhiteSpace(search) || new[] { a.UserName, a.Action, a.Target, a.Detail }
                .Any(v => v.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(a => a.Id).Take(Math.Clamp(limit, 1, 1000)),
    ]);

    // ---- envanter
    public Task<IReadOnlyList<Computer>> ListComputersAsync(CancellationToken ct) => Run<IReadOnlyList<Computer>>(() => [.. _computers.OrderBy(c => c.Name.ToLowerInvariant())]);
    public Task<Computer?> GetComputerAsync(long id, CancellationToken ct) => Run(() => _computers.FirstOrDefault(c => c.Id == id));

    public Task<Computer> SaveComputerAsync(Computer computer, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        if (_computers.Any(c => c.Id != computer.Id && string.Equals(c.Name, computer.Name, StringComparison.OrdinalIgnoreCase))) throw new StoreDuplicateException("name", "Bu ad zaten kullanılıyor.");
        Computer saved;
        if (computer.Id == 0)
        {
            if (_computers.Any(c => c.DeviceUid == computer.DeviceUid)) throw new StoreDuplicateException("deviceUid", "Bu değer zaten kullanılıyor.");
            saved = computer with { Id = _nextId++, RowVersion = 1, CreatedUtc = computer.UpdatedUtc };
            _computers.Add(saved);
        }
        else
        {
            int i = _computers.FindIndex(c => c.Id == computer.Id && c.RowVersion == computer.RowVersion);
            if (i < 0) throw new StoreConflictException("Kayıt bu sırada başka bir kullanıcı tarafından değiştirildi ya da bulunamadı. Sayfayı yenileyip yeniden deneyin.");
            var old = _computers[i];
            saved = old with { Name = computer.Name, Address = computer.Address, Description = computer.Description, Enabled = computer.Enabled, RowVersion = old.RowVersion + 1, UpdatedUtc = computer.UpdatedUtc };
            _computers[i] = saved;
        }
        _revision++;
        AddAudit(audit with { Target = audit.Target.Length > 0 ? audit.Target : saved.Name });
        return saved;
    });

    public Task<IReadOnlyList<Reader>> ListReadersAsync(CancellationToken ct) => Run<IReadOnlyList<Reader>>(() => [.. _readers.OrderBy(r => r.Name.ToLowerInvariant())]);
    public Task<Reader?> GetReaderAsync(long id, CancellationToken ct) => Run(() => _readers.FirstOrDefault(r => r.Id == id));

    /// <summary>Test yardımcısı: cihazın sunucuya bağlandığını taklit eder (gerçek bağlantı akışı henüz yok — Agent geliştirilmedi).</summary>
    public void MarkComputerSeen(long id, DateTime utc) { lock (_lock) { int i = _computers.FindIndex(c => c.Id == id); _computers[i] = _computers[i] with { LastSeenUtc = utc }; } }

    public void MarkReaderSeen(long id, DateTime utc) { lock (_lock) { int i = _readers.FindIndex(r => r.Id == id); _readers[i] = _readers[i] with { LastSeenUtc = utc }; } }

    public Task DeleteComputerAsync(long id, int rowVersion, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        int i = _computers.FindIndex(c => c.Id == id && c.RowVersion == rowVersion && c.LastSeenUtc is null);
        if (i < 0 || _readers.Any(r => r.ComputerId == id)) throw new StoreConflictException("Bilgisayar silinemedi.");
        _codes.RemoveAll(c => c.ComputerId == id && c.UsedUtc is null);
        _computers.RemoveAt(i);
        _revision++;
        AddAudit(audit);
        return true;
    });

    public Task DeleteReaderAsync(long id, int rowVersion, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        int i = _readers.FindIndex(r => r.Id == id && r.RowVersion == rowVersion && r.LastSeenUtc is null);
        if (i < 0) throw new StoreConflictException("Reader silinemedi.");
        _readers.RemoveAt(i);
        _revision++;
        AddAudit(audit);
        return true;
    });

    public Task<Reader> SaveReaderAsync(Reader reader, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        if (_readers.Any(r => r.Id != reader.Id && string.Equals(r.Name, reader.Name, StringComparison.OrdinalIgnoreCase))) throw new StoreDuplicateException("name", "Bu ad zaten kullanılıyor.");
        if (reader.ComputerId is { } cid && _computers.All(c => c.Id != cid)) throw new AdminValidationException("Seçilen bağlı kayıt bulunamadı.");
        Reader saved;
        if (reader.Id == 0)
        {
            saved = reader with { Id = _nextId++, RowVersion = 1, CreatedUtc = reader.UpdatedUtc };
            _readers.Add(saved);
        }
        else
        {
            int i = _readers.FindIndex(r => r.Id == reader.Id && r.RowVersion == reader.RowVersion);
            if (i < 0) throw new StoreConflictException("Kayıt bu sırada başka bir kullanıcı tarafından değiştirildi ya da bulunamadı. Sayfayı yenileyip yeniden deneyin.");
            var old = _readers[i];
            saved = old with
            {
                Name = reader.Name, Ip = reader.Ip, TcpPort = reader.TcpPort, ControlPort = reader.ControlPort, ComputerId = reader.ComputerId, Method = reader.Method, Description = reader.Description,
                Enabled = reader.Enabled, RowVersion = old.RowVersion + 1, UpdatedUtc = reader.UpdatedUtc,
            };
            _readers[i] = saved;
        }
        _revision++;
        AddAudit(audit with { Target = audit.Target.Length > 0 ? audit.Target : saved.Name });
        return saved;
    });

    public Task<long> GetInventoryRevisionAsync(CancellationToken ct) => Run(() => _revision);

    // ---- anahtarlar
    public Task<IReadOnlyList<ApiKey>> ListApiKeysAsync(CancellationToken ct) => Run<IReadOnlyList<ApiKey>>(() => [.. _keys.OrderByDescending(k => k.Id)]);
    public Task<ApiKey?> FindApiKeyAsync(string keyHash, CancellationToken ct) => Run(() => _keys.FirstOrDefault(k => k.KeyHash == keyHash));

    public Task<ApiKey> CreateApiKeyAsync(ApiKey key, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        var created = key with { Id = _nextId++ };
        _keys.Add(created);
        AddAudit(audit);
        return created;
    });

    public Task RevokeApiKeyAsync(long id, DateTime atUtc, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        int i = _keys.FindIndex(k => k.Id == id && k.RevokedUtc is null);
        if (i < 0) throw new StoreNotFoundException("Anahtar bulunamadı ya da zaten iptal edildi.");
        _keys[i] = _keys[i] with { RevokedUtc = atUtc };
        AddAudit(audit);
    });

    public Task TouchApiKeyAsync(long id, DateTime atUtc, CancellationToken ct) => Run(() =>
    {
        int i = _keys.FindIndex(k => k.Id == id);
        if (i >= 0) _keys[i] = _keys[i] with { LastUsedUtc = atUtc };
    });

    // ---- cihaz eşleştirme (Revizyon 70)
    public Task<PairingCode> CreatePairingCodeAsync(PairingCode code, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        for (int i = 0; i < _codes.Count; i++)
        {
            if (_codes[i].ComputerId == code.ComputerId && _codes[i].UsedUtc is null && _codes[i].RevokedUtc is null) _codes[i] = _codes[i] with { RevokedUtc = code.CreatedUtc };
        }
        var created = code with { Id = _nextId++ };
        _codes.Add(created);
        AddAudit(audit);
        return created;
    });

    public Task<IReadOnlyList<PairingCode>> ListActivePairingCodesAsync(DateTime nowUtc, CancellationToken ct) =>
        Run<IReadOnlyList<PairingCode>>(() => [.. _codes.Where(c => c.IsActive(nowUtc))]);

    public Task<DeviceCredential> CompletePairingAsync(long codeId, DeviceCredential credential, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        int ci = _codes.FindIndex(c => c.Id == codeId && c.ComputerId == credential.ComputerId && c.IsActive(credential.CreatedUtc));
        if (ci < 0) throw new StoreConflictException("Eşleştirme kodu kullanılmış, iptal edilmiş ya da süresi dolmuş.");
        int pi = _computers.FindIndex(c => c.Id == credential.ComputerId);
        if (pi < 0) throw new StoreNotFoundException("Bilgisayar bulunamadı.");
        if (!_computers[pi].Enabled) throw new AdminValidationException("Bu bilgisayar kaydı devre dışı; eşleştirilemez.");
        _codes[ci] = _codes[ci] with { UsedUtc = credential.CreatedUtc };
        for (int i = 0; i < _credentials.Count; i++)
        {
            var x = _credentials[i];
            if (x.RevokedUtc is null && (x.ComputerId == credential.ComputerId || x.AgentId == credential.AgentId)) _credentials[i] = x with { RevokedUtc = credential.CreatedUtc };
        }
        var created = credential with { Id = _nextId++, LastHeartbeatUtc = credential.CreatedUtc };
        _credentials.Add(created);
        _computers[pi] = _computers[pi] with { LastSeenUtc = credential.CreatedUtc };
        AddAudit(audit);
        return created;
    });

    public Task<IReadOnlyList<DeviceCredential>> ListActiveCredentialsAsync(CancellationToken ct) =>
        Run<IReadOnlyList<DeviceCredential>>(() => [.. _credentials.Where(c => c.RevokedUtc is null)]);

    public Task<DeviceCredential?> FindCredentialAsync(string keyHash, CancellationToken ct) => Run(() => _credentials.FirstOrDefault(c => c.KeyHash == keyHash));

    public Task<bool> RecordHeartbeatAsync(long credentialId, DateTime atUtc, DeviceReport report, CancellationToken ct) => Run(() =>
    {
        int i = _credentials.FindIndex(c => c.Id == credentialId && c.RevokedUtc is null);
        if (i < 0) return false;
        _credentials[i] = _credentials[i] with
        {
            LastHeartbeatUtc = atUtc, MachineName = report.MachineName, LocalIps = report.LocalIps, AgentVersion = report.AgentVersion, OsVersion = report.OsVersion,
            LastIp = report.RemoteIp,
        };
        int pi = _computers.FindIndex(c => c.Id == _credentials[i].ComputerId);
        if (pi >= 0) _computers[pi] = _computers[pi] with { LastSeenUtc = atUtc };
        return true;
    });

    public Task<int> RevokePairingAsync(long computerId, DateTime atUtc, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        int n = 0;
        for (int i = 0; i < _credentials.Count; i++)
        {
            if (_credentials[i].ComputerId == computerId && _credentials[i].RevokedUtc is null)
            {
                _credentials[i] = _credentials[i] with { RevokedUtc = atUtc };
                n++;
            }
        }
        for (int i = 0; i < _codes.Count; i++)
        {
            if (_codes[i].ComputerId == computerId && _codes[i].UsedUtc is null && _codes[i].RevokedUtc is null) _codes[i] = _codes[i] with { RevokedUtc = atUtc };
        }
        AddAudit(audit);
        return n;
    });
}

/// <summary>Elle ilerletilen saat (oturum süresi / kilit testleri).</summary>
public sealed class ManualTime(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
    public void Advance(TimeSpan by) => Now += by;
}
