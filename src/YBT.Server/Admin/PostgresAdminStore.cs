using Npgsql;
using NpgsqlTypes;
using Ybt.Server.Database;
using Ybt.Server.Diagnostics;

namespace Ybt.Server.Admin;

/// <summary>
/// Revizyon 58: Web Admin deposunun PostgreSQL uygulaması (mevcut <c>ybt</c> veritabanı; bağlantı ayarları ve parola Revizyon 56
/// <see cref="DatabaseSettings"/>'ten — parola dosyası / systemd LoadCredential korunur). İlk kullanımda ve başlangıçta eksik migration'lar
/// danışma kilidiyle tek işlemde uygulanır (<see cref="Migrations"/>; yalnızca ekler). Şema kullanılamıyorsa bütün işlemler
/// <see cref="StoreUnavailableException"/> verir (Web Admin "veritabanı kullanılamıyor" der; sağlık uç noktaları çalışmaya devam eder).
/// </summary>
public sealed partial class PostgresAdminStore : IAdminStore, IAsyncDisposable
{
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromSeconds(15);

    private readonly DatabaseSettings _settings;
    private readonly ILogger<PostgresAdminStore> _log;
    private readonly NpgsqlDataSource? _source;
    private readonly SemaphoreSlim _schemaGate = new(1, 1);
    private SchemaStatus _schema;
    private DateTime _lastAttemptUtc = DateTime.MinValue;

    public PostgresAdminStore(DatabaseSettings settings, ILogger<PostgresAdminStore> log)
    {
        _settings = settings;
        _log = log;
        if (settings.ConnectionString is { } cs) _source = NpgsqlDataSource.Create(cs);
        _schema = _source is null
            ? new SchemaStatus(SchemaState.NotConfigured, 0, Migrations.Latest, settings.Problem ?? "Veritabanı yapılandırılmadı.", DateTime.UtcNow)
            : new SchemaStatus(SchemaState.Unknown, 0, Migrations.Latest, "Veritabanı şeması henüz denetlenmedi.", DateTime.UtcNow);
    }

    public SchemaStatus Schema => _schema;

    // ===================================================================== şema

