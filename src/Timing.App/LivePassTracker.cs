using Timing.Racing;

namespace Timing.App;

/// <summary>
/// Canlı Geçişler ekranının bir satırı: bir sporcunun bir noktadaki tek bir GEÇİŞİ (tag cooldown ile birleştirilmiş).
/// Aynı geçişe ait tekrar eden ham okumalar yeni satır üretmez; ham okumalar veritabanında aynen durur.
/// </summary>
/// <param name="Seq">Ekrana geliş sırası (büyük = daha yeni).</param>
/// <param name="PassTime">Geçiş zamanı = reader'ın ürettiği ilk görülme zamanı (bilgisayar saati değil).</param>
/// <param name="GunTime">Gun Time (geçiş − resmi start). Resmi start verilmemişse ya da geçiş resmi starttan önceyse boş.</param>
/// <param name="MatTime">Mat Time (geçiş − sporcunun kendi start matı geçişi). Start matı okuması yoksa boş (Revizyon 09).</param>
/// <param name="ChipStartMissing">Start matı okuması yok; bu yüzden Mat Time boş.</param>
/// <param name="IsValidFinish">Sonuç motorunun kabul ettiği finish geçişi (tur sayısı ve zaman kuralları sağlanmış).</param>
/// <param name="Manual">Geçiş manuel zaman girişinden geliyor.</param>
public sealed record LivePass(
    long Seq,
    int AthleteId,
    string Bib,
    string Name,
    string ChipId,
    int RaceId,
    string RaceName,
    string Category,
    int PointId,
    string PointName,
    PointKind PointKind,
    DateTime PassTime,
    TimeSpan? GunTime,
    TimeSpan? MatTime,
    bool IsValidFinish,
    bool Manual,
    bool ChipStartMissing = false);

