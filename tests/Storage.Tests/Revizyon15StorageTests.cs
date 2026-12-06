using Microsoft.Data.Sqlite;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Storage.Tests;

/// <summary>Revizyon 15: mesafe başına Lap Type, başlangıç, Min / Max Lap Time ve Lap Distance kaydı; şema 8 → 9 yükseltmesi.</summary>
public class Revizyon15StorageTests
{
    [Fact]
    public void Mesafe_ayarlari_kaydedilir_ve_dosyadan_yeniden_okunur()
    {
        using var dir = new TempDir();
        string path = dir.File("r15.tcc");
        int a, b;
        using (var db = EventDatabase.Create(path, "R15", DataClass.Real))
        {
            a = db.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 600, 0, LapType.LapTime, SplitBase.Mat, 3600, 0)).Id;
            b = db.SaveRace(new Race(0, "Pist", 2, 5000, 12, null, 0, 0, LapType.Cumulative, SplitBase.Gun, 0, 400)).Id;
        }
        using var reopened = EventDatabase.Open(path);
        var races = reopened.GetRaces().ToDictionary(r => r.Id);
        Assert.Equal((LapType.LapTime, SplitBase.Mat, 600, 3600, 0), (races[a].LapType, races[a].SplitBase, races[a].MinLapSeconds, races[a].MaxLapSeconds, races[a].LapDistanceM));
        Assert.Equal((LapType.Cumulative, SplitBase.Gun, 0, 0, 400), (races[b].LapType, races[b].SplitBase, races[b].MinLapSeconds, races[b].MaxLapSeconds, races[b].LapDistanceM));
    }

    [Fact]
    public void Sema_8_dosyasi_9_a_yukseltilir_eski_davranis_varsayilan()
    {
        using var dir = new TempDir();
        string path = dir.File("s8.tcc");
        using (var db = EventDatabase.Create(path, "S8", DataClass.Real))
        {
            db.SaveRace(new Race(0, "Marathon", 1, 42195, 1, new DateTime(2026, 12, 6, 9, 0, 0), 900));
        }
        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = """
                ALTER TABLE races DROP COLUMN lap_type; ALTER TABLE races DROP COLUMN split_base;
                ALTER TABLE races DROP COLUMN max_lap_seconds; ALTER TABLE races DROP COLUMN lap_distance_m;
                UPDATE meta SET value='8' WHERE key='schema_version';
                """;
            cmd.ExecuteNonQuery();
        }
        using var upgraded = EventDatabase.Open(path);
        Assert.Equal(EventDatabase.SchemaVersion.ToString(), upgraded.GetSetting("schema_version"));
        var race = Assert.Single(upgraded.GetRaces());
        Assert.Equal(("Marathon", 42195, 900, new DateTime(2026, 12, 6, 9, 0, 0)), (race.Name, race.DistanceM, race.MinLapSeconds, race.GunTime!.Value));
        Assert.Equal((LapType.Cumulative, SplitBase.Gun, 0, 0), (race.LapType, race.SplitBase, race.MaxLapSeconds, race.LapDistanceM));
        Assert.Equal("ok", upgraded.QuickCheck());
    }
}
