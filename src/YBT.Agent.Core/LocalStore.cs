using Microsoft.Data.Sqlite;

namespace Ybt.Agent.Core;

/// <summary>Yerel deponun gerçek durumu (uydurma sayı yok).</summary>
public sealed record LocalStoreInfo(bool Ready, string Path, int SchemaVersion, long FileBytes, long? FreeDiskBytes, string Message);

/// <summary>Revizyon 71: depoya yazılacak ham satır (chip boş = chip kaydı değil / sağlaması hatalı).</summary>
public sealed record ChipRow(string ReaderKey, string RawLine, string Chip, string ReaderTime, DateTime ReceivedUtc, string RaceUid, string PointUid = "", string Attempt = "");

/// <summary>Revizyon 71: Client tablosundaki bir okuma. Zaman reader'ın ürettiği orijinal zamandır. Revizyon 92: merkeze aktarım durumu
/// (<see cref="TransferStates"/>; boş = bekliyor).</summary>
public sealed record ChipView(long No, string Chip, string ReaderTime, string ReaderKey, string Transfer = "");

/// <summary>Revizyon 92: merkeze gönderilecek okuma (Agent'ın yerel numarası ile).</summary>
public sealed record PendingRead(long Id, string RaceUid, string PointUid, string ReaderKey, string Chip, string ReaderTime, string RawLine, DateTime ReceivedUtc);

/// <summary>Revizyon 96 (2. aşama): Web Admin "son chip okumaları" satırı (ham satır içermez).</summary>
public sealed record ReaderReadView(long No, string Chip, string ReaderTime, DateTime? ReceivedUtc, string Transfer);

/// <summary>Revizyon 92: etkin yarışın aktarım sayaçları (gerçek veritabanı sayımı).</summary>
public sealed record TransferCounts(long Sent, long Pending, long Rejected, DateTime? LastReceivedUtc);

/// <summary>Revizyon 92: <c>transfer_state.state</c> değerleri.</summary>
public static class TransferStates
{
    public const string Sent = "sent";
    public const string Rejected = "rejected";
}

