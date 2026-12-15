using System.Diagnostics;

namespace Timing.Reader;

/// <summary>
/// Bir veri kaynağına bağlanır, satırları okur ve bağlantı koparsa (isteniyorsa) yeniden bağlanır.
/// Olaylar arka plan iş parçacığında tetiklenir; dinleyiciler hızlı dönmelidir.
/// </summary>
public sealed class ReaderSession(Func<ILineTransport> transportFactory, ReaderSessionOptions? options = null)
{
    private readonly ReaderSessionOptions _options = options ?? new ReaderSessionOptions();
    private readonly Lock _gate = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public event Action<ConnectionStatus>? StatusChanged;
    public event Action<ReceivedLine>? LineReceived;
    public event Action<string>? ErrorOccurred;

    public ConnectionState State { get; private set; } = ConnectionState.Disconnected;

    public bool IsRunning
    {
        get
        {
            lock (_gate) return _loop is { IsCompleted: false };
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_loop is { IsCompleted: false })
            {
                throw new InvalidOperationException("Oturum zaten çalışıyor.");
            }
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _loop = Task.Run(() => RunAsync(ct));
        }
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? cts;
        Task? loop;
        lock (_gate)
        {
            cts = _cts;
            loop = _loop;
            _cts = null;
            _loop = null;
        }
        if (cts is null || loop is null) return;

        cts.Cancel();
        try
        {
            await loop.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Beklenen: oturum durdurulurken okuma döngüsü iptal edilir.
        }
        cts.Dispose();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        int attempt = 0;
        while (!ct.IsCancellationRequested)
        {
            ILineTransport transport = transportFactory();
            try
            {
                SetStatus(attempt == 0 ? ConnectionState.Connecting : ConnectionState.Reconnecting, transport.Source, attempt, null);
                await transport.ConnectAsync(ct).ConfigureAwait(false);

                var sessionId = Guid.NewGuid();
                attempt = 0;
                SetStatus(ConnectionState.Connected, transport.Source, 0, null);

                while (true)
                {
                    var lines = await transport.ReadLinesAsync(ct).ConfigureAwait(false);
                    if (lines is null)
                    {
                        throw new PeerClosedException();
                    }
                    var nowUtc = DateTime.UtcNow;
                    long ticks = Stopwatch.GetTimestamp();
                    foreach (string raw in lines)
                    {
                        RaiseLine(new ReceivedLine(raw, nowUtc, ticks, sessionId, transport.DataClass, transport.Source));
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Revizyon 102: kopmanın türü (reader kapattı / sıfırladı / ağ sessiz / yerel) açıkça yazılır.
                RaiseError($"{transport.Source}: {(ex is IOException or System.Net.Sockets.SocketException ? ReaderLinkPolicy.Describe(ex) : ex.Message)}");
            }
            finally
            {
                await transport.DisposeAsync().ConfigureAwait(false);
            }

            if (!_options.AutoReconnect)
            {
                break;
            }

            attempt++;
            var delay = _options.Backoff.Count == 0
                ? TimeSpan.FromSeconds(1)
                : _options.Backoff[Math.Min(attempt - 1, _options.Backoff.Count - 1)];
            SetStatus(ConnectionState.Reconnecting, null, attempt, delay);
            try
            {
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
        SetStatus(ConnectionState.Disconnected, null, 0, null);
    }

    private void SetStatus(ConnectionState state, string? detail, int attempt, TimeSpan? retryIn)
    {
        State = state;
        try
        {
            StatusChanged?.Invoke(new ConnectionStatus(state, detail, attempt, retryIn));
        }
        catch (Exception ex)
        {
            RaiseError($"Durum dinleyicisinde hata: {ex.Message}");
        }
    }

    private void RaiseLine(ReceivedLine line)
    {
        try
        {
            LineReceived?.Invoke(line);
        }
        catch (Exception ex)
        {
            RaiseError($"Satır dinleyicisinde hata: {ex.Message}");
        }
    }

    private void RaiseError(string message)
    {
        try
        {
            ErrorOccurred?.Invoke(message);
        }
        catch
        {
            // Hata dinleyicisinin hatası okuma döngüsünü durdurmamalı.
        }
    }
}
