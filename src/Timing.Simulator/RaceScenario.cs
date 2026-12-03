using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;

namespace Timing.Simulator;

/// <summary>Hızlandırılabilir simülasyon saati. Simülasyon yarışlarında "şimdi" bu saattir.</summary>
public sealed class SimClock(double speed)
{
    private readonly DateTime _anchorReal = DateTime.Now;
    private readonly long _anchorTicks = System.Diagnostics.Stopwatch.GetTimestamp();

    public double Speed { get; } = speed;

    public DateTime Now =>
        _anchorReal + TimeSpan.FromSeconds(System.Diagnostics.Stopwatch.GetElapsedTime(_anchorTicks).TotalSeconds * Speed);
}

/// <summary>
/// Sahte bir yarışın akışı: her sporcu için tempo, start gecikmesi ve yarışı bırakma durumu sporcu
/// numarasından türetilir; böylece aynı sporcu tüm noktalarda tutarlı zamanlarda geçer.
/// </summary>
public static class RaceScenario
{
    /// <summary>Sporcunun start (gun) anından itibaren verilen noktaya varış süresi. Noktadan geçmiyorsa null.</summary>
    public static TimeSpan? PassOffset(Athlete athlete, Race race, TimingPoint point, int seed)
    {
        if (race.DistanceM <= 0) return null;
        var rng = new Random(unchecked(athlete.Id * 7919 + seed * 104729));
        bool dns = rng.NextDouble() < 0.03;
        bool dnf = rng.NextDouble() < 0.02;
        double dnfFraction = 0.2 + rng.NextDouble() * 0.7;
        double gauss = Math.Sqrt(-2.0 * Math.Log(1.0 - rng.NextDouble())) * Math.Cos(2.0 * Math.PI * rng.NextDouble());
        double startDelay;
        double paceSecPerKm;
        if (race.Name.Contains("Elit", StringComparison.OrdinalIgnoreCase))
        {
            paceSecPerKm = 178 + rng.NextDouble() * 22;
            startDelay = rng.NextDouble() * 3;
            dns = false;
        }
        else if (race.Name.Contains("Wheel", StringComparison.OrdinalIgnoreCase) || race.Name.Contains("Tekerlek", StringComparison.OrdinalIgnoreCase))
        {
            paceSecPerKm = 130 + rng.NextDouble() * 70;
            startDelay = rng.NextDouble() * 5;
        }
        else
        {
            paceSecPerKm = Math.Clamp(345 + gauss * 60, 205, 620);
            startDelay = 2 + rng.NextDouble() * 300;
        }
        if (dns) return null;

        double distance = point.Kind switch
        {
            PointKind.Start => 0,
            PointKind.Finish => race.DistanceM,
            _ => point.DistanceM,
        };
        if (point.Kind == PointKind.Checkpoint && distance >= race.DistanceM) return null;
        double fraction = distance / race.DistanceM;
        if (dnf && fraction > dnfFraction) return null;

        // Yarış ilerledikçe hafif yavaşlama.
        double seconds = startDelay + paceSecPerKm * (distance / 1000.0) * (1 + 0.08 * fraction);
        return TimeSpan.FromSeconds(seconds);
    }
}

