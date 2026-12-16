using System.Globalization;
using Timing.Clock;

namespace Ybt.Server.Admin;

/// <summary>
/// Revizyon 71: merkezi yarış yönetimi — yarış aktarımı (YBT.exe), etkinleştirme, kontrol noktası ↔ bilgisayar ataması, saha görevi ve reader durumu.
/// <list type="bullet">
/// <item>Aktarılan yarış hiçbir Client'ın görevini DEĞİŞTİRMEZ; görev yalnızca Yönetici'nin etkinleştirdiği ve o bilgisayara atadığı yarıştır.</item>
/// <item>Bir bilgisayar aynı anda en çok BİR etkin yarışta olabilir.</item>
/// <item>Yarış sürerken aktarım, atama ve reader değişikliği reddedilir; Agent reader saatini değiştirmez.</item>
/// </list>
/// Reader rengi yalnızca <see cref="ReaderStatusStandard"/> ile hesaplanır (YBT.exe ve Agent ile aynı dosya).
/// </summary>
public sealed partial class RaceService(IAdminStore store, TimeProvider time, DeviceOptions options, ILogger<RaceService> log)
{
    public const string CheckSecondsKey = "clock_check_seconds";
    public const string ToleranceKey = "clock_tolerance_ms";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public static string Code(RaceState s) => s switch { RaceState.Active => "active", RaceState.Running => "running", RaceState.Finished => "finished", _ => "stored" };

    public static string Name(RaceState s) => s switch { RaceState.Active => "Etkin (başlamadı)", RaceState.Running => "Yarış sürüyor", RaceState.Finished => "Tamamlandı", _ => "Kayıtlı" };

    // ===================================================================== aktarım (YBT.exe)

    public async Task<CentralRace> UploadAsync(string uid, RaceUpload req, string by, string clientIp, CancellationToken ct)
    {
        uid = Uid(uid);
        var (name, date, organization) = Header(req.Name, req.Date, req.Organization);
        var def = Validate(uid, req.Distances ?? []);
        var now = Now;
        var old = await store.FindRaceAsync(uid, ct).ConfigureAwait(false);
        def = KeepOfficialStarts(def, old);   // Revizyon 82
        if (old is { IsLive: true })
            throw new StoreConflictException($"\"{old.Name}\" merkezi sunucuda şu durumda: {Name(old.State)}. Sahadaki görev değişmesin diye aktarım yapılmadı; önce Web Admin'den etkinliği kaldırın ya da yarışı bitirin.");
        var race = old is null
            ? new CentralRace(0, uid, name, date, organization, RaceState.Stored, def, 1, now, by, null, null, null)
            : old with { Name = name, RaceDate = date, Organization = organization, Definition = def, State = RaceState.Stored, UploadedUtc = now, UploadedBy = by, ConfigHash = "" };
        var saved = await store.SaveRaceAsync(race, Audit(by, clientIp, old is null ? "yaris-aktarildi" : "yaris-yeniden-aktarildi", name,
            $"{def.Distances.Count} mesafe, {def.Points.Count()} kontrol noktası. Yarış ETKİNLEŞTİRİLMEDİ; saha görevleri değişmedi.", now), ct).ConfigureAwait(false);
        // Yeni tanımda artık bulunmayan noktaların atamaları kaldırılır (aynı kimlikli noktalar korunur).
        var points = def.Points.Select(p => p.Uid).ToHashSet(StringComparer.Ordinal);
        foreach (var a in (await store.ListRaceAssignmentsAsync(ct).ConfigureAwait(false)).Where(a => a.RaceId == saved.Id && !points.Contains(a.PointUid)))
            await store.RemoveRaceAssignmentAsync(a.Id, Audit(by, clientIp, "yaris-atama-kaldirildi", name, "Kontrol noktası yeni aktarımda yok.", now), ct).ConfigureAwait(false);
        return saved;
    }

