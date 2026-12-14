using System.Globalization;

namespace Ybt.Server.Admin;

/// <summary>Revizyon 82: YBT.exe'nin bildirdiği resmi start (mesafe ya da mesafedeki yarış grubu). <paramref name="Group"/> boş = mesafenin kendi startı.</summary>
public sealed record OfficialStartItem(string? DistanceUid, string? Group, string? Start, int? Attempt = null);

public sealed record OfficialStartsReport(IReadOnlyList<OfficialStartItem>? Starts);

/// <summary>Revizyon 82: yarış grubunun resmi startı (mesafe tanımında; yalnızca bilgi — sunucu zamanlama yapmaz).</summary>
public sealed record RaceGroupStart(string Name, string Start);

/// <summary>Kaydedilen / değişmeyen / reddedilen (verilmiş start'tan farklı) bildirim sayıları.</summary>
public sealed record OfficialStartsOutcome(int Saved, int Unchanged, IReadOnlyList<string> Conflicts, string State);

/// <summary>
/// Revizyon 82: resmi start zamanlarının merkezi sunucuya ve (heartbeat görevinde) saha bilgisayarlarına aktarımı. Kayıt mevcut yarış tanımındaki
/// mesafeye yazılır (şema değişmez). Verilmiş resmi start DEĞİŞTİRİLMEZ (farklı değer çakışma olarak bildirilir); aynı bildirim yinelenebilir.
/// Etkin yarış "sürüyor" olur (Revizyon 71 kuralı: saha saat eşitlemesi kilitlenir). Görev / atama / yapılandırma revizyonu değişmez.
/// </summary>
public sealed partial class RaceService
{
    public const string OfficialStartFormat = "yyyy-MM-ddTHH:mm:ss.fff";

    public async Task<OfficialStartsOutcome> RecordOfficialStartsAsync(string uid, OfficialStartsReport req, string by, string clientIp, CancellationToken ct)
    {
        uid = Uid(uid);
        var items = req.Starts ?? [];
        if (items.Count is 0 or > 200) throw new AdminValidationException("Bildirimde 1–200 resmi start olmalı.");
        var race = await store.FindRaceAsync(uid, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Yarış merkezi sunucuda yok; önce yarışı gönderin.");
        if (race.State == RaceState.Finished) return new(0, 0, ["Yarış tamamlanmış; resmi start kaydedilmedi."], Code(race.State));

        var distances = race.Definition.Distances.ToList();
        int saved = 0, unchanged = 0;
        var conflicts = new List<string>();
        var lines = new List<string>();
        foreach (var item in items)
        {
            string start = item.Start?.Trim() ?? "";
            if (!DateTime.TryParseExact(start, OfficialStartFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new AdminValidationException("Resmi start zamanı geçersiz (beklenen yyyy-MM-ddTHH:mm:ss.fff).");
            string dUid = SubUid(uid, item.DistanceUid);
            int i = distances.FindIndex(d => d.Uid == dUid);
            if (i < 0)
            {
                conflicts.Add($"Mesafe merkezi yarışta yok ({dUid}).");
                continue;
            }
            var d = distances[i];
            // Revizyon 84: sıfırlanmış denemenin geç gelen bildirimi yeni denemeye yazılmaz.
            if (IsStaleAttempt(d, item.Attempt))
            {
                conflicts.Add($"{d.Name}: eski yarış denemesinin ({item.Attempt ?? 1}) bildirimi; güncel deneme {d.Attempt}. Kaydedilmedi.");
                continue;
            }
            string group = AuthService.Clean(item.Group, 100, "Grup adı") ?? "";
            if (group.Length == 0)
            {
                if (d.OfficialStart == start) unchanged++;
                else if (d.OfficialStart is { Length: > 0 } old) conflicts.Add($"{d.Name}: resmi start zaten {old}; {start} kaydedilmedi.");
                else
                {
                    distances[i] = d with { OfficialStart = start };
                    saved++;
                    lines.Add($"{d.Name} {start}");
                }
                continue;
            }
            var groups = (d.GroupStarts ?? []).ToList();
            if (groups.FirstOrDefault(g => string.Equals(g.Name, group, StringComparison.Ordinal)) is { } existing)
            {
                if (existing.Start == start) unchanged++;
                else conflicts.Add($"{d.Name} / {group}: resmi start zaten {existing.Start}; {start} kaydedilmedi.");
                continue;
            }
            if (groups.Count >= 50) throw new AdminValidationException("Bir mesafede en çok 50 grup startı olabilir.");
            groups.Add(new RaceGroupStart(group, start));
            distances[i] = d with { GroupStarts = groups };
            saved++;
            lines.Add($"{d.Name} / {group} {start}");
        }
        if (saved == 0 && race.State != RaceState.Active) return new(0, unchanged, conflicts, Code(race.State));

        var now = Now;
        bool starting = race.State == RaceState.Active;
        var updated = race with
        {
            Definition = race.Definition with { Distances = distances },
            State = starting ? RaceState.Running : race.State,
            StartedUtc = starting ? now : race.StartedUtc,
        };
        string detail = (lines.Count > 0 ? "Resmi start: " + string.Join("; ", lines) + "." : "Resmi start bildirildi.")
                        + (starting ? " Yarış sürüyor; reader saati değiştirme ve görev değişikliği kilitlendi." : "");
        var result = await store.SaveRaceAsync(updated, Audit(by, clientIp, "yaris-resmi-start", race.Name, detail, now), ct).ConfigureAwait(false);
        log.LogInformation("Resmi start kaydedildi: {Race}, {Count} yeni.", race.Name, saved);
        return new(saved, unchanged, conflicts, Code(result.State));
    }

    /// <summary>
    /// Yeniden aktarım / yayımlamada daha önce kaydedilmiş resmi startlar korunur (YBT.exe yayımlarken start göndermez; verilmiş start silinmez,
    /// değiştirilmez). Aynı kimlikli mesafede eski değer yeni değerden önce gelir.
    /// </summary>
    private static RaceDefinition KeepOfficialStarts(RaceDefinition def, CentralRace? old)
    {
        if (old is null) return def;
        var before = old.Definition.Distances.ToDictionary(d => d.Uid, StringComparer.Ordinal);
        return def with
        {
            Distances = [.. def.Distances.Select(d =>
            {
                if (!before.TryGetValue(d.Uid, out var o)) return d;
                var groups = (o.GroupStarts ?? []).ToList();
                foreach (var g in d.GroupStarts ?? []) if (!groups.Any(x => x.Name == g.Name)) groups.Add(g);
                // Revizyon 84: sunucuda sıfırlanmış (daha yeni) denemenin startı yoktur; eski denemenin startı geri yazılmaz.
                if (o.Attempt > d.Attempt) return d with { OfficialStart = o.OfficialStart, GroupStarts = o.GroupStarts, Attempt = o.Attempt, StartHistory = o.StartHistory };
                return d with { OfficialStart = o.OfficialStart ?? d.OfficialStart, GroupStarts = groups.Count > 0 ? groups : null, Attempt = Math.Max(o.Attempt, d.Attempt), StartHistory = o.StartHistory };
            })],
        };
    }
}
