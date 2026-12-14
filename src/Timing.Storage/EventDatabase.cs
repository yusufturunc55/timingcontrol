using System.Globalization;
using Microsoft.Data.Sqlite;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Storage;

public sealed record RawRead(
    int ReaderId,
    Guid SessionId,
    string RawLine,
    RecordKind Kind,
    bool LrcOk,
    string? TagId,
    DateTime? ReaderTime,
    string? SeenFlag,
    DateTime PcReceivedUtc,
    long PcMonotonicTicks);

/// <summary>Revizyon 25: reader / kaynak grubunun okuma özeti (<see cref="EventDatabase.ReadStatsForReaders"/>).</summary>
/// <param name="RawRows">Ham chip satırı sayısı (tüm kaynaklar; aynı geçiş iki kaynakta varsa iki kez).</param>
/// <param name="DistinctReads">Mükerrersiz chip okuması (chip + reader zamanı).</param>
/// <param name="DistinctChips">Benzersiz chip sayısı (sporcu sayısı DEĞİLDİR; bilinmeyen chip de sayılır).</param>
/// <param name="LastReaderTime">En geç gerçek chip geçiş zamanı (reader saati).</param>
public sealed record ReaderReadStats(long RawRows, long DistinctReads, long DistinctChips, DateTime? LastReaderTime);

public sealed record StoredRead(
    long Seq,
    int ReaderId,
    string RawLine,
    RecordKind Kind,
    bool LrcOk,
    string? TagId,
    DateTime? ReaderTime,
    string? SeenFlag,
    DateTime PcReceivedUtc);

/// <summary>Revizyon 15-B: sonradan içe aktarılan geçiş dosyası (çevrimdışı Start / TP / Finish reader kaydı). Dosya içeriği değiştirilmez.</summary>
public sealed record PassImport(int Id, int ReaderId, int PointId, string FileName, string SourcePath, string Sha256, DateTime ImportedUtc,
    int Lines, int Added, int Duplicates, int Skipped, string Note);

/// <summary>Revizyon 15-B: reader saatinin elle doğrulanması (ör. referans saatle karşılaştırma). Zamanlar düzeltilmez; yalnızca kayıt.</summary>
/// <param name="OffsetMs">Reader saati − referans saat (ms; + = reader ileride).</param>
public sealed record ClockCheck(int Id, int ReaderId, DateTime CheckedUtc, long OffsetMs, string Method, string Note);

/// <param name="SourceFolder">Revizyon 20-B: yarış eski program klasöründen oluşturulduysa o klasör (meta "legacy_source"); değilse null.</param>
/// <param name="Damaged">Revizyon 21: yarış klasöründeki YBT.db okunamadı (bozuk ya da yarım); açılırken kurtarma önerilir.</param>
/// <param name="EventId">Revizyon 21: yarışın benzersiz sistem kimliği (meta "event_id").</param>
public sealed record EventInfo(string Path, string Name, DataClass DataClass, DateTime CreatedUtc, string? SourceFolder = null,
    bool Damaged = false, string? EventId = null, string? MigratedFrom = null)
{
    /// <summary>Revizyon 21: önceki sürümün tek dosyalık (.tcc) yarışı mı (yarış klasörü yok)?</summary>
    public bool IsOldVersionFile => Folder is null;

    /// <summary>Yarış klasörü (YBT.db ise); tek dosyalık eski .tcc yarışında null.</summary>
    public string? Folder => RaceFolder.FolderOf(Path);
}

/// <summary>
/// Revizyon 21: ReaderData klasöründe işlenmiş dosya kaydı. Dosya içeriğinin SHA-256 özeti ile tutulur: aynı içerik başka adla
/// kopyalansa da yeniden işlenmez; içerik değişirse (yeni satırlar) yeniden okunur ve yalnızca yeni ham satırlar eklenir.
/// </summary>
/// <param name="RelPath">Yarış klasörüne göre göreli yol.</param>
public sealed record ReaderFileRecord(int Id, string RelPath, string Sha256, long SizeBytes, long WriteTicks, DateTime ProcessedUtc,
    int Lines, int Added, int Duplicates, int Unknown, int Unassigned, string Note);

/// <summary>
/// Revizyon 21: bir ölçüm noktasına güvenle atanamayan ham okuma (tanımsız / belirsiz nokta, sporcunun mesafesinde olmayan nokta,
/// hatalı paket). Ham satır silinmez; uyarı listesinde gösterilir. Sonradan atanabilirse (ör. chip Tag List'e eklendi) çözülür.
/// </summary>
public sealed record UnassignedRead(long Id, string RawLine, string PointName, string RaceName, string? TagId, DateTime? ReaderTime,
    string Source, string Reason, DateTime CreatedUtc, bool Resolved);

/// <summary>Yarışa bağlı Tag List dosyasının kaydı (içerik ayrıca, bayt bayt saklanır).</summary>
public sealed record TagListFile(int Id, string FileName, string SourcePath, long SizeBytes, string Sha256, DateTime ImportedUtc);

/// <summary>
/// Bir yarışın tüm verisini tutan tek dosyalık SQLite veritabanı (.tcc).
///  • Dosya tek bir veri sınıfına aittir (GERÇEK ya da SİMÜLASYON); oluşturulurken belirlenir, değiştirilemez.
///  • Ham okumalar yalnızca eklenir; güncelleme ve silme tetikleyicilerle engellidir.
///  • Her değişiklik anında diske yazılır (WAL + tam eşitleme); ayrıca "kaydet" adımı yoktur.
/// </summary>
public sealed partial class EventDatabase : IDisposable
{
    public const string Extension = ".tcc";
    public const int SchemaVersion = 17;

    /// <summary>Revizyon 21: yarış önceki sürümün tek dosyalık yarışından klasör yapısına geçirildiyse kaynak dosyanın tam yolu.</summary>
    public const string MigratedFromKey = "migrated_from";

    private readonly SqliteConnection _c;
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, long> _sessionIds = [];
    private long _rawCount;

    private EventDatabase(string path, SqliteConnection connection)
    {
        Path = path;
        _c = connection;
    }

    public string Path { get; }
    public string Name { get; private set; } = "";
    public DataClass DataClass { get; private set; }
    public DateTime CreatedUtc { get; private set; }

    public long RawCount
    {
        get { lock (_gate) return _rawCount; }
    }

