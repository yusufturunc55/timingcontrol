using Microsoft.Data.Sqlite;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Storage.Tests;

/// <summary>
/// Revizyon 34 (şema 13): manuel geçiş işlem bilgisi ve ödül kuralları yarışın veritabanında. Manuel geçiş ve bilgisi silinemez;
/// bilgisi değiştirilemez; geri almada yalnızca iptal edilir. Şema 12 dosyası 13'e veri kaybı olmadan yükseltilir.
/// </summary>
public class Revizyon34StorageTests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);

    private static NewManualEntry M(string bib, int point, int minutes, ManualEntryKind kind = ManualEntryKind.Entry) =>
        new(bib, 7, point, Gun.AddMinutes(minutes), kind, 1, $"0:{minutes:00}:00", Gun, "Görevli formu", "Reader arızası", kind == ManualEntryKind.Correction ? "Hakem" : "",
            kind == ManualEntryKind.Correction ? Gun.AddMinutes(minutes - 1) : null, "");

    private static void Raw(string path, string sql)
    {
        using var c = new SqliteConnection($"Data Source={path};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void Manuel_gecis_tek_islemde_yazilir_bilgisi_okunur_silinemez_degistirilemez_geri_almada_iptal()
    {
        using var dir = new TempDir();
        string path = dir.File("m.tcc");
        long op;
        using (var db = EventDatabase.Create(path, "M", DataClass.Real))
        {
            Assert.Equal(EventDatabase.SchemaVersion.ToString(), db.GetSetting("schema_version"));
            Assert.True(EventDatabase.SchemaVersion >= 13); // Revizyon 36: şema 14
            (op, var ids) = db.AddManualEntries("kullanici", "Manuel derece girişi", "manual", "özet", [M("12", 3, 30), M("12", 4, 40, ManualEntryKind.Correction)]);
            Assert.Equal(2, ids.Count);
            var all = db.GetManualEntries();
            Assert.Equal(2, all.Count);
            Assert.All(all, m => Assert.Equal(op, m.OperationId));
            var corr = all.Single(m => m.Kind == ManualEntryKind.Correction);
            Assert.Equal("Hakem", corr.ApprovedBy);
            Assert.Equal(Gun.AddMinutes(39), corr.ReplacedTime);
            Assert.Equal(Gun, all[0].ReferenceTime);
            Assert.Equal("kullanici", all[0].CreatedBy);
            Assert.Equal(2, db.GetManualEntriesOf(op).Count);

            db.UndoAssistantOperation(op, "kullanici");
            Assert.All(db.GetManualEntries(), m => Assert.True(m.Cancelled));   // silinmedi, iptal
        }
        Assert.ThrowsAny<SqliteException>(() => Raw(path, "DELETE FROM manual_times;"));
        Assert.ThrowsAny<SqliteException>(() => Raw(path, "DELETE FROM manual_time_info;"));
        Assert.ThrowsAny<SqliteException>(() => Raw(path, "UPDATE manual_time_info SET reason='x';"));
        using var again = EventDatabase.Open(path);
        Assert.Equal(2, again.GetManualEntries().Count);
    }

    [Fact]
    public void Odul_kurallari_mesafe_basina_kaydedilir_guncellenir_kaldirilir_negatif_reddedilir()
    {
        using var dir = new TempDir();
        using var db = EventDatabase.Create(dir.File("o.tcc"), "O", DataClass.Real);
        Assert.Empty(db.GetAwardRules());
        db.SaveAwardRule(new AwardRuleRecord(1, 3, 3, 3, 3, 0, 1, DateTime.UtcNow, "a"));
        db.SaveAwardRule(new AwardRuleRecord(2, 0, 0, 0, 0, 0, 0, DateTime.UtcNow, "a"));
        db.SaveAwardRule(new AwardRuleRecord(1, 5, 3, 3, 3, 0, 2, DateTime.UtcNow, "b"));   // güncelleme
        var rules = db.GetAwardRules().OrderBy(r => r.RaceId).ToList();
        Assert.Equal(2, rules.Count);
        Assert.Equal(5, rules[0].Overall);
        Assert.Equal(2, rules[0].Reserve);
        Assert.Equal("b", rules[0].UpdatedBy);
        Assert.ThrowsAny<Exception>(() => db.SaveAwardRule(new AwardRuleRecord(3, -1, 0, 0, 0, 0, 0, DateTime.UtcNow, "a")));
        db.RemoveAwardRule(2);
        Assert.Single(db.GetAwardRules());
    }

    [Fact]
    public void Sema_12_dosyasi_13_e_yukseltilir_eski_manuel_zamanlar_korunur()
    {
        using var dir = new TempDir();
        string path = dir.File("s12.tcc");
        using (var db = EventDatabase.Create(path, "S12", DataClass.Real))
        {
            db.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        }
        // Şema 12: Revizyon 34 tabloları / tetikleyicileri yok; Revizyon 34 öncesi bir manuel zaman var.
        Raw(path, """
            DROP TRIGGER manual_time_info_no_delete; DROP TRIGGER manual_time_info_fixed; DROP TRIGGER manual_times_no_delete;
            DROP TABLE manual_time_info; DROP TABLE award_rules; UPDATE meta SET value='12' WHERE key='schema_version';
            INSERT INTO manual_times(bib,point_id,time_ticks,note,created_utc_ticks,deleted) VALUES ('5', 2, 638000000000000000, 'eski not', 0, 0);
            """);
        using var up = EventDatabase.Open(path);
        Assert.Equal(EventDatabase.SchemaVersion.ToString(), up.GetSetting("schema_version")); // Revizyon 36: güncel şemaya yükselir
        var old = Assert.Single(up.GetManualEntries());
        Assert.Equal("5", old.Bib);
        Assert.Equal(0, old.OperationId);          // bilgisi yok (Revizyon 34 öncesi)
        Assert.Equal("eski not", old.Note);
        Assert.Empty(up.GetAwardRules());
        Assert.Equal("10K", Assert.Single(up.GetRaces()).Name);
    }
}
