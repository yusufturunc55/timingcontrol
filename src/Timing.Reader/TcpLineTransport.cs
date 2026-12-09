using System.Net.Sockets;
using Timing.Protocol;

namespace Timing.Reader;

/// <summary>
/// Reader'ın akış portuna TCP ile bağlanır ve yalnızca dinler.
/// Bu sınıf sokete hiçbir zaman veri yazmaz.
/// </summary>
/// <param name="localAddress">Revizyon 63: verilirse bağlantı bu yerel adresten açılır (reader ile aynı alt ağdaki Ethernet; Wi-Fi'ye sapmaz).</param>
public sealed class TcpLineTransport(string host, int port, TimeSpan connectTimeout, System.Net.IPAddress? localAddress = null) : ILineTransport
{
    private readonly LineSplitter _splitter = new();
    private readonly byte[] _buffer = new byte[4096];
    private TcpClient? _client;
    private NetworkStream? _stream;
    private bool _remainderTaken;

    public DataClass DataClass => DataClass.Real;

    public string Source { get; } = $"{host}:{port}";

    public async Task ConnectAsync(CancellationToken ct)
    {
        var client = localAddress is null ? new TcpClient() : new TcpClient(new System.Net.IPEndPoint(localAddress, 0));
        _client = client;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(connectTimeout);
        try
        {
            await client.ConnectAsync(host, port, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"{Source} adresine {connectTimeout.TotalSeconds:0.#} sn içinde bağlanılamadı.");
        }

        client.NoDelay = true;
        try
        {
            // TCP düzeyinde canlılık denetimi: reader'a uygulama verisi göndermez,
            // kablo çekilmesi gibi sessiz kopmaları işletim sisteminin fark etmesini sağlar.
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 10);
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 5);
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
        }
        catch (SocketException)
        {
            // Bazı sistemlerde ayrıntılı keepalive ayarı desteklenmez; bağlantı yine de kullanılabilir.
        }
        _stream = client.GetStream();
    }

    public async ValueTask<IReadOnlyList<string>?> ReadLinesAsync(CancellationToken ct)
    {
        var stream = _stream ?? throw new InvalidOperationException("Önce bağlanılmalı.");
        while (true)
        {
            int n = await stream.ReadAsync(_buffer, ct).ConfigureAwait(false);
            if (n == 0)
            {
                // Karşı taraf kapattı. Satır sonu gelmemiş son parça varsa kaybetmeden bir kez ver.
                if (!_remainderTaken)
                {
                    _remainderTaken = true;
                    string? rest = _splitter.TakeRemainder();
                    if (rest is not null) return [rest];
                }
                return null;
            }
            var lines = _splitter.Push(_buffer.AsSpan(0, n));
            if (lines.Count > 0) return lines;
        }
    }

    public ValueTask DisposeAsync()
    {
        _stream?.Dispose();
        _client?.Dispose();
        return ValueTask.CompletedTask;
    }
}
