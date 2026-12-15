using Ybt.Server.Admin;

namespace Server.Tests;

/// <summary>Revizyon 96: bellek içi canlı veriler (PostgreSQL uygulamasıyla aynı anlam).</summary>
public sealed partial class MemoryAdminStore
{
    private readonly Dictionary<long, DeviceTransferRecord> _transfers = [];
    private readonly Dictionary<long, LiveSnapshotRecord> _snapshots = [];

    public Task<IReadOnlyList<CentralChipRead>> QueryChipReadsAsync(ChipReadQuery q, CancellationToken ct) => Run(() =>
    {
        IEnumerable<CentralChipRead> x = _chipReads.Where(r => r.RaceUid == q.RaceUid);
        if (q.BeforeSeq is { } before) x = x.Where(r => r.Seq < before);
        if (q.Points is not null) x = x.Where(r => q.Points.Contains(r.PointUid));
        if (q.Readers is not null) x = x.Where(r => q.Readers.Contains(r.ReaderUid));
        if (q.Chips is not null) x = x.Where(r => q.Chips.Contains(r.Chip));
        if (q.ComputerId is { } pc) x = x.Where(r => r.ComputerId == pc);
        if (q.FromReaderTime is { } from) x = x.Where(r => string.CompareOrdinal(r.ReaderTime, from) >= 0);
        if (q.ToReaderTime is { } to) x = x.Where(r => string.CompareOrdinal(r.ReaderTime, to) <= 0);
        return (IReadOnlyList<CentralChipRead>)[.. x.OrderByDescending(r => r.Seq).Take(Math.Clamp(q.Limit, 1, 5000))];
    });

    public Task<ChipReadAggregate> AggregateChipReadsAsync(string raceUid, DateTime recentFromUtc, DateTime densityFromUtc, CancellationToken ct) => Run(() =>
    {
        var reads = _chipReads.Where(r => r.RaceUid == raceUid).ToList();
        var groups = reads.GroupBy(r => (r.PointUid, r.ReaderUid, r.ComputerId))
            .Select(g => new ChipReadGroupStat(g.Key.PointUid, g.Key.ReaderUid, g.Key.ComputerId, g.Count(), g.Max(r => r.ReceivedUtc), g.Max(r => r.StoredUtc)))
            .ToList();
        var minutes = reads.Where(r => r.ReceivedUtc >= densityFromUtc)
            .GroupBy(r => (r.PointUid, Minute: new DateTime(r.ReceivedUtc.Ticks - r.ReceivedUtc.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc)))
            .OrderBy(g => g.Key.Minute).Select(g => new ChipReadMinute(g.Key.PointUid, g.Key.Minute, g.Count())).ToList();
        return new ChipReadAggregate(reads.Count, reads.Count(r => r.StoredUtc >= recentFromUtc), groups,
            reads.GroupBy(r => r.Chip, StringComparer.Ordinal).ToDictionary(g => g.Key, g => (long)g.Count(), StringComparer.Ordinal), minutes);
    });

    public Task SaveDeviceTransferAsync(DeviceTransferRecord record, CancellationToken ct) => Run(() => { _transfers[record.ComputerId] = record; });

    public Task<IReadOnlyList<DeviceTransferRecord>> ListDeviceTransfersAsync(CancellationToken ct) => Run(() =>
        (IReadOnlyList<DeviceTransferRecord>)[.. _transfers.Values.OrderBy(t => t.ComputerId)]);

    public Task<bool> SaveLiveSnapshotAsync(LiveSnapshotRecord record, CancellationToken ct) => Run(() =>
    {
        if (_snapshots.TryGetValue(record.RaceId, out var old) && old.Revision >= record.Revision) return false;
        _snapshots[record.RaceId] = record;
        return true;
    });

    public Task<LiveSnapshotRecord?> GetLiveSnapshotAsync(long raceId, CancellationToken ct) => Run(() => _snapshots.GetValueOrDefault(raceId));
}
