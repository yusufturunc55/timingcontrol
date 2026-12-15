using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;

namespace Timing.App;

public sealed partial class EventRuntime
{
    /// <summary>Revizyon 63: saat işlemleri kaydı (YBT.db meta, JSON listesi, en çok 200; ham okuma / sonuç DEĞİŞMEZ).</summary>
    public const string ClockOperationsKey = "reader_clock_operations_r63";

    /// <summary>Revizyon 63: IPICO kontrol portu (belgelenmiş 9999; testte sahte sunucunun portu).</summary>
    public int IpicoControlPort { get => Clock.ControlPort; set => Clock.ControlPort = value; }

    /// <summary>Revizyon 63: yerel ağ adresleri (testte sabit liste).</summary>
    public Func<IReadOnlyList<LocalAddress>> LocalAddresses { get => Clock.LocalAddresses; set => Clock.LocalAddresses = value; }

    /// <summary>Son doğrudan (getdate) ölçüm, süresi dolmadıysa.</summary>
    public DirectClockMeasurement? DirectClockOf(int readerId) => Clock.DirectClockOf(readerId);

    /// <summary>Revizyon 99: reader'ın son KESİN (ek ölçümle doğrulanmış) saat kararı; yoksa null.</summary>
    public Timing.Clock.ClockVerdict? DecidedClockVerdictOf(int readerId) => Clock.DecidedVerdictOf(readerId);

    /// <summary>
    /// Revizyon 63: reader saatini değiştirmeyi engelleyen durum — resmi start verilmiş ve sonuçları kesinleşmemiş yarış (aktif yarış), simülasyon,
    /// salt okunur yarış. Engel yoksa null. Saat ÖLÇMEK her zaman serbesttir.
    /// </summary>
    public string? ClockChangeBlocker()
    {
        if (DataClass != DataClass.Real) return "Simülasyon yarışında gerçek reader saati değiştirilmez.";
        if (ReadOnly) return "Yarış salt okunur açık; reader saati değiştirilmez.";
        var started = Engine.Races.Where(r => r.GunTime is not null).Select(r => r.Name)
            .Concat(Groups.Where(g => g.GunTime is not null).Select(g => g.Name)).ToList();
        if (started.Count > 0 && !ResultsFinal)
        {
            return $"Aktif yarış var: resmi start verilmiş ({string.Join(", ", started)}) ve sonuçlar kesinleşmedi. Yarış sırasında reader saati " +
                   "değiştirilmez (geçiş zamanları etkilenir); eşitlemeyi yarış başlamadan önce yapın. Saat ölçümü yapılabilir.";
        }
        return null;
    }

    private (ReaderRuntime Reader, string? Problem) ControlTarget(int readerId)
    {
        var r = Readers.FirstOrDefault(x => x.Config.Id == readerId) ?? throw new ArgumentException("Reader bulunamadı.");
        var c = r.Config;
        if (IsFileReader(c)) return (r, "Dosya kaynağı; bağlanılacak cihaz yok.");
        if (IsRemovedReader(c.Id)) return (r, "Reader yarıştan kaldırıldı.");
        if (HasNoAddress(c) || !IPAddress.TryParse(c.Host.Trim(), out _)) return (r, "Reader IP adresi tanımlı değil.");
        return (r, null);
    }

    /// <summary>Doğrudan ölçümün referansa göre raporu (belirsizlik = ölçüm aralığı + referans).</summary>
    public ReaderClockReport ReportFor(DirectClockMeasurement m) => Clock.ReportFor(m);

    /// <param name="ApplyDelayMs">Revizyon 65: bu eşitlemede ÖLÇÜLEN setdate işleme gecikmesi (sonraki eşitlemelerde kullanılır).</param>
    private sealed record ClockOperation(DateTime Utc, int ReaderId, string Reader, string Host, string ApprovedBy, bool Done, string Detail,
        double? DriftBeforeMs, double? DriftAfterMs, IReadOnlyList<string> Commands, IReadOnlyList<string> Replies,
        double? ApplyDelayMs = null, double? DurationMs = null, int? Queries = null, bool? Changed = null);

    /// <summary>Saat işlemini yarış dosyasına (meta) da yazar — yalnızca gerçek ve yazılabilir yarışta. Okuma / sonuç verisine dokunmaz.</summary>
    private void RecordClockOperation(ReaderClockOperation op)
    {
        if (DataClass != DataClass.Real || ReadOnly) return;
        try
        {
            var list = Db.GetSetting(ClockOperationsKey) is { Length: > 0 } json ? JsonSerializer.Deserialize<List<ClockOperation>>(json) ?? [] : [];
            list.Add(new ClockOperation(DateTime.UtcNow, op.Reader.Id, op.Reader.Name, op.Reader.Host, op.ApprovedBy, op.Done, op.Detail, op.DriftBefore?.TotalMilliseconds,
                op.DriftAfter?.TotalMilliseconds, [.. op.Commands], [.. op.Replies], op.Outcome?.ApplyDelayMeasured?.TotalMilliseconds, op.Outcome?.Duration.TotalMilliseconds,
                op.Outcome?.Queries, op.Outcome?.Changed));
            if (list.Count > 200) list.RemoveRange(0, list.Count - 200);
            Db.SetSetting(ClockOperationsKey, JsonSerializer.Serialize(list));
        }
        catch (JsonException ex)
        {
            _log.Error("Saat işlemi kaydı okunamadı (reader_clock_operations_r63); yeni kayıt yazılmadı, günlükte var.", ex);
        }
    }

    /// <summary>Kayıtlı saat işlemleri sayısı (tanılama / test).</summary>
    public int ClockOperationCount()
    {
        if (Db.GetSetting(ClockOperationsKey) is not { Length: > 0 } json) return 0;
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetArrayLength();
    }
}