/// <summary>
/// Revizyon 62 / 71: Agent'ın yerel SQLite deposu (<c>Data\agent.db</c>, WAL). Atanmış reader'lardan gelen ham satırlar burada saklanır
/// (Revizyon 92: merkeze aktarım durumu <c>transfer_state</c> tablosunda). Kurallar (bağlayıcı): ham okuma yalnızca EKLENİR, silinmez / değiştirilmez; aktarım durumu ayrı tabloda tutulur. Güncelleme / yeniden kurulum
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
            -- Revizyon 92: okumanın ALINDIĞI sıradaki yarış denemesi imzası (ör. "10K:2"). Client sayaçları etkin denemeye göre süzülür; ham okuma değişmez.
            CREATE TABLE IF NOT EXISTS chip_read_attempt (
                read_id INTEGER PRIMARY KEY REFERENCES chip_reads(id),
                attempt TEXT NOT NULL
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
                INSERT INTO chip_read_attempt(read_id, attempt) SELECT MAX(id), $att FROM chip_reads WHERE $att <> '';
                """;
            foreach (var name in new[] { "$k", "$r", "$c", "$t", "$u", "$race", "$point", "$att" }) cmd.Parameters.AddWithValue(name, "");
            foreach (var row in rows)
            {
                cmd.Parameters["$k"].Value = row.ReaderKey;
                cmd.Parameters["$r"].Value = row.RawLine;
                cmd.Parameters["$c"].Value = row.Chip;
                cmd.Parameters["$t"].Value = row.ReaderTime;
                cmd.Parameters["$u"].Value = row.ReceivedUtc.ToString("O");
                cmd.Parameters["$race"].Value = row.RaceUid;
                cmd.Parameters["$point"].Value = row.PointUid;
                cmd.Parameters["$att"].Value = row.Attempt;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
            foreach (var g in rows.Where(r => r.Chip.Length > 0).GroupBy(r => CountKey(r.RaceUid, r.Attempt)))
                if (_counts.TryGetValue(g.Key, out long n)) _counts[g.Key] = n + g.Count();
        }
    }

    private static string CountKey(string raceUid, string attempt) => raceUid + "|" + attempt;

    // Etkin yarış + etkin deneme süzgeci (Revizyon 92). Denemesi kaydedilmemiş okuma "" denemesidir.
    private const string AttemptFilter = "x.race_uid = $race AND COALESCE((SELECT a.attempt FROM chip_read_attempt a WHERE a.read_id = r.id), '') = $att AND r.chip <> ''";

    /// <summary>Etkin yarıştaki (Revizyon 92: ve etkin denemedeki) chip okuması sayısı ve son okumalar (en yeni önce).</summary>
    public (long Count, IReadOnlyList<ChipView> Last) Reads(string raceUid, int max, string attempt = "")
    {
        lock (_readsGate)
        {
            using var c = new SqliteConnection(ConnectionString);
            c.Open();
            string key = CountKey(raceUid, attempt);
            if (!_counts.TryGetValue(key, out long count))
            {
                using var total = c.CreateCommand();
                total.CommandText = $"SELECT COUNT(*) FROM chip_read_race x JOIN chip_reads r ON r.id = x.read_id WHERE {AttemptFilter};";
                total.Parameters.AddWithValue("$race", raceUid);
                total.Parameters.AddWithValue("$att", attempt);
                _counts[key] = count = Convert.ToInt64(total.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
            }
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT r.chip, r.reader_time, r.reader_key, COALESCE(t.state, '') FROM chip_read_race x JOIN chip_reads r ON r.id = x.read_id "
                + $"LEFT JOIN transfer_state t ON t.read_id = r.id WHERE {AttemptFilter} ORDER BY x.read_id DESC LIMIT $max;";
            cmd.Parameters.AddWithValue("$race", raceUid);
            cmd.Parameters.AddWithValue("$att", attempt);
            cmd.Parameters.AddWithValue("$max", max);
            var list = new List<ChipView>();
            using var rd = cmd.ExecuteReader();
            while (rd.Read()) list.Add(new ChipView(count - list.Count, rd.GetString(0), rd.GetString(1), rd.GetString(2), rd.GetString(3)));
            return (count, list);
        }
    }

    // ===================================================================== Revizyon 92: merkeze aktarım kuyruğu

    // Gönderilecek okuma: chip kaydı (sağlaması doğru), alındığı sırada etkin yarış görevi var, henüz aktarım durumu yok. Ham okuma tablosu DEĞİŞMEZ.
    private const string PendingWhere = "r.chip <> '' AND x.race_uid <> '' AND NOT EXISTS (SELECT 1 FROM transfer_state t WHERE t.read_id = r.id)";

    /// <summary>Gönderilmeyi bekleyen en eski okumalar (yerel numara sırasıyla).</summary>
    public IReadOnlyList<PendingRead> PendingTransfer(int max)
    {
        lock (_readsGate)
        {
            using var c = new SqliteConnection(ConnectionString);
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT r.id, x.race_uid, COALESCE(p.point_uid, ''), r.reader_key, r.chip, r.reader_time, r.raw_line, r.received_utc "
                + "FROM chip_reads r JOIN chip_read_race x ON x.read_id = r.id LEFT JOIN chip_read_point p ON p.read_id = r.id "
                + $"WHERE {PendingWhere} ORDER BY r.id LIMIT $max;";
            cmd.Parameters.AddWithValue("$max", max);
            var list = new List<PendingRead>();
            using var rd = cmd.ExecuteReader();
            while (rd.Read())
                list.Add(new PendingRead(rd.GetInt64(0), rd.GetString(1), rd.GetString(2), rd.GetString(3), rd.GetString(4), rd.GetString(5), rd.GetString(6),
                    ParseUtc(rd.GetString(7)) ?? DateTime.UtcNow));
            return list;
        }
    }

    /// <summary>Sunucunun yanıtına göre aktarım durumunu yazar (yalnızca <c>transfer_state</c>; ham okuma değişmez).</summary>
    public void MarkTransfer(IReadOnlyCollection<long> ids, string state)
    {
        if (ids.Count == 0) return;
        lock (_readsGate)
        {
            using var c = new SqliteConnection(ConnectionString);
            c.Open();
            using var tx = c.BeginTransaction();
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR REPLACE INTO transfer_state(read_id, state, updated_utc) SELECT $id, $s, $u WHERE EXISTS (SELECT 1 FROM chip_reads WHERE id = $id);";
            cmd.Parameters.AddWithValue("$id", 0L);
            cmd.Parameters.AddWithValue("$s", state);
            cmd.Parameters.AddWithValue("$u", DateTime.UtcNow.ToString("O"));
            foreach (long id in ids)
            {
                cmd.Parameters["$id"].Value = id;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <summary>Etkin yarışın (ve denemenin) aktarım sayaçları ve son okumanın alınma zamanı.</summary>
    public TransferCounts Transfer(string raceUid, string attempt = "")
    {
        lock (_readsGate)
        {
            using var c = new SqliteConnection(ConnectionString);
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT COALESCE(SUM(CASE WHEN t.state = 'sent' THEN 1 ELSE 0 END), 0), "
                + "COALESCE(SUM(CASE WHEN t.state IS NULL THEN 1 ELSE 0 END), 0), "
                + "COALESCE(SUM(CASE WHEN t.state = 'rejected' THEN 1 ELSE 0 END), 0), MAX(r.received_utc) "
                + "FROM chip_read_race x JOIN chip_reads r ON r.id = x.read_id LEFT JOIN transfer_state t ON t.read_id = r.id "
                + $"WHERE x.race_uid <> '' AND {AttemptFilter};";
            cmd.Parameters.AddWithValue("$race", raceUid);
            cmd.Parameters.AddWithValue("$att", attempt);
            using var rd = cmd.ExecuteReader();
            rd.Read();
            return new TransferCounts(rd.GetInt64(0), rd.GetInt64(1), rd.GetInt64(2), rd.IsDBNull(3) ? null : ParseUtc(rd.GetString(3)));
        }
    }

    /// <summary>
    /// Revizyon 103: yerel GEÇEN SPORCU sayımı için yarışın chip okumaları — <paramref name="afterId"/>'den sonraki en çok <paramref name="max"/> kayıt,
    /// yerel numara sırasıyla; alındığı andaki nokta ve deneme imzasıyla. Yalnızca okur.
    /// </summary>
    public IReadOnlyList<PassedRead> ReadsForCount(string raceUid, long afterId, int max)
    {
        lock (_readsGate)
        {
            using var c = new SqliteConnection(ConnectionString);
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT r.id, r.chip, r.reader_time, COALESCE(p.point_uid, ''), COALESCE(a.attempt, '') FROM chip_read_race x "
                + "JOIN chip_reads r ON r.id = x.read_id LEFT JOIN chip_read_point p ON p.read_id = r.id LEFT JOIN chip_read_attempt a ON a.read_id = r.id "
                + "WHERE x.race_uid = $race AND x.read_id > $after AND r.chip <> '' ORDER BY x.read_id LIMIT $max;";
            cmd.Parameters.AddWithValue("$race", raceUid);
            cmd.Parameters.AddWithValue("$after", afterId);
            cmd.Parameters.AddWithValue("$max", Math.Clamp(max, 1, 100_000));
            var list = new List<PassedRead>();
            using var rd = cmd.ExecuteReader();
            while (rd.Read()) list.Add(new PassedRead(rd.GetInt64(0), rd.GetString(1), rd.GetString(2), rd.GetString(3), rd.GetString(4)));
            return list;
        }
    }

    /// <summary>Revizyon 96 (2. aşama): bir reader'ın son chip okumaları (en yeni önce; yalnızca okur). Ham satır döndürülmez.</summary>
    public IReadOnlyList<ReaderReadView> LastReadsOf(string readerKey, int max)
    {
        lock (_readsGate)
        {
            using var c = new SqliteConnection(ConnectionString);
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT r.id, r.chip, r.reader_time, r.received_utc, COALESCE(t.state, '') FROM chip_reads r "
                + "LEFT JOIN transfer_state t ON t.read_id = r.id WHERE r.reader_key = $k AND r.chip <> '' ORDER BY r.id DESC LIMIT $max;";
            cmd.Parameters.AddWithValue("$k", readerKey);
            cmd.Parameters.AddWithValue("$max", Math.Clamp(max, 1, 200));
            var list = new List<ReaderReadView>();
            using var rd = cmd.ExecuteReader();
            while (rd.Read()) list.Add(new ReaderReadView(rd.GetInt64(0), rd.GetString(1), rd.GetString(2), ParseUtc(rd.GetString(3)), rd.GetString(4)));
            return list;
        }
    }

    private static DateTime? ParseUtc(string text) =>
        DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var u) ? u.ToUniversalTime() : null;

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