    public async Task<SchemaStatus> EnsureSchemaAsync(CancellationToken ct)
    {
        if (_source is null || _schema.Usable) return _schema;
        await _schemaGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_schema.Usable) return _schema;
            if (_schema.State == SchemaState.Failed && DateTime.UtcNow - _lastAttemptUtc < RetryAfterFailure) return _schema;
            _lastAttemptUtc = DateTime.UtcNow;
            _schema = await MigrateAsync(ct).ConfigureAwait(false);
            return _schema;
        }
        finally
        {
            _schemaGate.Release();
        }
    }

    private async Task<SchemaStatus> MigrateAsync(CancellationToken ct)
    {
        try
        {
            await using var conn = await _source!.OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
            await Exec(conn, tx, "SELECT pg_advisory_xact_lock(@k)", ct, ("k", Migrations.AdvisoryLock)).ConfigureAwait(false);
            await Exec(conn, tx, Migrations.CreateHistorySql, ct).ConfigureAwait(false);

            var applied = new Dictionary<int, string>();
            await using (var cmd = new NpgsqlCommand($"SELECT version, checksum FROM {Migrations.HistoryTable}", conn, tx))
            await using (var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
            {
                while (await r.ReadAsync(ct).ConfigureAwait(false)) applied[r.GetInt32(0)] = r.GetString(1);
            }
            foreach (var m in Migrations.All)
            {
                if (applied.TryGetValue(m.Version, out var sum) && sum != m.Checksum)
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    string msg = $"Migration {m.Version} veritabanındaki kayıtla uyuşmuyor (checksum). Şema değiştirilmedi.";
                    _log.LogError("Veritabanı şeması: {Message}", msg);
                    return new SchemaStatus(SchemaState.Failed, applied.Keys.DefaultIfEmpty(0).Max(), Migrations.Latest, msg, DateTime.UtcNow);
                }
            }
            int newest = applied.Keys.DefaultIfEmpty(0).Max();
            if (newest > Migrations.Latest)
            {
                await tx.CommitAsync(ct).ConfigureAwait(false);
                string msg = $"Veritabanı şeması bu sürümden yeni (sürüm {newest}, program en çok {Migrations.Latest} biliyor). Yeni tablolar silinmedi; bilinen tablolar kullanılıyor.";
                _log.LogWarning("Veritabanı şeması: {Message}", msg);
                return new SchemaStatus(SchemaState.Newer, newest, Migrations.Latest, msg, DateTime.UtcNow);
            }
            var pending = Migrations.All.Where(m => !applied.ContainsKey(m.Version)).ToList();
            foreach (var m in pending)
            {
                await Exec(conn, tx, m.Sql, ct).ConfigureAwait(false);
                await Exec(conn, tx, $"INSERT INTO {Migrations.HistoryTable} (version, name, checksum, applied_utc, app_version) VALUES (@v, @n, @c, @t, @a)", ct,
                    ("v", m.Version), ("n", m.Name), ("c", m.Checksum), ("t", DateTime.UtcNow), ("a", ServerVersion.Version)).ConfigureAwait(false);
            }
            await tx.CommitAsync(ct).ConfigureAwait(false);
            foreach (var m in pending) _log.LogInformation("Veritabanı migration uygulandı: {Version} {Name}", m.Version, m.Name);
            string done = pending.Count == 0
                ? $"Veritabanı şeması güncel (sürüm {Migrations.Latest})."
                : $"Veritabanı şeması güncellendi: {string.Join(", ", pending.Select(p => p.Version))} uygulandı (sürüm {Migrations.Latest}).";
            if (pending.Count == 0) _log.LogInformation("{Message}", done);
            return new SchemaStatus(SchemaState.Current, Migrations.Latest, Migrations.Latest, done, DateTime.UtcNow);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or InvalidOperationException or OperationCanceledException)
        {
            string reason = ex switch
            {
                PostgresException { SqlState: "42501" } => "Veritabanı kullanıcısının tablo oluşturma yetkisi yok (SQLSTATE 42501). KURULUM.md → \"Veritabanı yetkisi\".",
                PostgresException pg => $"Migration uygulanamadı (SQLSTATE {pg.SqlState}). Şema değiştirilmedi (işlem geri alındı).",
                _ => "Veritabanına bağlanılamadığı için şema denetlenemedi.",
            };
            _log.LogError(ex, "Veritabanı şeması: {Message}", reason);
            return new SchemaStatus(SchemaState.Failed, 0, Migrations.Latest, reason, DateTime.UtcNow);
        }
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken ct)
    {
        var schema = await EnsureSchemaAsync(ct).ConfigureAwait(false);
        if (!schema.Usable) throw new StoreUnavailableException(schema.Message);
        try
        {
            return await _source!.OpenConnectionAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
        {
            _log.LogError(ex, "Veritabanı bağlantısı açılamadı.");
            throw new StoreUnavailableException("Veritabanına bağlanılamadı.", ex);
        }
    }

    /// <summary>Bağlantı / sorgu hatalarını <see cref="StoreUnavailableException"/>'a, benzersizlik ihlalini <see cref="StoreDuplicateException"/>'a çevirir.</summary>
    private async Task<T> Run<T>(Func<NpgsqlConnection, Task<T>> body, CancellationToken ct)
    {
        await using var conn = await OpenAsync(ct).ConfigureAwait(false);
        try
        {
            return await body(conn).ConfigureAwait(false);
        }
        catch (PostgresException pg) when (pg.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            string field = pg.ConstraintName switch
            {
                { } c when c.EndsWith("_name_uq", StringComparison.Ordinal) => "name",
                { } c when c.EndsWith("_uid_uq", StringComparison.Ordinal) => "deviceUid",
                _ => "unique",
            };
            throw new StoreDuplicateException(field, field == "name" ? "Bu ad zaten kullanılıyor." : "Bu değer zaten kullanılıyor.");
        }
        catch (PostgresException pg) when (pg.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            throw new AdminValidationException("Seçilen bağlı kayıt bulunamadı.");
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
        {
            _log.LogError(ex, "Veritabanı işlemi başarısız.");
            throw new StoreUnavailableException("Veritabanı işlemi başarısız (ayrıntı sunucu günlüğünde).", ex);
        }
    }

    private Task Run(Func<NpgsqlConnection, Task> body, CancellationToken ct) => Run(async c => { await body(c).ConfigureAwait(false); return 0; }, ct);

    private static async Task<int> Exec(NpgsqlConnection conn, NpgsqlTransaction? tx, string sql, CancellationToken ct, params (string Name, object? Value)[] args)
    {
        await using var cmd = Command(conn, tx, sql, args);
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static NpgsqlCommand Command(NpgsqlConnection conn, NpgsqlTransaction? tx, string sql, params (string Name, object? Value)[] args)
    {
        var cmd = new NpgsqlCommand(sql, conn, tx);
        foreach (var (name, value) in args)
        {
            cmd.Parameters.Add(value switch
            {
                null => new NpgsqlParameter(name, DBNull.Value),
                DateTime dt => new NpgsqlParameter(name, NpgsqlDbType.TimestampTz) { Value = DateTime.SpecifyKind(dt, DateTimeKind.Utc) },
                _ => new NpgsqlParameter(name, value),
            });
        }
        return cmd;
    }

    private static async Task<List<T>> Query<T>(NpgsqlConnection conn, NpgsqlTransaction? tx, string sql, Func<NpgsqlDataReader, T> map, CancellationToken ct,
        params (string Name, object? Value)[] args)
    {
        await using var cmd = Command(conn, tx, sql, args);
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var list = new List<T>();
        while (await r.ReadAsync(ct).ConfigureAwait(false)) list.Add(map(r));
        return list;
    }

    private static DateTime? Utc(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : DateTime.SpecifyKind(r.GetDateTime(i), DateTimeKind.Utc);
    private static DateTime UtcReq(NpgsqlDataReader r, int i) => DateTime.SpecifyKind(r.GetDateTime(i), DateTimeKind.Utc);

    private static Task InsertAudit(NpgsqlConnection conn, NpgsqlTransaction? tx, AuditEntry e, CancellationToken ct) =>
        Exec(conn, tx, "INSERT INTO ybt_audit_log (at_utc, user_name, action, target, detail, client_ip, success) VALUES (@a, @u, @c, @t, @d, @i, @s)", ct,
            ("a", e.AtUtc), ("u", e.UserName), ("c", e.Action), ("t", e.Target), ("d", e.Detail), ("i", e.ClientIp), ("s", e.Success));

    private static Task BumpInventory(NpgsqlConnection conn, NpgsqlTransaction tx, CancellationToken ct) =>
        Exec(conn, tx, "INSERT INTO ybt_meta (key, value) VALUES ('inventory_revision', '1') ON CONFLICT (key) DO UPDATE SET value = (ybt_meta.value::bigint + 1)::text", ct);

    // ===================================================================== kullanıcılar

    private const string UserColumns = "id, user_name, display_name, role, password_hash, enabled, failed_logins, locked_until_utc, must_change_password, created_utc, created_by, last_login_utc, password_changed_utc";

    private static AdminUser MapUser(NpgsqlDataReader r) => new(
        r.GetInt64(0), r.GetString(1), r.GetString(2), AdminCodes.ParseRole(r.GetString(3)), r.GetString(4), r.GetBoolean(5), r.GetInt32(6), Utc(r, 7),
        r.GetBoolean(8), UtcReq(r, 9), r.GetString(10), Utc(r, 11), UtcReq(r, 12));

    public Task<int> CountUsersAsync(CancellationToken ct) => Run(async c =>
    {
        await using var cmd = Command(c, null, "SELECT count(*) FROM ybt_users");
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }, ct);

    public Task<AdminUser?> FindUserAsync(string userName, CancellationToken ct) => Run(async c =>
        (await Query(c, null, $"SELECT {UserColumns} FROM ybt_users WHERE lower(user_name) = lower(@n)", MapUser, ct, ("n", userName)).ConfigureAwait(false)).FirstOrDefault(), ct);

    public Task<AdminUser?> GetUserAsync(long id, CancellationToken ct) => Run(async c =>
        (await Query(c, null, $"SELECT {UserColumns} FROM ybt_users WHERE id = @id", MapUser, ct, ("id", id)).ConfigureAwait(false)).FirstOrDefault(), ct);

    public Task<IReadOnlyList<AdminUser>> ListUsersAsync(CancellationToken ct) => Run<IReadOnlyList<AdminUser>>(async c =>
        await Query(c, null, $"SELECT {UserColumns} FROM ybt_users ORDER BY lower(user_name)", MapUser, ct).ConfigureAwait(false), ct);

    public Task<AdminUser> CreateUserAsync(AdminUser u, AuditEntry? audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        var created = (await Query(c, tx, $"""
            INSERT INTO ybt_users (user_name, display_name, role, password_hash, enabled, failed_logins, locked_until_utc, must_change_password,
                                   created_utc, created_by, last_login_utc, password_changed_utc)
            VALUES (@n, @d, @r, @h, @e, 0, NULL, @m, @c, @b, NULL, @p)
            RETURNING {UserColumns}
            """, MapUser, ct, ("n", u.UserName), ("d", u.DisplayName), ("r", AdminCodes.Code(u.Role)), ("h", u.PasswordHash), ("e", u.Enabled),
            ("m", u.MustChangePassword), ("c", u.CreatedUtc), ("b", u.CreatedBy), ("p", u.PasswordChangedUtc)).ConfigureAwait(false)).Single();
        if (audit is not null) await InsertAudit(c, tx, audit, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return created;
    }, ct);

    public Task UpdateUserAsync(AdminUser u, AuditEntry? audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        int n = await Exec(c, tx, """
            UPDATE ybt_users SET display_name = @d, role = @r, password_hash = @h, enabled = @e, failed_logins = @f, locked_until_utc = @l,
                   must_change_password = @m, last_login_utc = @ll, password_changed_utc = @p
            WHERE id = @id
            """, ct, ("d", u.DisplayName), ("r", AdminCodes.Code(u.Role)), ("h", u.PasswordHash), ("e", u.Enabled), ("f", u.FailedLogins),
            ("l", u.LockedUntilUtc), ("m", u.MustChangePassword), ("ll", u.LastLoginUtc), ("p", u.PasswordChangedUtc), ("id", u.Id)).ConfigureAwait(false);
        if (n == 0) throw new StoreNotFoundException("Kullanıcı bulunamadı.");
        if (audit is not null) await InsertAudit(c, tx, audit, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }, ct);

    // ===================================================================== oturumlar

    private const string SessionColumns = "token_hash, user_id, created_utc, last_seen_utc, expires_utc, revoked_utc, client_ip, user_agent";

    private static SessionRecord MapSession(NpgsqlDataReader r) => new(r.GetString(0), r.GetInt64(1), UtcReq(r, 2), UtcReq(r, 3), UtcReq(r, 4), Utc(r, 5), r.GetString(6), r.GetString(7));

    public Task CreateSessionAsync(SessionRecord s, CancellationToken ct) => Run(c =>
        Exec(c, null, $"INSERT INTO ybt_sessions ({SessionColumns}) VALUES (@h, @u, @c, @l, @e, NULL, @i, @a)", ct,
            ("h", s.TokenHash), ("u", s.UserId), ("c", s.CreatedUtc), ("l", s.LastSeenUtc), ("e", s.ExpiresUtc), ("i", s.ClientIp), ("a", s.UserAgent)), ct);

    public Task<SessionRecord?> FindSessionAsync(string tokenHash, CancellationToken ct) => Run(async c =>
        (await Query(c, null, $"SELECT {SessionColumns} FROM ybt_sessions WHERE token_hash = @h", MapSession, ct, ("h", tokenHash)).ConfigureAwait(false)).FirstOrDefault(), ct);

    public Task TouchSessionAsync(string tokenHash, DateTime lastSeenUtc, CancellationToken ct) => Run(c =>
        Exec(c, null, "UPDATE ybt_sessions SET last_seen_utc = @l WHERE token_hash = @h AND revoked_utc IS NULL", ct, ("l", lastSeenUtc), ("h", tokenHash)), ct);

    public Task RevokeSessionAsync(string tokenHash, DateTime atUtc, CancellationToken ct) => Run(c =>
        Exec(c, null, "UPDATE ybt_sessions SET revoked_utc = @t WHERE token_hash = @h AND revoked_utc IS NULL", ct, ("t", atUtc), ("h", tokenHash)), ct);

    public Task RevokeUserSessionsAsync(long userId, DateTime atUtc, string? exceptTokenHash, CancellationToken ct) => Run(c =>
        Exec(c, null, "UPDATE ybt_sessions SET revoked_utc = @t WHERE user_id = @u AND revoked_utc IS NULL AND (@x::text IS NULL OR token_hash <> @x)", ct,
            ("t", atUtc), ("u", userId), ("x", exceptTokenHash)), ct);

    public Task<int> CountActiveSessionsAsync(long userId, DateTime nowUtc, CancellationToken ct) => Run(async c =>
    {
        await using var cmd = Command(c, null, "SELECT count(*) FROM ybt_sessions WHERE user_id = @u AND revoked_utc IS NULL AND expires_utc > @n", ("u", userId), ("n", nowUtc));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }, ct);

    // ===================================================================== işlem kayıtları

    public Task AddAuditAsync(AuditEntry entry, CancellationToken ct) => Run(c => InsertAudit(c, null, entry, ct), ct);

    public Task<IReadOnlyList<AuditEntry>> ListAuditAsync(int limit, string? search, CancellationToken ct) => Run<IReadOnlyList<AuditEntry>>(async c =>
    {
        string? like = string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim().Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
        return await Query(c, null, """
            SELECT id, at_utc, user_name, action, target, detail, client_ip, success FROM ybt_audit_log
            WHERE @q::text IS NULL OR user_name ILIKE @q OR action ILIKE @q OR target ILIKE @q OR detail ILIKE @q
            ORDER BY id DESC LIMIT @l
            """, r => new AuditEntry(r.GetInt64(0), UtcReq(r, 1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetBoolean(7)),
            ct, ("q", like), ("l", Math.Clamp(limit, 1, 1000))).ConfigureAwait(false);
    }, ct);

    // ===================================================================== envanter

    private const string ComputerColumns = "id, name, device_uid, address, description, enabled, connection_state, last_seen_utc, row_version, created_utc, updated_utc";

    private static Computer MapComputer(NpgsqlDataReader r) => new(
        r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetBoolean(5), AdminCodes.ParseState(r.GetString(6)), Utc(r, 7),
        r.GetInt32(8), UtcReq(r, 9), UtcReq(r, 10));

    public Task<IReadOnlyList<Computer>> ListComputersAsync(CancellationToken ct) => Run<IReadOnlyList<Computer>>(async c =>
        await Query(c, null, $"SELECT {ComputerColumns} FROM ybt_computers ORDER BY lower(name)", MapComputer, ct).ConfigureAwait(false), ct);

    public Task<Computer?> GetComputerAsync(long id, CancellationToken ct) => Run(async c =>
        (await Query(c, null, $"SELECT {ComputerColumns} FROM ybt_computers WHERE id = @id", MapComputer, ct, ("id", id)).ConfigureAwait(false)).FirstOrDefault(), ct);

    public Task<Computer> SaveComputerAsync(Computer x, AuditEntry audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        List<Computer> rows = x.Id == 0
            ? await Query(c, tx, $"""
                INSERT INTO ybt_computers (name, device_uid, address, description, enabled, created_utc, updated_utc)
                VALUES (@n, @u, @a, @d, @e, @t, @t) RETURNING {ComputerColumns}
                """, MapComputer, ct, ("n", x.Name), ("u", x.DeviceUid), ("a", x.Address), ("d", x.Description), ("e", x.Enabled), ("t", x.UpdatedUtc)).ConfigureAwait(false)
            : await Query(c, tx, $"""
                UPDATE ybt_computers SET name = @n, address = @a, description = @d, enabled = @e, row_version = row_version + 1, updated_utc = @t
                WHERE id = @id AND row_version = @v RETURNING {ComputerColumns}
                """, MapComputer, ct, ("n", x.Name), ("a", x.Address), ("d", x.Description), ("e", x.Enabled), ("t", x.UpdatedUtc), ("id", x.Id), ("v", x.RowVersion)).ConfigureAwait(false);
        if (rows.Count == 0) throw new StoreConflictException("Kayıt bu sırada başka bir kullanıcı tarafından değiştirildi ya da bulunamadı. Sayfayı yenileyip yeniden deneyin.");
        await BumpInventory(c, tx, ct).ConfigureAwait(false);
        await InsertAudit(c, tx, audit with { Target = audit.Target.Length > 0 ? audit.Target : rows[0].Name }, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return rows[0];
    }, ct);

    public Task DeleteComputerAsync(long id, int rowVersion, AuditEntry audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        // Revizyon 70: hiç bağlanmamış bilgisayarın kullanılmamış eşleştirme kodları (geçici kayıt) bilgisayarla birlikte kaldırılır.
        await Exec(c, tx, """
            DELETE FROM ybt_pairing_codes WHERE computer_id = @id AND used_utc IS NULL
               AND EXISTS (SELECT 1 FROM ybt_computers WHERE id = @id AND row_version = @v AND last_seen_utc IS NULL)
            """, ct, ("id", id), ("v", rowVersion)).ConfigureAwait(false);
        int n = await Exec(c, tx, """
            DELETE FROM ybt_computers WHERE id = @id AND row_version = @v AND last_seen_utc IS NULL
               AND NOT EXISTS (SELECT 1 FROM ybt_readers WHERE computer_id = @id)
            """, ct, ("id", id), ("v", rowVersion)).ConfigureAwait(false);
        if (n == 0) throw new StoreConflictException("Bilgisayar silinemedi: bu sırada değiştirildi, bağlantı kurdu ya da ona reader atandı. Sayfayı yenileyin.");
        await BumpInventory(c, tx, ct).ConfigureAwait(false);
        await InsertAudit(c, tx, audit, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return true;
    }, ct);

    public Task DeleteReaderAsync(long id, int rowVersion, AuditEntry audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        // Revizyon 98: kontrol portu satırı (varsa) aynı işlemde; reader silinemezse işlem geri alınır.
        await Exec(c, tx, "DELETE FROM ybt_reader_ports WHERE reader_id = @id", ct, ("id", id)).ConfigureAwait(false);
        int n = await Exec(c, tx, "DELETE FROM ybt_readers WHERE id = @id AND row_version = @v AND last_seen_utc IS NULL", ct, ("id", id), ("v", rowVersion)).ConfigureAwait(false);
        if (n == 0) throw new StoreConflictException("Reader silinemedi: bu sırada değiştirildi ya da bağlantı kurdu. Sayfayı yenileyin.");
        await BumpInventory(c, tx, ct).ConfigureAwait(false);
        await InsertAudit(c, tx, audit, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return true;
    }, ct);

    // Revizyon 98: kontrol portu ayrı tablodan (ybt_reader_ports); satır yoksa IPICO varsayılanı.
    private const string ReaderColumns = "id, name, device_uid, ip, tcp_port, computer_id, connection_method, connection_state, clock_sync, last_seen_utc, description, enabled, row_version, created_utc, updated_utc, "
        + "COALESCE((SELECT p.control_port FROM ybt_reader_ports p WHERE p.reader_id = ybt_readers.id), 9999)";

    private static Reader MapReader(NpgsqlDataReader r) => new(
        r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetInt32(4), r.IsDBNull(5) ? null : r.GetInt64(5),
        AdminCodes.ParseMethod(r.GetString(6)), AdminCodes.ParseState(r.GetString(7)), AdminCodes.ParseClock(r.GetString(8)), Utc(r, 9), r.GetString(10),
        r.GetBoolean(11), r.GetInt32(12), UtcReq(r, 13), UtcReq(r, 14)) { ControlPort = r.GetInt32(15) };

    public Task<IReadOnlyList<Reader>> ListReadersAsync(CancellationToken ct) => Run<IReadOnlyList<Reader>>(async c =>
        await Query(c, null, $"SELECT {ReaderColumns} FROM ybt_readers ORDER BY lower(name)", MapReader, ct).ConfigureAwait(false), ct);

    public Task<Reader?> GetReaderAsync(long id, CancellationToken ct) => Run(async c =>
        (await Query(c, null, $"SELECT {ReaderColumns} FROM ybt_readers WHERE id = @id", MapReader, ct, ("id", id)).ConfigureAwait(false)).FirstOrDefault(), ct);

    public Task<Reader> SaveReaderAsync(Reader x, AuditEntry audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        (string, object?)[] common = [("n", x.Name), ("i", x.Ip), ("p", x.TcpPort), ("c", x.ComputerId), ("m", AdminCodes.Code(x.Method)), ("d", x.Description), ("e", x.Enabled), ("t", x.UpdatedUtc)];
        List<Reader> rows = x.Id == 0
            ? await Query(c, tx, $"""
                INSERT INTO ybt_readers (name, device_uid, ip, tcp_port, computer_id, connection_method, description, enabled, created_utc, updated_utc)
                VALUES (@n, @u, @i, @p, @c, @m, @d, @e, @t, @t) RETURNING {ReaderColumns}
                """, MapReader, ct, [.. common, ("u", x.DeviceUid)]).ConfigureAwait(false)
            : await Query(c, tx, $"""
                UPDATE ybt_readers SET name = @n, ip = @i, tcp_port = @p, computer_id = @c, connection_method = @m, description = @d, enabled = @e,
                       row_version = row_version + 1, updated_utc = @t
                WHERE id = @id AND row_version = @v RETURNING {ReaderColumns}
                """, MapReader, ct, [.. common, ("id", x.Id), ("v", x.RowVersion)]).ConfigureAwait(false);
        if (rows.Count == 0) throw new StoreConflictException("Kayıt bu sırada başka bir kullanıcı tarafından değiştirildi ya da bulunamadı. Sayfayı yenileyip yeniden deneyin.");
        // Revizyon 98: kontrol portu aynı işlemde ayrı tabloya.
        await Exec(c, tx, """
            INSERT INTO ybt_reader_ports (reader_id, control_port, updated_utc) VALUES (@id, @cp, @t)
            ON CONFLICT (reader_id) DO UPDATE SET control_port = EXCLUDED.control_port, updated_utc = EXCLUDED.updated_utc
            """, ct, ("id", rows[0].Id), ("cp", x.ControlPort), ("t", x.UpdatedUtc)).ConfigureAwait(false);
        await BumpInventory(c, tx, ct).ConfigureAwait(false);
        await InsertAudit(c, tx, audit with { Target = audit.Target.Length > 0 ? audit.Target : rows[0].Name }, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return rows[0] with { ControlPort = x.ControlPort };
    }, ct);

    public Task<long> GetInventoryRevisionAsync(CancellationToken ct) => Run(async c =>
    {
        await using var cmd = Command(c, null, "SELECT value FROM ybt_meta WHERE key = 'inventory_revision'");
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is string s && long.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out long v) ? v : 0;
    }, ct);

    // ===================================================================== entegrasyon anahtarları

    private const string KeyColumns = "id, name, prefix, key_hash, scope, created_utc, created_by, last_used_utc, revoked_utc";

    private static ApiKey MapKey(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), UtcReq(r, 5), r.GetString(6), Utc(r, 7), Utc(r, 8));

    public Task<IReadOnlyList<ApiKey>> ListApiKeysAsync(CancellationToken ct) => Run<IReadOnlyList<ApiKey>>(async c =>
        await Query(c, null, $"SELECT {KeyColumns} FROM ybt_api_keys ORDER BY id DESC", MapKey, ct).ConfigureAwait(false), ct);

    public Task<ApiKey?> FindApiKeyAsync(string keyHash, CancellationToken ct) => Run(async c =>
        (await Query(c, null, $"SELECT {KeyColumns} FROM ybt_api_keys WHERE key_hash = @h", MapKey, ct, ("h", keyHash)).ConfigureAwait(false)).FirstOrDefault(), ct);

    public Task<ApiKey> CreateApiKeyAsync(ApiKey k, AuditEntry audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        var created = (await Query(c, tx, $"""
            INSERT INTO ybt_api_keys (name, prefix, key_hash, scope, created_utc, created_by) VALUES (@n, @p, @h, @s, @c, @b) RETURNING {KeyColumns}
            """, MapKey, ct, ("n", k.Name), ("p", k.Prefix), ("h", k.KeyHash), ("s", k.Scope), ("c", k.CreatedUtc), ("b", k.CreatedBy)).ConfigureAwait(false)).Single();
        await InsertAudit(c, tx, audit, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return created;
    }, ct);

    public Task RevokeApiKeyAsync(long id, DateTime atUtc, AuditEntry audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        int n = await Exec(c, tx, "UPDATE ybt_api_keys SET revoked_utc = @t WHERE id = @id AND revoked_utc IS NULL", ct, ("t", atUtc), ("id", id)).ConfigureAwait(false);
        if (n == 0) throw new StoreNotFoundException("Anahtar bulunamadı ya da zaten iptal edildi.");
        await InsertAudit(c, tx, audit, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }, ct);

    public Task TouchApiKeyAsync(long id, DateTime atUtc, CancellationToken ct) => Run(c =>
        Exec(c, null, "UPDATE ybt_api_keys SET last_used_utc = @t WHERE id = @id", ct, ("t", atUtc), ("id", id)), ct);

    // ===================================================================== cihaz eşleştirme (Revizyon 70)

    private const string CodeColumns = "id, computer_id, code_hash, created_utc, expires_utc, used_utc, revoked_utc, created_by";

    private static PairingCode MapCode(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetInt64(1), r.GetString(2), UtcReq(r, 3), UtcReq(r, 4), Utc(r, 5), Utc(r, 6), r.GetString(7));

    private const string CredentialColumns =
        "id, computer_id, agent_id, key_prefix, key_hash, created_utc, revoked_utc, last_heartbeat_utc, machine_name, local_ips, agent_version, os_version, last_ip";

    private static DeviceCredential MapCredential(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4), UtcReq(r, 5),
        Utc(r, 6), Utc(r, 7), r.GetString(8), r.GetString(9), r.GetString(10), r.GetString(11), r.GetString(12));

    public Task<PairingCode> CreatePairingCodeAsync(PairingCode code, AuditEntry audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        await Exec(c, tx, "UPDATE ybt_pairing_codes SET revoked_utc = @t WHERE computer_id = @c AND used_utc IS NULL AND revoked_utc IS NULL", ct,
            ("t", code.CreatedUtc), ("c", code.ComputerId)).ConfigureAwait(false);
        var created = (await Query(c, tx, $"""
            INSERT INTO ybt_pairing_codes (computer_id, code_hash, created_utc, expires_utc, created_by) VALUES (@c, @h, @t, @e, @b) RETURNING {CodeColumns}
            """, MapCode, ct, ("c", code.ComputerId), ("h", code.CodeHash), ("t", code.CreatedUtc), ("e", code.ExpiresUtc), ("b", code.CreatedBy)).ConfigureAwait(false)).Single();
        await InsertAudit(c, tx, audit, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return created;
    }, ct);

    public Task<IReadOnlyList<PairingCode>> ListActivePairingCodesAsync(DateTime nowUtc, CancellationToken ct) => Run<IReadOnlyList<PairingCode>>(async c =>
        await Query(c, null, $"SELECT {CodeColumns} FROM ybt_pairing_codes WHERE used_utc IS NULL AND revoked_utc IS NULL AND expires_utc > @n ORDER BY id",
            MapCode, ct, ("n", nowUtc)).ConfigureAwait(false), ct);

    public Task<DeviceCredential> CompletePairingAsync(long codeId, DeviceCredential x, AuditEntry audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        int used = await Exec(c, tx, """
            UPDATE ybt_pairing_codes SET used_utc = @t WHERE id = @id AND computer_id = @c AND used_utc IS NULL AND revoked_utc IS NULL AND expires_utc > @t
            """, ct, ("t", x.CreatedUtc), ("id", codeId), ("c", x.ComputerId)).ConfigureAwait(false);
        if (used == 0) throw new StoreConflictException("Eşleştirme kodu kullanılmış, iptal edilmiş ya da süresi dolmuş.");
        var enabled = await Query(c, tx, "SELECT enabled FROM ybt_computers WHERE id = @c FOR UPDATE", r => r.GetBoolean(0), ct, ("c", x.ComputerId)).ConfigureAwait(false);
        if (enabled.Count == 0) throw new StoreNotFoundException("Bilgisayar bulunamadı.");
        if (!enabled[0]) throw new AdminValidationException("Bu bilgisayar kaydı devre dışı; eşleştirilemez.");
        await Exec(c, tx, "UPDATE ybt_device_credentials SET revoked_utc = @t WHERE revoked_utc IS NULL AND (computer_id = @c OR agent_id = @a)", ct,
            ("t", x.CreatedUtc), ("c", x.ComputerId), ("a", x.AgentId)).ConfigureAwait(false);
        var created = (await Query(c, tx, $"""
            INSERT INTO ybt_device_credentials (computer_id, agent_id, key_prefix, key_hash, created_utc, last_heartbeat_utc, machine_name, local_ips, agent_version, os_version, last_ip)
            VALUES (@c, @a, @p, @h, @t, @t, @m, @l, @v, @o, @i) RETURNING {CredentialColumns}
            """, MapCredential, ct, ("c", x.ComputerId), ("a", x.AgentId), ("p", x.KeyPrefix), ("h", x.KeyHash), ("t", x.CreatedUtc), ("m", x.MachineName),
            ("l", x.LocalIps), ("v", x.AgentVersion), ("o", x.OsVersion), ("i", x.LastIp)).ConfigureAwait(false)).Single();
        await Exec(c, tx, "UPDATE ybt_computers SET last_seen_utc = @t WHERE id = @c", ct, ("t", x.CreatedUtc), ("c", x.ComputerId)).ConfigureAwait(false);
        await InsertAudit(c, tx, audit, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return created;
    }, ct);

    public Task<IReadOnlyList<DeviceCredential>> ListActiveCredentialsAsync(CancellationToken ct) => Run<IReadOnlyList<DeviceCredential>>(async c =>
        await Query(c, null, $"SELECT {CredentialColumns} FROM ybt_device_credentials WHERE revoked_utc IS NULL ORDER BY id", MapCredential, ct).ConfigureAwait(false), ct);

    public Task<DeviceCredential?> FindCredentialAsync(string keyHash, CancellationToken ct) => Run(async c =>
        (await Query(c, null, $"SELECT {CredentialColumns} FROM ybt_device_credentials WHERE key_hash = @h", MapCredential, ct, ("h", keyHash)).ConfigureAwait(false))
            .FirstOrDefault(), ct);

    public Task<bool> RecordHeartbeatAsync(long credentialId, DateTime atUtc, DeviceReport report, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        var rows = await Query(c, tx, """
            UPDATE ybt_device_credentials SET last_heartbeat_utc = @t, machine_name = @m, local_ips = @l, agent_version = @v, os_version = @o, last_ip = @i
            WHERE id = @id AND revoked_utc IS NULL RETURNING computer_id
            """, r => r.GetInt64(0), ct, ("t", atUtc), ("m", report.MachineName), ("l", report.LocalIps), ("v", report.AgentVersion), ("o", report.OsVersion),
            ("i", report.RemoteIp), ("id", credentialId)).ConfigureAwait(false);
        if (rows.Count == 0) return false;
        await Exec(c, tx, "UPDATE ybt_computers SET last_seen_utc = @t WHERE id = @c", ct, ("t", atUtc), ("c", rows[0])).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return true;
    }, ct);

    public Task<int> RevokePairingAsync(long computerId, DateTime atUtc, AuditEntry audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        int n = await Exec(c, tx, "UPDATE ybt_device_credentials SET revoked_utc = @t WHERE computer_id = @c AND revoked_utc IS NULL", ct,
            ("t", atUtc), ("c", computerId)).ConfigureAwait(false);
        await Exec(c, tx, "UPDATE ybt_pairing_codes SET revoked_utc = @t WHERE computer_id = @c AND used_utc IS NULL AND revoked_utc IS NULL", ct,
            ("t", atUtc), ("c", computerId)).ConfigureAwait(false);
        await InsertAudit(c, tx, audit, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return n;
    }, ct);

    public async ValueTask DisposeAsync()
    {
        if (_source is not null) await _source.DisposeAsync().ConfigureAwait(false);
        _schemaGate.Dispose();
    }
}
