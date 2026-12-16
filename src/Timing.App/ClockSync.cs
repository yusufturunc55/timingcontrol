using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 15-B: reader saatinin bu bilgisayarın saatine göre durumu.</summary>
public enum ClockState
{
    /// <summary>Ölçüm de elle doğrulama da yok (ör. yalnızca sonradan içe aktarılan dosya). Kullanıcı uyarılır.</summary>
    Unverified,
    /// <summary>Ölçülen ya da elle girilen fark tolerans içinde.</summary>
    Verified,
    /// <summary>Fark toleransı aşıyor. Kullanıcı uyarılır; zamanlar düzeltilmez.</summary>
    Drift,
    /// <summary>Simülasyon: sanal reader'lar ortak simülasyon saatini kullanır; ölçülmez.</summary>
    Simulation,
}

/// <param name="Offset">Reader saati − referans saat (+ = reader ileride). Bilinmiyorsa null.</param>
/// <param name="Source">Durumun dayanağı (canlı ölçüm / elle doğrulama / yok).</param>
public sealed record ReaderClockStatus(int ReaderId, string ReaderName, ClockState State, TimeSpan? Offset, int Samples, string Source, ClockCheck? LastCheck)
{
    public bool NeedsWarning => State is ClockState.Unverified or ClockState.Drift;
}

/// <summary>
/// Revizyon 15-B: reader saatlerini izler. Canlı her chip okumasında "bilgisayarın alış zamanı − reader'ın geçiş zamanı" farkı
/// saklanır; ağ gecikmesi her zaman pozitif olduğu için son okumalardaki EN KÜÇÜK fark saat farkının tahminidir (birikmiş / geç
/// gelen okumalar tahmini bozmaz). Okuma zamanları hiçbir şekilde değiştirilmez; yalnızca kullanıcı uyarılır.
/// Reader'a komut gönderilmez (saat sorgusu yok).
/// </summary>
public sealed class ClockSyncTracker
{
    /// <summary>Kabul edilen en büyük saat farkı.</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromMilliseconds(500);

    /// <summary>Tahmin için gereken en az canlı okuma.</summary>
    public const int MinSamples = ReaderClockMath.MinSamples;

    private const int Window = 200;
    private readonly Lock _gate = new();
    private readonly Dictionary<int, Queue<long>> _delays = [];

    /// <param name="referenceTime">Okumanın bu bilgisayara ulaştığı an, reader zamanıyla aynı saat düzleminde (yerel saat).</param>
    public void Observe(int readerId, DateTime readerTime, DateTime referenceTime)
    {
        long delay = (referenceTime - readerTime).Ticks;
        lock (_gate)
        {
            if (!_delays.TryGetValue(readerId, out var q)) _delays[readerId] = q = new Queue<long>(Window);
            q.Enqueue(delay);
            while (q.Count > Window) q.Dequeue();
        }
    }

    public void Forget(int readerId)
    {
        lock (_gate) _delays.Remove(readerId);
    }

    /// <summary>Ölçülen saat farkı (reader − referans) ve örnek sayısı. Yeterli örnek yoksa fark null.</summary>
    public (int Samples, TimeSpan? Offset) Estimate(int readerId)
    {
        lock (_gate)
        {
            if (!_delays.TryGetValue(readerId, out var q) || q.Count == 0) return (0, null);
            return q.Count < MinSamples ? (q.Count, null) : (q.Count, TimeSpan.FromTicks(-q.Min()));
        }
    }

    /// <summary>
    /// Durumu belirler. Canlı ölçüm varsa o esas alınır (doğrudan kanıt); yoksa son elle doğrulama; ikisi de yoksa "doğrulanmadı".
    /// </summary>
    public static ReaderClockStatus Evaluate(int readerId, string name, (int Samples, TimeSpan? Offset) measured, ClockCheck? lastCheck, bool simulation, TimeSpan? tolerance = null)
    {
        var limit = tolerance ?? Tolerance;
        if (simulation)
        {
            return new ReaderClockStatus(readerId, name, ClockState.Simulation, null, measured.Samples, "Simülasyon: sanal reader'lar ortak saat kullanır (ölçülmez).", lastCheck);
        }
        if (measured.Offset is TimeSpan m)
        {
            var state = m.Duration() <= limit ? ClockState.Verified : ClockState.Drift;
            return new ReaderClockStatus(readerId, name, state, m, measured.Samples, $"Canlı ölçüm ({measured.Samples} okuma)", lastCheck);
        }
        if (lastCheck is { } c)
        {
            var offset = TimeSpan.FromMilliseconds(c.OffsetMs);
            var state = offset.Duration() <= limit ? ClockState.Verified : ClockState.Drift;
            return new ReaderClockStatus(readerId, name, state, offset, measured.Samples, $"Elle doğrulama ({c.Method})", lastCheck);
        }
        return new ReaderClockStatus(readerId, name, ClockState.Unverified, null, measured.Samples,
            measured.Samples > 0 ? $"Yetersiz canlı okuma ({measured.Samples}/{MinSamples})" : "Ölçüm ya da elle doğrulama yok", null);
    }

    /// <summary>Farkı "+1,25 sn" biçiminde yazar.</summary>
    public static string OffsetText(TimeSpan? offset) =>
        offset is TimeSpan o ? (o >= TimeSpan.Zero ? "+" : "−") + o.Duration().TotalSeconds.ToString("0.00", System.Globalization.CultureInfo.CurrentCulture) + " sn" : "—";
}

/// <summary>
/// Revizyon 103: reader saat farkının bileşenleri ayrı ayrı. <paramref name="WindowsVsReference"/> = bu bilgisayarın Windows saati − NTP;
/// <paramref name="ReaderVsReference"/> = reader − NTP (saat dilimi ayrılmış, ± <paramref name="Uncertainty"/>); <paramref name="TransferLatency"/> =
/// canlı chip paketinin reader zamanından bilgisayara ulaşmasına kadar geçen EN KÜÇÜK süre (gönderme + ağ; yalnızca doğrudan ölçümle hesaplanabilir).
/// Bilinmeyen değer null.
/// </summary>
public sealed record ReaderClockBreakdown(TimeSpan? WindowsVsReference, TimeSpan? ReaderVsReference, TimeSpan Uncertainty, bool Direct,
    TimeSpan? TransferLatency, int ChipSamples, Timing.Clock.ClockVerdict Verdict, string Reason)
{
    private static string Ms(TimeSpan? t) => t is TimeSpan v ? Timing.Clock.ReferenceClock.Ms(v) : "bilinmiyor";

    /// <summary>Günlük / uyarı metni: üç bileşen ve ölçüm kaynağı.</summary>
    public string Text =>
        $"reader − NTP {Ms(ReaderVsReference)} (±{Uncertainty.TotalMilliseconds:0} ms, {(Direct ? "doğrudan ölçüm getdate" : $"canlı chip tahmini, {ChipSamples} okuma")}); " +
        $"Windows saati − NTP {Ms(WindowsVsReference)}; chip paketi aktarım gecikmesi {Ms(TransferLatency)}";
}
