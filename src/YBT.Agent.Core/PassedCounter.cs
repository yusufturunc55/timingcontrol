using System.Globalization;
using Ybt.Agent.Core.Pairing;

namespace Ybt.Agent.Core;

/// <summary>Revizyon 103: sayım için yerel chip okuması (Agent'ın yerel numarası, chip, reader'ın orijinal zamanı, alındığı andaki nokta ve deneme imzası).</summary>
public sealed record PassedRead(long Id, string Chip, string ReaderTime, string PointUid, string Attempt);

/// <summary>Revizyon 103: mesafe + nokta yuvası (rol) başına yerel sayım. <paramref name="Count"/> null = sayılamadı (<paramref name="Problem"/>).</summary>
/// <param name="Started">Mesafenin (ya da grubunun) resmi startı biliniyor mu.</param>
public sealed record LocalPassedItem(string DistanceUid, string Distance, string PointUid, string Point, string Role, int Attempt, int? Count, bool Started, string? Problem);

/// <param name="Total">Mesafe başına birincil yuvanın (FINISH &gt; ara nokta &gt; START) sayısının toplamı; sayılabilen yuvası olmayan mesafe katılmaz.</param>
/// <param name="NotStarted">Resmi startı henüz bilinmeyen mesafeler (sporcuları sayılmaz; start gelince yerel okumalardan sayılır).</param>
/// <param name="Uncountable">Sayılamayan yuva sayısı (ör. ortak halıda Min Lap tanımsız → FINISH).</param>
public sealed record LocalPassedResult(int Total, IReadOnlyList<LocalPassedItem> Items, IReadOnlyList<string> NotStarted, int Uncountable, long LastReadId, int Athletes);

/// <summary>
/// Revizyon 103: saha bilgisayarının "GEÇEN SPORCU" sayacı — Agent'ın KENDİ yerel chip okumalarından, merkezden gelen sporcu ↔ chip listesiyle.
/// Sonuç motoru DEĞİLDİR (derece / süre hesaplamaz); yalnızca "bu kayıtlı sporcu, mesafesi başladıktan sonra bu noktadan geçti mi" sorusunu yanıtlar.
/// <list type="bullet">
/// <item>Sporcu tekil sayılır: aynı sporcunun halıya defalarca basması, aynı noktadaki birden çok reader ya da birden çok chip'i sayıyı ARTIRMAZ.</item>
/// <item>Listede olmayan chip sayılmaz. Mesafesi bu bilgisayarın noktasından geçmeyen sporcu sayılmaz.</item>
/// <item>Resmi start: sporcunun grubunun startı varsa o, yoksa mesafenin startı. Start yoksa sayılmaz (start gelince okumalardan yeniden sayılır).</item>
/// <item>START / ara nokta: reader zamanı ≥ resmi start − 2 sn. FINISH: Min Lap tanımlıysa ≥ start + Min Lap, değilse ≥ start − 2 sn.</item>
/// <item>Ortak Start / Finish halısı (aynı nokta iki rolde): START = [start − 2 sn, start + Min Lap), FINISH = ≥ start + Min Lap; Min Lap 0 ise FINISH sayılamaz.</item>
/// <item>Yalnızca mesafenin güncel yarış denemesindeki okumalar (Yarışı Sıfırla öncesi okumalar yeni denemeye karışmaz).</item>
/// </list>
/// Okumalar yalnızca eklenir; sayaç da yalnızca artar (aynı girdilerle). Girdiler (görev / liste / start) değişince sayaç yeniden kurulur ve bütün
/// yerel okumalar baştan taranır — böylece yeniden başlatmada ve internet yokken de aynı sonuç verir.
/// </summary>
public sealed class PassedCounter
{
    /// <summary>Resmi starttan önce kabul edilen pay (YBT motorunun start penceresi kuralıyla aynı: −2 sn).</summary>
    public static readonly TimeSpan StartTolerance = TimeSpan.FromSeconds(2);

