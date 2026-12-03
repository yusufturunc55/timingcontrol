using System.Security.Cryptography;
using System.Text;

namespace Timing.Racing;

/// <summary>Tag List dosyasının biçimden bağımsız ön inceleme sonucu.</summary>
/// <param name="Encoding">Algılanan metin kodlaması.</param>
/// <param name="Lines">Boş olmayan satırlar, dosyadaki haliyle (yalnızca satır sonu karakterleri atılmış; baştaki sıfırlar ve boşluklar korunur).</param>
/// <param name="EmptyLines">Boş ya da yalnızca boşluktan oluşan satır sayısı.</param>
/// <param name="DuplicateLines">Birebir aynısı dosyada daha önce geçen satırlar (satır numarası, içerik).</param>
/// <param name="InvalidLines">Metin olarak okunamayan satırlar (bozuk karakter, denetim karakteri) (satır numarası, açıklama).</param>
public sealed record TagListInspection(
    string Encoding,
    long SizeBytes,
    string Sha256,
    IReadOnlyList<string> Lines,
    int EmptyLines,
    IReadOnlyList<(int LineNo, string Text)> DuplicateLines,
    IReadOnlyList<(int LineNo, string Reason)> InvalidLines)
{
    /// <summary>Boş olmayan satır sayısı (biçim kesinleşene dek "kayıt" sayısı bu kabul edilir; başlık satırı varsa dahildir).</summary>
    public int RecordCount => Lines.Count;

    /// <summary>Yinelenmeyen satır sayısı.</summary>
    public int UniqueCount => Lines.Count - DuplicateLines.Count;
}

/// <summary>
/// Tag List dosyasını BİÇİMİNİ BİLMEDEN inceler. Tag List'in gerçek biçimi ve sütun yapısı henüz paylaşılmadığı için
/// bu sınıf hiçbir sütun, ayırıcı, başlık ya da chip biçimi varsaymaz; yalnızca satır düzeyinde bakar:
/// boş satırlar, birebir yinelenen satırlar ve metin olarak okunamayan satırlar.
/// Dosyanın kendisi değiştirilmez; içerik bayt bayt saklanır (bkz. EventDatabase.SaveTagListFile).
/// Örnek dosya geldiğinde chip sütununun çözümlenmesi buraya eklenecek.
/// </summary>
public static class TagListInspector
{
    public const long MaxSizeBytes = 64L * 1024 * 1024;

    public static TagListInspection Inspect(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        string sha = Convert.ToHexString(SHA256.HashData(content));
        var (text, encodingName) = Decode(content);

        var lines = new List<string>();
        var duplicates = new List<(int, string)>();
        var invalid = new List<(int, string)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int empty = 0, lineNo = 0;
        foreach (string raw in SplitLines(text))
        {
            lineNo++;
            if (raw.Trim().Length == 0)
            {
                empty++;
                continue;
            }
            if (raw.Contains('�'))
            {
                invalid.Add((lineNo, "okunamayan karakter içeriyor (dosya kodlaması bozuk olabilir)"));
            }
            else if (raw.Any(c => char.IsControl(c) && c != '\t'))
            {
                invalid.Add((lineNo, "denetim karakteri içeriyor"));
            }
            if (!seen.Add(raw)) duplicates.Add((lineNo, raw));
            lines.Add(raw);
        }
        return new TagListInspection(encodingName, content.LongLength, sha, lines, empty, duplicates, invalid);
    }

    /// <summary>Satır sonlarına (CRLF, LF, CR) göre böler; satır içeriğine dokunmaz.</summary>
    internal static IEnumerable<string> SplitLines(string text)
    {
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is not ('\r' or '\n')) continue;
            yield return text[start..i];
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            start = i + 1;
        }
        if (start < text.Length) yield return text[start..];
    }

    /// <summary>BOM varsa ona göre; yoksa geçerli UTF-8 ise UTF-8; değilse Windows-1254 (Türkçe) olarak çözer.</summary>
    internal static (string Text, string Encoding) Decode(byte[] content)
    {
        if (content.Length >= 3 && content[0] == 0xEF && content[1] == 0xBB && content[2] == 0xBF)
        {
            return (new UTF8Encoding(false).GetString(content, 3, content.Length - 3), "UTF-8 (BOM)");
        }
        if (content.Length >= 2 && content[0] == 0xFF && content[1] == 0xFE)
        {
            return (System.Text.Encoding.Unicode.GetString(content, 2, content.Length - 2), "UTF-16 LE");
        }
        if (content.Length >= 2 && content[0] == 0xFE && content[1] == 0xFF)
        {
            return (System.Text.Encoding.BigEndianUnicode.GetString(content, 2, content.Length - 2), "UTF-16 BE");
        }
        try
        {
            return (new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content), "UTF-8");
        }
        catch (DecoderFallbackException)
        {
            return (CodePagesEncoding(1254).GetString(content), "Windows-1254");
        }
    }

    private static System.Text.Encoding CodePagesEncoding(int codePage)
    {
        try
        {
            System.Text.Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return System.Text.Encoding.GetEncoding(codePage);
        }
        catch (Exception)
        {
            // .NET Core'da kod sayfaları varsayılan olarak yüklü değildir; Latin-1 bayt değerlerini olduğu gibi korur.
            return System.Text.Encoding.Latin1;
        }
    }
}
