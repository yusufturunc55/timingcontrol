using System.Globalization;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 92: merkezden alınan saha okumalarının işlenme sonucu (günlük ve tanılama için; kişisel veri yok).</summary>
public sealed record CentralReadsApplyResult(int Received, int Added, int Duplicates, int OtherRace, int UnknownPoint, int Invalid, int UnknownChip, int NewReaders,
    long Cursor, IReadOnlyList<string> Problems);

public sealed partial class EventRuntime
{
    /// <summary>Merkezden alınan son saha okumasının sunucu sıra numarası (YBT.db meta; yarışa özgü).</summary>
    public const string CentralReadsCursorKey = "central_reads_seq_r92";

    public long CentralReadsCursor =>
        long.TryParse(Db.GetSetting(CentralReadsCursorKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) && v > 0 ? v : 0;

    /// <summary>
    /// Revizyon 92: saha bilgisayarlarının (Agent) merkeze aktardığı ham chip okumalarını bu yarışa işler. Okuma, alındığı kontrol noktasına
    /// (<c>&lt;yarış&gt;/p&lt;nokta&gt;</c>) ve yarıştaki merkezi reader kaydına (<c>merkezi:&lt;reader&gt;</c>) yazılır; reader kaydı yoksa o noktada
    /// bağlanılmayan (IP'siz) kayıt açılır. Mükerrer = aynı reader + aynı ham satır (canlı / dosya / yeniden gönderim). Ham satır ve reader zamanı
    /// DEĞİŞTİRİLMEZ; sonuç ortak motorda (<see cref="RaceEngine.ApplyRead"/>: resmi start, Min Lap, deneme kesimi) hesaplanır. Simülasyon yarışında çalışmaz.
    /// </summary>
    public CentralReadsApplyResult ApplyCentralReads(IReadOnlyList<CentralReadItem> reads, long cursor)
    {
        EnsureWritable();
        if (DataClass != DataClass.Real) throw new InvalidOperationException("Saha okumaları yalnızca gerçek yarışa işlenir (simülasyon ayrı tutulur).");
        string uid = CentralRaceUid ?? throw new InvalidOperationException("Yarış merkezi sunucuya gönderilmemiş.");
        string prefix = uid.ToLowerInvariant() + "/p";
        var problems = new List<string>();
        int otherRace = 0, unknownPoint = 0, invalid = 0, duplicates = 0, unknownChip = 0, newReaders = 0, added = 0;
        var points = Engine.Points.ToDictionary(p => p.Id);

        // Okumalar (reader, nokta) başına gruplanır; her grup kendi reader kaydına yazılır.
        var groups = new Dictionary<(string Reader, int Point), List<CentralReadItem>>();
        foreach (var r in reads)
        {
            string pu = (r.PointUid ?? "").Trim().ToLowerInvariant();
            if (!pu.StartsWith(prefix, StringComparison.Ordinal))
            {
                otherRace++;
                continue;
            }
            if (!int.TryParse(pu[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out int pointId) || !points.ContainsKey(pointId))
            {
                unknownPoint++;
                continue;
            }
            string readerUid = (r.ReaderUid ?? "").Trim().ToLowerInvariant();
            if (readerUid.Length == 0)
            {
                invalid++;
                continue;
            }
            var key = (readerUid, pointId);
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = [];
            list.Add(r);
        }

        foreach (var ((readerUid, pointId), items) in groups)
        {
            string deviceId = DeviceInventory.CentralPrefix + readerUid;
            var reader = Readers.FirstOrDefault(x => string.Equals(x.Config.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase))?.Config;
            if (reader is null)
            {
                // Yarışta bu merkezi reader'ın kaydı yok: okumaların kaybolmaması için okumanın noktasında bağlanılmayan kayıt açılır (IP yok, kapalı).
                string name = items[0].ReaderName is { Length: > 0 } n ? n : "Saha reader " + readerUid[..Math.Min(8, readerUid.Length)];
                try
                {
                    reader = SaveReader(new ReaderConfig(0, name, "", 0, pointId, false, deviceId, ComputerName: items[0].ComputerName ?? "")).Config;
                    newReaders++;
                    _log.Info($"Saha okumaları için reader kaydı açıldı: {name} ({points[pointId].Name}; bağlanılmaz).");
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    problems.Add($"{name}: reader kaydı açılamadı — {ex.Message}");
                    invalid += items.Count;
                    continue;
                }
            }
            int readerPoint = _readerPoint.GetValueOrDefault(reader.Id, reader.PointId);
            if (readerPoint != pointId)
            {
                // Yarıştaki reader başka noktaya bağlı: okuma yanlış noktaya yazılmaz (kurulum uyuşmazlığı — merkeze yeniden gönderilmeli).
                problems.Add($"\"{reader.Name}\" bu yarışta {points.GetValueOrDefault(readerPoint)?.Name ?? "başka nokta"} noktasında; saha okuması {points[pointId].Name} noktasından geldi. Okumalar işlenmedi.");
                unknownPoint += items.Count;
                continue;
            }
            var existing = Db.GetTagLinesForReader(reader.Id);
            var session = Guid.NewGuid();
            var now = DateTime.UtcNow;
            var rows = new List<RawRead>();
            foreach (var item in items)
            {
                var p = FindTagLine(item.RawLine ?? "");
                if (p is not { Kind: RecordKind.TagRead, Tag: not null } || !string.Equals(p.Tag.TagId, item.Chip, StringComparison.OrdinalIgnoreCase))
                {
                    invalid++;
                    continue;
                }
                if (!existing.Add(p.Raw))
                {
                    duplicates++;
                    continue;
                }
                rows.Add(new RawRead(reader.Id, session, p.Raw, p.Kind, p.LrcOk, p.Tag.TagId.ToLowerInvariant(), p.Tag.ReaderTime, p.Tag.SeenFlag, now, 0));
            }
            if (rows.Count == 0) continue;
            lock (_applyGate)
            {
                Db.AppendReads(rows);
                foreach (var row in rows)
                {
                    RememberLiveRaw(pointId, row.RawLine);
                    if (!row.LrcOk || row.TagId is null || row.ReaderTime is not DateTime t) continue;
                    if (!Engine.ApplyRead(row.TagId, pointId, t)) unknownChip++;
                }
            }
            added += rows.Count;
        }

        // İmleç YALNIZCA okumalar veritabanına yazıldıktan sonra ilerler (yeniden alınan okuma mükerrer sayılır, çoğalmaz).
        if (cursor > CentralReadsCursor) Db.SetSetting(CentralReadsCursorKey, cursor.ToString(CultureInfo.InvariantCulture));
        if (added > 0) RecalculateNow();
        if (reads.Count > 0)
        {
            _log.Info($"MERKEZİ SAHA OKUMALARI: alınan {reads.Count}, eklenen {added}, mükerrer {duplicates}, başka yarış {otherRace}, nokta eşleşmeyen {unknownPoint}, " +
                      $"geçersiz {invalid}, bilinmeyen chip {unknownChip}, yeni reader kaydı {newReaders}; imleç {cursor}.");
            foreach (var p in problems) _log.Warn("Saha okumaları: " + p);
        }
        return new CentralReadsApplyResult(reads.Count, added, duplicates, otherRace, unknownPoint, invalid, unknownChip, newReaders, Math.Max(cursor, CentralReadsCursor), problems);
    }
}
