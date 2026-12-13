using System.Globalization;

namespace Timing.App;

/// <summary>
/// Revizyon 42 — süre girişi Saat / Dakika / Saniye kutucuklarıyla ("En Kısa Geçerli Derece" = mesafenin Min Lap Time değeri).
/// Değer saklama biçimi DEĞİŞMEDİ: yarış dosyasında saniye (<c>Race.MinLapSeconds</c>); bu sınıf yalnızca kutucuklar ile saniye
/// arasında çevirir. 00:00:00 = kontrol kapalı. Boş kutucuk 0 sayılır (kısa mesafede saat boş bırakılabilir).
/// </summary>
public static class DurationInput
{
    /// <summary>Girilebilecek en büyük saat.</summary>
    public const int MaxHours = 99;

    /// <summary>Revizyon 76: manuel yarış derecesi kutucuklarında girilebilecek en büyük saat (24 ile sınırlı değil).</summary>
    public const int MaxDegreeHours = 999;

    /// <summary>Saniye → (saat, dakika, saniye). Negatif değer 0 sayılır.</summary>
    public static (int Hours, int Minutes, int Seconds) Split(int totalSeconds)
    {
        int t = Math.Max(0, totalSeconds);
        return (t / 3600, t / 60 % 60, t % 60);
    }

    /// <summary>Saniye → "ss:dd:sn" (ör. 00:15:00).</summary>
    public static string Text(int totalSeconds)
    {
        var (h, m, s) = Split(totalSeconds);
        return string.Create(CultureInfo.InvariantCulture, $"{h:00}:{m:00}:{s:00}");
    }

    /// <summary>
    /// Kutucuklar → saniye. Boş = 0. Yalnızca rakam; saat 0–99, dakika ve saniye 0–59. Hatalıysa <paramref name="error"/> hangi
    /// kutucuğun neden kabul edilmediğini söyler ve <paramref name="totalSeconds"/> 0 olur.
    /// </summary>
    public static bool TryCombine(string? hours, string? minutes, string? seconds, out int totalSeconds, out string? error) =>
        TryCombine(hours, minutes, seconds, MaxHours, out totalSeconds, out error);

    /// <summary>Revizyon 76: en büyük saat değeri seçilebilir (yarış derecesi kutucukları: <see cref="MaxDegreeHours"/>; saat 24 ile sınırlı değil).</summary>
    public static bool TryCombine(string? hours, string? minutes, string? seconds, int maxHours, out int totalSeconds, out string? error)
    {
        totalSeconds = 0;
        error = null;
        if (!TryPart(hours, maxHours, "Saat", out int h, out error)) return false;
        if (!TryPart(minutes, 59, "Dakika", out int m, out error)) return false;
        if (!TryPart(seconds, 59, "Saniye", out int s, out error)) return false;
        totalSeconds = h * 3600 + m * 60 + s;
        return true;
    }

    private static bool TryPart(string? text, int max, string name, out int value, out string? error)
    {
        value = 0;
        error = null;
        string t = (text ?? "").Trim();
        if (t.Length == 0) return true;
        if (t.Length > 4 || !int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out value))
        {
            error = $"{name}: yalnızca rakam girin (0–{max}).";
            value = 0;
            return false;
        }
        if (value > max)
        {
            error = $"{name} 0–{max} arasında olmalı.";
            value = 0;
            return false;
        }
        return true;
    }
}
