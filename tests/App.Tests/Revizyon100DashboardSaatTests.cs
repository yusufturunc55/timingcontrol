using System.Diagnostics;
using Timing.App;
using Timing.Clock;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 100: IPICO Dashboard'dan (salt okunur incelendi) alınan IP-X saat çerçeveleri — Get-Date <c>ab00000222</c> (yanıt saniyenin yüzde biri),
/// Set-Date <c>ab000701…</c> (onay <c>ab..0001..</c>) — ortak saat motorunda (YBT.exe ve Agent aynı <see cref="ReaderClockService"/>). IP-X ilk
/// kullanımdan önce metin getdate ile çapraz doğrulanır; desteklenmez / tutarsızsa eski yöntem kullanılır. Ölçüm ile NTP aynı tekdüze zaman
/// çizgisinde karşılaştırılır, NTP yaşı belirsizliğe eklenir. Sahte kontrol sunucusu (127.0.0.1) — gerçek donanım testi DEĞİLDİR.
/// </summary>
[Collection(ReaderClockTimingCollection.Name)]
public class Revizyon100DashboardSaatTests
{
    private static TimeSpan LocalOffset => TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);

    private sealed class FakeTime : IReferenceTimeSource
    {
        public Task<ReferenceSample> QueryAsync(string server, TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult(new ReferenceSample(server, DateTime.UtcNow, TimeSpan.Zero, TimeSpan.FromMilliseconds(20), 1, Stopwatch.GetTimestamp()));
    }

    [Fact]
    public void IpX_cerceveleri_Dashboard_ile_bayt_bayt_ayni_LRC_ve_alanlar_denetlenir()
    {
        // Dashboard'daki metin: "ab00000222" (reader 00, uzunluk 00, komut 02, LRC 22).
        Assert.Equal("ab00000222", IpicoControlProtocol.IpxGetDateFrame);
        Assert.Equal(0x22, Lrc.Compute("000002"));
        // Set-Date: "ab" + "000701" + yyMMdd + gün (Pazar 00 … Cumartesi 06) + HHmmss + LRC (küçük harf).
        var t = new DateTime(2026, 12, 15, 10, 20, 39);   // Salı
        string frame = IpicoControlProtocol.IpxSetDateFrame(t);
        Assert.StartsWith("ab000701261215" + "02" + "102039", frame, StringComparison.Ordinal);
        Assert.Equal(Lrc.Compute("00070126121502102039").ToString("x2", System.Globalization.CultureInfo.InvariantCulture), frame[^2..]);
        Assert.Equal("00", IpicoControlProtocol.IpxSetDateFrame(new DateTime(2026, 12, 13, 0, 0, 0)).Substring(14, 2));   // Pazar
        Assert.Equal("06", IpicoControlProtocol.IpxSetDateFrame(new DateTime(2026, 12, 19, 0, 0, 0)).Substring(14, 2));   // Cumartesi

        // İzin listesi: yalnızca bu iki IP-X çerçevesi (geçerli tarih + doğru LRC); Dashboard'un diğer çerçeveleri GÖNDERİLMEZ.
        Assert.True(IpicoControlProtocol.IsAllowed("ab00000222"));
        Assert.True(IpicoControlProtocol.IsAllowed(frame));
        foreach (string bad in new[] { "ab00ff0995", "ab00ff4bc2", "ab0000372a", "ab0000e055", "ab00000a51", "ab0003090305075b",
                     frame[..^2] + "00", "ab000701261315021020390f", "ab000701261215031020395f", "ab00000222\r\nclear_history", "showversions", "install_vpn" })
            Assert.False(IpicoControlProtocol.IsAllowed(bad), bad);

        // Onay: "ab" + reader + "00" + "01" + LRC.
        Assert.True(IpicoControlProtocol.IsIpxSetDateAck("ab00000121\r"));
        Assert.False(IpicoControlProtocol.IsIpxSetDateAck("ab00000122"));
        Assert.False(IpicoControlProtocol.IsIpxSetDateAck("ab00000222"));

        // Yanıt: yüzde bir onaltılık (0x62 = 98 → 980 ms); LRC, uzunluk, haftanın günü denetlenir.
        string reply = FakeIpicoControlServer.IpxDateReply(new DateTime(2026, 12, 15, 10, 20, 39, 987));
        Assert.True(IpicoControlProtocol.TryParseIpxDate(reply, out var d));
        Assert.Equal(new DateTime(2026, 12, 15, 10, 20, 39, 980), d.Local);
        Assert.False(IpicoControlProtocol.TryParseIpxDate(reply[..^2] + "00", out _));                       // LRC yanlış
        Assert.False(IpicoControlProtocol.TryParseIpxDate(reply.Replace("261215" + "02", "261215" + "03"), out _));   // gün tutmuyor
        Assert.False(IpicoControlProtocol.TryParseIpxDate(reply[..^4] + reply[^2..], out _));               // uzunluk tutmuyor
        Assert.False(IpicoControlProtocol.TryParseIpxDate("date.Tue Dec 15 10:20:39 EET 2026", out _));

        // Akış içinde bulma: satır sonuyla ya da sonsuz, yanında başka metin varken; parçalı çerçeve bulunmaz.
        Assert.True(IpicoControlProtocol.TryFindIpxDate("> " + reply + "\r\n", out var f, out _));
        Assert.Equal(d.Local, f.Local);
        Assert.False(IpicoControlProtocol.TryFindIpxDate(reply[..^3], out _, out _));
        Assert.Equal(2, IpicoControlProtocol.CountIpxDates(reply + "\r\n" + reply + "\r\nab00000121\r\n"));
        Assert.False(IpicoControlProtocol.VendorBuzzerCommandFound);
        Assert.False(IpicoControlProtocol.BuzzerCommandDocumented);
    }

    [Fact]
    public void IpX_yaniti_saniye_gecisi_beklemeden_dar_aralik_verir()
    {
        var t0 = new DateTime(2026, 12, 15, 7, 0, 0, DateTimeKind.Utc);
        IpicoDateSample Ipx(double sentMs, double rttMs, double readerMs) =>
            new(t0.AddMilliseconds(sentMs), t0.AddMilliseconds(sentMs + rttMs), new IpicoDate(new DateTime(2026, 12, 15, 10, 0, 0).AddMilliseconds(readerMs), "", ""), Ipx: true);
        // Reader = UTC + 3 sa + 100 ms; 4 ms gidiş-dönüş: tek yanıt ±12 ms (yüzde birin yuvarlama / kesme belirsizliği dahil).
        var one = ReaderClockInterval.Bounds([Ipx(0, 4, 100)])!.Value;
        Assert.InRange(TimeSpan.FromTicks(one.Hi - one.Lo).TotalMilliseconds, 23.9, 24.1);
        long mid = (one.Lo + one.Hi) / 2;
        Assert.InRange((TimeSpan.FromTicks(mid) - TimeSpan.FromHours(3)).TotalMilliseconds, 90, 110);
        // Aynı aralıkta metin getdate saniye geçişi olmadan ±500 ms belirsizdir.
        var text = ReaderClockInterval.Bounds([new IpicoDateSample(t0, t0.AddMilliseconds(4), new IpicoDate(new DateTime(2026, 12, 15, 10, 0, 0), "", ""))])!.Value;
        Assert.True(text.Hi - text.Lo > TimeSpan.FromMilliseconds(990).Ticks);
        // Tutarsız IP-X yanıtları reddedilir.
        Assert.Null(ReaderClockInterval.Bounds([Ipx(0, 4, 100), Ipx(10, 4, 400)]));
    }

    private static async Task<(EventRuntime Rt, ReaderRuntime Reader)> NewRace(TempDir dir, int controlPort)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R100 Test", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false, AutoReconnect = false });
        rt.SaveRaceInfo("R100 Test", new DateTime(2027, 5, 9), "Test");
        rt.ReferenceZone = TimeZoneInfo.Local;
        rt.IpicoControlPort = controlPort;
        rt.LocalAddresses = () => [];
        var clock = new ReferenceClock(new FakeTime(), ["test.ntp"]);
        Assert.True(await clock.RefreshAsync());
        rt.ReferenceClock = clock;
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 600));
        rt.SetSharedStartFinish(race.Id, true);
        var reader = rt.AddDirectReader("127.0.0.1", 10000, rt.MainFinish!.Id, connect: false).Reader;
        return (rt, reader);
    }

    [Fact]
    public async Task IpX_destekleyen_readerda_once_capraz_dogrulanir_sonra_yalnizca_IpX_ile_olculur_ve_esitlenir()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(1700)) { Ipx = true };
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            int id = reader.Config.Id;
            var first = await rt.MeasureReaderClockAsync(id);
            Assert.True(first.Ok, first.Message);
            Assert.True(rt.ClockIpxVerified(reader.Config));
            Assert.True(first.Measurement!.Ipx);
            Assert.Contains("ab00000222", server.Commands);
            Assert.Contains("getdate", server.Commands);   // çapraz doğrulama (bir kez)
            Assert.True(first.Measurement.HalfWidth < TimeSpan.FromMilliseconds(40), $"IP-X ölçümü ±{first.Measurement.HalfWidth.TotalMilliseconds:0} ms");
            Assert.Equal(ClockVerdict.NotEqual, rt.ReportFor(first.Measurement).Verdict);

            int getdates = server.Commands.Count(c => c == "getdate");
            Assert.True((await rt.MeasureReaderClockAsync(id)).Ok);
            Assert.Equal(getdates, server.Commands.Count(c => c == "getdate"));   // doğrulandıktan sonra yalnızca IP-X

            var sync = await rt.SyncReaderClockAsync(id, "Test Yetkili");
            Assert.True(sync.Done, sync.Message);
            Assert.True(sync.Changed);
            Assert.Contains("Dashboard", sync.Protocol, StringComparison.Ordinal);
            Assert.Contains(server.Commands, c => c.StartsWith("ab000701", StringComparison.Ordinal) && IpicoControlProtocol.IsAllowed(c));
            Assert.DoesNotContain(server.Commands, c => c.StartsWith("setdate.", StringComparison.Ordinal));
            Assert.Contains("ab00000121", sync.Replies);
            Assert.All(server.Commands, c => Assert.True(IpicoControlProtocol.IsAllowed(c), c));
            Assert.True(sync.DriftAfter!.Value.Duration() < TimeSpan.FromMilliseconds(100), $"sonra {sync.DriftAfter.Value.TotalMilliseconds:0} ms");
            var after = await rt.MeasureReaderClockAsync(id);
            Assert.True(after.Ok);
            Assert.Equal(ClockVerdict.Equal, rt.ReportFor(after.Measurement!).Verdict);
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public async Task IpX_desteklemeyen_ya_da_tutarsiz_readerda_eski_yontem_kullanilir_IpX_ayari_gonderilmez()
    {
        foreach (var server in new[]
                 {
                     new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(1700)),                                                   // IP-X yok
                     new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(1700)) { Ipx = true, IpxError = TimeSpan.FromMilliseconds(400) }, // tutarsız
                 })
        {
            await using var _ = server;
            using var dir = new TempDir();
            var (rt, reader) = await NewRace(dir, server.Port);
            try
            {
                int id = reader.Config.Id;
                var m = await rt.MeasureReaderClockAsync(id);
                Assert.True(m.Ok, m.Message);
                Assert.False(rt.ClockIpxVerified(reader.Config));
                Assert.False(m.Measurement!.Ipx);
                int ipxQueries = server.Commands.Count(c => c == "ab00000222");
                var sync = await rt.SyncReaderClockAsync(id, "Test Yetkili");
                Assert.True(sync.Done, sync.Message);
                Assert.Contains(server.Commands, c => c.StartsWith("setdate.", StringComparison.Ordinal));
                Assert.DoesNotContain(server.Commands, c => c.StartsWith("ab000701", StringComparison.Ordinal));
                Assert.Equal(ipxQueries, server.Commands.Count(c => c == "ab00000222"));   // yeniden deneme hemen yapılmaz
            }
            finally
            {
                await rt.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task IpX_ayar_onayi_gelmezse_basari_gosterilmez()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(1700)) { Ipx = true, IpxNoAck = true };
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            var sync = await rt.SyncReaderClockAsync(reader.Config.Id, "Test Yetkili");
            Assert.False(sync.Done);
            Assert.Contains("onayı alınamadı", sync.Message, StringComparison.Ordinal);
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public async Task Olcum_ve_NTP_ayni_tekduze_cizgide_karsilastirilir_NTP_yasi_belirsizlige_eklenir()
    {
        // Bağlantı zaman çizgisi saatler önce açıldı; o zamandan beri Windows saati 150 ms geri çekildi (w32time). NTP ölçümü YENİ.
        long nowTs = Stopwatch.GetTimestamp();
        var nowUtc = DateTime.UtcNow;
        long baseTs = nowTs - Stopwatch.Frequency * 3600;
        var baseUtc = nowUtc - TimeSpan.FromHours(1) + TimeSpan.FromMilliseconds(150);   // bağlantı açılırken Windows saati 150 ms ilerideydi
        // Gerçek: reader = NTP + 20 ms. NTP şimdi: Windows saati − NTP = +800 ms. Zaman çizgisi − NTP = 800 + 150 = 950 ms.
        var ntp = new ReferenceSample("ntp", nowUtc, TimeSpan.FromMilliseconds(800), TimeSpan.FromMilliseconds(20), 1, nowTs);
        var readerMinusTimeline = TimeSpan.FromMilliseconds(20 - 950);   // reader − zaman çizgisi (UTC düzleminde)
        var clock = new ReferenceClock(new Fixed(ntp), ["ntp"]);
        Assert.True(await clock.RefreshAsync());
        var service = new ReaderClockService(_ => { }, _ => { }, CancellationToken.None)
        {
            Reference = () => clock,
            Zone = () => TimeZoneInfo.Utc,
            Tolerance = () => TimeSpan.FromMilliseconds(500),
        };
        var m = new DirectClockMeasurement(1, nowUtc, readerMinusTimeline, TimeSpan.FromMilliseconds(12), TimeSpan.FromMilliseconds(4), 5, "", "", "", "",
            Ipx: true, TimelineBaseUtc: baseUtc, TimelineBaseTimestamp: baseTs);
        var r = service.ReportFor(m);
        Assert.InRange(r.Drift!.Value.TotalMilliseconds, 15, 25);   // eski hesap −130 ms bulurdu (iki farklı zaman tabanı)
        Assert.Equal(ClockVerdict.Equal, r.Verdict);
        var old = m with { TimelineBaseTimestamp = 0 };
        Assert.InRange(service.ReportFor(old).Drift!.Value.TotalMilliseconds, -135, -125);
        Assert.True(r.Uncertainty >= TimeSpan.FromMilliseconds(22));   // NTP ±10 + reader ±12 (+ yaş)
    }

    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private sealed class Fixed(ReferenceSample s) : IReferenceTimeSource
    {
        public Task<ReferenceSample> QueryAsync(string server, TimeSpan timeout, CancellationToken ct) => Task.FromResult(s);
    }

    [Fact]
    public void Izleme_ozeti_dakika_farklarini_kendiliginden_karar_degisimini_ve_basarisiz_sorguyu_yazar()
    {
        Assert.Equal(ClockVerdict.Equal, ReaderClockMonitor.VerdictOf(TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(100), ReaderClockMonitor.Tolerance));
        Assert.Equal(ClockVerdict.Borderline, ReaderClockMonitor.VerdictOf(TimeSpan.FromMilliseconds(450), TimeSpan.FromMilliseconds(100), ReaderClockMonitor.Tolerance));
        Assert.Equal(ClockVerdict.NotEqual, ReaderClockMonitor.VerdictOf(TimeSpan.FromMilliseconds(-700), TimeSpan.FromMilliseconds(100), ReaderClockMonitor.Tolerance));
        var t = new DateTime(2026, 12, 15, 10, 0, 0);
        var rows = new List<ClockMonitorRow>();
        for (int i = 0; i <= 120; i++)
        {
            double min = i / 2.0, drift = 10 + min;   // 60 ms/saat sapma
            var v = i == 50 ? ClockVerdict.Borderline : ClockVerdict.Equal;
            rows.Add(new ClockMonitorRow(t.AddMinutes(min), min, "IP-X (Dashboard)", drift, 30, v, 3, 4, ""));
        }
        rows.Add(new ClockMonitorRow(t, 61, "IP-X (Dashboard)", null, null, null, 0, null, "reader 1 sn içinde yanıt vermedi"));
        string text = ReaderClockMonitor.Summarize(rows, "192.0.2.10", t, 60);
        Assert.Contains("15. dk: fark +25.0 ms", text, StringComparison.Ordinal);
        Assert.Contains("60. dk: fark +70.0 ms", text, StringComparison.Ordinal);
        Assert.Contains("sapma eğimi +60.0 ms/saat", text, StringComparison.Ordinal);
        Assert.Contains("karar değişimi 2, EŞİT'ten kendiliğinden çıkış 1", text, StringComparison.Ordinal);
        Assert.Contains("başarısız 1", text, StringComparison.Ordinal);
        Assert.Contains("bip sesini ölçemez", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Kaynak_kurallari_ses_komutu_SSH_ve_belgesiz_IpX_yok()
    {
        string root = RepoRoot();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("plink", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("pscp", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\"ab00ff", text, StringComparison.Ordinal);
            Assert.DoesNotContain("\"ab0000e0", text, StringComparison.Ordinal);
            Assert.DoesNotContain("install_vpn", text, StringComparison.Ordinal);
        }
    }
}
