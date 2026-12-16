using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace Ybt.Server.Admin;

/// <summary>
/// Revizyon 73: YBT.exe'nin yarışı TEK işlemle göndermesi ve saha görevlerinin kendiliğinden dağıtılması (<c>races:publish</c> yetkili anahtar).
/// <list type="bullet">
/// <item>Aynı yarış kimliği aynı kaydı günceller; içerik aynıysa yapılandırma revizyonu ARTMAZ (yineleme / zaman aşımı mükerrer kayıt üretmez).</item>
/// <item>Başka bir etkin / süren yarış varsa HİÇBİR ŞEY değişmez; çakışma bildirilir.</item>
/// <item>Yarış sürerken kontrol noktası ↔ bilgisayar ↔ reader görevleri değiştirilemez (önceki chip kayıtları yanlış noktaya bağlanmasın).</item>
/// <item>Yayımlama resmi start DEĞİLDİR; "sürüyor" durumu yalnızca YBT.exe resmi start bildirirse oluşur.</item>
/// <item>"Sunucuya ulaştı" ile "saha bilgisayarı görevi aldı" ayrıdır: ikincisi yalnızca Agent'ın alındı onayıyla (<see cref="TaskReceipt"/>).</item>
/// </list>
/// </summary>
public sealed partial class RaceService
{
    public async Task<PublishOutcome> PublishAsync(string uid, RacePublish req, string by, string clientIp, CancellationToken ct)
    {
        uid = Uid(uid);
        var (name, date, organization) = Header(req.Name, req.Date, req.Organization);
        var plan = Plan(uid, req.Assignments ?? []);
        var def = Validate(uid, req.Distances ?? []) with { Plan = plan };
        // Revizyon 103: chip listesi (gönderildiyse) yazmadan ÖNCE doğrulanır; yapılandırma özetine / revizyonuna girmez (saha görevi yeniden dağıtılmaz).
        var chipMap = req.ChipMap is { } cm ? ChipMapOf(def, cm) : ((List<RaceChipAthlete>, int)?)null;
        var now = Now;

        var computers = await store.ListComputersAsync(ct).ConfigureAwait(false);
        var readers = await store.ListReadersAsync(ct).ConfigureAwait(false);
        var problems = InventoryProblems(def, plan, computers, readers);
        var old = await store.FindRaceAsync(uid, ct).ConfigureAwait(false);
        foreach (var other in (await store.ListRacesAsync(ct).ConfigureAwait(false)).Where(r => r.IsLive && r.RaceUid != uid))
        {
            problems.Add(new("Yarış çakışması", $"\"{other.Name}\" ({other.RaceDate}) merkezi sunucuda hâlâ \"{Name(other.State)}\" durumunda. O yarış değiştirilmedi; "
                + "önce Web Admin → Yarışlar'dan bitirin ya da etkinliğini kaldırın."));
        }
        if (old is { State: RaceState.Finished })
        {
            problems.Add(new("Yarış tamamlanmış", $"\"{old.Name}\" merkezi sunucuda tamamlandı olarak işaretli. Yeniden dağıtmak için Web Admin → Yarışlar'dan \"Etkinleştir\" deyin."));
        }
        bool underway = old is { IsLive: true } && (old.State == RaceState.Running || req.OfficialStart);
        if (underway && await TasksDifferAsync(old!, plan, computers, ct).ConfigureAwait(false))
        {
            problems.Add(new("Yarış sürüyor", "Yarış sırasında kontrol noktası, bilgisayar ve reader görevleri değiştirilemez; önceki chip kayıtları yanlış noktaya bağlanabilirdi."));
        }

        string hash = Hash(name, date, organization, def);
        def = KeepOfficialStarts(def, old);   // Revizyon 82: kayıtlı resmi startlar yeniden yayımlamada silinmez
        bool sameConfig = old is not null && old.ConfigHash == hash;
        var target = req.OfficialStart || old is { State: RaceState.Running } ? RaceState.Running : RaceState.Active;
        bool changed = !sameConfig || old!.State != target;
        var existing = old is null ? null : new ExistingRace(old.Name, old.RaceDate, Code(old.State), old.ConfigRevision);
        if (problems.Count > 0 || req.CheckOnly) return new(problems, old, changed, existing);
        if (!changed && JsonSerializer.Serialize(old!.Definition) == JsonSerializer.Serialize(def))
        {
            if (chipMap is { } same) await SaveChipMapAsync(old, same, by, clientIp, ct).ConfigureAwait(false);
            return new([], old, false, existing);
        }

        int revision = sameConfig ? old!.ConfigRevision : (old?.ConfigRevision ?? 0) + 1;
        var race = (old ?? new CentralRace(0, uid, name, date, organization, target, def, 1, now, by, null, null, null)) with
        {
            Name = name, RaceDate = date, Organization = organization, Definition = def, State = target,
            UploadedUtc = now, UploadedBy = by, ConfigRevision = revision, ConfigHash = hash,
            PublishedUtc = changed ? now : old!.PublishedUtc,
            ActivatedUtc = old is { IsLive: true } ? old.ActivatedUtc : now,
            StartedUtc = target == RaceState.Running ? old?.StartedUtc ?? now : null,
            FinishedUtc = null,
        };
        var ids = computers.ToDictionary(c => c.DeviceUid, c => c.Id, StringComparer.OrdinalIgnoreCase);
        var assignments = plan.Where(p => p.ComputerUid.Length > 0).Select(p => new RaceAssignment(0, race.Id, p.PointUid, ids[p.ComputerUid], now, by))
            .DistinctBy(a => (a.PointUid, a.ComputerId)).ToList();
        int pcs = assignments.Select(a => a.ComputerId).Distinct().Count();
        var saved = await store.PublishRaceAsync(race, assignments, Audit(by, clientIp, old is null ? "yaris-gonderildi" : "yaris-guncellendi", name,
            $"Yapılandırma revizyonu {revision}; {def.Distances.Count} mesafe, {def.Points.Count()} nokta, {pcs} saha bilgisayarına görev. "
            + (target == RaceState.Running ? "Resmi start verilmiş." : "Resmi start verilmedi."), now), ct).ConfigureAwait(false);
        log.LogInformation("Yarış yayımlandı: {Race} revizyon {Revision}, {Count} bilgisayar.", name, revision, pcs);
        if (chipMap is { } map) await SaveChipMapAsync(saved, map, by, clientIp, ct).ConfigureAwait(false);
        return new([], saved, changed, existing);
    }

