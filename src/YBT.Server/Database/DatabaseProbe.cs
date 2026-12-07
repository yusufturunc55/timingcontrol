using System.Diagnostics;
using Npgsql;

namespace Ybt.Server.Database;

/// <summary>Veritabanı denetiminin sonucu.</summary>
public enum DatabaseState
{
    /// <summary>Bağlanıldı ve sorgu yanıtlandı.</summary>
    Connected,
    /// <summary>Bağlantı yapılandırılmadı ya da yapılandırma güvenlik kuralına uymuyor (bağlanılmadı).</summary>
    NotConfigured,
    /// <summary>Bağlantı / sorgu başarısız.</summary>
    Unreachable,
}

/// <summary>Revizyon 56: veritabanı bağlantı denetimi sonucu (yanıtta parola / bağlantı metni yoktur).</summary>
public sealed record DatabaseStatus(
    DatabaseState State,
    string Message,
    string Target,
    string? ServerVersion,
    string? Database,
    string? User,
    double? LatencyMs,
    DateTime CheckedUtc);

/// <summary>
/// Revizyon 56: PostgreSQL bağlantı denetimi — yalnızca okuma sorgusu (<c>SHOW server_version</c>, <c>current_database()</c>, <c>current_user</c>).
/// Tablo OLUŞTURMAZ, veri yazmaz. Hata ayrıntısı günlüğe yazılır; yanıtta yalnızca genel neden ve PostgreSQL hata kodu (SQLSTATE) bulunur.
/// </summary>
public sealed class DatabaseProbe : IAsyncDisposable
{
    private readonly DatabaseSettings _settings;
    private readonly ILogger<DatabaseProbe> _log;
    private readonly NpgsqlDataSource? _source;
    private DatabaseState? _lastState;

    public DatabaseProbe(DatabaseSettings settings, ILogger<DatabaseProbe> log)
    {
        _settings = settings;
        _log = log;
        if (settings.ConnectionString is { } cs) _source = NpgsqlDataSource.Create(cs);
    }

    public DatabaseSettings Settings => _settings;

    public async Task<DatabaseStatus> CheckAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        if (_source is null)
        {
            var notConfigured = new DatabaseStatus(DatabaseState.NotConfigured, _settings.Problem ?? "Veritabanı yapılandırılmadı.", _settings.Description, null, null, null, null, now);
            Report(notConfigured, null);
            return notConfigured;
        }
        var sw = Stopwatch.StartNew();
        try
        {
            await using var conn = await _source.OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand("SELECT current_setting('server_version'), current_database(), current_user", conn);
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await reader.ReadAsync(ct).ConfigureAwait(false);
            var ok = new DatabaseStatus(DatabaseState.Connected, "Veritabanına bağlanıldı.", _settings.Description,
                reader.GetString(0), reader.GetString(1), reader.GetString(2), Math.Round(sw.Elapsed.TotalMilliseconds, 1), now);
            Report(ok, null);
            return ok;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or InvalidOperationException or OperationCanceledException)
        {
            string reason = ex switch
            {
                PostgresException { SqlState: "28P01" or "28000" } pg => $"Kimlik doğrulaması başarısız (SQLSTATE {pg.SqlState}).",
                PostgresException { SqlState: "3D000" } pg => $"Veritabanı bulunamadı (SQLSTATE {pg.SqlState}).",
                PostgresException pg => $"PostgreSQL hatası (SQLSTATE {pg.SqlState}).",
                NpgsqlException { InnerException: System.Net.Sockets.SocketException } => "PostgreSQL'e ulaşılamadı (bağlantı reddedildi / zaman aşımı).",
                TimeoutException or OperationCanceledException => "PostgreSQL yanıt vermedi (zaman aşımı).",
                _ => "PostgreSQL bağlantısı kurulamadı.",
            };
            var failed = new DatabaseStatus(DatabaseState.Unreachable, reason, _settings.Description, null, null, null, Math.Round(sw.Elapsed.TotalMilliseconds, 1), now);
            Report(failed, ex);
            return failed;
        }
    }

    /// <summary>Durum değişince bir kez günlüğe yazar (sağlık denetimi sık çağrılır; aynı hata tekrar tekrar yazılmaz).</summary>
    private void Report(DatabaseStatus status, Exception? ex)
    {
        if (_lastState == status.State) return;
        _lastState = status.State;
        switch (status.State)
        {
            case DatabaseState.Connected:
                _log.LogInformation("Veritabanı bağlantısı doğrulandı: {Target}; PostgreSQL {Version}, veritabanı {Database}, kullanıcı {User}, {Latency} ms.",
                    status.Target, status.ServerVersion, status.Database, status.User, status.LatencyMs);
                break;
            case DatabaseState.NotConfigured:
                _log.LogWarning("Veritabanı denetimi: {Message} ({Target})", status.Message, status.Target);
                break;
            default:
                _log.LogError(ex, "Veritabanı denetimi başarısız: {Message} ({Target})", status.Message, status.Target);
                break;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_source is not null) await _source.DisposeAsync().ConfigureAwait(false);
    }
}
