using System.Globalization;

namespace Ybt.Server.Admin;

/// <summary>Revizyon 84: YBT.exe'de sıfırlanan mesafe ve yeni yarış denemesi numarası.</summary>
public sealed record StartResetItem(string? DistanceUid, int? Attempt, string? ResetAt);

public sealed record StartResetReport(IReadOnlyList<StartResetItem>? Resets);

/// <summary>Revizyon 84: sıfırlanan denemenin geçmiş kaydı (resmi start silinmez, buraya alınır).</summary>
public sealed record RaceStartHistory(int Attempt, string? Start, IReadOnlyList<RaceGroupStart>? GroupStarts, string ResetAt);

public sealed record StartResetOutcome(int Reset, int Unchanged, IReadOnlyList<string> Problems, string State);

/// <summary>
/// Revizyon 84: "Yarışı Sıfırla". Mesafenin resmi startı (ve grup startları) <see cref="RaceDistanceDef.StartHistory"/>'ye alınıp kaldırılır, deneme
/// numarası (<see cref="RaceDistanceDef.Attempt"/>) yükselir. Eski denemenin geç gelen resmi start bildirimi yeni denemeye yazılmaz. Hiçbir mesafede
/// start kalmazsa yarış "sürüyor"dan "etkin (başlamadı)" durumuna döner (saha Client'ları bekleme durumuna geçer). Diğer mesafeler, görevler, atamalar
/// ve yapılandırma revizyonu değişmez. Aynı bildirim yinelenebilir (aynı ya da daha yeni deneme = değişiklik yok).
/// </summary>
public sealed partial class RaceService
{
    public async Task<StartResetOutcome> ResetOfficialStartsAsync(string uid, StartResetReport req, string by, string clientIp, CancellationToken ct)
    {
        uid = Uid(uid);
        var items = req.Resets ?? [];
        if (items.Count is 0 or > 200) throw new AdminValidationException("Bildirimde 1–200 sıfırlama olmalı.");
        var race = await store.FindRaceAsync(uid, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Yarış merkezi sunucuda yok; önce yarışı gönderin.");
        if (race.State == RaceState.Finished) return new(0, 0, ["Yarış tamamlanmış; sıfırlama kaydedilmedi."], Code(race.State));

        var distances = race.Definition.Distances.ToList();
        int reset = 0, unchanged = 0;
        var problems = new List<string>();
        var lines = new List<string>();
        foreach (var item in items)
        {
            if (item.Attempt is not (>= 2 and <= 10000)) throw new AdminValidationException("Deneme numarası 2–10000 olmalı.");
            string at = item.ResetAt?.Trim() ?? "";
            if (!DateTime.TryParseExact(at, OfficialStartFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new AdminValidationException("Sıfırlama zamanı geçersiz (beklenen yyyy-MM-ddTHH:mm:ss.fff).");
            string dUid = SubUid(uid, item.DistanceUid);
            int i = distances.FindIndex(d => d.Uid == dUid);
            if (i < 0)
            {
                problems.Add($"Mesafe merkezi yarışta yok ({dUid}).");
                continue;
            }
            var d = distances[i];
            int current = Math.Max(1, d.Attempt);
            if (item.Attempt.Value <= current)
            {
                unchanged++;
                continue;
            }
            var history = (d.StartHistory ?? []).ToList();
            if (d.OfficialStart is not null || d.GroupStarts is { Count: > 0 })
            {
                if (history.Count >= 100) history.RemoveAt(0);
                history.Add(new RaceStartHistory(current, d.OfficialStart, d.GroupStarts, at));
            }
            distances[i] = d with { OfficialStart = null, GroupStarts = null, Attempt = item.Attempt.Value, StartHistory = history.Count > 0 ? history : null };
            reset++;
            lines.Add($"{d.Name}: deneme {current} → {item.Attempt.Value}" + (d.OfficialStart is { } s ? $" (resmi start {s} geçmişe alındı)" : ""));
        }
        if (reset == 0) return new(0, unchanged, problems, Code(race.State));

        bool anyStart = distances.Any(d => d.OfficialStart is not null || d.GroupStarts is { Count: > 0 });
        bool waiting = race.State == RaceState.Running && !anyStart;
        var now = Now;
        var updated = race with
        {
            Definition = race.Definition with { Distances = distances },
            State = waiting ? RaceState.Active : race.State,
            StartedUtc = waiting ? null : race.StartedUtc,
        };
        string detail = "Yarış sıfırlandı: " + string.Join("; ", lines) + "."
                        + (waiting ? " Hiçbir mesafede resmi start kalmadı; yarış \"etkin (başlamadı)\" durumuna döndü, saha bilgisayarları bekleme durumunda." : "");
        var result = await store.SaveRaceAsync(updated, Audit(by, clientIp, "yaris-sifirlama", race.Name, detail, now), ct).ConfigureAwait(false);
        log.LogInformation("Yarış sıfırlandı: {Race}, {Count} mesafe.", race.Name, reset);
        return new(reset, unchanged, problems, Code(result.State));
    }

    /// <summary>Eski denemenin resmi start bildirimi: deneme numarası mesafenin güncel denemesinden küçükse kaydedilmez.</summary>
    private static bool IsStaleAttempt(RaceDistanceDef d, int? attempt) => (attempt ?? 1) < Math.Max(1, d.Attempt);
}
