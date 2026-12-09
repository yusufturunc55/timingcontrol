using Microsoft.Data.Sqlite;

namespace Ybt.Agent.Core;

/// <summary>Yerel deponun gerçek durumu (uydurma sayı yok).</summary>
public sealed record LocalStoreInfo(bool Ready, string Path, int SchemaVersion, long FileBytes, long? FreeDiskBytes, string Message);

/// <summary>
/// Revizyon 62: Agent'ın yerel SQLite deposu (<c>Data\agent.db</c>, WAL) — İLERİDE ham chip okumalarının saklanması için TEMEL ALTYAPI.
/// Bu revizyonda chip TOPLANMAZ ve sunucuya AKTARILMAZ: tablolar oluşturulur, hiçbir kayıt yazılmaz. Kurallar (sonraki revizyonlar için
/// bağlayıcı): ham okuma yalnızca EKLENİR, silinmez / değiştirilmez; aktarım durumu ayrı tabloda tutulur. Güncelleme / yeniden kurulum
/// veritabanını silmez; şema yalnızca ekleme ile ilerler.
/// </summary>
public sealed class LocalStore(AgentPaths paths)
{
    public const int SchemaVersion = 1;

    private string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = paths.Database,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Pooling = false,
    }.ToString();

    /// <summary>Yoksa oluşturur, varsa şemayı denetler. Var olan veriye dokunmaz.</summary>
    public LocalStoreInfo Initialize()
    {
        Directory.CreateDirectory(paths.Data);
        using var c = new SqliteConnection(ConnectionString);
        c.Open();
        Exec(c, "PRAGMA journal_mode=WAL;");
        Exec(c, """
            CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            -- Ham chip okumaları (R6x): yalnızca eklenir. Reader'ın ürettiği orijinal satır ve zaman değiştirilmeden saklanır.
            CREATE TABLE IF NOT EXISTS chip_reads (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                reader_key TEXT NOT NULL,
                raw_line TEXT NOT NULL,
                chip TEXT NOT NULL,
                reader_time TEXT NOT NULL,
                received_utc TEXT NOT NULL
            );
            -- Sunucuya aktarım durumu (R6x): ham okuma tablosundan ayrı; onay geldiğinde burada işaretlenir.
            CREATE TABLE IF NOT EXISTS transfer_state (
                read_id INTEGER PRIMARY KEY REFERENCES chip_reads(id),
                state TEXT NOT NULL,
                updated_utc TEXT NOT NULL
            );
            """);
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "INSERT OR IGNORE INTO meta(key, value) VALUES ('schema_version', $v), ('created_utc', $t);";
            cmd.Parameters.AddWithValue("$v", SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
        }
        return Info();
    }

    /// <summary>Dosya boyutu, şema sürümü ve boş disk alanı (gerçek değerler).</summary>
    public LocalStoreInfo Info()
    {
        if (!File.Exists(paths.Database)) return new(false, paths.Database, 0, 0, FreeBytes(), "Yerel veritabanı henüz oluşturulmadı.");
        try
        {
            using var c = new SqliteConnection(ConnectionString);
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT value FROM meta WHERE key = 'schema_version';";
            int schema = int.TryParse(cmd.ExecuteScalar() as string, out var v) ? v : 0;
            long size = new FileInfo(paths.Database).Length;
            bool ready = schema == SchemaVersion;
            return new(ready, paths.Database, schema, size, FreeBytes(),
                ready ? "Yerel veritabanı hazır (chip toplama henüz geliştirilmedi)." : $"Bilinmeyen şema sürümü: {schema}.");
        }
        catch (SqliteException ex)
        {
            return new(false, paths.Database, 0, 0, FreeBytes(), "Yerel veritabanı açılamadı: " + ex.Message);
        }
    }

    private long? FreeBytes()
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(paths.Root)!).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // Disk bilgisi okunamadı: "bilinmiyor" gösterilir.
            return null;
        }
    }

    private static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
