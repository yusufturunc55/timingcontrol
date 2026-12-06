using Microsoft.Data.Sqlite;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Storage.Tests;

/// <summary>Revizyon 21: yarış klasörü yardımcıları, ReaderData dosya / atanamayan okuma kayıtları, yarış grubu startı; şema 10 → 11.</summary>
public class Revizyon21StorageTests
{
    [Fact]
    public void Sema_10_dosyasi_11_e_yukseltilir_kimlik_ve_yeni_tablolar_eklenir_veri_korunur()
    {
        using var dir = new TempDir();
        string path = dir.File("s10.tcc");
        using (var db = EventDatabase.Create(path, "S10", DataClass.Real))
        {
            db.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
            db.SaveGroup(new RaceGroup(0, "Elit", 1));
        }
        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = """
                DROP TABLE reader_files; DROP TABLE unassigned_reads; ALTER TABLE race_groups DROP COLUMN gun_ticks;
                DELETE FROM meta WHERE key='event_id'; UPDATE meta SET value='10' WHERE key='schema_version';
                """;
            cmd.ExecuteNonQuery();
        }
        using var up = EventDatabase.Open(path);
        Assert.Equal(EventDatabase.SchemaVersion.ToString(), up.GetSetting("schema_version"));
        Assert.Equal("10K", Assert.Single(up.GetRaces()).Name);
        var g = Assert.Single(up.GetGroups());
        Assert.Null(g.GunTime);
        string id = up.EventId;
        Assert.True(Guid.TryParse(id, out _));
        Assert.Equal(id, up.EventId);                                        // kalıcı
        Assert.Empty(up.GetReaderFiles());
        Assert.Equal(0, up.CountUnassigned());
    }

    [Fact]
    public void ReaderData_dosya_ve_atanamayan_kayitlari_silinemez_grup_startı_saklanir()
    {
        using var dir = new TempDir();
        string path = dir.File("r21.tcc");
        var gun = new DateTime(2026, 11, 1, 9, 0, 0);
        using (var db = EventDatabase.Create(path, "R21", DataClass.Real))
        {
            var g = db.SaveGroup(new RaceGroup(0, "Elit", 1));
            db.SaveGroup(g with { GunTime = gun });
            db.AddReaderFile(new ReaderFileRecord(0, @"ReaderData\a.txt", "AA", 10, 5, DateTime.UtcNow, 3, 2, 1, 0, 0, "not"));
            var u = new UnassignedRead(0, "aa01;Start", "Start", "", "x", gun, @"ReaderData\a.txt", "belirsiz", DateTime.UtcNow, false);
            Assert.True(db.AddUnassigned(u));
            Assert.False(db.AddUnassigned(u));                               // aynı ham satır + nokta bir kez
            Assert.Equal(1, db.AddUnassignedBatch([u, u with { PointName = "Finish" }]));
            db.ResolveUnassigned(db.GetUnassigned()[0].Id, "çözüldü");
        }
        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            foreach (string table in new[] { "reader_files", "unassigned_reads" })
            {
                using var cmd = raw.CreateCommand();
                cmd.CommandText = $"DELETE FROM {table};";
                Assert.Throws<SqliteException>(() => cmd.ExecuteNonQuery());   // işlem geçmişi silinemez
            }
        }
        using var re = EventDatabase.Open(path);
        Assert.Equal(gun, Assert.Single(re.GetGroups()).GunTime);
        var f = Assert.Single(re.GetReaderFiles());
        Assert.Equal((@"ReaderData\a.txt", "AA", 10L, 5L, 2), (f.RelPath, f.Sha256, f.SizeBytes, f.WriteTicks, f.Added));
        Assert.Equal(2, re.GetUnassigned(includeResolved: true).Count);
        Assert.Equal(1, re.CountUnassigned());
    }

    [Fact]
    public void Yaris_klasoru_benzersiz_ad_alir_bulunur_ve_dosyalar_atomik_yazilir()
    {
        using var dir = new TempDir();
        string a = RaceFolder.NewFolder(dir.Path, "Koşu: 2026/Bahar");
        string b = RaceFolder.NewFolder(dir.Path, "Koşu: 2026/Bahar");
        Assert.NotEqual(a, b);
        Assert.False(RaceFolder.IsRaceFolder(a));
        RaceFolder.EnsureStructure(a);
        File.WriteAllText(Path.Combine(a, RaceFolder.DbFileName), "");
        Assert.True(RaceFolder.IsRaceFolder(a));
        Assert.Equal(a, RaceFolder.FolderOf(Path.Combine(a, "ybt.DB")) ?? RaceFolder.FolderOf(Path.Combine(a, RaceFolder.DbFileName)));
        Assert.Null(RaceFolder.FolderOf(dir.File("x.tcc")));
        // ReaderData / Backup altındaki kopyalar yarış sayılmaz; iç içe arama derinliği sınırlı.
        string nested = Path.Combine(a, RaceFolder.BackupDir, "kopya");
        Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(nested, RaceFolder.DbFileName), "");
        Assert.Equal([a], RaceFolder.FindRaceFolders(dir.Path));
        Assert.Equal(@"ReaderData\x\y.txt", RaceFolder.Relative(a, Path.Combine(a, "ReaderData", "x", "y.txt")));

        string file = Path.Combine(a, RaceFolder.TagMapFile);
        RaceFolder.WriteTextAtomic(file, "Num,Tag\r\n1,abc\r\n");
        RaceFolder.WriteTextAtomic(file, "Num,Tag\r\n2,def\r\n");
        Assert.Equal("Num,Tag\r\n2,def\r\n", File.ReadAllText(file));
        Assert.Empty(Directory.GetFiles(a, "*.yaziliyor"));
    }
}
