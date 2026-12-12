using System.Globalization;

namespace Timing.Storage;

/// <summary>Tahmini geçişin durumu. Kayıtlar silinmez; durum değişir.</summary>
public enum EstimateStatus
{
    /// <summary>Geçerli tahmin (Geçiş Süreleri'nde "~" ile turuncu gösterilir).</summary>
    Active = 0,
    /// <summary>Aynı noktaya gerçek geçiş geldi; gerçek veri önceliklidir. Tahmin geçmişte kalır.</summary>
    Superseded = 1,
    /// <summary>İşlem geri alındı.</summary>
    Undone = 2,
}

/// <summary>Revizyon 26: kayıtlı tahmini geçiş — ham okuma DEĞİLDİR; Gun / Mat Time, sayaç ve parkur tamamlama kanıtına girmez.</summary>
public sealed record EstimatedPass(long Id, long OperationId, int AthleteId, int RaceId, int PointId, DateTime Time, string Method,
    int PrevPointId, DateTime PrevTime, int NextPointId, DateTime NextTime, string Reason, DateTime CreatedUtc, string CreatedBy,
    EstimateStatus Status, DateTime? StatusUtc, string StatusNote);

/// <summary>Uygulanacak yeni tahmin (önizlemede hesaplanan).</summary>
public sealed record NewEstimate(int AthleteId, int RaceId, int PointId, DateTime Time, string Method,
    int PrevPointId, DateTime PrevTime, int NextPointId, DateTime NextTime, string Reason);

/// <summary>Asistanın uyguladığı değişiklik işlemi (geri alınabilir). Sorgular işlem oluşturmaz.</summary>
public sealed record AssistantOperation(long Id, DateTime CreatedUtc, string UserName, string Command, string Kind, string Summary,
    bool Undone, DateTime? UndoneUtc, string UndoneBy);

/// <summary>Sohbet geçmişi satırı. Role: 0 = kullanıcı, 1 = asistan.</summary>
public sealed record AssistantMessage(long Id, DateTime CreatedUtc, int Role, string Text, long? OperationId);

public sealed partial class EventDatabase
{
    /// <summary>
    /// Revizyon 26 (şema 12): asistan işlemleri, tahmini geçişler ve sohbet geçmişi. Kayıtlar silinmez (tetikleyici);
    /// tahmini geçişin zamanı ve dayandığı gerçek geçişler sonradan değiştirilemez, yalnızca durumu değişir.
    /// </summary>
    private const string AssistantSchema = """
        CREATE TABLE IF NOT EXISTS assistant_operations (
          id INTEGER PRIMARY KEY AUTOINCREMENT, created_utc_ticks INTEGER NOT NULL, user_name TEXT NOT NULL, command TEXT NOT NULL,
          kind TEXT NOT NULL, summary TEXT NOT NULL, undone INTEGER NOT NULL DEFAULT 0, undone_utc_ticks INTEGER, undone_by TEXT NOT NULL DEFAULT '');
        CREATE TRIGGER IF NOT EXISTS assistant_operations_no_delete BEFORE DELETE ON assistant_operations
        BEGIN SELECT RAISE(ABORT, 'Asistan islem gecmisi silinemez'); END;
        CREATE TABLE IF NOT EXISTS estimated_passes (
          id INTEGER PRIMARY KEY AUTOINCREMENT, operation_id INTEGER NOT NULL, athlete_id INTEGER NOT NULL, race_id INTEGER NOT NULL,
          point_id INTEGER NOT NULL, time_ticks INTEGER NOT NULL, method TEXT NOT NULL, prev_point_id INTEGER NOT NULL,
          prev_ticks INTEGER NOT NULL, next_point_id INTEGER NOT NULL, next_ticks INTEGER NOT NULL, reason TEXT NOT NULL,
          created_utc_ticks INTEGER NOT NULL, created_by TEXT NOT NULL, status INTEGER NOT NULL DEFAULT 0, status_utc_ticks INTEGER,
          status_note TEXT NOT NULL DEFAULT '');
        CREATE INDEX IF NOT EXISTS ix_estimated_athlete ON estimated_passes (athlete_id, point_id);
        CREATE TRIGGER IF NOT EXISTS estimated_passes_no_delete BEFORE DELETE ON estimated_passes
        BEGIN SELECT RAISE(ABORT, 'Tahmini gecis kayitlari silinemez'); END;
        CREATE TRIGGER IF NOT EXISTS estimated_passes_fixed BEFORE UPDATE OF time_ticks, athlete_id, point_id, prev_ticks, next_ticks, operation_id ON estimated_passes
        BEGIN SELECT RAISE(ABORT, 'Tahmini gecis degeri degistirilemez'); END;
        CREATE TABLE IF NOT EXISTS assistant_messages (
          id INTEGER PRIMARY KEY AUTOINCREMENT, created_utc_ticks INTEGER NOT NULL, role INTEGER NOT NULL, text TEXT NOT NULL, operation_id INTEGER);
        """;

