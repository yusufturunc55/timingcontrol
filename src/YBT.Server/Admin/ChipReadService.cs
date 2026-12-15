using System.Globalization;

namespace Ybt.Server.Admin;

/// <summary>Revizyon 92: Agent'ın gönderdiği bir ham chip okuması (Agent'ın yerel numarası + reader'ın ürettiği özgün satır).</summary>
public sealed record DeviceReadUpload(long Id, string? RaceUid, string? PointUid, string? ReaderUid, string? Chip, string? ReaderTime, string? RawLine, DateTime ReceivedUtc);

public sealed record DeviceReadsRequest(IReadOnlyList<DeviceReadUpload>? Reads);

/// <summary>Merkezde saklanan saha chip okuması. <see cref="Seq"/> sunucunun artan sıra numarasıdır (YBT.exe imleci).</summary>
public sealed record CentralChipRead(long Seq, long ComputerId, long AgentReadId, string RaceUid, string PointUid, string ReaderUid, string Chip, string ReaderTime,
    string RawLine, DateTime ReceivedUtc, DateTime StoredUtc);

/// <summary>Yazma sonucu: kabul edilen (yeni ya da zaten kayıtlı) Agent numaraları ve reddedilenler (neden ile; Agent bunları yeniden göndermez).</summary>
public sealed record DeviceReadsResult(IReadOnlyList<long> Accepted, int Stored, IReadOnlyList<DeviceReadRejection> Rejected);

public sealed record DeviceReadRejection(long Id, string Reason);

/// <summary>
/// Revizyon 92: saha chip okumalarının merkezi kopyası. Agent (cihaz anahtarı) ham okumaları gönderir; aynı reader + aynı ham satır tek kayıttır
/// (yeniden gönderim mükerrer oluşturmaz). YBT.exe yarış anahtarıyla yalnızca OKUR. Ham satır ve reader zamanı değiştirilmez; kayıt silinmez.
/// </summary>
public sealed class ChipReadService(IAdminStore store, TimeProvider time, ILogger<ChipReadService> log)
{
    public const int MaxBatch = 1000;
    public const int MaxList = 5000;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<DeviceReadsResult> SaveAsync(DeviceCredential cred, DeviceReadsRequest req, CancellationToken ct)
    {
        var reads = req.Reads ?? [];
        if (reads.Count > MaxBatch) throw new AdminValidationException($"Bir istekte en çok {MaxBatch} okuma gönderilebilir.");
        var now = Now;
        var rows = new List<CentralChipRead>();
        var accepted = new List<long>();
        var rejected = new List<DeviceReadRejection>();
        foreach (var r in reads)
        {
            if (Problem(r) is { } problem)
            {
                rejected.Add(new(r.Id, problem));
                continue;
            }
            rows.Add(new CentralChipRead(0, cred.ComputerId, r.Id, Guid.Parse(r.RaceUid!).ToString("D"), (r.PointUid ?? "").Trim().ToLowerInvariant(),
                r.ReaderUid!.Trim().ToLowerInvariant(), r.Chip!.Trim(), r.ReaderTime!.Trim(), r.RawLine!, DateTime.SpecifyKind(r.ReceivedUtc, DateTimeKind.Utc), now));
            accepted.Add(r.Id);
        }
        int stored = rows.Count == 0 ? 0 : await store.SaveChipReadsAsync(rows, ct).ConfigureAwait(false);
        if (stored > 0 || rejected.Count > 0)
            log.LogInformation("Saha chip okumaları: bilgisayar {Computer} — {Stored} yeni, {Duplicates} zaten kayıtlı, {Rejected} reddedildi.",
                cred.ComputerId, stored, rows.Count - stored, rejected.Count);
        return new DeviceReadsResult(accepted, stored, rejected);
    }

    /// <summary>Bir yarışın <paramref name="after"/> sıra numarasından sonraki okumaları (artan sırayla; reader ve bilgisayar adıyla).</summary>
    public async Task<object> ListAsync(string raceUid, long after, int limit, CancellationToken ct)
    {
        string uid = Guid.TryParse(raceUid, out var g) && g != Guid.Empty ? g.ToString("D") : throw new AdminValidationException("Yarış kimliği geçersiz.");
        limit = Math.Clamp(limit <= 0 ? 2000 : limit, 1, MaxList);
        var rows = await store.ListChipReadsAsync(uid, Math.Max(0, after), limit, ct).ConfigureAwait(false);
        var readers = (await store.ListReadersAsync(ct).ConfigureAwait(false)).ToDictionary(r => r.DeviceUid.ToLowerInvariant(), r => r.Name, StringComparer.Ordinal);
        var computers = (await store.ListComputersAsync(ct).ConfigureAwait(false)).ToDictionary(c => c.Id, c => c.Name);
        return new
        {
            raceUid = uid,
            reads = rows.Select(r => new
            {
                seq = r.Seq,
                pointUid = r.PointUid,
                readerUid = r.ReaderUid,
                readerName = readers.GetValueOrDefault(r.ReaderUid, ""),
                computerName = computers.GetValueOrDefault(r.ComputerId, ""),
                chip = r.Chip,
                readerTime = r.ReaderTime,
                rawLine = r.RawLine,
                receivedUtc = r.ReceivedUtc,
                storedUtc = r.StoredUtc,
            }),
            last = rows.Count == 0 ? Math.Max(0, after) : rows[^1].Seq,
            more = rows.Count == limit,
        };
    }

    private static string? Problem(DeviceReadUpload r)
    {
        if (r.Id <= 0) return "Okuma numarası geçersiz.";
        if (!Guid.TryParse(r.RaceUid, out var g) || g == Guid.Empty) return "Yarış kimliği geçersiz.";
        if (string.IsNullOrWhiteSpace(r.ReaderUid) || r.ReaderUid.Length > 100) return "Reader kimliği geçersiz.";
        if ((r.PointUid ?? "").Length > 100) return "Kontrol noktası kimliği çok uzun.";
        if (string.IsNullOrWhiteSpace(r.Chip) || r.Chip.Length > 64 || !r.Chip.All(char.IsAsciiLetterOrDigit)) return "Chip numarası geçersiz.";
        if (string.IsNullOrWhiteSpace(r.ReaderTime) || r.ReaderTime.Length > 32
            || !DateTime.TryParseExact(r.ReaderTime.Trim(), "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return "Reader zamanı geçersiz.";
        if (string.IsNullOrEmpty(r.RawLine) || r.RawLine.Length > 512 || r.RawLine.Any(char.IsControl)) return "Ham satır geçersiz.";
        return null;
    }
}