    /// <summary>YBT.exe resmi start verdi: etkin yarış "sürüyor" olur. Etkin olmayan yarışta hiçbir şey değişmez.</summary>
    public async Task<bool> MarkStartedAsync(string uid, string by, string clientIp, CancellationToken ct)
    {
        var race = await store.FindRaceAsync(Uid(uid), ct).ConfigureAwait(false);
        if (race is not { State: RaceState.Active }) return false;
        var now = Now;
        await store.SaveRaceAsync(race with { State = RaceState.Running, StartedUtc = now },
            Audit(by, clientIp, "yaris-basladi", race.Name, "YBT resmi start bildirdi; reader saati değiştirme ve görev değişikliği kilitlendi.", now), ct).ConfigureAwait(false);
        return true;
    }

    private static string Uid(string uid) =>
        Guid.TryParse(uid, out var g) && g != Guid.Empty ? g.ToString("D") : throw new AdminValidationException("Yarış kimliği geçersiz.");

    private static RaceDefinition Validate(string raceUid, IReadOnlyList<RaceDistanceDef> distances)
    {
        if (distances.Count is 0 or > 50) throw new AdminValidationException("Yarışta 1–50 mesafe olmalı.");
        var list = new List<RaceDistanceDef>();
        foreach (var d in distances)
        {
            if ((d.Points?.Count ?? 0) > 200) throw new AdminValidationException("Bir mesafede en çok 200 kontrol noktası olabilir.");
            list.Add(new RaceDistanceDef(SubUid(raceUid, d.Uid), AuthService.Clean(d.Name, 100, "Mesafe adı"), Metres(d.Meters),
                [.. (d.Points ?? []).Select(p => new RacePointDef(SubUid(raceUid, p.Uid), AuthService.Clean(p.Name, 100, "Kontrol noktası adı"),
                    p.Role is "start" or "finish" ? p.Role : "checkpoint", Metres(p.Meters)))],
                d.SharedStartFinish, AuthService.Clean(d.OfficialStart, 40, "Resmi start") is { Length: > 0 } st ? st : null)
            {
                // Revizyon 103: Min Lap (saniye); geçersiz değer reddedilir, eski YBT.exe göndermez (0).
                MinLapSeconds = d.MinLapSeconds is >= 0 and <= 86_400 ? d.MinLapSeconds : throw new AdminValidationException("En kısa geçerli derece (Min Lap) 0–86400 sn olmalı."),
            });
        }
        if (list.Select(d => d.Uid).Distinct(StringComparer.Ordinal).Count() != list.Count) throw new AdminValidationException("Mesafe kimlikleri benzersiz olmalı.");
        return new RaceDefinition(list);
    }

    private static double Metres(double m) => double.IsFinite(m) && m >= 0 ? m : throw new AdminValidationException("Mesafe değeri geçersiz.");

