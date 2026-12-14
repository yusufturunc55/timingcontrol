using Timing.App.Manual;
using Timing.Racing;

namespace Timing.App.Tracking;

/// <summary>Revizyon 83: tahmini konumun güvenilirliği.</summary>
public enum TrackConfidence
{
    /// <summary>Son gerçek geçişten sonra beklenen sürede.</summary>
    Good,
    /// <summary>Sonraki noktaya beklenenden geç kaldı ya da o noktanın reader'ı bağlı değil.</summary>
    Reduced,
    /// <summary>Uzun süredir yeni gerçek veri yok — konum belirsiz (kesin konum gösterilmez).</summary>
    Stale,
    /// <summary>Gerçek geçiş yok; yalnızca geçmiş yarış önbilgisi.</summary>
    PriorOnly,
}

/// <summary>Revizyon 83: bir sporcunun anlık tahmini durumu (kaydedilmez; gerçek geçiş / GPS değildir).</summary>
public sealed record TrackState(TrackAthlete Athlete, double Meters, double SpeedMs, TrackConfidence Confidence, string Note,
    TrackPass? LastPass, double? LastPassSeconds, double? NextPointMeters, string? NextPointName, double? SecondsToNext, double? PredictedFinishSeconds,
    double ElapsedSeconds, int? RealRank)
{
    public bool Finished => Athlete.Finished;
    public double? RemainingSeconds => PredictedFinishSeconds is { } f ? Math.Max(0, f - ElapsedSeconds) : null;
    /// <summary>Ortalama pace (sn / km) — son gerçek geçişe kadar.</summary>
    public double? PaceSecondsPerKm => LastPass is { } p && LastPassSeconds is { } s && p.Meters > 0 ? s / (p.Meters / 1000) : null;
}

/// <summary>Revizyon 83: sanal rekor koşucusunun anlık durumu.</summary>
public sealed record RecordState(RecordRunner Runner, double Meters, bool AtFinish);

/// <summary>Revizyon 83: ilk üçteki sporcunun rekorlarla karşılaştırması (anlık tempo farkı ile tahmini bitiriş farkı AYRI).</summary>
public sealed record RecordGap(double? WrMeters, double? WrSeconds, double? CrMeters, double? CrSeconds, double? FinishVsWr, double? FinishVsCr,
    double? WrSplitDelta, double? CrSplitDelta);

/// <summary>Revizyon 83: Parkur Takibi anlık görüntüsü (mesafe + klasman).</summary>
public sealed class TrackSnapshot
{
    public required TrackRace Race { get; init; }
    public required GenderClass Gender { get; init; }
    public required DateTime Now { get; init; }
    /// <summary>Mesafenin resmi startı (yoksa takip başlamaz).</summary>
    public DateTime? Start { get; init; }
    public double ElapsedSeconds { get; init; }
    public IReadOnlyList<TrackState> Top { get; init; } = [];
    /// <summary>Klasmandaki bütün uygun sporcuların sayısı (tahmini konumu hesaplanan).</summary>
    public int Tracked { get; init; }
    /// <summary>Gerçek geçişi olmadığı için yalnızca geçmiş yarışlardan önbilgi: isimsiz "tahmini lider grubu" konumu.</summary>
    public double? PriorLeaderMeters { get; init; }
    public bool HasPrior { get; init; }
    public RecordState? World { get; init; }
    public RecordState? Course { get; init; }
    public IReadOnlyDictionary<int, RecordGap> Gaps { get; init; } = new Dictionary<int, RecordGap>();
    public string Alert { get; init; } = "";
    public PredictionMethod Method { get; init; }
    public string Message { get; init; } = "";
    /// <summary>Gerçek kontrol noktası sıralaması (en ileri gerçek nokta, en erken zaman) — tahmini anlık sıralamadan AYRI.</summary>
    public IReadOnlyList<TrackAthlete> RealOrder { get; init; } = [];
}

/// <summary>
/// Revizyon 83: canlı / oynatılan yarışta sporcuların tahmini konumları. Girdi değişmez <see cref="TrackingRaceData"/> (sonuç değişince
/// yeniden kurulur); her saniyelik hesap yalnızca bellekteki geçişlerden yapılır — veritabanı sorgulanmaz. Hiçbir şey yazmaz: tahmini konum
/// gerçek geçiş / GPS / FINISH olarak kaydedilmez, sporcu otomatik DNS / DNF / DQ / FINISHED yapılmaz.
/// </summary>
public sealed class LiveTracker
{
    /// <summary>Beklenen varıştan bu oranda geç kalınca güvenilirlik düşer; bu oranı aşınca "veri yok" (konum belirsiz).</summary>
    public const double LateFactor = 1.15, StaleFactor = 1.6;
    /// <summary>Gerçek geçiş olmadan önbilgiyle ilerleme en çok bu kadar sürer (sonra "ilk geçiş bekleniyor").</summary>
    public const double PriorMaxFraction = 0.5;
    /// <summary>
    /// Revizyon 88: gerçek FINISH kaydı gelmeden tahmini konum bitiş çizgisinin bu kadar gerisinde durur (FINISH'e oturmaz, FINISHED verilmez).
    /// </summary>
    public const double UnverifiedFinishGap = 5;

