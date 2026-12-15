using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Diagnostics;
using Timing.App;
using Timing.Clock;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;
using Xunit;

namespace App.Tests;

/// <summary>Yalnızca gönderen sahte reader veri portu (her bağlantıya aynı satırları yazar). Gerçek cihaz değildir.</summary>
internal sealed class FakeDataReader : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly ConcurrentDictionary<TcpClient, byte> _clients = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _accept;
    private int _accepted;

    public FakeDataReader(int port = 0)
    {
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _accept = Task.Run(AcceptLoop);
    }

    public int Port { get; }
    public int Accepted => Volatile.Read(ref _accepted);
    public int Open => _clients.Count;

    private async Task AcceptLoop()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var c = await _listener.AcceptTcpClientAsync(_cts.Token);
                _clients[c] = 0;
                Interlocked.Increment(ref _accepted);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // Sunucu durduruldu.
        }
    }

    public async Task SendAsync(string line)
    {
        byte[] b = Encoding.ASCII.GetBytes(line + "\r\n");
        foreach (var c in _clients.Keys)
        {
            try
            {
                await c.GetStream().WriteAsync(b);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
            {
                _clients.TryRemove(c, out _);
            }
        }
    }

    /// <summary>Reader yeniden başlıyormuş gibi: açık bağlantıları RST ile keser (dinleme sürer).</summary>
    public void ResetConnections()
    {
        foreach (var c in _clients.Keys)
        {
            c.Client.LingerState = new LingerOption(true, 0);
            c.Close();
            _clients.TryRemove(c, out _);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener.Stop();
        ResetConnections();
        try
        {
            await _accept;
        }
        catch (OperationCanceledException)
        {
            // Durduruldu.
        }
        _cts.Dispose();
    }
}

/// <summary>
/// Revizyon 102: evrensel reader veri bağlantısı standardı (<see cref="ReaderLinkPolicy"/>). Sahte reader'lar yerel döngü adresindedir — gerçek
/// cihaz / gerçek Ethernet kesintisi DEĞİLDİR (bunlar `docs/READER_SAAT_DONANIM_TESTI.md` Adım 7'de elle sınanır).
/// </summary>
public class Revizyon102ReaderBaglantiTests
{
    private sealed class Probe
    {
        public readonly ConcurrentQueue<string> Lines = new();
        public readonly ConcurrentQueue<string> Errors = new();
        public int Connects;
        public ReaderSession Session = null!;
    }

    private static Probe Start(string host, int port)
    {
        var p = new Probe();
        p.Session = new ReaderSession(() => new TcpLineTransport(host, port, TimeSpan.FromSeconds(5)),
            new ReaderSessionOptions { AutoReconnect = true, Backoff = [TimeSpan.FromMilliseconds(200)] });
        p.Session.LineReceived += l => p.Lines.Enqueue(l.Raw);
        p.Session.ErrorOccurred += e => p.Errors.Enqueue(e);
        p.Session.StatusChanged += s =>
        {
            if (s.State == ConnectionState.Connected) Interlocked.Increment(ref p.Connects);
        };
        p.Session.Start();
        return p;
    }

    private static async Task Until(Func<bool> cond, TimeSpan max)
    {
        var end = DateTime.UtcNow + max;
        while (!cond())
        {
            if (DateTime.UtcNow > end) throw new TimeoutException("Koşul süresinde sağlanmadı.");
            await Task.Delay(25);
        }
    }

    [Fact]
    public void Politika_okuma_zaman_asimi_yok_tek_tuk_yoklama_kaybi_bagliyi_kesmez()
    {
        Assert.True(ReaderLinkPolicy.KeepAliveProbes >= 8, "tek tük kaybolan canlılık yoklaması bağlantıyı kesmemeli");
        Assert.InRange(ReaderLinkPolicy.KeepAliveIdle, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(60));
        Assert.InRange(ReaderLinkPolicy.DeadAfter, TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(90));   // gerçek kopma yine ~1 dk'da anlaşılır

        using var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        Assert.True(ReaderLinkPolicy.Apply(s));
        Assert.Equal(1, (int)s.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive)!);
        Assert.Equal(20, (int)s.GetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime)!);
        Assert.Equal(4, (int)s.GetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval)!);
        Assert.Equal(10, (int)s.GetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount)!);
        Assert.Equal(0, s.ReceiveTimeout);   // chip gelmemesi kopma değildir

        // Kopma türleri ayrı yazılır.
        Assert.Equal(ReaderLinkDrop.NetworkSilent, ReaderLinkPolicy.Classify(new IOException("x", new SocketException((int)SocketError.TimedOut))));
        Assert.Equal(ReaderLinkDrop.PeerReset, ReaderLinkPolicy.Classify(new IOException("x", new SocketException((int)SocketError.ConnectionReset))));
        Assert.Equal(ReaderLinkDrop.LocalAborted, ReaderLinkPolicy.Classify(new IOException("x", new SocketException((int)SocketError.ConnectionAborted))));
        Assert.Equal(ReaderLinkDrop.PeerClosed, ReaderLinkPolicy.Classify(new PeerClosedException()));
        Assert.Contains("chip gelmemesi bağlantıyı kesmez", ReaderLinkPolicy.Describe(new IOException("x", new SocketException((int)SocketError.TimedOut))), StringComparison.Ordinal);
    }

    [Fact]
    public void Butun_gercek_reader_baglantilari_ayni_standart_tasiyicidan_gecer_ve_kaynakta_sabit_adres_yok()
    {
        string root = RepoRoot();
        string transport = File.ReadAllText(Path.Combine(root, "src", "Timing.Reader", "TcpLineTransport.cs"));
        Assert.Contains("ReaderLinkPolicy.Apply(client.Client)", transport, StringComparison.Ordinal);
        Assert.DoesNotContain("ReceiveTimeout", transport, StringComparison.Ordinal);
        Assert.DoesNotContain("ReadTimeout", transport, StringComparison.Ordinal);
        // YBT.exe ve Agent gerçek reader veri bağlantısını yalnızca ortak taşıyıcıyla açar (sonradan eklenen reader da aynı yoldan).
        foreach (string f in new[] { Path.Combine("src", "Timing.App", "EventRuntime.cs"), Path.Combine("src", "YBT.Agent.Core", "Readers", "AgentReaderManager.cs") })
        {
            string t = File.ReadAllText(Path.Combine(root, f));
            Assert.Contains("new TcpLineTransport(", t, StringComparison.Ordinal);
            Assert.DoesNotContain("TcpKeepAlive", t, StringComparison.Ordinal);
        }
        // Keepalive ayarı yalnızca ortak politikada.
        foreach (string f in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) || f.EndsWith("ReaderLinkPolicy.cs", StringComparison.Ordinal)) continue;
            Assert.DoesNotContain("SocketOptionName.TcpKeepAlive", File.ReadAllText(f), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Uzun_sessizlik_baglantiyi_kesmez_ilk_chip_alinir()
    {
        await using var reader = new FakeDataReader();
        var p = Start("127.0.0.1", reader.Port);
        try
        {
            await Until(() => reader.Open == 1 && p.Connects == 1, TimeSpan.FromSeconds(10));
            await Task.Delay(TimeSpan.FromSeconds(30));   // eski ayarın (10 sn + 3 × 5 sn) penceresinden uzun sessizlik
            Assert.Equal(1, p.Connects);
            Assert.Empty(p.Errors);
            await reader.SendAsync("aa0000000000000001");
            await Until(() => p.Lines.Count == 1, TimeSpan.FromSeconds(5));
            Assert.Equal(1, reader.Accepted);
        }
        finally
        {
            await p.Session.StopAsync();
        }
    }

    [Fact]
    public async Task Yirmi_reader_es_zamanli_biri_kopunca_digerleri_surer_kopan_kendiliginden_baglanir()
    {
        const int count = 20;
        var readers = new List<FakeDataReader>();
        var probes = new List<Probe>();
        try
        {
            for (int i = 0; i < count; i++) readers.Add(new FakeDataReader());
            // Farklı port (ve adres biçimi) — reader adı / IP'si koda gömülü değil, hepsi aynı yoldan.
            for (int i = 0; i < count; i++) probes.Add(Start(i % 2 == 0 ? "127.0.0.1" : "localhost", readers[i].Port));
            await Until(() => probes.All(x => x.Connects == 1), TimeSpan.FromSeconds(20));

            for (int i = 0; i < count; i++) await readers[i].SendAsync($"aa{i:00}00000000000000");
            await Until(() => probes.All(x => x.Lines.Count == 1), TimeSpan.FromSeconds(10));

            // 7. reader yeniden başlıyor (RST): yalnızca o reader yeniden bağlanır, kopma türü açıkça yazılır.
            readers[7].ResetConnections();
            await Until(() => probes[7].Connects == 2, TimeSpan.FromSeconds(10));
            Assert.Contains(probes[7].Errors, e => e.Contains("reader veri bağlantısını", StringComparison.Ordinal));
            for (int i = 0; i < count; i++)
            {
                if (i == 7) continue;
                Assert.Equal(1, probes[i].Connects);
                Assert.Empty(probes[i].Errors);
            }
            for (int i = 0; i < count; i++) await readers[i].SendAsync($"aa{i:00}00000000000001");
            await Until(() => probes.All(x => x.Lines.Count == 2), TimeSpan.FromSeconds(10));
        }
        finally
        {
            foreach (var p in probes) await p.Session.StopAsync();
            foreach (var r in readers) await r.DisposeAsync();
        }
    }

    [Fact]
    public async Task Reader_kapaliyken_yeniden_denenir_acilinca_kendiliginden_baglanir()
    {
        int port;
        using (var tmp = new TcpListener(IPAddress.Loopback, 0))
        {
            tmp.Start();
            port = ((IPEndPoint)tmp.LocalEndpoint).Port;
            tmp.Stop();
        }
        var p = Start("127.0.0.1", port);
        try
        {
            await Until(() => p.Errors.Count >= 2, TimeSpan.FromSeconds(15));   // reddediliyor, yeniden deneniyor
            Assert.Equal(0, p.Connects);
            await using var reader = new FakeDataReader(port);
            await Until(() => p.Connects == 1, TimeSpan.FromSeconds(15));
            await reader.SendAsync("aa0000000000000002");
            await Until(() => p.Lines.Count == 1, TimeSpan.FromSeconds(5));
        }
        finally
        {
            await p.Session.StopAsync();
        }
    }

    [Fact]
    public async Task Merkezde_Agenta_ait_uzak_reader_icin_ana_bilgisayar_ikinci_baglanti_acmaz()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R102 Sahiplik", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false });
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var items = rt.GetCourse(race.Id).Points.Select(e => new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM)).ToList();
        items.Insert(items.Count - 1, new CourseEditItem(0, "KM5", PointKind.Checkpoint, 5000));
        rt.SaveCourse(race.Id, items);
        var tp = rt.GetCourse(race.Id).Points.Single(e => e.Point.Name == "KM5").Point;
        var pc = rt.AddComputerAtPoint("SAHA-PC07", "192.0.2.37", ComputerRole.Field, tp.Id);
        var field = rt.AddReaderAt(pc.Id, tp.Id, "KM5 R07", "192.0.2.107", 10000);
        var main = rt.SaveReader(new ReaderConfig(0, "Finish 1", "192.0.2.100", 10000, rt.MainFinish!.Id, true));

        // Merkezsiz kurulum: eski davranış (Revizyon 49) — saha reader'ı da toplu bağlantıda.
        Assert.Equal(2, rt.PlanConnectAll().Connect.Count);
        // Merkezi envanter cihazı ama yarış merkeze bağlı değil: yine eski davranış.
        rt.SaveReader(field.Config with { DeviceId = DeviceInventory.CentralPrefix + Guid.NewGuid().ToString("D") });
        Assert.Equal(2, rt.PlanConnectAll().Connect.Count);
        // Yarış merkeze bağlı + reader saha bilgisayarındaki Agent'ın: ana bilgisayar ikinci bağlantı açmaz, nedeni yazılır.
        rt.Db.SetSetting("central_race_uid", Guid.NewGuid().ToString("D"));
        var (connect, skipped) = rt.PlanConnectAll();
        Assert.Equal([main.Config.Id], connect.Select(r => r.Config.Id));
        var (r, why) = Assert.Single(skipped);
        Assert.Equal(field.Config.Id, r.Config.Id);
        Assert.Contains("YBT Agent", why, StringComparison.Ordinal);
    }

    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
}

