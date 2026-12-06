using System.Globalization;

namespace Timing.App;

/// <summary>
/// Revizyon 43-C: parkur uzunluğu, kontrol noktası mesafesi ve tur uzunluğu program genelinde METRE olarak girilir (ör. 350, 1500, 21097,5, 42195).
/// Saklama da metredir (ondalıklı). Ondalık ayırıcı virgül ya da nokta olabilir; binlik ayırıcı olarak yalnızca boşluk kabul edilir. Noktadan sonra
/// tam 3 hane ("10.000", "42.195") belirsizdir (binlik mi ondalık mı) ve REDDEDİLİR; "42,195" = 42,195 m olur ve kısa parkur denetimine takılır.
/// Sonda "m" yazılabilir. Negatif değer ve 3'ten fazla ondalık kabul edilmez.
/// </summary>
public static class MetreInput
{
    /// <summary>Parkur uzunluğunun alt sınırı (metre). Bundan kısa değer büyük olasılıkla km olarak yazılmıştır (ör. 42,195).</summary>
    public const double MinRaceLength = 50;

    /// <summary>Kabul edilen en büyük değer (metre).</summary>
    public const double MaxValue = 1_000_000;

    /// <summary>Metin → metre. Boş = 0 (belirtilmedi). Geçersizse false.</summary>
    public static bool TryParse(string? text, out double metres)
    {
        metres = 0;
        string v = (text ?? "").Trim();
        if (v.EndsWith('m') || v.EndsWith('M')) v = v[..^1].TrimEnd();
        v = v.Replace(" ", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
        if (v.Length == 0) return true;
        if (v.Count(c => c is ',' or '.') > 1) return false;
        bool pointSeparator = v.Contains('.');
        v = v.Replace(',', '.');
        int dot = v.IndexOf('.');
        if (dot >= 0 && v.Length - dot - 1 > 3) return false;
        // "10.000" / "42.195": nokta binlik ayırıcı olarak da yazılır (10 bin m mi, 10 m mi?) — belirsiz değer kabul edilmez, sessizce 10 m sayılmaz.
        if (pointSeparator && dot >= 0 && v.Length - dot - 1 == 3) return false;
        if (!v.All(c => char.IsAsciiDigit(c) || c == '.') || v == "." || v.StartsWith('.') || v.EndsWith('.')) return false;
        if (!double.TryParse(v, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double m) || m > MaxValue) return false;
        metres = Math.Round(m, 3);
        return true;
    }

    /// <summary>Metre → giriş metni (ör. 21097,5; ondalık ayırıcı her zaman virgül, binlik ayırıcı yok — <see cref="TryParse"/> geri okur). 0 → boş.</summary>
    public static string Text(double metres) => metres > 0 ? metres.ToString("0.###", CultureInfo.InvariantCulture).Replace('.', ',') : "";

    /// <summary>Metre → gösterim metni (ör. "21.097,5 m"). 0 → "—".</summary>
    public static string Display(double metres) => metres > 0 ? metres.ToString("#,0.###", CultureInfo.CurrentCulture) + " m" : "—";

    /// <summary>
    /// Parkur uzunluğu denetimi: boş ya da 0 → <paramref name="required"/> ise hata; MinRaceLength'ten kısa → km ile karıştırılmış olabilir uyarısıyla hata.
    /// Sorun yoksa null.
    /// </summary>
    public static string? CheckRaceLength(double metres, bool required)
    {
        if (metres <= 0) return required ? "Parkur uzunluğu (m) girilmeli ve 0'dan büyük olmalı (ör. 5000, 21097,5, 42195)." : null;
        if (metres < MinRaceLength)
        {
            return $"Parkur uzunluğu {Text(metres)} m çok kısa. Uzunluk METRE olarak girilir (ör. 42,195 km → 42195; 1,5 km → 1500).";
        }
        return null;
    }
}
