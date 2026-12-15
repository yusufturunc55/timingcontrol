using System.Collections.Concurrent;
using System.Text.Json;

namespace Ybt.Server.Admin;

/// <summary>Revizyon 99: bir mesafede, bir mantıksal kontrol noktası yuvasında (rol) geçen TEKİL sporcu sayısı.</summary>
/// <param name="Count">Geçen sporcu; null = sayılamadı (YBT.exe bu denemeyi henüz göndermedi ya da eski YBT.exe ortak halıda rolü bildirmiyor).</param>
public sealed record PassedAthleteItem(string Distance, string Point, string Role, int Attempt, int? Count);

/// <param name="Total">Bilgisayarın noktalarında geçen tekil sporcu (mesafe başına birincil rol: FINISH &gt; ara nokta &gt; START); sayılamayan kalem varsa null.</param>
/// <param name="SnapshotUtc">Sayımın dayanağı olan YBT.exe anlık görüntüsünün sunucuya ulaştığı an.</param>
public sealed record PassedAthleteInfo(int? Total, IReadOnlyList<PassedAthleteItem> Items, DateTime SnapshotUtc, long Revision);

/// <summary>
/// Revizyon 99: saha Client'ının "GEÇEN SPORCU" sayacı. Sunucu sonuç HESAPLAMAZ: sayım YALNIZCA ana YBT.exe'nin doğrulanmış canlı anlık
/// görüntüsündeki (Revizyon 96, <c>ybt_live_snapshots</c>) resmi geçişlerden yapılır — motorun ortak geçiş kuralları (Min Lap, start penceresi,
/// tekrar okuma birleştirme, çoklu chip = tek sporcu, bilinmeyen chip yok, sıfırlama kesimi) orada uygulanmıştır. Burada yalnızca:
/// sporcu başına tek sayım, kaynak "chip" (manuel / tahmini derece fiziksel geçiş değildir), DQ / DNS sayılmaz, ortak Start / Finish halısında
/// START ve FINISH yuvaları rolüyle AYRI, mesafenin güncel yarış denemesi YBT.exe'ninkiyle aynı değilse sayı verilmez.
/// </summary>
public sealed class PassedAthleteService(IAdminStore store, ILogger<PassedAthleteService> log)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly ConcurrentDictionary<long, (long Revision, LiveSnapshotUpload Data)> _cache = new();

    /// <summary>Bilgisayarın etkin yarışındaki görev noktalarında geçen sporcu (etkin yarış ya da YBT.exe anlık görüntüsü yoksa null).</summary>
    public async Task<PassedAthleteInfo?> ForComputerAsync(long computerId, CancellationToken ct)
    {
        var race = await RaceService.LiveRaceOfAsync(store, computerId, ct).ConfigureAwait(false);
        if (race is null) return null;
        var mine = (await store.ListRaceAssignmentsAsync(ct).ConfigureAwait(false)).Where(a => a.RaceId == race.Id && a.ComputerId == computerId)
            .Select(a => a.PointUid.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        if (mine.Count == 0) return null;
        var rec = await store.GetLiveSnapshotAsync(race.Id, ct).ConfigureAwait(false);
        if (rec is null) return null;
        LiveSnapshotUpload? data;
        if (_cache.TryGetValue(race.Id, out var c) && c.Revision == rec.Revision) data = c.Data;
        else
        {
            try
            {
                data = JsonSerializer.Deserialize<LiveSnapshotUpload>(rec.Content, Json);
            }
            catch (JsonException ex)
            {
                log.LogError(ex, "Geçen sporcu: canlı anlık görüntü okunamadı (yarış {Race}).", race.Id);
                return null;
            }
            if (data is null) return null;
            _cache[race.Id] = (rec.Revision, data);
        }
        return Count(race.Definition, mine, data, rec.ReceivedUtc, rec.Revision);
    }

    /// <summary>Saf sayım (test edilir). <paramref name="mine"/> = bilgisayarın görev noktası kimlikleri (küçük harf).</summary>
    public static PassedAthleteInfo Count(RaceDefinition def, IReadOnlySet<string> mine, LiveSnapshotUpload data, DateTime snapshotUtc, long revision)
    {
        var snapDistances = (data.Distances ?? []).ToDictionary(d => d.Uid.ToLowerInvariant(), StringComparer.Ordinal);
        var athletes = (data.Athletes ?? []).Where(a => a.Status is not ("dq" or "dns")).ToLookup(a => (a.DistanceUid ?? "").ToLowerInvariant(), StringComparer.Ordinal);
        var items = new List<PassedAthleteItem>();
        int? total = 0;
        foreach (var d in def.Distances)
        {
            string du = d.Uid.ToLowerInvariant();
            var slots = d.Points.Select(p => (Uid: p.Uid.ToLowerInvariant(), p.Name, Role: p.Role is "start" or "finish" ? p.Role : "checkpoint"))
                .Where(p => mine.Contains(p.Uid)).Distinct().ToList();
            if (slots.Count == 0) continue;
            int attempt = Math.Max(1, d.Attempt);
            // Deneme uyuşmazlığı: "Yarışı Sıfırla" sonrası YBT.exe yeni denemeyi henüz göndermedi (ya da tersi) → eski denemenin sayısı verilmez.
            bool sameAttempt = snapDistances.TryGetValue(du, out var sd) && (sd.Attempt == 0 || sd.Attempt == attempt);
            var roleCount = d.Points.GroupBy(p => p.Uid.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            var distanceItems = new List<PassedAthleteItem>();
            foreach (var (uid, name, role) in slots)
            {
                int? count = null;
                if (sameAttempt)
                {
                    bool roleKnown = true;
                    int n = 0;
                    foreach (var a in athletes[du])
                    {
                        bool passed = false;
                        foreach (var p in a.Passes ?? [])
                        {
                            if (p.Source != "chip" || !string.Equals(p.PointUid, uid, StringComparison.OrdinalIgnoreCase)) continue;
                            if (p.Role is null)
                            {
                                // Eski YBT.exe rol bildirmez: nokta mesafede tek yuvadaysa rol belli, ortak halıda (iki yuva) ayrılamaz → sayılmaz.
                                if (roleCount.GetValueOrDefault(uid) > 1) { roleKnown = false; continue; }
                            }
                            else if (p.Role != role) continue;
                            passed = true;
                            break;
                        }
                        if (passed) n++;
                    }
                    count = roleKnown ? n : null;
                }
                distanceItems.Add(new PassedAthleteItem(d.Name, name, role, attempt, count));
            }
            items.AddRange(distanceItems);
            var primary = distanceItems.OrderBy(i => i.Role switch { "finish" => 0, "checkpoint" => 1, _ => 2 }).First();
            total = total is int t && primary.Count is int pc ? t + pc : null;
        }
        return new PassedAthleteInfo(items.Count == 0 ? null : total, items, snapshotUtc, revision);
    }
}
