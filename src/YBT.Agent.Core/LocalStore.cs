using Microsoft.Data.Sqlite;

namespace Ybt.Agent.Core;

/// <summary>Yerel deponun gerçek durumu (uydurma sayı yok).</summary>
public sealed record LocalStoreInfo(bool Ready, string Path, int SchemaVersion, long FileBytes, long? FreeDiskBytes, string Message);

/// <summary>Revizyon 71: depoya yazılacak ham satır (chip boş = chip kaydı değil / sağlaması hatalı).</summary>
public sealed record ChipRow(string ReaderKey, string RawLine, string Chip, string ReaderTime, DateTime ReceivedUtc, string RaceUid, string PointUid = "");

/// <summary>Revizyon 71: Client tablosundaki bir okuma. Zaman reader'ın ürettiği orijinal zamandır.</summary>
public sealed record ChipView(long No, string Chip, string ReaderTime, string ReaderKey);

/// <summary>
/// Revizyon 62 / 71: Agent'ın yerel SQLite deposu (<c>Data\agent.db</c>, WAL). Atanmış reader'lardan gelen ham satırlar burada saklanır
/// (sunucuya AKTARIM henüz geliştirilmedi; <c>transfer_state</c> boştur). Kurallar (bağlayıcı): ham okuma yalnızca EKLENİR, silinmez / değiştirilmez; aktarım durumu ayrı tabloda tutulur. Güncelleme / yeniden kurulum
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
            -- Revizyon 71: okumanın alındığı sıradaki etkin yarış görevi (boş = görev yok). Ham okuma tablosuna dokunulmaz.
            CREATE TABLE IF NOT EXISTS chip_read_race (
                read_id INTEGER PRIMARY KEY REFERENCES chip_reads(id),
                race_uid TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_chip_read_race ON chip_read_race(race_uid, read_id);
            -- Revizyon 73: okumanın ALINDIĞI sıradaki kontrol noktası. Sonraki görev değişiklikleri eski okumaları başka noktaya bağlayamaz.
            CREATE TABLE IF NOT EXISTS chip_read_point (
                read_id INTEGER PRIMARY KEY REFERENCES chip_reads(id),
                point_uid TEXT NOT NULL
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
                ready ? "Yerel veritabanı hazır." : $"Bilinmeyen şema sürümü: {schema}.");
        }
        catch (SqliteException ex)
        {
            return new(false, paths.Database, 0, 0, FreeBytes(), "Yerel veritabanı açılamadı: " + ex.Message);
        }
    }

    // Revizyon 71: ham okuma kaydı + Client özeti. Sayaç yarış başına bellekte tutulur; ilk istekte dosyadan sayılır.
    private readonly Lock _readsGate = new();
    private readonly Dictionary<string, long> _counts = new(StringComparer.Ordinal);

    /// <summary>Ham satırları tek işlemde ekler (yalnızca INSERT).</summary>
    public void AppendReads(IReadOnlyList<ChipRow> rows)
    {
        if (rows.Count == 0) return;
        lock (_readsGate)
        {
            using var c = new SqliteConnection(ConnectionString);
            c.Open();
            using var tx = c.BeginTransaction();
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO chip_reads(reader_key, raw_line, chip, reader_time, received_utc) VALUES ($k, $r, $c, $t, $u);
                INSERT INTO chip_read_race(read_id, race_uid) VALUES (last_insert_rowid(), $race);
                INSERT INTO chip_read_point(read_id, point_uid) SELECT last_insert_rowid(), $point WHERE $point <> '';
                """;
            foreach (var name in new[] { "$k", "$r", "$c", "$t", "$u", "$race", "$point" }) cmd.Parameters.AddWithValue(name, "");
            foreach (var row in rows)
            {
                cmd.Parameters["$k"].Value = row.ReaderKey;
                cmd.Parameters["$r"].Value = row.RawLine;
                cmd.Parameters["$c"].Value = row.Chip;
                cmd.Parameters["$t"].Value = row.ReaderTime;
                cmd.Parameters["$u"].Value = row.ReceivedUtc.ToString("O");
                cmd.Parameters["$race"].Value = row.RaceUid;
                cmd.Parameters["$point"].Value = row.PointUid;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
            foreach (var g in rows.Where(r => r.Chip.Length > 0).GroupBy(r => r.RaceUid))
                if (_counts.TryGetValue(g.Key, out long n)) _counts[g.Key] = n + g.Count();
        }
    }

    /// <summary>Etkin yarıştaki chip okuması sayısı ve son okumalar (en yeni önce).</summary>
    public (long Count, IReadOnlyList<ChipView> Last) Reads(string raceUid, int max)
    {
        lock (_readsGate)
        {
            using var c = new SqliteConnection(ConnectionString);
            c.Open();
            if (!_counts.TryGetValue(raceUid, out long count))
            {
                using var total = c.CreateCommand();
                total.CommandText = "SELECT COUNT(*) FROM chip_read_race x JOIN chip_reads r ON r.id = x.read_id WHERE x.race_uid = $race AND r.chip <> '';";
                total.Parameters.AddWithValue("$race", raceUid);
                _counts[raceUid] = count = Convert.ToInt64(total.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
            }
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                SELECT r.chip, r.reader_time, r.reader_key FROM chip_read_race x JOIN chip_reads r ON r.id = x.read_id
                WHERE x.race_uid = $race AND r.chip <> '' ORDER BY x.read_id DESC LIMIT $max;
                """;
            cmd.Parameters.AddWithValue("$race", raceUid);
            cmd.Parameters.AddWithValue("$max", max);
            var list = new List<ChipView>();
            using var rd = cmd.ExecuteReader();
            while (rd.Read()) list.Add(new ChipView(count - list.Count, rd.GetString(0), rd.GetString(1), rd.GetString(2)));
            return (count, list);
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
