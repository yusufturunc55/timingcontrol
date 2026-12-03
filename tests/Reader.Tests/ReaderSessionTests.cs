using System.Collections.Concurrent;
using System.Diagnostics;
using Timing.Protocol;
using Timing.Reader;
using Timing.Simulator;

namespace Reader.Tests;

public class ReaderSessionTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static readonly ReaderSessionOptions FastReconnect = new()
    {
        AutoReconnect = true,
        Backoff = [TimeSpan.FromMilliseconds(50)],
    };

    private static async Task WaitUntil(Func<bool> condition, string what)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.Elapsed > Timeout) throw new TimeoutException($"Zaman aşımı: {what}");
            await Task.Delay(10);
        }
    }

    private static ReaderSession TcpSession(int port, ReaderSessionOptions options, ConcurrentQueue<ReceivedLine> lines,
        ConcurrentQueue<ConnectionState>? states = null, ConcurrentQueue<string>? errors = null)
    {
        var session = new ReaderSession(
            () => new TcpLineTransport("127.0.0.1", port, TimeSpan.FromSeconds(2)), options);
        session.LineReceived += lines.Enqueue;
        if (states is not null) session.StatusChanged += s => states.Enqueue(s.State);
        if (errors is not null) session.ErrorOccurred += errors.Enqueue;
        return session;
    }

    private static string TagLine(int i) =>
        IpicoLineBuilder.BuildTagLine(0, $"0580017{i:x5}", 0, 1, new DateTime(2026, 12, 2, 10, 0, 0).AddMilliseconds(i * 10));

    [Fact]
    public async Task TCP_uzerinden_satirlar_sirayla_ve_eksiksiz_alinir()
    {
        await using var server = new TcpSimulatorServer();
        var lines = new ConcurrentQueue<ReceivedLine>();
        var session = TcpSession(server.Port, FastReconnect, lines);
        session.Start();
        await WaitUntil(() => server.ClientCount == 1, "istemci bağlansın");

        var sent = Enumerable.Range(0, 500).Select(TagLine).ToList();
        foreach (string line in sent) await server.SendLineAsync(line);

        await WaitUntil(() => lines.Count == sent.Count, "tüm satırlar gelsin");
        await session.StopAsync();

        Assert.Equal(sent, lines.Select(l => l.Raw));
        Assert.All(lines, l =>
        {
            Assert.Equal(DataClass.Real, l.DataClass);
            Assert.Equal($"127.0.0.1:{server.Port}", l.Source);
            Assert.Equal(DateTimeKind.Utc, l.PcReceivedUtc.Kind);
        });
        Assert.Single(lines.Select(l => l.SessionId).Distinct());
        Assert.Equal(ConnectionState.Disconnected, session.State);
    }

    [Fact]
    public async Task Istemci_reader_a_hic_bayt_gondermez()
    {
        await using var server = new TcpSimulatorServer();
        var lines = new ConcurrentQueue<ReceivedLine>();
        var session = TcpSession(server.Port, FastReconnect, lines);
        session.Start();
        await WaitUntil(() => server.ClientCount == 1, "istemci bağlansın");
        for (int i = 0; i < 50; i++) await server.SendLineAsync(TagLine(i));
        await WaitUntil(() => lines.Count == 50, "satırlar gelsin");
        await Task.Delay(300);
        await session.StopAsync();

        Assert.Equal(0, server.BytesReceivedFromClients);
    }

    [Fact]
    public async Task Baglanti_koparsa_otomatik_yeniden_baglanir_ve_yeni_oturum_acilir()
    {
        await using var server = new TcpSimulatorServer();
        var lines = new ConcurrentQueue<ReceivedLine>();
        var states = new ConcurrentQueue<ConnectionState>();
        var errors = new ConcurrentQueue<string>();
        var session = TcpSession(server.Port, FastReconnect, lines, states, errors);
        session.Start();
        await WaitUntil(() => server.ClientCount == 1, "ilk bağlantı");

        await server.SendLineAsync(TagLine(1));
        await WaitUntil(() => lines.Count == 1, "ilk satır");

        server.DropClients();
        await WaitUntil(() => server.TotalAccepted == 2 && server.ClientCount == 1, "yeniden bağlanma");
        await WaitUntil(() => session.State == ConnectionState.Connected, "bağlı durumu");

        await server.SendLineAsync(TagLine(2));
        await WaitUntil(() => lines.Count == 2, "ikinci satır");
        await session.StopAsync();

        var received = lines.ToArray();
        Assert.NotEqual(received[0].SessionId, received[1].SessionId);
        Assert.Contains(ConnectionState.Reconnecting, states);
        Assert.NotEmpty(errors);
        Assert.Equal(ConnectionState.Disconnected, states.Last());
    }

    [Fact]
    public async Task Otomatik_yeniden_baglanma_kapaliyken_kopunca_durur()
    {
        await using var server = new TcpSimulatorServer();
        var lines = new ConcurrentQueue<ReceivedLine>();
        var session = TcpSession(server.Port, new ReaderSessionOptions { AutoReconnect = false }, lines);
        session.Start();
        await WaitUntil(() => server.ClientCount == 1, "bağlantı");

        server.DropClients();
        await WaitUntil(() => !session.IsRunning, "oturum dursun");

        Assert.Equal(ConnectionState.Disconnected, session.State);
        Assert.Equal(1, server.TotalAccepted);
    }

    [Fact]
    public async Task Reader_kapaliyken_dener_acilinca_baglanir()
    {
        // Boş bir port bul, sonra kapat: ilk denemeler başarısız olacak.
        int port;
        await using (var probe = new TcpSimulatorServer())
        {
            port = probe.Port;
        }

        var lines = new ConcurrentQueue<ReceivedLine>();
        var errors = new ConcurrentQueue<string>();
        var session = TcpSession(port, FastReconnect, lines, errors: errors);
        session.Start();
        await WaitUntil(() => errors.Count >= 2, "en az iki başarısız deneme");

        await using var server = new TcpSimulatorServer(port);
        await WaitUntil(() => server.ClientCount == 1, "sunucu açılınca bağlansın");
        await server.SendLineAsync(TagLine(7));
        await WaitUntil(() => lines.Count == 1, "satır gelsin");
        await session.StopAsync();

        Assert.Equal(TagLine(7), lines.Single().Raw);
    }

    [Fact]
    public async Task Durdurma_bekleme_sirasinda_bile_hizli_doner()
    {
        var options = new ReaderSessionOptions { AutoReconnect = true, Backoff = [TimeSpan.FromMinutes(5)] };
        int port;
        await using (var probe = new TcpSimulatorServer())
        {
            port = probe.Port;
        }
        var errors = new ConcurrentQueue<string>();
        var session = TcpSession(port, options, new ConcurrentQueue<ReceivedLine>(), errors: errors);
        session.Start();
        await WaitUntil(() => errors.Count >= 1, "ilk deneme başarısız olsun");

        var sw = Stopwatch.StartNew();
        await session.StopAsync();

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"Durdurma {sw.Elapsed.TotalSeconds:0.0} sn sürdü");
        Assert.False(session.IsRunning);
    }

    [Fact]
    public async Task Parcali_gonderilen_satir_tek_satir_olarak_alinir()
    {
        await using var server = new TcpSimulatorServer();
        var lines = new ConcurrentQueue<ReceivedLine>();
        var session = TcpSession(server.Port, FastReconnect, lines);
        session.Start();
        await WaitUntil(() => server.ClientCount == 1, "bağlantı");

        string line = TagLine(3);
        await server.SendAsync(line[..10]);
        await Task.Delay(100);
        await server.SendAsync(line[10..] + "\r\n");
        await WaitUntil(() => lines.Count == 1, "satır");
        await session.StopAsync();

        Assert.Equal(line, lines.Single().Raw);
    }

    [Fact]
    public async Task Simulator_gecerli_ve_SIM_sinifinda_satir_uretir()
    {
        var lines = new ConcurrentQueue<ReceivedLine>();
        var session = new ReaderSession(
            () => new SimulatedTransport(new SimulatorOptions { MinDelayMs = 1, MaxDelayMs = 3, Seed = 1 }));
        session.LineReceived += lines.Enqueue;
        session.Start();
        await WaitUntil(() => lines.Count >= 200, "200 simüle satır");
        await session.StopAsync();

        Assert.All(lines, l =>
        {
            Assert.Equal(DataClass.Sim, l.DataClass);
            var parsed = IpicoLineParser.Parse(l.Raw);
            Assert.Equal(RecordKind.TagRead, parsed.Kind);
            Assert.True(parsed.LrcOk);
            Assert.StartsWith("058", parsed.Tag!.TagId);
        });
    }

    [Fact]
    public async Task Simulator_istenirse_bozuk_LRC_li_satir_uretir()
    {
        await using var transport = new SimulatedTransport(
            new SimulatorOptions { MinDelayMs = 0, MaxDelayMs = 0, BadLrcEvery = 5, Seed = 3 });
        await transport.ConnectAsync(CancellationToken.None);

        int bad = 0;
        for (int i = 0; i < 50; i++)
        {
            var lines = await transport.ReadLinesAsync(CancellationToken.None);
            if (!IpicoLineParser.Parse(lines![0]).LrcOk) bad++;
        }
        Assert.Equal(10, bad);
    }

    [Fact]
    public async Task Dinleyici_hata_firlatsa_bile_okuma_surer()
    {
        await using var server = new TcpSimulatorServer();
        var lines = new ConcurrentQueue<ReceivedLine>();
        var errors = new ConcurrentQueue<string>();
        var session = new ReaderSession(
            () => new TcpLineTransport("127.0.0.1", server.Port, TimeSpan.FromSeconds(2)), FastReconnect);
        int n = 0;
        session.LineReceived += l =>
        {
            lines.Enqueue(l);
            if (Interlocked.Increment(ref n) == 1) throw new InvalidOperationException("deneme");
        };
        session.ErrorOccurred += errors.Enqueue;
        session.Start();
        await WaitUntil(() => server.ClientCount == 1, "bağlantı");

        await server.SendLineAsync(TagLine(1));
        await server.SendLineAsync(TagLine(2));
        await WaitUntil(() => lines.Count == 2, "iki satır");
        await session.StopAsync();

        Assert.Contains(errors, e => e.Contains("deneme"));
        Assert.Equal(1, server.TotalAccepted);
    }
}