    public static EventDatabase Create(string path, string name, DataClass dataClass)
    {
        if (File.Exists(path)) throw new IOException($"Bu dosya zaten var: {path}");
        string? dir = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var db = new EventDatabase(path, OpenConnection(path, SqliteOpenMode.ReadWriteCreate));
        db.Exec(Schema);
        db.Exec(TagListSchema);
        db.Exec(GroupSchema);
        db.Exec(CourseSchema);
        db.Exec(LapColumns);
        db.Exec(LayoutColumn);
        db.Exec(OfflineSchema);
        db.Exec(GroupGunColumn);
        db.Exec(ReaderDataSchema);
        db.Exec(AssistantSchema);
        db.Exec(Revision34Schema);
        db.Exec(StartWindowColumn);
        db.Exec(Revision41Schema);
        db.Exec(Revision74AthleteColumns);
        db.Exec(Revision74Schema);
        db.Exec(Revision91AthleteColumns);
        db.Exec("INSERT INTO meta(key,value) VALUES ('schema_version','17'), ('name',$a), ('data_class',$b), ('created_utc',$c), ('event_id',$d);",
            name, ClassName(dataClass), DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture), Guid.NewGuid().ToString("D"));
        db.LoadMeta();
        return db;
    }

    /// <summary>Revizyon 21: yarışın benzersiz sistem kimliği. Eski dosyada yoksa bir kez üretilip yazılır.</summary>
    public string EventId
    {
        get
        {
            if (GetSetting("event_id") is { Length: > 0 } id) return id;
            id = Guid.NewGuid().ToString("D");
            SetSetting("event_id", id);
            return id;
        }
    }

    public static EventDatabase Open(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Yarış dosyası bulunamadı.", path);
        var db = new EventDatabase(path, OpenConnection(path, SqliteOpenMode.ReadWrite));
        try
        {
            db.Migrate();
            db.LoadMeta();
        }
        catch
        {
            db._c.Dispose();
            throw;
        }
        return db;
    }

    /// <summary>Eski sürümle oluşturulmuş dosyayı güncel şemaya yükseltir. Sütun/tablo ekler; sporcu, chip ve ham okuma silinmez (şema 7 dönüşümü: <see cref="MigrateToGroups"/>).</summary>
    private void Migrate()
    {
        int version = int.Parse(GetSetting("schema_version") ?? "1", CultureInfo.InvariantCulture);
        if (version > SchemaVersion)
        {
            throw new InvalidOperationException(
                $"Bu yarış dosyası daha yeni bir program sürümüyle oluşturulmuş (şema {version}). Programı güncelleyin.");
        }
        if (version < 2)
        {
            Exec("""
                BEGIN;
                ALTER TABLE races ADD COLUMN cooldown_seconds INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE points ADD COLUMN cooldown_seconds INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE readers ADD COLUMN device_id TEXT NOT NULL DEFAULT '';
                ALTER TABLE readers ADD COLUMN stream_kind INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE readers ADD COLUMN auto_reconnect INTEGER NOT NULL DEFAULT 1;
                ALTER TABLE readers ADD COLUMN connect_timeout_s INTEGER NOT NULL DEFAULT 5;
                UPDATE meta SET value='2' WHERE key='schema_version';
                COMMIT;
                """);
        }
        if (version < 3)
        {
            Exec("""
                BEGIN;
                CREATE TABLE IF NOT EXISTS tag_list_files (
                  id INTEGER PRIMARY KEY AUTOINCREMENT, file_name TEXT NOT NULL, source_path TEXT NOT NULL, size_bytes INTEGER NOT NULL,
                  sha256 TEXT NOT NULL, imported_utc_ticks INTEGER NOT NULL, content BLOB NOT NULL);
                CREATE TRIGGER IF NOT EXISTS tag_list_files_no_update BEFORE UPDATE ON tag_list_files
                BEGIN SELECT RAISE(ABORT, 'Tag List dosyasi degistirilemez'); END;
                UPDATE meta SET value='3' WHERE key='schema_version';
                COMMIT;
                """);
        }
        if (version < 4)
        {
            // Revizyon 02: reader'ın bağlı olduğu bilgisayar ve atanan yarış (yalnızca sütun eklenir, veri silinmez).
            Exec("""
                BEGIN;
                ALTER TABLE readers ADD COLUMN computer_name TEXT NOT NULL DEFAULT '';
                ALTER TABLE readers ADD COLUMN computer_ip TEXT NOT NULL DEFAULT '';
                ALTER TABLE readers ADD COLUMN race_id INTEGER NOT NULL DEFAULT 0;
                CREATE INDEX IF NOT EXISTS ix_raw_reader ON raw_reads (reader_id, local_seq);
                UPDATE meta SET value='4' WHERE key='schema_version';
                COMMIT;
                """);
        }
        if (version < 5)
        {
            // Revizyon 03: doğum tarihi/yılı, onaylanan Tag List kayıtları ve onay geçmişi (yalnızca ekleme).
            // Sütun zaten varsa (kısmen yükseltilmiş dosya) tekrar eklenmez.
            string addBirth = HasColumn("athletes", "birth") ? "" : "ALTER TABLE athletes ADD COLUMN birth TEXT NOT NULL DEFAULT ''; ";
            Exec("BEGIN; " + addBirth + TagListSchema + " UPDATE meta SET value='5' WHERE key='schema_version'; COMMIT;");
        }
        if (version < 6)
        {
            // Revizyon 06: mesafe türü (0 = parkur mesafesi, 1 = yarış grubu). Yalnızca sütun eklenir; mevcut mesafeler parkur mesafesi sayılır.
            string addKind = HasColumn("races", "kind") ? "" : "ALTER TABLE races ADD COLUMN kind INTEGER NOT NULL DEFAULT 0; ";
            Exec("BEGIN; " + addKind + "UPDATE meta SET value='6' WHERE key='schema_version'; COMMIT;");
        }
        if (version < 7) MigrateToGroups();
        if (version < 8)
        {
            // Revizyon 10: mesafe parkurları (Start, TP, Finish; mesafeye özel sıra ve km). Yalnızca tablo eklenir.
            Exec("BEGIN; " + CourseSchema + " UPDATE meta SET value='8' WHERE key='schema_version'; COMMIT;");
        }
        if (version < 9)
        {
            // Revizyon 15: mesafe başına ara süre gösterimi ve etap sınırları. Yalnızca sütun eklenir (varsayılanlar eski davranış).
            string add = HasColumn("races", "lap_type") ? "" : LapColumns;
            Exec("BEGIN; " + add + " UPDATE meta SET value='9' WHERE key='schema_version'; COMMIT;");
        }
        if (version < 10)
        {
            // Revizyon 15-B: Start / Finish yerleşimi, geçiş dosyası içe aktarma kayıtları ve reader saat kontrolleri (yalnızca ekleme).
            string add = HasColumn("races", "start_finish_layout") ? "" : LayoutColumn;
            Exec("BEGIN; " + add + OfflineSchema + " UPDATE meta SET value='10' WHERE key='schema_version'; COMMIT;");
        }
        if (version < 11)
        {
            // Revizyon 21: yarış grubu resmi startı, işlenmiş ReaderData dosyaları ve atanamayan okumalar (yalnızca ekleme).
            string add = HasColumn("race_groups", "gun_ticks") ? "" : GroupGunColumn;
            Exec("BEGIN; " + add + ReaderDataSchema + " UPDATE meta SET value='11' WHERE key='schema_version'; COMMIT;");
        }
        if (version < 12)
        {
            // Revizyon 26: tahmini geçişler, asistan işlemleri ve sohbet geçmişi (yalnızca ekleme; ham okumalara dokunulmaz).
            Exec("BEGIN; " + AssistantSchema + " UPDATE meta SET value='12' WHERE key='schema_version'; COMMIT;");
        }
        if (version < 13)
        {
            // Revizyon 34: manuel geçiş işlem bilgisi ve ödül kuralları (yalnızca ekleme; manuel ve ham kayıtlar silinmez).
            Exec("BEGIN; " + Revision34Schema + " UPDATE meta SET value='13' WHERE key='schema_version'; COMMIT;");
        }
        if (version < 14)
        {
            // Revizyon 36: mesafeye özel Start Geçiş Penceresi (0 = yarışın genel değeri). Yalnızca sütun eklenir; ham okumalar değişmez.
            string add = HasColumn("races", "start_window_seconds") ? "" : StartWindowColumn;
            Exec("BEGIN; " + add + " UPDATE meta SET value='14' WHERE key='schema_version'; COMMIT;");
        }
        if (version < 15)
        {
            // Revizyon 41: kurulum sihirbazı — bilgisayarlar ve mesafe kurulum bilgisi (planlanan start, ödül dayanağı). Yalnızca tablo eklenir.
            Exec("BEGIN; " + Revision41Schema + " UPDATE meta SET value='15' WHERE key='schema_version'; COMMIT;");
        }
        if (version < 16)
        {
            // Revizyon 74: sporcu e-posta / telefon / şehir / ilçe / ek sütunlar ve kalıcı geri alma geçmişi. Yalnızca sütun ve tablo eklenir;
            // mevcut sporcu kayıtları değişmez (yeni alanlar boş).
            string add = HasColumn("athletes", "email") ? "" : Revision74AthleteColumns;
            Exec("BEGIN; " + add + Revision74Schema + " UPDATE meta SET value='16' WHERE key='schema_version'; COMMIT;");
        }
        if (version < 17)
        {
            // Revizyon 91: StartList "Sıra No" ve "İkinci Ad" sütunları. Yalnızca sütun eklenir; mevcut sporcu kayıtları değişmez (boş).
            string add = HasColumn("athletes", "seq_no") ? "" : Revision91AthleteColumns;
            Exec("BEGIN; " + add + " UPDATE meta SET value='17' WHERE key='schema_version'; COMMIT;");
        }
    }

    /// <summary>Revizyon 36: mesafeye özel Start Geçiş Penceresi (saniye; 0 = yarışın genel değeri, meta <c>start_window_seconds</c>).</summary>
    private const string StartWindowColumn = "ALTER TABLE races ADD COLUMN start_window_seconds INTEGER NOT NULL DEFAULT 0;";

    /// <summary>Revizyon 21: yarış grubunun resmi start zamanı (yerel saat, ticks); boşsa mesafenin startı kullanılır.</summary>
    private const string GroupGunColumn = "ALTER TABLE race_groups ADD COLUMN gun_ticks INTEGER;";

    /// <summary>Revizyon 21: ReaderData klasöründen işlenen dosyalar ve hiçbir noktaya güvenle atanamayan ham okumalar (silinmez).</summary>
    private const string ReaderDataSchema = """
        CREATE TABLE IF NOT EXISTS reader_files (
          id INTEGER PRIMARY KEY AUTOINCREMENT, rel_path TEXT NOT NULL, sha256 TEXT NOT NULL, size_bytes INTEGER NOT NULL,
          write_ticks INTEGER NOT NULL, processed_utc_ticks INTEGER NOT NULL, lines INTEGER NOT NULL, added INTEGER NOT NULL,
          duplicates INTEGER NOT NULL, unknown INTEGER NOT NULL, unassigned INTEGER NOT NULL, note TEXT NOT NULL DEFAULT '');
        CREATE INDEX IF NOT EXISTS ix_reader_files_sha ON reader_files (sha256);
        CREATE TRIGGER IF NOT EXISTS reader_files_no_delete BEFORE DELETE ON reader_files
        BEGIN SELECT RAISE(ABORT, 'Islenmis dosya kayitlari silinemez'); END;
        CREATE TABLE IF NOT EXISTS unassigned_reads (
          id INTEGER PRIMARY KEY AUTOINCREMENT, raw_line TEXT NOT NULL, point_name TEXT NOT NULL, race_name TEXT NOT NULL DEFAULT '',
          tag_id TEXT, reader_time_ticks INTEGER, source TEXT NOT NULL, reason TEXT NOT NULL, created_utc_ticks INTEGER NOT NULL,
          resolved INTEGER NOT NULL DEFAULT 0);
        CREATE UNIQUE INDEX IF NOT EXISTS ux_unassigned ON unassigned_reads (raw_line, point_name);
        CREATE TRIGGER IF NOT EXISTS unassigned_reads_no_delete BEFORE DELETE ON unassigned_reads
        BEGIN SELECT RAISE(ABORT, 'Atanamayan okumalar silinemez'); END;
        """;

    /// <summary>Revizyon 15-B: 0 = Start ve Finish farklı lokasyonda (ayrı noktalar; önceki davranış), 1 = aynı halı.</summary>
    private const string LayoutColumn = "ALTER TABLE races ADD COLUMN start_finish_layout INTEGER NOT NULL DEFAULT 0;";

    /// <summary>Revizyon 15-B: içe aktarılan geçiş dosyaları ve reader saat kontrolleri (silinmez, güncellenmez).</summary>
    private const string OfflineSchema = """
        CREATE TABLE IF NOT EXISTS pass_imports (
          id INTEGER PRIMARY KEY AUTOINCREMENT, reader_id INTEGER NOT NULL, point_id INTEGER NOT NULL, file_name TEXT NOT NULL,
          source_path TEXT NOT NULL, sha256 TEXT NOT NULL, imported_utc_ticks INTEGER NOT NULL, lines INTEGER NOT NULL,
          added INTEGER NOT NULL, duplicates INTEGER NOT NULL, skipped INTEGER NOT NULL, note TEXT NOT NULL DEFAULT '');
        CREATE TABLE IF NOT EXISTS reader_clock_checks (
          id INTEGER PRIMARY KEY AUTOINCREMENT, reader_id INTEGER NOT NULL, checked_utc_ticks INTEGER NOT NULL,
          offset_ms INTEGER NOT NULL, method TEXT NOT NULL, note TEXT NOT NULL DEFAULT '');
        CREATE TRIGGER IF NOT EXISTS reader_clock_checks_no_update BEFORE UPDATE ON reader_clock_checks
        BEGIN SELECT RAISE(ABORT, 'Saat kontrol kayitlari degistirilemez'); END;
        """;

    /// <summary>
    /// Revizyon 15: lap_type (0 = Cumulative, 1 = Lap Time), split_base (0 = Gun Time, 1 = Mat Time başlangıcı),
    /// max_lap_seconds (0 = sınır yok), lap_distance_m (0 = tur mesafesi kuralı yok). Varsayılanlar önceki davranıştır.
    /// </summary>
    private const string LapColumns = """
        ALTER TABLE races ADD COLUMN lap_type INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE races ADD COLUMN split_base INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE races ADD COLUMN max_lap_seconds INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE races ADD COLUMN lap_distance_m INTEGER NOT NULL DEFAULT 0;
        """;

    /// <summary>Revizyon 10: parkur mesafesinin noktaları (fiziksel zaman noktasına başvuru + mesafeye özel sıra ve km).</summary>
    private const string CourseSchema = """
        CREATE TABLE IF NOT EXISTS course_points (
          race_id INTEGER NOT NULL, point_id INTEGER NOT NULL, sort_order INTEGER NOT NULL, distance_m INTEGER NOT NULL DEFAULT 0,
          PRIMARY KEY (race_id, point_id));
        """;

    /// <summary>
    /// Şema 7: parkur mesafesi, yarış grubu ve yaş kategorisi ayrı alanlar. Yarış grupları ayrı tabloya (race_groups),
    /// sporcunun grubu athletes.group_id sütununa yazılır. Şema 6'da "yarış grubu" türüyle (races.kind = 1) açılmış
    /// kayıtlar gruba dönüştürülür: o kayda bağlı sporcuların grubu korunur, parkur mesafesi bilinmediği için boş
    /// (0) kalır — tahmin edilmez. Sporcu, göğüs no, Chip ID ve ham okumalar silinmez. Tek işlemdir.
    /// </summary>
    private void MigrateToGroups()
    {
        lock (_gate)
        {
            bool addGroup = !HasColumn("athletes", "group_id");
            bool hasKind = HasColumn("races", "kind");
            using var tx = _c.BeginTransaction();
            void Run(string sql, params object?[] args)
            {
                using var cmd = Cmd(sql, args);
                cmd.Transaction = tx;
                cmd.ExecuteNonQuery();
            }
            if (addGroup) Run("ALTER TABLE athletes ADD COLUMN group_id INTEGER NOT NULL DEFAULT 0;");
            Run(GroupSchema);
            if (hasKind)
            {
                var old = new List<(int Id, string Name, int Sort)>();
                using (var cmd = Cmd("SELECT id,name,sort_order FROM races WHERE kind=1 ORDER BY sort_order,id;"))
                {
                    cmd.Transaction = tx;
                    using var r = cmd.ExecuteReader();
                    while (r.Read()) old.Add((r.GetInt32(0), r.GetString(1), r.GetInt32(2)));
                }
                int nextGroup = 1;
                foreach (var (id, name, sort) in old)
                {
                    Run("INSERT INTO race_groups(id,name,sort_order) VALUES ($a,$b,$c);", nextGroup, name, sort);
                    Run("UPDATE athletes SET group_id=$a, race_id=0 WHERE race_id=$b;", nextGroup, id);
                    Run("UPDATE readers SET race_id=0 WHERE race_id=$a;", id);
                    Run("DELETE FROM races WHERE id=$a;", id);
                    nextGroup++;
                }
                if (old.Count > 0) Run("INSERT INTO meta(key,value) VALUES ('migrated_groups',$a) ON CONFLICT(key) DO UPDATE SET value=excluded.value;", string.Join(", ", old.Select(o => o.Name)));
            }
            Run("UPDATE meta SET value='7' WHERE key='schema_version';");
            tx.Commit();
        }
    }

    /// <summary>Yarış grupları (Genel, Elite, Wheelchair…). Parkur mesafesinden bağımsızdır.</summary>
    private const string GroupSchema = "CREATE TABLE IF NOT EXISTS race_groups (id INTEGER PRIMARY KEY, name TEXT NOT NULL, sort_order INTEGER NOT NULL DEFAULT 0);";

    private bool HasColumn(string table, string column)
    {
        using var cmd = Cmd($"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name=$c;");
        cmd.Parameters.AddWithValue("$c", column);
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }

    /// <summary>Onaylanan Tag List chip kayıtları ve onay kaydı. Kayıtlar değiştirilemez ve silinemez.</summary>
    private const string TagListSchema = """
        CREATE TABLE IF NOT EXISTS tag_list_approvals (
          id INTEGER PRIMARY KEY AUTOINCREMENT, file_id INTEGER NOT NULL, mapping TEXT NOT NULL, summary TEXT NOT NULL,
          approved_utc_ticks INTEGER NOT NULL, created_count INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS tag_list_entries (
          id INTEGER PRIMARY KEY AUTOINCREMENT, approval_id INTEGER NOT NULL, chip_id TEXT NOT NULL, bib TEXT NOT NULL,
          read_count INTEGER NOT NULL, first_line INTEGER NOT NULL, conflict TEXT NOT NULL);
        CREATE TRIGGER IF NOT EXISTS tag_list_entries_no_update BEFORE UPDATE ON tag_list_entries
        BEGIN SELECT RAISE(ABORT, 'Tag List kayitlari degistirilemez'); END;
        CREATE TRIGGER IF NOT EXISTS tag_list_entries_no_delete BEFORE DELETE ON tag_list_entries
        BEGIN SELECT RAISE(ABORT, 'Tag List kayitlari silinemez'); END;
        CREATE TRIGGER IF NOT EXISTS tag_list_approvals_no_update BEFORE UPDATE ON tag_list_approvals
        BEGIN SELECT RAISE(ABORT, 'Tag List onay kaydi degistirilemez'); END;
        """;

    /// <summary>
    /// Açık veritabanının tutarlı bir kopyasını verilen dosyaya yazar (SQLite çevrimiçi yedekleme).
    /// Kayıt sürerken çağrılabilir; kaynağı değiştirmez. Hedef dosya varsa üzerine yazmaz.
    /// </summary>
    public void BackupTo(string destinationPath)
    {
        if (File.Exists(destinationPath)) throw new IOException($"Yedek dosyası zaten var: {destinationPath}");
        string? dir = System.IO.Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        lock (_gate)
        {
            using var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destinationPath, Pooling = false }.ToString());
            target.Open();
            _c.BackupDatabase(target);
        }
    }

    /// <summary>Dosyayı tam açmadan adını ve veri sınıfını okur. Okunamazsa null.</summary>
    public static EventInfo? Peek(string path)
    {
        try
        {
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false,
            }.ToString());
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT key, value FROM meta;";
            var meta = new Dictionary<string, string>();
            using var r = cmd.ExecuteReader();
            while (r.Read()) meta[r.GetString(0)] = r.GetString(1);
            return new EventInfo(path, meta["name"], meta["data_class"] == "SIM" ? DataClass.Sim : DataClass.Real,
                new DateTime(long.Parse(meta["created_utc"], CultureInfo.InvariantCulture), DateTimeKind.Utc), meta.GetValueOrDefault("legacy_source") is { Length: > 0 } src ? src : null,
                EventId: meta.GetValueOrDefault("event_id"), MigratedFrom: meta.GetValueOrDefault(MigratedFromKey) is { Length: > 0 } m ? m : null);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static SqliteConnection OpenConnection(string path, SqliteOpenMode mode)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());
        try
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; PRAGMA cache_size=-65536; PRAGMA temp_store=MEMORY;";
            cmd.ExecuteNonQuery();
            return c;
        }
        catch
        {
            // Revizyon 83: SQLite olmayan / bozuk dosyada açılan bağlantı kapatılmazsa dosya kilitli kalıyordu (silinemez / taşınamaz).
            c.Dispose();
            throw;
        }
    }

    private void LoadMeta()
    {
        Name = GetSetting("name") ?? "";
        DataClass = GetSetting("data_class") == "SIM" ? DataClass.Sim : DataClass.Real;
        CreatedUtc = new DateTime(long.Parse(GetSetting("created_utc") ?? "0", CultureInfo.InvariantCulture), DateTimeKind.Utc);
        _rawCount = Scalar("SELECT COALESCE(MAX(local_seq),0) FROM raw_reads;");
    }

    public static string ClassName(DataClass dataClass) => dataClass == DataClass.Sim ? "SIM" : "REAL";

    // ---------------- ayarlar ----------------
    public string? GetSetting(string key)
    {
        lock (_gate)
        {
            using var cmd = Cmd("SELECT value FROM meta WHERE key=$a;", key);
            return cmd.ExecuteScalar() as string;
        }
    }

    public void SetSetting(string key, string value)
    {
        if (key is "data_class" or "schema_version" or "created_utc")
        {
            throw new InvalidOperationException($"'{key}' değiştirilemez.");
        }
        Exec("INSERT INTO meta(key,value) VALUES ($a,$b) ON CONFLICT(key) DO UPDATE SET value=excluded.value;", key, value);
        if (key == "name") Name = value;
    }

    // ---------------- mesafeler ----------------
    public List<Race> GetRaces()
    {
        var list = new List<Race>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id,name,sort_order,distance_m,laps,gun_ticks,min_lap_seconds,cooldown_seconds,lap_type,split_base,max_lap_seconds,lap_distance_m,start_finish_layout,start_window_seconds FROM races ORDER BY sort_order,id;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new Race(r.GetInt32(0), r.GetString(1), r.GetInt32(2), r.GetDouble(3), r.GetInt32(4),
                    r.IsDBNull(5) ? null : new DateTime(r.GetInt64(5)), r.GetInt32(6), r.GetInt32(7),
                    (LapType)r.GetInt32(8), (SplitBase)r.GetInt32(9), r.GetInt32(10), r.GetDouble(11), (StartFinishLayout)r.GetInt32(12), r.GetInt32(13)));
            }
        }
        return list;
    }

    public Race SaveRace(Race race)
    {
        lock (_gate)
        {
            if (race.Id == 0) race = race with { Id = NextId("races") };
            Exec("""
                INSERT INTO races(id,name,sort_order,distance_m,laps,gun_ticks,min_lap_seconds,cooldown_seconds,lap_type,split_base,max_lap_seconds,lap_distance_m,start_finish_layout,start_window_seconds)
                VALUES ($a,$b,$c,$d,$e,$f,$g,$h,$i,$j,$k,$l,$m,$n)
                ON CONFLICT(id) DO UPDATE SET name=excluded.name, sort_order=excluded.sort_order, distance_m=excluded.distance_m,
                  laps=excluded.laps, gun_ticks=excluded.gun_ticks, min_lap_seconds=excluded.min_lap_seconds, cooldown_seconds=excluded.cooldown_seconds,
                  lap_type=excluded.lap_type, split_base=excluded.split_base, max_lap_seconds=excluded.max_lap_seconds, lap_distance_m=excluded.lap_distance_m,
                  start_finish_layout=excluded.start_finish_layout, start_window_seconds=excluded.start_window_seconds;
                """, race.Id, race.Name, race.SortOrder, race.DistanceM, race.Laps, race.GunTime?.Ticks, race.MinLapSeconds, race.CooldownSeconds,
                (int)race.LapType, (int)race.SplitBase, race.MaxLapSeconds, race.LapDistanceM, (int)race.Layout, race.StartWindowSeconds);
            return race;
        }
    }

    /// <summary>Mesafeyi siler. Mesafede kayıtlı sporcu varsa silmez ve false döner.</summary>
    public bool DeleteRace(int raceId)
    {
        lock (_gate)
        {
            if (Scalar("SELECT COUNT(*) FROM athletes WHERE race_id=$a;", raceId) > 0) return false;
            Exec("DELETE FROM course_points WHERE race_id=$a; DELETE FROM races WHERE id=$a;", raceId);
            _courseCache = null;
            return true;
        }
    }

    /// <summary>
    /// Mesafeyi siler; o mesafedeki sporcular ve reader atamaları SİLİNMEZ, "mesafesi atanmamış" (race_id = 0) olur.
    /// Tek veritabanı işlemidir. Mesafesi boşalan sporcu sayısını döner.
    /// </summary>
    public int DeleteRaceKeepAthletes(int raceId)
    {
        lock (_gate)
        {
            using var tx = _c.BeginTransaction();
            int moved;
            using (var cmd = Cmd("UPDATE athletes SET race_id=0 WHERE race_id=$a;", raceId))
            {
                cmd.Transaction = tx;
                moved = cmd.ExecuteNonQuery();
            }
            foreach (string sql in new[] { "UPDATE readers SET race_id=0 WHERE race_id=$a;", "DELETE FROM course_points WHERE race_id=$a;", "DELETE FROM races WHERE id=$a;" })
            {
                using var cmd = Cmd(sql, raceId);
                cmd.Transaction = tx;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
            _courseCache = null;
            return moved;
        }
    }

    // ---------------- yarış grupları ----------------
    public List<RaceGroup> GetGroups()
    {
        var list = new List<RaceGroup>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id,name,sort_order,gun_ticks FROM race_groups ORDER BY sort_order,id;");
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(new RaceGroup(r.GetInt32(0), r.GetString(1), r.GetInt32(2), r.IsDBNull(3) ? null : new DateTime(r.GetInt64(3))));
        }
        return list;
    }

    public RaceGroup SaveGroup(RaceGroup group)
    {
        lock (_gate)
        {
            if (group.Id == 0) group = group with { Id = NextId("race_groups") };
            Exec("""
                INSERT INTO race_groups(id,name,sort_order,gun_ticks) VALUES ($a,$b,$c,$d)
                ON CONFLICT(id) DO UPDATE SET name=excluded.name, sort_order=excluded.sort_order, gun_ticks=excluded.gun_ticks;
                """, group.Id, group.Name, group.SortOrder, group.GunTime?.Ticks);
            return group;
        }
    }

    // ---------------- Revizyon 21: ReaderData dosya kayıtları ve atanamayan okumalar ----------------
    public List<ReaderFileRecord> GetReaderFiles()
    {
        var list = new List<ReaderFileRecord>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id,rel_path,sha256,size_bytes,write_ticks,processed_utc_ticks,lines,added,duplicates,unknown,unassigned,note FROM reader_files ORDER BY id;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new ReaderFileRecord(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4),
                    new DateTime(r.GetInt64(5), DateTimeKind.Utc), r.GetInt32(6), r.GetInt32(7), r.GetInt32(8), r.GetInt32(9), r.GetInt32(10), r.GetString(11)));
            }
        }
        return list;
    }

    /// <summary>İşlenmiş dosya kaydı ekler (kayıtlar yalnızca eklenir; aynı dosyanın sonraki içerikleri yeni satır olur).</summary>
    public ReaderFileRecord AddReaderFile(ReaderFileRecord f)
    {
        lock (_gate)
        {
            Exec("""
                INSERT INTO reader_files(rel_path,sha256,size_bytes,write_ticks,processed_utc_ticks,lines,added,duplicates,unknown,unassigned,note)
                VALUES ($a,$b,$c,$d,$e,$f,$g,$h,$i,$j,$k);
                """, f.RelPath, f.Sha256, f.SizeBytes, f.WriteTicks, f.ProcessedUtc.Ticks, f.Lines, f.Added, f.Duplicates, f.Unknown, f.Unassigned, f.Note);
            return f with { Id = (int)Scalar("SELECT last_insert_rowid();") };
        }
    }

    /// <summary>Atanamayan okumayı saklar; aynı ham satır aynı nokta adıyla zaten varsa eklemez. Eklendiyse true.</summary>
    public bool AddUnassigned(UnassignedRead u)
    {
        lock (_gate)
        {
            using var cmd = Cmd("""
                INSERT OR IGNORE INTO unassigned_reads(raw_line,point_name,race_name,tag_id,reader_time_ticks,source,reason,created_utc_ticks,resolved)
                VALUES ($a,$b,$c,$d,$e,$f,$g,$h,0);
                """, u.RawLine, u.PointName, u.RaceName, u.TagId, u.ReaderTime?.Ticks, u.Source, u.Reason, u.CreatedUtc.Ticks);
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    /// <summary>Atanamayan okumaları tek işlemde ekler (büyük dosyalar için). Yeni eklenen sayısını döner; aynı (ham satır, nokta) yok sayılır.</summary>
    public int AddUnassignedBatch(IReadOnlyList<UnassignedRead> rows)
    {
        if (rows.Count == 0) return 0;
        int added = 0;
        lock (_gate)
        {
            using var tx = _c.BeginTransaction();
            using var cmd = Cmd("""
                INSERT OR IGNORE INTO unassigned_reads(raw_line,point_name,race_name,tag_id,reader_time_ticks,source,reason,created_utc_ticks,resolved)
                VALUES ($a,$b,$c,$d,$e,$f,$g,$h,$i);
                """, "", "", "", null, null, "", "", 0L, 0);
            cmd.Transaction = tx;
            foreach (var u in rows)
            {
                cmd.Parameters[0].Value = u.RawLine;
                cmd.Parameters[1].Value = u.PointName;
                cmd.Parameters[2].Value = u.RaceName;
                cmd.Parameters[3].Value = (object?)u.TagId ?? DBNull.Value;
                cmd.Parameters[4].Value = u.ReaderTime is DateTime t ? t.Ticks : DBNull.Value;
                cmd.Parameters[5].Value = u.Source;
                cmd.Parameters[6].Value = u.Reason;
                cmd.Parameters[7].Value = u.CreatedUtc.Ticks;
                cmd.Parameters[8].Value = u.Resolved ? 1 : 0;
                added += cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
        return added;
    }

    public List<UnassignedRead> GetUnassigned(bool includeResolved = false)
    {
        var list = new List<UnassignedRead>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id,raw_line,point_name,race_name,tag_id,reader_time_ticks,source,reason,created_utc_ticks,resolved FROM unassigned_reads" +
                                (includeResolved ? "" : " WHERE resolved=0") + " ORDER BY id;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new UnassignedRead(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4),
                    r.IsDBNull(5) ? null : new DateTime(r.GetInt64(5)), r.GetString(6), r.GetString(7), new DateTime(r.GetInt64(8), DateTimeKind.Utc), r.GetInt32(9) != 0));
            }
        }
        return list;
    }

    /// <summary>Atanamayan okuma sonradan bir noktaya atandı (ham satır raw_reads'e eklendi). Kayıt silinmez; çözüldü işaretlenir.</summary>
    public void ResolveUnassigned(long id, string note) =>
        Exec("UPDATE unassigned_reads SET resolved=1, reason=reason || ' → ' || $b WHERE id=$a;", id, note);

    /// <summary>Birden fazla atanamayan okumayı tek işlemde "çözüldü" işaretler (kayıtlar silinmez).</summary>
    public void ResolveUnassignedBatch(IEnumerable<long> ids, string note)
    {
        lock (_gate)
        {
            using var tx = _c.BeginTransaction();
            using var cmd = Cmd("UPDATE unassigned_reads SET resolved=1, reason=reason || ' → ' || $b WHERE id=$a;", 0L, note);
            cmd.Transaction = tx;
            foreach (long id in ids)
            {
                cmd.Parameters[0].Value = id;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public long CountUnassigned() => Scalar("SELECT COUNT(*) FROM unassigned_reads WHERE resolved=0;");

    /// <summary>WAL içeriğini ana dosyaya yazar (yarış klasörü kopyalanacak / taşınacakken tek dosya yeterli olsun).</summary>
    public void Checkpoint() => Exec("PRAGMA wal_checkpoint(TRUNCATE);");

    /// <summary>Yarış grubunu siler; o gruptaki sporcular SİLİNMEZ, grubu boş (group_id = 0) olur. Tek işlem. Grubu boşalan sporcu sayısını döner.</summary>
    public int DeleteGroupKeepAthletes(int groupId)
    {
        lock (_gate)
        {
            using var tx = _c.BeginTransaction();
            int moved;
            using (var cmd = Cmd("UPDATE athletes SET group_id=0 WHERE group_id=$a;", groupId))
            {
                cmd.Transaction = tx;
                moved = cmd.ExecuteNonQuery();
            }
            using (var cmd = Cmd("DELETE FROM race_groups WHERE id=$a;", groupId))
            {
                cmd.Transaction = tx;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
            return moved;
        }
    }

    // ---------------- zaman noktaları ----------------
    public List<TimingPoint> GetPoints()
    {
        var list = new List<TimingPoint>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id,name,kind,sort_order,distance_m,cooldown_seconds FROM points ORDER BY sort_order,id;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new TimingPoint(r.GetInt32(0), r.GetString(1), (PointKind)r.GetInt32(2), r.GetInt32(3), r.GetDouble(4), r.GetInt32(5)));
            }
        }
        return list;
    }

    public TimingPoint SavePoint(TimingPoint p)
    {
        lock (_gate)
        {
            if (p.Id == 0) p = p with { Id = NextId("points") };
            Exec("""
                INSERT INTO points(id,name,kind,sort_order,distance_m,cooldown_seconds) VALUES ($a,$b,$c,$d,$e,$f)
                ON CONFLICT(id) DO UPDATE SET name=excluded.name, kind=excluded.kind, sort_order=excluded.sort_order, distance_m=excluded.distance_m, cooldown_seconds=excluded.cooldown_seconds;
                """, p.Id, p.Name, (int)p.Kind, p.SortOrder, p.DistanceM, p.CooldownSeconds);
            return p;
        }
    }

    /// <summary>Noktayı siler. Noktaya bağlı reader varsa silmez ve false döner.</summary>
    public bool DeletePoint(int pointId)
    {
        lock (_gate)
        {
            if (Scalar("SELECT COUNT(*) FROM readers WHERE point_id=$a;", pointId) > 0) return false;
            Exec("BEGIN; DELETE FROM course_points WHERE point_id=$a; DELETE FROM points WHERE id=$a; COMMIT;", pointId);
            _courseCache = null;
            return true;
        }
    }

    // ---------------- mesafe parkurları (Revizyon 10) ----------------
    /// <summary>
    /// Parkur satırlarının bellek kopyası. Mesafe kartları bağlantı göstergesi için parkuru 2 sn'de bir okur; her okuma
    /// veritabanı kilidini beklemesin (canlı okuma yazılırken arayüz donmasın) diye yalnızca parkur değişince yenilenir.
    /// course_points tablosuna yazan her metot kilit içinde null yapar.
    /// </summary>
    private volatile CoursePoint[]? _courseCache;

    /// <summary>Tüm mesafelerin parkur noktaları (mesafe, sonra sıra).</summary>
    public List<CoursePoint> GetCoursePoints()
    {
        if (_courseCache is { } cached) return [.. cached];
        lock (_gate)
        {
            if (_courseCache is { } again) return [.. again];
            var list = new List<CoursePoint>();
            using var cmd = Cmd("SELECT race_id,point_id,sort_order,distance_m FROM course_points ORDER BY race_id,sort_order,point_id;");
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(new CoursePoint(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetDouble(3)));
            _courseCache = [.. list];
            return list;
        }
    }

    /// <summary>Mesafenin parkurunu verilen noktalarla değiştirir (tek işlem). Zaman noktaları, reader'lar ve ham okumalar değişmez.</summary>
    public void SaveCourse(int raceId, IReadOnlyList<CoursePoint> points)
    {
        lock (_gate)
        {
            using var tx = _c.BeginTransaction();
            void Run(string sql, params object?[] args)
            {
                using var cmd = Cmd(sql, args);
                cmd.Transaction = tx;
                cmd.ExecuteNonQuery();
            }
            Run("DELETE FROM course_points WHERE race_id=$a;", raceId);
            foreach (var p in points)
            {
                Run("INSERT INTO course_points(race_id,point_id,sort_order,distance_m) VALUES ($a,$b,$c,$d);", raceId, p.PointId, p.SortOrder, p.DistanceM);
            }
            tx.Commit();
            _courseCache = null;
        }
    }

    // ---------------- reader tanımları ----------------
    public List<ReaderConfig> GetReaders()
    {
        var list = new List<ReaderConfig>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id,name,host,port,point_id,enabled,device_id,stream_kind,auto_reconnect,connect_timeout_s,computer_name,computer_ip,race_id FROM readers ORDER BY id;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new ReaderConfig(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5) != 0, r.GetString(6), r.GetInt32(7), r.GetInt32(8) != 0, r.GetInt32(9), r.GetString(10), r.GetString(11), r.GetInt32(12)));
            }
        }
        return list;
    }

    public ReaderConfig SaveReader(ReaderConfig reader)
    {
        lock (_gate)
        {
            if (reader.Id == 0) reader = reader with { Id = NextId("readers") };
            Exec("""
                INSERT INTO readers(id,name,host,port,point_id,enabled,device_id,stream_kind,auto_reconnect,connect_timeout_s,computer_name,computer_ip,race_id) VALUES ($a,$b,$c,$d,$e,$f,$g,$h,$i,$j,$k,$l,$m)
                ON CONFLICT(id) DO UPDATE SET name=excluded.name, host=excluded.host, port=excluded.port, point_id=excluded.point_id, enabled=excluded.enabled, device_id=excluded.device_id, stream_kind=excluded.stream_kind, auto_reconnect=excluded.auto_reconnect, connect_timeout_s=excluded.connect_timeout_s, computer_name=excluded.computer_name, computer_ip=excluded.computer_ip, race_id=excluded.race_id;
                """, reader.Id, reader.Name, reader.Host, reader.Port, reader.PointId, reader.Enabled ? 1 : 0, reader.DeviceId, reader.StreamKind, reader.AutoReconnect ? 1 : 0, reader.ConnectTimeoutSeconds, reader.ComputerName, reader.ComputerIp, reader.RaceId);
            return reader;
        }
    }

    /// <summary>Reader tanımını siler. Bu reader'dan ham okuma alınmışsa silmez ve false döner (kayıtların kaynağı kaybolmasın).</summary>
    public bool DeleteReader(int readerId)
    {
        lock (_gate)
        {
            if (Scalar("SELECT EXISTS(SELECT 1 FROM raw_reads WHERE reader_id=$a);", readerId) > 0) return false;
            Exec("DELETE FROM readers WHERE id=$a;", readerId);
            return true;
        }
    }

    // ---------------- sporcular ----------------
    public List<Athlete> GetAthletes()
    {
        var list = new List<Athlete>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id,bib,chip_id,first_name,last_name,race_id,country,club,gender,age_category,status_override,birth,group_id,email,phone,city,town,extra_json,seq_no,middle_name FROM athletes ORDER BY id;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new Athlete(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt32(5),
                    r.GetString(6), r.GetString(7), r.GetString(8), r.GetString(9),
                    r.IsDBNull(10) ? null : (AthleteStatus)r.GetInt32(10), r.GetString(11), r.GetInt32(12),
                    r.GetString(13), r.GetString(14), r.GetString(15), r.GetString(16), r.GetString(17), r.GetString(18), r.GetString(19)));
            }
        }
        return list;
    }

    /// <summary>Sporcuları tek işlemde kaydeder. Id'si 0 olanlara yeni numara verilir; kaydedilmiş halleri döner.</summary>
    /// <param name="deleteFirst">Aynı işlemde önce silinecek sporcu kayıtları (ör. birleştirilen Tag List kayıtları).</param>
    /// <param name="undo">Revizyon 74: aynı işlemde yazılan geri alma kaydı (yükü kaydedilen Id'lerle <paramref name="undoPayload"/> üretir).</param>
    public List<Athlete> SaveAthletes(IReadOnlyList<Athlete> athletes, IReadOnlyList<int>? deleteFirst = null, UndoRecord? undo = null,
        Func<IReadOnlyList<Athlete>, string>? undoPayload = null)
    {
        var saved = new List<Athlete>(athletes.Count);
        lock (_gate)
        {
            int nextId = NextId("athletes");
            using var tx = _c.BeginTransaction();
            using var cmd = _c.CreateCommand();
            cmd.Transaction = tx;
            if (deleteFirst is { Count: > 0 })
            {
                cmd.CommandText = "DELETE FROM athletes WHERE id=$del;";
                var del = cmd.Parameters.Add("$del", SqliteType.Integer);
                foreach (int id in deleteFirst)
                {
                    del.Value = id;
                    cmd.ExecuteNonQuery();
                }
                cmd.Parameters.Clear();
            }
            cmd.CommandText = """
                INSERT INTO athletes(id,bib,chip_id,first_name,last_name,race_id,country,club,gender,age_category,status_override,birth,group_id,email,phone,city,town,extra_json,seq_no,middle_name)
                VALUES ($id,$bib,$chip,$fn,$ln,$race,$country,$club,$gender,$age,$st,$birth,$grp,$email,$phone,$city,$town,$extra,$seq,$mid)
                ON CONFLICT(id) DO UPDATE SET bib=excluded.bib, chip_id=excluded.chip_id, first_name=excluded.first_name,
                  last_name=excluded.last_name, race_id=excluded.race_id, country=excluded.country, club=excluded.club,
                  gender=excluded.gender, age_category=excluded.age_category, status_override=excluded.status_override, birth=excluded.birth,
                  group_id=excluded.group_id, email=excluded.email, phone=excluded.phone, city=excluded.city, town=excluded.town,
                  extra_json=excluded.extra_json, seq_no=excluded.seq_no, middle_name=excluded.middle_name;
                """;
            var p = new[] { "$id", "$bib", "$chip", "$fn", "$ln", "$race", "$country", "$club", "$gender", "$age", "$st", "$birth", "$grp",
                    "$email", "$phone", "$city", "$town", "$extra", "$seq", "$mid" }
                .Select(n => cmd.Parameters.Add(n, SqliteType.Text)).ToArray();
            foreach (var input in athletes)
            {
                var a = input with { ChipId = input.ChipId.Trim(), Bib = input.Bib.Trim() }; // chip metni korunur; karşılaştırma büyük/küçük harf duyarsızdır
                if (a.Id == 0) a = a with { Id = nextId++ };
                p[0].Value = a.Id;
                p[1].Value = a.Bib;
                p[2].Value = a.ChipId;
                p[3].Value = a.FirstName;
                p[4].Value = a.LastName;
                p[5].Value = a.RaceId;
                p[6].Value = a.Country;
                p[7].Value = a.Club;
                p[8].Value = a.Gender;
                p[9].Value = a.AgeCategory;
                p[10].Value = a.StatusOverride is null ? DBNull.Value : (int)a.StatusOverride;
                p[11].Value = a.BirthDate;
                p[12].Value = a.GroupId;
                p[13].Value = a.Email;
                p[14].Value = a.Phone;   // metin: baştaki 0 / +90 korunur
                p[15].Value = a.City;
                p[16].Value = a.Town;
                p[17].Value = a.Extra;
                p[18].Value = a.SeqNo;
                p[19].Value = a.MiddleName;
                cmd.ExecuteNonQuery();
                saved.Add(a);
            }
            if (undo is not null) InsertUndo(tx, undo with { Payload = undoPayload?.Invoke(saved) ?? undo.Payload });
            tx.Commit();
        }
        return saved;
    }

    public void DeleteAthlete(int athleteId) => Exec("DELETE FROM athletes WHERE id=$a;", athleteId);

    // ---------------- ham okumalar ----------------
    /// <summary>Okumaları tek işlemde ekler; dönüşte veriler diske yazılmıştır. Son sıra numarasını döner.</summary>
    public long AppendReads(IReadOnlyList<RawRead> rows)
    {
        if (rows.Count == 0) return RawCount;
        lock (_gate)
        {
            using var tx = _c.BeginTransaction();
            using var cmd = _c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO raw_reads(reader_id,session_id,raw_line,record_kind,lrc_ok,tag_id,reader_ticks,seen_flag,pc_utc_ticks,pc_mono_ticks)
                VALUES ($r,$s,$raw,$k,$l,$t,$rt,$f,$pc,$mono);
                """;
            var pR = cmd.Parameters.Add("$r", SqliteType.Integer);
            var pS = cmd.Parameters.Add("$s", SqliteType.Integer);
            var pRaw = cmd.Parameters.Add("$raw", SqliteType.Text);
            var pK = cmd.Parameters.Add("$k", SqliteType.Integer);
            var pL = cmd.Parameters.Add("$l", SqliteType.Integer);
            var pT = cmd.Parameters.Add("$t", SqliteType.Text);
            var pRt = cmd.Parameters.Add("$rt", SqliteType.Integer);
            var pF = cmd.Parameters.Add("$f", SqliteType.Text);
            var pPc = cmd.Parameters.Add("$pc", SqliteType.Integer);
            var pMono = cmd.Parameters.Add("$mono", SqliteType.Integer);
            cmd.Prepare();
            // Revizyon 49: yeni oturum Id'leri işlem BAŞARIYLA bitince önbelleğe alınır; geri alınan işlemin Id'si önbellekte kalırsa yeniden
            // denemede veritabanında olmayan oturuma yazılıyordu.
            var fresh = new Dictionary<Guid, long>();

            foreach (var row in rows)
            {
                pR.Value = row.ReaderId;
                pS.Value = SessionId(row, tx, fresh);
                pRaw.Value = row.RawLine;
                pK.Value = (int)row.Kind;
                pL.Value = row.LrcOk ? 1 : 0;
                pT.Value = (object?)row.TagId ?? DBNull.Value;
                pRt.Value = row.ReaderTime is DateTime t ? t.Ticks : DBNull.Value;
                pF.Value = (object?)row.SeenFlag ?? DBNull.Value;
                pPc.Value = row.PcReceivedUtc.Ticks;
                pMono.Value = row.PcMonotonicTicks;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
            foreach (var (guid, sid) in fresh) _sessionIds[guid] = sid;
            _rawCount += rows.Count;
            return _rawCount;
        }
    }

    private long SessionId(RawRead row, SqliteTransaction tx, Dictionary<Guid, long> fresh)
    {
        if (_sessionIds.TryGetValue(row.SessionId, out long id) || fresh.TryGetValue(row.SessionId, out id)) return id;
        using var cmd = _c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO sessions(guid,reader_id,started_utc_ticks) VALUES ($a,$b,$c) ON CONFLICT(guid) DO NOTHING;
            SELECT id FROM sessions WHERE guid=$a;
            """;
        cmd.Parameters.AddWithValue("$a", row.SessionId.ToString("D"));
        cmd.Parameters.AddWithValue("$b", row.ReaderId);
        cmd.Parameters.AddWithValue("$c", row.PcReceivedUtc.Ticks);
        id = (long)cmd.ExecuteScalar()!;
        fresh[row.SessionId] = id;
        return id;
    }

    /// <summary>Geçerli (LRC doğru) tüm chip okumalarını kayıt sırasıyla akıtır. Sonuç motorunu yeniden kurmak içindir.</summary>
    public long StreamTagReads(Action<int, string, DateTime> onRead)
    {
        long n = 0;
        lock (_gate)
        {
            using var cmd = Cmd("SELECT reader_id, tag_id, reader_ticks FROM raw_reads WHERE record_kind=0 AND lrc_ok=1 AND tag_id IS NOT NULL AND reader_ticks IS NOT NULL ORDER BY local_seq;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                onRead(r.GetInt32(0), r.GetString(1), new DateTime(r.GetInt64(2)));
                n++;
            }
        }
        return n;
    }

    public List<StoredRead> ReadsForTag(string tagId, int limit = 5000) =>
        Query("WHERE tag_id=$a ORDER BY local_seq LIMIT $b", tagId.ToLowerInvariant(), limit);

    public List<StoredRead> ReadsAfter(long afterSeq, int limit) =>
        Query("WHERE local_seq>$a ORDER BY local_seq LIMIT $b", afterSeq, limit);

    /// <summary>Bir reader'ın en son kaydedilen chip okumaları (yeniden eskiye). Yalnızca okuma yapar.</summary>
    public List<StoredRead> LatestTagReadsForReader(int readerId, int limit) =>
        Query("WHERE reader_id=$a AND tag_id IS NOT NULL ORDER BY local_seq DESC LIMIT $b", readerId, limit);

    /// <summary>Bir reader'dan kaydedilmiş toplam chip okuma sayısı (ham kayıtlardan).</summary>
    public long CountTagReadsForReader(int readerId)
    {
        lock (_gate)
        {
            using var cmd = Cmd("SELECT COUNT(*) FROM raw_reads WHERE reader_id=$a AND tag_id IS NOT NULL;", readerId);
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Revizyon 25: reader kaydına bağlı herhangi bir geçmiş var mı (ham satır, geçiş dosyası aktarımı, saat denetimi). Varsa kayıt kaldırılmaz.</summary>
    public bool ReaderHasHistory(int readerId)
    {
        lock (_gate)
        {
            return Scalar("SELECT EXISTS(SELECT 1 FROM raw_reads WHERE reader_id=$a) OR EXISTS(SELECT 1 FROM pass_imports WHERE reader_id=$a) OR EXISTS(SELECT 1 FROM reader_clock_checks WHERE reader_id=$a);", readerId) > 0;
        }
    }

    /// <summary>
    /// Revizyon 25: bir ölçüm noktasındaki reader / kaynak kayıtlarının birlikte okuma özeti (ham kayıtlardan, salt okunur):
    /// mükerrersiz chip okuması (aynı chip + aynı reader zamanı farklı kaynakta da olsa bir kez), benzersiz chip sayısı ve en geç
    /// gerçek chip geçiş zamanı (reader zamanı; içe aktarma ya da bilgisayar alış zamanı değil).
    /// </summary>
    public ReaderReadStats ReadStatsForReaders(IReadOnlyCollection<int> readerIds)
    {
        if (readerIds.Count == 0) return new ReaderReadStats(0, 0, 0, null);
        string ids = string.Join(",", readerIds.Select(i => i.ToString(CultureInfo.InvariantCulture)));
        lock (_gate)
        {
            using var cmd = Cmd($"""
                SELECT COUNT(*),
                       (SELECT COUNT(*) FROM (SELECT DISTINCT tag_id, reader_ticks FROM raw_reads WHERE reader_id IN ({ids}) AND tag_id IS NOT NULL)),
                       COUNT(DISTINCT tag_id), MAX(reader_ticks)
                FROM raw_reads WHERE reader_id IN ({ids}) AND tag_id IS NOT NULL;
                """);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return new ReaderReadStats(0, 0, 0, null);
            return new ReaderReadStats(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.IsDBNull(3) ? null : new DateTime(r.GetInt64(3)));
        }
    }

    private List<StoredRead> Query(string tail, params object?[] args)
    {
        var list = new List<StoredRead>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT local_seq,reader_id,raw_line,record_kind,lrc_ok,tag_id,reader_ticks,seen_flag,pc_utc_ticks FROM raw_reads " + tail + ";", args);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new StoredRead(r.GetInt64(0), r.GetInt32(1), r.GetString(2), (RecordKind)r.GetInt32(3), r.GetInt32(4) != 0,
                    r.IsDBNull(5) ? null : r.GetString(5),
                    r.IsDBNull(6) ? null : new DateTime(r.GetInt64(6)),
                    r.IsDBNull(7) ? null : r.GetString(7),
                    new DateTime(r.GetInt64(8), DateTimeKind.Utc)));
            }
        }
        return list;
    }

    // ---------------- Revizyon 15-B: çevrimdışı geçiş dosyaları ve saat kontrolleri ----------------
    /// <summary>
    /// Reader'ın kayıtlı chip satırları (ham satır metni). Sonradan içe aktarılan dosyada aynı satır (aynı chip, aynı reader zamanı,
    /// aynı sayaçlar) zaten varsa tekrar eklenmez; böylece aynı dosya iki kez yüklense de mükerrer kayıt ve sonuç oluşmaz.
    /// </summary>
    public HashSet<string> GetTagLinesForReader(int readerId)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        lock (_gate)
        {
            using var cmd = Cmd("SELECT raw_line FROM raw_reads WHERE reader_id=$a AND record_kind=0;", readerId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) set.Add(r.GetString(0));
        }
        return set;
    }

    /// <summary>Revizyon 21: reader'ın tüm ham satırları (chip okuması, cihaz paketi, hatalı paket) — mükerrer denetimi için, yalnızca okunur.</summary>
    /// <summary>Revizyon 23: reader başına kayıtlı ham okuma sayısı ve en son reader zamanı (geçmiş veriler; bağlantı gerekmez).</summary>
    public Dictionary<int, (long Count, DateTime? LastReaderTime)> GetReaderHistory()
    {
        lock (_gate)
        {
            var result = new Dictionary<int, (long, DateTime?)>();
            using var cmd = Cmd("SELECT reader_id, COUNT(*), MAX(reader_ticks) FROM raw_reads GROUP BY reader_id;");
            using var r = cmd.ExecuteReader();
            while (r.Read()) result[r.GetInt32(0)] = (r.GetInt64(1), r.IsDBNull(2) ? null : new DateTime(r.GetInt64(2)));
            return result;
        }
    }

    public void StreamRawLinesForReader(int readerId, Action<string> onLine)
    {
        lock (_gate)
        {
            using var cmd = Cmd("SELECT raw_line FROM raw_reads WHERE reader_id=$a;", readerId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) onLine(r.GetString(0));
        }
    }

    public PassImport SavePassImport(PassImport import)
    {
        lock (_gate)
        {
            Exec("""
                INSERT INTO pass_imports(reader_id,point_id,file_name,source_path,sha256,imported_utc_ticks,lines,added,duplicates,skipped,note)
                VALUES ($a,$b,$c,$d,$e,$f,$g,$h,$i,$j,$k);
                """, import.ReaderId, import.PointId, import.FileName, import.SourcePath, import.Sha256, import.ImportedUtc.Ticks,
                import.Lines, import.Added, import.Duplicates, import.Skipped, import.Note);
            return import with { Id = (int)Scalar("SELECT last_insert_rowid();") };
        }
    }

    public List<PassImport> GetPassImports()
    {
        var list = new List<PassImport>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id,reader_id,point_id,file_name,source_path,sha256,imported_utc_ticks,lines,added,duplicates,skipped,note FROM pass_imports ORDER BY id;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new PassImport(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetString(3), r.GetString(4), r.GetString(5),
                    new DateTime(r.GetInt64(6), DateTimeKind.Utc), r.GetInt32(7), r.GetInt32(8), r.GetInt32(9), r.GetInt32(10), r.GetString(11)));
            }
        }
        return list;
    }

    public ClockCheck AddClockCheck(ClockCheck check)
    {
        lock (_gate)
        {
            Exec("INSERT INTO reader_clock_checks(reader_id,checked_utc_ticks,offset_ms,method,note) VALUES ($a,$b,$c,$d,$e);",
                check.ReaderId, check.CheckedUtc.Ticks, check.OffsetMs, check.Method, check.Note);
            return check with { Id = (int)Scalar("SELECT last_insert_rowid();") };
        }
    }

    public List<ClockCheck> GetClockChecks()
    {
        var list = new List<ClockCheck>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id,reader_id,checked_utc_ticks,offset_ms,method,note FROM reader_clock_checks ORDER BY id;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new ClockCheck(r.GetInt32(0), r.GetInt32(1), new DateTime(r.GetInt64(2), DateTimeKind.Utc), r.GetInt64(3), r.GetString(4), r.GetString(5)));
            }
        }
        return list;
    }

    // ---------------- Tag List dosyaları ----------------
    /// <summary>
    /// Tag List dosyasının özgün içeriğini bayt bayt yarış dosyasına kaydeder (değiştirilmez, güncellenemez).
    /// Kaydın kimliğini döner.
    /// </summary>
    public TagListFile SaveTagListFile(string sourcePath, byte[] content, string sha256)
    {
        lock (_gate)
        {
            var imported = DateTime.UtcNow;
            Exec("INSERT INTO tag_list_files(file_name,source_path,size_bytes,sha256,imported_utc_ticks,content) VALUES ($a,$b,$c,$d,$e,$f);",
                System.IO.Path.GetFileName(sourcePath), sourcePath, content.LongLength, sha256, imported.Ticks, content);
            return new TagListFile((int)Scalar("SELECT last_insert_rowid();"), System.IO.Path.GetFileName(sourcePath), sourcePath, content.LongLength, sha256, imported);
        }
    }

    public List<TagListFile> GetTagListFiles()
    {
        var list = new List<TagListFile>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id,file_name,source_path,size_bytes,sha256,imported_utc_ticks FROM tag_list_files ORDER BY id;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new TagListFile(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetString(4), new DateTime(r.GetInt64(5), DateTimeKind.Utc)));
            }
        }
        return list;
    }

    /// <summary>Saklanan Tag List dosyasının özgün baytlarını döner.</summary>
    public byte[] GetTagListContent(int id)
    {
        lock (_gate)
        {
            using var cmd = Cmd("SELECT content FROM tag_list_files WHERE id=$a;", id);
            return cmd.ExecuteScalar() as byte[] ?? throw new InvalidOperationException("Tag List dosyası bulunamadı.");
        }
    }

    /// <summary>
    /// Onaylanan Tag List'i kaydeder: onay kaydı + tekil chip kayıtları + Tag List'ten oluşturulan yarış kayıtları,
    /// hepsi TEK işlemde (yarıda kesilirse hiçbiri yazılmaz). Onay kaydının numarasını döner.
    /// </summary>
    public int SaveTagListApproval(int fileId, string mapping, string summary, IReadOnlyList<TagListEntry> entries, IReadOnlyList<Athlete> newAthletes, out List<Athlete> savedAthletes)
    {
        lock (_gate)
        {
            int nextId = NextId("athletes");
            using var tx = _c.BeginTransaction();
            using var cmd = _c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO tag_list_approvals(file_id,mapping,summary,approved_utc_ticks,created_count) VALUES ($a,$b,$c,$d,$e); SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$a", fileId);
            cmd.Parameters.AddWithValue("$b", mapping);
            cmd.Parameters.AddWithValue("$c", summary);
            cmd.Parameters.AddWithValue("$d", DateTime.UtcNow.Ticks);
            cmd.Parameters.AddWithValue("$e", newAthletes.Count);
            int approvalId = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);

            cmd.Parameters.Clear();
            cmd.CommandText = "INSERT INTO tag_list_entries(approval_id,chip_id,bib,read_count,first_line,conflict) VALUES ($a,$b,$c,$d,$e,$f);";
            var p = new[] { "$a", "$b", "$c", "$d", "$e", "$f" }.Select(n => cmd.Parameters.Add(n, SqliteType.Text)).ToArray();
            foreach (var e in entries)
            {
                p[0].Value = approvalId;
                p[1].Value = e.ChipId;
                p[2].Value = e.Bib;
                p[3].Value = e.ReadCount;
                p[4].Value = e.FirstLine;
                p[5].Value = e.Conflict;
                cmd.ExecuteNonQuery();
            }

            cmd.Parameters.Clear();
            savedAthletes = [];
            cmd.CommandText = """
                INSERT INTO athletes(id,bib,chip_id,first_name,last_name,race_id,country,club,gender,age_category,status_override,birth)
                VALUES ($a,$b,$c,'','',$d,'','','','',NULL,'');
                """;
            var q = new[] { "$a", "$b", "$c", "$d" }.Select(n => cmd.Parameters.Add(n, SqliteType.Text)).ToArray();
            foreach (var a in newAthletes)
            {
                var saved = a with { Id = nextId++, Bib = a.Bib.Trim(), ChipId = a.ChipId.Trim() };
                q[0].Value = saved.Id;
                q[1].Value = saved.Bib;
                q[2].Value = saved.ChipId;
                q[3].Value = saved.RaceId;
                cmd.ExecuteNonQuery();
                savedAthletes.Add(saved);
            }
            tx.Commit();
            return approvalId;
        }
    }

    /// <summary>Tag List onay kayıtları (dosya numarası, eşleştirme, özet, zaman).</summary>
    public List<(int Id, int FileId, string Mapping, string Summary, DateTime ApprovedUtc, int Created)> GetTagListApprovals()
    {
        var list = new List<(int, int, string, string, DateTime, int)>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id,file_id,mapping,summary,approved_utc_ticks,created_count FROM tag_list_approvals ORDER BY id;");
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add((r.GetInt32(0), r.GetInt32(1), r.GetString(2), r.GetString(3), new DateTime(r.GetInt64(4), DateTimeKind.Utc), r.GetInt32(5)));
        }
        return list;
    }

    public List<TagListEntry> GetTagListEntries()
    {
        var list = new List<TagListEntry>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT chip_id,bib,read_count,first_line,conflict FROM tag_list_entries ORDER BY id;");
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(new TagListEntry(r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetString(4)));
        }
        return list;
    }

    /// <summary>Sporcu kayıtlarını ve verilen kayıtların silinmesini TEK işlemde uygular (eşleştirme onayı).</summary>
    public List<Athlete> ApplyAthleteChanges(IReadOnlyList<Athlete> save, IReadOnlyList<int> delete, UndoRecord? undo = null,
        Func<IReadOnlyList<Athlete>, string>? undoPayload = null) => SaveAthletes(save, delete, undo, undoPayload);

    // ---------------- manuel zamanlar ----------------
    public ManualTime AddManualTime(string bib, int pointId, DateTime time, string note)
    {
        lock (_gate)
        {
            var created = DateTime.UtcNow;
            Exec("INSERT INTO manual_times(bib,point_id,time_ticks,note,created_utc_ticks,deleted) VALUES ($a,$b,$c,$d,$e,0);",
                bib, pointId, time.Ticks, note, created.Ticks);
            return new ManualTime((int)Scalar("SELECT last_insert_rowid();"), bib, pointId, time, note, created);
        }
    }

    public List<ManualTime> GetManualTimes()
    {
        var list = new List<ManualTime>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id,bib,point_id,time_ticks,note,created_utc_ticks FROM manual_times WHERE deleted=0 ORDER BY id;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new ManualTime(r.GetInt32(0), r.GetString(1), r.GetInt32(2), new DateTime(r.GetInt64(3)), r.GetString(4),
                    new DateTime(r.GetInt64(5), DateTimeKind.Utc)));
            }
        }
        return list;
    }

    /// <summary>Manuel zamanı iptal eder (kayıt silinmez, iptal olarak işaretlenir).</summary>
    public void CancelManualTime(int id) => Exec("UPDATE manual_times SET deleted=1 WHERE id=$a;", id);

    // ---------------- bakım ----------------
    /// <summary>Veritabanı bütünlük denetimi. Sorun yoksa "ok" döner.</summary>
    public string QuickCheck()
    {
        lock (_gate)
        {
            using var cmd = Cmd("PRAGMA quick_check;");
            return cmd.ExecuteScalar() as string ?? "?";
        }
    }

    public long FileSizeBytes()
    {
        long size = 0;
        foreach (string suffix in new[] { "", "-wal" })
        {
            var info = new FileInfo(Path + suffix);
            if (info.Exists) size += info.Length;
        }
        return size;
    }

    private SqliteCommand Cmd(string sql, params object?[] args)
    {
        var cmd = _c.CreateCommand();
        cmd.CommandText = sql;
        for (int i = 0; i < args.Length; i++)
        {
            cmd.Parameters.AddWithValue("$" + (char)('a' + i), args[i] ?? DBNull.Value);
        }
        return cmd;
    }

    private void Exec(string sql, params object?[] args)
    {
        lock (_gate)
        {
            using var cmd = Cmd(sql, args);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Revizyon 49 (denetim bulgusu): yeni kaydın Id'si. Yalnızca tablonun en büyük Id'si değil, bu Id'ye başvuran bütün sütunlar da hesaba katılır;
    /// böylece silinmiş bir mesafenin / noktanın / reader'ın / sporcunun Id'si, ona bağlı kayıt (ödül kuralı, planlanan start, elle zaman, tahmin,
    /// ham okuma oturumu…) kaldığı sürece yeni kayda VERİLMEZ (yeni kayıt eskinin bağlı verisini devralmaz). Bağlı kayıtlar silinmez.
    /// </summary>
    private static readonly Dictionary<string, string[]> IdReferences = new(StringComparer.Ordinal)
    {
        ["races"] = ["athletes.race_id", "readers.race_id", "course_points.race_id", "award_rules.race_id", "race_setup.race_id", "estimated_passes.race_id"],
        ["points"] = ["course_points.point_id", "readers.point_id", "manual_times.point_id", "computers.point_id", "pass_imports.point_id",
                      "estimated_passes.point_id", "estimated_passes.prev_point_id", "estimated_passes.next_point_id"],
        ["readers"] = ["sessions.reader_id", "pass_imports.reader_id", "reader_clock_checks.reader_id"],
        ["athletes"] = ["manual_time_info.athlete_id", "estimated_passes.athlete_id"],
        ["race_groups"] = ["athletes.group_id"],
    };

    private int NextId(string table)
    {
        lock (_gate)
        {
            var tables = new HashSet<string>(StringComparer.Ordinal);
            using (var cmd = Cmd("SELECT name FROM sqlite_master WHERE type='table';"))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read()) tables.Add(r.GetString(0));
            }
            var parts = new List<string> { $"SELECT MAX(id) AS m FROM {table}" };
            foreach (string reference in IdReferences.GetValueOrDefault(table, []))
            {
                string[] tc = reference.Split('.');
                if (tables.Contains(tc[0])) parts.Add($"SELECT MAX({tc[1]}) FROM {tc[0]}");
            }
            return (int)Scalar($"SELECT COALESCE(MAX(m),0)+1 FROM ({string.Join(" UNION ALL ", parts)});");
        }
    }

    private long Scalar(string sql, params object?[] args)
    {
        lock (_gate)
        {
            using var cmd = Cmd(sql, args);
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            try
            {
                using var cmd = _c.CreateCommand();
                cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                cmd.ExecuteNonQuery();
            }
            catch (SqliteException)
            {
                // Kapanışta WAL birleştirilemedi (ör. başka bağlantı okuyor); veri WAL dosyasında güvende, bir sonraki açılışta birleştirilir.
            }
            _c.Dispose();
        }
    }

    private const string Schema = """
        CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE races (
          id INTEGER PRIMARY KEY, name TEXT NOT NULL, sort_order INTEGER NOT NULL, distance_m INTEGER NOT NULL,
          laps INTEGER NOT NULL, gun_ticks INTEGER NULL, min_lap_seconds INTEGER NOT NULL, cooldown_seconds INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE points (
          id INTEGER PRIMARY KEY, name TEXT NOT NULL, kind INTEGER NOT NULL, sort_order INTEGER NOT NULL, distance_m INTEGER NOT NULL, cooldown_seconds INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE readers (
          id INTEGER PRIMARY KEY, name TEXT NOT NULL, host TEXT NOT NULL, port INTEGER NOT NULL, point_id INTEGER NOT NULL, enabled INTEGER NOT NULL, device_id TEXT NOT NULL DEFAULT '', stream_kind INTEGER NOT NULL DEFAULT 0, auto_reconnect INTEGER NOT NULL DEFAULT 1, connect_timeout_s INTEGER NOT NULL DEFAULT 5, computer_name TEXT NOT NULL DEFAULT '', computer_ip TEXT NOT NULL DEFAULT '', race_id INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE athletes (
          id INTEGER PRIMARY KEY, bib TEXT NOT NULL, chip_id TEXT NOT NULL, first_name TEXT NOT NULL, last_name TEXT NOT NULL,
          race_id INTEGER NOT NULL, country TEXT NOT NULL, club TEXT NOT NULL, gender TEXT NOT NULL, age_category TEXT NOT NULL,
          status_override INTEGER NULL, birth TEXT NOT NULL DEFAULT '', group_id INTEGER NOT NULL DEFAULT 0);
        CREATE INDEX ix_athletes_chip ON athletes (chip_id);
        CREATE TABLE sessions (
          id INTEGER PRIMARY KEY, guid TEXT NOT NULL UNIQUE, reader_id INTEGER NOT NULL, started_utc_ticks INTEGER NOT NULL);
        CREATE TABLE raw_reads (
          local_seq INTEGER PRIMARY KEY AUTOINCREMENT,
          reader_id INTEGER NOT NULL, session_id INTEGER NOT NULL, raw_line TEXT NOT NULL,
          record_kind INTEGER NOT NULL, lrc_ok INTEGER NOT NULL, tag_id TEXT NULL, reader_ticks INTEGER NULL,
          seen_flag TEXT NULL, pc_utc_ticks INTEGER NOT NULL, pc_mono_ticks INTEGER NOT NULL);
        CREATE INDEX ix_raw_tag ON raw_reads (tag_id);
        CREATE INDEX ix_raw_reader ON raw_reads (reader_id, local_seq);
        CREATE TRIGGER raw_reads_no_update BEFORE UPDATE ON raw_reads
        BEGIN SELECT RAISE(ABORT, 'Ham okuma kayitlari degistirilemez'); END;
        CREATE TRIGGER raw_reads_no_delete BEFORE DELETE ON raw_reads
        BEGIN SELECT RAISE(ABORT, 'Ham okuma kayitlari silinemez'); END;
        CREATE TABLE tag_list_files (
          id INTEGER PRIMARY KEY AUTOINCREMENT, file_name TEXT NOT NULL, source_path TEXT NOT NULL, size_bytes INTEGER NOT NULL,
          sha256 TEXT NOT NULL, imported_utc_ticks INTEGER NOT NULL, content BLOB NOT NULL);
        CREATE TRIGGER tag_list_files_no_update BEFORE UPDATE ON tag_list_files
        BEGIN SELECT RAISE(ABORT, 'Tag List dosyasi degistirilemez'); END;
        CREATE TABLE manual_times (
          id INTEGER PRIMARY KEY AUTOINCREMENT, bib TEXT NOT NULL, point_id INTEGER NOT NULL, time_ticks INTEGER NOT NULL,
          note TEXT NOT NULL, created_utc_ticks INTEGER NOT NULL, deleted INTEGER NOT NULL DEFAULT 0);
        """;
}
