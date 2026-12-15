using Ybt.Server.Admin;

namespace Server.Tests;

/// <summary>Revizyon 92: bellek içi saha chip okumaları (aynı reader + aynı ham satır tek kayıt — PostgreSQL UNIQUE gibi).</summary>
public sealed partial class MemoryAdminStore
{
    private readonly List<CentralChipRead> _chipReads = [];
    private long _nextChipSeq;

    public IReadOnlyList<CentralChipRead> ChipReadsForTest => Do(() => _chipReads.ToList());

    public Task<int> SaveChipReadsAsync(IReadOnlyList<CentralChipRead> rows, CancellationToken ct) => Run(() =>
    {
        int added = 0;
        foreach (var r in rows)
        {
            if (_chipReads.Any(x => x.ReaderUid == r.ReaderUid && x.RawLine == r.RawLine)) continue;
            _chipReads.Add(r with { Seq = ++_nextChipSeq });
            added++;
        }
        return added;
    });

    public Task<IReadOnlyList<CentralChipRead>> ListChipReadsAsync(string raceUid, long after, int limit, CancellationToken ct) => Run(() =>
        (IReadOnlyList<CentralChipRead>)[.. _chipReads.Where(r => r.RaceUid == raceUid && r.Seq > after).OrderBy(r => r.Seq).Take(limit)]);
}
