using System.Globalization;
using System.Text.RegularExpressions;

namespace Timing.App;

/// <summary>StartList'teki mesafe hücresinin durumu.</summary>
public enum DistanceValueKind
{
    /// <summary>Hücre boş.</summary>
    Empty,

    /// <summary>Mesafe adı olamaz (harf / rakam yok ya da Excel hata değeri, ör. #N/A); mesafe oluşturulmaz.</summary>
    Invalid,

    /// <summary>Mesafe adı.</summary>
    Valid,
}

/// <summary>
/// Revizyon 43-B: StartList mesafe değerlerinin denetimi ve mesafe adından KESİN uzunluk. Mesafe adları sabit kodlanmaz:
/// yalnızca adın kendisi sayı + km birimi ise ("10K", "5 KM", "15,5K", "21.1 km") uzunluk o sayıdır. "Marathon", "Half", "10M" (mil olabilir)
/// gibi adlardan uzunluk ÇIKARILMAZ; kullanıcı Mesafe Düzenle'de girer (kurulum bu doğrulama olmadan tamamlanmaz).
/// </summary>
public static partial class StartListDistance
{
    [GeneratedRegex(@"^(\d{1,4}(?:[.,]\d{1,4})?)\s*(?:k|km)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KmName();

    public static DistanceValueKind Classify(string? value)
    {
        string v = (value ?? "").Trim();
        if (v.Length == 0) return DistanceValueKind.Empty;
        if (v.StartsWith('#') || !v.Any(char.IsLetterOrDigit)) return DistanceValueKind.Invalid;
        return DistanceValueKind.Valid;
    }

    /// <summary>Ad yalnızca "sayı + K / KM" ise metre olarak uzunluk; aksi halde false (uzunluk kullanıcıdan doğrulanır).</summary>
    public static bool TryExactMeters(string? name, out int meters)
    {
        meters = 0;
        string v = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var m = KmName().Match(v);
        if (!m.Success) return false;
        if (!double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double km)) return false;
        if (km <= 0 || km > 1000) return false;
        meters = (int)Math.Round(km * 1000);
        return true;
    }
}

/// <summary>Revizyon 43-B: StartList'te hatalı mesafe değeri (ör. "#N/A", "-"); mesafe oluşturulmadı.</summary>
public sealed record InvalidDistanceValue(string Value, int Rows, IReadOnlyList<string> Bibs);

/// <summary>Revizyon 43-B: son yüklenen StartList'in mesafe sütunu sorunları (kullanıcıya bildirilir; YBT.db meta <c>startlist_distance_issues</c>).</summary>
public sealed record StartListDistanceIssues(int EmptyRows, IReadOnlyList<string> EmptyBibs, IReadOnlyList<InvalidDistanceValue> Invalid)
{
    public bool Any => EmptyRows > 0 || Invalid.Count > 0;

    /// <summary>Kısa açıklama (sihirbaz ve günlük).</summary>
    public string Text()
    {
        var parts = new List<string>();
        if (EmptyRows > 0) parts.Add($"{EmptyRows:N0} satırda mesafe boş (göğüs no {string.Join(", ", EmptyBibs.Take(10))}{(EmptyRows > 10 ? ", …" : "")})");
        foreach (var i in Invalid.Take(5)) parts.Add($"hatalı mesafe \"{i.Value}\": {i.Rows:N0} satır (göğüs no {string.Join(", ", i.Bibs.Take(5))}{(i.Rows > 5 ? ", …" : "")})");
        if (Invalid.Count > 5) parts.Add($"{Invalid.Count - 5} hatalı değer daha");
        return string.Join("; ", parts);
    }
}
