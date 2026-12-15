using System.Diagnostics;
using System.Reflection;
using Timing.App;
using Timing.Clock;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;
using Xunit;

namespace App.Tests;

/// <summary>
/// Revizyon 101: "Sorry, perl server down, try again later" — gerçek cihazda (2026-12-15 20:38) reader yeniden başlarken kontrol servisinin
/// geçici yanıtı. Kök neden: bu yanıt help önbelleğine kalıcı yazılıyor, sonraki bütün Zamanı Eşitle'ler help göndermeden "setdate listelenmiyor"
/// diye reddediliyordu; IP-X de 10 dk "desteklenmiyor" sayılıyordu. Sahte sunucu gerçek cihaz DEĞİLDİR.
/// </summary>
[Collection(ReaderClockTimingCollection.Name)]
public class Revizyon101PerlServerDownTests
{
    private static TimeSpan LocalOffset => TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);

    private sealed class FakeTime : IReferenceTimeSource
    {
        public Task<ReferenceSample> QueryAsync(string server, TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult(new ReferenceSample(server, DateTime.UtcNow, TimeSpan.Zero, TimeSpan.FromMilliseconds(20), 1, Stopwatch.GetTimestamp()));
    }

    private static async Task<(EventRuntime Rt, ReaderRuntime Reader)> NewRace(TempDir dir, int controlPort)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R101 Test", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false, AutoReconnect = false });
        rt.SaveRaceInfo("R101 Test", new DateTime(2027, 5, 9), "Test");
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
    public void Gecici_yanit_taninir_firmware_yetenegi_sayilmaz()
    {
        Assert.True(IpicoControlProtocol.IsTransientServiceReply("Sorry, perl server down, try again later\r\n"));
        Assert.True(IpicoControlProtocol.IsTransientServiceReply("> sorry, PERL SERVER DOWN"));
        Assert.False(IpicoControlProtocol.IsTransientServiceReply("unknown command"));
        Assert.False(IpicoControlProtocol.IsTransientServiceReply("Function   Command\r\nSet Date   setdate.yymmddHH:MM:SS\r\nGet Date   getdate"));
        Assert.False(IpicoControlProtocol.HelpListsDateCommands("Sorry, perl server down, try again later"));
        Assert.True(typeof(ReaderBusyException).IsSubclassOf(typeof(IOException)));
        // Üç yeniden deneme, artan kısa beklemeler.
        var d = ReaderClockService.BusyRetryDelays;
        Assert.Equal(3, d.Count);
        Assert.True(d[0] < d[1] && d[1] < d[2] && d[2] <= TimeSpan.FromSeconds(3));
        // Aynı fiziksel reader'a komut sırası süreç genelinde tek (otomatik denetim / Eşitle / uzaktan komut aynı kapıdan geçer).
        Assert.NotNull(typeof(ReaderClockService).GetField("HostGates", BindingFlags.NonPublic | BindingFlags.Static));
        Assert.Null(typeof(ReaderClockService).GetField("_hostGates", BindingFlags.NonPublic | BindingFlags.Instance));
    }

    [Fact]
    public async Task Reader_yeniden_baslarken_gelen_perl_down_kalici_olmaz_sonraki_Esitle_setdate_gonderir()
    {
        // Gerçek akış: reader açılırken ilk ölçümde help + getdate "perl server down" alır; sonra servis hazırdır.
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(1700)) { BusyReplies = 2 };
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            int id = reader.Config.Id;
            var m = await rt.MeasureReaderClockAsync(id);
            Assert.True(m.Ok, m.Message);
            Assert.Equal(2, server.BusyRepliesSent);
            Assert.True(server.Connections >= 2, "geçici hatadan sonra kontrol bağlantısı yeniden kurulmalı");
            Assert.True(m.HelpListsDate);

            var sync = await rt.SyncReaderClockAsync(id, "Test Yetkili");
            Assert.True(sync.Done, sync.Message);
            Assert.True(sync.Changed);
            Assert.DoesNotContain("listelemiyor", sync.Message, StringComparison.Ordinal);
            Assert.Contains(server.Commands, c => c.StartsWith("setdate.", StringComparison.Ordinal));
            Assert.All(server.Commands, c => Assert.True(IpicoControlProtocol.IsAllowed(c), c));
            // Eşitleme sonrası gerçek reader saati yeniden ölçülür ve eşittir.
            var after = await rt.MeasureReaderClockAsync(id);
            Assert.True(after.Ok, after.Message);
            Assert.Equal(ClockVerdict.Equal, rt.ReportFor(after.Measurement!).Verdict);
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public async Task Dogrulanmis_yetenek_onbellekte_her_Esitlede_help_gonderilmez()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(1700));
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            int id = reader.Config.Id;
            Assert.True((await rt.MeasureReaderClockAsync(id)).Ok);
            Assert.Equal(1, server.Commands.Count(c => c == "help"));
            var sync = await rt.SyncReaderClockAsync(id, "Test Yetkili");
            Assert.True(sync.Done, sync.Message);
            await server.ShiftAsync(TimeSpan.FromSeconds(2));
            await rt.CloseControlConnectionsAsync();   // yeni bağlantı: aynı cihaz / yerel arayüz → doğrulanmış yetenek yeniden sorulmaz
            var again = await rt.SyncReaderClockAsync(id, "Test Yetkili");
            Assert.True(again.Done, again.Message);
            Assert.Equal(1, server.Commands.Count(c => c == "help"));
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public async Task Esitleme_sirasinda_gecici_yanit_yeniden_denenir_ve_basarilir()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(1700));
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            int id = reader.Config.Id;
            Assert.True((await rt.MeasureReaderClockAsync(id)).Ok);
            int connections = server.Connections;
            server.BusyReplies = 1;   // eşitlemenin ilk getdate'i "perl server down"
            var sync = await rt.SyncReaderClockAsync(id, "Test Yetkili");
            Assert.True(sync.Done, sync.Message);
            Assert.Equal(1, server.BusyRepliesSent);
            Assert.True(server.Connections > connections, "geçici hatadan sonra yeni kontrol bağlantısı");
            Assert.Contains(server.Commands, c => c.StartsWith("setdate.", StringComparison.Ordinal));
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public async Task Surekli_perl_down_en_cok_uc_tekrar_setdate_gonderilmez_ve_kalici_uyumsuzluk_denmez()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(1700)) { BusyReplies = 1000 };
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            var sync = await rt.SyncReaderClockAsync(reader.Config.Id, "Test Yetkili");
            Assert.False(sync.Done);
            Assert.False(sync.Changed);
            Assert.Contains("firmware uyumsuzluğu DEĞİLDİR", sync.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(server.Commands, c => c.StartsWith("setdate", StringComparison.Ordinal) || c.StartsWith("ab000701", StringComparison.Ordinal));
            Assert.Equal(4, server.Commands.Count(c => c == "help"));   // ilk deneme + 3 tekrar
            Assert.Equal(4, server.Connections);

            // Servis hazır olunca (önbellekte olumsuz sonuç YOK) eşitleme hemen çalışır.
            server.BusyReplies = 0;
            var ok = await rt.SyncReaderClockAsync(reader.Config.Id, "Test Yetkili");
            Assert.True(ok.Done, ok.Message);
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public async Task Perl_down_IpX_yontemini_devre_disi_birakmaz_Dashboard_cercevesiyle_esitlenir()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(1700)) { Ipx = true, BusyReplies = 2 };
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            int id = reader.Config.Id;
            var m = await rt.MeasureReaderClockAsync(id);
            Assert.True(m.Ok, m.Message);
            Assert.True(rt.ClockIpxVerified(reader.Config) == true);
            var sync = await rt.SyncReaderClockAsync(id, "Test Yetkili");
            Assert.True(sync.Done, sync.Message);
            // Dashboard ile aynı tek Set-Date çerçevesi (ayrı ses komutu YOK).
            Assert.Single(server.Commands, c => c.StartsWith("ab000701", StringComparison.Ordinal));
            Assert.DoesNotContain(server.Commands, c => c.StartsWith("setdate.", StringComparison.Ordinal));
            Assert.All(server.Commands, c => Assert.True(IpicoControlProtocol.IsAllowed(c), c));
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public async Task Help_saat_komutlarini_listelemezse_setdate_gonderilmez()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(1700), helpListsDate: false);
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            var sync = await rt.SyncReaderClockAsync(reader.Config.Id, "Test Yetkili");
            Assert.False(sync.Done);
            Assert.Contains("listelemiyor", sync.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(server.Commands, c => c.StartsWith("setdate", StringComparison.Ordinal) || c.StartsWith("ab000701", StringComparison.Ordinal));
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public void Kaynak_ses_komutu_ve_bilgisayar_sesi_yok()
    {
        Assert.False(IpicoControlProtocol.BuzzerCommandDocumented);
        Assert.False(IpicoControlProtocol.VendorBuzzerCommandFound);
        string root = RepoRoot();
        foreach (string f in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            string t = File.ReadAllText(f);
            Assert.DoesNotContain("Console.Beep", t, StringComparison.Ordinal);
            Assert.DoesNotContain("SystemSounds", t, StringComparison.Ordinal);
        }
    }

    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
}
