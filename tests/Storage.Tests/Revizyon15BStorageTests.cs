using Microsoft.Data.Sqlite;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Storage.Tests;

/// <summary>Revizyon 15-B: Start / Finish yerleşimi, geçiş dosyası içe aktarma kayıtları ve saat kontrolleri; şema 9 → 10 yükseltmesi.</summary>
public class Revizyon15BStorageTests
{
    [Fact]
    public void Yerlesim_import_ve_saat_kayitlari_dosyadan_yeniden_okunur()
    {
        using var dir = new TempDir();
        string path = dir.File("r15b.tcc");
        int a, b;
        using (var db = EventDatabase.Create(path, "R15B", DataClass.Real))
        {
            a = db.SaveRace(new Race(0, "5K", 1, 5000, 1, null, 300, Layout: StartFinishLayout.Shared)).Id;
            b = db.SaveRace(new Race(0, "Maraton", 2, 42195, 1, null, 0)).Id;
            db.SavePassImport(new PassImport(0, 3, 1, "start.txt", @"C:\x\start.txt", "AB", new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc), 10, 8, 2, 0, ""));
            db.AddClockCheck(new ClockCheck(0, 3, new DateTime(2026, 12, 6, 7, 0, 0, DateTimeKind.Utc), -40, "Referans saat", "not"));
        }
        using var reopened = EventDatabase.Open(path);
        var races = reopened.GetRaces().ToDictionary(r => r.Id);
        Assert.Equal(StartFinishLayout.Shared, races[a].Layout);
        Assert.Equal(StartFinishLayout.Separate, races[b].Layout);
        var import = Assert.Single(reopened.GetPassImports());
        Assert.Equal((3, 1, "start.txt", 10, 8, 2), (import.ReaderId, import.PointId, import.FileName, import.Lines, import.Added, import.Duplicates));
        var check = Assert.Single(reopened.GetClockChecks());
        Assert.Equal((3, -40L, "Referans saat", "not"), (check.ReaderId, check.OffsetMs, check.Method, check.Note));
    }

    [Fact]
    public void Sema_9_dosyasi_10_a_yukseltilir_varsayilan_farkli_lokasyon()
    {
        using var dir = new TempDir();
        string path = dir.File("s9.tcc");
        using (var db = EventDatabase.Create(path, "S9", DataClass.Real))
        {
            db.SaveRace(new Race(0, "Marathon", 1, 42195, 1, null, 900));
        }
        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = """
                ALTER TABLE races DROP COLUMN start_finish_layout; DROP TABLE pass_imports; DROP TRIGGER reader_clock_checks_no_update;
                DROP TABLE reader_clock_checks; UPDATE meta SET value='9' WHERE key='schema_version';
                """;
            cmd.ExecuteNonQuery();
        }
        using var upgraded = EventDatabase.Open(path);
        Assert.Equal(EventDatabase.SchemaVersion.ToString(), upgraded.GetSetting("schema_version"));
        var race = Assert.Single(upgraded.GetRaces());
        Assert.Equal(("Marathon", 900, StartFinishLayout.Separate), (race.Name, race.MinLapSeconds, race.Layout));
        Assert.Empty(upgraded.GetPassImports());
        Assert.Empty(upgraded.GetClockChecks());
        Assert.Equal("ok", upgraded.QuickCheck());
    }

    [Fact]
    public void Saat_kontrol_kaydi_degistirilemez()
    {
        using var dir = new TempDir();
        string path = dir.File("c.tcc");
        using (var db = EventDatabase.Create(path, "C", DataClass.Real))
        {
            db.AddClockCheck(new ClockCheck(0, 1, DateTime.UtcNow, 0, "Referans saat", ""));
        }
        using var raw = new SqliteConnection($"Data Source={path};Pooling=False");
        raw.Open();
        using var cmd = raw.CreateCommand();
        cmd.CommandText = "UPDATE reader_clock_checks SET offset_ms=999;";
        Assert.Throws<SqliteException>(() => cmd.ExecuteNonQuery());
    }

    [Fact]
    public void Reader_ham_satirlari_mukerrer_denetimi_icin_okunur()
    {
        using var dir = new TempDir();
        using var db = EventDatabase.Create(dir.File("d.tcc"), "D", DataClass.Real);
        string line = IpicoLineBuilder.BuildTagLine(0, "058000000001", 0, 1, new DateTime(2026, 12, 6, 9, 0, 5));
        var p = IpicoLineParser.Parse(line);
        db.AppendReads([new RawRead(5, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, 1)]);
        Assert.Contains(line, db.GetTagLinesForReader(5));
        Assert.Empty(db.GetTagLinesForReader(6));
    }
}
