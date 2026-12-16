namespace Ybt.Server.Admin;

/// <summary>Revizyon 103: yarışın chip listesi ve saha bilgisayarlarının yerel GEÇEN SPORCU bildirimi (migration 12).</summary>
public sealed partial class PostgresAdminStore
{
    public Task SaveRaceChipMapAsync(RaceChipMapRecord record, AuditEntry audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        await Exec(c, tx, """
            INSERT INTO ybt_race_chip_maps (race_id, hash, athletes, updated_utc, content) VALUES (@race, @hash, @n, @at, @content)
            ON CONFLICT (race_id) DO UPDATE SET hash = EXCLUDED.hash, athletes = EXCLUDED.athletes, updated_utc = EXCLUDED.updated_utc, content = EXCLUDED.content
            """, ct, ("race", record.RaceId), ("hash", record.Hash), ("n", record.Athletes), ("at", record.UpdatedUtc), ("content", record.Content)).ConfigureAwait(false);
        await InsertAudit(c, tx, audit, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }, ct);

    public Task<RaceChipMapRecord?> GetRaceChipMapAsync(long raceId, bool withContent, CancellationToken ct) => Run(async c =>
        (await Query(c, null, withContent
                ? "SELECT race_id, hash, athletes, updated_utc, content FROM ybt_race_chip_maps WHERE race_id = @race"
                : "SELECT race_id, hash, athletes, updated_utc, '' FROM ybt_race_chip_maps WHERE race_id = @race",
            r => new RaceChipMapRecord(r.GetInt64(0), r.GetString(1), r.GetInt32(2), UtcReq(r, 3), r.GetString(4)), ct, ("race", raceId)).ConfigureAwait(false))
        .FirstOrDefault(), ct);

    public Task SaveDevicePassedAsync(DevicePassedRecord r, CancellationToken ct) => Run(async c =>
        await Exec(c, null, """
            INSERT INTO ybt_device_passed (computer_id, reported_utc, race_uid, attempt, total, content) VALUES (@pc, @at, @race, @att, @total, @content)
            ON CONFLICT (computer_id) DO UPDATE SET reported_utc = EXCLUDED.reported_utc, race_uid = EXCLUDED.race_uid, attempt = EXCLUDED.attempt,
                total = EXCLUDED.total, content = EXCLUDED.content
            """, ct, ("pc", r.ComputerId), ("at", r.ReportedUtc), ("race", r.RaceUid), ("att", r.Attempt), ("total", r.Total), ("content", r.Content)).ConfigureAwait(false), ct);

    public Task<IReadOnlyList<DevicePassedRecord>> ListDevicePassedAsync(CancellationToken ct) => Run<IReadOnlyList<DevicePassedRecord>>(async c =>
        await Query(c, null, "SELECT computer_id, reported_utc, race_uid, attempt, total, content FROM ybt_device_passed ORDER BY computer_id",
            r => new DevicePassedRecord(r.GetInt64(0), UtcReq(r, 1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetInt32(4), r.GetString(5)), ct)
            .ConfigureAwait(false), ct);
}
