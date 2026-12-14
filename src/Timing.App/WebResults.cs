using System.Globalization;
using Timing.Racing;

namespace Timing.App;

// Revizyon 91: merkezi sonuç veritabanına gönderilen anlık görüntü (YBT.Server WebResultsUpload ile aynı JSON). Sunucuya proje başvurusu yok.

public sealed record WebPointUpload(string Uid, string Name, string Role, double Meters);

public sealed record WebDistanceUpload(string Uid, string Name, double Meters, string? OfficialStart, IReadOnlyList<WebPointUpload> Points);

/// <summary>Ara geçiş: Gun Time referansı (resmi starttan, ms). Kaynak chip / manual / estimated.</summary>
public sealed record WebSplitUpload(string PointUid, long? GunMs, string Source);

/// <summary>
/// Sporcu. Telefon, e-posta, doğum tarihi ve chip numarası ALANI YOKTUR (Revizyon 74: merkezi sunucuya gönderilmez). İl / ilçe kullanıcı kararıyla
/// (Revizyon 91) yalnızca yetkili sorgular için saklanır; herkese açık sayfa yayınlamaz.
/// </summary>
public sealed record WebAthleteUpload(string Key, string SeqNo, string Bib, string FirstName, string MiddleName, string LastName, string Gender, string DistanceUid,
    string Club, string Category, string Country, string City, string Town, string Status, long? GunMs, long? MatMs, string FinishSource,
    int? RankOverall, int? RankGender, int? RankCategory, string Verification, IReadOnlyList<WebSplitUpload> Splits);

public sealed record WebResultsUpload(long Revision, IReadOnlyList<WebDistanceUpload> Distances, IReadOnlyList<WebAthleteUpload> Athletes)
{
    /// <summary>Yarış adı / tarihi / organizasyonu: sunucu yarış etkin değilse kaydın başlığını günceller (web ID ve bağlantı değişmez).</summary>
    public string? Name { get; init; }
    public string? Date { get; init; }
    public string? Organization { get; init; }
}

/// <summary>
/// Revizyon 91: yarışın web sonuç anlık görüntüsü — YALNIZCA motorun resmi sonuçlarından ve ortak derece doğrulamasından (Revizyon 90) okur, hiçbir şey
/// yazmaz. Sıralamalar motorun resmi sırası (Gun / Mat kuralı değişmez); cinsiyet sırası aynı sıranın cinsiyete göre süzülmesidir.
/// </summary>
public static class WebResultsBuilder
{
    public static string StatusCode(AthleteStatus s) => s switch
    {
        AthleteStatus.Started => "running",
        AthleteStatus.Finished => "finished",
        AthleteStatus.Dns => "dns",
        AthleteStatus.Dnf => "dnf",
        AthleteStatus.Dsq => "dq",
        _ => "registered",
    };

    private static long? Ms(TimeSpan? t) => t is TimeSpan v && v >= TimeSpan.Zero ? (long)Math.Floor(v.TotalMilliseconds) : null;

    public static WebResultsUpload Build(EventRuntime rt, string uid, long revision, IReadOnlyCollection<Timing.Storage.EstimatedPass>? estimates = null)
    {
        var engine = rt.Engine;
        var distances = new List<WebDistanceUpload>();
        var slotsByRace = new Dictionary<int, IReadOnlyList<CourseRow>>();
        foreach (var race in engine.Races)
        {
            var rows = rt.GetCourseRows(race.Id);
            slotsByRace[race.Id] = rows;
            var shared = rows.Where(r => r.SharedMat).Select(r => r.Point.Id).ToHashSet();
            distances.Add(new WebDistanceUpload($"{uid}/d{race.Id}", race.Name, Math.Max(0, race.DistanceM),
                race.GunTime?.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture),
                [.. rows.Select(r => new WebPointUpload($"{uid}/p{r.Point.Id}", shared.Contains(r.Point.Id) ? "Start / Finish" : r.Point.Name,
                    r.Role switch { PointKind.Start => "start", PointKind.Finish => "finish", _ => "checkpoint" }, Math.Max(0, r.DistanceM)))]));
        }

        var review = Processing.DegreeReview.Run(rt);
        var est = (estimates ?? []).GroupBy(e => (e.AthleteId, e.PointId)).ToDictionary(g => g.Key, g => g.Last());
        var results = engine.Athletes.Select(a => (A: a, R: engine.GetResult(a.Id))).ToList();
        // Cinsiyet sırası: motorun resmi genel sırası (mesafe içinde) cinsiyete göre süzülür.
        var genderRank = new Dictionary<int, int>();
        foreach (var g in results.Where(x => x.R?.OverallRank is not null).GroupBy(x => (x.A.RaceId, Gender: x.A.Gender.Trim().ToUpperInvariant())))
        {
            int n = 0;
            foreach (var x in g.OrderBy(x => x.R!.OverallRank)) genderRank[x.A.Id] = ++n;
        }

        var athletes = new List<WebAthleteUpload>(results.Count);
        foreach (var (a, r) in results)
        {
            var status = a.StatusOverride ?? r?.Status ?? AthleteStatus.Registered;
            bool known = slotsByRace.TryGetValue(a.RaceId, out var rows);
            var splits = new List<WebSplitUpload>();
            string finishSource = "";
            if (known)
            {
                for (int i = 0; i < rows!.Count; i++)
                {
                    var t = r?.CourseSplits is { } cs && i < cs.Length ? cs[i] : null;
                    bool manual = r?.CourseManual is { } cm && i < cm.Length && cm[i];
                    string source = t is null ? "" : manual ? "manual" : "chip";
                    long? ms = Ms(t);
                    if (ms is null && rows[i].Role != PointKind.Start && engine.GetOfficialStart(a.Id) is DateTime gun
                        && est.TryGetValue((a.Id, rows[i].Point.Id), out var e) && rows[i].Role == PointKind.Checkpoint)
                    {
                        ms = Ms(e.Time - gun);   // tahmini ara derece: resmi değil, kaynağıyla
                        source = ms is null ? "" : "estimated";
                    }
                    if (rows[i].Role == PointKind.Finish && i == rows.Count - 1 && t is not null) finishSource = source;
                    splits.Add(new WebSplitUpload($"{uid}/p{rows[i].Point.Id}", ms, source));
                }
            }
            review.ByAthlete.TryGetValue(a.Id, out var issue);
            bool official = status == AthleteStatus.Finished && r?.GunTime is not null;
            athletes.Add(new WebAthleteUpload(a.Id.ToString(CultureInfo.InvariantCulture), a.SeqNo, a.Bib, a.FirstName, a.MiddleName, a.LastName, a.Gender,
                known ? $"{uid}/d{a.RaceId}" : "", a.Club, a.AgeCategory, a.Country, a.City, a.Town, StatusCode(status),
                official ? Ms(r!.GunTime) : null, official ? Ms(r!.MatTime) : null, official ? finishSource : "",
                official ? r!.OverallRank : null, official ? genderRank.GetValueOrDefault(a.Id) is int gr and > 0 ? gr : null : null,
                official ? r!.CategoryRank : null,
                issue is null ? "ok" : issue.Invalid ? "invalid" : "review", splits));
        }
        return new WebResultsUpload(revision, distances, athletes);
    }
}
