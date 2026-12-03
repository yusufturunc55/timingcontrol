using Timing.Protocol;

namespace Timing.Reader;

public enum ConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Reconnecting,
}

/// <summary>
/// Satır tabanlı, <b>yalnızca okuyan</b> veri kaynağı. Arayüzde bilinçli olarak yazma metodu yoktur:
/// bu sürüm reader'a hiçbir bayt göndermez.
/// </summary>
public interface ILineTransport : IAsyncDisposable
{
    /// <summary>Kaynağın veri sınıfı. Taşıyıcının türü belirler; dışarıdan seçilemez.</summary>
    DataClass DataClass { get; }

    /// <summary>Kaynağın okunabilir adı (ör. "172.29.7.7:10000").</summary>
    string Source { get; }

    Task ConnectAsync(CancellationToken ct);

    /// <summary>En az bir tam satır gelene kadar bekler. Karşı taraf bağlantıyı kapattıysa null döner.</summary>
    ValueTask<IReadOnlyList<string>?> ReadLinesAsync(CancellationToken ct);
}

/// <param name="Raw">Satırın alındığı hali (satır sonu karakterleri hariç).</param>
/// <param name="PcReceivedUtc">Satırın bu bilgisayara ulaştığı an (UTC). Reader zamanı değildir.</param>
/// <param name="MonotonicTicks">Saat ayarından etkilenmeyen sayaç (Stopwatch.GetTimestamp).</param>
/// <param name="SessionId">Bağlantı oturumu. Her yeniden bağlanmada yenilenir.</param>
public sealed record ReceivedLine(
    string Raw,
    DateTime PcReceivedUtc,
    long MonotonicTicks,
    Guid SessionId,
    DataClass DataClass,
    string Source);

/// <param name="Attempt">Yeniden bağlanma denemesi sayısı (ilk bağlantıda 0).</param>
/// <param name="RetryIn">Bir sonraki denemeye kalan süre (yalnızca beklerken dolu).</param>
public sealed record ConnectionStatus(ConnectionState State, string? Detail, int Attempt, TimeSpan? RetryIn);

public sealed class ReaderSessionOptions
{
    public bool AutoReconnect { get; init; } = true;

    /// <summary>Yeniden bağlanma bekleme süreleri. Liste bitince son değer tekrarlanır.</summary>
    public IReadOnlyList<TimeSpan> Backoff { get; init; } =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10),
    ];
}
