using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Timing.Racing;

namespace Timing.App;

/// <summary>Revizyon 96: Web Admin "Canlı Veriler" için YBT'nin canlı anlık görüntüsü (yalnızca yetkili Web Admin; herkese açık sayfaya girmez).</summary>
public sealed record LiveSnapshotBody(long Revision, int CrossingGapSeconds, IReadOnlyList<LiveDistanceItem> Distances, IReadOnlyList<LiveAthleteItem> Athletes)
{
    /// <summary>
    /// Revizyon 96 (2. aşama): bu yarışta "Start Vermeye Hazır" (turuncu) durumundaki SAHA reader'larının merkezi kimlikleri (GUID). Yalnızca Web Admin
    /// gösterimi; start VERMEZ, hazırlığı merkeze taşımaz. Ana makine reader'ı merkezde olmadığından yazılmaz.
    /// </summary>
    public IReadOnlyList<string> StartReady { get; init; } = [];
}

/// <param name="Attempt">Revizyon 99: mesafenin güncel yarış denemesi (Yarışı Sıfırla sonrası artar; merkez GEÇEN SPORCU sayacını yalnızca aynı denemede verir).</param>
public sealed record LiveDistanceItem(string Uid, string Name, int MinLapSeconds, int Attempt = 0);

/// <summary>Sporcu: anahtar, göğüs no, ad soyad, mesafe, resmi start (yerel saat), chip ve RESMİ geçişler. Telefon / e-posta / doğum tarihi YOK.</summary>
public sealed record LiveAthleteItem(string Key, string Bib, string Name, string DistanceUid, string Status, string? OfficialStart, IReadOnlyList<string> Chips,
    IReadOnlyList<LivePassItem> Passes);

/// <summary>Geçiş: nokta, resmi starttan derece (ms), kaynak "chip" / "manual". Tahmini derece YOK.</summary>
/// <param name="Role">Revizyon 99: parkur yuvasındaki rol ("start" / "checkpoint" / "finish") — ortak Start / Finish halısında aynı nokta iki yuvadadır.</param>
public sealed record LivePassItem(string PointUid, long GunMs, string Source, string? Role = null);

/// <summary>
/// Revizyon 96: anlık görüntüyü motorun mevcut sonuçlarından kurar (yalnızca okur; yeni hesap / kural yok). Geçişler sporcunun kendi parkur
/// yuvalarından (<see cref="EventRuntime.GetCourseRows"/>, Web sonuçlarıyla aynı nokta kimliği <c>{uid}/p{id}</c>); tahmini geçişler gönderilmez.
/// </summary>
public static class LiveSnapshotBuilder
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static LiveSnapshotBody Build(EventRuntime rt, string uid, long revision)
    {
        uid = uid.Trim().ToLowerInvariant();
        var engine = rt.Engine;
        var rows = new Dictionary<int, IReadOnlyList<CourseRow>>();
        var distances = new List<LiveDistanceItem>();
        foreach (var race in engine.Races)
        {
            rows[race.Id] = rt.GetCourseRows(race.Id);
            distances.Add(new LiveDistanceItem($"{uid}/d{race.Id}", race.Name, Math.Max(0, race.MinLapSeconds), rt.AttemptOf(race.Id).Attempt));
        }
        var athletes = new List<LiveAthleteItem>();
        foreach (var a in engine.Athletes)
        {
            var r = engine.GetResult(a.Id);
            var status = a.StatusOverride ?? r?.Status ?? AthleteStatus.Registered;
            var passes = new List<LivePassItem>();
            if (rows.TryGetValue(a.RaceId, out var course) && r?.CourseSplits is { } cs)
            {
                for (int i = 0; i < course.Count && i < cs.Length; i++)
                {
                    if (cs[i] is not { } t) continue;
                    bool manual = r.CourseManual is { } cm && i < cm.Length && cm[i];
                    passes.Add(new LivePassItem($"{uid}/p{course[i].Point.Id}", (long)Math.Round(t.TotalMilliseconds), manual ? "manual" : "chip", RoleCode(course[i].Role)));
                }
            }
            string name = string.Join(' ', new[] { a.FirstName, a.MiddleName, a.LastName }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()));
            string chip = a.ChipId.Trim();
            athletes.Add(new LiveAthleteItem(a.Id.ToString(CultureInfo.InvariantCulture), a.Bib, name, rows.ContainsKey(a.RaceId) ? $"{uid}/d{a.RaceId}" : "",
                WebResultsBuilder.StatusCode(status), engine.GetOfficialStart(a.Id)?.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture),
                chip.Length > 0 ? [chip] : [], passes));
        }
        return new LiveSnapshotBody(revision, (int)Math.Round(engine.CrossingGap.TotalSeconds), distances, athletes) { StartReady = StartReadyOf(rt) };
    }

    /// <summary>Revizyon 96 (2. aşama): START hazırlığı etkin merkezi reader'ların GUID'leri (sıralı; hazırlık yalnızca bellekte).</summary>
    public static IReadOnlyList<string> StartReadyOf(EventRuntime rt) =>
        [.. rt.Readers.Where(r => rt.GetStartPrep(r.Config.Id) is not null)
            .Select(r => r.Config.DeviceId ?? "")
            .Where(Timing.Storage.DeviceInventory.IsCentralKey)
            .Select(k => Guid.TryParse(k[Timing.Storage.DeviceInventory.CentralPrefix.Length..], out var g) ? g.ToString("D") : null)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

    /// <summary>Revizyon 99: parkur yuvası rolünün merkezi kodu.</summary>
    public static string RoleCode(PointKind role) => role switch
    {
        PointKind.Start => "start",
        PointKind.Finish => "finish",
        _ => "checkpoint",
    };

    /// <summary>İçerik özeti (revizyon hariç): değişmeyen görüntü yeniden gönderilmez.</summary>
    public static string Fingerprint(LiveSnapshotBody body) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(body with { Revision = 0 }, Json))));
}
