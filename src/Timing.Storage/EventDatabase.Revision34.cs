namespace Timing.Storage;

/// <summary>Revizyon 34: manuel geçiş kaydının türü.</summary>
public enum ManualEntryKind
{
    /// <summary>Eksik noktaya elle girilen geçiş (kamera, yedek reader, görevli kaydı …).</summary>
    Entry = 0,
    /// <summary>Mevcut gerçek ölçümün yetkili onaylı düzeltmesi (ham okuma değişmez; sonuç düzeltilmiş zamanı kullanır).</summary>
    Correction = 1,
}

/// <summary>Eklenecek manuel geçiş (tek işlemde yazılır).</summary>
/// <param name="InputMode">0 = mutlak saat, 1 = Gun derecesi, 2 = Mat derecesi (Timing.Racing.ManualInputMode).</param>
/// <param name="ReferenceTime">Derece girişinde kullanılan referans (resmi start ya da start matı); mutlak saatte null.</param>
/// <param name="ReplacedTime">Düzeltmede, düzeltilen gerçek ölçümün zamanı (bilgi).</param>
public sealed record NewManualEntry(string Bib, int AthleteId, int PointId, DateTime Time, ManualEntryKind Kind, int InputMode, string InputText,
    DateTime? ReferenceTime, string Source, string Reason, string ApprovedBy, DateTime? ReplacedTime, string Warnings);

/// <summary>Kayıtlı manuel geçiş ve işlem bilgisi. <see cref="OperationId"/> 0 ise kayıt Revizyon 34 öncesi manuel zamandır (bilgisi yok).</summary>
public sealed record ManualEntryRecord(int ManualId, string Bib, int PointId, DateTime Time, string Note, DateTime CreatedUtc, bool Cancelled,
    long OperationId, int AthleteId, ManualEntryKind Kind, int InputMode, string InputText, DateTime? ReferenceTime, string Source, string Reason,
    string CreatedBy, string ApprovedBy, DateTime? ReplacedTime, string Warnings);

/// <summary>Revizyon 34: mesafe başına ödül kuralı kaydı (ödül verilen sporcu sayıları). 0 = bu klasmanda ödül yok.</summary>
public sealed record AwardRuleRecord(int RaceId, int Overall, int Male, int Female, int AgeCategory, int Group, int Reserve, DateTime UpdatedUtc, string UpdatedBy);

public sealed partial class EventDatabase
{
    /// <summary>
    /// Revizyon 34 (şema 13): manuel geçiş işlem bilgisi (kaynak, neden, giriş biçimi, onaylayan) ve mesafe başına ödül kuralları.
    /// İşlem bilgisi silinemez ve değiştirilemez (tetikleyici); manuel geçişin kendisi silinmez, geri almada iptal edilir.
    /// </summary>
    private const string Revision34Schema = """
        CREATE TABLE IF NOT EXISTS manual_time_info (
          manual_id INTEGER PRIMARY KEY, operation_id INTEGER NOT NULL, athlete_id INTEGER NOT NULL, kind INTEGER NOT NULL,
          input_mode INTEGER NOT NULL, input_text TEXT NOT NULL, reference_ticks INTEGER, source TEXT NOT NULL, reason TEXT NOT NULL,
          created_by TEXT NOT NULL, approved_by TEXT NOT NULL, created_utc_ticks INTEGER NOT NULL, replaced_ticks INTEGER,
          warnings TEXT NOT NULL DEFAULT '');
        CREATE INDEX IF NOT EXISTS ix_manual_info_op ON manual_time_info (operation_id);
        CREATE TRIGGER IF NOT EXISTS manual_time_info_no_delete BEFORE DELETE ON manual_time_info
        BEGIN SELECT RAISE(ABORT, 'Manuel gecis islem bilgisi silinemez'); END;
        CREATE TRIGGER IF NOT EXISTS manual_time_info_fixed BEFORE UPDATE ON manual_time_info
        BEGIN SELECT RAISE(ABORT, 'Manuel gecis islem bilgisi degistirilemez'); END;
        CREATE TRIGGER IF NOT EXISTS manual_times_no_delete BEFORE DELETE ON manual_times
        BEGIN SELECT RAISE(ABORT, 'Manuel gecis kayitlari silinemez'); END;
        CREATE TABLE IF NOT EXISTS award_rules (
          race_id INTEGER PRIMARY KEY, overall INTEGER NOT NULL, male INTEGER NOT NULL, female INTEGER NOT NULL, age_category INTEGER NOT NULL,
          race_group INTEGER NOT NULL, reserve INTEGER NOT NULL, updated_utc_ticks INTEGER NOT NULL, updated_by TEXT NOT NULL);
        """;

