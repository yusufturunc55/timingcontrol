using System.Net;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 63: IPICO Elite "9999" kontrol portu ile reader saatinin DOĞRUDAN okunması (getdate) ve eşitlenmesi (setdate). Ağ testleri yalnızca
/// 127.0.0.1'deki sahte kontrol sunucusuna yapılır (<see cref="FakeIpicoControlServer"/>); gerçek cihaz testi değildir.
/// </summary>
[Collection(ReaderClockTimingCollection.Name)]
public class Revizyon63ReaderSaatTests
{
    private static readonly DateTime Gun = new(2027, 5, 9, 9, 0, 0);

    private static TimeSpan LocalOffset => TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);

    private sealed class FakeTime(TimeSpan pcOffset) : IReferenceTimeSource
    {
        public Task<ReferenceSample> QueryAsync(string server, TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult(new ReferenceSample(server, DateTime.UtcNow, pcOffset, TimeSpan.FromMilliseconds(20), 1));
    }

    private static async Task<(EventRuntime Rt, ReaderRuntime Reader)> NewRace(TempDir dir, int controlPort, bool ntp = true)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R63 Test", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false, AutoReconnect = false });
        rt.SaveRaceInfo("R63 Test", Gun.Date, "Test");
        rt.ReferenceZone = TimeZoneInfo.Local;
        rt.IpicoControlPort = controlPort;
        rt.LocalAddresses = () => [];
        if (ntp)
        {
            var clock = new ReferenceClock(new FakeTime(TimeSpan.Zero), ["test.ntp"]);
            Assert.True(await clock.RefreshAsync());
            rt.ReferenceClock = clock;
        }
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 600));
        rt.SetSharedStartFinish(race.Id, true);
        var reader = rt.AddDirectReader("127.0.0.1", 10000, rt.MainFinish!.Id, connect: false).Reader;
        return (rt, reader);
    }

    private static string Log(TempDir dir) => string.Concat(Directory.GetFiles(dir.File("log")).Select(File.ReadAllText));

    // ===================================================================== protokol (saf)

    [Fact]
    public void Kilavuzdaki_yanitlar_ayristirilir_hafta_gunu_tutmazsa_reddedilir()
    {
        Assert.True(IpicoControlProtocol.TryParseDate("date.Wed Nov 12 16:00:00 EET 2008", out var d));
        Assert.Equal(new DateTime(2008, 11, 12, 16, 0, 0), d.Local);
        Assert.Equal("EET", d.Zone);
        Assert.True(IpicoControlProtocol.TryParseDate("> date.Wed Nov 12 15:30:30 2008\r\n", out var d2));
        Assert.Equal("", d2.Zone);
        Assert.True(IpicoControlProtocol.TryParseDate("date.Sun Mar  1 07:05:09 +03 2026", out var d3));
        Assert.Equal(new DateTime(2026, 3, 1, 7, 5, 9), d3.Local);
        Assert.False(IpicoControlProtocol.TryParseDate("date.Thu Nov 12 16:00:00 EET 2008", out _));   // 12.11.2008 Çarşamba
        Assert.False(IpicoControlProtocol.TryParseDate("date.Wed Nov 12 16:00 2008", out _));
        Assert.False(IpicoControlProtocol.TryParseDate("history_cleared", out _));
    }

    [Fact]
    public void Yalnizca_belgelenmis_saat_komutlari_gonderilebilir()
    {
        Assert.Equal("setdate.08111215:30:30", IpicoControlProtocol.SetDateCommand(new DateTime(2008, 11, 12, 15, 30, 30)));
        Assert.True(IpicoControlProtocol.IsAllowed("getdate"));
        Assert.True(IpicoControlProtocol.IsAllowed("help"));
        Assert.True(IpicoControlProtocol.IsAllowed("setdate.08111215:30:30"));
        foreach (string bad in new[] { "clear_history", "insert_marker.x", "replay_start file.ttys0", "setdate.0811121530", "getdate\r\nclear_history", "" })
            Assert.False(IpicoControlProtocol.IsAllowed(bad));
        Assert.True(IpicoControlProtocol.HelpListsDateCommands("Set Date setdate.yymmdd\nGet Date getdate"));
        Assert.False(IpicoControlProtocol.HelpListsDateCommands("Insert Marker insert_marker."));
    }

    [Fact]
    public void Olcum_araligi_kesisimi_saniye_gecisinde_daralir_tutarsizlik_reddedilir()
    {
        var t0 = new DateTime(2026, 12, 9, 9, 0, 0, DateTimeKind.Utc);
        IpicoDateSample S(double sentMs, double rttMs, int readerSecond) => new(t0.AddMilliseconds(sentMs), t0.AddMilliseconds(sentMs + rttMs),
            new IpicoDate(new DateTime(2026, 12, 9, 12, 0, readerSecond), "", ""));
        // Gerçek fark: reader = UTC + 3 sa + 400 ms → reader saniyesi UTC'nin 600. ms'sinde değişir.
        var b = ReaderClockInterval.Bounds([S(590, 4, 0), S(604, 4, 1)])!.Value;
        var lo = TimeSpan.FromTicks(b.Lo) - TimeSpan.FromHours(3);
        var hi = TimeSpan.FromTicks(b.Hi) - TimeSpan.FromHours(3);
        Assert.InRange(TimeSpan.FromMilliseconds(400), lo, hi);
        Assert.True(hi - lo <= TimeSpan.FromMilliseconds(20));
        Assert.Null(ReaderClockInterval.Bounds([S(0, 4, 5), S(100, 4, 2)]));   // zaman geri gitti
        Assert.Null(ReaderClockInterval.Bounds([]));
    }

    [Fact]
    public void Yerel_arayuz_reader_alt_agindaki_kablolu_adrestir()
    {
        var eth = new LocalAddress("Ethernet", "Intel", IPAddress.Parse("172.29.7.20"), IPAddress.Parse("255.255.255.0"), false);
        var wifi = new LocalAddress("Wi-Fi", "Intel AX", IPAddress.Parse("10.40.13.85"), IPAddress.Parse("255.255.254.0"), true);
        var same = LocalRoute.SameSubnet([wifi, eth], IPAddress.Parse("172.29.7.7"));
        Assert.Equal("Ethernet", Assert.Single(same).InterfaceName);
        Assert.Empty(LocalRoute.SameSubnet([wifi, eth], IPAddress.Parse("192.168.1.5")));
        Assert.Empty(LocalRoute.SameSubnet([wifi, eth], IPAddress.Loopback));
    }

    // ===================================================================== ölçüm

    [Fact]
    public async Task Reader_saati_dogrudan_olculur_chip_beklenmez_tahmin_yerine_esas_alinir()
    {
        var drift = TimeSpan.FromMilliseconds(2345);
        await using var server = new FakeIpicoControlServer(LocalOffset + drift);
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            var report = await rt.MeasureReaderClockAsync(reader.Config.Id);
            Assert.True(report.Ok, report.Message);
            Assert.True(report.HelpListsDate);
            var m = report.Measurement!;
            Assert.InRange((m.ReaderMinusPcUtc - LocalOffset - drift).Duration().TotalMilliseconds, 0, m.HalfWidth.TotalMilliseconds + 15);
            Assert.True(m.HalfWidth < TimeSpan.FromMilliseconds(60), $"belirsizlik {m.HalfWidth.TotalMilliseconds} ms");
            Assert.Equal("EET", m.ZoneText);
            Assert.All(server.Commands, c => Assert.True(c is "help" or "getdate" or IpicoControlProtocol.IpxGetDateFrame, c));   // Revizyon 100: IP-X Get-Date de salt okunur; saat AYARLANMADI
            var clock = rt.GetReaderClock(reader);
            Assert.NotNull(clock.Drift);
            Assert.InRange((clock.Drift!.Value - drift).Duration().TotalMilliseconds, 0, clock.Uncertainty.TotalMilliseconds + 15);
            Assert.False(clock.Verified);   // 2,3 sn fark: tolerans dışı
            Assert.Contains("getdate", clock.Reason);
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public async Task Kontrol_portuna_ulasilamazsa_acik_hata_verilir()
    {
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, 1);   // 127.0.0.1:1 — dinleyen yok
        try
        {
            var report = await rt.MeasureReaderClockAsync(reader.Config.Id);
            Assert.False(report.Ok);
            Assert.Contains("127.0.0.1:1", report.Message);
            Assert.Contains("ulaşılamadı", report.Message);
            Assert.Null(rt.DirectClockOf(reader.Config.Id));
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    // ===================================================================== eşitleme

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Zamani_esitle_setdate_gonderir_yeniden_olcer_ham_veri_degismez()
    {
        var drift = TimeSpan.FromSeconds(-7.3);
        await using var server = new FakeIpicoControlServer(LocalOffset + drift) { ApplyDelay = TimeSpan.FromMilliseconds(30) };
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            long raw = rt.Db.RawCount;
            var result = await rt.SyncReaderClockAsync(reader.Config.Id, "test");
            Assert.True(result.Done, result.Message);
            Assert.True(result.ReferenceVerified);
            Assert.InRange(result.DriftBefore!.Value.TotalMilliseconds, -7400, -7200);
            Assert.True(result.DriftAfter!.Value.Duration() + result.UncertaintyAfter!.Value <= rt.ClockTolerance);
            Assert.InRange((server.Offset - LocalOffset).TotalMilliseconds, -rt.ClockTolerance.TotalMilliseconds, rt.ClockTolerance.TotalMilliseconds);
            Assert.Contains(server.Commands, c => c.StartsWith("setdate.", StringComparison.Ordinal));
            Assert.All(server.Commands, c => Assert.True(IpicoControlProtocol.IsAllowed(c), c));
            Assert.Equal(raw, rt.Db.RawCount);
            Assert.Equal(1, rt.ClockOperationCount());
            Assert.True(rt.GetReaderClock(reader).Verified);
        }
        finally
        {
            await rt.DisposeAsync();
        }
        string log = Log(dir);
        Assert.Contains("reader saati değişti ve doğrulandı", log);
        Assert.Contains("önce", log);
        Assert.Contains("sonra", log);
    }

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Aktif_yarista_saat_degistirilmez_komut_gonderilmez()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromSeconds(4));
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            var race = rt.Engine.Races.Single();
            rt.SaveRace(race with { GunTime = DateTime.Now.AddMinutes(-5) });
            Assert.NotNull(rt.ClockChangeBlocker());
            var result = await rt.SyncReaderClockAsync(reader.Config.Id, "test");
            Assert.False(result.Done);
            Assert.Contains("Aktif yarış", result.Message);
            Assert.Empty(server.Commands);
            // Ölçüm (salt okunur) yine yapılabilir.
            Assert.True((await rt.MeasureReaderClockAsync(reader.Config.Id)).Ok);
            Assert.DoesNotContain(server.Commands, c => c.StartsWith("setdate", StringComparison.Ordinal));
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public async Task Help_saat_komutlarini_listelemiyorsa_setdate_gonderilmez()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromSeconds(4), helpListsDate: false);
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            var result = await rt.SyncReaderClockAsync(reader.Config.Id, "test");
            Assert.False(result.Done);
            Assert.Contains("help", result.Message);
            Assert.DoesNotContain(server.Commands, c => c.StartsWith("setdate", StringComparison.Ordinal));
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public async Task NTP_yoksa_yalnizca_bilgisayar_saati_onayiyla_esitlenir_ve_dogrulanmamis_yazilir()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromSeconds(3));
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port, ntp: false);
        try
        {
            var refused = await rt.SyncReaderClockAsync(reader.Config.Id, "test");
            Assert.False(refused.Done);
            Assert.Contains("NTP", refused.Message);
            Assert.Empty(server.Commands);
            var result = await rt.SyncReaderClockAsync(reader.Config.Id, "test", usePcReference: true);
            Assert.True(result.Done, result.Message);
            Assert.False(result.ReferenceVerified);
            Assert.Contains("NTP ile doğrulanmadı", result.Message);
            Assert.False(rt.GetReaderClock(reader).Verified);   // NTP yok → yeşil değil
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public async Task Reader_saat_dilimi_varsayilmaz_korunur_yalnizca_sapma_duzeltilir()
    {
        // Reader UTC'de çalışıyor (Türkiye / yerel saatten farklı dilim) ve 5 sn ileride.
        var zone = -LocalOffset;
        if (zone == TimeSpan.Zero) zone = TimeSpan.FromHours(-3);
        await using var server = new FakeIpicoControlServer(LocalOffset + zone + TimeSpan.FromSeconds(5), zone: "UTC");
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            var result = await rt.SyncReaderClockAsync(reader.Config.Id, "test");
            Assert.True(result.Done, result.Message);
            Assert.Contains("saat dilimi DEĞİŞTİRİLMEDİ", result.Message);
            Assert.InRange((server.Offset - LocalOffset - zone).TotalMilliseconds, -500, 500);
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public async Task Reader_saati_degismezse_basarili_gosterilmez()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromSeconds(6)) { IgnoreSetDate = true };
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            var result = await rt.SyncReaderClockAsync(reader.Config.Id, "test");
            Assert.False(result.Done);
            Assert.False(rt.GetReaderClock(reader).Verified);
        }
        finally
        {
            await rt.DisposeAsync();
        }
        Assert.Contains("UYGULANMADI / DOĞRULANMADI", Log(dir));
    }

    [Fact]
    public void Bilgisayardan_sesli_bildirim_yok_eski_ayar_dosyasi_sorunsuz_okunur()
    {
        // Revizyon 65 (kullanıcı kararı): bilgisayardan hiçbir ses verilmez; reader buzzer komutu belgelenmediği için ses yok.
        Assert.Null(typeof(Timing.Storage.AppSettings).GetProperty("ClockSyncSound"));
        Assert.False(IpicoControlProtocol.BuzzerCommandDocumented);
        string dir = Path.Combine(Path.GetTempPath(), "r65-ses-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "ayarlar.json");
        File.WriteAllText(file, "{\"ClockSyncSound\": true, \"ClockToleranceMs\": 400}");   // Revizyon 63 – 64 ayar dosyası
        var loaded = Timing.Storage.AppSettings.Load(file);
        Assert.Equal(400, loaded.ClockToleranceMs);
        Assert.Null(loaded.LoadProblem);
        Directory.Delete(dir, true);
    }

    [Fact]
    public void Buzzer_komutu_belgelenmedigi_icin_izin_listesinde_yok()
    {
        // IPICO Elite kılavuzu 2.4 / Developers Guide 2.3.2: dahili buzzer için uzaktan komut belgelenmemiş → gönderilmez.
        foreach (string c in new[] { "beep", "buzzer", "buzz", "sound", "alarm", "beep.2" })
            Assert.False(IpicoControlProtocol.IsAllowed(c));
    }
}
