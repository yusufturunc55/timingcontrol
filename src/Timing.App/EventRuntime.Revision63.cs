using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;

namespace Timing.App;

/// <summary>Revizyon 63: "Zamanı Eşitle" sonucu. <see cref="Done"/> yalnızca setdate gönderildi, reader yanıtladı VE yeniden ölçümde fark tolerans içinde.</summary>
/// <param name="ReferenceVerified">Eşitleme NTP ile doğrulanmış referansa göre yapıldı (false = bilgisayar saati, NTP doğrulanmadı).</param>
/// <param name="Changed">Revizyon 65: reader saati değiştirildi (false = güvenilir ölçümle zaten hedef aralıkta; setdate gönderilmedi).</param>
/// <param name="Duration">Revizyon 65: toplam eşitleme süresi (Eşitle'den sonuca; onay penceresi hariç).</param>
/// <param name="Queries">Revizyon 65: reader'a gönderilen saat komutu sayısı (getdate + setdate; help hariç).</param>
/// <param name="TargetMet">Revizyon 65: |fark| + belirsizlik ≤ hedef (50 ms).</param>
/// <param name="Phases">Revizyon 65: aşama süreleri metni (ölçüm, bekleme, setdate, doğrulama).</param>
public sealed record ReaderClockSyncResult(bool Done, string Message, bool ReferenceVerified, TimeSpan? DriftBefore, TimeSpan? DriftAfter,
    TimeSpan? UncertaintyAfter, IReadOnlyList<string> Commands, IReadOnlyList<string> Replies, ReaderControlReport? Before, ReaderControlReport? After,
    bool Changed = false, TimeSpan? Duration = null, int Queries = 0, TimeSpan? UncertaintyBefore = null, bool TargetMet = false, string Phases = "",
    int SetDates = 0, TimeSpan? ApplyDelay = null, string Protocol = ReaderClockSynchronizer.ProtocolText);

public sealed partial class EventRuntime
{
    /// <summary>Revizyon 63: saat işlemleri kaydı (YBT.db meta, JSON listesi, en çok 200; ham okuma / sonuç DEĞİŞMEZ).</summary>
    public const string ClockOperationsKey = "reader_clock_operations_r63";

    /// <summary>Doğrudan ölçüm bu süre boyunca durum ışığında esas alınır (sonra canlı okuma tahminine dönülür).</summary>
    public static readonly TimeSpan DirectClockValidFor = TimeSpan.FromMinutes(15);

    /// <summary>Revizyon 63: IPICO kontrol portu (belgelenmiş 9999; testte sahte sunucunun portu).</summary>
    public int IpicoControlPort { get; set; } = IpicoControlProtocol.DefaultPort;

    /// <summary>Revizyon 63: yerel ağ adresleri (testte sabit liste).</summary>
    public Func<IReadOnlyList<LocalAddress>> LocalAddresses { get; set; } = LocalRoute.Current;

    private readonly ConcurrentDictionary<int, DirectClockMeasurement> _directClock = new();

    /// <summary>Son doğrudan (getdate) ölçüm, süresi dolmadıysa.</summary>
    public DirectClockMeasurement? DirectClockOf(int readerId) =>
        _directClock.TryGetValue(readerId, out var m) && DateTime.UtcNow - m.MeasuredUtc <= DirectClockValidFor ? m : null;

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

    /// <summary>Kontrol bağlantısını reader ile aynı alt ağdaki yerel adresten açar (Wi-Fi'ye sapmasın). Windows ağ ayarı değiştirilmez.</summary>
    private async Task<(IpicoControlClient Client, string Interface)> OpenControlAsync(ReaderConfig c, CancellationToken ct)
    {
        var target = IPAddress.Parse(c.Host.Trim());
        var same = LocalRoute.SameSubnet(LocalAddresses(), target);
        var local = same.FirstOrDefault()?.Address;
        string iface = ReaderClockProbe.Describe(local, same);
        try
        {
            var client = await IpicoControlClient.ConnectAsync(target.ToString(), IpicoControlPort, local, TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
            return (client, iface);
        }
        catch (Exception ex) when (ex is SocketException or TimeoutException or IOException)
        {
            throw new IOException($"Reader kontrol portuna ({target}:{IpicoControlPort}) ulaşılamadı — yerel arayüz: {iface}. {ex.Message} " +
                                  "Reader açık mı, Ethernet kablosu takılı mı, IP adresi doğru mu? (Windows ağ ayarları değiştirilmedi.)", ex);
        }
    }

    /// <summary>Doğrudan ölçümün referansa göre raporu (Revizyon 54 hesabı; belirsizlik = ölçüm aralığı + referans).</summary>
    public ReaderClockReport ReportFor(DirectClockMeasurement m)
    {
        var utc = DateTime.UtcNow;
        var local = TimeZoneInfo.Local.GetUtcOffset(utc);
        return ReaderClockMath.Compute(m.ReaderMinusPcLocal(local), m.Queries, ReferenceClock?.Current,
            ReferenceClock?.StatusText ?? "Referans saat kaynağı yok (NTP ölçümü yapılmadı).", local, ReferenceZone.GetUtcOffset(utc), ClockTolerance, utc,
            readerUncertainty: m.HalfWidth, direct: true);
    }

    private static string Short(string s)
    {
        s = s.Replace("\r", " ").Replace("\n", " ").Trim();
        return s.Length == 0 ? "(boş)" : s.Length > 300 ? s[..300] + "…" : s;
    }

    /// <param name="ApplyDelayMs">Revizyon 65: bu eşitlemede ÖLÇÜLEN setdate işleme gecikmesi (sonraki eşitlemelerde kullanılır).</param>
    private sealed record ClockOperation(DateTime Utc, int ReaderId, string Reader, string Host, string ApprovedBy, bool Done, string Detail,
        double? DriftBeforeMs, double? DriftAfterMs, IReadOnlyList<string> Commands, IReadOnlyList<string> Replies,
        double? ApplyDelayMs = null, double? DurationMs = null, int? Queries = null, bool? Changed = null);

    /// <summary>Saat işlemini yarış dosyasına (meta) da yazar — yalnızca gerçek ve yazılabilir yarışta. Okuma / sonuç verisine dokunmaz.</summary>
    private void RecordClockOperation(ReaderConfig c, string who, bool done, string detail, TimeSpan? d0, TimeSpan? d1, List<string> commands, List<string> replies,
        ReaderClockSyncOutcome? outcome = null)
    {
        if (DataClass != DataClass.Real || ReadOnly) return;
        try
        {
            var list = Db.GetSetting(ClockOperationsKey) is { Length: > 0 } json ? JsonSerializer.Deserialize<List<ClockOperation>>(json) ?? [] : [];
            list.Add(new ClockOperation(DateTime.UtcNow, c.Id, c.Name, c.Host, who, done, detail, d0?.TotalMilliseconds, d1?.TotalMilliseconds, [.. commands], [.. replies],
                outcome?.ApplyDelayMeasured?.TotalMilliseconds, outcome?.Duration.TotalMilliseconds, outcome?.Queries, outcome?.Changed));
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
