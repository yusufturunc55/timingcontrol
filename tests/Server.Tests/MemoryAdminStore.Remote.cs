using Ybt.Server.Admin;

namespace Server.Tests;

/// <summary>Revizyon 96 (2. aşama): bellek içi uzaktan komutlar (PostgreSQL uygulamasıyla aynı anlam).</summary>
public sealed partial class MemoryAdminStore
{
    private readonly List<DeviceCommand> _commands = [];
    private readonly Dictionary<long, DeviceHealthRecord> _health = [];

    public Task<DeviceCommand> CreateCommandAsync(DeviceCommand command, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        if (command.RequestId.Length > 0 && _commands.FirstOrDefault(c => c.RequestId == command.RequestId) is { } existing) return existing;
        if (_commands.Any(c => c.Uid == command.Uid)) throw new StoreDuplicateException("uid", "Komut kimliği zaten var.");
        var created = command with { Id = _nextId++ };
        _commands.Add(created);
        AddAudit(audit);
        return created;
    });

    public Task<DeviceCommand?> GetCommandAsync(string uid, CancellationToken ct) => Run(() => _commands.FirstOrDefault(c => c.Uid == uid));

    public Task<IReadOnlyList<DeviceCommand>> ListCommandsAsync(long? computerId, int limit, CancellationToken ct) => Run(() =>
        (IReadOnlyList<DeviceCommand>)[.. _commands.Where(c => computerId is null || c.ComputerId == computerId).OrderByDescending(c => c.Id).Take(Math.Clamp(limit, 1, 1000))]);

    public Task<IReadOnlyList<DeviceCommand>> ListActiveCommandsAsync(CancellationToken ct) => Run(() =>
        (IReadOnlyList<DeviceCommand>)[.. _commands.Where(c => CommandStates.IsActive(c.State)).OrderBy(c => c.Id)]);

    public Task<bool> UpdateCommandAsync(DeviceCommand command, string expectedState, AuditEntry? audit, CancellationToken ct) => Run(() =>
    {
        int i = _commands.FindIndex(c => c.Uid == command.Uid);
        if (i < 0 || _commands[i].State != expectedState) return false;
        var old = _commands[i];
        _commands[i] = old with
        {
            State = command.State, DeliveredUtc = command.DeliveredUtc, StartedUtc = command.StartedUtc, CompletedUtc = command.CompletedUtc,
            Message = command.Message, Result = command.Result,
        };
        AddAudit(audit);
        return true;
    });

    public Task SaveDeviceHealthAsync(DeviceHealthRecord record, CancellationToken ct) => Run(() => { _health[record.ComputerId] = record; });

    public Task<IReadOnlyList<DeviceHealthRecord>> ListDeviceHealthAsync(CancellationToken ct) => Run(() =>
        (IReadOnlyList<DeviceHealthRecord>)[.. _health.Values.OrderBy(h => h.ComputerId)]);
}
