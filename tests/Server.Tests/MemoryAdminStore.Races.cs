using Ybt.Server.Admin;

namespace Server.Tests;

/// <summary>Revizyon 71: bellek içi yarış / atama / reader durumu deposu.</summary>
public sealed partial class MemoryAdminStore
{
    private readonly List<CentralRace> _races = [];
    private readonly List<RaceAssignment> _assignments = [];
    private readonly Dictionary<long, ReaderStatusRecord> _status = [];
    private readonly Dictionary<string, string> _meta = [];

    public Task<IReadOnlyList<CentralRace>> ListRacesAsync(CancellationToken ct) => Run<IReadOnlyList<CentralRace>>(() => [.. _races]);

    public Task<CentralRace?> GetRaceAsync(long id, CancellationToken ct) => Run(() => _races.FirstOrDefault(r => r.Id == id));

    public Task<CentralRace?> FindRaceAsync(string raceUid, CancellationToken ct) => Run(() => _races.FirstOrDefault(r => r.RaceUid == raceUid));

    public Task<CentralRace> SaveRaceAsync(CentralRace race, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        if (race.Id == 0)
        {
            race = race with { Id = _nextId++ };
            _races.Add(race);
        }
        else
        {
            int i = _races.FindIndex(r => r.Id == race.Id && r.RowVersion == race.RowVersion);
            if (i < 0) throw new StoreConflictException("Yarış bu sırada değiştirildi.");
            _races[i] = race = race with { RowVersion = race.RowVersion + 1 };
        }
        AddAudit(audit);
        return race;
    });

    public Task<IReadOnlyList<RaceAssignment>> ListRaceAssignmentsAsync(CancellationToken ct) => Run<IReadOnlyList<RaceAssignment>>(() => [.. _assignments]);

    public Task<RaceAssignment> AddRaceAssignmentAsync(RaceAssignment assignment, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        var a = assignment with { Id = _nextId++ };
        _assignments.Add(a);
        AddAudit(audit);
        return a;
    });

    public Task RemoveRaceAssignmentAsync(long id, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        _assignments.RemoveAll(a => a.Id == id);
        AddAudit(audit);
        return 0;
    });

    public Task<IReadOnlyList<ReaderStatusRecord>> ListReaderStatusAsync(CancellationToken ct) => Run<IReadOnlyList<ReaderStatusRecord>>(() => [.. _status.Values]);

    public Task SaveReaderStatusAsync(IReadOnlyList<ReaderStatusRecord> list, CancellationToken ct) => Run(() =>
    {
        foreach (var s in list) _status[s.ReaderId] = s;
        return 0;
    });

    private readonly Dictionary<long, TaskReceipt> _receipts = [];

    public Task<CentralRace> PublishRaceAsync(CentralRace race, IReadOnlyList<RaceAssignment> assignments, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        if (_races.FirstOrDefault(r => r.IsLive && r.RaceUid != race.RaceUid) is { } live) throw new StoreConflictException($"\"{live.Name}\" merkezi sunucuda etkin; yarış gönderilmedi.");
        if (race.Id == 0)
        {
            if (_races.Any(r => r.RaceUid == race.RaceUid)) throw new StoreConflictException("Yarış zaten var.");
            race = race with { Id = _nextId++ };
            _races.Add(race);
        }
        else
        {
            int i = _races.FindIndex(r => r.Id == race.Id && r.RowVersion == race.RowVersion);
            if (i < 0) throw new StoreConflictException("Yarış bu sırada değiştirildi.");
            _races[i] = race = race with { RowVersion = race.RowVersion + 1 };
        }
        _assignments.RemoveAll(a => a.RaceId == race.Id);
        foreach (var a in assignments) _assignments.Add(a with { Id = _nextId++, RaceId = race.Id });
        AddAudit(audit);
        return race;
    });

    public Task TouchRaceConfigAsync(long raceId, DateTime utc, CancellationToken ct) => Run(() =>
    {
        int i = _races.FindIndex(r => r.Id == raceId);
        _races[i] = _races[i] with { ConfigRevision = _races[i].ConfigRevision + 1, ConfigHash = "", PublishedUtc = utc };
        return 0;
    });

    public Task<IReadOnlyList<TaskReceipt>> ListTaskReceiptsAsync(CancellationToken ct) => Run<IReadOnlyList<TaskReceipt>>(() => [.. _receipts.Values]);

    public Task SaveTaskReceiptAsync(TaskReceipt receipt, CancellationToken ct) => Run(() =>
    {
        if (!_receipts.TryGetValue(receipt.ComputerId, out var old) || old with { ReceivedUtc = receipt.ReceivedUtc } != receipt) _receipts[receipt.ComputerId] = receipt;
        return 0;
    });

    public Task<string?> GetMetaAsync(string key, CancellationToken ct) => Run<string?>(() => _meta.GetValueOrDefault(key));

    public Task SetMetaAsync(IReadOnlyList<(string Key, string Value)> values, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        foreach (var (k, v) in values) _meta[k] = v;
        AddAudit(audit);
        return 0;
    });
}
