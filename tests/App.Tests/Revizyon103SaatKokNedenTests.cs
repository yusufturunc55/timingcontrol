using Timing.App;
using Timing.Clock;
using Timing.Reader;
using Timing.Storage;
using K = App.Tests.Revizyon81StartHazirlikTests;

namespace App.Tests;

/// <summary>
/// Revizyon 103 — reader saat kök nedenleri (gerçek günlük 15.12.2026): (1) "SAAT FARKI −0,69 sn" uyarısı canlı chip paketinin bilgisayara ulaşma
/// anını Windows saatiyle karşılaştırıyordu; aynı anda doğrudan ölçüm reader'ı NTP'ye EŞİT buluyordu, Windows saati NTP'den ~0,63 sn ileriydi ve
/// kalan ~0,06 sn paket gecikmesiydi. Artık uyarı ortak karardan (NTP, doğrudan ölçüm önce; pasif tahmin tek yönlü sınır). (2) Reader IP-X
/// Get-Date'e hiç yanıt vermiyordu, YBT 10 dk'da bir yeniden gönderiyordu.
/// </summary>
[Collection(ReaderClockTimingCollection.Name)]
public class Revizyon103SaatKokNedenTests
{
    private static ReaderClockReport Passive(double readerVsPcMs, double pcVsNtpMs)
    {
        var utc = new DateTime(2027, 5, 9, 9, 0, 0, DateTimeKind.Utc);
        var sample = new ReferenceSample("ntp", utc, TimeSpan.FromMilliseconds(pcVsNtpMs), TimeSpan.FromMilliseconds(20), 1, 0);
        return ReaderClockMath.Compute(TimeSpan.FromMilliseconds(readerVsPcMs), 10, sample, "ntp", TimeSpan.Zero, TimeSpan.Zero, TimeSpan.FromMilliseconds(500), utc);
    }

    [Fact]
    public void Pasif_tahmin_tek_yonlu_sinirdir_gecikme_saat_farki_sayilmaz_tolerans_degismez()
    {
        // Gerçek olay: reader − Windows −690 ms, Windows − NTP +630 ms → reader − NTP −60 ms → EŞİT.
        var real = Passive(-690, 630);
        Assert.Equal(ClockVerdict.Equal, real.Verdict);
        // Reader NTP'den 900 ms geride GÖRÜNÜYOR: gönderme / ağ gecikmesinden ayrılamaz → "eşit değil" DENMEZ, yeşil de değil.
        var behind = Passive(-900, 0);
        Assert.Equal(ClockVerdict.Borderline, behind.Verdict);
        Assert.False(behind.Verified);
        Assert.Contains("gecikmesini de içerir", behind.Reason, StringComparison.Ordinal);
        // Reader 900 ms İLERİDE: gecikme bunu üretemez → gerçek uyuşmazlık.
        Assert.Equal(ClockVerdict.NotEqual, Passive(900, 0).Verdict);
        Assert.Equal(500, behind.Tolerance.TotalMilliseconds);
        // Doğrudan ölçüm (getdate) iki yönlü kalır: −900 ms gerçek uyuşmazlık.
        var direct = ReaderClockMath.Compute(TimeSpan.FromMilliseconds(-900), 5, new ReferenceSample("ntp", DateTime.UtcNow, TimeSpan.Zero, TimeSpan.FromMilliseconds(20), 1, 0),
            "ntp", TimeSpan.Zero, TimeSpan.Zero, TimeSpan.FromMilliseconds(500), DateTime.UtcNow, TimeSpan.FromMilliseconds(10), direct: true);
        Assert.Equal(ClockVerdict.NotEqual, direct.Verdict);
    }