    private static string SubUid(string raceUid, string? uid) =>
        uid is { Length: > 0 and <= 64 } && uid.StartsWith(raceUid + "/", StringComparison.OrdinalIgnoreCase) && uid.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '/')
            ? uid.ToLowerInvariant() : throw new AdminValidationException("Mesafe / kontrol noktası kimliği geçersiz.");

    // ===================================================================== Web Admin

    public async Task<CentralRace> SetStateAsync(Actor actor, long id, RaceState target, int rowVersion, CancellationToken ct)
    {
        AuthService.RequireAdmin(actor);
        var race = await store.GetRaceAsync(id, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Yarış bulunamadı.");
        if (race.State == target) return race;
        bool allowed = (race.State, target) switch
        {
            (RaceState.Stored, RaceState.Active) or (RaceState.Finished, RaceState.Active) => true,
            (RaceState.Active, RaceState.Stored) or (RaceState.Active, RaceState.Running) => true,
            (RaceState.Running, RaceState.Finished) => true,
            _ => false,
        };
        if (!allowed)
        {
            throw new AdminValidationException($"Yarış \"{Name(race.State)}\" durumundan \"{Name(target)}\" durumuna geçirilemez."
                + (race.State == RaceState.Running ? " Önce yarışı bitirin." : ""));
        }
        if (target == RaceState.Active)
        {
            var all = await store.ListRaceAssignmentsAsync(ct).ConfigureAwait(false);
            foreach (var a in all.Where(a => a.RaceId == id)) await EnsureFreeAsync(a.ComputerId, id, ct).ConfigureAwait(false);
        }
        var now = Now;
        var next = race with
        {
            State = target, RowVersion = rowVersion,
            // Web Admin'den kaldırılan / bitirilen yarış YBT.exe'de "eşitlendi" görünmez.
            ConfigHash = target is RaceState.Stored or RaceState.Finished ? "" : race.ConfigHash,
            PublishedUtc = target == RaceState.Active ? now : race.PublishedUtc,
            ActivatedUtc = target == RaceState.Active ? now : race.ActivatedUtc,
            StartedUtc = target == RaceState.Running ? now : target == RaceState.Active ? null : race.StartedUtc,
            FinishedUtc = target == RaceState.Finished ? now : target == RaceState.Active ? null : race.FinishedUtc,
        };
        string action = target switch
        {
            RaceState.Active => "yaris-etkinlestirildi",
            RaceState.Running => "yaris-basladi",
            RaceState.Finished => "yaris-bitirildi",
            _ => "yaris-etkinligi-kaldirildi",
        };
        var saved = await store.SaveRaceAsync(next, Audit(actor, action, race.Name, $"{Name(race.State)} → {Name(target)}", now), ct).ConfigureAwait(false);
        log.LogInformation("Yarış durumu: {Race} {From} → {To}.", race.Name, race.State, target);
        return saved;
    }

    public async Task<RaceAssignment> AssignAsync(Actor actor, long raceId, string? pointUid, long computerId, CancellationToken ct)
    {
        AuthService.RequireAdmin(actor);
        var race = await store.GetRaceAsync(raceId, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Yarış bulunamadı.");
        NotRunning(race);
        var point = race.Definition.Points.FirstOrDefault(p => p.Uid == pointUid) ?? throw new AdminValidationException("Kontrol noktası bu yarışta yok.");
        var computer = await store.GetComputerAsync(computerId, ct).ConfigureAwait(false) ?? throw new AdminValidationException("Seçilen bilgisayar bulunamadı.");
        if (!computer.Enabled) throw new AdminValidationException($"\"{computer.Name}\" devre dışı; göreve atanamaz.");
        if (race.IsLive) await EnsureFreeAsync(computerId, raceId, ct).ConfigureAwait(false);
        var all = await store.ListRaceAssignmentsAsync(ct).ConfigureAwait(false);
        if (all.FirstOrDefault(a => a.RaceId == raceId && a.PointUid == point.Uid && a.ComputerId == computerId) is { } same) return same;
        var now = Now;
        var added = await store.AddRaceAssignmentAsync(new RaceAssignment(0, raceId, point.Uid, computerId, now, actor.UserName),
            Audit(actor, "yaris-atama", race.Name, $"{point.Name} ← {computer.Name}", now), ct).ConfigureAwait(false);
        await store.TouchRaceConfigAsync(raceId, now, ct).ConfigureAwait(false);
        return added;
    }

    public async Task UnassignAsync(Actor actor, long raceId, long assignmentId, CancellationToken ct)
    {
        AuthService.RequireAdmin(actor);
        var race = await store.GetRaceAsync(raceId, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Yarış bulunamadı.");
        NotRunning(race);
        var a = (await store.ListRaceAssignmentsAsync(ct).ConfigureAwait(false)).FirstOrDefault(x => x.Id == assignmentId && x.RaceId == raceId)
            ?? throw new StoreNotFoundException("Atama bulunamadı.");
        string pc = (await store.GetComputerAsync(a.ComputerId, ct).ConfigureAwait(false))?.Name ?? "?";
        string point = race.Definition.Points.FirstOrDefault(p => p.Uid == a.PointUid)?.Name ?? a.PointUid;
        await store.RemoveRaceAssignmentAsync(a.Id, Audit(actor, "yaris-atama-kaldirildi", race.Name, $"{point} ← {pc}", Now), ct).ConfigureAwait(false);
        await store.TouchRaceConfigAsync(raceId, Now, ct).ConfigureAwait(false);
    }

    private static void NotRunning(CentralRace race)
    {
        if (race.State == RaceState.Running) throw new AdminValidationException($"\"{race.Name}\" sürüyor; yarış sırasında görev değiştirilemez.");
    }

    private async Task EnsureFreeAsync(long computerId, long raceId, CancellationToken ct)
    {
        var other = await LiveRaceOfAsync(store, computerId, ct, except: raceId).ConfigureAwait(false);
        if (other is null) return;
        string pc = (await store.GetComputerAsync(computerId, ct).ConfigureAwait(false))?.Name ?? "?";
        throw new AdminValidationException($"\"{pc}\" zaten etkin olan \"{other.Name}\" yarışında görevli; bir bilgisayar aynı anda yalnızca bir etkin yarışta olabilir.");
    }

    /// <summary>Bilgisayarın görevli olduğu etkin / süren yarış (yoksa null).</summary>
    public static async Task<CentralRace?> LiveRaceOfAsync(IAdminStore store, long computerId, CancellationToken ct, long except = 0)
    {
        var ids = (await store.ListRaceAssignmentsAsync(ct).ConfigureAwait(false)).Where(a => a.ComputerId == computerId && a.RaceId != except).Select(a => a.RaceId).ToHashSet();
        if (ids.Count == 0) return null;
        return (await store.ListRacesAsync(ct).ConfigureAwait(false)).Where(r => r.IsLive && ids.Contains(r.Id))
            .OrderByDescending(r => r.State).ThenByDescending(r => r.ActivatedUtc).FirstOrDefault();
    }

    /// <summary>Yarış sürerken görevli bilgisayarın / reader'ının kaydı değiştirilemez.</summary>
    public static async Task EnsureNotRunningAsync(IAdminStore store, IEnumerable<long?> computerIds, CancellationToken ct)
    {
        foreach (long id in computerIds.OfType<long>().Distinct())
        {
            if (await LiveRaceOfAsync(store, id, ct).ConfigureAwait(false) is { State: RaceState.Running } race)
                throw new AdminValidationException($"\"{race.Name}\" sürüyor ve bu bilgisayar görevli; yarış sırasında cihaz ataması değiştirilemez.");
        }
    }

    // ===================================================================== saha görevi

    /// <summary>Agent'a giden görev (heartbeat yanıtı). Etkin yarışı olmayan bilgisayar: raceState "none", race null.</summary>
    public async Task<(string State, object? Task)> TaskForAsync(long computerId, CancellationToken ct)
    {
        var race = await LiveRaceOfAsync(store, computerId, ct).ConfigureAwait(false);
        if (race is null) return ("none", null);
        string pcUid = (await store.GetComputerAsync(computerId, ct).ConfigureAwait(false))?.DeviceUid.ToLowerInvariant() ?? "";
        var mine = (await store.ListRaceAssignmentsAsync(ct).ConfigureAwait(false)).Where(a => a.RaceId == race.Id && a.ComputerId == computerId)
            .Select(a => a.PointUid).ToHashSet(StringComparer.Ordinal);
        return (Code(race.State), new
        {
            raceUid = race.RaceUid,
            raceName = race.Name,
            raceDate = race.RaceDate,
            distances = race.Definition.Distances.Where(d => d.Points.Any(p => mine.Contains(p.Uid))).Select(d => d.Name),
            points = race.Definition.Points.Where(p => mine.Contains(p.Uid)).Select(p => p.Name),
            // Revizyon 73: yapılandırma revizyonu (Agent görevi yerel diske kaydedince bu sayıyla onaylar) ve hangi reader hangi noktada.
            revision = race.ConfigRevision,
            readerPoints = (race.Definition.Plan ?? []).Where(i => i.ComputerUid == pcUid && mine.Contains(i.PointUid))
                .SelectMany(i => i.Readers.Where(r => r.Uid.Length > 0).Select(r => new { readerUid = r.Uid, pointUid = i.PointUid })),
            // Revizyon 82: bu bilgisayarın mesafelerinin resmi startları (mesafe ve yarış grubu; yalnızca bilgi — Agent zamanlama yapmaz).
            officialStarts = race.Definition.Distances.Where(d => d.Points.Any(p => mine.Contains(p.Uid))).SelectMany(d =>
                (d.OfficialStart is { } s ? new[] { new { distance = d.Name, group = (string?)null, start = s } } : [])
                .Concat((d.GroupStarts ?? []).Select(g => new { distance = d.Name, group = (string?)g.Name, start = g.Start }))),
            // Revizyon 84: mesafelerin güncel yarış denemesi ("Yarışı Sıfırla" sonrası artar; yeniden bağlanan saha bilgisayarı güncel denemeyi alır).
            attempts = race.Definition.Distances.Where(d => d.Points.Any(p => mine.Contains(p.Uid))).Select(d => new { distance = d.Name, attempt = Math.Max(1, d.Attempt) }),
            // Revizyon 103: Agent'ın yerel GEÇEN SPORCU sayımı için mesafe kimliği, Min Lap, ortak halı, resmi startlar ve bu bilgisayarın nokta rolleri;
            // chip listesinin özeti (liste ayrı uç noktadan, yalnızca özet değişince alınır).
            distanceDefs = TaskDistances(race.Definition, mine),
            chipMapHash = await TaskChipMapHashAsync(race, mine, ct).ConfigureAwait(false),
        });
    }

    // ===================================================================== reader durumu ve saat ayarı

    /// <summary>Agent'ın bildirdiği durumlar — yalnızca KENDİ bilgisayarına atanmış reader'lar kabul edilir.</summary>
    public async Task ReportFromComputerAsync(long computerId, IReadOnlyList<ReaderStatusReport>? reports, CancellationToken ct)
    {
        if (reports is null || reports.Count == 0) return;
        var readers = (await store.ListReadersAsync(ct).ConfigureAwait(false)).Where(r => r.ComputerId == computerId).ToDictionary(r => r.DeviceUid, StringComparer.OrdinalIgnoreCase);
        var now = Now;
        await store.SaveReaderStatusAsync([.. reports.Take(64).Where(x => x.DeviceUid is not null && readers.ContainsKey(x.DeviceUid))
            .Select(x => Record(readers[x.DeviceUid!].Id, computerId, x, now))], ct).ConfigureAwait(false);
    }

    /// <summary>YBT.exe'nin doğrudan bağlı reader'ları. Aynı reader için güncel Agent bildirimi varsa o korunur.</summary>
    public async Task<int> ReportFromMainAsync(IReadOnlyList<ReaderStatusReport>? reports, CancellationToken ct)
    {
        if (reports is null || reports.Count == 0) return 0;
        var readers = (await store.ListReadersAsync(ct).ConfigureAwait(false)).ToDictionary(r => r.DeviceUid, StringComparer.OrdinalIgnoreCase);
        var current = (await store.ListReaderStatusAsync(ct).ConfigureAwait(false)).ToDictionary(s => s.ReaderId);
        var now = Now;
        var list = reports.Take(64).Where(x => x.DeviceUid is not null && readers.TryGetValue(x.DeviceUid, out var r)
                && !(current.TryGetValue(r.Id, out var s) && s.ComputerId is not null && now - s.ReportedUtc <= options.OnlineWindow))
            .Select(x => Record(readers[x.DeviceUid!].Id, null, x, now)).ToList();
        await store.SaveReaderStatusAsync(list, ct).ConfigureAwait(false);
        return list.Count;
    }

    private static ReaderStatusRecord Record(long readerId, long? computerId, ReaderStatusReport x, DateTime now)
    {
        static double? Ok(double? v) => v is { } d && double.IsFinite(d) ? d : null;
        string detail = new([.. (x.Detail ?? "").Where(ch => !char.IsControl(ch)).Take(300)]);
        DateTime? measured = x.MeasuredUtc is { } m ? DateTime.SpecifyKind(m.Kind == DateTimeKind.Local ? m.ToUniversalTime() : m, DateTimeKind.Utc) : null;
        // Bağlı olmayan reader'ın saati doğrulanmış olamaz.
        return new(readerId, computerId, now, x.Connected, x.Connected && x.ClockVerified, Ok(x.OffsetMs), Ok(x.DriftMs), Ok(x.UncertaintyMs), measured, detail);
    }

    /// <summary>READER RENK STANDARDI: bildirim güncel ve reader'ın şimdiki bilgisayarından (ya da YBT.exe'den) geliyorsa renk; yoksa SİYAH.</summary>
    public ReaderLightColor ColorOf(Reader reader, ReaderStatusRecord? s) =>
        ReaderStatusStandard.FromRemote(IsCurrent(reader, s), s is { Connected: true }, s is { ClockVerified: true });

    public bool IsCurrent(Reader reader, ReaderStatusRecord? s) =>
        s is not null && reader.Enabled && Now - s.ReportedUtc <= options.OnlineWindow && (s.ComputerId is null || s.ComputerId == reader.ComputerId);

    /// <summary>Reader Id → Web Admin / YBT.exe durum görünümü.</summary>
    public async Task<IReadOnlyDictionary<long, object>> StatusViewAsync(CancellationToken ct)
    {
        var status = (await store.ListReaderStatusAsync(ct).ConfigureAwait(false)).ToDictionary(s => s.ReaderId);
        var result = new Dictionary<long, object>();
        foreach (var r in await store.ListReadersAsync(ct).ConfigureAwait(false)) result[r.Id] = StatusDto(r, status.GetValueOrDefault(r.Id));
        return result;
    }

    public object StatusDto(Reader reader, ReaderStatusRecord? s)
    {
        var color = ColorOf(reader, s);
        bool current = IsCurrent(reader, s);
        return new
        {
            color = ReaderStatusStandard.Code(color),
            text = ReaderStatusStandard.Name(color),
            current,
            reportedUtc = s?.ReportedUtc,
            connected = current && s!.Connected,
            clockVerified = color == ReaderLightColor.Green,
            driftMs = current ? s!.DriftMs : null,
            uncertaintyMs = current ? s!.UncertaintyMs : null,
            measuredUtc = current ? s!.MeasuredUtc : null,
            detail = current ? s!.Detail : s is null ? "Henüz durum bildirilmedi." : "Güncel bilgi yok (son bildirim eski); son renk gösterilmez.",
        };
    }

    public async Task<ClockSettings> ClockSettingsAsync(CancellationToken ct)
    {
        static int Parse(string? v, int fallback) => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : fallback;
        return new(Parse(await store.GetMetaAsync(CheckSecondsKey, ct).ConfigureAwait(false), ClockSettings.Default.CheckSeconds),
            Parse(await store.GetMetaAsync(ToleranceKey, ct).ConfigureAwait(false), ClockSettings.Default.ToleranceMs));
    }

    public async Task<ClockSettings> SaveClockSettingsAsync(Actor actor, ClockSettings s, CancellationToken ct)
    {
        AuthService.RequireAdmin(actor);
        if (s.CheckSeconds is < 10 or > 600) throw new AdminValidationException("Saat denetim aralığı 10–600 saniye olmalı.");
        if (s.ToleranceMs is < 50 or > 5000) throw new AdminValidationException("Saat toleransı 50–5000 ms olmalı.");
        var audit = Audit(actor, "saat-denetimi-ayari", "", $"Denetim aralığı {s.CheckSeconds} sn, tolerans {s.ToleranceMs} ms", Now);
        await store.SetMetaAsync([(CheckSecondsKey, s.CheckSeconds.ToString(CultureInfo.InvariantCulture)), (ToleranceKey, s.ToleranceMs.ToString(CultureInfo.InvariantCulture))],
            audit, ct).ConfigureAwait(false);
        return s;
    }

    private static AuditEntry Audit(Actor actor, string action, string target, string detail, DateTime now) =>
        new(0, now, actor.UserName, action, target, detail, actor.ClientIp, true);

    private static AuditEntry Audit(string by, string ip, string action, string target, string detail, DateTime now) =>
        new(0, now, by, action, target, detail, ip, true);
}
