using Microsoft.Data.Sqlite;
using Timing.Racing;

namespace Timing.Storage;

/// <summary>Revizyon 74: geri alma kaydının türü.</summary>
public static class UndoKinds
{
    /// <summary>Sporcu bilgisi / durum / mesafe / grup değişikliği (tekli ya da toplu); yük = önce / sonra sporcu kayıtları.</summary>
    public const string Athletes = "athletes";
    /// <summary>Manuel derece, düzeltme ya da tahmini geçiş işlemi; <see cref="UndoEntry.OperationId"/> = assistant_operations kaydı.</summary>
    public const string Passes = "passes";
}

/// <summary>Yazılacak geri alma kaydı (değişiklikle AYNI veritabanı işleminde yazılır).</summary>
public sealed record UndoRecord(string Kind, string Description, string Payload, long? OperationId = null);

/// <summary>Kalıcı geri alma geçmişi satırı (yarışa özel, YBT.db). Kayıtlar silinmez; geri alınınca işaretlenir.</summary>
public sealed record UndoEntry(long Id, DateTime CreatedUtc, string UserName, string Kind, string Description, string Payload, long? OperationId,
    bool Undone, DateTime? UndoneUtc, string UndoneBy, string UndoNote);

public sealed partial class EventDatabase
{
    /// <summary>Revizyon 74 (şema 16): sporcu kişisel / ek bilgi sütunları (metin; telefon sayıya çevrilmez).</summary>
    private const string Revision74AthleteColumns = """
        ALTER TABLE athletes ADD COLUMN email TEXT NOT NULL DEFAULT '';
        ALTER TABLE athletes ADD COLUMN phone TEXT NOT NULL DEFAULT '';
        ALTER TABLE athletes ADD COLUMN city TEXT NOT NULL DEFAULT '';
        ALTER TABLE athletes ADD COLUMN town TEXT NOT NULL DEFAULT '';
        ALTER TABLE athletes ADD COLUMN extra_json TEXT NOT NULL DEFAULT '';
        """;

    /// <summary>Revizyon 91 (şema 17): StartList "Sıra No" (göğüs numarasından ayrı) ve "İkinci Ad".</summary>
    private const string Revision91AthleteColumns = """
        ALTER TABLE athletes ADD COLUMN seq_no TEXT NOT NULL DEFAULT '';
        ALTER TABLE athletes ADD COLUMN middle_name TEXT NOT NULL DEFAULT '';
        """;

    /// <summary>
    /// Revizyon 74 (şema 16): kalıcı geri alma geçmişi. Satır silinmez (tetikleyici); yük ve açıklama sonradan değiştirilemez.
    /// Ham okumalar, canlı veri, merkezi aktarım, resmi start ve reader komutları bu tabloya HİÇ yazılmaz (geri alma kapsamı dışında).
    /// </summary>
    private const string Revision74Schema = """
        CREATE TABLE IF NOT EXISTS undo_history (
          id INTEGER PRIMARY KEY AUTOINCREMENT, created_utc_ticks INTEGER NOT NULL, user_name TEXT NOT NULL, kind TEXT NOT NULL,
          description TEXT NOT NULL, payload TEXT NOT NULL, operation_id INTEGER, undone INTEGER NOT NULL DEFAULT 0,
          undone_utc_ticks INTEGER, undone_by TEXT NOT NULL DEFAULT '', undo_note TEXT NOT NULL DEFAULT '');
        CREATE TRIGGER IF NOT EXISTS undo_history_no_delete BEFORE DELETE ON undo_history
        BEGIN SELECT RAISE(ABORT, 'Geri alma gecmisi silinemez'); END;
        CREATE TRIGGER IF NOT EXISTS undo_history_fixed BEFORE UPDATE OF kind, description, payload, operation_id, created_utc_ticks ON undo_history
        BEGIN SELECT RAISE(ABORT, 'Geri alma kaydi degistirilemez'); END;
        """;

    /// <summary>Geri alma kaydını verilen işlemde yazar (değişiklikle birlikte işlenir ya da birlikte geri döner).</summary>
    private void InsertUndo(SqliteTransaction tx, UndoRecord undo)
    {
        using var cmd = Cmd("INSERT INTO undo_history (created_utc_ticks, user_name, kind, description, payload, operation_id) VALUES ($a,$b,$c,$d,$e,$f);",
            DateTime.UtcNow.Ticks, UndoUser, undo.Kind, undo.Description, undo.Payload, undo.OperationId is long op ? op : null);
        cmd.Transaction = tx;
        cmd.ExecuteNonQuery();
    }

    /// <summary>Geri alma kayıtlarına yazılan kullanıcı adı (Windows oturumu).</summary>
    public static string UndoUser => Environment.UserName is { Length: > 0 } u ? u : "kullanıcı";

