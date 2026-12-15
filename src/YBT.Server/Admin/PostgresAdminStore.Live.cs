using System.Text;
using Npgsql;

namespace Ybt.Server.Admin;

/// <summary>Revizyon 96: canlı veriler (migration 9). Okumalar yalnızca OKUNUR; aktarım sayaçları ve anlık görüntü tek satır olarak güncellenir.</summary>
public sealed partial class PostgresAdminStore
{
    private const string ReadColumns = "seq, computer_id, agent_read_id, race_uid, point_uid, reader_uid, chip, reader_time, raw_line, received_utc, stored_utc";

    private static CentralChipRead MapRead(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetString(3), r.GetString(4), r.GetString(5),
        r.GetString(6), r.GetString(7), r.GetString(8), UtcReq(r, 9), UtcReq(r, 10));

    public Task<IReadOnlyList<CentralChipRead>> QueryChipReadsAsync(ChipReadQuery q, CancellationToken ct) => Run<IReadOnlyList<CentralChipRead>>(async c =>
    {
        // Boş (null olmayan) liste = hiçbir kayıt: veritabanına sorulmaz.
        if (q.Points is { Count: 0 } || q.Readers is { Count: 0 } || q.Chips is { Count: 0 }) return [];
        var sql = new StringBuilder($"SELECT {ReadColumns} FROM ybt_chip_reads WHERE race_uid = @race");
        var args = new List<(string, object?)> { ("race", q.RaceUid), ("limit", Math.Clamp(q.Limit, 1, 5000)) };
        if (q.BeforeSeq is { } before) { sql.Append(" AND seq < @before"); args.Add(("before", before)); }
        if (q.Points is not null) { sql.Append(" AND point_uid = ANY(@points)"); args.Add(("points", q.Points.ToArray())); }
        if (q.Readers is not null) { sql.Append(" AND reader_uid = ANY(@readers)"); args.Add(("readers", q.Readers.ToArray())); }
        if (q.Chips is not null) { sql.Append(" AND chip = ANY(@chips)"); args.Add(("chips", q.Chips.ToArray())); }
        if (q.ComputerId is { } pc) { sql.Append(" AND computer_id = @pc"); args.Add(("pc", pc)); }
        if (q.FromReaderTime is { } from) { sql.Append(" AND reader_time >= @from"); args.Add(("from", from)); }
        if (q.ToReaderTime is { } to) { sql.Append(" AND reader_time <= @to"); args.Add(("to", to)); }
        sql.Append(" ORDER BY seq DESC LIMIT @limit");
        return await Query(c, null, sql.ToString(), MapRead, ct, [.. args]).ConfigureAwait(false);
    }, ct);

    public Task<ChipReadAggregate> AggregateChipReadsAsync(string raceUid, DateTime recentFromUtc, DateTime densityFromUtc, CancellationToken ct) => Run(async c =>
    {
        var groups = await Query(c, null, """
            SELECT point_uid, reader_uid, computer_id, count(*), max(received_utc), max(stored_utc)
            FROM ybt_chip_reads WHERE race_uid = @race GROUP BY point_uid, reader_uid, computer_id
            """, r => new ChipReadGroupStat(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetInt64(3), UtcReq(r, 4), UtcReq(r, 5)), ct, ("race", raceUid))
            .ConfigureAwait(false);
        var recent = await Query(c, null, "SELECT count(*) FROM ybt_chip_reads WHERE race_uid = @race AND stored_utc >= @from",
            r => r.GetInt64(0), ct, ("race", raceUid), ("from", recentFromUtc)).ConfigureAwait(false);
        var chips = await Query(c, null, "SELECT chip, count(*) FROM ybt_chip_reads WHERE race_uid = @race GROUP BY chip",
            r => (r.GetString(0), r.GetInt64(1)), ct, ("race", raceUid)).ConfigureAwait(false);
        var minutes = await Query(c, null, """
            SELECT point_uid, date_trunc('minute', received_utc AT TIME ZONE 'UTC'), count(*)
            FROM ybt_chip_reads WHERE race_uid = @race AND received_utc >= @from GROUP BY 1, 2 ORDER BY 2
            """, r => new ChipReadMinute(r.GetString(0), DateTime.SpecifyKind(r.GetDateTime(1), DateTimeKind.Utc), (int)r.GetInt64(2)), ct,
            ("race", raceUid), ("from", densityFromUtc)).ConfigureAwait(false);
        return new ChipReadAggregate(groups.Sum(g => g.Count), recent.FirstOrDefault(), groups,
            chips.ToDictionary(x => x.Item1, x => x.Item2, StringComparer.Ordinal), minutes);
    }, ct);

