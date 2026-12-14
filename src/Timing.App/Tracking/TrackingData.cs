using Timing.App.Manual;
using Timing.Racing;
using Timing.Reader;

namespace Timing.App.Tracking;

/// <summary>Revizyon 83: parkurdaki bir kontrol noktası (resmi metre değeri; START = 0, FINISH = mesafe uzunluğu).</summary>
public sealed record TrackPoint(int Index, int PointId, string Name, PointKind Role, double Meters);

/// <summary>Revizyon 83: sporcunun GERÇEK geçişi (reader okuması; elle girilen / tahmini / düzeltilmiş geçiş DEĞİL).</summary>
public sealed record TrackPass(int Slot, double Meters, DateTime Time);

/// <summary>Revizyon 83: takip için sporcu bilgisi. <see cref="Out"/> = DNS / DNF / DQ (lider takibine girmez).</summary>
public sealed record TrackAthlete(int Id, string Bib, string Name, string Country, GenderClass Gender, int RaceId, int GroupId,
    DateTime? OfficialStart, IReadOnlyList<TrackPass> Passes, bool Out, string OutText, DateTime? FinishTime, string Review = "")
{
    /// <summary>Revizyon 90: derece / geçiş incelemesi gerekiyor (<see cref="Processing.DegreeReview"/>); şüpheli geçişler <see cref="Passes"/>'te YOK.</summary>
    public bool UnderReview => Review.Length > 0;

    /// <summary>Gerçek FINISH kaydı var mı (yalnızca reader geçişi; tahmini süre dolması FINISH DEĞİLDİR).</summary>
    public bool Finished => FinishTime is not null;
}

/// <summary>Revizyon 83: takip edilen mesafe (resmi uzunluk, tur sayısı, parkur noktaları).</summary>
public sealed record TrackRace(int Id, string Name, double Meters, int Laps, DateTime? GunTime, IReadOnlyList<TrackPoint> Points)
{
    public double LapMeters => Laps > 1 ? Meters / Laps : Meters;
}

/// <summary>
/// Revizyon 83: Parkur Takibi'nin girdisi — bir yarışın mesafeleri ve sporcuların YALNIZCA GERÇEK geçişleri. Değişmez anlık görüntüdür;
/// motor / veritabanı her saniye sorgulanmaz (sonuç değişince yeniden kurulur). <see cref="Cutoff"/> doluysa (geçmiş yarış oynatma) bu andan
/// SONRAKİ hiçbir geçiş ve FINISH görüntüde YOKTUR — model gelecekteki veriyi göremez.
/// </summary>
public sealed class TrackingRaceData
{
    public required string EventName { get; init; }
    public required IReadOnlyList<TrackRace> Races { get; init; }
    public required IReadOnlyList<TrackAthlete> Athletes { get; init; }
    /// <summary>Okumaları gelmeyen (bağlantısı olmayan) nokta kimlikleri — o bölgedeki tahmin güvenilirliği düşer.</summary>
    public IReadOnlySet<int> OfflinePoints { get; init; } = new HashSet<int>();
    public DateTime? Cutoff { get; init; }
    /// <summary>Revizyon 90: derece incelemesi (inceleme listesi). Oynatma görüntüsünde de aynı liste (karar sonradan verilmiş olabilir; konumu etkilemez).</summary>
    public Processing.DegreeReviewResult? Review { get; init; }
    public long Version { get; init; }

    /// <summary>
    /// Oynatma: yalnızca <paramref name="clock"/> anına kadar gerçekleşmiş geçişler ve FINISH kayıtları (sonrası atılır). Resmi start
    /// bu andan sonraysa sporcu / mesafe henüz başlamamış sayılır. Böylece model gelecekteki ara / FINISH derecelerini önceden bilemez.
    /// </summary>
    public TrackingRaceData Until(DateTime clock) => new()
    {
        EventName = EventName,
        Races = [.. Races.Select(r => r with { GunTime = r.GunTime is { } g && g <= clock ? g : null })],
        Athletes = [.. Athletes.Select(a => a with
        {
            OfficialStart = a.OfficialStart is { } s && s <= clock ? s : null,
            Passes = [.. a.Passes.Where(p => p.Time <= clock)],
            FinishTime = a.FinishTime is { } f && f <= clock ? f : null,
            // Revizyon 90 (kullanıcı kararı): DNS / DNF / DQ sporcular oynatmada da (her an, ileri / geri sarmada) lider takibine girmez.
        })],
        OfflinePoints = OfflinePoints,
        Review = Review,
        Cutoff = clock,
        Version = Version,
    };

    /// <summary>Oynatma zaman aralığı: ilk resmi start ile son gerçek geçiş arası.</summary>
    public (DateTime From, DateTime To)? TimeRange()
    {
        var starts = Athletes.Select(a => a.OfficialStart).Concat(Races.Select(r => r.GunTime)).OfType<DateTime>().ToList();
        if (starts.Count == 0) return null;
        var from = starts.Min();
        var last = Athletes.SelectMany(a => a.Passes).Select(p => p.Time).DefaultIfEmpty(from).Max();
        return (from, last > from ? last : from.AddHours(1));
    }

