using System.Globalization;

namespace Timing.Racing;

/// <summary>
/// Revizyon 75 — EVRENSEL MANUEL DERECE GİRİŞ STANDARDI. Operatörden manuel yarış derecesi istenen HER yerde mutlak saat yerine
/// yarış başlangıcından (resmi Gun / grup startı; açıkça seçilirse sporcunun start matı) itibaren geçen süre girilir:
/// <c>SS:dd:ss</c> ya da <c>SS:dd:ss.fff</c> (milisaniye isteğe bağlı; saat 0–999 (Revizyon 76; 24 ile sınırlı değil), dakika / saniye 0–59). İki parçalı "50:03" REDDEDİLİR
/// (dakika:saniye mi saat:dakika mı belirsiz). Mutlak geçiş zamanı = referans + derece; referans bilinmiyorsa hesap YAPILMAZ (sahte saat yok).
/// Reader saatleri, NTP saati, resmi Gun Start ayarı ve süre ayarları (Start penceresi, Min / Max Lap) bu kuralın dışındadır.
/// </summary>
public static class RaceDegree
{
    /// <summary>Kullanıcıya gösterilen biçim / örnek. Revizyon 76: ekranlarda Saat / Dakika / Saniye kutuları; salise / milisaniye istenmez.</summary>
    public const string FormatHint = "SS:dd:ss (ör. 02:50:03)";

    /// <summary>Revizyon 76: manuel derecenin kesirli saniyesi 0 (aşağı yuvarlanır; negatif değer 0).</summary>
    public static TimeSpan WholeSeconds(TimeSpan degree) => TimeSpan.FromSeconds(Math.Floor(Math.Max(0, degree.TotalSeconds)));

    /// <summary>Derece metnini ayrıştırır. Negatif, iki parçalı, 3'ten çok kesir haneli ya da aralık dışı değer geçersizdir.</summary>
    public static bool TryParse(string? text, out TimeSpan degree, out string error)
    {
        degree = default;
        error = "";
        string t = (text ?? "").Trim();
        if (t.Length == 0)
        {
            error = "Boş derece.";
            return false;
        }
        string[] parts = t.Split(':');
        if (parts.Length != 3)
        {
            error = $"Geçersiz derece: \"{t}\". Yarış derecesi saat, dakika ve saniye ile girilir: {FormatHint}.";
            return false;
        }
        string secPart = parts[2].Replace(',', '.');
        string frac = "";
        int dot = secPart.IndexOf('.');
        if (dot >= 0)
        {
            frac = secPart[(dot + 1)..];
            secPart = secPart[..dot];
        }
        if (!Number(parts[0], 1, 3, out int h) || !Number(parts[1], 1, 2, out int m) || m > 59 || !Number(secPart, 1, 2, out int s) || s > 59
            || (dot >= 0 && (frac.Length is < 1 or > 3 || !frac.All(char.IsAsciiDigit))))
        {
            error = $"Geçersiz derece: \"{t}\" (saat 0–999, dakika ve saniye 0–59, en çok 3 ondalık). Biçim: {FormatHint}.";
            return false;
        }
        int ms = frac.Length == 0 ? 0 : int.Parse(frac.PadRight(3, '0'), CultureInfo.InvariantCulture);
        degree = new TimeSpan(0, h, m, s, ms);
        return true;
    }

    public static bool TryParse(string? text, out TimeSpan degree) => TryParse(text, out degree, out _);

    /// <summary>Derece metni: "02:50:03" (milisaniye varsa "02:50:03.250"). Negatif değer "-" önekiyle.</summary>
    public static string Text(TimeSpan degree)
    {
        string sign = degree < TimeSpan.Zero ? "-" : "";
        var d = degree.Duration();
        // Milisaniye altı kesilir (girişle aynı çözünürlük).
        long totalMs = d.Ticks / TimeSpan.TicksPerMillisecond;
        long h = totalMs / 3_600_000, m = totalMs / 60_000 % 60, s = totalMs / 1000 % 60, ms = totalMs % 1000;
        string core = string.Create(CultureInfo.InvariantCulture, $"{h:00}:{m:00}:{s:00}");
        return sign + core + (ms > 0 ? string.Create(CultureInfo.InvariantCulture, $".{ms:000}") : "");
    }

    public static string Text(TimeSpan? degree) => degree is TimeSpan d ? Text(d) : "";

    /// <summary>Referanstan (resmi start) mutlak geçiş zamanı. Referans yoksa null — saat uydurulmaz.</summary>
    public static DateTime? ToAbsolute(DateTime? reference, TimeSpan degree) => reference is DateTime r ? r + degree : null;

    /// <summary>Mutlak zamandan derece (referans yoksa null).</summary>
    public static TimeSpan? FromAbsolute(DateTime? reference, DateTime? time) => reference is DateTime r && time is DateTime t ? t - r : null;

    private static bool Number(string s, int minLen, int maxLen, out int value)
    {
        value = 0;
        return s.Length >= minLen && s.Length <= maxLen && s.All(char.IsAsciiDigit) && int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
