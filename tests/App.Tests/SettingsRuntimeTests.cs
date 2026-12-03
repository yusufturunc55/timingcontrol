using System.Diagnostics;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Simulator;
using Timing.Storage;

namespace App.Tests;

public class SettingsRuntimeTests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);

    private static readonly RuntimeOptions Fast = new()
    {
        Backoff = [TimeSpan.FromMilliseconds(50)],
        CrossingGap = TimeSpan.FromSeconds(30),
    };

    private static async Task WaitUntil(Func<bool> condition, string what, int seconds = 20)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.Elapsed > TimeSpan.FromSeconds(seconds)) throw new TimeoutException($"Zaman aşımı: {what}");
            await Task.Delay(15);
        }
    }

    private static string Line(string chip, double secondsAfterGun) =>
        IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, Gun.AddSeconds(secondsAfterGun));

    [Fact]
    public async Task Tag_cooldown_degisince_ham_kayitlar_ayni_kalir_sonuclar_yeniden_hesaplanir_ve_ayar_yaris_dosyasinda_saklanir()
    {
        using var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        await using var server = new TcpSimulatorServer();
        string path = dir.File("cd.tcc");
        int athleteId;
        await using (var rt = EventRuntime.CreateNew(path, "Pist", DataClass.Real, log, Fast))
        {
            var race = rt.SaveRace(new Race(0, "Pist 4 tur", 1, 1600, 4, Gun, 0));
            int finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish).Id;
            athleteId = rt.SaveAthlete(new Athlete(0, "7", "058000000007", "A", "B", race.Id, "", "", "E", "", null)).Id;
            var reader = rt.SaveReader(new ReaderConfig(0, "F", "127.0.0.1", server.Port, finish, true));
            Assert.Equal(30, rt.CooldownSeconds);

            rt.Connect(reader.Config.Id);
            await WaitUntil(() => server.ClientCount == 1, "bağlantı");
            foreach (double s in new[] { 100.0, 140, 180, 260 }) await server.SendLineAsync(Line("058000000007", s));
            await WaitUntil(() => rt.Db.RawCount == 4, "4 satır");
            await rt.FlushAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(AthleteStatus.Finished, rt.Engine.GetResult(athleteId)!.Status); // 30 sn: 4 ayrı tur

            // Reader bağlıyken değişiklik engellenir.
            Assert.Throws<InvalidOperationException>(() => rt.SetCooldown(60));
            Assert.Equal(30, rt.CooldownSeconds);

            await rt.DisconnectAllAsync();
            var rawBefore = rt.Db.ReadsAfter(0, 100);
            rt.SetCooldown(60);

            Assert.Equal(60, rt.CooldownSeconds);
            Assert.Equal(rawBefore, rt.Db.ReadsAfter(0, 100));                          // ham kayıtlar birebir aynı
            Assert.Equal(2, rt.Engine.GetCrossings(athleteId).Count);                    // 60 sn: 2 geçiş
            Assert.Equal(AthleteStatus.Started, rt.Engine.GetResult(athleteId)!.Status); // artık 4 tur tamamlanmış sayılmaz
            Assert.Throws<ArgumentException>(() => rt.SetCooldown(0));
        }

        // Ayar genel varsayılan (30) değil, yarış dosyasındaki değer (60) olarak geri gelir.
        await using var again = EventRuntime.Open(path, log, Fast);
        Assert.Equal(60, again.CooldownSeconds);
        Assert.Equal(2, again.Engine.GetCrossings(athleteId).Count);
        Assert.Contains("AYAR DEĞİŞTİ: tag cooldown 30 sn → 60 sn", File.ReadAllText(Directory.GetFiles(log.LogsDir).Single()));
    }

    [Fact]
    public async Task Salt_okunur_modda_hicbir_degisiklik_yapilamaz_ve_reader_baglanamaz()
    {
        using var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        await using var server = new TcpSimulatorServer();
        await using var rt = EventRuntime.CreateNew(dir.File("ro.tcc"), "RO", DataClass.Real, log, Fast);
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        int finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish).Id;
        var athlete = rt.SaveAthlete(new Athlete(0, "1", "058000000001", "A", "B", race.Id, "", "", "", "", null));
        var reader = rt.SaveReader(new ReaderConfig(0, "F", "127.0.0.1", server.Port, finish, true));

        rt.ReadOnly = true;

        Assert.Throws<InvalidOperationException>(() => rt.SaveRace(race with { Name = "X" }));
        Assert.Throws<InvalidOperationException>(() => rt.DeleteRace(race.Id));
        Assert.Throws<InvalidOperationException>(() => rt.SetGun(race.Id, Gun, "test"));
        Assert.Throws<InvalidOperationException>(() => rt.SaveAthlete(athlete with { FirstName = "X" }));
        Assert.Throws<InvalidOperationException>(() => rt.DeleteAthlete(athlete.Id));
        Assert.Throws<InvalidOperationException>(() => rt.ImportAthletes([new ImportedAthlete("9", "", "", "", "10K", "", "", "", "")]));
        Assert.Throws<InvalidOperationException>(() => rt.AddManualTime("1", finish, Gun, ""));
        Assert.Throws<InvalidOperationException>(() => rt.SaveReader(reader.Config with { Name = "Y" }));
        Assert.Throws<InvalidOperationException>(() => rt.DeleteReader(reader.Config.Id));
        Assert.Throws<InvalidOperationException>(() => rt.SavePoint(new TimingPoint(0, "5K", PointKind.Checkpoint, 5, 5000)));
        Assert.Throws<InvalidOperationException>(() => rt.SetCooldown(90));
        Assert.Throws<InvalidOperationException>(() => rt.Connect(reader.Config.Id));
        await Task.Delay(200);

        Assert.Equal(0, server.TotalAccepted);
        Assert.Equal("10K", rt.Engine.Races.Single().Name);
        Assert.Null(rt.Engine.Races.Single().GunTime);
        Assert.Equal("A", rt.Engine.Athletes.Single().FirstName);
        // Görüntüleme ve dışa aktarma çalışır.
        Assert.Equal(1, rt.ExportResultsCsv(dir.File("sonuc.csv")));

        rt.ReadOnly = false;
        rt.SetGun(race.Id, Gun, "test");
        Assert.Equal(Gun, rt.Engine.Races.Single().GunTime);
    }

    [Fact]
    public async Task Reader_a_ozel_otomatik_yeniden_baglanma_kapaliysa_kopunca_yeniden_denemez()
    {
        using var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        await using var server = new TcpSimulatorServer();
        await using var rt = EventRuntime.CreateNew(dir.File("r.tcc"), "R", DataClass.Real, log, Fast);
        int finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish).Id;
        var once = rt.SaveReader(new ReaderConfig(0, "Tek sefer", "127.0.0.1", server.Port, finish, true, "SN-1", 0, AutoReconnect: false, ConnectTimeoutSeconds: 2));
        Assert.Equal(("SN-1", false, 2), (rt.Db.GetReaders().Single().DeviceId, rt.Db.GetReaders().Single().AutoReconnect, rt.Db.GetReaders().Single().ConnectTimeoutSeconds));

        rt.Connect(once.Config.Id);
        await WaitUntil(() => server.ClientCount == 1, "bağlantı");
        server.DropClients();
        await WaitUntil(() => once.State == ConnectionState.Disconnected && !rt.HasActiveReaders, "kendiliğinden durma");
        await Task.Delay(300);

        Assert.Equal(1, server.TotalAccepted);
    }

    [Fact]
    public async Task Baglanti_testi_acik_portu_ve_kapali_portu_ayirt_eder_ve_cihaza_veri_gondermez()
    {
        int closedPort;
        await using (var probe = new TcpSimulatorServer())
        {
            closedPort = probe.Port;
        }
        await using var server = new TcpSimulatorServer();

        var open = await EventRuntime.TestConnectionAsync("127.0.0.1", server.Port, TimeSpan.FromSeconds(2));
        var closed = await EventRuntime.TestConnectionAsync("127.0.0.1", closedPort, TimeSpan.FromSeconds(2));
        var sw = Stopwatch.StartNew();
        var unreachable = await EventRuntime.TestConnectionAsync("10.255.255.1", 10000, TimeSpan.FromMilliseconds(400));

        Assert.True(open.Ok, open.Message);
        Assert.False(closed.Ok);
        Assert.False(unreachable.Ok);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), "zaman aşımı uygulanmadı");
        await Task.Delay(150);
        Assert.Equal(0, server.BytesReceivedFromClients);
    }

    [Fact]
    public async Task Yedekleme_kayit_surerken_alinir_ve_calisma_katmani_uzerinden_seyreltilir()
    {
        using var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        await using var rt = EventRuntime.CreateNew(dir.File("b.tcc"), "Yedekli", DataClass.Sim, log, new RuntimeOptions { SimSpeed = 2000 }, SampleData.Generate(200));
        rt.ConnectAll();
        await WaitUntil(() => rt.ConnectedCount == rt.Readers.Count, "bağlantı");
        foreach (var race in rt.Engine.Races.Where(r => r.DistanceM > 0)) rt.SetGun(race.Id, rt.Now, "test");
        await WaitUntil(() => rt.Db.RawCount > 200, "veri aksın");

        string backupDir = dir.File("yedek");
        string first = rt.Backup(backupDir, keep: 1);
        long rawAtBackup;
        using (var copy = EventDatabase.Open(first))
        {
            rawAtBackup = copy.RawCount;
            Assert.Equal("ok", copy.QuickCheck());
            Assert.Equal(DataClass.Sim, copy.DataClass);
        }
        await Task.Delay(1100); // dosya adı saniye çözünürlüklü
        string second = rt.Backup(backupDir, keep: 1);

        Assert.True(rawAtBackup > 200);
        Assert.True(rt.Db.RawCount >= rawAtBackup);
        Assert.False(File.Exists(first));   // keep: 1 → eski yedek silindi
        Assert.True(File.Exists(second));
        Assert.True(rt.DatabaseOk);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(8)]
    public async Task Is_parcacigi_sayisi_sonucu_ve_kayit_sirasini_degistirmez(int threads)
    {
        using var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        await using var server = new TcpSimulatorServer();
        await using var rt = EventRuntime.CreateNew(dir.File("t.tcc"), "T", DataClass.Real, log, new RuntimeOptions { TagThreads = threads });
        rt.SaveRace(new Race(0, "10K", 1, 10000, 1, Gun, 0));
        int finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish).Id;
        rt.ImportAthletes([.. Enumerable.Range(1, 500).Select(i => new ImportedAthlete(i.ToString(), SampleData.ChipFor(i), "A", "B", "10K", "", "", "E", ""))]);
        var reader = rt.SaveReader(new ReaderConfig(0, "F", "127.0.0.1", server.Port, finish, true));
        rt.Connect(reader.Config.Id);
        await WaitUntil(() => server.ClientCount == 1, "bağlantı");

        var sent = Enumerable.Range(0, 6000).Select(n => Line(SampleData.ChipFor(1 + n % 500), 1800 + n * 0.25)).ToList();
        await server.SendAsync(string.Join("\r\n", sent) + "\r\n"); // tek seferde: büyük gruplar oluşsun
        await WaitUntil(() => rt.Db.RawCount == sent.Count, "satırlar");
        await rt.FlushAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(sent, rt.Db.ReadsAfter(0, 10000).Select(r => r.RawLine)); // diskteki sıra, geliş sırası
        Assert.Equal(500, rt.Engine.FinishedCount);
        Assert.Equal(sent.Count, rt.Engine.ProcessedReads);
    }
}