    public PredictionMethod Method { get; set; } = PredictionMethod.WeightedSegments;

    public TrackSnapshot Compute(TrackingRaceData data, int raceId, GenderClass gender, DateTime now, DistanceModel? history,
        RecordInfo? world, RecordInfo? course)
    {
        var race = data.Races.First(r => r.Id == raceId);
        var athletes = data.Athletes.Where(a => a.RaceId == raceId && (gender == GenderClass.Unknown || a.Gender == gender)).ToList();
        var starts = athletes.Where(a => !a.Out).Select(a => a.OfficialStart).OfType<DateTime>().ToList();
        DateTime? start = starts.Count > 0 ? starts.Min() : race.GunTime;
        if (start is null || now < start)
        {
            return new TrackSnapshot
            {
                Race = race, Gender = gender, Now = now, Start = start, Method = Method,
                Message = start is null ? "Bu mesafeye resmi START verilmedi — takip START ile başlar." : "START bekleniyor.",
            };
        }
        double raceMeters = race.Meters;
        if (raceMeters <= 0)
        {
            // Revizyon 88: resmi uzunluk yoksa konum hesaplanamaz (bitiş metresi uydurulmaz).
            return new TrackSnapshot
            {
                Race = race, Gender = gender, Now = now, Start = start, Method = Method, ElapsedSeconds = (now - start.Value).TotalSeconds,
                Message = "Bu mesafenin uzunluğu tanımlı değil — takip için Mesafe Düzenle'de parkur uzunluğunu girin.",
            };
        }
        var states = new List<TrackState>(athletes.Count);
        foreach (var a in athletes)
        {
            if (a.Out || a.OfficialStart is not { } s0 || now < s0) continue;
            states.Add(StateOf(a, race, (now - s0).TotalSeconds, history, data.OfflinePoints));
        }

        // Tahmini anlık sıralama: konum (FINISH'tekiler gerçek bitiriş sırasıyla önde), eşitlikte son gerçek geçiş zamanı.
        var ordered = states.Where(x => x.LastPass is not null || x.Finished)
            .OrderByDescending(x => x.Finished)
            .ThenBy(x => x.Finished ? (x.Athlete.FinishTime!.Value - x.Athlete.OfficialStart!.Value).TotalSeconds : 0)
            .ThenByDescending(x => x.Meters)
            .ThenBy(x => x.LastPass?.Time ?? DateTime.MaxValue)
            .ToList();
        var real = RealOrder(athletes.Where(a => !a.Out));
        var realRank = real.Select((a, i) => (a.Id, i + 1)).ToDictionary(x => x.Id, x => x.Item2);
        var top = ordered.Take(3).Select(x => x with { RealRank = realRank.GetValueOrDefault(x.Athlete.Id) }).ToList();

        double elapsed = (now - start.Value).TotalSeconds;
        double? priorLeader = null;
        if (top.Count == 0 && history?.LeaderPrior() is { } lp)
        {
            // Gerçek geçiş yokken: isimsiz tahmini lider grubu (geçmiş kazananların medyan temposu). Kesin sıra / isim gösterilmez.
            double m = PacePredictor.MetersAt([], elapsed, raceMeters, PredictionMethod.HistoricalProfile, lp, raceMeters) ?? 0;
            var firstPoint = race.Points.Where(p => p.Role != PointKind.Start && p.Meters > 0).Select(p => p.Meters).DefaultIfEmpty(raceMeters).Min();
            priorLeader = Math.Min(m, firstPoint);   // ilk gerçek nokta geçilmeden öteye taşınmaz
        }

        var wr = world is null ? null : new RecordRunner(world, raceMeters);
        var cr = course is null ? null : new RecordRunner(course, raceMeters);
        // Rekor koşucuları kendi mesafesinin resmi startıyla (klasmanın en erken startı) ilerler.
        var gaps = new Dictionary<int, RecordGap>();
        var alerts = new List<string>();
        foreach (var t in top)
        {
            double e = t.ElapsedSeconds;
            double? wrM = wr is null ? null : t.Meters - wr.MetersAt(e);
            double? wrS = wr is null ? null : e - wr.SecondsAt(t.Meters);
            double? crM = cr is null ? null : t.Meters - cr.MetersAt(e);
            double? crS = cr is null ? null : e - cr.SecondsAt(t.Meters);
            double? fin = t.Finished ? (t.Athlete.FinishTime!.Value - t.Athlete.OfficialStart!.Value).TotalSeconds : t.PredictedFinishSeconds;
            double? fWr = wr is null || fin is null ? null : fin - wr.Record.Seconds;
            double? fCr = cr is null || fin is null ? null : fin - cr.Record.Seconds;
            double? wrSplit = null, crSplit = null;
            if (t.LastPass is { } lpass && t.LastPassSeconds is { } ls)
            {
                wrSplit = wr is null ? null : ls - wr.SecondsAt(lpass.Meters);
                crSplit = cr is null ? null : ls - cr.SecondsAt(lpass.Meters);
            }
            gaps[t.Athlete.Id] = new RecordGap(wrM, wrS, crM, crS, fWr, fCr, wrSplit, crSplit);
            bool reliable = t.Confidence == TrackConfidence.Good && (t.LastPass?.Meters ?? 0) >= raceMeters * 0.25;
            if (!t.Finished && fWr < 0) alerts.Add(reliable ? $"DÜNYA REKORU İHTİMALİ — {t.Athlete.Name}" : $"Dünya rekoru temposu ({t.Athlete.Name}) — tahmin güvenilirliği yetersiz");
            else if (!t.Finished && fCr < 0) alerts.Add(reliable ? $"PARKUR REKORU İHTİMALİ — {t.Athlete.Name}" : $"Parkur rekoru temposu ({t.Athlete.Name}) — tahmin güvenilirliği yetersiz");
        }
        return new TrackSnapshot
        {
            Race = race, Gender = gender, Now = now, Start = start, ElapsedSeconds = elapsed, Top = top, Tracked = states.Count,
            PriorLeaderMeters = priorLeader, HasPrior = history is not null, Method = Method, Gaps = gaps,
            World = wr is null ? null : new RecordState(wr, wr.MetersAt(elapsed), elapsed >= wr.Record.Seconds),
            Course = cr is null ? null : new RecordState(cr, cr.MetersAt(elapsed), elapsed >= cr.Record.Seconds),
            Alert = alerts.FirstOrDefault() ?? "",
            RealOrder = real,
            Message = top.Count == 0
                ? (priorLeader is null ? "İlk gerçek geçiş bekleniyor — geçmiş yarış verisi yok, tahmini konum gösterilmiyor." : "İlk gerçek geçiş bekleniyor — tahmini lider grubu (geçmiş yarışlardan).")
                : "",
        };
    }

