using System.Net;
using System.Net.Sockets;
using System.Text;
using Timing.App;
using Timing.Clock;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 81: START görevi olan reader kartında manuel start hazırlığı. Hazırlık yalnızca reader bağlı + saati doğrulanmış (yeşil) iken; hazırlık
/// resmi start yazmaz, okumalar sürer; START resmi Gun Start'ı referans saatle yazar; verilmiş start'a yeniden hazırlık / üzerine yazma yok;
/// başlamamış mesafe / grup bağımsız. Bağlantı yerel TCP dinleyicisine (127.0.0.1), referans saat sahte kaynaktan — gerçek cihaz / ağ yok.
/// Yardımcılar Revizyon 82 testlerince de kullanılır.
/// </summary>
public class Revizyon81StartHazirlikTests
{
    private static readonly DateTime Day = new(2027, 5, 9);

    internal static EventRuntime NewRace(TempDir dir)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R81 Test", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false, AutoReconnect = false });
        rt.SaveRaceInfo("R81 Test", Day, "Test");
        rt.ReferenceZone = TimeZoneInfo.Local;
        return rt;
    }

    internal static Race[] SharedRaces(EventRuntime rt)
    {
        Race[] races = [rt.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 600)), rt.SaveRace(new Race(0, "10K", 0, 10000, 2, null, 600)), rt.SaveRace(new Race(0, "21K", 0, 21000, 3, null, 600))];
        foreach (var r in races) rt.SetSharedStartFinish(r.Id, true);
        return races;
    }

    internal static async Task WaitUntil(Func<bool> condition, string what, int ms = 10000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Beklenen durum oluşmadı: " + what);
            await Task.Delay(25);
        }
    }

    internal sealed class FakeReader : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private TcpClient? _client;

        public FakeReader() => _listener.Start();

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public async Task AcceptAsync() => _client = await _listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));

        public async Task SendAsync(string chip, int count, Func<DateTime> readerTime)
        {
            var stream = _client!.GetStream();
            for (int i = 0; i < count; i++)
            {
                byte[] line = Encoding.ASCII.GetBytes(IpicoLineBuilder.BuildTagLine(1, chip, 0, 0, readerTime()) + "\r\n");
                await stream.WriteAsync(line);
                await Task.Delay(15);
            }
        }

        public ValueTask DisposeAsync()
        {
            _client?.Dispose();
            _listener.Stop();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeTime(TimeSpan pcOffset) : IReferenceTimeSource
    {
        public Task<ReferenceSample> QueryAsync(string server, TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult(new ReferenceSample(server, DateTime.UtcNow, pcOffset, TimeSpan.FromMilliseconds(20), 1));
    }

    internal static async Task<ReferenceClock> Reference(TimeSpan pcOffset)
    {
        var clock = new ReferenceClock(new FakeTime(pcOffset), ["test.ntp"]);
        Assert.True(await clock.RefreshAsync());
        return clock;
    }

    /// <summary>Bağlı, okuma almış reader (saat referansı yok → kırmızı).</summary>
    internal static async Task<ReaderRuntime> ConnectedReader(EventRuntime rt, FakeReader fake, int pointId)
    {
        var reader = rt.AddDirectReader("127.0.0.1", fake.Port, pointId, connect: false).Reader;
        rt.Connect(reader.Config.Id);
        await fake.AcceptAsync();
        await WaitUntil(() => reader.State == ConnectionState.Connected, "bağlandı");
        await fake.SendAsync("058000000101", 8, () => DateTime.Now);
        await WaitUntil(() => reader.TagReads >= 8, "okumalar işlendi");
        return reader;
    }

    [Fact]
    public async Task Hazirlik_yalniz_yesilde_start_resmi_gun_start_yazar_ve_tekrar_hazirlik_yok()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var races = SharedRaces(rt);
        await using var fake = new FakeReader();
        var reader = rt.AddDirectReader("127.0.0.1", fake.Port, rt.MainFinish!.Id, connect: false).Reader;
        try
        {
            Assert.True(rt.HasStartRole(reader));                           // ortak Start / Finish = START görevi
            Assert.Equal(3, rt.StartPrepCandidates(reader).Count);
            // Siyah: bağlı değil → hazırlık yok.
            Assert.Contains("bağlı değil", rt.StartPrepBlocker(reader));
            Assert.Throws<InvalidOperationException>(() => rt.PrepareStart(reader.Config.Id, null, "test"));

            rt.Connect(reader.Config.Id);
            await fake.AcceptAsync();
            await WaitUntil(() => reader.State == ConnectionState.Connected, "bağlandı");
            await fake.SendAsync("058000000101", 8, () => DateTime.Now);
            await WaitUntil(() => reader.TagReads >= 8, "okumalar işlendi");
            // Kırmızı: bağlı ama saat doğrulanmadı → hazırlık yok (manuel hazırlık güvenlik denetimini geçersiz kılmaz).
            Assert.Equal(ReaderLightColor.Red, rt.GetReaderLight(reader).Color);
            Assert.Contains("eşit değil", rt.StartPrepBlocker(reader));
            Assert.Throws<InvalidOperationException>(() => rt.PrepareStart(reader.Config.Id, null, "test"));

            rt.ReferenceClock = await Reference(TimeSpan.Zero);
            Assert.Equal(ReaderLightColor.Green, rt.GetReaderLight(reader).Color);
            Assert.Null(rt.StartPrepBlocker(reader));
            var prep = rt.PrepareStart(reader.Config.Id, null, "test");
            Assert.Equal(3, prep.Targets.Count);
            Assert.True(rt.GetStartPrepView(reader)!.CanStart);
            // Hazırlık yarışı başlatmaz: resmi start yok, okumalar sürer.
            Assert.All(rt.Engine.Races, r => Assert.Null(r.GunTime));
            Assert.False(rt.OfficialStartRunning);
            long raw = rt.Db.RawCount;
            await fake.SendAsync("058000000102", 4, () => DateTime.Now);
            await WaitUntil(() => rt.Db.RawCount >= raw + 4, "hazırlıkta okumalar sürer");
            // Hazırlıktayken menüde yeniden hazırlık yok.
            Assert.Contains("zaten etkin", rt.StartPrepBlocker(reader));

            var before = DateTime.Now;
            var given = rt.GiveStart(reader.Config.Id, "test");
            var after = DateTime.Now;
            Assert.Equal(3, given.Targets.Count);
            Assert.InRange(given.GunTime, before.AddMilliseconds(-200), after.AddMilliseconds(200));
            Assert.All(rt.Engine.Races, r => Assert.Equal(given.GunTime, r.GunTime));
            Assert.True(rt.OfficialStartRunning);                           // merkezi sunucu bildirim koşulu (mevcut yol)
            Assert.Null(rt.GetStartPrep(reader.Config.Id));
            Assert.Equal(ReaderLightColor.Green, rt.GetReaderLight(reader).Color);
            // Aynı mesafelere tekrar hazırlık / START yok.
            Assert.Empty(rt.StartPrepCandidates(reader));
            Assert.Contains("START verilmiş", rt.StartPrepBlocker(reader));
            Assert.Throws<InvalidOperationException>(() => rt.GiveStart(reader.Config.Id, "test"));
            Assert.Equal(races.Length, rt.Engine.Races.Count(r => r.GunTime == given.GunTime));
        }
        finally
        {
            await rt.DisconnectAllAsync();
        }
    }

    [Fact]
    public async Task Hazirlikta_saat_bozulursa_ve_baglanti_kesilirse_start_pasif_iptal_resmi_start_yazmaz()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        SharedRaces(rt);
        await using var fake = new FakeReader();
        var reader = await ConnectedReader(rt, fake, rt.MainFinish!.Id);
        try
        {
            rt.ReferenceClock = await Reference(TimeSpan.Zero);
            rt.PrepareStart(reader.Config.Id, null, "test");

            // Saat doğruluğu bozuldu (bilgisayar referanstan 2 sn ileride → reader da) → kırmızı, START pasif ve reddedilir.
            rt.ReferenceClock = await Reference(TimeSpan.FromSeconds(2));
            var view = rt.GetStartPrepView(reader)!;
            Assert.Equal(ReaderLightColor.Red, view.Light.Color);
            Assert.False(view.CanStart);
            Assert.Throws<InvalidOperationException>(() => rt.GiveStart(reader.Config.Id, "test"));
            Assert.All(rt.Engine.Races, r => Assert.Null(r.GunTime));
            Assert.NotNull(rt.GetStartPrep(reader.Config.Id));               // hazırlık sürer

            // Bağlantı kesildi → siyah, START pasif.
            long raw = rt.Db.RawCount;
            await rt.DisconnectAsync(reader.Config.Id);
            view = rt.GetStartPrepView(reader)!;
            Assert.Equal(ReaderLightColor.Black, view.Light.Color);
            Assert.False(view.CanStart);
            Assert.Throws<InvalidOperationException>(() => rt.GiveStart(reader.Config.Id, "test"));
            Assert.Equal(raw, rt.Db.RawCount);                              // ham okumalar korunur

            Assert.True(rt.CancelStartPrep(reader.Config.Id, "test"));
            Assert.Null(rt.GetStartPrep(reader.Config.Id));
            Assert.False(rt.CancelStartPrep(reader.Config.Id, "test"));
            Assert.All(rt.Engine.Races, r => Assert.Null(r.GunTime));
        }
        finally
        {
            await rt.DisconnectAllAsync();
        }
    }

    [Fact]
    public async Task Baslamis_mesafe_atlanir_kalanlar_bagimsiz_start_alir_start_referans_saatiyle()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var races = SharedRaces(rt);
        var early = new DateTime(2027, 5, 9, 8, 30, 0);
        rt.SetGun(races[0].Id, early, "test");                            // 5K önceden başladı
        await using var fake = new FakeReader();
        var reader = await ConnectedReader(rt, fake, rt.MainFinish!.Id);
        try
        {
            // Bilgisayar saati referanstan 2 sn ileride; tolerans 3 sn → yeşil. START saati referans (NTP) saatinden alınır.
            rt.ReferenceClock = await Reference(TimeSpan.FromSeconds(2));
            rt.ClockTolerance = TimeSpan.FromSeconds(3);
            Assert.Equal(ReaderLightColor.Green, rt.GetReaderLight(reader).Color);
            var candidates = rt.StartPrepCandidates(reader);
            Assert.Equal(["10K", "21K"], candidates.Select(c => c.Name));

            rt.PrepareStart(reader.Config.Id, [candidates[0]], "test");     // yalnızca 10K
            var given = rt.GiveStart(reader.Config.Id, "test");
            var pcNow = DateTime.Now;
            Assert.InRange((pcNow - given.GunTime).TotalMilliseconds, 1500, 2600);   // referans saat = bilgisayar − 2 sn
            Assert.Equal(early, rt.Engine.Races.Single(r => r.Id == races[0].Id).GunTime);   // verilmiş start'ın üzerine yazılmadı
            Assert.Equal(given.GunTime, rt.Engine.Races.Single(r => r.Id == races[1].Id).GunTime);
            Assert.Null(rt.Engine.Races.Single(r => r.Id == races[2].Id).GunTime);

            // 21K bağımsız: yeniden hazırlanıp START alabilir.
            Assert.Equal(["21K"], rt.StartPrepCandidates(reader).Select(c => c.Name));
            Assert.Null(rt.StartPrepBlocker(reader));
            rt.PrepareStart(reader.Config.Id, null, "test");
            rt.GiveStart(reader.Config.Id, "test");
            Assert.NotNull(rt.Engine.Races.Single(r => r.Id == races[2].Id).GunTime);
            Assert.Empty(rt.StartPrepCandidates(reader));
        }
        finally
        {
            await rt.DisconnectAllAsync();
        }
    }

    [Fact]
    public async Task Start_gorevi_olmayan_reader_ve_gercek_yarista_isik_gecersiz_kilinamaz_grup_hedefi()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var races = SharedRaces(rt);
        var tp = rt.SavePoint(new TimingPoint(0, "TP 3000", PointKind.Checkpoint, 2, 0));
        rt.SetSharedStartFinish(races[0].Id, false);
        rt.SaveCourse(races[0].Id, [new CourseEditItem(tp.Id, tp.Name, PointKind.Checkpoint, 3000), new CourseEditItem(rt.MainFinish!.Id, rt.MainFinish.Name, PointKind.Finish, 5000)]);
        var tpReader = rt.AddDirectReader("192.0.2.60", 10000, tp.Id, connect: false).Reader;
        Assert.False(rt.HasStartRole(tpReader));
        Assert.Contains("START görevi yok", rt.StartPrepBlocker(tpReader));

        // Gerçek yarışta ışık geçersiz kılma yok sayılır.
        var main = rt.AddDirectReader("192.0.2.61", 10001, rt.MainFinish.Id, connect: false).Reader;
        rt.StartPrepLightOverride = _ => new ReaderLight(ReaderLightColor.Green, "x", "y");
        Assert.Equal(ReaderLightColor.Black, rt.StartPrepLight(main).Color);
        Assert.Contains("bağlı değil", rt.StartPrepBlocker(main));

        // Yarış grubu: kendi startı yok, sporcusunun resmi startı yok → hedef olarak listelenir.
        var group = rt.SaveGroup(new RaceGroup(0, "Dalga A", 1));
        rt.SaveAthlete(new Athlete(0, "101", "058000000201", "Ad", "Soyad", races[1].Id, "", "", "M", "", null) with { GroupId = group.Id });
        Assert.Contains(rt.StartPrepCandidates(main), t => t.IsGroup && t.GroupId == group.Id && t.Name == "Grup: Dalga A");
        rt.SetGun(races[1].Id, new DateTime(2027, 5, 9, 9, 0, 0), "test");
        Assert.DoesNotContain(rt.StartPrepCandidates(main), t => t.IsGroup);   // sporcunun resmi startı mesafeden geldi
        await Task.CompletedTask;
    }
}
