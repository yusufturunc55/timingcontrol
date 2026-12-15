using System.Text.Json;
using Timing.Clock;

namespace Ybt.Server.Admin;

/// <summary>
/// Revizyon 96 (2. aşama): Web Admin "Uzaktan Yönetim" bilgisayar listesi ve ayrıntısı. Salt okunur.
/// Kural: çevrimdışı bilgisayarın sağlık / sayaç bilgisi "son bilinen" olarak işaretlenir (güncel gösterilmez); ölçülmeyen değer null kalır.
/// Reader rengi ORTAK kuraldan (<see cref="RaceService.StatusDto"/>, READER RENK STANDARDI); turuncu yalnızca YBT.exe'nin güncel canlı bildiriminde
/// reader "Start Vermeye Hazır" ise ve reader zaten YEŞİL ise gösterilir.
/// </summary>
public sealed class RemoteViewService(IAdminStore store, TimeProvider time, DeviceOptions options, RaceService races, ILogger<RemoteViewService> log)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// YBT.exe canlı bildiriminin "Start Vermeye Hazır" bilgisi bu süreden eskiyse turuncu gösterilmez (YBT.exe değişmeyen görüntüyü 60 sn'de bir,
    /// değişince 10 sn içinde gönderir; hazırlık iptali içerik değişikliğidir).
    /// </summary>
    public static readonly TimeSpan StartReadyFresh = TimeSpan.FromSeconds(90);

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private sealed record Context(IReadOnlyList<Computer> Computers, IReadOnlyList<Reader> Readers, IReadOnlyDictionary<long, DeviceCredential> Credentials,
        IReadOnlyDictionary<long, DeviceHealthRecord> Health, IReadOnlyDictionary<long, DeviceTransferRecord> Transfers, IReadOnlyList<CentralRace> Races,
        IReadOnlyList<RaceAssignment> Assignments, IReadOnlyDictionary<long, ReaderStatusRecord> Status, IReadOnlySet<string> StartReady,
        IReadOnlyList<DeviceCommand> Active);

    private async Task<Context> LoadAsync(CancellationToken ct)
    {
        var computers = await store.ListComputersAsync(ct).ConfigureAwait(false);
        var readers = await store.ListReadersAsync(ct).ConfigureAwait(false);
        var creds = (await store.ListActiveCredentialsAsync(ct).ConfigureAwait(false)).GroupBy(c => c.ComputerId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.LastHeartbeatUtc).First());
        var health = (await store.ListDeviceHealthAsync(ct).ConfigureAwait(false)).ToDictionary(h => h.ComputerId);
        var transfers = (await store.ListDeviceTransfersAsync(ct).ConfigureAwait(false)).ToDictionary(t => t.ComputerId);
        var raceList = await store.ListRacesAsync(ct).ConfigureAwait(false);
        var assignments = await store.ListRaceAssignmentsAsync(ct).ConfigureAwait(false);
        var status = (await store.ListReaderStatusAsync(ct).ConfigureAwait(false)).ToDictionary(s => s.ReaderId);
        var ready = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var race in raceList.Where(r => r.IsLive))
        {
            var snap = await store.GetLiveSnapshotAsync(race.Id, ct).ConfigureAwait(false);
            if (snap is null || Now - snap.ReceivedUtc > StartReadyFresh) continue;
            try
            {
                foreach (var uid in JsonSerializer.Deserialize<LiveSnapshotUpload>(snap.Content, Json)?.StartReady ?? []) ready.Add(uid);
            }
            catch (JsonException ex)
            {
                log.LogWarning("Canlı anlık görüntü okunamadı (yarış {Race}): {Message}", race.Id, ex.Message);
            }
        }
        var active = await store.ListActiveCommandsAsync(ct).ConfigureAwait(false);
        return new(computers, readers, creds, health, transfers, raceList, assignments, status, ready, active);
    }

    public async Task<object> ComputersAsync(CancellationToken ct)
    {
        var x = await LoadAsync(ct).ConfigureAwait(false);
        var rows = x.Computers.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).Select(c => ComputerDto(x, c, detail: false)).ToList();
        return new
        {
            generatedUtc = Now,
            onlineWindowSeconds = (int)options.OnlineWindow.TotalSeconds,
            computers = rows,
            catalog = Catalog(),
            note = "Durum bilgileri Agent'ın heartbeat bildiriminden gelir. Çevrimdışı bilgisayarın bilgileri \"son bilinen\" olarak gösterilir ve güncel değildir.",
        };
    }

    public async Task<object> ComputerAsync(long id, CancellationToken ct)
    {
        var x = await LoadAsync(ct).ConfigureAwait(false);
        var pc = x.Computers.FirstOrDefault(c => c.Id == id) ?? throw new StoreNotFoundException("Bilgisayar bulunamadı.");
        return ComputerDto(x, pc, detail: true);
    }

    public static IReadOnlyList<object> Catalog() => [.. RemoteCommands.All.Select(s => (object)new
    {
        code = s.Code,
        name = s.Name,
        group = s.Group,
        needsReader = s.NeedsReader,
        risky = s.Risk == CommandRisk.Risky,
        forbiddenWhileRunning = s.ForbiddenWhileRunning,
        maxExpirySeconds = (int)s.MaxExpiry.TotalSeconds,
        warning = s.Warning,
    })];

    private object ComputerDto(Context x, Computer c, bool detail)
    {
        var now = Now;
        x.Credentials.TryGetValue(c.Id, out var cred);
        var connection = DeviceService.ConnectionOf(cred, now, options.OnlineWindow);
        bool online = connection == DeviceConnection.Online;
        var race = LiveRace(x, c.Id);
        var mine = race is null ? new HashSet<string>() : x.Assignments.Where(a => a.RaceId == race.Id && a.ComputerId == c.Id).Select(a => a.PointUid).ToHashSet(StringComparer.Ordinal);
        var points = race?.Definition.Points.Where(p => mine.Contains(p.Uid)).Select(p => p.Name).ToList() ?? [];
        var distances = race?.Definition.Distances.Where(d => d.Points.Any(p => mine.Contains(p.Uid))).Select(d => d.Name).ToList() ?? [];
        DeviceHealthReport? health = null;
        DateTime? healthUtc = null;
        if (x.Health.TryGetValue(c.Id, out var h))
        {
            try
            {
                health = JsonSerializer.Deserialize<DeviceHealthReport>(h.Content, Json);
                healthUtc = h.ReportedUtc;
            }
            catch (JsonException ex)
            {
                log.LogWarning("Sağlık bildirimi okunamadı (bilgisayar {Id}): {Message}", c.Id, ex.Message);
            }
        }
        var paused = new HashSet<string>(health?.PausedReaders ?? [], StringComparer.OrdinalIgnoreCase);
        bool healthCurrent = online && healthUtc is { } hu && now - hu <= options.OnlineWindow;
        x.Transfers.TryGetValue(c.Id, out var tr);
        bool trCurrent = online && tr is not null && now - tr.ReportedUtc <= options.OnlineWindow;
        var readerRows = x.Readers.Where(r => r.ComputerId == c.Id).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).Select(r =>
        {
            x.Status.TryGetValue(r.Id, out var s);
            var color = races.ColorOf(r, s);
            bool startReady = color == ReaderLightColor.Green && x.StartReady.Contains(r.DeviceUid);
            return new
            {
                id = r.Id,
                uid = r.DeviceUid.ToLowerInvariant(),
                name = r.Name,
                ip = r.Ip,
                port = r.TcpPort,
                dataPort = r.DataPort,
                controlPort = r.ControlPort,
                enabled = r.Enabled,
                color = startReady ? "orange" : ReaderStatusStandard.Code(color),
                colorName = startReady ? "START vermeye hazır" : ReaderStatusStandard.Name(color),
                startReady,
                paused = healthCurrent && paused.Contains(r.DeviceUid),
                status = races.StatusDto(r, s),
            };
        }).ToList();
        var active = x.Active.Where(a => a.ComputerId == c.Id).ToList();
        return new
        {
            id = c.Id,
            uid = c.DeviceUid.ToLowerInvariant(),
            name = c.Name,
            enabled = c.Enabled,
            inventoryAddress = c.Address,
            ip = cred is null ? "" : FirstIp(cred.LocalIps, cred.LastIp),
            localIps = cred?.LocalIps ?? "",
            connection = connection switch { DeviceConnection.Online => "online", DeviceConnection.Offline => "offline", _ => "unpaired" },
            connectionName = connection switch { DeviceConnection.Online => "Çevrimiçi", DeviceConnection.Offline => "Çevrimdışı", _ => "Eşleştirilmemiş" },
            lastSeenUtc = cred?.LastHeartbeatUtc,
            machineName = cred?.MachineName ?? "",
            race = race is null ? null : new { id = race.Id, name = race.Name, state = RaceService.Code(race.State), stateName = RaceService.Name(race.State) },
            distances,
            points,
            readers = readerRows,
            health = health is null ? null : new
            {
                reportedUtc = healthUtc,
                current = healthCurrent,
                os = health.OsVersion ?? cred?.OsVersion,
                agentVersion = health.AgentVersion ?? cred?.AgentVersion,
                agentRevision = health.AgentRevision,
                clientVersion = health.ClientVersion,
                clientRunning = healthCurrent ? health.ClientRunning : null,
                clientSeenUtc = health.ClientSeenUtc,
                clientUser = detail ? health.ClientUser : null,
                serviceState = healthCurrent ? (health.ConsoleMode ? "Konsol kipi (servis değil)" : "Çalışıyor") : "Bilinmiyor (bilgisayar çevrimdışı)",
                consoleMode = health.ConsoleMode,
                cpuPercent = health.CpuPercent,
                memoryUsedMb = health.MemoryUsedMb,
                memoryTotalMb = health.MemoryTotalMb,
                diskFreeMb = health.DiskFreeMb,
                diskTotalMb = health.DiskTotalMb,
                diskDrive = health.DiskDrive,
                agentStartedUtc = health.AgentStartedUtc,
                uptimeSeconds = health.UptimeSeconds,
            },
            counters = tr is null ? null : new
            {
                reportedUtc = tr.ReportedUtc,
                current = trCurrent,
                raceMatches = race is not null && string.Equals(tr.RaceUid, race.RaceUid, StringComparison.OrdinalIgnoreCase),
                localTotal = tr.LocalTotal,
                sent = tr.Sent,
                pending = tr.Pending,
                rejected = tr.Rejected,
                lastReadUtc = tr.LastReadUtc,
                lastTransferUtc = tr.LastTransferUtc,
                message = tr.Message,
            },
            activeCommands = active.Count,
            supportsCommands = health is not null,
        };
    }

    private static CentralRace? LiveRace(Context x, long computerId)
    {
        var ids = x.Assignments.Where(a => a.ComputerId == computerId).Select(a => a.RaceId).ToHashSet();
        return x.Races.Where(r => r.IsLive && ids.Contains(r.Id)).OrderByDescending(r => r.State).ThenByDescending(r => r.ActivatedUtc).FirstOrDefault();
    }

    private static string FirstIp(string localIps, string lastIp)
    {
        string first = localIps.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        return first.Length > 0 ? first : lastIp;
    }
}