    public Task SaveDeviceTransferAsync(DeviceTransferRecord r, CancellationToken ct) => Run(async c =>
        await Exec(c, null, """
            INSERT INTO ybt_device_transfer (computer_id, credential_id, reported_utc, race_uid, attempt, local_total, sent, pending, rejected, last_read_utc, last_transfer_utc, message)
            VALUES (@pc, @cred, @at, @race, @att, @total, @sent, @pending, @rejected, @lr, @lt, @msg)
            ON CONFLICT (computer_id) DO UPDATE SET credential_id = EXCLUDED.credential_id, reported_utc = EXCLUDED.reported_utc, race_uid = EXCLUDED.race_uid,
                attempt = EXCLUDED.attempt, local_total = EXCLUDED.local_total, sent = EXCLUDED.sent, pending = EXCLUDED.pending, rejected = EXCLUDED.rejected,
                last_read_utc = EXCLUDED.last_read_utc, last_transfer_utc = EXCLUDED.last_transfer_utc, message = EXCLUDED.message
            """, ct, ("pc", r.ComputerId), ("cred", r.CredentialId), ("at", r.ReportedUtc), ("race", r.RaceUid), ("att", r.Attempt), ("total", r.LocalTotal),
            ("sent", r.Sent), ("pending", r.Pending), ("rejected", r.Rejected), ("lr", r.LastReadUtc), ("lt", r.LastTransferUtc), ("msg", r.Message)).ConfigureAwait(false), ct);

    public Task<IReadOnlyList<DeviceTransferRecord>> ListDeviceTransfersAsync(CancellationToken ct) => Run<IReadOnlyList<DeviceTransferRecord>>(async c =>
        await Query(c, null, """
            SELECT computer_id, credential_id, reported_utc, race_uid, attempt, local_total, sent, pending, rejected, last_read_utc, last_transfer_utc, message
            FROM ybt_device_transfer ORDER BY computer_id
            """, r => new DeviceTransferRecord(r.GetInt64(0), r.GetInt64(1), UtcReq(r, 2), r.GetString(3), r.GetString(4), r.GetInt64(5), r.GetInt64(6),
                r.GetInt64(7), r.GetInt64(8), Utc(r, 9), Utc(r, 10), r.GetString(11)), ct).ConfigureAwait(false), ct);

    public Task<bool> SaveLiveSnapshotAsync(LiveSnapshotRecord s, CancellationToken ct) => Run(async c =>
        await Exec(c, null, """
            INSERT INTO ybt_live_snapshots (race_id, revision, received_utc, content) VALUES (@race, @rev, @at, @content)
            ON CONFLICT (race_id) DO UPDATE SET revision = EXCLUDED.revision, received_utc = EXCLUDED.received_utc, content = EXCLUDED.content
            WHERE ybt_live_snapshots.revision < EXCLUDED.revision
            """, ct, ("race", s.RaceId), ("rev", s.Revision), ("at", s.ReceivedUtc), ("content", s.Content)).ConfigureAwait(false) > 0, ct);

    public Task<LiveSnapshotRecord?> GetLiveSnapshotAsync(long raceId, CancellationToken ct) => Run(async c =>
        (await Query(c, null, "SELECT race_id, revision, received_utc, content FROM ybt_live_snapshots WHERE race_id = @race",
            r => new LiveSnapshotRecord(r.GetInt64(0), r.GetInt64(1), UtcReq(r, 2), r.GetString(3)), ct, ("race", raceId)).ConfigureAwait(false)).FirstOrDefault(), ct);
}
