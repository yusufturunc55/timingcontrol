using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Ybt.Server.Admin;

/// <summary>
/// Revizyon 103: saha GEÇEN SPORCU sayacının verisi. YBT.exe yarışı yayımlarken sporcu ↔ chip listesini (TagList + StartList eşleşmesi) gönderir;
/// sunucu listeyi saklar ve yalnızca görevli saha bilgisayarının mesafelerine ait kısmını o bilgisayarın Agent'ına verir. Agent sayımı kendi yerel
/// okumalarından yapar (internet kesilse de sürer). Sunucu sayım / sonuç hesabı YAPMAZ; Agent'ın bildirdiği yerel sayımı yalnızca saklar ve gösterir.
/// Listede ad, göğüs no, telefon, e-posta, doğum tarihi YOKTUR (sporcu anahtarı YBT'nin iç kimliğidir).
/// </summary>
public sealed partial class RaceService
{
    /// <summary>Bir yarışta en çok sporcu / sporcu başına en çok chip (kötü niyetli ya da bozuk gövdeye karşı sınır).</summary>
    public const int MaxChipMapAthletes = 100_000, MaxChipsPerAthlete = 8;

    private static readonly JsonSerializerOptions ChipJson = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Listeyi doğrular ve sıralar. Mesafesi yarışta olmayan / boş sporcu ve chip'siz sporcu listeye girmez; aynı chip birden çok sporcuda ise
    /// (belirsiz) o chip hiçbir sporcuya yazılmaz. Geçersiz anahtar / chip metni isteği reddeder.
    /// </summary>
    internal static (List<RaceChipAthlete> List, int Ambiguous) ChipMapOf(RaceDefinition def, IReadOnlyList<RaceChipAthlete> input)
    {
        if (input.Count > MaxChipMapAthletes) throw new AdminValidationException($"Chip listesinde en çok {MaxChipMapAthletes} sporcu olabilir.");
        var distances = def.Distances.Select(d => d.Uid).ToHashSet(StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<RaceChipAthlete>();
        foreach (var a in input)
        {
            string key = AuthService.Clean(a?.Key, 64, "Sporcu anahtarı");
            if (key.Length == 0) throw new AdminValidationException("Chip listesinde sporcu anahtarı boş olamaz.");
            if (!keys.Add(key)) throw new AdminValidationException("Chip listesinde aynı sporcu anahtarı birden çok kez var.");
            string distance = (a!.DistanceUid ?? "").Trim().ToLowerInvariant();
            if (!distances.Contains(distance)) continue;   // mesafesi atanmamış sporcu sayılmaz
            if ((a.Chips?.Count ?? 0) > MaxChipsPerAthlete) throw new AdminValidationException($"Bir sporcunun en çok {MaxChipsPerAthlete} chip'i olabilir.");
            var chips = new List<string>();
            foreach (string? raw in a.Chips ?? [])
            {
                string chip = (raw ?? "").Trim().ToUpperInvariant();
                if (chip.Length == 0) continue;
                if (chip.Length > 32 || !chip.All(char.IsAsciiLetterOrDigit)) throw new AdminValidationException("Chip listesinde geçersiz chip kimliği var.");
                if (!chips.Contains(chip, StringComparer.Ordinal)) chips.Add(chip);
            }
            if (chips.Count == 0) continue;
            string group = AuthService.Clean(a.Group, 100, "Grup adı");
            list.Add(new RaceChipAthlete(key, distance, group.Length > 0 ? group : null, [.. chips.Order(StringComparer.Ordinal)]));
        }
        var shared = list.SelectMany(a => a.Chips).GroupBy(c => c, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        if (shared.Count > 0)
            list = [.. list.Select(a => a with { Chips = [.. a.Chips.Where(c => !shared.Contains(c))] }).Where(a => a.Chips.Count > 0)];
        return ([.. list.OrderBy(a => a.Key, StringComparer.Ordinal)], shared.Count);
    }

    internal static (string Content, string Hash) ChipMapContent(IReadOnlyList<RaceChipAthlete> list)
    {
        string content = JsonSerializer.Serialize(list, ChipJson);
        return (content, Sha(content));
    }

    private static string Sha(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    /// <summary>Doğrulanmış liste kayıtlıdan farklıysa yazar (aynı içerik yeniden yazılmaz). Değiştiyse true.</summary>
    private async Task<bool> SaveChipMapAsync(CentralRace race, (List<RaceChipAthlete> List, int Ambiguous) map, string by, string clientIp, CancellationToken ct)
    {
        var (content, hash) = ChipMapContent(map.List);
        if (await store.GetRaceChipMapAsync(race.Id, false, ct).ConfigureAwait(false) is { } old && old.Hash == hash) return false;
        var now = Now;
        await store.SaveRaceChipMapAsync(new RaceChipMapRecord(race.Id, hash, map.List.Count, now, content), Audit(by, clientIp, "yaris-chip-listesi", race.Name,
            $"{map.List.Count} sporcu, {map.List.Sum(a => a.Chips.Count)} chip" + (map.Ambiguous > 0 ? $"; birden çok sporcuda görülen {map.Ambiguous} chip listeye yazılmadı" : "") + ".", now),
            ct).ConfigureAwait(false);
        log.LogInformation("Yarış chip listesi kaydedildi: {Race}, {Count} sporcu.", race.Name, map.List.Count);
        return true;
    }

    /// <summary>Görevdeki mesafeler: yalnızca bu bilgisayarın noktalarından geçenler; noktalar yalnızca bu bilgisayarınki (ortak halıda iki rol).</summary>
    private static IEnumerable<object> TaskDistances(RaceDefinition def, IReadOnlySet<string> mine) =>
        def.Distances.Where(d => d.Points.Any(p => mine.Contains(p.Uid))).Select(d => new
        {
            uid = d.Uid, name = d.Name, minLapSeconds = d.MinLapSeconds, sharedStartFinish = d.SharedStartFinish, officialStart = d.OfficialStart,
            groupStarts = (d.GroupStarts ?? []).Select(g => new { name = g.Name, start = g.Start }), attempt = Math.Max(1, d.Attempt),
            points = d.Points.Where(p => mine.Contains(p.Uid)).Select(p => new { uid = p.Uid, role = p.Role, name = p.Name }),
        });

    private static List<string> MyDistances(RaceDefinition def, IReadOnlySet<string> mine) =>
        [.. def.Distances.Where(d => d.Points.Any(p => mine.Contains(p.Uid))).Select(d => d.Uid).Order(StringComparer.Ordinal)];

    /// <summary>Bilgisayara özgü liste özeti: kayıtlı liste + bilgisayarın mesafeleri (görev değişince de değişir). Liste yoksa null.</summary>
    private static string TaskChipHash(string mapHash, IEnumerable<string> distances) => Sha(mapHash + "|" + string.Join(",", distances));

    private async Task<string?> TaskChipMapHashAsync(CentralRace race, IReadOnlySet<string> mine, CancellationToken ct) =>
        await store.GetRaceChipMapAsync(race.Id, false, ct).ConfigureAwait(false) is { } m ? TaskChipHash(m.Hash, MyDistances(race.Definition, mine)) : null;

    /// <summary>Agent'a: bilgisayarın etkin yarışındaki görev mesafelerinin chip listesi (liste / görev yoksa boş liste ve özet null).</summary>
    public async Task<object> ChipMapForComputerAsync(long computerId, CancellationToken ct)
    {
        var race = await LiveRaceOfAsync(store, computerId, ct).ConfigureAwait(false);
        if (race is null) return new { raceUid = (string?)null, hash = (string?)null, athletes = Array.Empty<RaceChipAthlete>() };
        var mine = (await store.ListRaceAssignmentsAsync(ct).ConfigureAwait(false)).Where(a => a.RaceId == race.Id && a.ComputerId == computerId)
            .Select(a => a.PointUid).ToHashSet(StringComparer.Ordinal);
        var map = await store.GetRaceChipMapAsync(race.Id, true, ct).ConfigureAwait(false);
        if (map is null) return new { raceUid = race.RaceUid, hash = (string?)null, athletes = Array.Empty<RaceChipAthlete>() };
        var distances = MyDistances(race.Definition, mine);
        var set = distances.ToHashSet(StringComparer.Ordinal);
        var all = JsonSerializer.Deserialize<List<RaceChipAthlete>>(map.Content, ChipJson) ?? [];
        return new { raceUid = race.RaceUid, hash = TaskChipHash(map.Hash, distances), athletes = all.Where(a => set.Contains(a.DistanceUid)) };
    }

    /// <summary>Agent'ın yerel sayımını saklar (yalnızca kendi görevli olduğu etkin yarış için; değerler sınırlanır, ad / chip içermez).</summary>
    public async Task ReportPassedAsync(long computerId, DevicePassedReport? report, CancellationToken ct)
    {
        if (report?.RaceUid is not { Length: > 0 } uid || !Guid.TryParse(uid, out var g)) return;
        if (await LiveRaceOfAsync(store, computerId, ct).ConfigureAwait(false) is not { } race || race.RaceUid != g.ToString("D")) return;
        static string C(string? v, int max) => new([.. (v ?? "").Where(ch => !char.IsControl(ch)).Take(max)]);
        var items = (report.Items ?? []).Take(200).Select(i => new DevicePassedItem(C(i.DistanceUid, 64), C(i.PointUid, 64), C(i.Role, 16),
            i.Count is >= 0 ? i.Count : null, i.Started)).ToList();
        int? total = report.Total is >= 0 ? report.Total : null;
        await store.SaveDevicePassedAsync(new DevicePassedRecord(computerId, Now, race.RaceUid, C(report.Attempt, 64), total, JsonSerializer.Serialize(items, ChipJson)), ct)
            .ConfigureAwait(false);
    }

    /// <summary>Web Admin / YBT.exe gösterimi için: bilgisayarın bu yarıştaki son yerel sayımı (yoksa null).</summary>
    public static object? PassedView(DevicePassedRecord? p, CentralRace race, bool online) =>
        p is null || p.RaceUid != race.RaceUid ? null : new { total = p.Total, reportedUtc = p.ReportedUtc, current = online, attempt = p.Attempt };
}
