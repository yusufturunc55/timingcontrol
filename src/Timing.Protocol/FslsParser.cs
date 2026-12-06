namespace Timing.Protocol;

/// <summary>
/// FSLS dosyasındaki bir chip okuması: özgün IPICO satırı (değiştirilmez), noktalı virgülden sonraki ölçüm noktası adı ve varsa
/// ikinci noktalı virgülden sonraki mesafe adı (ör. "aa01…;Finish;15.5K": aynı adlı nokta birden fazla mesafedeyse hangisi).
/// </summary>
public sealed record FslsRead(ParsedLine Line, string PointName, string? RaceName = null);

/// <summary>Bir FSLS dosyasının okunmuş hali. Dosya değiştirilmez; yalnızca okunur.</summary>
/// <param name="Lines">Boş olmayan satır sayısı.</param>
/// <param name="Reads">Chip okuması olan satırlar (dosyadaki sırayla; birebir tekrarlar dahil).</param>
/// <param name="Skipped">Chip okuması olmayan ya da nokta adı taşımayan satırlar.</param>
public sealed record FslsFile(string Path, int Lines, IReadOnlyList<FslsRead> Reads, int Skipped)
{
    /// <summary>Dosyadaki nokta adları (ilk görülme sırasıyla; büyük / küçük harf ayrımı yapılmadan tekil).</summary>
    public IReadOnlyList<string> PointNames => [.. Reads.Select(r => r.PointName).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Dosyadaki (nokta adı, mesafe adı) grupları, ilk görülme sırasıyla; mesafe adı yazılmamışsa null.</summary>
    public IReadOnlyList<(string Point, string? Race)> Groups =>
        [.. Reads.Select(r => (r.PointName, r.RaceName)).Distinct(FslsGroupComparer.Instance)];

    /// <summary>En az bir FSLS chip okuması varsa desteklenen dosyadır.</summary>
    public bool IsSupported => Reads.Count > 0;
}

/// <summary>
/// Revizyon 19-C: ortak FSLS okuyucu. Her satır "IPICO ham chip satırı;NOKTA ADI" ya da "…;NOKTA ADI;MESAFE ADI" biçimindedir
/// (ör. "aa01…87;25K", "aa01…96;Finish;15.5K"). Nokta adı
/// dosyadan alınır ve sabit kodlanmaz (Start, 5K, HM, TP, Finish ya da kullanıcının verdiği herhangi bir ad). IPICO satırı
/// <see cref="IpicoLineParser"/> ile çözülür; LRC hatalı satırlar da okunur (ham olarak saklanmak üzere), işaretleri korunur.
/// FS / LS ayrımı (ilk / son görülme) bu dosyalarda satırda yazılı değildir; hangi okumanın geçerli sayılacağına burada karar verilmez.
/// </summary>
public static class FslsParser
{
    public const char Separator = ';';

    /// <summary>Tek satırı çözer. Chip okuması ve nokta adı yoksa null.</summary>
    public static FslsRead? ParseLine(string line)
    {
        // Revizyon 29: ham paket ile nokta adı arasındaki ayırıcı ";" ya da ":" "," sekme olabilir (ReaderLineSplit); mesafe alanı liste olabilir.
        if (!ReaderLineSplit.TrySplit(line, out string raw, out char? sep, out string[] fields) || sep is null) return null;
        if (fields.Length > 2 || fields[0].Length == 0) return null;
        string? race = fields.Length == 2 && fields[1].Length > 0 ? fields[1] : null;
        var parsed = IpicoLineParser.Parse(raw);
        return parsed.Kind == RecordKind.TagRead && parsed.Tag is not null ? new FslsRead(parsed, fields[0], race) : null;
    }

    public static FslsFile Parse(string path, IEnumerable<string> lines)
    {
        var reads = new List<FslsRead>();
        int count = 0, skipped = 0;
        foreach (string line in lines)
        {
            if (line.Trim().Length == 0) continue;
            count++;
            if (ParseLine(line) is { } r) reads.Add(r);
            else skipped++;
        }
        return new FslsFile(path, count, reads, skipped);
    }

    /// <summary>Dosyayı yalnızca okuyarak çözer (paylaşımlı okuma; dosya kilitlenmez, değiştirilmez).</summary>
    public static FslsFile ReadFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line) lines.Add(line);
        return Parse(path, lines);
    }
}