/// <summary>
/// Sonuç motorundaki geçişleri izler ve YENİ geçişleri <see cref="LivePass"/> olarak verir. Arayüzden bağımsızdır.
///  • Sporcu + nokta başına bilinen geçiş sayısı tutulur; sayı artmadıkça (ör. aynı geçişin tekrar okumaları) satır üretilmez.
///  • Finish satırı yalnızca motorun geçerli saydığı finish için "geçerli finish" olarak işaretlenir.
///  • Start matı okuması yoksa Mat Time boş bırakılır; resmi start yoksa Gun Time boş bırakılır.
/// </summary>
public sealed class LivePassTracker(RaceEngine engine)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<int, Dictionary<int, int>> _known = [];
    private readonly Dictionary<int, DateTime> _finishEmitted = [];
    private long _seq;

    /// <summary>Mevcut tüm geçişleri baştan okur (pencere açılışında). En yeni <paramref name="max"/> geçişi eskiden yeniye döner.</summary>
    public IReadOnlyList<LivePass> Initialize(int max)
    {
        lock (_gate)
        {
            _known.Clear();
            _finishEmitted.Clear();
            var all = new List<(DateTime Time, Func<LivePass> Make)>();
            var context = Context();
            foreach (var a in engine.Athletes)
            {
                var crossings = engine.GetCrossings(a.Id);
                if (crossings.Count == 0) continue;
                var result = engine.GetResult(a.Id);
                var counts = new Dictionary<int, int>();
                foreach (var c in crossings)
                {
                    counts[c.PointId] = counts.GetValueOrDefault(c.PointId) + 1;
                    var crossing = c;
                    all.Add((c.First, () => Make(a, result, crossing, context)));
                }
                _known[a.Id] = counts;
                if (result?.FinishTime is DateTime f) _finishEmitted[a.Id] = f;
            }
            all.Sort((x, y) => x.Time.CompareTo(y.Time));
            return [.. all.Skip(Math.Max(0, all.Count - max)).Select(x => x.Make())];
        }
    }

    /// <summary>Değişen sporcuların yeni geçişlerini (eskiden yeniye) döner.</summary>
    public IReadOnlyList<LivePass> Update(IEnumerable<int> athleteIds)
    {
        lock (_gate)
        {
            var output = new List<LivePass>();
            Ctx? context = null;
            foreach (int id in athleteIds.Distinct())
            {
                var crossings = engine.GetCrossings(id);
                var known = _known.TryGetValue(id, out var k) ? k : _known[id] = [];
                if (crossings.Count == 0)
                {
                    known.Clear();
                    continue;
                }
                var athlete = engine.GetAthlete(id);
                if (athlete is null) continue;
                var result = engine.GetResult(id);
                context ??= Context();

                foreach (var group in crossings.GroupBy(c => c.PointId))
                {
                    var list = group.OrderBy(c => c.First).ToList();
                    int before = known.GetValueOrDefault(group.Key);
                    if (list.Count > before)
                    {
                        // Yeni geçiş(ler): en geç zamanlı olanlar yenidir.
                        foreach (var c in list.Skip(before))
                        {
                            var pass = Make(athlete, result, c, context);
                            output.Add(pass);
                            if (pass.IsValidFinish) _finishEmitted[id] = c.First;
                        }
                    }
                    known[group.Key] = list.Count; // Azalabilir de (ör. cooldown değişince birleşme).
                }

                // Geçiş sayısı değişmeden geçerli hale gelen finish (ör. gun sonradan verildi): bir kez finish satırı olarak gösterilir.
                if (result?.FinishTime is DateTime f && (!_finishEmitted.TryGetValue(id, out var emitted) || emitted != f))
                {
                    var c = crossings.FirstOrDefault(x => x.First == f && context.Kinds.GetValueOrDefault(x.PointId) == PointKind.Finish);
                    if (c is not null)
                    {
                        output.Add(Make(athlete, result, c, context));
                        _finishEmitted[id] = f;
                    }
                }
            }
            output.Sort((x, y) => x.PassTime != y.PassTime ? x.PassTime.CompareTo(y.PassTime) : x.Seq.CompareTo(y.Seq));
            return output;
        }
    }

    private sealed record Ctx(Dictionary<int, Race> Races, Dictionary<int, TimingPoint> Points, Dictionary<int, PointKind> Kinds);

    private Ctx Context()
    {
        var points = engine.Points.ToDictionary(p => p.Id);
        return new Ctx(engine.Races.ToDictionary(r => r.Id), points, points.ToDictionary(p => p.Key, p => p.Value.Kind));
    }

    private LivePass Make(Athlete a, AthleteResult? result, CrossingInfo c, Ctx ctx)
    {
        var race = ctx.Races.GetValueOrDefault(a.RaceId);
        var point = ctx.Points.GetValueOrDefault(c.PointId);
        var kind = point?.Kind ?? PointKind.Checkpoint;
        bool validFinish = kind == PointKind.Finish && result?.FinishTime is DateTime f && f == c.First
                           && result.Status == AthleteStatus.Finished;
        TimeSpan? gun = null, mat = null;
        bool startMissing = false;
        if (validFinish)
        {
            // Finish satırı sonuç motorundan aynen alınır (ana tablo ile aynı değer).
            gun = result!.GunTime;
            mat = result.MatTime;
            startMissing = result.ChipStartMissing;
        }
        else if (kind != PointKind.Start && engine.GetOfficialStart(a.Id) is DateTime g && c.First >= g)
        {
            gun = c.First - g;
            if (engine.GetChipStart(a.Id) is DateTime cs)
            {
                if (c.First >= cs) mat = c.First - cs;
            }
            else
            {
                startMissing = true; // Revizyon 09: start matı yoksa Mat Time boş (Gun Time'a eşitlenmez)
            }
        }
        string category = string.Join(" ", new[] { a.Gender, a.AgeCategory }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return new LivePass(Interlocked.Increment(ref _seq), a.Id, a.Bib, a.DisplayName, a.ChipId, a.RaceId, a.IsUnregistered ? "" : race?.Name ?? "",
            category, c.PointId, point?.Name ?? "?", kind, c.First, gun, mat, validFinish, c.Manual, startMissing);
    }
}