    /// <summary>Geri alma geçmişi (eskiden yeniye).</summary>
    public List<UndoEntry> GetUndoHistory()
    {
        var list = new List<UndoEntry>();
        lock (_gate)
        {
            using var cmd = Cmd("""
                SELECT id, created_utc_ticks, user_name, kind, description, payload, operation_id, undone, undone_utc_ticks, undone_by, undo_note
                FROM undo_history ORDER BY id;
                """);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new UndoEntry(r.GetInt64(0), new DateTime(r.GetInt64(1), DateTimeKind.Utc), r.GetString(2), r.GetString(3), r.GetString(4),
                    r.GetString(5), r.IsDBNull(6) ? null : r.GetInt64(6), r.GetInt32(7) != 0,
                    r.IsDBNull(8) ? null : new DateTime(r.GetInt64(8), DateTimeKind.Utc), r.GetString(9), r.GetString(10)));
            }
        }
        return list;
    }

    /// <summary>Geri alma kaydını "geri alındı" işaretler (iş başka yoldan geri alındıysa da). Zaten işaretliyse false.</summary>
    public bool MarkUndone(long undoId, string note)
    {
        lock (_gate)
        {
            using var cmd = Cmd("UPDATE undo_history SET undone=1, undone_utc_ticks=$b, undone_by=$c, undo_note=$d WHERE id=$a AND undone=0;",
                undoId, DateTime.UtcNow.Ticks, UndoUser, note);
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    /// <summary>
    /// Sporcu değişikliğini geri alır — TEK işlem: <paramref name="restore"/> önceki halleriyle (aynı Id) yazılır, <paramref name="remove"/>
    /// (işlemde oluşturulan kayıtlar) silinir ve geri alma kaydı işaretlenir. Hata olursa hiçbiri yazılmaz.
    /// </summary>
    public void ApplyAthleteUndo(long undoId, IReadOnlyList<Athlete> restore, IReadOnlyList<int> remove, string note)
    {
        lock (_gate)
        {
            using var tx = _c.BeginTransaction();
            using (var mark = Cmd("UPDATE undo_history SET undone=1, undone_utc_ticks=$b, undone_by=$c, undo_note=$d WHERE id=$a AND undone=0;",
                       undoId, DateTime.UtcNow.Ticks, UndoUser, note))
            {
                mark.Transaction = tx;
                if (mark.ExecuteNonQuery() == 0) throw new InvalidOperationException("Geri alma kaydı bulunamadı ya da zaten geri alınmış.");
            }
            foreach (int id in remove)
            {
                using var del = Cmd("DELETE FROM athletes WHERE id=$a;", id);
                del.Transaction = tx;
                del.ExecuteNonQuery();
            }
            foreach (var a in restore)
            {
                using var up = Cmd("""
                    INSERT INTO athletes(id,bib,chip_id,first_name,last_name,race_id,country,club,gender,age_category,status_override,birth,group_id,email,phone,city,town,extra_json,seq_no,middle_name)
                    VALUES ($a,$b,$c,$d,$e,$f,$g,$h,$i,$j,$k,$l,$m,$n,$o,$p,$q,$r,$s,$t)
                    ON CONFLICT(id) DO UPDATE SET bib=excluded.bib, chip_id=excluded.chip_id, first_name=excluded.first_name,
                      last_name=excluded.last_name, race_id=excluded.race_id, country=excluded.country, club=excluded.club,
                      gender=excluded.gender, age_category=excluded.age_category, status_override=excluded.status_override, birth=excluded.birth,
                      group_id=excluded.group_id, email=excluded.email, phone=excluded.phone, city=excluded.city, town=excluded.town,
                      extra_json=excluded.extra_json, seq_no=excluded.seq_no, middle_name=excluded.middle_name;
                    """, a.Id, a.Bib, a.ChipId, a.FirstName, a.LastName, a.RaceId, a.Country, a.Club, a.Gender, a.AgeCategory,
                    a.StatusOverride is { } st ? (int)st : null, a.BirthDate, a.GroupId, a.Email, a.Phone, a.City, a.Town, a.Extra, a.SeqNo, a.MiddleName);
                up.Transaction = tx;
                up.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <summary>Sporcuyu siler ve geri alma kaydını AYNI işlemde yazar (Revizyon 74).</summary>
    public void DeleteAthlete(int athleteId, UndoRecord undo)
    {
        lock (_gate)
        {
            using var tx = _c.BeginTransaction();
            using (var del = Cmd("DELETE FROM athletes WHERE id=$a;", athleteId))
            {
                del.Transaction = tx;
                del.ExecuteNonQuery();
            }
            InsertUndo(tx, undo);
            tx.Commit();
        }
    }
}