    /// <summary>
    /// Yarıştan anlık görüntü kurar (yalnızca OKUR). Gerçek geçiş = motorun geçiş zamanı (<c>CourseTimes</c>) VE elle / düzeltilmiş değil
    /// (<c>CourseManual</c> false). Tahmini geçişler (<c>estimated_passes</c>) sonuçta yoktur, buraya da girmez.
    /// </summary>
    public static TrackingRaceData FromRuntime(EventRuntime rt, long version = 0)
    {
        var engine = rt.Engine;
        // Revizyon 90: ortak derece incelemesi (YBT Kontrol ile aynı kurallar). Şüpheli ya da geçersiz geçiş tahmin motoruna VERİLMEZ;
        // doğrulanmış (tutarlı) gerçek geçişler konumu düzeltmeye devam eder.
        var review = Processing.DegreeReview.Run(rt);
        var races = new List<TrackRace>();
        var slotMeters = new Dictionary<int, TrackPoint[]>();
        foreach (var race in engine.Races)
        {
            var points = PointsOf(rt, race);
            slotMeters[race.Id] = points;
            races.Add(new TrackRace(race.Id, race.Name, race.DistanceM, Math.Max(1, race.Laps), race.GunTime, points));
        }
        var raceMeters = races.ToDictionary(r => r.Id, r => r.Meters);
        var athletes = new List<TrackAthlete>();
        foreach (var a in engine.Athletes)
        {
            if (a.RaceId == Race.Unassigned || a.IsUnregistered || !slotMeters.TryGetValue(a.RaceId, out var pts)) continue;
            var r = engine.GetResult(a.Id);
            var passes = new List<TrackPass>();
            DateTime? finish = null;
            review.ByAthlete.TryGetValue(a.Id, out var item);
            var badSlots = item?.Issues.Select(x => x.Slot).ToHashSet() ?? [];
            bool invalid = item?.Invalid ?? false;
            if (r?.CourseTimes is { } times)
            {
                for (int i = 0; i < times.Length && i < pts.Length; i++)
                {
                    if (times[i] is not { } t) continue;
                    if (badSlots.Contains(i)) continue;                                      // Revizyon 90: şüpheli / geçersiz geçiş
                    if (invalid && pts[i].Role == PointKind.Finish) continue;                // kesin geçersiz derece: FINISH verilmez
                    if (r.CourseManual is { } man && i < man.Length && man[i]) continue;   // elle / düzeltilmiş: gerçek ölçüm değil
                    var p = pts[i];
                    if (p.Role == PointKind.Start) continue;                                 // start halısı konum vermez (0 m)
                    if (p.Meters <= 0 && p.Role != PointKind.Finish) continue;               // metresi bilinmeyen nokta konumlandırılamaz
                    // Revizyon 88: motorun FINISH saymadığı bitiş halısı okuması (erken / geçersiz okuma, DNF) konum ve gerçek sıra vermez.
                    if (p.Role == PointKind.Finish && r.Status != AthleteStatus.Finished) continue;
                    passes.Add(new TrackPass(i, p.Role == PointKind.Finish && raceMeters.TryGetValue(a.RaceId, out double rm) && rm > 0 ? rm : p.Meters, t));
                    if (p.Role == PointKind.Finish && r.Status == AthleteStatus.Finished) finish = t;
                }
            }
            passes.Sort((x, y) => x.Time.CompareTo(y.Time));
            var status = a.StatusOverride ?? r?.Status;
            bool @out = status is AthleteStatus.Dns or AthleteStatus.Dnf or AthleteStatus.Dsq;
            string outText = status switch { AthleteStatus.Dns => "DNS", AthleteStatus.Dnf => "DNF", AthleteStatus.Dsq => "DQ", _ => "" };
            athletes.Add(new TrackAthlete(a.Id, a.Bib, a.DisplayName, a.Country, AwardGuard.GenderOf(a.Gender), a.RaceId, a.GroupId,
                engine.GetOfficialStart(a.Id), passes, @out, outText, finish, item?.Text ?? ""));
        }
        var offline = new HashSet<int>();
        if (rt.DataClass == Timing.Protocol.DataClass.Real)
        {
            foreach (var g in rt.Readers.Where(x => !IsFileSource(rt, x)).GroupBy(x => x.Config.PointId))
            {
                if (g.All(x => x.State != ConnectionState.Connected)) offline.Add(g.Key);
            }
        }
        return new TrackingRaceData { EventName = rt.Name, Races = races, Athletes = athletes, OfflinePoints = offline, Version = version, Review = review };
    }

    private static bool IsFileSource(EventRuntime rt, ReaderRuntime r) => EventRuntime.IsFileReader(r.Config);

    /// <summary>Mesafenin parkur noktaları motorun yuva sırasıyla (sonuç dizileriyle aynı düzen) ve resmi metre değerleriyle.</summary>
    public static TrackPoint[] PointsOf(EventRuntime rt, Race race)
    {
        var slots = rt.Engine.GetCourseSlots(race.Id);
        var rows = rt.GetCourseRows(race.Id);
        var list = new TrackPoint[slots.Count];
        for (int i = 0; i < slots.Count; i++)
        {
            var s = slots[i];
            double m = s.Role == PointKind.Start ? 0
                : s.Role == PointKind.Finish ? race.DistanceM
                : (i < rows.Count && rows[i].Point.Id == s.Point.Id ? rows[i].DistanceM
                    : rows.FirstOrDefault(x => x.Point.Id == s.Point.Id && x.Role != PointKind.Start)?.DistanceM ?? 0);
            list[i] = new TrackPoint(i, s.Point.Id, s.Role == PointKind.Start && s.Point.Kind != PointKind.Start ? "START" : s.Point.Name, s.Role, m);
        }
        return list;
    }
}