    private static string Ticks(DateTime t) => t.Ticks.ToString(CultureInfo.InvariantCulture);

    public long AddAssistantMessage(int role, string text, long? operationId = null)
    {
        lock (_gate)
        {
            using var cmd = Cmd("INSERT INTO assistant_messages (created_utc_ticks, role, text, operation_id) VALUES ($a,$b,$c,$d); SELECT last_insert_rowid();",
                DateTime.UtcNow.Ticks, role, text, operationId);
            return (long)cmd.ExecuteScalar()!;
        }
    }

    /// <summary>Son <paramref name="max"/> sohbet satırı, eskiden yeniye.</summary>
    public List<AssistantMessage> GetAssistantMessages(int max = 500)
    {
        var list = new List<AssistantMessage>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id, created_utc_ticks, role, text, operation_id FROM assistant_messages ORDER BY id DESC LIMIT $a;", max);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new AssistantMessage(r.GetInt64(0), new DateTime(r.GetInt64(1), DateTimeKind.Utc), r.GetInt32(2), r.GetString(3),
                    r.IsDBNull(4) ? null : r.GetInt64(4)));
            }
        }
        list.Reverse();
        return list;
    }

    /// <summary>
    /// Tahminleri TEK veritabanı işlemiyle yazar (hata olursa hiçbiri yazılmaz). Aynı sporcu + nokta için etkin tahmin zaten varsa
    /// yenisi eklenmez (mükerrer yok). İşlem kaydı oluşur. Dönüş: işlem no, eklenen, atlanan.
    /// </summary>
    public (long OperationId, int Added, int Skipped) ApplyEstimates(string userName, string command, string summary, IReadOnlyList<NewEstimate> items)
    {
        lock (_gate)
        {
            using var tx = _c.BeginTransaction();
            long op;
            using (var cmd = Cmd("INSERT INTO assistant_operations (created_utc_ticks, user_name, command, kind, summary) VALUES ($a,$b,$c,'estimate',$d); SELECT last_insert_rowid();",
                       DateTime.UtcNow.Ticks, userName, command, summary))
            {
                cmd.Transaction = tx;
                op = (long)cmd.ExecuteScalar()!;
            }
            int added = 0, skipped = 0;
            var active = new HashSet<(int, int)>();
            using (var cmd = Cmd("SELECT athlete_id, point_id FROM estimated_passes WHERE status=0;"))
            {
                cmd.Transaction = tx;
                using var r = cmd.ExecuteReader();
                while (r.Read()) active.Add((r.GetInt32(0), r.GetInt32(1)));
            }
            using (var ins = Cmd("""
                INSERT INTO estimated_passes (operation_id, athlete_id, race_id, point_id, time_ticks, method, prev_point_id, prev_ticks,
                  next_point_id, next_ticks, reason, created_utc_ticks, created_by) VALUES ($a,$b,$c,$d,$e,$f,$g,$h,$i,$j,$k,$l,$m);
                """, op, 0, 0, 0, 0L, "", 0, 0L, 0, 0L, "", 0L, ""))
            {
                ins.Transaction = tx;
                long now = DateTime.UtcNow.Ticks;
                foreach (var e in items)
                {
                    if (!active.Add((e.AthleteId, e.PointId)))
                    {
                        skipped++;
                        continue;
                    }
                    ins.Parameters["$b"].Value = e.AthleteId;
                    ins.Parameters["$c"].Value = e.RaceId;
                    ins.Parameters["$d"].Value = e.PointId;
                    ins.Parameters["$e"].Value = e.Time.Ticks;
                    ins.Parameters["$f"].Value = e.Method;
                    ins.Parameters["$g"].Value = e.PrevPointId;
                    ins.Parameters["$h"].Value = e.PrevTime.Ticks;
                    ins.Parameters["$i"].Value = e.NextPointId;
                    ins.Parameters["$j"].Value = e.NextTime.Ticks;
                    ins.Parameters["$k"].Value = e.Reason;
                    ins.Parameters["$l"].Value = now;
                    ins.Parameters["$m"].Value = userName;
                    ins.ExecuteNonQuery();
                    added++;
                }
            }
            if (added > 0) InsertUndo(tx, new UndoRecord(UndoKinds.Passes, $"{command}: {summary}", "", op));
            tx.Commit();
            return (op, added, skipped);
        }
    }

    public List<EstimatedPass> GetEstimates(bool activeOnly = false)
    {
        var list = new List<EstimatedPass>();
        lock (_gate)
        {
            using var cmd = Cmd("""
                SELECT id, operation_id, athlete_id, race_id, point_id, time_ticks, method, prev_point_id, prev_ticks, next_point_id, next_ticks,
                  reason, created_utc_ticks, created_by, status, status_utc_ticks, status_note FROM estimated_passes
                """ + (activeOnly ? " WHERE status=0" : "") + " ORDER BY id;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new EstimatedPass(r.GetInt64(0), r.GetInt64(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4), new DateTime(r.GetInt64(5)),
                    r.GetString(6), r.GetInt32(7), new DateTime(r.GetInt64(8)), r.GetInt32(9), new DateTime(r.GetInt64(10)), r.GetString(11),
                    new DateTime(r.GetInt64(12), DateTimeKind.Utc), r.GetString(13), (EstimateStatus)r.GetInt32(14),
                    r.IsDBNull(15) ? null : new DateTime(r.GetInt64(15), DateTimeKind.Utc), r.GetString(16)));
            }
        }
        return list;
    }

    public List<AssistantOperation> GetAssistantOperations()
    {
        var list = new List<AssistantOperation>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id, created_utc_ticks, user_name, command, kind, summary, undone, undone_utc_ticks, undone_by FROM assistant_operations ORDER BY id;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new AssistantOperation(r.GetInt64(0), new DateTime(r.GetInt64(1), DateTimeKind.Utc), r.GetString(2), r.GetString(3), r.GetString(4),
                    r.GetString(5), r.GetInt32(6) != 0, r.IsDBNull(7) ? null : new DateTime(r.GetInt64(7), DateTimeKind.Utc), r.GetString(8)));
            }
        }
        return list;
    }

    /// <summary>
    /// İşlemi geri alır (tek veritabanı işlemi): işlemin etkin tahminleri "geri alındı" olur. Gerçek veriyle değiştirilmiş tahminler
    /// geçmişte "gerçek veri" olarak kalır; ham okumalar ve gerçek geçişler hiç etkilenmez. Geri alınan tahmin sayısını döndürür.
    /// </summary>
    /// <summary>Revizyon 74: Manuel Derece Ekle işlemiyle yenilenen tahminin durum notu (geri almada bu notla bulunur).</summary>
    public static string RenewedNote(long operationId) => $"İşlem #{operationId} ile yenilendi";

    public int UndoAssistantOperation(long operationId, string userName)
    {
        lock (_gate)
        {
            using var tx = _c.BeginTransaction();
            long now = DateTime.UtcNow.Ticks;
            int n;
            using (var cmd = Cmd("UPDATE assistant_operations SET undone=1, undone_utc_ticks=$b, undone_by=$c WHERE id=$a AND undone=0;", operationId, now, userName))
            {
                cmd.Transaction = tx;
                if (cmd.ExecuteNonQuery() == 0) throw new InvalidOperationException("İşlem bulunamadı ya da zaten geri alınmış.");
            }
            using (var cmd = Cmd("UPDATE estimated_passes SET status=2, status_utc_ticks=$b, status_note=$c WHERE operation_id=$a AND status=0;",
                       operationId, now, "Geri alındı: " + userName))
            {
                cmd.Transaction = tx;
                n = cmd.ExecuteNonQuery();
            }
            // Revizyon 74: bu işlemle yenilenen eski tahminler yeniden etkin olur (yalnızca o tahminlerin durumu; değerleri hiç değişmedi).
            using (var cmd = Cmd("UPDATE estimated_passes SET status=0, status_utc_ticks=NULL, status_note='' WHERE status=1 AND status_note=$a;", RenewedNote(operationId)))
            {
                cmd.Transaction = tx;
                cmd.ExecuteNonQuery();
            }
            // Revizyon 34: işlemin manuel geçişleri / düzeltmeleri iptal edilir (kayıt ve işlem bilgisi silinmez).
            using (var cmd = Cmd("UPDATE manual_times SET deleted=1 WHERE deleted=0 AND id IN (SELECT manual_id FROM manual_time_info WHERE operation_id=$a);", operationId))
            {
                cmd.Transaction = tx;
                n += cmd.ExecuteNonQuery();
            }
            tx.Commit();
            return n;
        }
    }

    /// <summary>Gerçek geçiş gelen tahminleri "gerçek veriyle değiştirildi" yapar (tek işlem). Değiştirilen sayısı.</summary>
    public int SupersedeEstimates(IReadOnlyCollection<long> ids, string note)
    {
        if (ids.Count == 0) return 0;
        lock (_gate)
        {
            using var tx = _c.BeginTransaction();
            int n = 0;
            using var cmd = Cmd("UPDATE estimated_passes SET status=1, status_utc_ticks=$b, status_note=$c WHERE id=$a AND status=0;", 0L, DateTime.UtcNow.Ticks, note);
            cmd.Transaction = tx;
            foreach (long id in ids)
            {
                cmd.Parameters["$a"].Value = id;
                n += cmd.ExecuteNonQuery();
            }
            tx.Commit();
            return n;
        }
    }
}
