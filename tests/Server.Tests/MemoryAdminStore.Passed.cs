using Ybt.Server.Admin;

namespace Server.Tests;

/// <summary>Revizyon 103: bellek içi chip listesi ve yerel geçen sporcu bildirimi (PostgreSQL uygulamasıyla aynı anlam).</summary>
public sealed partial class MemoryAdminStore
{
    private readonly Dictionary<long, RaceChipMapRecord> _chipMaps = [];
    private readonly Dictionary<long, DevicePassedRecord> _devicePassed = [];

    public Task SaveRaceChipMapAsync(RaceChipMapRecord record, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        _chipMaps[record.RaceId] = record;
        AddAudit(audit);
    });

    public Task<RaceChipMapRecord?> GetRaceChipMapAsync(long raceId, bool withContent, CancellationToken ct) => Run(() =>
        _chipMaps.TryGetValue(raceId, out var r) ? withContent ? r : r with { Content = "" } : null);

    public Task SaveDevicePassedAsync(DevicePassedRecord record, CancellationToken ct) => Run(() => { _devicePassed[record.ComputerId] = record; });

    public Task<IReadOnlyList<DevicePassedRecord>> ListDevicePassedAsync(CancellationToken ct) => Run(() =>
        (IReadOnlyList<DevicePassedRecord>)[.. _devicePassed.Values.OrderBy(p => p.ComputerId)]);
}