    /// <summary>Gerçek kontrol noktası sıralaması: en ileri gerçek nokta, aynı noktada en erken geçiş.</summary>
    public static List<TrackAthlete> RealOrder(IEnumerable<TrackAthlete> athletes) =>
        [.. athletes.Where(a => a.Passes.Count > 0 && a.OfficialStart is not null)
            .Select(a => (A: a, Last: a.Passes.MaxBy(p => p.Meters)!))
            .OrderByDescending(x => x.Last.Meters).ThenBy(x => (x.Last.Time - x.A.OfficialStart!.Value).TotalSeconds)
            .Select(x => x.A)];

    /// <summary>Tek sporcunun anlık durumu (yalnızca bellek).</summary>
    public TrackState StateOf(TrackAthlete a, TrackRace race, double elapsed, DistanceModel? history, IReadOnlySet<int> offline)
    {
        double L = race.Meters;
        var start = a.OfficialStart!.Value;
        if (a.Finished)
        {
            double fs = (a.FinishTime!.Value - start).TotalSeconds;
            var lastF = a.Passes.MaxBy(p => p.Meters);
            return new TrackState(a, L, fs > 0 ? L / fs : 0, TrackConfidence.Good, "FINISH (gerçek)", lastF, lastF is null ? null : (lastF.Time - start).TotalSeconds,
                null, null, null, fs, elapsed, null);
        }
        // Revizyon 88: sonuç motorunun FINISH saymadığı bitiş halısı okuması (erken / geçersiz okuma; gerçek kopyada 10K'dan 26 dk sonra 42,2 km) konum
        // VERMEZ — önceden sporcuyu FINISH çizgisine taşıyordu. Gerçek FINISH = FinishTime (yukarıda).
        var known = a.Passes.Where(p => p.Time > start && p.Meters < L - 0.5).OrderBy(p => p.Time).Select(p => new KnownPoint(p.Meters, (p.Time - start).TotalSeconds)).ToList();
        var anchor = PacePredictor.LastAnchor(known);
        var lastPass = a.Passes.Where(p => p.Meters == anchor.Meters && known.Count > 0).MaxBy(p => p.Time);
        // Son gerçek geçişten sonra beklenen ilk nokta (güvenilirlik bu noktanın beklenen varışına göre).
        var expected = race.Points.Where(p => p.Meters > anchor.Meters + 1 && p.Role != PointKind.Start).OrderBy(p => p.Meters).FirstOrDefault();
        // Revizyon 88 kök neden düzeltmesi: konum artık bu noktada TUTULMAZ. Önceden gerçek geçişi gelmeyen noktada (reader kaydı eksik) sporcu
        // donuyor, ilk üçten düşüyor ve gerçek FINISH anında FINISH'te yeniden beliriyordu. Konum parkur boyunca sürer; gerçek FINISH olmadan
        // bitiş çizgisine oturmaz.
        double cap = Math.Max(anchor.Meters, L - UnverifiedFinishGap);
        // Profil: önce sporcunun gerçek temposundan kestirilen bitirişe en yakın seviye.
        double? roughFinish = PacePredictor.Speed(known, PredictionMethod.ConstantAverage) is { } v0 && v0 > 0 ? L / v0 : null;
        var profile = history?.ProfileFor(roughFinish);
        double meters;
        double? predFinish;
        double speed;
        TrackConfidence conf;
        string note;
        if (known.Count == 0)
        {
            // Gerçek geçiş yok: kişiye özel konum gösterilmez (sıralamaya girmez); yalnızca önbilgi dayanağı hesaplanır.
            meters = 0;
            predFinish = null;
            speed = 0;
            conf = TrackConfidence.PriorOnly;
            note = "Gerçek geçiş yok";
        }
        else
        {
            meters = PacePredictor.MetersAt(known, elapsed, L, Method, profile, cap) ?? anchor.Meters;
            predFinish = PacePredictor.ElapsedAt(known, L, L, Method, profile);
            double? eta = expected is null ? null : PacePredictor.ElapsedAt(known, expected.Meters, L, Method, profile);
            speed = PacePredictor.Speed(known, Method == PredictionMethod.HistoricalProfile ? PredictionMethod.WeightedSegments : Method) ?? 0;
            conf = TrackConfidence.Good;
            note = "";
            if (eta is { } t && expected is not null && elapsed > anchor.Seconds)
            {
                double expectedSec = t - anchor.Seconds;
                double waited = elapsed - anchor.Seconds;
                if (waited > expectedSec * StaleFactor + 60)
                {
                    conf = TrackConfidence.Stale;
                    note = $"Uzun süredir yeni veri yok — {expected.Name} geçişi kaydı yok (son gerçek: {Math.Round(anchor.Meters / 1000, 1)} km); konum tahmini";
                }
                else if (meters > expected.Meters + 1)
                {
                    conf = TrackConfidence.Reduced;
                    note = $"{expected.Name} geçiş kaydı yok — konum tahmini";
                }
                else if (waited > expectedSec * LateFactor + 30)
                {
                    conf = TrackConfidence.Reduced;
                    note = $"{expected.Name} için beklenenden geç";
                }
            }
            if (expected is not null && offline.Contains(expected.PointId) && conf == TrackConfidence.Good)
            {
                conf = TrackConfidence.Reduced;
                note = $"{expected.Name} reader bağlantısı yok — geçiş gelmeyebilir";
            }
            if (meters >= cap - 0.01 && cap > anchor.Meters)
            {
                if (conf == TrackConfidence.Good) conf = TrackConfidence.Reduced;
                note = "Tahmini olarak FINISH'e ulaştı — bitiriş doğrulanmadı (gerçek FINISH kaydı yok)";
            }
            // Bekleme sürerken öngörülen bitiriş en az şu anki süreden sonradır.
            if (predFinish is { } pf && elapsed > pf) predFinish = elapsed + Math.Max(0, L - meters) / Math.Max(speed, 0.5);
        }
        // Gösterilen "sonraki nokta": tahmini konumun önündeki ilk nokta.
        var next = known.Count == 0 ? expected : race.Points.Where(p => p.Meters > meters + 1 && p.Role != PointKind.Start).OrderBy(p => p.Meters).FirstOrDefault();
        double? toNext = next is null || known.Count == 0 ? null : PacePredictor.ElapsedAt(known, next.Meters, L, Method, profile) is { } n ? Math.Max(0, n - elapsed) : null;
        return new TrackState(a, meters, speed, conf, note, lastPass, lastPass is null ? null : (lastPass.Time - start).TotalSeconds,
            next?.Meters, next?.Name, toNext, predFinish, elapsed, null);
    }
}