/// <summary>
/// Revizyon 21: ReaderData satırı — her tür IPICO paketi (aa chip okuması, ab cihaz paketi, tanınmayan / hatalı paket) ve satırdaki
/// nokta / mesafe adı. Nokta adı yazılmamışsa <paramref name="PointName"/> boştur.
/// </summary>
public sealed record ReaderDataLine(ParsedLine Line, string PointName, string? RaceName)
{
    /// <summary>
    /// Satırı çözer: "ham;Nokta" ya da "ham;Nokta;Mesafe" (ya da yalnızca ham IPICO satırı). Boş satır ya da IPICO paketine hiç
    /// benzemeyen satır (başlık vb.) null döner.
    /// </summary>
    public static ReaderDataLine? Parse(string line)
    {
        string t = line.Trim();
        if (t.Length == 0) return null;
        // Revizyon 29: ham paket + ";" / ":" / "," / sekme + alanlar (ReaderLineSplit). Bu kurala uymayan "a…" satırı eskisi gibi
        // ilk ";" öncesi ham paket sayılır (hatalı paket olarak saklanır, yorumlanmaz).
        if (ReaderLineSplit.TrySplit(t, out string r29, out _, out string[] f29) && r29.StartsWith('a'))
        {
            return new ReaderDataLine(IpicoLineParser.Parse(r29), f29.Length > 0 ? f29[0] : "", f29.Length >= 2 && f29[1].Length > 0 ? f29[1] : null);
        }
        int sep = t.IndexOf(FslsParser.Separator);
        string raw = (sep < 0 ? t : t[..sep]).Trim().Trim('"');
        if (!raw.StartsWith('a')) return null; // IPICO paketleri "aa" / "ab" ile başlar
        string point = "";
        string? race = null;
        if (sep >= 0)
        {
            string[] fields = t[(sep + 1)..].Split(FslsParser.Separator).Select(x => x.Trim().Trim('"').Trim()).ToArray();
            point = fields[0];
            race = fields.Length >= 2 && fields[1].Length > 0 ? fields[1] : null;
        }
        return new ReaderDataLine(IpicoLineParser.Parse(raw), point, race);
    }
}

/// <summary>(nokta, mesafe) gruplarını büyük / küçük harf duyarsız karşılaştırır.</summary>
public sealed class FslsGroupComparer : IEqualityComparer<(string Point, string? Race)>
{
    public static readonly FslsGroupComparer Instance = new();
    public bool Equals((string Point, string? Race) x, (string Point, string? Race) y) =>
        StringComparer.OrdinalIgnoreCase.Equals(x.Point, y.Point) && StringComparer.OrdinalIgnoreCase.Equals(x.Race ?? "", y.Race ?? "");
    public int GetHashCode((string Point, string? Race) g) =>
        HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(g.Point), StringComparer.OrdinalIgnoreCase.GetHashCode(g.Race ?? ""));
}
/// <summary>
/// Revizyon 23: eski programın elle girilmiş geçiş kaydı (ReaderData\ManualTags.txt). Gerçek dosyada görülen biçim: IPICO chip satırıyla
/// aynı yerleşim, sinyal sayaçları ve LRC yerine "q" dolgusu — <c>aa</c> + reader (2 hex) + chip (12 hex) + <c>qqqq</c> + yyMMddHHmmss +
/// saniyenin yüzde biri (2 hex) + <c>qq</c>. Satırda ölçüm noktası yoktur; eski programdaki anlamı (hangi noktaya ait olduğu) doğrulanmadığı
/// için sonuçlara işlenmez, ham olarak saklanır ve raporlanır.
/// </summary>
public static class LegacyManualTag
{
    private static readonly System.Text.RegularExpressions.Regex Pattern =
        new("^aa([0-9a-fA-F]{2})([0-9a-fA-F]{12})qqqq([0-9]{12})([0-9a-fA-F]{2})qq$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Satır bu biçimdeyse chip ve zamanı verir (zaman geçersizse null).</summary>
    public static bool TryParse(string raw, out string tagId, out DateTime? time)
    {
        tagId = "";
        time = null;
        var m = Pattern.Match(raw.Trim());
        if (!m.Success) return false;
        tagId = m.Groups[2].Value.ToLowerInvariant();
        string d = m.Groups[3].Value;
        int hundredths = Convert.ToInt32(m.Groups[4].Value, 16);
        if (DateTime.TryParseExact(d, "yyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t) && hundredths <= 99)
        {
            time = t.AddMilliseconds(hundredths * 10);
        }
        return true;
    }
}
