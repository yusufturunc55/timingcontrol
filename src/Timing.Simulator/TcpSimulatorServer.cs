using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Timing.Simulator;

/// <summary>
/// Yalnızca bu bilgisayarda (127.0.0.1) dinleyen sahte reader sunucusu.
/// Gerçek TCP bağlantı yolunu donanımsız sınamak için otomatik testlerde kullanılır.
/// </summary>
public sealed class TcpSimulatorServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<TcpClient> _clients = [];
    private readonly Lock _gate = new();
    private long _bytesFromClients;
    private int _totalAccepted;

    public TcpSimulatorServer(int port = 0)
    {
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoopAsync();
    }

    public int Port { get; }

    /// <summary>İstemcilerin sunucuya gönderdiği toplam bayt. Salt dinleyen bir istemcide 0 kalmalıdır.</summary>
    public long BytesReceivedFromClients => Interlocked.Read(ref _bytesFromClients);

    public int TotalAccepted => Volatile.Read(ref _totalAccepted);

    public int ClientCount
    {
        get
        {
            lock (_gate) return _clients.Count;
        }
    }

    public async Task SendAsync(string text)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(text);
        TcpClient[] targets;
        lock (_gate) targets = [.. _clients];
        foreach (var client in targets)
        {
            await client.GetStream().WriteAsync(bytes).ConfigureAwait(false);
        }
    }

    public Task SendLineAsync(string line) => SendAsync(line + "\r\n");

    /// <summary>Bağlı tüm istemcileri koparır (kablo çekilmesi / reader yeniden başlaması benzetimi).</summary>
    public void DropClients()
    {
        lock (_gate)
        {
            foreach (var client in _clients) client.Close();
            _clients.Clear();
        }
    }

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
                lock (_gate) _clients.Add(client);
                Interlocked.Increment(ref _totalAccepted);
                _ = DrainAsync(client);
            }
        }
        catch (OperationCanceledException)
        {
            // Beklenen: sunucu durdurulurken kabul döngüsü iptal edilir.
        }
        catch (SocketException)
        {
            // Beklenen: sunucu durdurulurken dinleyici soketi kapanır.
        }
        catch (ObjectDisposedException)
        {
            // Beklenen: sunucu durdurulurken dinleyici bırakılır.
        }
    }

    private async Task DrainAsync(TcpClient client)
    {
        var buffer = new byte[256];
        try
        {
            while (true)
            {
                int n = await client.GetStream().ReadAsync(buffer, _cts.Token).ConfigureAwait(false);
                if (n == 0) break;
                Interlocked.Add(ref _bytesFromClients, n);
            }
        }
        catch (Exception)
        {
            // Bağlantı kapandı.
        }
        lock (_gate) _clients.Remove(client);
    }

    public ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener.Stop();
        DropClients();
        _cts.Dispose();
        return ValueTask.CompletedTask;
    }
}