    /// <summary>
    /// Manuel geçişleri TEK veritabanı işlemiyle yazar (hata olursa hiçbiri yazılmaz) ve işlem kaydı oluşturur (geri alınabilir).
    /// Dönüş: işlem no ve eklenen manuel geçiş numaraları (girişle aynı sırada).
    /// </summary>
    /// <param name="estimates">Revizyon 74: aynı işlemde yazılan tahmini ara geçişler (Manuel Derece Ekle). Motora verilmez.</param>
    /// <param name="supersede">Revizyon 74: bu işlemle yenilenen etkin tahminler ("yenilendi"; işlem geri alınınca yeniden etkin olur).</param>
    public (long OperationId, IReadOnlyList<int> ManualIds) AddManualEntries(string userName, string command, string kind, string summary,
        IReadOnlyList<NewManualEntry> items, IReadOnlyList<NewEstimate>? estimates = null, IReadOnlyCollection<long>? supersede = null)
    {
        if (items.Count == 0 && estimates is not { Count: > 0 }) throw new ArgumentException("Kaydedilecek manuel geçiş yok.");
        lock (_gate)
        {
            using var tx = _c.BeginTransaction();
            long now = DateTime.UtcNow.Ticks;
            long op;
            using (var cmd = Cmd("INSERT INTO assistant_operations (created_utc_ticks, user_name, command, kind, summary) VALUES ($a,$b,$c,$d,$e); SELECT last_insert_rowid();",
                       now, userName, command, kind, summary))
            {
                cmd.Transaction = tx;
                op = (long)cmd.ExecuteScalar()!;
            }
            var ids = new List<int>(items.Count);
            using var mt = Cmd("INSERT INTO manual_times(bib,point_id,time_ticks,note,created_utc_ticks,deleted) VALUES ($a,$b,$c,$d,$e,0); SELECT last_insert_rowid();",
                "", 0, 0L, "", now);
            mt.Transaction = tx;
            using var info = Cmd("""
                INSERT INTO manual_time_info (manual_id, operation_id, athlete_id, kind, input_mode, input_text, reference_ticks, source, reason,
                  created_by, approved_by, created_utc_ticks, replaced_ticks, warnings) VALUES ($a,$b,$c,$d,$e,$f,$g,$h,$i,$j,$k,$l,$m,$n);
                """, 0L, op, 0, 0, 0, "", null, "", "", userName, "", now, null, "");
            info.Transaction = tx;
            foreach (var e in items)
            {
                mt.Parameters["$a"].Value = e.Bib;
                mt.Parameters["$b"].Value = e.PointId;
                mt.Parameters["$c"].Value = e.Time.Ticks;
                mt.Parameters["$d"].Value = e.Reason;
                long id = (long)mt.ExecuteScalar()!;
                ids.Add((int)id);
                info.Parameters["$a"].Value = id;
                info.Parameters["$c"].Value = e.AthleteId;
                info.Parameters["$d"].Value = (int)e.Kind;
                info.Parameters["$e"].Value = e.InputMode;
                info.Parameters["$f"].Value = e.InputText;
                info.Parameters["$g"].Value = e.ReferenceTime is DateTime r ? r.Ticks : DBNull.Value;
                info.Parameters["$h"].Value = e.Source;
                info.Parameters["$i"].Value = e.Reason;
                info.Parameters["$k"].Value = e.ApprovedBy;
                info.Parameters["$m"].Value = e.ReplacedTime is DateTime rp ? rp.Ticks : DBNull.Value;
                info.Parameters["$n"].Value = e.Warnings;
                info.ExecuteNonQuery();
            }
            if (supersede is { Count: > 0 })
            {
                using var sup = Cmd("UPDATE estimated_passes SET status=1, status_utc_ticks=$b, status_note=$c WHERE id=$a AND status=0;", 0L, now, RenewedNote(op));
                sup.Transaction = tx;
                foreach (long id in supersede)
                {
                    sup.Parameters["$a"].Value = id;
                    sup.ExecuteNonQuery();
                }
            }
            if (estimates is { Count: > 0 })
            {
                using var ins = Cmd("""
                    INSERT INTO estimated_passes (operation_id, athlete_id, race_id, point_id, time_ticks, method, prev_point_id, prev_ticks,
                      next_point_id, next_ticks, reason, created_utc_ticks, created_by) VALUES ($a,$b,$c,$d,$e,$f,$g,$h,$i,$j,$k,$l,$m);
                    """, op, 0, 0, 0, 0L, "", 0, 0L, 0, 0L, "", now, userName);
                ins.Transaction = tx;
                foreach (var e in estimates)
                {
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
                    ins.ExecuteNonQuery();
                }
            }
            InsertUndo(tx, new UndoRecord(UndoKinds.Passes, $"{command}: {summary}", "", op));
            tx.Commit();
            return (op, ids);
        }
    }