    [Fact]
    public async Task Windows_saati_NTPden_ileride_iken_canli_chipler_sahte_saat_farki_uyarisi_uretmez_bilesenler_ayri()
    {
        using var dir = new TempDir();
        await using var rt = K.NewRace(dir);
        K.SharedRaces(rt);
        await using var fake = new K.FakeReader();
        var reader = rt.AddDirectReader("127.0.0.1", fake.Port, rt.MainFinish!.Id, connect: false).Reader;
        try
        {
            rt.Connect(reader.Config.Id);
            await fake.AcceptAsync();
            await K.WaitUntil(() => reader.State == ConnectionState.Connected, "bağlandı");
            // Reader NTP'ye eşit; Windows saati NTP'den 630 ms ileride; paket 60 ms sonra ulaşıyor → paket zaman damgası = Windows − 690 ms.
            await fake.SendAsync("058000000101", 10, () => DateTime.Now.AddMilliseconds(-690));
            await K.WaitUntil(() => reader.TagReads >= 10, "okumalar işlendi");

            // NTP referansı yok: eski kural "−0,69 sn SAAT FARKI" derdi; şimdi yalnızca "doğrulanmadı" (Drift DEĞİL).
            var noRef = rt.GetClockStatus(reader.Config.Id);
            Assert.NotEqual(ClockState.Drift, noRef.State);

            rt.ReferenceClock = await K.Reference(TimeSpan.FromMilliseconds(630));
            var status = rt.GetClockStatus(reader.Config.Id);
            Assert.Equal(ClockState.Verified, status.State);
            Assert.DoesNotContain(rt.GetClockStatuses(), s => s.State == ClockState.Drift);
            var b = rt.GetClockBreakdown(reader);
            Assert.InRange(b.WindowsVsReference!.Value.TotalMilliseconds, 600, 660);           // Windows − NTP ayrı
            Assert.InRange(b.ReaderVsReference!.Value.TotalMilliseconds, -150, 50);             // reader − NTP ayrı (≈ −60 ms + gecikme payı)
            Assert.Null(b.TransferLatency);                                                     // doğrudan ölçüm yokken gecikme UYDURULMAZ
            Assert.Contains("Windows saati − NTP", b.Text, StringComparison.Ordinal);
            Assert.Equal(ReaderLightColor.Green, rt.GetReaderLight(reader).Color);
        }
        finally
        {
            await rt.DisconnectAllAsync();
        }
        string logs = string.Concat(Directory.GetFiles(dir.File("log"), "*", SearchOption.AllDirectories).Select(f => File.ReadAllText(f)));
        Assert.DoesNotContain("SAAT FARKI", logs, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IpX_yanitlamayan_readera_IpX_Get_Date_sinirli_sayida_gonderilir()
    {
        await using var server = new FakeIpicoControlServer(TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow));   // IP-X yanıtı yok (metin konsolu)
        using var dir = new TempDir();
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R103 IPX", Timing.Protocol.DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false, AutoReconnect = false });
        try
        {
            rt.ReferenceZone = TimeZoneInfo.Local;
            rt.IpicoControlPort = server.Port;
            rt.LocalAddresses = () => [];
            rt.ClockIpxRetryInterval = TimeSpan.Zero;
            var reader = rt.AddDirectReader("127.0.0.1", 10000, rt.MainFinish!.Id, connect: false).Reader;
            for (int i = 0; i < 4; i++)
            {
                var m = await rt.MeasureReaderClockAsync(reader.Config.Id);
                Assert.True(m.Ok, m.Message);                                   // metin getdate ile ölçüm her seferinde başarılı
            }
            Assert.Equal(ReaderClockService.IpxMaxUnanswered, server.Commands.Count(c => c == "ab00000222"));
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    private sealed class NtpEqualsPc : IReferenceTimeSource
    {
        public Task<ReferenceSample> QueryAsync(string server, TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult(new ReferenceSample(server, DateTime.UtcNow, TimeSpan.Zero, TimeSpan.FromMilliseconds(20), 1, System.Diagnostics.Stopwatch.GetTimestamp()));
    }

    [Fact]
    public async Task Kararlilik_tanilamasi_salt_okunur_kopmayi_turuyle_saati_NTPye_gore_ve_Windows_farkini_ayri_yazar()
    {
        await using var data = new FakeDataReader();
        await using var control = new FakeIpicoControlServer(TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow));
        using var dir = new TempDir();
        var run = ReaderStabilityMonitor.RunAsync("127.0.0.1", dir.File("cikti"), TimeSpan.FromSeconds(9), data.Port, control.Port, new NtpEqualsPc(),
            adapterEvents: (_, _) => ["12:00:00 TestNIC #27: Network link is disconnected."]);
        await Until(() => data.Open == 1);
        await data.SendAsync(Timing.Protocol.IpicoLineBuilder.BuildTagLine(0, "058000000101", 0, 1, DateTime.Now));
        await Task.Delay(1500);
        data.ResetConnections();                                              // reader bağlantıyı sıfırlar → kopma türüyle kaydedilir, yeniden bağlanılır
        string summary = await run;
        Assert.Contains("kopma: 1", summary, StringComparison.Ordinal);
        Assert.True(summary.Contains("reader sıfırladı: 1", StringComparison.Ordinal) || summary.Contains("reader kapattı: 1", StringComparison.Ordinal), summary);
        Assert.Contains("chip okuması: 1", summary, StringComparison.Ordinal);
        Assert.Contains("Windows saati − NTP (ayrı)", summary, StringComparison.Ordinal);
        Assert.Contains("Equal", summary, StringComparison.Ordinal);
        Assert.Contains("Network link is disconnected", summary, StringComparison.Ordinal);
        Assert.True(data.Accepted >= 2);                                       // kendiliğinden yeniden bağlandı
        Assert.DoesNotContain(control.Commands, c => c.StartsWith("setdate", StringComparison.Ordinal) || c.StartsWith("ab", StringComparison.Ordinal));
        Assert.True(File.Exists(Path.Combine(dir.File("cikti"), "kararlilik-ozet.txt")));
    }

    private static async Task Until(Func<bool> condition)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!condition()) { Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), "beklenen durum oluşmadı"); await Task.Delay(50); }
    }

    [Fact]
    public void Kaynak_sistem_uyarisi_ortak_karari_kullanir_Windows_saatiyle_dogrudan_karsilastirma_yok()
    {
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Timing.App", "EventRuntime.Offline.cs"));
        int start = src.IndexOf("private void CheckClockDrift()", StringComparison.Ordinal);
        string body = src[start..src.IndexOf("\n    }", start, StringComparison.Ordinal)];
        Assert.Contains("StatusFor(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("_clock.Estimate", body, StringComparison.Ordinal);
    }

    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
}
