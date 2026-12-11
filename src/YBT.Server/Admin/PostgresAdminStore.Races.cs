using System.Text.Json;
using Npgsql;

namespace Ybt.Server.Admin;

/// <summary>Revizyon 71: merkezi yarışlar, atamalar, reader durumları ve saat denetimi ayarı (migration 5).</summary>
public sealed partial class PostgresAdminStore
{
    private const string RaceColumns = "id, race_uid, name, race_date, organization, state, definition, row_version, uploaded_utc, uploaded_by, activated_utc, started_utc, finished_utc";
    private const string AssignmentColumns = "id, race_id, point_uid, computer_id, created_utc, created_by";

    private static CentralRace MapRace(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), ParseRaceState(r.GetString(5)),
        JsonSerializer.Deserialize<RaceDefinition>(r.GetString(6), JsonSerializerOptions.Web) ?? new RaceDefinition([]), r.GetInt32(7), UtcReq(r, 8), r.GetString(9),
        Utc(r, 10), Utc(r, 11), Utc(r, 12));

    private static RaceState ParseRaceState(string code) => code switch
    {
        "active" => RaceState.Active,
        "running" => RaceState.Running,
        "finished" => RaceState.Finished,
        _ => RaceState.Stored,
    };

    private static RaceAssignment MapAssignment(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetInt64(3), UtcReq(r, 4), r.GetString(5));

    private static double? Dbl(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetDouble(i);

    public Task<IReadOnlyList<CentralRace>> ListRacesAsync(CancellationToken ct) => Run<IReadOnlyList<CentralRace>>(async c =>
        await Query(c, null, $"SELECT {RaceColumns} FROM ybt_races ORDER BY race_date DESC, name", MapRace, ct).ConfigureAwait(false), ct);

    public Task<CentralRace?> GetRaceAsync(long id, CancellationToken ct) => Run<CentralRace?>(async c =>
        (await Query(c, null, $"SELECT {RaceColumns} FROM ybt_races WHERE id = @id", MapRace, ct, ("id", id)).ConfigureAwait(false)).FirstOrDefault(), ct);

    public Task<CentralRace?> FindRaceAsync(string raceUid, CancellationToken ct) => Run<CentralRace?>(async c =>
        (await Query(c, null, $"SELECT {RaceColumns} FROM ybt_races WHERE race_uid = @u", MapRace, ct, ("u", raceUid)).ConfigureAwait(false)).FirstOrDefault(), ct);

    public Task<CentralRace> SaveRaceAsync(CentralRace x, AuditEntry audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        (string, object?)[] common = [("n", x.Name), ("d", x.RaceDate), ("o", x.Organization), ("s", RaceService.Code(x.State)),
            ("j", JsonSerializer.Serialize(x.Definition, JsonSerializerOptions.Web)), ("ut", x.UploadedUtc), ("ub", x.UploadedBy),
            ("a", x.ActivatedUtc), ("b", x.StartedUtc), ("f", x.FinishedUtc)];
        var rows = x.Id == 0
            ? await Query(c, tx, $"""
                INSERT INTO ybt_races (race_uid, name, race_date, organization, state, definition, uploaded_utc, uploaded_by, activated_utc, started_utc, finished_utc)
                VALUES (@u, @n, @d, @o, @s, @j, @ut, @ub, @a, @b, @f) RETURNING {RaceColumns}
                """, MapRace, ct, [.. common, ("u", x.RaceUid)]).ConfigureAwait(false)
            : await Query(c, tx, $"""
                UPDATE ybt_races SET name = @n, race_date = @d, organization = @o, state = @s, definition = @j, uploaded_utc = @ut, uploaded_by = @ub,
                       activated_utc = @a, started_utc = @b, finished_utc = @f, row_version = row_version + 1
                WHERE id = @id AND row_version = @v RETURNING {RaceColumns}
                """, MapRace, ct, [.. common, ("id", x.Id), ("v", x.RowVersion)]).ConfigureAwait(false);
        if (rows.Count == 0) throw new StoreConflictException("Yarış bu sırada değiştirildi. Sayfayı yenileyip yeniden deneyin.");
        await InsertAudit(c, tx, audit, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return rows[0];
    }, ct);

    public Task<IReadOnlyList<RaceAssignment>> ListRaceAssignmentsAsync(CancellationToken ct) => Run<IReadOnlyList<RaceAssignment>>(async c =>
        await Query(c, null, $"SELECT {AssignmentColumns} FROM ybt_race_assignments ORDER BY id", MapAssignment, ct).ConfigureAwait(false), ct);

    public Task<RaceAssignment> AddRaceAssignmentAsync(RaceAssignment a, AuditEntry audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        var row = (await Query(c, tx, $"""
            INSERT INTO ybt_race_assignments (race_id, point_uid, computer_id, created_utc, created_by) VALUES (@r, @p, @c, @t, @b) RETURNING {AssignmentColumns}
            """, MapAssignment, ct, ("r", a.RaceId), ("p", a.PointUid), ("c", a.ComputerId), ("t", a.CreatedUtc), ("b", a.CreatedBy)).ConfigureAwait(false)).Single();
        await InsertAudit(c, tx, audit, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return row;
    }, ct);

    public Task RemoveRaceAssignmentAsync(long id, AuditEntry audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        await Exec(c, tx, "DELETE FROM ybt_race_assignments WHERE id = @id", ct, ("id", id)).ConfigureAwait(false);
        await InsertAudit(c, tx, audit, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }, ct);

    public Task<IReadOnlyList<ReaderStatusRecord>> ListReaderStatusAsync(CancellationToken ct) => Run<IReadOnlyList<ReaderStatusRecord>>(async c =>
        await Query(c, null, "SELECT reader_id, computer_id, reported_utc, connected, clock_verified, offset_ms, drift_ms, uncertainty_ms, measured_utc, detail FROM ybt_reader_status",
            r => new ReaderStatusRecord(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetInt64(1), UtcReq(r, 2), r.GetBoolean(3), r.GetBoolean(4), Dbl(r, 5), Dbl(r, 6), Dbl(r, 7),
                Utc(r, 8), r.GetString(9)), ct).ConfigureAwait(false), ct);

    public Task SaveReaderStatusAsync(IReadOnlyList<ReaderStatusRecord> list, CancellationToken ct) => list.Count == 0 ? Task.CompletedTask : Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        foreach (var s in list.OrderBy(s => s.ReaderId))
        {
            await Exec(c, tx, """
                INSERT INTO ybt_reader_status (reader_id, computer_id, reported_utc, connected, clock_verified, offset_ms, drift_ms, uncertainty_ms, measured_utc, detail)
                VALUES (@r, @c, @t, @k, @v, @o, @d, @u, @m, @x)
                ON CONFLICT (reader_id) DO UPDATE SET computer_id = EXCLUDED.computer_id, reported_utc = EXCLUDED.reported_utc, connected = EXCLUDED.connected,
                    clock_verified = EXCLUDED.clock_verified, offset_ms = EXCLUDED.offset_ms, drift_ms = EXCLUDED.drift_ms, uncertainty_ms = EXCLUDED.uncertainty_ms,
                    measured_utc = EXCLUDED.measured_utc, detail = EXCLUDED.detail
                """, ct, ("r", s.ReaderId), ("c", s.ComputerId), ("t", s.ReportedUtc), ("k", s.Connected), ("v", s.ClockVerified), ("o", s.OffsetMs), ("d", s.DriftMs),
                ("u", s.UncertaintyMs), ("m", s.MeasuredUtc), ("x", s.Detail)).ConfigureAwait(false);
            if (s.Connected) await Exec(c, tx, "UPDATE ybt_readers SET last_seen_utc = @t WHERE id = @r", ct, ("t", s.ReportedUtc), ("r", s.ReaderId)).ConfigureAwait(false);
        }
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }, ct);

    public Task<string?> GetMetaAsync(string key, CancellationToken ct) => Run<string?>(async c =>
        (await Query(c, null, "SELECT value FROM ybt_meta WHERE key = @k", r => r.GetString(0), ct, ("k", key)).ConfigureAwait(false)).FirstOrDefault(), ct);

    public Task SetMetaAsync(IReadOnlyList<(string Key, string Value)> values, AuditEntry audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        foreach (var (key, value) in values)
        {
            await Exec(c, tx, "INSERT INTO ybt_meta (key, value) VALUES (@k, @v) ON CONFLICT (key) DO UPDATE SET value = EXCLUDED.value", ct, ("k", key), ("v", value))
                .ConfigureAwait(false);
        }
        await InsertAudit(c, tx, audit, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }, ct);
}
