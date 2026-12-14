using Timing.App.Tracking;
using Timing.Racing;

namespace Timing.App.Processing;

/// <summary>Revizyon 90: inceleme gerektiren sporcu (kesin geçersiz ya da şüpheli derece / geçiş). Otomatik DQ DEĞİLDİR.</summary>
public sealed record DegreeReviewItem(int AthleteId, string Bib, int RaceId, AthleteStatus Status, IReadOnlyList<CrossingIssue> Issues)
{
    public bool Invalid => Issues.Any(i => i.Invalid);
    public string Text => string.Join(" · ", Issues.Select(i => i.Text));
}

/// <summary>Revizyon 90: yarışın derece incelemesi — mesafe başına hız sınırı ve sorunlu sporcular.</summary>
public sealed class DegreeReviewResult
{
    public required IReadOnlyDictionary<int, SpeedModel> Models { get; init; }
    /// <summary>Metresi şüpheli etaplar (mesafe adı, önceki nokta → nokta, medyan hız km/sa): sporcuların çoğu bu etapta olanaksız hızlı görünüyor.</summary>
    public required IReadOnlyList<(int RaceId, string From, string To)> MetreSuspects { get; init; }
    public required IReadOnlyDictionary<int, DegreeReviewItem> ByAthlete { get; init; }
    /// <summary>Motorun finiş saymadığı (sporcu sonra yarışa devam ettiği için kesin geçersiz) finish okuması olan sporcular.</summary>
    public required IReadOnlyList<(int AthleteId, string Bib, int Reads)> ContradictedFinishes { get; init; }
    public IEnumerable<DegreeReviewItem> Items => ByAthlete.Values.OrderBy(i => i.RaceId).ThenBy(i => i.Bib, StringComparer.Ordinal);
}

/// <summary>
/// Revizyon 90: ORTAK derece incelemesi — motor sonuçlarını sporcunun kendi parkuru ve resmi metreleriyle (<see cref="TrackingRaceData"/>
/// ile aynı nokta / metre kuralı) <see cref="CrossingValidity"/>'ye verir. YBT Kontrol, YBT Asistan denetimi ve Parkur Takibi bunu kullanır;
/// ayrı / tutarsız kural yazılmaz. Yalnızca OKUR.
/// </summary>
public static class DegreeReview
{
    /// <summary>Sporcunun yuvaları (motor yuva sırası): rol, resmi metre, zaman, gerçek okuma mı (elle / düzeltilmiş değil).</summary>
    public static CrossingSlot[] SlotsOf(AthleteResult r, IReadOnlyList<TrackPoint> points)
    {
        var times = r.CourseTimes;
        var manual = r.CourseManual;
        var list = new CrossingSlot[points.Count];
        for (int i = 0; i < points.Count; i++)
        {
            var p = points[i];
            DateTime? t = times is not null && i < times.Length ? times[i] : null;
            bool real = t is not null && !(manual is not null && i < manual.Length && manual[i]);
            list[i] = new CrossingSlot(p.Name, p.Role, p.Meters, t, real);
        }
        return list;
    }

    public static DegreeReviewResult Run(EventRuntime rt)
    {
        var engine = rt.Engine;
        var points = engine.Races.ToDictionary(r => r.Id, r => (IReadOnlyList<TrackPoint>)TrackingRaceData.PointsOf(rt, r));
        var rows = new List<(Athlete A, AthleteResult R, CrossingSlot[] Slots, DateTime? Start)>();
        foreach (var a in engine.Athletes)
        {
            if (a.RaceId == Race.Unassigned || a.IsUnregistered || !points.TryGetValue(a.RaceId, out var pts) || engine.GetResult(a.Id) is not { } r) continue;
            rows.Add((a, r, SlotsOf(r, pts), engine.GetOfficialStart(a.Id)));
        }
        var models = new Dictionary<int, SpeedModel>();
        var metre = new List<(int, string, string)>();
        foreach (var g in rows.GroupBy(x => x.A.RaceId))
        {
            var m = CrossingValidity.BuildModel(g.Select(x => (IReadOnlyList<CrossingValidity.Segment>)[.. CrossingValidity.Segments(x.Start, x.Slots)]));
            models[g.Key] = m;
            var pts = points[g.Key];
            foreach (var (f, t) in m.MetreSuspects.OrderBy(x => x.From)) metre.Add((g.Key, pts[f].Name, pts[t].Name));
        }
        var by = new Dictionary<int, DegreeReviewItem>();
        var contradicted = new List<(int, string, int)>();
        foreach (var (a, r, slots, start) in rows)
        {
            if (r.ContradictedFinishReads > 0) contradicted.Add((a.Id, a.Bib, r.ContradictedFinishReads));
            var issues = CrossingValidity.Check(start, r.GunTime, r.MatTime, slots, models.GetValueOrDefault(a.RaceId));
            if (issues.Count > 0) by[a.Id] = new DegreeReviewItem(a.Id, a.Bib, a.RaceId, a.StatusOverride ?? r.Status, issues);
        }
        return new DegreeReviewResult { Models = models, MetreSuspects = metre, ByAthlete = by, ContradictedFinishes = contradicted };
    }
}