/// <summary>
/// Simülasyon yarışındaki bir reader. Start verilen mesafelerdeki sporcuların bu noktadan geçişlerini,
/// simülasyon saati ilerledikçe belgelenen IPICO satır biçiminde üretir. Ağ kullanmaz; veri sınıfı her zaman SİMÜLASYON'dur.
/// </summary>
public sealed class ScenarioTransport(
    string name,
    TimingPoint point,
    Func<IReadOnlyList<Race>> races,
    Func<IReadOnlyList<Athlete>> athletes,
    Func<DateTime> clock,
    int seed,
    int readerSalt) : ILineTransport
{
    private readonly record struct Pass(long OffsetTicks, string Tag);

    private readonly Dictionary<int, Pass[]> _byRace = [];
    private readonly Dictionary<int, int> _position = [];
    private readonly Dictionary<int, DateTime> _seenGun = [];
    private readonly Random _random = new(unchecked(seed * 31 + readerSalt));
    private DateTime _connectedAt;

    public DataClass DataClass => DataClass.Sim;

    public string Source { get; } = name;

    public async Task ConnectAsync(CancellationToken ct)
    {
        await Task.Delay(100, ct).ConfigureAwait(false);
        var raceList = races().ToDictionary(r => r.Id);
        var groups = new Dictionary<int, List<Pass>>();
        foreach (var a in athletes())
        {
            if (a.ChipId.Length != 12 || !raceList.TryGetValue(a.RaceId, out var race)) continue;
            if (RaceScenario.PassOffset(a, race, point, seed) is not TimeSpan offset) continue;
            if (!groups.TryGetValue(a.RaceId, out var list)) groups[a.RaceId] = list = [];
            list.Add(new Pass(offset.Ticks, a.ChipId));
        }
        foreach (var (raceId, list) in groups)
        {
            list.Sort((x, y) => x.OffsetTicks.CompareTo(y.OffsetTicks));
            _byRace[raceId] = [.. list];
        }
        _connectedAt = clock();
    }

    private volatile bool _faultRequested;
    private int _unknownRequested;

    /// <summary>Senaryo: bağlantı kesintisi. Bir sonraki okumada bağlantı kopmuş gibi hata verir; oturum yeniden bağlanır.</summary>
    public void RequestFault() => _faultRequested = true;

    /// <summary>Senaryo: hiçbir sporcuya kayıtlı olmayan chip'lerden okuma üretir.</summary>
    public void RequestUnknownChips(int count) => Interlocked.Add(ref _unknownRequested, Math.Max(0, count));

    public async ValueTask<IReadOnlyList<string>?> ReadLinesAsync(CancellationToken ct)
    {
        var lines = new List<string>();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (_faultRequested)
            {
                _faultRequested = false;
                throw new IOException("Simüle edilen bağlantı kesintisi.");
            }
            var now = clock();
            int unknown = Interlocked.Exchange(ref _unknownRequested, 0);
            for (int u = 0; u < unknown; u++)
            {
                // "058ffff" ile başlayan chip'ler örnek sporcu havuzunda yoktur.
                string chip = $"058ffff{_random.Next(0, 0x100000):x5}";
                lines.Add(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, now.AddMilliseconds(u * 150)));
                lines.Add(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, now.AddMilliseconds(u * 150 + 300)));
            }
            foreach (var race in races())
            {
                if (race.GunTime is not DateTime gun || !_byRace.TryGetValue(race.Id, out var passes)) continue;

                if (!_seenGun.TryGetValue(race.Id, out var known) || known != gun)
                {
                    // Start yeni verildi ya da değişti: reader bağlanmadan önceki geçişleri atla (o sırada cihaz dinlemiyordu).
                    _seenGun[race.Id] = gun;
                    long skipBefore = (_connectedAt - gun).Ticks;
                    int start = 0;
                    while (start < passes.Length && passes[start].OffsetTicks < skipBefore) start++;
                    _position[race.Id] = start;
                }

                int i = _position[race.Id];
                while (i < passes.Length && lines.Count < 4000 && gun.AddTicks(passes[i].OffsetTicks) <= now)
                {
                    var t = gun.AddTicks(passes[i].OffsetTicks).AddMilliseconds(readerSalt * 180 + _random.Next(0, 60));
                    int reads = 2 + _random.Next(0, 2);
                    for (int k = 0; k < reads; k++)
                    {
                        lines.Add(IpicoLineBuilder.BuildTagLine(0, passes[i].Tag, (byte)_random.Next(0, 4), (byte)_random.Next(1, 4), t));
                        t = t.AddMilliseconds(120 + _random.Next(0, 260));
                    }
                    i++;
                }
                _position[race.Id] = i;
            }
            if (lines.Count > 0) return lines;
            await Task.Delay(40, ct).ConfigureAwait(false);
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
