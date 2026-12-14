namespace Timing.App.Tracking;

/// <summary>Revizyon 83: karşılaştırılan tahmin yöntemleri (geçmiş yarışlarda ölçülür; en düşük doğrulanmış hata veren kullanılır).</summary>
public enum PredictionMethod
{
    /// <summary>Starttan bu yana ortalama hız.</summary>
    ConstantAverage,
    /// <summary>Son geçerli etabın hızı.</summary>
    LastSegment,
    /// <summary>Etap hızlarının ağırlıklı ortalaması (yakın etaplar daha ağır).</summary>
    WeightedSegments,
    /// <summary>Geçmiş yarışların tempo dağılımı (benzer seviye) + sporcunun gerçek geçişlerinden kestirilen bitiriş süresi.</summary>
    HistoricalProfile,
}

/// <summary>
/// Revizyon 83: normalleştirilmiş tempo profili — mesafe oranında (0…1) geçen süre oranı (0…1). Geçmiş yarışların GERÇEK geçişlerinden
/// kurulur (elle / tahmini geçiş girmez). <see cref="MedianFinish"/> profilin ait olduğu seviyenin medyan bitiriş süresi (saniye).
/// </summary>
public sealed record PaceProfile(double MedianFinish, double[] Tau, int Samples)
{
    public const int GridSize = 51;   // 0, 0.02, …, 1.0

    public static double GridFraction(int i) => i / (double)(GridSize - 1);

    /// <summary>Mesafe oranındaki süre oranı (doğrusal ara değer; 0 → 0, 1 → 1).</summary>
    public double TimeFraction(double f)
    {
        if (f <= 0) return 0;
        if (f >= 1) return 1;
        double x = f * (GridSize - 1);
        int i = (int)x;
        double w = x - i;
        return Tau[i] + (Tau[i + 1] - Tau[i]) * w;
    }

    /// <summary>Düz tempo (geçmiş veri yokken yalnızca karşılaştırma / sınama için).</summary>
    public static PaceProfile Even(double medianFinish) =>
        new(medianFinish, [.. Enumerable.Range(0, GridSize).Select(GridFraction)], 0);
}

/// <summary>Bilinen bir gerçek nokta: metre ve resmi starttan geçen süre (saniye).</summary>
public readonly record struct KnownPoint(double Meters, double Seconds);

/// <summary>
/// Revizyon 83: tahmin hesapları. Girdi yalnızca sporcunun GERÇEK geçişleridir (başlangıç noktası resmi start = 0 m, 0 sn). Olağan dışı
/// etap (fiziksel olarak imkânsız hız ya da sporcunun kendi medyanından çok sapan) HIZ hesabına girmez — tek hatalı geçiş tahmini
/// kontrolsüz değiştirmez; konum yine son gerçek geçişe sabitlenir.
/// </summary>
public static class PacePredictor
{
    /// <summary>Kabul edilen etap hızı aralığı (m/sn). Yol koşusu dünya rekorları ~6,3 m/sn'nin altındadır; tekerlekli sandalye için pay bırakıldı.</summary>
    public const double MinSpeed = 0.4, MaxSpeed = 12.0;

    /// <summary>Geçerli etaplar: (metre, saniye) farkları — olağan dışı etaplar atılmış.</summary>
    public static List<(double Dm, double Ds, int End)> ValidSegments(IReadOnlyList<KnownPoint> known)
    {
        var segs = new List<(double Dm, double Ds, int End)>();
        var prev = new KnownPoint(0, 0);
        for (int i = 0; i < known.Count; i++)
        {
            var k = known[i];
            double dm = k.Meters - prev.Meters, ds = k.Seconds - prev.Seconds;
            if (dm > 0 && ds > 0 && dm / ds is >= MinSpeed and <= MaxSpeed) segs.Add((dm, ds, i));
            if (k.Meters > prev.Meters && k.Seconds > prev.Seconds) prev = k;
        }
        if (segs.Count >= 3)
        {
            var speeds = segs.Select(s => s.Dm / s.Ds).Order().ToList();
            double med = speeds[speeds.Count / 2];
            segs = [.. segs.Where(s => s.Dm / s.Ds <= med * 1.5 && s.Dm / s.Ds >= med * 0.5)];
        }
        return segs;
    }

    /// <summary>Yöntemin hızı (m/sn); gerçek etap yoksa null.</summary>
    public static double? Speed(IReadOnlyList<KnownPoint> known, PredictionMethod method)
    {
        var segs = ValidSegments(known);
        if (segs.Count == 0) return null;
        switch (method)
        {
            case PredictionMethod.ConstantAverage:
                return segs.Sum(s => s.Dm) / segs.Sum(s => s.Ds);
            case PredictionMethod.LastSegment:
                return segs[^1].Dm / segs[^1].Ds;
            default:
                double wm = 0, ws = 0;
                for (int i = 0; i < segs.Count; i++)
                {
                    double w = i + 1;
                    wm += w * segs[i].Dm;
                    ws += w * segs[i].Ds;
                }
                return wm / ws;
        }
    }

