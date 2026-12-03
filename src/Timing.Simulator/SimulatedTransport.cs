using Timing.Protocol;
using Timing.Reader;

namespace Timing.Simulator;

public sealed class SimulatorOptions
{
    /// <summary>Havuzdaki sahte chip sayısı.</summary>
    public int TagCount { get; init; } = 30;
    public int MinDelayMs { get; init; } = 150;
    public int MaxDelayMs { get; init; } = 1200;
    public byte ReaderId { get; init; } = 0;
    /// <summary>Her N satırda bir bilerek LRC'si bozuk satır üretir (0 = üretme). Hata gösterimini denemek içindir.</summary>
    public int BadLrcEvery { get; init; } = 0;
    public int? Seed { get; init; }
    /// <summary>Simüle edilen reader saati. Varsayılan: bilgisayarın yerel saati.</summary>
    public Func<DateTime> Clock { get; init; } = () => DateTime.Now;
}

/// <summary>
/// Ağ kullanmadan, bellek içinde belgelenen biçimde chip satırları üreten sahte reader.
/// Ürettiği her şey <see cref="DataClass.Sim"/> sınıfındadır.
/// </summary>
public sealed class SimulatedTransport : ILineTransport
{
    private readonly SimulatorOptions _options;
    private readonly Random _random;
    private readonly string[] _tags;
    private long _lineCount;

    public SimulatedTransport(SimulatorOptions? options = null)
    {
        _options = options ?? new SimulatorOptions();
        _random = _options.Seed is int seed ? new Random(seed) : new Random();
        // Chip havuzu her bağlantıda aynı olsun diye sabit tohumla üretilir.
        var pool = new Random(20261202);
        _tags = Enumerable.Range(0, Math.Max(1, _options.TagCount))
            .Select(_ => $"058001{pool.Next(0, 0x1000000):x6}")
            .ToArray();
    }

    public DataClass DataClass => DataClass.Sim;

    public string Source => "simülatör";

    public Task ConnectAsync(CancellationToken ct) => Task.Delay(150, ct);

    public async ValueTask<IReadOnlyList<string>?> ReadLinesAsync(CancellationToken ct)
    {
        int delay = _random.Next(_options.MinDelayMs, Math.Max(_options.MinDelayMs + 1, _options.MaxDelayMs + 1));
        await Task.Delay(delay, ct).ConfigureAwait(false);

        string tag = _tags[_random.Next(_tags.Length)];
        string line = IpicoLineBuilder.BuildTagLine(
            _options.ReaderId, tag, (byte)_random.Next(0, 4), (byte)_random.Next(1, 4), _options.Clock());

        _lineCount++;
        if (_options.BadLrcEvery > 0 && _lineCount % _options.BadLrcEvery == 0)
        {
            // Son karakteri değiştirerek sağlama toplamını bilerek boz.
            char last = line[^1];
            line = line[..^1] + (last == '0' ? '1' : '0');
        }
        return [line];
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
