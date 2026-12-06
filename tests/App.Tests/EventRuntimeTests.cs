using System.Diagnostics;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Simulator;
using Timing.Storage;

namespace App.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tcc-tests", Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

public class EventRuntimeTests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);

    private static readonly RuntimeOptions Fast = new()
    {
        Backoff = [TimeSpan.FromMilliseconds(50)],
        ConnectTimeout = TimeSpan.FromSeconds(2),
        SimSpeed = 2000,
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

    /// <summary>Koşul sağlanana kadar bekler; süre dolarsa hata vermez (asıl denetim ardından gelen Assert'tedir).</summary>
    private static async Task WaitUntilQuiet(Func<bool> condition, int seconds)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.Elapsed < TimeSpan.FromSeconds(seconds)) await Task.Delay(15);
    }

    private static string Line(string chip, double secondsAfterGun) =>
        IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, Gun.AddSeconds(secondsAfterGun));

    [Fact]
    public async Task Gercek_yarista_TCP_okumalari_diske_yazilir_ve_sonuca_donusur()
    {
        using var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        await using var startServer = new TcpSimulatorServer();
        await using var finishServer = new TcpSimulatorServer();
        string path = dir.File("yaris.tcc");

        await using (var rt = TestEvents.CreateNew(path, "Test", DataClass.Real, log, Fast))
        {
            var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
            TestEvents.AddStartToCourses(rt);
            var points = rt.Engine.Points;
            var a1 = rt.SaveAthlete(new Athlete(0, "101", "058000000101", "Ayşe", "Yılmaz", race.Id, "TUR", "", "K", "30-34", null));
            var a2 = rt.SaveAthlete(new Athlete(0, "102", "058000000102", "Ali", "Kaya", race.Id, "TUR", "", "E", "30-34", null));
            var rStart = rt.SaveReader(new ReaderConfig(0, "Start", "127.0.0.1", startServer.Port, points.Single(p => p.Kind == PointKind.Start).Id, true));
            var rFinish = rt.SaveReader(new ReaderConfig(0, "Finish", "127.0.0.1", finishServer.Port, points.Single(p => p.Kind == PointKind.Finish).Id, true));
            rt.SetGun(race.Id, Gun, "test");

            Assert.IsType<TcpLineTransport>(rt.CreateTransport(rStart.Config));
            rt.ConnectAll();
            await WaitUntil(() => startServer.ClientCount == 1 && finishServer.ClientCount == 1, "reader'lar bağlansın");

            await startServer.SendLineAsync(Line(a1.ChipId, 4.0));
            await startServer.SendLineAsync(Line(a1.ChipId, 4.5));
            await startServer.SendLineAsync(Line(a2.ChipId, 10.0));
            await startServer.SendLineAsync("bozuk satır");
            await startServer.SendLineAsync(Line("058ffffffff9", 20)); // kayıtsız chip
            await finishServer.SendLineAsync(Line(a2.ChipId, 2400.00));
            await finishServer.SendLineAsync(Line(a2.ChipId, 2400.35));
            await finishServer.SendLineAsync(Line(a1.ChipId, 2700.00));
            await WaitUntil(() => rt.Db.RawCount == 8, "8 satır diske yazılsın");
            await rt.FlushAsync(TimeSpan.FromSeconds(5));

            var r1 = rt.Engine.GetResult(a1.Id)!;
            var r2 = rt.Engine.GetResult(a2.Id)!;
            Assert.Equal((AthleteStatus.Finished, 2, TimeSpan.FromSeconds(2700), TimeSpan.FromSeconds(2695.5)), (r1.Status, r1.OverallRank, r1.GunTime, r1.MatTime));
            Assert.Equal((AthleteStatus.Finished, 1, TimeSpan.FromSeconds(2400), TimeSpan.FromSeconds(2390)), (r2.Status, r2.OverallRank, r2.GunTime, r2.MatTime));
            Assert.Equal(1, rt.Engine.UnknownTagCount);
            Assert.Equal(1, rt.InvalidLines);
            Assert.Equal(6, rt.Engine.ProcessedReads);
            Assert.Equal(0, startServer.BytesReceivedFromClients + finishServer.BytesReceivedFromClients);
            Assert.Equal(2, rt.ConnectedCount);
            Assert.True(rt.DatabaseOk);
            Assert.Equal(5, rStart.Lines);
        }

        // Yeniden açınca sonuçlar ham okumalardan aynen kurulur.
        await using var again = EventRuntime.Open(path, log, Fast);
        Assert.Equal(8, again.Db.RawCount);
        Assert.Equal(2, again.Engine.FinishedCount);
        var b2 = again.Engine.FindByBib("102")!;
        Assert.Equal(TimeSpan.FromSeconds(2390), again.Engine.GetResult(b2.Id)!.MatTime);
        Assert.Equal(1, again.Engine.UnknownTagCount);
    }

    [Fact]
    public async Task Yirmi_reader_ayni_anda_baglanir_ve_hicbir_satir_kaybolmaz()
    {
        const int readerCount = 20, linesPerReader = 5000;
        using var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        var servers = Enumerable.Range(0, readerCount).Select(_ => new TcpSimulatorServer()).ToList();
        try
        {
            await using var rt = TestEvents.CreateNew(dir.File("yirmi.tcc"), "20 reader", DataClass.Real, log, Fast);
            var race = rt.SaveRace(new Race(0, "Marathon", 1, 42195, 1, Gun, 0));
            int finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish).Id;
            // 1000 sporcu; içe aktarma yoluyla toplu ekle.
            rt.ImportAthletes([.. Enumerable.Range(1, 1000).Select(i =>
                new ImportedAthlete(i.ToString(), SampleData.ChipFor(i), "Ad", "Soyad", "Marathon", "TUR", "", "E", "30-34"))]);
            for (int i = 0; i < readerCount; i++)
            {
                rt.SaveReader(new ReaderConfig(0, $"R{i + 1}", "127.0.0.1", servers[i].Port, finish, true));
            }

            rt.ConnectAll();
            await WaitUntil(() => servers.All(s => s.ClientCount == 1), "20 reader bağlansın");
            Assert.Equal(readerCount, rt.ConnectedCount);

            var sw = Stopwatch.StartNew();
            await Task.WhenAll(servers.Select((server, index) => Task.Run(async () =>
            {
                var sb = new System.Text.StringBuilder();
                for (int n = 0; n < linesPerReader; n++)
                {
                    sb.Append(Line(SampleData.ChipFor(1 + (n + index * 37) % 1000), 7200 + n * 0.5)).Append("\r\n");
                    if (n % 200 == 199)
                    {
                        await server.SendAsync(sb.ToString());
                        sb.Clear();
                    }
                }
                if (sb.Length > 0) await server.SendAsync(sb.ToString());
            })));
            long expected = (long)readerCount * linesPerReader;
            await WaitUntil(() => rt.Db.RawCount == expected, $"{expected} satır diske yazılsın (şu an {rt.Db.RawCount})", 60);
            await rt.FlushAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(expected, rt.Db.RawCount);
            Assert.Equal(expected, rt.Engine.ProcessedReads);
            Assert.Equal(expected, rt.Readers.Sum(r => r.Lines));
            Assert.All(rt.Readers, r => Assert.Equal(linesPerReader, r.Lines));
            Assert.Equal(0, rt.InvalidLines);
            Assert.Equal(1000, rt.Engine.FinishedCount);
            Assert.Equal(0, servers.Sum(s => s.BytesReceivedFromClients));
            Assert.Equal("ok", rt.Db.QuickCheck());
            log.Info($"20 reader testi: {expected} satır {sw.Elapsed.TotalSeconds:0.0} sn");
        }
        finally
        {
            foreach (var s in servers) await s.DisposeAsync();
        }
    }

    [Fact]
    public async Task Simulasyon_yarisi_yalnizca_sahte_reader_kullanir_ve_sonuc_uretir()
    {
        using var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        await using var rt = TestEvents.CreateNew(dir.File("sim.tcc"), "Sim", DataClass.Sim, log, Fast, SampleData.Generate(300, seed: 3));

        Assert.All(rt.Readers, r => Assert.IsType<ScenarioTransport>(rt.CreateTransport(r.Config)));
        Assert.Equal(DataClass.Sim, rt.Db.DataClass);

        rt.ConnectAll();
        await WaitUntil(() => rt.ConnectedCount == rt.Readers.Count, "simüle reader'lar bağlansın");
        var tenK = rt.Engine.Races.Single(r => r.Name == "10K");
        rt.SetGun(tenK.Id, rt.Now, "test");

        // 2000× hızda 10K yaklaşık birkaç saniyede biter.
        await WaitUntil(() => rt.Engine.GetSummary(tenK.Id).Finished >= 20, "en az 20 sporcu finish yapsın", 40);
        await rt.FlushAsync(TimeSpan.FromSeconds(5));

        var summary = rt.Engine.GetSummary(tenK.Id);
        Assert.True(summary.Started >= summary.Finished);
        Assert.True(rt.Db.RawCount > 0);
        Assert.Equal(0, rt.Engine.UnknownTagCount);
        Assert.Equal(0, rt.InvalidLines);
        var finisher = rt.Engine.Athletes.Select(a => rt.Engine.GetResult(a.Id)!).First(r => r.Status == AthleteStatus.Finished);
        Assert.True(finisher.GunTime > TimeSpan.FromMinutes(25) && finisher.GunTime < TimeSpan.FromHours(2), $"gun time {finisher.GunTime}");
        Assert.True(finisher.MatTime is null || finisher.MatTime <= finisher.GunTime);
        // Start verilmeyen mesafelerde hiçbir okuma üretilmez.
        Assert.Equal(0, rt.Engine.GetSummary(rt.Engine.Races.Single(r => r.Name == "Marathon").Id).Started);
    }

    [Fact]
    public async Task Reader_sayaci_olay_kaydi_ve_canli_gecisler_simulasyonda_tutarli()
    {
        using var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        string path = dir.File("ops.tcc");
        long total;
        await using (var rt = TestEvents.CreateNew(path, "Sim", DataClass.Sim, log, Fast, SampleData.Generate(300, seed: 5)))
        {
            // Sanal reader'ların bilgisayar adı SANALDIR ve IP adresi uydurulmaz.
            Assert.All(rt.Readers, r => Assert.StartsWith("SIM-PC-", r.Config.ComputerName));
            Assert.All(rt.Readers, r => Assert.Equal("", r.Config.ComputerIp));

            var tracker = new LivePassTracker(rt.Engine);
            var passes = new List<LivePass>();
            rt.ResultsChanged += changed =>
            {
                lock (passes)
                {
                    // Canlı Geçişler ekranıyla aynı kural (Revizyon 35): düzeltilmiş finish satırı eskisinin yerine geçer.
                    foreach (var p in tracker.Update(changed.Select(c => c.AthleteId)))
                    {
                        if (p.Supersedes is long old) passes.RemoveAll(x => x.Seq == old);
                        passes.Add(p);
                    }
                }
            };
            tracker.Initialize(1000);
            rt.ConnectAll();
            await WaitUntil(() => rt.ConnectedCount == rt.Readers.Count, "simüle reader'lar bağlansın");
            var tenK = rt.Engine.Races.Single(r => r.Name == "10K");
            rt.SetGun(tenK.Id, rt.Now, "test");
            await WaitUntil(() => rt.Engine.GetSummary(tenK.Id).Finished >= 10, "en az 10 sporcu finish yapsın", 40);
            await rt.DisconnectAllAsync();
            await rt.FlushAsync(TimeSpan.FromSeconds(5));
            rt.RecalculateNow();

            foreach (var r in rt.Readers)
            {
                Assert.Equal(rt.Db.CountTagReadsForReader(r.Config.Id), r.TagReads);
                Assert.Contains(r.Events, e => e.Message.Contains("Bağlandı"));
            }
            total = rt.Readers.Sum(r => r.TagReads);
            Assert.True(total > 0);

            // Revizyon 33 (aralıklı başarısızlığın kök nedeni, 0.7.7'den beri kayıtlı): ResultsChanged arka plandaki hesap döngüsünden çağrılır.
            // Döngü motordan değişiklikleri almış ama dinleyiciye henüz iletmemişken buradaki RecalculateNow boş döner ve anlık görüntü bir finişi
            // kaçırabiliyordu. Sabit bekleme yerine, uçuştaki bildirimin tamamlanması koşulla beklenir (finiş gerçekten kaybolursa test yine başarısız olur).
            await WaitUntilQuiet(() =>
            {
                lock (passes) return passes.Count(p => p.IsValidFinish) >= rt.Engine.FinishedCount;
            }, 5);
            List<LivePass> snapshot;
            lock (passes) snapshot = [.. passes];
            var finishes = snapshot.Where(p => p.IsValidFinish).ToList();
            // Mat başına birden çok ham okuma olsa da her finisher için tek finish satırı vardır.
            Assert.Equal(finishes.Count, finishes.Select(p => p.AthleteId).Distinct().Count());
            Assert.Equal(rt.Engine.FinishedCount, finishes.Count);
            Assert.True(rt.Db.RawCount > snapshot.Count, "ham okuma sayısı geçiş sayısından fazla olmalı (tekrar okumalar)");
            Assert.All(finishes, f =>
            {
                var res = rt.Engine.GetResult(f.AthleteId)!;
                Assert.Equal(res.GunTime, f.GunTime);
                Assert.Equal(res.MatTime, f.MatTime);
                Assert.Equal(res.ChipStartMissing, f.ChipStartMissing);
            });
        }

        // Yeniden açılışta sayaçlar ham kayıtlardan kurulur.
        await using var reopened = EventRuntime.Open(path, log, Fast);
        Assert.Equal(total, reopened.Readers.Sum(r => r.TagReads));
        Assert.All(reopened.Readers.Where(r => r.TagReads > 0), r => Assert.NotNull(r.LastTagId));
    }

    [Fact]
    public void Ornek_sahte_veri_gercek_yarisa_yuklenemez()
    {
        using var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        string path = dir.File("gercek.tcc");
        Assert.Throws<InvalidOperationException>(() =>
            TestEvents.CreateNew(path, "Gerçek", DataClass.Real, log, Fast, SampleData.Generate(10)));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task Bilinmeyen_chip_sporcuya_atandiginda_eski_okumalari_sonuca_yansir()
    {
        using var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        await using var server = new TcpSimulatorServer();
        await using var rt = TestEvents.CreateNew(dir.File("y.tcc"), "T", DataClass.Real, log, Fast);
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, Gun, 0));
        int finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish).Id;
        var athlete = rt.SaveAthlete(new Athlete(0, "55", "", "Chip", "Yok", race.Id, "", "", "E", "", null));
        var reader = rt.SaveReader(new ReaderConfig(0, "F", "127.0.0.1", server.Port, finish, true));
        rt.Connect(reader.Config.Id);
        await WaitUntil(() => server.ClientCount == 1, "bağlantı");

        await server.SendLineAsync(Line("058000000abc", 1800));
        await WaitUntil(() => rt.Engine.UnknownTagCount == 1, "bilinmeyen chip görülsün");

        rt.SaveAthlete(athlete with { ChipId = "058000000ABC" });

        Assert.Equal(0, rt.Engine.UnknownTagCount);
        Assert.Equal(TimeSpan.FromSeconds(1800), rt.Engine.GetResult(athlete.Id)!.GunTime);
        Assert.Throws<ArgumentException>(() => rt.SaveAthlete(new Athlete(0, "56", "058000000abc", "Aynı", "Chip", race.Id, "", "", "", "", null)));
        Assert.Throws<ArgumentException>(() => rt.SaveAthlete(new Athlete(0, "55", "", "Aynı", "Bib", race.Id, "", "", "", "", null)));
    }

    [Fact]
    public async Task Manuel_zaman_ve_start_kaydedilir_yeniden_acinca_korunur_ve_sonuclar_disa_aktarilir()
    {
        using var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        string path = dir.File("m.tcc");
        string csv = dir.File("sonuc.csv");
        await using (var rt = TestEvents.CreateNew(path, "T", DataClass.Real, log, Fast))
        {
            var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
            int finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish).Id;
            rt.SaveAthlete(new Athlete(0, "7", "058000000007", "Zeynep", "Demir", race.Id, "TUR", "Kulüp; A", "K", "18-29", null));
            rt.SetGun(race.Id, Gun, "manuel");
            rt.AddManualTime("7", finish, Gun.AddMinutes(41), "hakem saati");
            Assert.Throws<ArgumentException>(() => rt.AddManualTime("999", finish, Gun, ""));
            Assert.Equal(1, rt.ExportResultsCsv(csv));
        }

        string[] lines = File.ReadAllLines(csv);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("veri_sinifi;mesafe;genel_sira", lines[0]);
        Assert.Equal("GERCEK;10K;1;1;7;058000000007;Zeynep;Demir;TUR;\"Kulüp; A\";K;18-29;FINISHED;0:41:00.00;;06.12.2026 09:41:00.00;06.12.2026 09:41:00.00;0:41:00.00", lines[1]); // Revizyon 09: start matı yok → mat_time boş

        await using var again = EventRuntime.Open(path, log, Fast);
        var a = again.Engine.FindByBib("7")!;
        Assert.Equal(TimeSpan.FromMinutes(41), again.Engine.GetResult(a.Id)!.GunTime);
        Assert.Equal(Gun, again.Engine.Races.Single().GunTime);
        Assert.Contains("START verildi", File.ReadAllText(Directory.GetFiles(log.LogsDir).Single()));
        Assert.Contains("MANUEL ZAMAN", File.ReadAllText(Directory.GetFiles(log.LogsDir).Single()));
    }
}
