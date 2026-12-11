using System.Globalization;

namespace Timing.Clock;

/// <param name="ReaderVsPc">Reader saati − bu bilgisayarın yerel saati (canlı okumalardan, en küçük gecikme yöntemi). Yetersiz okumada null.</param>
/// <param name="PcVsReference">Bilgisayar saati − referans (NTP). Referans doğrulanmadıysa null.</param>
/// <param name="ReaderVsReference">Reader saati − referans saat (Türkiye saati), saat dilimi farkı dahil.</param>
/// <param name="ZoneShift">Farkın saat dilimi kaynaklı kısmı (15 dk katı; gerçek sapma ile karıştırılmaz). Yoksa sıfır.</param>
/// <param name="Drift">Gerçek saat sapması (saat dilimi farkı çıkarılmış).</param>
/// <param name="Uncertainty">Ölçüm belirsizliği (NTP gidiş-dönüşünün yarısı + reader zaman çözünürlüğü).</param>
public sealed record ReaderClockReport(bool ReferenceVerified, string ReferenceText, TimeSpan? ReaderVsPc, int Samples, TimeSpan? PcVsReference,
    TimeSpan? ReaderVsReference, TimeSpan ZoneShift, TimeSpan? Drift, TimeSpan Uncertainty, TimeSpan Tolerance, bool Verified, string Reason,
    DateTime? ReaderClockNow, DateTime? ReferenceNow, bool Direct = false);

/// <summary>Revizyon 54: reader saat farkı hesabı (saf fonksiyonlar; test edilir).</summary>
public static class ReaderClockMath
{
    /// <summary>Pasif tahmin için gereken en az canlı okuma.</summary>
    public const int MinSamples = 5;

    /// <summary>IPICO okumasının zaman çözünürlüğü (salise) — pasif ölçümün en küçük belirsizliği.</summary>
    public static readonly TimeSpan ReaderResolution = TimeSpan.FromMilliseconds(10);

    /// <summary>Saat dilimi farkı sayılan en büyük artık (gerçek sapma bundan büyükse fark saat dilimi sayılmaz).</summary>
    public static readonly TimeSpan ZoneSlack = TimeSpan.FromMinutes(2);

    /// <summary>Toplam farkı saat dilimi (15 dk katı) ve gerçek sapma olarak ayırır.</summary>
    public static (TimeSpan Zone, TimeSpan Drift) SplitZone(TimeSpan total)
    {
        var quarter = TimeSpan.FromMinutes(15);
        long q = (long)Math.Round(total.Ticks / (double)quarter.Ticks, MidpointRounding.AwayFromZero);
        var zone = TimeSpan.FromTicks(q * quarter.Ticks);
        return q != 0 && (total - zone).Duration() <= ZoneSlack ? (zone, total - zone) : (TimeSpan.Zero, total);
    }

    /// <param name="localUtcOffset">Bu bilgisayarın saat dilimi farkı (UTC'ye göre).</param>
    /// <param name="referenceUtcOffset">Referans saat diliminin (Türkiye) UTC farkı.</param>
    public static ReaderClockReport Compute(TimeSpan? readerVsPc, int samples, ReferenceSample? reference, string referenceText,
        TimeSpan localUtcOffset, TimeSpan referenceUtcOffset, TimeSpan tolerance, DateTime pcUtcNow, TimeSpan? readerUncertainty = null, bool direct = false)
    {
        DateTime? referenceNow = reference is { } r0 ? DateTime.SpecifyKind(pcUtcNow - r0.PcOffset + referenceUtcOffset, DateTimeKind.Unspecified) : null;
        DateTime? readerNow = readerVsPc is { } rv ? DateTime.SpecifyKind(pcUtcNow + localUtcOffset + rv, DateTimeKind.Unspecified) : null;
        var uncertainty = (reference?.Uncertainty ?? TimeSpan.Zero) + (readerUncertainty ?? ReaderResolution);
        // Revizyon 63: doğrudan ölçüm (getdate) metinde belirtilir; canlı okuma tahmini değildir.
        string source = direct ? "Doğrudan ölçüm (getdate): " : "";
        if (readerVsPc is not TimeSpan readerPc)
        {
            string why = samples > 0
                ? $"Reader saati henüz ölçülemedi: {samples}/{MinSamples} canlı chip okuması (bağlantıdan sonra okuma gerekir)."
                : "Reader saati henüz ölçülmedi: bağlantıdan sonra canlı chip okuması gelmedi (YBT reader'a saat sorgusu göndermez).";
            return new ReaderClockReport(reference is not null, referenceText, null, samples, reference?.PcOffset, null, TimeSpan.Zero, null, uncertainty, tolerance,
                false, reference is null ? why + " " + referenceText : why, null, referenceNow);
        }
        if (reference is null)
        {
            return new ReaderClockReport(false, referenceText, readerPc, samples, null, null, TimeSpan.Zero, null, uncertainty, tolerance, false,
                source + $"Reader − bilgisayar farkı {ReferenceClock.Ms(readerPc)}; referans saat (NTP) doğrulanamadığı için reader saati doğrulanmış sayılmaz. {referenceText}",
                readerNow, null, direct);
        }
        var total = readerPc + reference.PcOffset + (localUtcOffset - referenceUtcOffset);
        var (zone, drift) = SplitZone(total);
        bool ok = zone == TimeSpan.Zero && drift.Duration() + uncertainty <= tolerance;
        string reason = source + (zone != TimeSpan.Zero
            ? $"Reader saati Türkiye saatinden {ZoneText(zone)} saat dilimi kadar farklı; gerçek sapma ayrıca {ReferenceClock.Ms(drift)}. Reader saat dilimi / saati kontrol edilmeli."
            : ok
                ? $"Saat farkı {ReferenceClock.Ms(drift)} (belirsizlik ±{uncertainty.TotalMilliseconds:0} ms) — tolerans ±{tolerance.TotalMilliseconds:0} ms içinde."
                : $"Saat farkı {ReferenceClock.Ms(drift)} (belirsizlik ±{uncertainty.TotalMilliseconds:0} ms) toleransı (±{tolerance.TotalMilliseconds:0} ms) aşıyor ya da doğrulanamıyor.");
        return new ReaderClockReport(true, referenceText, readerPc, samples, reference.PcOffset, total, zone, drift, uncertainty, tolerance, ok, reason, readerNow, referenceNow, direct);
    }

    public static string ZoneText(TimeSpan zone) =>
        (zone >= TimeSpan.Zero ? "+" : "−") + zone.Duration().ToString(zone.Duration().Minutes == 0 ? "%h" : @"h\:mm", CultureInfo.InvariantCulture) + " sa";

    /// <summary>Referans saat dilimi: Türkiye.</summary>
    public static TimeZoneInfo TurkeyZone()
    {
        foreach (string id in new[] { "Europe/Istanbul", "Turkey Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                // Bu sistemde bu kimlik yok; sıradaki denenir, en sonda sabit UTC+3 kullanılır.
            }
        }
        return TimeZoneInfo.CreateCustomTimeZone("TR", TimeSpan.FromHours(3), "Türkiye (UTC+03:00)", "Türkiye");
    }
}
