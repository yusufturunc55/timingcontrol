using Microsoft.Data.Sqlite;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 49 regresyonu (denetim bulgusu, Yüksek): ReaderData içe aktarmasında satırın anahtarı mükerrer kümesine veritabanına yazılmadan
/// ÖNCE ekleniyordu; yazma hatası olursa dosya sonraki taramada yeniden okunsa da satırlar "mükerrer" sayılıp hiç eklenmiyordu (program yeniden
/// açılana kadar). Hata test kopyasında geçici bir tetikleyiciyle gerçekten oluşturulur.
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon49ReaderDataYazmaTests
{
    private static readonly DateTime G10 = new(2026, 11, 1, 9, 0, 0);
    private const string C1 = "058000000a01", C2 = "058000000a02";

    private static string L(string chip, DateTime t, string point) => IpicoLineBuilder.BuildTagLine(1, chip, 0, 1, t) + ";" + point;

    private static void Sql(string db, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public async Task Yazilamayan_satirlar_mukerrer_sayilmaz_sonraki_taramada_eklenir()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.File("YBT"));
        string db = paths.NewRaceFolderDb("R49 ReaderData", DataClass.Real);
        string folder = Path.GetDirectoryName(db)!;
        await using var rt = EventRuntime.CreateNew(db, "R49 ReaderData", DataClass.Real, new AppLog(db + ".log"), new RuntimeOptions { FolderServices = false });
        var k10 = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        rt.SaveAthlete(new Athlete(0, "1", C1, "Ada", "Koş", k10.Id, "TUR", "", "K", "30-34", null));
        rt.SaveAthlete(new Athlete(0, "2", C2, "Can", "Koş", k10.Id, "TUR", "", "E", "30-34", null));
        rt.SetGun(k10.Id, G10, "test");

        string file = Path.Combine(folder, RaceFolder.ReaderDataDir, "Finish-A.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllLines(file, [L(C1, G10.AddMinutes(50), "Finish"), L(C2, G10.AddMinutes(55), "Finish")]);
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(-10));
        long before = rt.Db.RawCount;

        Sql(db, "CREATE TRIGGER r49_test_fail BEFORE INSERT ON raw_reads BEGIN SELECT RAISE(ABORT, 'R49 test: disk yazma hatası'); END;");
        try
        {
            var failed = rt.ScanReaderData();
            Assert.Equal(0, failed.Added);
        }
        catch (SqliteException)
        {
            // Hata çağırana iletilebilir; asıl denetim aşağıda: hiçbir satır yazılmadı ve satırlar kilitlenmedi.
        }
        Assert.Equal(before, rt.Db.RawCount);

        Sql(db, "DROP TRIGGER r49_test_fail;");
        var r = rt.ScanReaderData();
        Assert.Equal((2, 0), (r.Added, r.Duplicates));
        Assert.Equal(before + 2, rt.Db.RawCount);
        var a1 = rt.Engine.Athletes.Single(a => a.Bib == "1");
        Assert.Equal(TimeSpan.FromMinutes(50), rt.Engine.GetResult(a1.Id)!.GunTime);
    }
}