    private static readonly string[] TimeFormats = ["yyyy-MM-dd HH:mm:ss.fff", "yyyy-MM-ddTHH:mm:ss.fff", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss"];

    private sealed record Athlete(string Key, DateTime? Start);

    private sealed class Slot(TaskDistance d, TaskPoint p, string role, bool sharedSplit, string? problem)
    {
        public TaskDistance Distance { get; } = d;
        public TaskPoint Point { get; } = p;
        public string Role { get; } = role;
        public string? Problem { get; } = problem;
        /// <summary>Ortak halıda START ile FINISH ayrımı var mı (Min Lap tanımlı).</summary>
        public bool SharedSplit { get; } = sharedSplit;
        public HashSet<string> Passed { get; } = new(StringComparer.Ordinal);
    }

    private readonly Dictionary<string, List<Slot>> _slotsByPoint = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Slot> _slots = [];
    private readonly Dictionary<string, List<(TaskDistance Distance, Athlete Athlete)>> _byChip = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<TaskDistance> _distances;
    private readonly int _athletes;

    public PassedCounter(IReadOnlyList<TaskDistance> distances, IReadOnlyList<ChipMapAthlete> athletes)
    {
        _distances = [.. distances];
        var byUid = _distances.ToDictionary(d => d.Uid, StringComparer.OrdinalIgnoreCase);
        foreach (var d in _distances)
        {
            var points = d.Points ?? [];
            foreach (var g in points.GroupBy(p => p.Uid, StringComparer.OrdinalIgnoreCase))
            {
                var roles = g.Select(p => p.Role).Distinct(StringComparer.Ordinal).ToList();
                bool shared = roles.Contains("start") && roles.Contains("finish");
                foreach (var p in g.DistinctBy(p => p.Role))
                {
                    string role = p.Role is "start" or "finish" ? p.Role : "checkpoint";
                    string? problem = shared && role == "finish" && d.MinLapSeconds <= 0
                        ? "Ortak Start / Finish halısında En Kısa Geçerli Derece (Min Lap) tanımsız: START ile FINISH geçişi ayrılamıyor."
                        : null;
                    var slot = new Slot(d, p, role, shared && d.MinLapSeconds > 0, problem);
                    _slots.Add(slot);
                    if (!_slotsByPoint.TryGetValue(p.Uid, out var list)) _slotsByPoint[p.Uid] = list = [];
                    list.Add(slot);
                }
            }
        }
        foreach (var a in athletes)
        {
            if (!byUid.TryGetValue(a.DistanceUid, out var d)) continue;
            var athlete = new Athlete(a.Key, StartOf(d, a.Group));
            _athletes++;
            foreach (string chip in a.Chips.Select(c => c.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!_byChip.TryGetValue(chip, out var owners)) _byChip[chip] = owners = [];
                owners.Add((d, athlete));
            }
        }
    }

    /// <summary>En son işlenen yerel okuma numarası (sonraki tarama bundan sonrasını ister).</summary>
    public long LastReadId { get; private set; }

    /// <summary>Okumaları işler (yerel numara sırasıyla). Bir okuma yalnızca sayıyı artırabilir; aynı sporcu ikinci kez sayılmaz.</summary>
    public void Add(IEnumerable<PassedRead> reads)
    {
        foreach (var r in reads)
        {
            if (r.Id > LastReadId) LastReadId = r.Id;
            if (!_slotsByPoint.TryGetValue(r.PointUid, out var slots)) continue;   // bu görevin noktası değil
            if (!_byChip.TryGetValue(r.Chip.Trim(), out var owners)) continue;    // listede olmayan chip
            if (!TryTime(r.ReaderTime, out var time)) continue;
            foreach (var slot in slots)
            {
                if (slot.Problem is not null) continue;
                foreach (var (d, athlete) in owners)
                {
                    if (!ReferenceEquals(d, slot.Distance) || athlete.Start is not { } start) continue;
                    if (AttemptOf(r.Attempt, d.Name) != Math.Max(1, d.Attempt)) continue;
                    if (Qualifies(slot, start, time)) slot.Passed.Add(athlete.Key);
                }
            }
        }
    }

    private static bool Qualifies(Slot slot, DateTime start, DateTime time)
    {
        var minLap = TimeSpan.FromSeconds(Math.Max(0, slot.Distance.MinLapSeconds));
        if (time < start - StartTolerance) return false;
        return slot.Role switch
        {
            "start" => !slot.SharedSplit || time < start + minLap,
            "finish" => minLap <= TimeSpan.Zero || time >= start + minLap,
            _ => true,
        };
    }

    public LocalPassedResult Result()
    {
        var items = new List<LocalPassedItem>();
        var notStarted = new List<string>();
        int total = 0, uncountable = 0;
        foreach (var d in _distances)
        {
            bool started = d.OfficialStart is { Length: > 0 } || (d.GroupStarts?.Count ?? 0) > 0;
            if (!started) notStarted.Add(d.Name);
            var mine = _slots.Where(s => ReferenceEquals(s.Distance, d)).ToList();
            foreach (var s in mine)
            {
                if (s.Problem is not null) uncountable++;
                items.Add(new LocalPassedItem(d.Uid, d.Name, s.Point.Uid, s.Point.Name ?? "", s.Role, Math.Max(1, d.Attempt), s.Problem is null ? s.Passed.Count : null, started, s.Problem));
            }
            var primary = mine.Where(s => s.Problem is null).OrderBy(s => s.Role switch { "finish" => 0, "checkpoint" => 1, _ => 2 }).FirstOrDefault();
            if (primary is not null) total += primary.Passed.Count;
        }
        return new LocalPassedResult(total, items, notStarted, uncountable, LastReadId, _athletes);
    }

    /// <summary>Sporcunun resmi startı: grubunun startı varsa o, yoksa mesafenin startı (ikisi de yoksa null).</summary>
    private static DateTime? StartOf(TaskDistance d, string? group)
    {
        if (group is { Length: > 0 } && d.GroupStarts?.FirstOrDefault(g => string.Equals(g.Name, group, StringComparison.Ordinal)) is { } gs && TryTime(gs.Start, out var g0))
            return g0;
        return d.OfficialStart is { } s && TryTime(s, out var t) ? t : null;
    }

    /// <summary>Okumanın deneme imzasındaki ("10K:2;42K:1") mesafe denemesi; imza yoksa / mesafe yazılı değilse ilk deneme (1).</summary>
    internal static int AttemptOf(string signature, string distance)
    {
        foreach (string part in (signature ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int i = part.LastIndexOf(':');
            if (i > 0 && part[..i] == distance && int.TryParse(part[(i + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return Math.Max(1, n);
        }
        return 1;
    }

    internal static bool TryTime(string? text, out DateTime time) =>
        DateTime.TryParseExact((text ?? "").Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
}
