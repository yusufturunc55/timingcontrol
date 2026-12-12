using Microsoft.Data.Sqlite;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Storage.Tests;

/// <summary>Revizyon 41 (şema 15): bilgisayarlar ve mesafe kurulum bilgisi (planlanan start, ödül dayanağı). Yalnızca ekleme; eski veri değişmez.</summary>
public class Revizyon41StorageTests
{
    private static void Raw(string path, string sql)
    {
        using var c = new SqliteConnection($"Data Source={path};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void Yeni_dosya_sema_15_bilgisayar_ve_kurulum_bilgisi_okunur_yazilir()
    {
        using var dir = new TempDir();
        using var db = EventDatabase.Create(dir.File("YBT.db"), "S15", DataClass.Real);
        Assert.Equal(EventDatabase.SchemaVersion.ToString(), db.GetSetting("schema_version"));   // Revizyon 74: şema 16 (sporcu iletişim alanları + geri alma geçmişi)
        Assert.True(EventDatabase.SchemaVersion >= 15);
        var c = db.SaveComputer(new ComputerRecord(0, "  ANA-PC ", "SN", "10.0.0.1", 0, 3));
        Assert.True(c.Id > 0);
        Assert.Equal("ANA-PC", c.Name);
        db.SaveComputer(c with { Ip = "10.0.0.2" });
        Assert.Equal("10.0.0.2", Assert.Single(db.GetComputers()).Ip);
        Assert.Throws<ArgumentException>(() => db.SaveComputer(new ComputerRecord(0, " ", "", "", 1, 0)));
        db.DeleteComputer(c.Id);
        Assert.Empty(db.GetComputers());

        var planned = new DateTime(2027, 4, 25, 8, 30, 0);
        db.SaveRaceSetup(new RaceSetupRecord(1, planned, 1));
        var s = Assert.Single(db.GetRaceSetups());
        Assert.Equal(planned, s.PlannedStart);
        Assert.Equal(1, s.AwardBasis);
        db.SaveRaceSetup(s with { PlannedStart = null });
        Assert.Null(Assert.Single(db.GetRaceSetups()).PlannedStart);
        Assert.Throws<ArgumentException>(() => db.SaveRaceSetup(new RaceSetupRecord(1, null, 2)));
    }

    [Fact]
    public void Sema_14_dosyasi_15_e_yukseltilir_mevcut_veri_korunur()
    {
        using var dir = new TempDir();
        string path = dir.File("s14.tcc");
        using (var db = EventDatabase.Create(path, "S14", DataClass.Real))
        {
            db.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0, StartWindowSeconds: 1800));
            db.SetSetting("start_window_seconds", "900");
        }
        Raw(path, "DROP TABLE computers; DROP TABLE race_setup; UPDATE meta SET value='14' WHERE key='schema_version';");
        using var up = EventDatabase.Open(path);
        Assert.Equal(EventDatabase.SchemaVersion.ToString(), up.GetSetting("schema_version"));
        Assert.Empty(up.GetComputers());
        Assert.Empty(up.GetRaceSetups());
        var race = Assert.Single(up.GetRaces());
        Assert.Equal(1800, race.StartWindowSeconds);
        Assert.Null(race.GunTime);
        Assert.Equal("900", up.GetSetting("start_window_seconds"));
        Assert.Null(up.GetSetting("setup_state"));          // eski yarış: kurulum kaydı yok → sihirbaz kendiliğinden açılmaz
    }
}
