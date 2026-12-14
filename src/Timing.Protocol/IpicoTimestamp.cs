using System.Globalization;

namespace Timing.Protocol;

/// <summary>
/// Revizyon 84: IPICO Elite "Date-Time" (zaman damgası) kaydı — reader'ın Time Stamp girişine bağlı start tabancası / harici anahtar (fiziksel START
/// düğmesi) kullanıldığında reader'ın ürettiği kayıt.
/// <para>Kaynak: IPICO Sports Elite Reader User Manual 2.4 (10 Aralık 2009), s. 54 "Time Stamp 1 / 2" ve Ek A.2 "IP-X Protocol: Date-Time Format"
/// (s. 55): <c>ab010a2c</c> = reader rapor kaydı ("ab") + zaman damgası ("a2c"); ardından YYMMDD, haftanın günü (2 hane), HHMMSS ve saniyenin
/// yüzde biri (onaltılık, 00–63); son bayt LRC. Belgedeki örnek <c>ab010a2c0811180212153062f102a9</c> = 18.11.2008 Salı 12:15:30.98.</para>
/// <para>Yüzde birden sonra gelen iki bayt (belgede <c>f102</c>, sahadaki Elite'te <c>3182</c> / <c>3183</c>) belgede AÇIKLANMIYOR: yorumlanmaz,
/// yalnızca <see cref="Extra"/> olarak günlüğe yazılır. Gerçek cihazda (172.29.7.10, veri portu) her basışta ~0,2–0,3 sn arayla iki kayıt geldi
/// (aynı basışın iki kaydı) — ilk kayıt basış anıdır.</para>
/// Katı biçim denetimi: tam 30 karakter, onaltılık, uzunluk alanı 0a, komut 2c, tarih / saat geçerli, LRC doğru. Biçime uymayan "ab" satırı
/// zaman damgası SAYILMAZ (bütün "ab" paketleri START değildir).
/// </summary>
public sealed record IpicoTimestamp(int ReaderId, DateTime ReaderTime, int DayOfWeek, string Extra, string Raw)
{
    private const int FrameLength = 30;

    public static bool TryParse(string? raw, out IpicoTimestamp? stamp)
    {
        stamp = null;
        if (raw is null) return false;
        string line = raw.Trim();
        if (line.Length != FrameLength || !line.StartsWith("ab", StringComparison.Ordinal)) return false;
        foreach (char c in line.AsSpan(2)) if (!char.IsAsciiHexDigit(c)) return false;
        if (!string.Equals(line.Substring(4, 2), "0a", StringComparison.OrdinalIgnoreCase)) return false;   // veri uzunluğu: 10 bayt
        if (!string.Equals(line.Substring(6, 2), "2c", StringComparison.OrdinalIgnoreCase)) return false;   // komut: zaman damgası
        if (Lrc.Compute(line.AsSpan(2, FrameLength - 4)) != Hex(line, FrameLength - 2)) return false;
        for (int i = 8; i < 22; i++) if (!char.IsAsciiDigit(line[i])) return false;                       // tarih, gün, saat ondalık
        int year = 2000 + Dec(line, 8), month = Dec(line, 10), day = Dec(line, 12), dow = Dec(line, 14);
        int hour = Dec(line, 16), minute = Dec(line, 18), second = Dec(line, 20), hundredths = Hex(line, 22);
        if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) || dow > 7
            || hour > 23 || minute > 59 || second > 59 || hundredths > 99) return false;
        var time = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified).AddMilliseconds(hundredths * 10);
        stamp = new IpicoTimestamp(Hex(line, 2), time, dow, line.Substring(24, 4), line);
        return true;
    }

    private static int Dec(string s, int i) => (s[i] - '0') * 10 + (s[i + 1] - '0');

    private static int Hex(string s, int i) => int.Parse(s.AsSpan(i, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
}
