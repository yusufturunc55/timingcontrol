using Microsoft.Data.Sqlite;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Storage.Tests;

/// <summary>
/// Revizyon 26 (şema 12): asistan işlemleri, tahmini geçişler ve sohbet geçmişi yarışın veritabanında. Tahminler ham okumalardan ayrı
/// tabloda; silinemez, değerleri değiştirilemez (yalnızca durum: etkin / gerçek veriyle değiştirildi / geri alındı).
/// </summary>
public class Revizyon26StorageTests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);

    private static NewEstimate E(int athlete, int point, int minutes) =>
        new(athlete, 1, point, Gun.AddMinutes(minutes), "Doğrusal", 2, Gun.AddMinutes(10), 4, Gun.AddMinutes(50), "test");

    [Fact]
    public void Sema_11_dosyasi_12_ye_yukseltilir_veri_korunur()
    {
        using var dir = new TempDir();
        string path = dir.File("s11.tcc");
        using (var db = EventDatabase.Create(path, "S11", DataClass.Real))
        {
            db.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        }
        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = """
                DROP TABLE assistant_messages; DROP TRIGGER estimated_passes_no_delete; DROP TRIGGER estimated_passes_fixed; DROP TABLE estimated_passes;
                DROP TRIGGER assistant_operations_no_delete; DROP TABLE assistant_operations; UPDATE meta SET value='11' WHERE key='schema_version';
                """;
            cmd.ExecuteNonQuery();
        }
        using var up = EventDatabase.Open(path);
        Assert.True(int.Parse(up.GetSetting("schema_version")!) >= 12);   // Revizyon 34: güncel şema 13; 12'nin tabloları da oluşmuş olmalı
        Assert.Equal(EventDatabase.SchemaVersion.ToString(), up.GetSetting("schema_version"));
        Assert.Equal("10K", Assert.Single(up.GetRaces()).Name);
        Assert.Empty(up.GetEstimates(activeOnly: false));
        Assert.Empty(up.GetAssistantOperations());
        Assert.Empty(up.GetAssistantMessages());
    }

    [Fact]
    public void Tahmin_tek_islemde_eklenir_mukerrer_atlanir_geri_alinir_silinemez()
    {
        using var dir = new TempDir();
        string path = dir.File("r26.tcc");
        using (var db = EventDatabase.Create(path, "R26", DataClass.Real))
        {
            var (op, added, skipped) = db.ApplyEstimates("operator", "CP2 tahmin et", "özet", [E(1, 3, 30), E(2, 3, 31), E(1, 3, 32)]);
            Assert.Equal(2, added);
            Assert.Equal(1, skipped);                                   // aynı sporcu + nokta için ikinci etkin tahmin yok
            var (op2, added2, skipped2) = db.ApplyEstimates("operator", "tekrar", "özet", [E(1, 3, 33), E(3, 3, 34)]);
            Assert.Equal((1, 1), (added2, skipped2));
            Assert.Equal(3, db.GetEstimates(activeOnly: true).Count);

            long first = db.GetEstimates(activeOnly: true).Single(e => e.AthleteId == 2).Id;
            Assert.Equal(1, db.SupersedeEstimates([first], "gerçek geldi"));
            Assert.Equal(2, db.UndoAssistantOperation(op2, "operator") + db.UndoAssistantOperation(op, "operator"));
            Assert.Throws<InvalidOperationException>(() => db.UndoAssistantOperation(op, "operator"));
            var all = db.GetEstimates(activeOnly: false);
            Assert.Equal(3, all.Count);
            Assert.Equal(EstimateStatus.Superseded, all.Single(e => e.Id == first).Status);
            Assert.Equal(2, all.Count(e => e.Status == EstimateStatus.Undone));
            Assert.All(db.GetAssistantOperations(), o => Assert.True(o.Undone));
            db.AddAssistantMessage(0, "CP2 tahmin et");
            db.AddAssistantMessage(1, "yanıt", op);
        }
        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            foreach (string sql in new[]
                     {
                         "DELETE FROM estimated_passes;", "DELETE FROM assistant_operations;",
                         "UPDATE estimated_passes SET time_ticks = time_ticks + 1;", "UPDATE estimated_passes SET point_id = 99;",
                     })
            {
                using var cmd = raw.CreateCommand();
                cmd.CommandText = sql;
                Assert.Throws<SqliteException>(() => cmd.ExecuteNonQuery());
            }
        }
        using var re = EventDatabase.Open(path);
        Assert.Equal(3, re.GetEstimates(activeOnly: false).Count);
        Assert.Equal(2, re.GetAssistantOperations().Count);
        var msgs = re.GetAssistantMessages();
        Assert.Equal(["CP2 tahmin et", "yanıt"], msgs.Select(m => m.Text));
        Assert.NotNull(msgs[1].OperationId);
    }
}
