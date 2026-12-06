using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Simulator;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 49 regresyonu (denetim bulguları, Yüksek): canlı veri hattında veritabanı yazma hatası olursa parti yalnızca hata kaydına yazılıp
/// atılıyordu (okumalar sonuca hiç girmiyordu); geri alınan işlemin oturum Id'si önbellekte kalıyordu. Hata, test kopyasındaki veritabanına
/// geçici bir "yazmayı reddet" tetikleyicisi eklenerek GERÇEKTEN oluşturulur (gerçek yarış dosyasına dokunulmaz).
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon49CanliKayitTests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);

    private static string Line(string chip, double secondsAfterGun) =>
        IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, Gun.AddSeconds(secondsAfterGun));

    private static async Task WaitUntil(Func<bool> condition, string what, int seconds = 30)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.Elapsed > TimeSpan.FromSeconds(seconds)) throw new TimeoutException("Zaman aşımı: " + what);
            await Task.Delay(20);
        }
    }

    private static void Sql(string db, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static long Scalar(string db, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db, Pooling = false, Mode = SqliteOpenMode.ReadOnly }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return (long)cmd.ExecuteScalar()!;
    }

    [Fact]
    public async Task Yazma_hatasinda_okumalar_kaybolmaz_yeniden_denenir_ve_sonuca_girer()
    {
        using var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        var entries = new ConcurrentQueue<LogEntry>();
        log.EntryAdded += entries.Enqueue;
        await using var server = new TcpSimulatorServer();
        string db = dir.File("yaris.tcc");
        var options = new RuntimeOptions { Backoff = [TimeSpan.FromMilliseconds(50)], ConnectTimeout = TimeSpan.FromSeconds(2) };
        await using var rt = TestEvents.CreateNew(db, "R49 Kayıt", DataClass.Real, log, options);
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, Gun, 0));
        var a = rt.SaveAthlete(new Athlete(0, "101", "058000000101", "Ayşe", "Yılmaz", race.Id, "TUR", "", "K", "30-34", null));
        rt.SaveReader(new ReaderConfig(0, "Finish", "127.0.0.1", server.Port, rt.MainFinish!.Id, true));
        rt.ConnectAll();
        await WaitUntil(() => server.ClientCount == 1, "reader bağlansın");
        long before = rt.Db.RawCount;

        // Disk yazma hatası: ham okuma eklemeyi reddeden geçici tetikleyici (yalnızca bu test kopyasında).
        Sql(db, "CREATE TRIGGER r49_test_fail BEFORE INSERT ON raw_reads BEGIN SELECT RAISE(ABORT, 'R49 test: disk yazma hatası'); END;");
        await server.SendLineAsync(Line(a.ChipId, 2400.0));
        await server.SendLineAsync(Line(a.ChipId, 2400.4));
        await WaitUntil(() => entries.Any(e => e.Message.Contains("YEREL KAYIT HATASI", StringComparison.Ordinal)), "yazma hatası kaydedilsin");
        await Task.Delay(600);
        Assert.False(rt.DatabaseOk);
        Assert.Equal(before, rt.Db.RawCount);
        Assert.Null(rt.Engine.GetResult(a.Id)?.GunTime);

        // Disk düzelince aynı parti yazılır ve sonuca girer (atılmaz).
        Sql(db, "DROP TRIGGER r49_test_fail;");
        await WaitUntil(() => rt.Db.RawCount == before + 2, "bekleyen 2 satır yazılsın");
        await rt.FlushAsync(TimeSpan.FromSeconds(5));
        Assert.True(rt.DatabaseOk);
        Assert.Contains(entries, e => e.Message.Contains("yeniden denendi ve yazıldı", StringComparison.Ordinal));
        Assert.DoesNotContain(entries, e => e.Message.Contains("KAYDEDİLEMEYEN HAM SATIR", StringComparison.Ordinal));
        var result = rt.Engine.GetResult(a.Id)!;
        Assert.Equal(AthleteStatus.Finished, result.Status);
        Assert.Equal(TimeSpan.FromSeconds(2400), result.GunTime);

        // Geri alınan ilk denemenin oturum Id'si kullanılmadı: her ham satırın oturum kaydı var.
        Assert.Equal(0, Scalar(db, "SELECT COUNT(*) FROM raw_reads r LEFT JOIN sessions s ON s.id = r.session_id WHERE s.id IS NULL;"));
    }
}
