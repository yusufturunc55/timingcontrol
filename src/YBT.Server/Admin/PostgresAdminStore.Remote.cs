using Npgsql;

namespace Ybt.Server.Admin;

/// <summary>Revizyon 96 (2. aşama): uzaktan komutlar ve sağlık bildirimi (migration 10). Komut kayıtları silinmez; durum yalnızca koşullu güncellenir.</summary>
public sealed partial class PostgresAdminStore
{
    private const string CommandColumns = "id, uid, request_id, computer_id, reader_uid, command, args, state, created_utc, created_by, client_ip, expires_utc, "
        + "delivered_utc, started_utc, completed_utc, message, result, race_state, confirmed";

    private static DeviceCommand MapCommand(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.GetString(5),
        r.GetString(6), r.GetString(7), UtcReq(r, 8), r.GetString(9), r.GetString(10), UtcReq(r, 11), Utc(r, 12), Utc(r, 13), Utc(r, 14), r.GetString(15),
        r.GetString(16), r.GetString(17), r.GetBoolean(18));

    public Task<DeviceCommand> CreateCommandAsync(DeviceCommand cmd, AuditEntry audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        if (cmd.RequestId.Length > 0)
        {
            var existing = (await Query(c, tx, $"SELECT {CommandColumns} FROM ybt_device_commands WHERE request_id = @r", MapCommand, ct, ("r", cmd.RequestId))
                .ConfigureAwait(false)).FirstOrDefault();
            if (existing is not null)
            {
                await tx.CommitAsync(ct).ConfigureAwait(false);
                return existing;
            }
        }
        var created = (await Query(c, tx, $"""
            INSERT INTO ybt_device_commands (uid, request_id, computer_id, reader_uid, command, args, state, created_utc, created_by, client_ip, expires_utc,
                                             delivered_utc, started_utc, completed_utc, message, result, race_state, confirmed)
            VALUES (@uid, @req, @pc, @reader, @cmd, @args, @state, @created, @by, @ip, @exp, NULL, NULL, NULL, @msg, '', @race, @conf)
            RETURNING {CommandColumns}
            """, MapCommand, ct, ("uid", cmd.Uid), ("req", cmd.RequestId), ("pc", cmd.ComputerId), ("reader", cmd.ReaderUid), ("cmd", cmd.Command), ("args", cmd.Args),
            ("state", cmd.State), ("created", cmd.CreatedUtc), ("by", cmd.CreatedBy), ("ip", cmd.ClientIp), ("exp", cmd.ExpiresUtc), ("msg", cmd.Message),
            ("race", cmd.RaceState), ("conf", cmd.Confirmed)).ConfigureAwait(false)).Single();
        await InsertAudit(c, tx, audit, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return created;
    }, ct);

    public Task<DeviceCommand?> GetCommandAsync(string uid, CancellationToken ct) => Run(async c =>
        (await Query(c, null, $"SELECT {CommandColumns} FROM ybt_device_commands WHERE uid = @uid", MapCommand, ct, ("uid", uid)).ConfigureAwait(false))
        .FirstOrDefault(), ct);

    public Task<IReadOnlyList<DeviceCommand>> ListCommandsAsync(long? computerId, int limit, CancellationToken ct) => Run<IReadOnlyList<DeviceCommand>>(async c =>
        computerId is { } pc
            ? await Query(c, null, $"SELECT {CommandColumns} FROM ybt_device_commands WHERE computer_id = @pc ORDER BY id DESC LIMIT @l", MapCommand, ct,
                ("pc", pc), ("l", Math.Clamp(limit, 1, 1000))).ConfigureAwait(false)
            : await Query(c, null, $"SELECT {CommandColumns} FROM ybt_device_commands ORDER BY id DESC LIMIT @l", MapCommand, ct,
                ("l", Math.Clamp(limit, 1, 1000))).ConfigureAwait(false), ct);

    public Task<IReadOnlyList<DeviceCommand>> ListActiveCommandsAsync(CancellationToken ct) => Run<IReadOnlyList<DeviceCommand>>(async c =>
        await Query(c, null, $"SELECT {CommandColumns} FROM ybt_device_commands WHERE state IN ('pending', 'delivered', 'running') ORDER BY id", MapCommand, ct)
            .ConfigureAwait(false), ct);

    public Task<bool> UpdateCommandAsync(DeviceCommand cmd, string expectedState, AuditEntry? audit, CancellationToken ct) => Run(async c =>
    {
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        int n = await Exec(c, tx, """
            UPDATE ybt_device_commands SET state = @state, delivered_utc = @d, started_utc = @s, completed_utc = @c, message = @msg, result = @res
            WHERE uid = @uid AND state = @expected
            """, ct, ("state", cmd.State), ("d", cmd.DeliveredUtc), ("s", cmd.StartedUtc), ("c", cmd.CompletedUtc), ("msg", cmd.Message), ("res", cmd.Result),
            ("uid", cmd.Uid), ("expected", expectedState)).ConfigureAwait(false);
        if (n == 0) return false;
        if (audit is not null) await InsertAudit(c, tx, audit, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return true;
    }, ct);

    public Task SaveDeviceHealthAsync(DeviceHealthRecord r, CancellationToken ct) => Run(async c =>
        await Exec(c, null, """
            INSERT INTO ybt_device_health (computer_id, reported_utc, content) VALUES (@pc, @at, @content)
            ON CONFLICT (computer_id) DO UPDATE SET reported_utc = EXCLUDED.reported_utc, content = EXCLUDED.content
            """, ct, ("pc", r.ComputerId), ("at", r.ReportedUtc), ("content", r.Content)).ConfigureAwait(false), ct);

    public Task<IReadOnlyList<DeviceHealthRecord>> ListDeviceHealthAsync(CancellationToken ct) => Run<IReadOnlyList<DeviceHealthRecord>>(async c =>
        await Query(c, null, "SELECT computer_id, reported_utc, content FROM ybt_device_health ORDER BY computer_id",
            r => new DeviceHealthRecord(r.GetInt64(0), UtcReq(r, 1), r.GetString(2)), ct).ConfigureAwait(false), ct);
}