    /// <summary>
    /// Profil yönteminde sporcunun kestirilen bitiriş süresi: her gerçek noktadaki "geçen süre / profil süre oranı" (yakın noktalar daha ağır).
    /// </summary>
    public static double? ProfileFinish(IReadOnlyList<KnownPoint> known, double raceMeters, PaceProfile profile)
    {
        var segs = ValidSegments(known);
        double sw = 0, st = 0;
        int n = 0;
        foreach (var s in segs)
        {
            var k = known[s.End];
            double tau = profile.TimeFraction(k.Meters / raceMeters);
            if (tau < 0.01) continue;
            double w = ++n;
            sw += w;
            st += w * k.Seconds / tau;
        }
        return sw > 0 ? st / sw : null;
    }

    /// <summary>
    /// <paramref name="targetMeters"/> noktasına tahmini varış (resmi starttan saniye). Bilinen aralıkta gerçek geçişler arası doğrusal; sonrası
    /// yönteme göre. Gerçek geçiş yokken yalnızca geçmiş yarış önbilgisiyle (<paramref name="prior"/>; yoksa null — süre uydurulmaz).
    /// </summary>
    public static double? ElapsedAt(IReadOnlyList<KnownPoint> known, double targetMeters, double raceMeters, PredictionMethod method, PaceProfile? prior)
    {
        var last = LastAnchor(known);
        if (targetMeters <= last.Meters) return Interpolate(known, targetMeters);
        if (method == PredictionMethod.HistoricalProfile && prior is not null && raceMeters > 0)
        {
            double? finish = known.Count == 0 ? prior.MedianFinish : ProfileFinish(known, raceMeters, prior);
            if (finish is { } f) return last.Seconds + (prior.TimeFraction(targetMeters / raceMeters) - prior.TimeFraction(last.Meters / raceMeters)) * f;
        }
        double? v = Speed(known, method == PredictionMethod.HistoricalProfile ? PredictionMethod.WeightedSegments : method);
        if (v is null && prior is not null && prior.MedianFinish > 0 && raceMeters > 0) v = raceMeters / prior.MedianFinish;
        return v is { } speed ? last.Seconds + (targetMeters - last.Meters) / speed : null;
    }

    /// <summary>
    /// <paramref name="seconds"/> anındaki tahmini konum (metre; <paramref name="cap"/> üstüne çıkmaz). Bilinen aralıkta gerçek geçişler arası.
    /// </summary>
    public static double? MetersAt(IReadOnlyList<KnownPoint> known, double seconds, double raceMeters, PredictionMethod method, PaceProfile? prior, double cap)
    {
        var last = LastAnchor(known);
        if (seconds <= last.Seconds) return Math.Min(cap, InterpolateMeters(known, seconds));
        if (method == PredictionMethod.HistoricalProfile && prior is not null && raceMeters > 0)
        {
            // Profil eğrisinin tersi: ikiye bölme (süre metreyle artar).
            double lo = last.Meters, hi = Math.Max(last.Meters, cap);
            if (ElapsedAt(known, hi, raceMeters, method, prior) is not { } tHi) return null;
            if (seconds >= tHi) return hi;
            for (int i = 0; i < 40 && hi - lo > 0.05; i++)
            {
                double mid = (lo + hi) / 2;
                if ((ElapsedAt(known, mid, raceMeters, method, prior) ?? double.MaxValue) < seconds) lo = mid;
                else hi = mid;
            }
            return Math.Min(cap, (lo + hi) / 2);
        }
        double? v = Speed(known, method == PredictionMethod.HistoricalProfile ? PredictionMethod.WeightedSegments : method);
        if (v is null && prior is not null && prior.MedianFinish > 0 && raceMeters > 0) v = raceMeters / prior.MedianFinish;
        return v is { } speed ? Math.Min(cap, last.Meters + speed * (seconds - last.Seconds)) : null;
    }

    /// <summary>Son güvenilir dayanak (en büyük metreli ve süreli gerçek nokta; yoksa start).</summary>
    public static KnownPoint LastAnchor(IReadOnlyList<KnownPoint> known)
    {
        var best = new KnownPoint(0, 0);
        foreach (var k in known)
        {
            if (k.Meters > best.Meters && k.Seconds > best.Seconds) best = k;
        }
        return best;
    }

    private static double Interpolate(IReadOnlyList<KnownPoint> known, double meters)
    {
        var prev = new KnownPoint(0, 0);
        foreach (var k in known)
        {
            if (k.Meters <= prev.Meters || k.Seconds <= prev.Seconds) continue;
            if (meters <= k.Meters) return prev.Seconds + (meters - prev.Meters) / (k.Meters - prev.Meters) * (k.Seconds - prev.Seconds);
            prev = k;
        }
        return prev.Seconds;
    }

    private static double InterpolateMeters(IReadOnlyList<KnownPoint> known, double seconds)
    {
        var prev = new KnownPoint(0, 0);
        foreach (var k in known)
        {
            if (k.Meters <= prev.Meters || k.Seconds <= prev.Seconds) continue;
            if (seconds <= k.Seconds) return prev.Meters + (seconds - prev.Seconds) / (k.Seconds - prev.Seconds) * (k.Meters - prev.Meters);
            prev = k;
        }
        return prev.Meters;
    }
}
