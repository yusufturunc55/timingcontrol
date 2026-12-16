using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Net;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 65: hızlı ve yüksek hassasiyetli IPICO zaman eşitleme. Ağ testleri yalnızca 127.0.0.x'teki sahte kontrol sunucusuna yapılır
/// (<see cref="FakeIpicoControlServer"/>; gerçek cihazdaki ~42 ms komut işleme süresi taklit edilir). Gerçek donanım testi DEĞİLDİR.
/// </summary>
[Collection(ReaderClockTimingCollection.Name)]
public class Revizyon65ZamanEsitlemeTests
{
    private static readonly TimeSpan Processing = TimeSpan.FromMilliseconds(40);

    private static TimeSpan LocalOffset => TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);

    private sealed class FakeTime(TimeSpan pcOffset, double rttMs = 20) : IReferenceTimeSource
    {
        public int Calls;

        public Task<ReferenceSample> QueryAsync(string server, TimeSpan timeout, CancellationToken ct)
        {
            int n = Interlocked.Increment(ref Calls);
            // Her sorguda farklı gidiş-dönüş: en kısası seçilmeli.
            double rtt = rttMs + (n % 4) * 15;
            return Task.FromResult(new ReferenceSample(server, DateTime.UtcNow, pcOffset, TimeSpan.FromMilliseconds(rtt), 1, Stopwatch.GetTimestamp()));
        }
    }

    private static async Task<(EventRuntime Rt, ReaderRuntime Reader)> NewRace(TempDir dir, int controlPort, string host = "127.0.0.1")
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R65 Test", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false, AutoReconnect = false });
        rt.SaveRaceInfo("R65 Test", new DateTime(2027, 5, 9), "Test");
        rt.ReferenceZone = TimeZoneInfo.Local;
        rt.IpicoControlPort = controlPort;
        rt.LocalAddresses = () => [];
        var clock = new ReferenceClock(new FakeTime(TimeSpan.Zero), ["test.ntp"]);
        Assert.True(await clock.RefreshAsync());
        rt.ReferenceClock = clock;
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 600));
        rt.SetSharedStartFinish(race.Id, true);
        var reader = rt.AddDirectReader(host, 10000, rt.MainFinish!.Id, connect: false).Reader;
        return (rt, reader);
    }

    // ===================================================================== saf hesaplar

    [Fact]
    public void Referans_bag_zaman_cizgisine_tasinir_windows_saati_degisse_de_fark_kaymaz()
    {
        long ts = Stopwatch.GetTimestamp();
        var wall = new DateTime(2027, 5, 9, 6, 0, 0, DateTimeKind.Utc);
        // NTP: bilgisayar referanstan 900 ms ileride.
        var sample = new ReferenceSample("ntp", wall, TimeSpan.FromMilliseconds(900), TimeSpan.FromMilliseconds(20), 1, ts);
        // 10 sn sonra (Stopwatch) bağlantı açıldı; arada Windows saati 2 sn GERİ alındı → bağlantı dayanağı wall + 10 − 2 sn.
        long baseTs = ts + 10 * Stopwatch.Frequency;
        var baseUtc = wall.AddSeconds(8);
        var tmr = ReferenceTimeline.TimelineMinusReference(sample, baseUtc, baseTs);
        // Zaman çizgisi (Windows saatine göre 2 sn geride kurulmuş) − referans = 900 ms − 2000 ms.
        Assert.Equal(-1100, tmr.TotalMilliseconds, 3);
        // Saat değişmediyse yalnızca NTP farkı.
        Assert.Equal(900, ReferenceTimeline.TimelineMinusReference(sample, wall.AddSeconds(10), baseTs).TotalMilliseconds, 3);
        // Yaş belirsizliği: 100 ppm varsayımı → 60 sn = 6 ms.
        Assert.Equal(6, ReferenceTimeline.AgeUncertainty(sample, ts + 60 * Stopwatch.Frequency, wall).TotalMilliseconds, 1);
    }

    [Fact]
    public async Task Hassas_NTP_yenilemesi_en_kisa_gidis_donuslu_yaniti_secer()
    {
        var source = new FakeTime(TimeSpan.FromMilliseconds(903), rttMs: 18);
        var clock = new ReferenceClock(source, ["a.ntp"]);
        Assert.True(await clock.RefreshPreciseAsync(4));
        Assert.Equal(4, source.Calls);
        Assert.Equal(18, clock.Current!.RoundTrip.TotalMilliseconds, 3);
        Assert.Equal(9, clock.Current.Uncertainty.TotalMilliseconds, 3);
        Assert.NotEqual(0, clock.Current.MonoTimestamp);
    }

    // ===================================================================== ölçüm

    [Fact]
    public async Task Zaman_cizgisi_dayanagi_ayni_anda_alinir_yuk_altinda_kaymaz()
    {
        // Revizyon 70: UTC ve Stopwatch ayrı satırlarda okununca iş parçacığı kesintisi kadar kayma olabilir.
        using var busy = new CancellationTokenSource();
        var load = Enumerable.Range(0, Environment.ProcessorCount).Select(_ => Task.Run(() => { while (!busy.IsCancellationRequested) Thread.SpinWait(1000); })).ToArray();
        try
        {
            for (int i = 0; i < 200; i++)
            {
                var (utc, ts) = Timing.Reader.IpicoControlClient.CaptureAnchor();
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                var now = DateTime.UtcNow;
                long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
                if (t1 - t0 > System.Diagnostics.Stopwatch.Frequency / 2000) continue;   // denetim okuması kesildiyse bu tur sayılmaz
                var timeline = utc + System.Diagnostics.Stopwatch.GetElapsedTime(ts, t0 + (t1 - t0) / 2);
                Assert.InRange((timeline - now).Duration().TotalMilliseconds, 0, 2);
            }
        }
        finally
        {
            await busy.CancelAsync();
            await Task.WhenAll(load);
        }
    }

    [Fact]
    public async Task Beklenen_farka_zamanlanan_olcum_az_sorguyla_kesin_araligi_bulur()
    {
        var offset = LocalOffset + TimeSpan.FromMilliseconds(2345);
        await using var server = new FakeIpicoControlServer(offset) { ProcessingDelay = Processing };
        await using var client = await IpicoControlClient.ConnectAsync("127.0.0.1", server.Port, null, TimeSpan.FromSeconds(2), default);
        var cold = new ReaderClockProbeSession(client);
        await cold.TransitionAsync(null, TimeSpan.FromMilliseconds(45), default);
        Assert.True(cold.HasTransition);
        Assert.InRange((cold.Mid - offset).Duration().TotalMilliseconds, 0, cold.HalfWidth.TotalMilliseconds + 2);
        // Önceki ölçümden beklenti ile: sorgu, beklenen saniye geçişinin hemen önüne zamanlanır → birkaç sorgu.
        var warm = new ReaderClockProbeSession(client);
        long mid = cold.Mid.Ticks, spread = TimeSpan.FromMilliseconds(80).Ticks;
        await warm.TransitionAsync((mid - spread, mid + spread), cold.MinRoundTrip, default);
        Assert.True(warm.Samples.Count is >= 2 and <= 8, $"beklentiyle {warm.Samples.Count} sorgu (beklentisiz {cold.Samples.Count})");
        Assert.InRange((warm.Mid - offset).Duration().TotalMilliseconds, 0, warm.HalfWidth.TotalMilliseconds + 2);
        // İnce ayar: her saniye geçişinde aralık (genişlik + gidiş-dönüş) / 2'ye iner.
        var before = warm.HalfWidth;
        await warm.RefineAsync(default);
        Assert.True(warm.HalfWidth <= before, $"{before.TotalMilliseconds} → {warm.HalfWidth.TotalMilliseconds}");
        Assert.InRange((warm.Mid - offset).Duration().TotalMilliseconds, 0, warm.HalfWidth.TotalMilliseconds + 2);
        Assert.All(server.Commands, c => Assert.Equal("getdate", c));
    }

    [Fact]
    public async Task Baska_baglantinin_bekleyen_yaniti_olcume_karismaz()
    {
        // Gerçek cihazda ölçüldü: reader bir bağlantının getdate yanıtını açık bütün kontrol bağlantılarına yazıyor.
        var offset = LocalOffset - TimeSpan.FromMilliseconds(1234);
        await using var server = new FakeIpicoControlServer(offset) { ProcessingDelay = Processing, EchoStaleReplies = true };
        await using var client = await IpicoControlClient.ConnectAsync("127.0.0.1", server.Port, null, TimeSpan.FromSeconds(2), default);
        var probe = new ReaderClockProbeSession(client);
        // Ya doğru ölçülür ya da açık nedenle reddedilir — yanlış değer SESSİZCE kabul edilmez.
        var ex = await Record.ExceptionAsync(async () =>
        {
            await probe.TransitionAsync(null, TimeSpan.FromMilliseconds(45), default);
            await probe.RefineAsync(default);
        });
        if (ex is null) Assert.InRange((probe.Mid - offset).Duration().TotalMilliseconds, 0, probe.HalfWidth.TotalMilliseconds + 2);
        else Assert.Contains("başka bir program", Assert.IsType<InvalidDataException>(ex).Message);
        Assert.True(client.UnsolicitedReplies > 0);
    }

    // ===================================================================== eşitleme

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Esitleme_islem_gecikmesini_olcer_duzeltir_hizli_biter_ham_veri_degismez()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(-2870))
        {
            ProcessingDelay = Processing,
            ApplyDelay = TimeSpan.FromMilliseconds(35),
        };
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            long raw = rt.Db.RawCount;
            var sw = Stopwatch.StartNew();
            var r = await rt.SyncReaderClockAsync(reader.Config.Id, "test");
            sw.Stop();
            Assert.True(r.Done, r.Message);
            Assert.True(r.Changed);
            Assert.InRange(r.SetDates, 1, 2);
            Assert.InRange(r.DriftBefore!.Value.TotalMilliseconds, -2990, -2750);
            // Gerçek kalan fark (sunucunun bildiği) küçük; algoritmanın bildirdiği belirsizlik onu kapsar.
            var actual = server.Offset - LocalOffset;
            // Dürüstlük: gerçek fark bildirilen fark ± belirsizlik içinde (sahte sunucunun zamanlayıcı payı 20 ms; test yükü altında sapabilir).
            Assert.True((actual - r.DriftAfter!.Value).Duration() <= r.UncertaintyAfter!.Value + TimeSpan.FromMilliseconds(20),
                $"gerçek kalan {actual.TotalMilliseconds:0} ms, bildirilen {r.DriftAfter.Value.TotalMilliseconds:0} ±{r.UncertaintyAfter.Value.TotalMilliseconds:0} ms");
            Assert.True(actual.Duration() < TimeSpan.FromMilliseconds(100), $"kalan fark {actual.TotalMilliseconds:0} ms");
            if (r.TargetMet) Assert.True(actual.Duration() < TimeSpan.FromMilliseconds(80), $"hedefte bildirildi, gerçek {actual.TotalMilliseconds:0} ms");
            Assert.NotNull(r.ApplyDelay);
            Assert.True(r.Duration < TimeSpan.FromSeconds(6), $"süre {r.Duration!.Value.TotalMilliseconds:0} ms ({r.Phases})");
            Assert.Equal(r.Queries, server.Commands.Count(c => c is "getdate" || c.StartsWith("setdate.", StringComparison.Ordinal) || c.StartsWith("ab000701", StringComparison.Ordinal)));   // Revizyon 107: IP-X Set-Date de saat komutudur
            Assert.All(server.Commands, c => Assert.True(IpicoControlProtocol.IsAllowed(c), c));
            Assert.Equal(raw, rt.Db.RawCount);
            Assert.NotNull(rt.LearnedApplyDelay(reader.Config));

            Assert.Equal(1, server.Commands.Count(c => c == "help"));
            Assert.Equal(1, server.Connections);
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public async Task Zaten_hedefteyse_saat_degistirilmez_pencere_olcumu_ve_baglanti_yeniden_kullanilir()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(3));
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            // Pencere açılışındaki ölçüm (Zamanı Eşitle penceresi) → Eşitle aynı bağlantıyı ve help sonucunu kullanır.
            Assert.True((await rt.MeasureReaderClockAsync(reader.Config.Id)).Ok);
            var r = await rt.SyncReaderClockAsync(reader.Config.Id, "test");
            Assert.True(r.Done, r.Message);
            Assert.False(r.Changed);
            Assert.True(r.TargetMet);
            Assert.Contains("DEĞİŞTİRİLMEDİ", r.Message);
            Assert.DoesNotContain(server.Commands, c => c.StartsWith("setdate", StringComparison.Ordinal));
            Assert.Equal(1, server.Commands.Count(c => c == "help"));
            Assert.Equal(1, server.Connections);
            Assert.Equal(1, rt.OpenControlSessionCount);
            Assert.True(r.Duration < TimeSpan.FromSeconds(3), $"süre {r.Duration!.Value.TotalMilliseconds:0} ms ({r.Phases})");
        }
        finally
        {
            await rt.DisposeAsync();
        }
        Assert.Equal(1, server.Connections);   // kapanışta yeni bağlantı açılmadı
    }

    [Fact]
    public async Task Ogrenilmis_islem_gecikmesiyle_tek_setdate_yeter()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromSeconds(4.4))
        {
            ProcessingDelay = Processing,
            ApplyDelay = TimeSpan.FromMilliseconds(35),
        };
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            var first = await rt.SyncReaderClockAsync(reader.Config.Id, "test");
            Assert.True(first.Done, first.Message);
            // Reader saati yeniden kaydırılır (sahte sunucuda doğrudan) → ikinci eşitleme öğrenilmiş gecikmeyle tek setdate.
            await using var server2 = new FakeIpicoControlServer(LocalOffset - TimeSpan.FromSeconds(1.7), address: IPAddress.Parse("127.0.0.2"), port: server.Port)
            {
                ProcessingDelay = Processing,
                ApplyDelay = TimeSpan.FromMilliseconds(35),
            };
            var reader2 = rt.AddDirectReader("127.0.0.2", 10000, rt.MainFinish!.Id, connect: false).Reader;
            Assert.Null(rt.LearnedApplyDelay(reader2.Config));   // öğrenme reader (IP) başına
            var r1 = await rt.SyncReaderClockAsync(reader2.Config.Id, "test");
            Assert.True(r1.Done, r1.Message);
            await server2.ShiftAsync(TimeSpan.FromSeconds(2.3));
            var r2 = await rt.SyncReaderClockAsync(reader2.Config.Id, "test");
            Assert.True(r2.Done, r2.Message);
            Assert.True(r2.Changed);
            Assert.Equal(1, r2.SetDates);
            Assert.True((server2.Offset - LocalOffset).Duration() < TimeSpan.FromMilliseconds(100), $"kalan {(server2.Offset - LocalOffset).TotalMilliseconds:0} ms");
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public async Task Farkli_readerlar_paralel_esitlenir()
    {
        await using var a = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromSeconds(3.1)) { ProcessingDelay = Processing };
        await using var b = new FakeIpicoControlServer(LocalOffset - TimeSpan.FromSeconds(2.6), address: IPAddress.Parse("127.0.0.2"), port: a.Port)
        {
            ProcessingDelay = Processing,
        };
        using var dir = new TempDir();
        var (rt, ra) = await NewRace(dir, a.Port);
        var rb = rt.AddDirectReader("127.0.0.2", 10000, rt.MainFinish!.Id, connect: false).Reader;
        try
        {
            var results = await Task.WhenAll(rt.SyncReaderClockAsync(ra.Config.Id, "test"), rt.SyncReaderClockAsync(rb.Config.Id, "test"));
            Assert.All(results, r => Assert.True(r.Done, r.Message));
            // Komut zaman aralıkları çakışır (sırayla değil, aynı anda çalıştı).
            var (aFirst, aLast) = (a.CommandTimes.Min(), a.CommandTimes.Max());
            var (bFirst, bLast) = (b.CommandTimes.Min(), b.CommandTimes.Max());
            Assert.True(aFirst < bLast && bFirst < aLast, $"A {aFirst:HH:mm:ss.fff}–{aLast:HH:mm:ss.fff}, B {bFirst:HH:mm:ss.fff}–{bLast:HH:mm:ss.fff}");
            // Yük altında (paralel test çalışması) sahte reader'ın zamanlayıcısı sapabilir; doğru özellik: bildirilen sonuç DÜRÜST —
            // gerçek kalan fark, bildirilen fark ± bildirilen belirsizlik içinde (+ sahte sunucunun zamanlayıcı payı) ve tolerans içinde.
            foreach (var (server, r) in new[] { (a, results[0]), (b, results[1]) })
            {
                var actual = server.Offset - LocalOffset;
                Assert.True(actual.Duration() < TimeSpan.FromMilliseconds(500), $"gerçek {actual.TotalMilliseconds:0} ms");
                Assert.True((actual - r.DriftAfter!.Value).Duration() <= r.UncertaintyAfter!.Value + TimeSpan.FromMilliseconds(20),
                    $"gerçek {actual.TotalMilliseconds:0} ms, bildirilen {r.DriftAfter.Value.TotalMilliseconds:0} ± {r.UncertaintyAfter.Value.TotalMilliseconds:0} ms");
                if (r.TargetMet) Assert.True(actual.Duration() < TimeSpan.FromMilliseconds(80), $"hedefte bildirildi, gerçek {actual.TotalMilliseconds:0} ms");
            }
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Aktif_yarista_kontrol_baglantisi_uzerinden_de_saat_degistirilemez()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromSeconds(2)) { ProcessingDelay = Processing };
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            var race = rt.Engine.Races.Single();
            rt.SaveRace(race with { GunTime = DateTime.Now.AddMinutes(-3) });
            await Assert.ThrowsAsync<IOException>(() => rt.RunOnControlConnectionAsync(reader.Config.Id, c => Task.FromResult(0)));
            var r = await rt.SyncReaderClockAsync(reader.Config.Id, "test");
            Assert.False(r.Done);
            Assert.Empty(server.Commands);
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public void Bilgisayardan_ses_cikaran_kod_yok()
    {
        string root = RepoRoot();
        foreach (string f in Directory.GetFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(f);
            Assert.False(text.Contains("Console.Beep", StringComparison.Ordinal), f);
            Assert.False(text.Contains("SystemSounds.", StringComparison.Ordinal), f);
        }
        Assert.False(File.Exists(Path.Combine(root, "src", "Timing.Desktop", "ClockSyncSound.cs")));
    }

    private static string RepoRoot([CallerFilePath] string source = "")
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(source)!); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "TimingControlCenter.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("Depo kökü bulunamadı: " + source);
    }
}
