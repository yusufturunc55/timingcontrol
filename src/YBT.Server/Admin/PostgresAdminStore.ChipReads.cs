using Npgsql;

namespace Ybt.Server.Admin;

/// <summary>Revizyon 92: saha chip okumaları (migration 8). Yalnızca ekleme; aynı reader + aynı ham satır atlanır.</summary>
public sealed partial class PostgresAdminStore
{
    public Task<int> SaveChipReadsAsync(IReadOnlyList<CentralChipRead> rows, CancellationToken ct) => Run<int>(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        int added = 0;
        foreach (var r in rows)
        {
            added += await Exec(c, tx, """
                INSERT INTO ybt_chip_reads (computer_id, agent_read_id, race_uid, point_uid, reader_uid, chip, reader_time, raw_line, received_utc, stored_utc)
                VALUES (@pc, @id, @race, @point, @reader, @chip, @time, @raw, @rec, @stored) ON CONFLICT (reader_uid, raw_line) DO NOTHING
                """, ct, ("pc", r.ComputerId), ("id", r.AgentReadId), ("race", r.RaceUid), ("point", r.PointUid), ("reader", r.ReaderUid), ("chip", r.Chip),
                ("time", r.ReaderTime), ("raw", r.RawLine), ("rec", r.ReceivedUtc), ("stored", r.StoredUtc)).ConfigureAwait(false);
        }
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return added;
    }, ct);

    public Task<IReadOnlyList<CentralChipRead>> ListChipReadsAsync(string raceUid, long after, int limit, CancellationToken ct) => Run<IReadOnlyList<CentralChipRead>>(async c =>
        await Query(c, null, """
            SELECT seq, computer_id, agent_read_id, race_uid, point_uid, reader_uid, chip, reader_time, raw_line, received_utc, stored_utc
            FROM ybt_chip_reads WHERE race_uid = @race AND seq > @after ORDER BY seq LIMIT @limit
            """, r => new CentralChipRead(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7),
                r.GetString(8), UtcReq(r, 9), UtcReq(r, 10)), ct, ("race", raceUid), ("after", after), ("limit", limit)).ConfigureAwait(false), ct);
}
