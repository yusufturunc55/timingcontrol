using System.Globalization;

namespace Timing.Protocol;

/// <summary>
/// Belgelenen biçimde "aa" chip satırı üretir. Yalnızca simülatör ve testler kullanır;
/// gerçek reader'a hiçbir zaman veri gönderilmez.
/// </summary>
public static class IpicoLineBuilder
{
    public static string BuildTagLine(byte readerId, string tagId, byte counterI, byte counterQ, DateTime readerTime, string? seenFlag = null)
    {
        ArgumentNullException.ThrowIfNull(tagId);
        if (tagId.Length != 12 || !tagId.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("Tag ID 12 hex karakter olmalı.", nameof(tagId));
        }
        if (seenFlag is not (null or "FS" or "LS"))
        {
            throw new ArgumentException("İşaret yalnızca FS ya da LS olabilir.", nameof(seenFlag));
        }

        string body = string.Create(CultureInfo.InvariantCulture,
            $"{readerId:x2}{tagId.ToLowerInvariant()}{counterI:x2}{counterQ:x2}{readerTime:yyMMddHHmmss}{readerTime.Millisecond / 10:x2}");
        byte lrc = Lrc.Compute(body);
        return string.Create(CultureInfo.InvariantCulture, $"aa{body}{lrc:x2}{seenFlag}");
    }
}
