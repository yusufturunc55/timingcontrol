using Npgsql;
using NpgsqlTypes;

namespace Ybt.Server.Admin;

/// <summary>Revizyon 91: web yarış kimliği ve merkezi sonuç tabloları (migration 7).</summary>
public sealed partial class PostgresAdminStore
{
    private const string WebColumns = "web_id, race_id, publication, results_revision, athletes, started, finished, created_utc, updated_utc, results_utc, published_utc";

    private static WebRace MapWeb(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetInt64(1), WebResultsService.Parse(r.GetString(2)), r.GetInt64(3), r.GetInt32(4), r.GetInt32(5),
        r.GetInt32(6), UtcReq(r, 7), UtcReq(r, 8), Utc(r, 9), Utc(r, 10));

    public Task<WebSaveResult> SaveWebResultsAsync(long raceId, WebResultsUpload data, WebCounts counts, DateTime utc, AuditEntry audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        // Web kaydı yoksa dizi numarası verilir (çakışan eşzamanlı istekte yalnızca biri ekler; dizi numarası boşa gidebilir ama tekrar kullanılmaz).
        int created = await Exec(c, tx, "INSERT INTO ybt_web_races (race_id, created_utc, updated_utc) VALUES (@r, @t, @t) ON CONFLICT (race_id) DO NOTHING", ct,
            ("r", raceId), ("t", utc)).ConfigureAwait(false);
        var web = (await Query(c, tx, $"SELECT {WebColumns} FROM ybt_web_races WHERE race_id = @r FOR UPDATE", MapWeb, ct, ("r", raceId)).ConfigureAwait(false)).Single();
        if (data.Revision <= web.ResultsRevision)
        {
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return new WebSaveResult(web, false, created > 0);
        }
        foreach (var table in new[] { "ybt_web_splits", "ybt_web_athletes", "ybt_web_points", "ybt_web_distances" })
            await Exec(c, tx, $"DELETE FROM {table} WHERE race_id = @r", ct, ("r", raceId)).ConfigureAwait(false);

        await using (var w = await c.BeginBinaryImportAsync("COPY ybt_web_distances (race_id, distance_uid, seq, name, meters, official_start) FROM STDIN (FORMAT BINARY)", ct).ConfigureAwait(false))
        {
            int seq = 0;
            foreach (var d in data.Distances)
            {
                await w.StartRowAsync(ct).ConfigureAwait(false);
                await w.WriteAsync(raceId, NpgsqlDbType.Bigint, ct).ConfigureAwait(false);
                await w.WriteAsync(d.Uid, NpgsqlDbType.Text, ct).ConfigureAwait(false);
                await w.WriteAsync(seq++, NpgsqlDbType.Integer, ct).ConfigureAwait(false);
                await w.WriteAsync(d.Name, NpgsqlDbType.Text, ct).ConfigureAwait(false);
                await w.WriteAsync(d.Meters, NpgsqlDbType.Double, ct).ConfigureAwait(false);
                if (d.OfficialStart is null) await w.WriteNullAsync(ct).ConfigureAwait(false); else await w.WriteAsync(d.OfficialStart, NpgsqlDbType.Text, ct).ConfigureAwait(false);
            }
            await w.CompleteAsync(ct).ConfigureAwait(false);
        }
        await using (var w = await c.BeginBinaryImportAsync("COPY ybt_web_points (race_id, distance_uid, seq, point_uid, name, role, meters) FROM STDIN (FORMAT BINARY)", ct).ConfigureAwait(false))
        {
            foreach (var d in data.Distances)
            {
                int seq = 0;
                foreach (var p in d.Points)
                {
                    await w.StartRowAsync(ct).ConfigureAwait(false);
                    await w.WriteAsync(raceId, NpgsqlDbType.Bigint, ct).ConfigureAwait(false);
                    await w.WriteAsync(d.Uid, NpgsqlDbType.Text, ct).ConfigureAwait(false);
                    await w.WriteAsync(seq++, NpgsqlDbType.Integer, ct).ConfigureAwait(false);
                    await w.WriteAsync(p.Uid, NpgsqlDbType.Text, ct).ConfigureAwait(false);
                    await w.WriteAsync(p.Name, NpgsqlDbType.Text, ct).ConfigureAwait(false);
                    await w.WriteAsync(p.Role, NpgsqlDbType.Text, ct).ConfigureAwait(false);
                    await w.WriteAsync(p.Meters, NpgsqlDbType.Double, ct).ConfigureAwait(false);
                }
            }
            await w.CompleteAsync(ct).ConfigureAwait(false);
        }
        await using (var w = await c.BeginBinaryImportAsync("""
            COPY ybt_web_athletes (race_id, athlete_key, seq_no, bib, first_name, middle_name, last_name, gender, distance_uid, club, category, country, city, town,
                status, gun_ms, mat_ms, finish_source, rank_overall, rank_gender, rank_category, verification) FROM STDIN (FORMAT BINARY)
            """, ct).ConfigureAwait(false))
        {
            foreach (var a in data.Athletes)
            {
                await w.StartRowAsync(ct).ConfigureAwait(false);
                await w.WriteAsync(raceId, NpgsqlDbType.Bigint, ct).ConfigureAwait(false);
                foreach (var s in new[] { a.Key, a.SeqNo, a.Bib, a.FirstName, a.MiddleName, a.LastName, a.Gender, a.DistanceUid, a.Club, a.Category, a.Country, a.City, a.Town, a.Status })
                    await w.WriteAsync(s, NpgsqlDbType.Text, ct).ConfigureAwait(false);
                await WriteLong(w, a.GunMs, ct).ConfigureAwait(false);
                await WriteLong(w, a.MatMs, ct).ConfigureAwait(false);
                await w.WriteAsync(a.FinishSource, NpgsqlDbType.Text, ct).ConfigureAwait(false);
                await WriteInt(w, a.RankOverall, ct).ConfigureAwait(false);
                await WriteInt(w, a.RankGender, ct).ConfigureAwait(false);
                await WriteInt(w, a.RankCategory, ct).ConfigureAwait(false);
                await w.WriteAsync(a.Verification, NpgsqlDbType.Text, ct).ConfigureAwait(false);
            }
            await w.CompleteAsync(ct).ConfigureAwait(false);
        }
        await using (var w = await c.BeginBinaryImportAsync("COPY ybt_web_splits (race_id, athlete_key, seq, point_uid, gun_ms, source) FROM STDIN (FORMAT BINARY)", ct).ConfigureAwait(false))
        {
            foreach (var a in data.Athletes)
            {
                int seq = 0;
                foreach (var s in a.Splits)
                {
                    await w.StartRowAsync(ct).ConfigureAwait(false);
                    await w.WriteAsync(raceId, NpgsqlDbType.Bigint, ct).ConfigureAwait(false);
                    await w.WriteAsync(a.Key, NpgsqlDbType.Text, ct).ConfigureAwait(false);
                    await w.WriteAsync(seq++, NpgsqlDbType.Integer, ct).ConfigureAwait(false);
                    await w.WriteAsync(s.PointUid, NpgsqlDbType.Text, ct).ConfigureAwait(false);
                    await WriteLong(w, s.GunMs, ct).ConfigureAwait(false);
                    await w.WriteAsync(s.Source, NpgsqlDbType.Text, ct).ConfigureAwait(false);
                }
            }
            await w.CompleteAsync(ct).ConfigureAwait(false);
        }
        var row = (await Query(c, tx, $"""
            UPDATE ybt_web_races SET results_revision = @v, athletes = @a, started = @s, finished = @f, updated_utc = @t, results_utc = @t
            WHERE race_id = @r RETURNING {WebColumns}
            """, MapWeb, ct, ("v", data.Revision), ("a", counts.Athletes), ("s", counts.Started), ("f", counts.Finished), ("t", utc), ("r", raceId)).ConfigureAwait(false)).Single();
        await InsertAudit(c, tx, audit with { Detail = $"Web {row.WebId}. " + audit.Detail }, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return new WebSaveResult(row, true, created > 0);
    }, ct);