    /// <summary>Tüm manuel geçişler (iptal edilenler dahil) ve işlem bilgileri; Revizyon 34 öncesi kayıtların bilgisi boştur.</summary>
    public List<ManualEntryRecord> GetManualEntries()
    {
        var list = new List<ManualEntryRecord>();
        lock (_gate)
        {
            using var cmd = Cmd("""
                SELECT m.id, m.bib, m.point_id, m.time_ticks, m.note, m.created_utc_ticks, m.deleted,
                  i.operation_id, i.athlete_id, i.kind, i.input_mode, i.input_text, i.reference_ticks, i.source, i.reason, i.created_by, i.approved_by,
                  i.replaced_ticks, i.warnings
                FROM manual_times m LEFT JOIN manual_time_info i ON i.manual_id = m.id ORDER BY m.id;
                """);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                bool info = !r.IsDBNull(7);
                list.Add(new ManualEntryRecord(r.GetInt32(0), r.GetString(1), r.GetInt32(2), new DateTime(r.GetInt64(3)), r.GetString(4),
                    new DateTime(r.GetInt64(5), DateTimeKind.Utc), r.GetInt32(6) != 0,
                    info ? r.GetInt64(7) : 0, info ? r.GetInt32(8) : 0, info ? (ManualEntryKind)r.GetInt32(9) : ManualEntryKind.Entry,
                    info ? r.GetInt32(10) : 0, info ? r.GetString(11) : "", info && !r.IsDBNull(12) ? new DateTime(r.GetInt64(12)) : null,
                    info ? r.GetString(13) : "", info ? r.GetString(14) : r.GetString(4), info ? r.GetString(15) : "", info ? r.GetString(16) : "",
                    info && !r.IsDBNull(17) ? new DateTime(r.GetInt64(17)) : null, info ? r.GetString(18) : ""));
            }
        }
        return list;
    }

    /// <summary>İşlemin iptal edilmemiş manuel geçişleri (geri alma için).</summary>
    public List<ManualEntryRecord> GetManualEntriesOf(long operationId) =>
        [.. GetManualEntries().Where(e => e.OperationId == operationId && !e.Cancelled)];

    // ---------------- ödül kuralları ----------------

    public List<AwardRuleRecord> GetAwardRules()
    {
        var list = new List<AwardRuleRecord>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT race_id, overall, male, female, age_category, race_group, reserve, updated_utc_ticks, updated_by FROM award_rules ORDER BY race_id;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new AwardRuleRecord(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5), r.GetInt32(6),
                    new DateTime(r.GetInt64(7), DateTimeKind.Utc), r.GetString(8)));
            }
        }
        return list;
    }

    /// <summary>Mesafenin ödül kuralını yazar (varsa değiştirir). Negatif sayı kabul edilmez.</summary>
    public void SaveAwardRule(AwardRuleRecord rule)
    {
        if (rule.Overall < 0 || rule.Male < 0 || rule.Female < 0 || rule.AgeCategory < 0 || rule.Group < 0 || rule.Reserve < 0)
        {
            throw new ArgumentException("Ödül sayıları negatif olamaz.");
        }
        Exec("""
            INSERT INTO award_rules (race_id, overall, male, female, age_category, race_group, reserve, updated_utc_ticks, updated_by)
            VALUES ($a,$b,$c,$d,$e,$f,$g,$h,$i)
            ON CONFLICT(race_id) DO UPDATE SET overall=$b, male=$c, female=$d, age_category=$e, race_group=$f, reserve=$g, updated_utc_ticks=$h, updated_by=$i;
            """, rule.RaceId, rule.Overall, rule.Male, rule.Female, rule.AgeCategory, rule.Group, rule.Reserve, DateTime.UtcNow.Ticks, rule.UpdatedBy);
    }

    /// <summary>Mesafenin ödül kuralını kaldırır (kurallar "tanımlanmamış" olur; korumasız toplu işlem yapılamaz).</summary>
    public void RemoveAwardRule(int raceId) => Exec("DELETE FROM award_rules WHERE race_id=$a;", raceId);
}
