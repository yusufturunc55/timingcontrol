using System.Diagnostics;
using Timing.App;
using Timing.Clock;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 107 — saat eşitleme bip sesi ve tekrarlayan "Reader saati okunamadı" uyarısının kök nedenleri:
/// <list type="bullet">
/// <item>IPICO Dashboard (salt okunur IL incelemesi) Elite reader'da Set Time düğmesiyle 9999'a YALNIZCA tek IP-X Set-Date (<c>ab000701…</c>) gönderir,
/// ayrı ses komutu YOKTUR. YBT bu reader'da IP-X Get-Date yanıtsız kaldığı için metin <c>setdate.</c> gönderiyordu. Artık Get-Date'e SESSİZ kalan
/// reader'da saat Dashboard yöntemiyle ayarlanır, başarı bağımsız getdate yeniden ölçümüyle doğrulanır; çerçeve reddedilir / etkisiz kalırsa aynı
/// eşitlemede metin setdate kullanılır.</item>
/// <item>10 dakikalık uyarı = desteklenmeyen IP-X Get-Date'in yeniden denenmesi; artık bir kez denenir ve uyarı değil bilgi olarak yazılır.</item>
/// <item>Gerçek sorgu hatası (zaman aşımı) kontrollü yeniden denemeyle; ikinci de başarısızsa türüyle "saat farkı DEĞİL" uyarısı.</item>
/// </list>
/// Sahte kontrol sunucusu (127.0.0.1) — gerçek donanım testi DEĞİLDİR; fiziksel reader'daki iki kısa bip DOĞRULANMADI.
/// </summary>
[Collection(ReaderClockTimingCollection.Name)]
public class Revizyon107SaatEsitlemeBipTests
{
    private static TimeSpan LocalOffset => TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);

    private sealed class FakeTime : IReferenceTimeSource
    {
        public Task<ReferenceSample> QueryAsync(string server, TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult(new ReferenceSample(server, DateTime.UtcNow, TimeSpan.Zero, TimeSpan.FromMilliseconds(20), 1, Stopwatch.GetTimestamp()));
    }

    private static async Task<(EventRuntime Rt, ReaderRuntime Reader)> NewRace(TempDir dir, int controlPort)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R107 Test", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false, AutoReconnect = false });
        rt.SaveRaceInfo("R107 Test", new DateTime(2027, 5, 9), "Test");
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

    private static string Logs(TempDir dir) =>
        string.Concat(Directory.GetFiles(dir.File("log"), "*", SearchOption.AllDirectories).Select(File.ReadAllText));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Get_Date_sessiz_readerda_saat_Dashboard_yontemiyle_tek_IpX_Set_Date_ile_ayarlanir_getdate_ile_dogrulanir(bool noAck)
    {
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(1700)) { IpxSilentGet = true, IpxNoAck = noAck };
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            var m = await rt.MeasureReaderClockAsync(reader.Config.Id);
            Assert.True(m.Ok, m.Message);
            Assert.False(m.Measurement!.Ipx);                                   // ölçüm metin getdate ile
            var sync = await rt.SyncReaderClockAsync(reader.Config.Id, "Test Yetkili");
            Assert.True(sync.Done, sync.Message);
            Assert.True(sync.Changed);
            Assert.True(server.IpxSetsApplied >= 1);                            // saat Set-Date ile ayarlandı ("bip" taklidi)
            Assert.DoesNotContain(server.Commands, c => c.StartsWith("setdate.", StringComparison.Ordinal));
            Assert.Contains("Dashboard Elite", sync.Protocol, StringComparison.Ordinal);
            Assert.True((server.Offset - LocalOffset).Duration() < TimeSpan.FromMilliseconds(100), $"kalan {(server.Offset - LocalOffset).TotalMilliseconds:0} ms");
            Assert.All(server.Commands, c => Assert.True(IpicoControlProtocol.IsAllowed(c), c));   // ses / IO / kalıcı ayar komutu YOK
            string logs = Logs(dir);
            Assert.Contains("bip gerçek cihazda DOĞRULANMADI", logs, StringComparison.Ordinal);
            Assert.Contains(noAck ? "reader onayı GELMEDİ" : "reader onayı alındı", logs, StringComparison.Ordinal);
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public async Task Set_Date_etkisizse_ayni_esitlemede_metin_setdate_kullanilir_ve_bir_daha_IpX_ayari_denenmez()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(1700))
        {
            IpxSilentGet = true,
            IpxSilentSet = IpxSetBehaviour.Ignore,
        };
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            var sync = await rt.SyncReaderClockAsync(reader.Config.Id, "Test Yetkili");
            Assert.True(sync.Done, sync.Message);
            Assert.Equal(1, server.Commands.Count(c => c.StartsWith("ab000701", StringComparison.Ordinal)));
            Assert.Contains(server.Commands, c => c.StartsWith("setdate.", StringComparison.Ordinal));
            Assert.True((server.Offset - LocalOffset).Duration() < TimeSpan.FromMilliseconds(100));
            Assert.Contains("çerçeve etkisiz", Logs(dir), StringComparison.Ordinal);

            await server.ShiftAsync(TimeSpan.FromMilliseconds(1500));
            var again = await rt.SyncReaderClockAsync(reader.Config.Id, "Test Yetkili");
            Assert.True(again.Done, again.Message);
            Assert.Equal(1, server.Commands.Count(c => c.StartsWith("ab000701", StringComparison.Ordinal)));   // bu program boyunca yeniden denenmez
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public async Task IpX_reddeden_ya_da_tutarsiz_readerda_IpX_Set_Date_gonderilmez()
    {
        foreach (var server in new[]
                 {
                     new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(1700)),                                                    // "unknown command"
                     new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(1700)) { Ipx = true, IpxError = TimeSpan.FromMilliseconds(400) }, // tutarsız
                 })
        {
            await using var _ = server;
            using var dir = new TempDir();
            var (rt, reader) = await NewRace(dir, server.Port);
            try
            {
                var sync = await rt.SyncReaderClockAsync(reader.Config.Id, "Test Yetkili");
                Assert.True(sync.Done, sync.Message);
                Assert.DoesNotContain(server.Commands, c => c.StartsWith("ab000701", StringComparison.Ordinal));
                Assert.Contains(server.Commands, c => c.StartsWith("setdate.", StringComparison.Ordinal));
            }
            finally
            {
                await rt.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task Desteklenmeyen_IpX_Get_Date_tekrar_edilmez_ve_saat_okunamadi_uyarisi_uretmez()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset) { IpxSilentGet = true };
        var warnings = new List<string>();
        var infos = new List<string>();
        using var cts = new CancellationTokenSource();
        var svc = new ReaderClockService(i => { lock (infos) infos.Add(i); }, w => { lock (warnings) warnings.Add(w); }, cts.Token)
        {
            ControlPort = server.Port,
            LocalAddresses = () => [],
            IpxRetryInterval = TimeSpan.Zero,   // 10 dk beklemeden: kök neden yeniden deneme SAYISIYDI
        };
        var target = new ClockTarget(1, "Reader 01", "127.0.0.1", null);
        for (int i = 0; i < 4; i++)
        {
            var r = await svc.MeasureAsync(target, CancellationToken.None);
            Assert.True(r.Ok, r.Message);
        }
        Assert.Equal(1, server.Commands.Count(c => c == "ab00000222"));
        Assert.DoesNotContain(warnings, w => w.Contains("okunamadı", StringComparison.Ordinal) || w.Contains("ab00000222", StringComparison.Ordinal));
        Assert.Contains(infos, i => i.Contains("Revizyon 107", StringComparison.Ordinal) && i.Contains("desteklenmiyor", StringComparison.Ordinal));
        await svc.CloseControlSessionsAsync();
    }

    [Fact]
    public async Task Yanitsiz_sorgu_kontrollu_yeniden_denenir_gec_yanit_olculur_saat_farki_sayilmaz()
    {
        // İlk getdate'ler 1,4 sn gecikir (zaman aşımı 1 sn): yanıt GEÇ gelir. Yeniden denemede gecikme kalkar → ölçüm başarılı, uyarı YOK.
        await using var server = new FakeIpicoControlServer(LocalOffset) { ProcessingDelay = TimeSpan.FromMilliseconds(1400) };
        var warnings = new List<string>();
        var infos = new List<string>();
        using var cts = new CancellationTokenSource();
        var svc = new ReaderClockService(i => { lock (infos) infos.Add(i); }, w => { lock (warnings) warnings.Add(w); }, cts.Token)
        {
            ControlPort = server.Port,
            LocalAddresses = () => [],
            PreferIpx = false,
        };
        var target = new ClockTarget(1, "Reader 01", "127.0.0.1", null);
        var measure = svc.MeasureAsync(target, CancellationToken.None);
        await Until(() => infos.Any(i => i.Contains("kontrollü yeniden deneme", StringComparison.Ordinal)), "ilk deneme başarısız");
        server.ProcessingDelay = TimeSpan.Zero;
        var r = await measure;
        Assert.True(r.Ok, r.Message);
        Assert.DoesNotContain(warnings, w => w.Contains("okunamadı", StringComparison.Ordinal));
        string first = infos.First(i => i.Contains("kontrollü yeniden deneme", StringComparison.Ordinal));
        Assert.Contains("SORGU YANITSIZ", first, StringComparison.Ordinal);
        Assert.Contains("Yanıt GEÇ geldi", first, StringComparison.Ordinal);       // neden 1 sn'de gelmedi: reader geç yanıtladı (kanıt)
        Assert.Contains("saat farkı değil", first, StringComparison.Ordinal);
        await svc.CloseControlSessionsAsync();
    }

    [Fact]
    public async Task Iki_deneme_de_yanitsizsa_tek_uyari_turuyle_ve_saat_farki_degil_diye_yazilir()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset) { ProcessingDelay = TimeSpan.FromMilliseconds(4500) };
        var warnings = new List<string>();
        using var cts = new CancellationTokenSource();
        var svc = new ReaderClockService(_ => { }, w => { lock (warnings) warnings.Add(w); }, cts.Token)
        {
            ControlPort = server.Port,
            LocalAddresses = () => [],
            PreferIpx = false,
        };
        var target = new ClockTarget(1, "Reader 01", "127.0.0.1", null);
        var r = await svc.MeasureAsync(target, CancellationToken.None);
        Assert.False(r.Ok);
        var w = Assert.Single(warnings, x => x.Contains("okunamadı", StringComparison.Ordinal));
        Assert.Contains("SORGU YANITSIZ", w, StringComparison.Ordinal);
        Assert.Contains("saat farkı DEĞİL", w, StringComparison.Ordinal);
        Assert.Null(svc.DecidedVerdictOf(1));                                     // eski kararla yeşil / kırmızı gösterilmez: doğrulanamadı
        await svc.CloseControlSessionsAsync();
    }

    [Fact]
    public void Kalici_IO_ses_ve_Aux_komutlari_izin_listesinde_yok_bilgisayar_sesi_yok()
    {
        // Seri protokol 7.7 (0x07 Aux çıkışı, NV'ye yazar), 7.13 (0x0e darbe / bip seçenekleri, NV), 7.23 (IO yapılandırma), 7.26 (çıkış 1) GÖNDERİLMEZ.
        foreach (string bad in new[] { "ab000107xx", "ab00020e4005", "ab000e0e", "ab000119", "ab000126", "beep", "buzzer", "ab00ff0995" })
            Assert.False(IpicoControlProtocol.IsAllowed(bad), bad);
        Assert.False(IpicoControlProtocol.BuzzerCommandDocumented);
        string src = string.Concat(new[] { "src/Timing.Clock/ReaderClockSync.cs", "src/Timing.Clock/ReaderClockService.cs", "src/Timing.Reader/IpicoControl.cs" }
            .Select(p => File.ReadAllText(Path.Combine(RepoRoot(), p))));
        Assert.DoesNotContain("Console.Beep", src, StringComparison.Ordinal);
        Assert.DoesNotContain("SystemSounds", src, StringComparison.Ordinal);
    }

    // ---- Revizyon 107 (devam): kalıcı yetenek kaydı — R103 sayacı yalnızca bellekteydi, her açılışta sıfırlanıyordu ----

    private static ReaderClockService Service(FakeIpicoControlServer server, string? file, List<string> infos, List<string> warnings, CancellationToken ct) =>
        new(i => { lock (infos) infos.Add(i); }, w => { lock (warnings) warnings.Add(w); }, ct)
        {
            ControlPort = server.Port,
            LocalAddresses = () => [],
            IpxRetryInterval = TimeSpan.Zero,
            Capabilities = new ReaderCapabilityStore(file, w => { lock (warnings) warnings.Add(w); }),
        };

    [Fact]
    public async Task Desteklenmeyen_IpX_karari_kalici_kaydedilir_program_yeniden_acilinca_cerceve_gonderilmez()
    {
        await using var server = new FakeIpicoControlServer(LocalOffset) { IpxSilentGet = true };
        using var dir = new TempDir();
        string file = dir.File(ReaderCapabilityStore.FileName);
        var target = new ClockTarget(1, "Reader 01", "127.0.0.1", null);
        for (int run = 0; run < 3; run++)   // üç ayrı "program açılışı" (yeni servis örneği, aynı dosya)
        {
            var infos = new List<string>();
            var warnings = new List<string>();
            using var cts = new CancellationTokenSource();
            var svc = Service(server, file, infos, warnings, cts.Token);
            for (int i = 0; i < 2; i++) Assert.True((await svc.MeasureAsync(target, CancellationToken.None)).Ok);
            await svc.CloseControlSessionsAsync();
            Assert.Empty(warnings);
            if (run > 0) Assert.Contains(infos, x => x.Contains("kalıcı kayıt", StringComparison.Ordinal));
        }
        Assert.Equal(1, server.Commands.Count(c => c == "ab00000222"));   // 3 açılış × 2 ölçüm: çerçeve YALNIZCA bir kez
        string json = File.ReadAllText(file);
        Assert.Contains("127.0.0.1:" + server.Port, json, StringComparison.Ordinal);
        Assert.Contains("\"IpxGetDate\": 1", json, StringComparison.Ordinal);   // GetDateSilent
    }

    [Fact]
    public async Task Gecici_baglanti_sorunu_protokol_uyumsuzlugu_sayilmaz_kayit_yazilmaz()
    {
        // IP-X yanıtsız VE metin getdate de yanıtsız (reader / ağ yanıt vermiyor): karar verilmez, dosya oluşmaz.
        await using var server = new FakeIpicoControlServer(LocalOffset) { IpxSilentGet = true, ProcessingDelay = TimeSpan.FromMilliseconds(4500) };
        using var dir = new TempDir();
        string file = dir.File(ReaderCapabilityStore.FileName);
        var infos = new List<string>();
        var warnings = new List<string>();
        using var cts = new CancellationTokenSource();
        var svc = Service(server, file, infos, warnings, cts.Token);
        var target = new ClockTarget(1, "Reader 01", "127.0.0.1", null);
        Assert.False((await svc.MeasureAsync(target, CancellationToken.None)).Ok);
        Assert.False(File.Exists(file));
        Assert.Contains(infos, x => x.Contains("protokol uyumsuzluğu sayılmadı", StringComparison.Ordinal));
        Assert.Null(svc.Capabilities.Get("127.0.0.1:" + server.Port, "", DateTime.UtcNow));

        // Bağlantı düzelince yeniden denenir ve ancak o zaman kanıtla kaydedilir.
        server.ProcessingDelay = TimeSpan.Zero;
        Assert.True((await svc.MeasureAsync(target, CancellationToken.None)).Ok);
        Assert.True(File.Exists(file));
        Assert.Equal(3, server.Commands.Count(c => c == "ab00000222"));   // 2 bağlantı sorunlu deneme + 1 kanıtlı
        await svc.CloseControlSessionsAsync();
    }

    [Fact]
    public void Kayit_help_degisince_ya_da_30_gun_sonra_gecersiz_bozuk_dosyaya_yazilmaz()
    {
        using var dir = new TempDir();
        string file = dir.File(ReaderCapabilityStore.FileName);
        var store = new ReaderCapabilityStore(file);
        var now = DateTime.UtcNow;
        store.Set("10.0.0.1:9999", "help\r\ngetdate\r\nsetdate", _ => new ReaderCapability(ReaderCapabilityStore.Digest("help\ngetdate\nsetdate"),
            IpxCapability.GetDateSilent, IpxSetResult.Unknown, now, "test"), now);
        var reload = new ReaderCapabilityStore(file);
        Assert.NotNull(reload.Get("10.0.0.1:9999", "  help\ngetdate\nsetdate  ", now));             // yalnızca boşluk / satır sonu farkı
        Assert.Null(reload.Get("10.0.0.1:9999", "help\ngetdate\nsetdate\nnewcmd", now));           // firmware / cihaz değişti
        Assert.Null(reload.Get("10.0.0.1:9999", "help\ngetdate\nsetdate", now + ReaderCapabilityStore.RecheckAfter + TimeSpan.FromHours(1)));
        Assert.Null(reload.Get("10.0.0.2:9999", "help\ngetdate\nsetdate", now));                    // reader başına

        File.WriteAllText(file, "{ bozuk");
        var warnings = new List<string>();
        var broken = new ReaderCapabilityStore(file, warnings.Add);
        broken.Set("10.0.0.1:9999", "x", _ => new ReaderCapability(ReaderCapabilityStore.Digest("x"), IpxCapability.GetDateSilent, IpxSetResult.Unknown, now, "t"), now);
        Assert.Equal("{ bozuk", File.ReadAllText(file));                                             // üzerine YAZILMADI
        Assert.NotNull(broken.Get("10.0.0.1:9999", "x", now));                                       // oturum içinde bellekte
        Assert.Contains(warnings, w => w.Contains("YAZILMAYACAK", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Acik_ret_ve_etkisiz_Set_Date_kalici_kaydedilir_yeniden_denenmez()
    {
        using var dir = new TempDir();
        // (a) "unknown command" ile reddeden reader
        await using (var rejecting = new FakeIpicoControlServer(LocalOffset))
        {
            string file = dir.File("a-" + ReaderCapabilityStore.FileName);
            var target = new ClockTarget(1, "Reader 01", "127.0.0.1", null);
            for (int run = 0; run < 2; run++)
            {
                using var cts = new CancellationTokenSource();
                var svc = Service(rejecting, file, [], [], cts.Token);
                Assert.True((await svc.MeasureAsync(target, CancellationToken.None)).Ok);
                await svc.CloseControlSessionsAsync();
            }
            Assert.Equal(1, rejecting.Commands.Count(c => c == "ab00000222"));
            Assert.Contains("\"IpxGetDate\": 2", File.ReadAllText(file), StringComparison.Ordinal);
        }
        // (b) Get-Date'e sessiz, Set-Date'i yok sayan reader: yeni program açılışında Set-Date yeniden denenmez
        await using var silent = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(1700)) { IpxSilentGet = true, IpxSilentSet = IpxSetBehaviour.Ignore };
        string file2 = dir.File("b-" + ReaderCapabilityStore.FileName);
        for (int run = 0; run < 2; run++)
        {
            Directory.CreateDirectory(dir.File($"r{run}"));
            await using var rt = EventRuntime.CreateNew(dir.File($"r{run}/" + RaceFolder.DbFileName), "R107 Kalici", DataClass.Real, new AppLog(dir.File($"r{run}/log")),
                new RuntimeOptions { FolderServices = false, AutoReconnect = false, ReaderCapabilityFile = file2 });
            rt.ReferenceZone = TimeZoneInfo.Local;
            rt.IpicoControlPort = silent.Port;
            rt.LocalAddresses = () => [];
            var clock = new ReferenceClock(new FakeTime(), ["test.ntp"]);
            Assert.True(await clock.RefreshAsync());
            rt.ReferenceClock = clock;
            var reader = rt.AddDirectReader("127.0.0.1", 10000, rt.MainFinish!.Id, connect: false).Reader;
            var sync = await rt.SyncReaderClockAsync(reader.Config.Id, "Test Yetkili");
            Assert.True(sync.Done, sync.Message);
            await silent.ShiftAsync(TimeSpan.FromMilliseconds(1500));
        }
        Assert.Equal(1, silent.Commands.Count(c => c.StartsWith("ab000701", StringComparison.Ordinal)));
        Assert.Equal(1, silent.Commands.Count(c => c == "ab00000222"));
        Assert.Contains("\"IpxSetDate\": 2", File.ReadAllText(file2), StringComparison.Ordinal);   // Ineffective
    }

    [Fact]
    public void YBT_ve_Agent_kalici_kaydi_kendi_uygulama_verisine_yazar_yaris_dosyasina_yazmaz()
    {
        string root = RepoRoot();
        string vm = File.ReadAllText(Path.Combine(root, "src", "Timing.Desktop", "MainViewModel.cs"));
        Assert.Contains("ReaderCapabilityFile = System.IO.Path.Combine(Paths.Root, Timing.Clock.ReaderCapabilityStore.FileName)", vm, StringComparison.Ordinal);
        string agent = File.ReadAllText(Path.Combine(root, "src", "YBT.Agent.Core", "AgentRuntime.cs"));
        Assert.Contains("Path.Combine(Paths.Config, Timing.Clock.ReaderCapabilityStore.FileName)", agent, StringComparison.Ordinal);
        string mgr = File.ReadAllText(Path.Combine(root, "src", "YBT.Agent.Core", "Readers", "AgentReaderManager.cs"));
        Assert.Contains("Capabilities = new ReaderCapabilityStore(options.CapabilityFile", mgr, StringComparison.Ordinal);
    }

    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static async Task Until(Func<bool> ok, string what, int ms = 15000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (!ok())
        {
            Assert.True(DateTime.UtcNow < end, "Beklenen durum oluşmadı: " + what);
            await Task.Delay(30);
        }
    }
}