    private static Task WriteLong(NpgsqlBinaryImporter w, long? v, CancellationToken ct) =>
        v is long x ? w.WriteAsync(x, NpgsqlDbType.Bigint, ct) : w.WriteNullAsync(ct);

    private static Task WriteInt(NpgsqlBinaryImporter w, int? v, CancellationToken ct) =>
        v is int x ? w.WriteAsync(x, NpgsqlDbType.Integer, ct) : w.WriteNullAsync(ct);

    public Task<IReadOnlyList<WebRace>> ListWebRacesAsync(CancellationToken ct) => Run<IReadOnlyList<WebRace>>(async c =>
        await Query(c, null, $"SELECT {WebColumns} FROM ybt_web_races ORDER BY web_id", MapWeb, ct).ConfigureAwait(false), ct);

    public Task<WebRace?> GetWebRaceAsync(long webId, CancellationToken ct) => Run<WebRace?>(async c =>
        (await Query(c, null, $"SELECT {WebColumns} FROM ybt_web_races WHERE web_id = @w", MapWeb, ct, ("w", webId)).ConfigureAwait(false)).FirstOrDefault(), ct);

    public Task<WebResultsUpload?> GetWebResultsAsync(long raceId, CancellationToken ct) => Run<WebResultsUpload?>(async c =>
    {
        var rev = await Query(c, null, "SELECT results_revision FROM ybt_web_races WHERE race_id = @r", r => r.GetInt64(0), ct, ("r", raceId)).ConfigureAwait(false);
        if (rev.Count == 0 || rev[0] == 0) return null;
        var points = (await Query(c, null, "SELECT distance_uid, point_uid, name, role, meters FROM ybt_web_points WHERE race_id = @r ORDER BY distance_uid, seq",
            r => (D: r.GetString(0), P: new WebPoint(r.GetString(1), r.GetString(2), r.GetString(3), r.GetDouble(4))), ct, ("r", raceId)).ConfigureAwait(false))
            .GroupBy(x => x.D).ToDictionary(g => g.Key, g => (IReadOnlyList<WebPoint>)[.. g.Select(x => x.P)]);
        var distances = await Query(c, null, "SELECT distance_uid, name, meters, official_start FROM ybt_web_distances WHERE race_id = @r ORDER BY seq",
            r => new WebDistance(r.GetString(0), r.GetString(1), r.GetDouble(2), r.IsDBNull(3) ? null : r.GetString(3), points.GetValueOrDefault(r.GetString(0)) ?? []),
            ct, ("r", raceId)).ConfigureAwait(false);
        var splits = (await Query(c, null, "SELECT athlete_key, point_uid, gun_ms, source FROM ybt_web_splits WHERE race_id = @r ORDER BY athlete_key, seq",
            r => (K: r.GetString(0), S: new WebSplit(r.GetString(1), r.IsDBNull(2) ? null : r.GetInt64(2), r.GetString(3))), ct, ("r", raceId)).ConfigureAwait(false))
            .GroupBy(x => x.K).ToDictionary(g => g.Key, g => (IReadOnlyList<WebSplit>)[.. g.Select(x => x.S)]);
        var athletes = await Query(c, null, """
            SELECT athlete_key, seq_no, bib, first_name, middle_name, last_name, gender, distance_uid, club, category, country, city, town, status,
                   gun_ms, mat_ms, finish_source, rank_overall, rank_gender, rank_category, verification
            FROM ybt_web_athletes WHERE race_id = @r ORDER BY distance_uid, rank_overall NULLS LAST, bib
            """, r => new WebAthlete(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7),
                r.GetString(8), r.GetString(9), r.GetString(10), r.GetString(11), r.GetString(12), r.GetString(13),
                r.IsDBNull(14) ? null : r.GetInt64(14), r.IsDBNull(15) ? null : r.GetInt64(15), r.GetString(16),
                r.IsDBNull(17) ? null : r.GetInt32(17), r.IsDBNull(18) ? null : r.GetInt32(18), r.IsDBNull(19) ? null : r.GetInt32(19), r.GetString(20),
                splits.GetValueOrDefault(r.GetString(0)) ?? []), ct, ("r", raceId)).ConfigureAwait(false);
        return new WebResultsUpload(rev[0], distances, athletes);
    }, ct);

    public Task<WebRace> SetWebPublicationAsync(long webId, WebPublication publication, DateTime utc, AuditEntry audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        var rows = await Query(c, tx, $"""
            UPDATE ybt_web_races SET publication = @p, updated_utc = @t, published_utc = CASE WHEN @p = 'hidden' THEN published_utc ELSE @t END
            WHERE web_id = @w RETURNING {WebColumns}
            """, MapWeb, ct, ("p", WebResultsService.Code(publication)), ("t", utc), ("w", webId)).ConfigureAwait(false);
        if (rows.Count == 0) throw new StoreNotFoundException("Web yarış kimliği bulunamadı.");
        await InsertAudit(c, tx, audit, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return rows[0];
    }, ct);
}