    internal static (string Name, string Date, string Organization) Header(string? rawName, string? rawDate, string? rawOrganization)
    {
        string name = AuthService.Clean(rawName, 200, "Yarış adı");
        if (name.Length == 0) throw new AdminValidationException("Yarış adı boş olamaz.");
        string date = AuthService.Clean(rawDate, 10, "Yarış tarihi");
        if (date.Length > 0 && !DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            throw new AdminValidationException("Yarış tarihi yyyy-AA-gg biçiminde olmalı.");
        return (name, date, AuthService.Clean(rawOrganization, 200, "Organizasyon"));
    }

    private static List<RacePlanItem> Plan(string raceUid, IReadOnlyList<RacePlanItem> items)
    {
        if (items.Count > 500) throw new AdminValidationException("En çok 500 görev gönderilebilir.");
        var list = new List<RacePlanItem>();
        foreach (var i in items)
        {
            string pc = (i.ComputerUid ?? "").Trim().ToLowerInvariant();
            if (pc.Length > 64 || (i.Readers?.Count ?? 0) > 64) throw new AdminValidationException("Görev bilgisi geçersiz.");
            list.Add(new(SubUid(raceUid, i.PointUid), pc, AuthService.Clean(i.ComputerName, 100, "Bilgisayar adı"),
                [.. (i.Readers ?? []).Select(r => new RacePlanReader((r.Uid ?? "").Trim().ToLowerInvariant(), AuthService.Clean(r.Name, 100, "Reader adı")))
                    .OrderBy(r => r.Name, StringComparer.Ordinal).ThenBy(r => r.Uid, StringComparer.Ordinal)]));
        }
        return [.. list.OrderBy(i => i.PointUid, StringComparer.Ordinal).ThenBy(i => i.ComputerUid, StringComparer.Ordinal)];
    }

    /// <summary>Görevlerin merkezi envanterle denetimi. Kapalı (çevrimdışı) bilgisayar sorun DEĞİLDİR; görevi açılınca alır.</summary>
    private static List<PublishProblem> InventoryProblems(RaceDefinition def, IReadOnlyList<RacePlanItem> plan, IReadOnlyList<Computer> computers, IReadOnlyList<Reader> readers)
    {
        var problems = new List<PublishProblem>();
        var byPc = computers.ToDictionary(c => c.DeviceUid, StringComparer.OrdinalIgnoreCase);
        var byReader = readers.ToDictionary(r => r.DeviceUid, StringComparer.OrdinalIgnoreCase);
        var points = def.Points.ToDictionary(p => p.Uid, StringComparer.Ordinal);
        foreach (var i in plan)
        {
            if (!points.TryGetValue(i.PointUid, out var point))
            {
                problems.Add(new(i.ComputerName, "Görev, yarışta olmayan bir kontrol noktasına bağlı."));
                continue;
            }
            if (i.ComputerUid.Length == 0) continue;   // ana makine: doğrudan bağlı reader'lar sunucudan bağımsızdır
            string where = string.Join(", ", def.Distances.Where(d => d.Points.Any(p => p.Uid == point.Uid)).Select(d => d.Name)) + " / " + point.Name;
            if (!byPc.TryGetValue(i.ComputerUid, out var pc))
            {
                problems.Add(new(where, $"\"{i.ComputerName}\" bilgisayarı merkezi envanterde yok."));
                continue;
            }
            if (!pc.Enabled) problems.Add(new(where, $"\"{pc.Name}\" bilgisayarı merkezi envanterde devre dışı."));
            if (i.Readers.Count == 0) problems.Add(new(where, $"\"{pc.Name}\" bilgisayarı için reader seçilmemiş."));
            foreach (var r in i.Readers)
            {
                if (r.Uid.Length == 0 || !byReader.TryGetValue(r.Uid, out var reader)) problems.Add(new(where, $"\"{r.Name}\" reader'ı merkezi envanterde yok."));
                else if (!reader.Enabled) problems.Add(new(where, $"\"{reader.Name}\" reader'ı merkezi envanterde devre dışı."));
                else if (reader.ComputerId != pc.Id)
                {
                    string owner = computers.FirstOrDefault(c => c.Id == reader.ComputerId)?.Name is { } n ? $"\"{n}\" bilgisayarına bağlı" : "hiçbir bilgisayara bağlı değil";
                    problems.Add(new(where, $"\"{reader.Name}\" reader'ı merkezi envanterde {owner}; yarışta \"{pc.Name}\" seçili."));
                }
            }
        }
        foreach (var twice in plan.SelectMany(i => i.Readers.Where(r => r.Uid.Length > 0).Select(r => (r.Uid, r.Name, i.PointUid))).GroupBy(x => x.Uid)
                     .Where(g => g.Select(x => x.PointUid).Distinct().Count() > 1))
        {
            problems.Add(new(twice.First().Name, "Aynı reader birden çok kontrol noktasına atanmış."));
        }
        return problems;
    }

    private async Task<bool> TasksDifferAsync(CentralRace old, IReadOnlyList<RacePlanItem> plan, IReadOnlyList<Computer> computers, CancellationToken ct)
    {
        var uids = computers.ToDictionary(c => c.Id, c => c.DeviceUid.ToLowerInvariant());
        var before = (await store.ListRaceAssignmentsAsync(ct).ConfigureAwait(false)).Where(a => a.RaceId == old.Id)
            .Select(a => a.PointUid + "|" + uids.GetValueOrDefault(a.ComputerId)).ToHashSet(StringComparer.Ordinal);
        if (!before.SetEquals(plan.Where(i => i.ComputerUid.Length > 0).Select(i => i.PointUid + "|" + i.ComputerUid))) return true;
        // Reader'lar yalnızca önceki yapılandırma da YBT.exe'den geldiyse karşılaştırılabilir.
        if (old.Definition.Plan is not { } was) return false;
        static IEnumerable<string> Keys(IReadOnlyList<RacePlanItem> p) => p.Where(i => i.ComputerUid.Length > 0).SelectMany(i => i.Readers.Select(r => i.PointUid + "|" + r.Uid));
        return !Keys(was).ToHashSet(StringComparer.Ordinal).SetEquals(Keys(plan));
    }

    /// <summary>Yapılandırma özeti. Resmi start saati dahil DEĞİLDİR (start verilmesi saha görevini yeniden dağıtmaz).</summary>
    private static string Hash(string name, string date, string organization, RaceDefinition def) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            name, date, organization, distances = def.Distances.Select(d => d with { OfficialStart = null, GroupStarts = null, Attempt = 0, StartHistory = null }), plan = def.Plan,
        }))).ToLowerInvariant();

    // ===================================================================== görev alındı onayı ve dağıtım durumu

    /// <summary>Agent görevi yerel diske güvenle kaydettiğini bildirdi. Yalnızca KENDİ bilgisayarının şimdiki görevi için kabul edilir.</summary>
    public async Task ReceiveAsync(DeviceCredential cred, TaskAck? ack, CancellationToken ct)
    {
        if (ack?.RaceUid is not { Length: > 0 } uid || ack.Revision < 0) return;
        if (await LiveRaceOfAsync(store, cred.ComputerId, ct).ConfigureAwait(false) is not { } race || race.RaceUid != uid || ack.Revision > race.ConfigRevision) return;
        await store.SaveTaskReceiptAsync(new(cred.ComputerId, cred.Id, uid, ack.Revision, Now), ct).ConfigureAwait(false);
    }

    /// <summary>Yarışta görevli saha bilgisayarları ve her birinin GERÇEK durumu.</summary>
    public IReadOnlyList<object> ComputerTasks(CentralRace race, RaceViewData v)
    {
        var result = new List<object>();
        foreach (var g in v.Assignments.Where(a => a.RaceId == race.Id).GroupBy(a => a.ComputerId))
        {
            if (v.Computers.FirstOrDefault(c => c.Id == g.Key) is not { } pc) continue;
            var cred = v.Credentials.FirstOrDefault(c => c.ComputerId == pc.Id);
            var connection = DeviceService.ConnectionOf(cred, Now, options.OnlineWindow);
            var receipt = v.Receipts.FirstOrDefault(r => r.ComputerId == pc.Id && r.RaceUid == race.RaceUid && cred is not null && r.CredentialId == cred.Id);
            bool received = race.IsLive && receipt is not null && receipt.Revision == race.ConfigRevision;
            // "sent": yayımdan sonra heartbeat yanıtı gitti ama alındı onayı henüz gelmedi.
            string task = !race.IsLive ? "none" : received ? "received"
                : cred?.LastHeartbeatUtc is { } hb && race.PublishedUtc is { } pub && hb >= pub ? "sent" : "waiting";
            var uids = g.Select(a => a.PointUid).ToHashSet(StringComparer.Ordinal);
            result.Add(new
            {
                computerId = pc.Id, computerUid = pc.DeviceUid, name = pc.Name, enabled = pc.Enabled,
                connection = connection switch { DeviceConnection.Online => "online", DeviceConnection.Offline => "offline", _ => "unpaired" },
                lastHeartbeatUtc = cred?.LastHeartbeatUtc,
                task, receivedUtc = received ? receipt!.ReceivedUtc : (DateTime?)null, receivedRevision = receipt?.Revision,
                points = race.Definition.Points.Where(p => uids.Contains(p.Uid)).Select(p => new { uid = p.Uid, name = p.Name }),
                readers = v.Readers.Where(x => x.ComputerId == pc.Id && x.Enabled).Select(x => new
                {
                    deviceUid = x.DeviceUid, name = x.Name, status = StatusDto(x, v.Status.GetValueOrDefault(x.Id)),
                }),
            });
        }
        return result;
    }

    public async Task<RaceViewData> ViewDataAsync(CancellationToken ct) => new(
        await store.ListComputersAsync(ct).ConfigureAwait(false),
        await store.ListReadersAsync(ct).ConfigureAwait(false),
        (await store.ListReaderStatusAsync(ct).ConfigureAwait(false)).ToDictionary(s => s.ReaderId),
        await store.ListRaceAssignmentsAsync(ct).ConfigureAwait(false),
        await store.ListActiveCredentialsAsync(ct).ConfigureAwait(false),
        await store.ListTaskReceiptsAsync(ct).ConfigureAwait(false));

    /// <summary>YBT.exe'nin gösterdiği dağıtım durumu (kişisel veri yok). Yarış sunucuda yoksa null.</summary>
    public async Task<object?> StatusOfAsync(string uid, CancellationToken ct)
    {
        if (await store.FindRaceAsync(Uid(uid), ct).ConfigureAwait(false) is not { } race) return null;
        return new
        {
            raceUid = race.RaceUid, name = race.Name, date = race.RaceDate, state = Code(race.State), stateName = Name(race.State),
            revision = race.ConfigRevision, published = race.ConfigHash.Length > 0, publishedUtc = race.PublishedUtc, uploadedUtc = race.UploadedUtc,
            computers = ComputerTasks(race, await ViewDataAsync(ct).ConfigureAwait(false)),
        };
    }
}

public sealed record RaceViewData(IReadOnlyList<Computer> Computers, IReadOnlyList<Reader> Readers, IReadOnlyDictionary<long, ReaderStatusRecord> Status,
    IReadOnlyList<RaceAssignment> Assignments, IReadOnlyList<DeviceCredential> Credentials, IReadOnlyList<TaskReceipt> Receipts);

/// <summary>Gönderimi engelleyen sorun: <paramref name="Where"/> = mesafe / kontrol noktası / cihaz.</summary>
public sealed record PublishProblem(string Where, string Text);

public sealed record ExistingRace(string Name, string Date, string State, int Revision);

public sealed record PublishOutcome(IReadOnlyList<PublishProblem> Problems, CentralRace? Race, bool Changed, ExistingRace? Existing);