/// <summary>Revizyon 102: saat sorgusu / eşitlemesi (9999) chip veri bağlantısını (ayrı port) kesmez — YBT.exe ortak motoru, sahte cihazlarla.</summary>
[Collection(ReaderClockTimingCollection.Name)]
public class Revizyon102SaatVeriAyrimiTests
{
    private sealed class FakeTime : IReferenceTimeSource
    {
        public Task<ReferenceSample> QueryAsync(string server, TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult(new ReferenceSample(server, DateTime.UtcNow, TimeSpan.Zero, TimeSpan.FromMilliseconds(20), 1, Stopwatch.GetTimestamp()));
    }

    [Fact]
    public async Task Chip_okunurken_saat_olcumu_ve_esitleme_veri_baglantisini_kesmez()
    {
        var offset = TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);
        await using var control = new FakeIpicoControlServer(offset + TimeSpan.FromMilliseconds(1700));
        await using var data = new FakeDataReader();
        using var dir = new TempDir();
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R102 Test", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false, AutoReconnect = true });
        try
        {
            rt.SaveRaceInfo("R102 Test", new DateTime(2027, 5, 9), "Test");
            rt.ReferenceZone = TimeZoneInfo.Local;
            rt.IpicoControlPort = control.Port;
            rt.LocalAddresses = () => [];
            var clock = new ReferenceClock(new FakeTime(), ["test.ntp"]);
            Assert.True(await clock.RefreshAsync());
            rt.ReferenceClock = clock;
            var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 600));
            rt.SetSharedStartFinish(race.Id, true);
            var reader = rt.AddDirectReader("127.0.0.1", data.Port, rt.MainFinish!.Id, connect: true).Reader;
            var end = DateTime.UtcNow.AddSeconds(15);
            while (data.Open != 1 || reader.State != ConnectionState.Connected)
            {
                Assert.True(DateTime.UtcNow < end, "veri bağlantısı kurulmadı");
                await Task.Delay(25);
            }

            using var stop = new CancellationTokenSource();
            int sent = 0;
            var pump = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    await data.SendAsync(IpicoLineBuilder.BuildTagLine(0, $"0580{sent:x8}", 0, 1, DateTime.Now));
                    sent++;
                    await Task.Delay(100);
                }
            });
            var m = await rt.MeasureReaderClockAsync(reader.Config.Id);
            Assert.True(m.Ok, m.Message);
            var sync = await rt.SyncReaderClockAsync(reader.Config.Id, "Test Yetkili");
            Assert.True(sync.Done, sync.Message);
            stop.Cancel();
            await pump;
            await Task.Delay(300);

            Assert.Equal(1, data.Accepted);   // veri bağlantısı hiç yeniden kurulmadı
            Assert.Equal(ConnectionState.Connected, reader.State);
            Assert.True(reader.TagReads >= sent - 1, $"okunan {reader.TagReads}, gönderilen {sent}");
            Assert.True(control.Connections >= 1);
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }
}
