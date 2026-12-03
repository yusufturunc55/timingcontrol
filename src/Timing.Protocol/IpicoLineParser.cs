using System.Globalization;

namespace Timing.Protocol;

/// <summary>
/// Reader'dan gelen tek bir metin satırını çözümler. Hiçbir satırı atmaz:
/// tanıyamadığını <see cref="RecordKind.Unknown"/> olarak, ham haliyle geri verir.
/// </summary>
public static class IpicoLineParser
{
    private const int TagLineLength = 36;

    public static ParsedLine Parse(string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        string line = raw.TrimEnd('\r', '\n');

        if (line.Length < 2)
        {
            return Unknown(line, "Satır çok kısa");
        }
        if (line.StartsWith("aa", StringComparison.Ordinal))
        {
            return ParseTag(line);
        }
        if (line.StartsWith("ab", StringComparison.Ordinal))
        {
            return ParseReport(line);
        }
        return Unknown(line, $"Bilinmeyen başlık: \"{line[..2]}\"");
    }

    private static ParsedLine ParseTag(string line)
    {
        string body = line;
        string? flag = null;

        if (line.Length == TagLineLength + 2)
        {
            string suffix = line[TagLineLength..];
            if (suffix is "FS" or "LS")
            {
                flag = suffix;
                body = line[..TagLineLength];
            }
            else
            {
                return Unknown(line, "38 karakterlik satırın sonunda FS/LS eki yok");
            }
        }
        else if (line.Length != TagLineLength)
        {
            return Unknown(line, $"Beklenmeyen uzunluk: {line.Length} (beklenen 36 ya da 38)");
        }

        if (!IsHex(body.AsSpan(2)))
        {
            return Unknown(line, "Hex olmayan karakter içeriyor");
        }

        bool lrcOk = Lrc.Compute(body.AsSpan(2, 32)) == HexByte(body, 34);

        // Tarih/saat alanı ondalık basamaklardan oluşur; yalnızca son iki karakter (saniyenin yüzde biri) hex'tir.
        if (!IsDecimal(body.AsSpan(20, 12)))
        {
            return new ParsedLine(line, RecordKind.Unknown, false, null, "Tarih/saat alanında rakam olmayan karakter");
        }

        int year = 2000 + Dec2(body, 20);
        int month = Dec2(body, 22);
        int day = Dec2(body, 24);
        int hour = Dec2(body, 26);
        int minute = Dec2(body, 28);
        int second = Dec2(body, 30);
        int hundredths = HexByte(body, 32);

        if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)
            || hour > 23 || minute > 59 || second > 59 || hundredths > 99)
        {
            return new ParsedLine(line, RecordKind.Unknown, false, null, "Geçersiz tarih/saat değeri");
        }

        var readerTime = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified)
            .AddMilliseconds(hundredths * 10);

        var tag = new TagRead(
            ReaderId: HexByte(body, 2),
            TagId: body.Substring(4, 12),
            CounterI: HexByte(body, 16),
            CounterQ: HexByte(body, 18),
            ReaderTime: readerTime,
            SeenFlag: flag);

        return new ParsedLine(line, RecordKind.TagRead, lrcOk, tag, lrcOk ? null : "LRC hatalı");
    }

    private static ParsedLine ParseReport(string line)
    {
        // ab + ReaderID(2) + Uzunluk(2) + Komut(2) + veri + LRC(2). Kaynak: Serial Protocol §1.2.4.
        if (line.Length < 10 || !IsHex(line.AsSpan(2)))
        {
            return Unknown(line, "\"ab\" çerçevesi biçime uymuyor");
        }
        bool lrcOk = Lrc.Compute(line.AsSpan(2, line.Length - 4)) == HexByte(line, line.Length - 2);
        string note = $"Reader rapor çerçevesi, komut kodu 0x{line.Substring(6, 2)}" + (lrcOk ? "" : " (LRC hatalı)");
        return new ParsedLine(line, RecordKind.ReaderReport, lrcOk, null, note);
    }

    private static ParsedLine Unknown(string line, string note) =>
        new(line, RecordKind.Unknown, false, null, note);

    private static bool IsHex(ReadOnlySpan<char> s)
    {
        foreach (char c in s)
        {
            if (!char.IsAsciiHexDigit(c)) return false;
        }
        return true;
    }

    private static bool IsDecimal(ReadOnlySpan<char> s)
    {
        foreach (char c in s)
        {
            if (!char.IsAsciiDigit(c)) return false;
        }
        return true;
    }

    private static byte HexByte(string s, int index) =>
        byte.Parse(s.AsSpan(index, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

    private static int Dec2(string s, int index) => (s[index] - '0') * 10 + (s[index + 1] - '0');
}
