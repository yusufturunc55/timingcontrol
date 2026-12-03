using System.Globalization;
using System.IO.Compression;
using System.Xml;

namespace Timing.Racing;

/// <summary>Tablo dosyasındaki bir satır. Hücreler dosyadaki METİN olarak tutulur (baştaki sıfırlar korunur).</summary>
/// <param name="LineNo">Dosyadaki satır numarası (metinde satır, Excel'de satır numarası).</param>
/// <param name="Numeric">Hücre Excel'de sayı olarak saklanmış mı (baştaki sıfırlar dosyada zaten kaybolmuş olabilir).</param>
public sealed record TabularRow(int LineNo, string[] Cells, bool[] Numeric)
{
    public bool IsBlank => Cells.All(c => c.Trim().Length == 0);
    public string Cell(int index) => index >= 0 && index < Cells.Length ? Cells[index].Trim() : "";
    public bool IsNumeric(int index) => index >= 0 && index < Numeric.Length && Numeric[index];
}

/// <summary>Okunan tablo: kaynak türü, kodlama/ayırıcı bilgisi ve tüm satırlar (boş satırlar dahil, dosya sırasıyla).</summary>
public sealed class TabularData
{
    public required string Format { get; init; }
    public required string Encoding { get; init; }
    /// <summary>Metin dosyasında kullanılan ayırıcı ('\0' = tek sütun). Excel'de null.</summary>
    public char? Delimiter { get; init; }
    public required IReadOnlyList<TabularRow> Rows { get; init; }
    public int ColumnCount => Rows.Count == 0 ? 0 : Rows.Max(r => r.Cells.Length);

    /// <summary>İlk boş olmayan satır (başlık satırı varsa odur).</summary>
    public TabularRow? FirstNonBlank => Rows.FirstOrDefault(r => !r.IsBlank);

    /// <summary>Veri satırları: başlık varsa ilk boş olmayan satır hariç; boş satırlar dahil.</summary>
    public IEnumerable<TabularRow> DataRows(bool hasHeader)
    {
        var header = hasHeader ? FirstNonBlank : null;
        return header is null ? Rows : Rows.Where(r => !ReferenceEquals(r, header));
    }

    /// <summary>Sütun başlıkları: başlık satırı varsa onun hücreleri, yoksa "Sütun 1…N".</summary>
    public string[] ColumnLabels(bool hasHeader)
    {
        int n = ColumnCount;
        var header = hasHeader ? FirstNonBlank : null;
        return [.. Enumerable.Range(0, n).Select(i =>
        {
            string h = header?.Cell(i) ?? "";
            return h.Length > 0 ? $"{i + 1}: {h}" : $"Sütun {i + 1}";
        })];
    }
}

/// <summary>
/// Biçimden bağımsız tablo okuyucu: Excel (.xlsx, ilk sayfa) ya da ayırıcılı metin (CSV/TXT).
/// Hiçbir sütun anlamı varsaymaz; sütunların ne olduğu kullanıcının eşleştirmesiyle belirlenir.
/// Özgün dosyaya dokunmaz; yalnızca verilen baytları okur.
/// </summary>
public static class TabularReader
{
    public const long MaxSizeBytes = 64L * 1024 * 1024;
    public static readonly char[] Delimiters = [';', ',', '\t', '|'];

    public static bool IsXlsx(byte[] content) =>
        content.Length > 4 && content[0] == (byte)'P' && content[1] == (byte)'K' && content[2] == 3 && content[3] == 4;

    public static bool IsLegacyXls(byte[] content) =>
        content.Length > 8 && content[0] == 0xD0 && content[1] == 0xCF && content[2] == 0x11 && content[3] == 0xE0;

    /// <param name="delimiter">null = otomatik algıla; '\0' = ayırıcı yok (her satır tek sütun).</param>
    /// <param name="progress">İsteğe bağlı ilerleme (yüzde 0–100).</param>
    /// <param name="ct">İptal: okuma yarıda kesilir, hiçbir sonuç dönmez (özgün dosya zaten değiştirilmez).</param>
    public static TabularData Read(byte[] content, char? delimiter = null, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length == 0) throw new InvalidDataException("Dosya boş.");
        if (IsLegacyXls(content))
        {
            throw new InvalidDataException("Eski Excel biçimi (.xls) desteklenmiyor. Dosyayı Excel'de \"Excel Çalışma Kitabı (.xlsx)\" olarak kaydedip tekrar deneyin.");
        }
        if (IsXlsx(content))
        {
            var rows = XlsxReader.ReadFirstSheet(content, out string sheet, progress, ct);
            return new TabularData { Format = $"Excel (.xlsx), sayfa \"{sheet}\"", Encoding = "—", Delimiter = null, Rows = rows };
        }

        var (text, encoding) = TagListInspector.Decode(content);
        var lines = TagListInspector.SplitLines(text).ToList();
        char d = delimiter ?? DetectDelimiter(lines);
        var result = new List<TabularRow>(lines.Count);
        var percent = new PercentReporter(progress);
        for (int i = 0; i < lines.Count; i++)
        {
            if ((i & 1023) == 0)
            {
                ct.ThrowIfCancellationRequested();
                percent.Report(i, lines.Count);
            }
            string line = i == 0 ? lines[i].TrimStart('﻿') : lines[i];
            // ' ' = boşlukla ayrılmış: art arda boşluk/sekme tek ayırıcı sayılır (yalnızca açıkça istenince; otomatik algılamada yok).
            string[] cells = d == '\0' ? [line] : d == ' ' ? line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) : [.. Csv.Split(line, d)];
            result.Add(new TabularRow(i + 1, cells, new bool[cells.Length]));
        }
        percent.Report(1);
        return new TabularData { Format = "Metin (CSV/TXT)", Encoding = encoding, Delimiter = d, Rows = result };
    }

    /// <summary>
    /// İlk 50 dolu satıra bakarak ayırıcıyı seçer: satırların çoğunda aynı sayıda geçen aday kazanır.
    /// Hiçbiri tutarlı değilse '\0' (tek sütun). Sonuç ekranda gösterilir; kullanıcı değiştirebilir.
    /// </summary>
    public static char DetectDelimiter(IEnumerable<string> lines)
    {
        var sample = lines.Where(l => l.Trim().Length > 0).Take(50).ToList();
        if (sample.Count == 0) return '\0';
        char best = '\0';
        int bestScore = 0;
        foreach (char c in Delimiters)
        {
            var counts = sample.Select(l => Csv.Split(l, c).Count - 1).ToList();
            var mode = counts.Where(n => n > 0).GroupBy(n => n).OrderByDescending(g => g.Count()).FirstOrDefault();
            if (mode is null) continue;
            int score = mode.Count();
            if (score * 2 < sample.Count) continue; // satırların yarısından azında tutarlıysa ayırıcı sayılmaz
            if (score > bestScore)
            {
                best = c;
                bestScore = score;
            }
        }
        return best;
    }

    public static string DelimiterName(char? d) => d switch
    {
        null => "—",
        ';' => "Noktalı virgül (;)",
        ',' => "Virgül (,)",
        '\t' => "Sekme (Tab)",
        '|' => "Dikey çizgi (|)",
        '\0' => "Yok (tek sütun)",
        ' ' => "Boşluk",
        _ => d.ToString()!,
    };
}

/// <summary>
/// Bağımlılıksız .xlsx okuyucu (ilk çalışma sayfası). Paylaşılan metinler, satır içi metinler, sayılar ve tarih
/// biçimli sayılar desteklenir. Hücre değerleri metin olarak döner; sayı olarak saklanan hücreler işaretlenir.
/// </summary>
public static class XlsxReader
{
    private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static List<TabularRow> ReadFirstSheet(byte[] content, out string sheetName, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var percent = new PercentReporter(progress);
        using var zip = new ZipArchive(new MemoryStream(content, writable: false), ZipArchiveMode.Read);
        var (name, sheetPath) = FirstSheet(zip);
        sheetName = name;
        var shared = SharedStrings(zip);
        var dateStyles = DateStyles(zip);
        var entry = zip.GetEntry(sheetPath) ?? throw new InvalidDataException("Excel dosyasında çalışma sayfası bulunamadı.");

        var rows = new List<TabularRow>();
        ct.ThrowIfCancellationRequested();
        long total = entry.Length; // sayfanın açılmış (sıkıştırılmamış) boyutu: okunan bayt / toplam = ilerleme
        var counting = new CountingStream(entry.Open());
        using var reader = XmlReader.Create(counting, new XmlReaderSettings { IgnoreWhitespace = false, DtdProcessing = DtdProcessing.Prohibit });
        var cells = new SortedDictionary<int, (string Text, bool Numeric)>();
        int rowNo = 0, lastRowNo = 0, nextCol = 0;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "row")
            {
                rowNo = int.TryParse(reader.GetAttribute("r"), NumberStyles.None, CultureInfo.InvariantCulture, out int r) ? r : lastRowNo + 1;
                cells.Clear();
                nextCol = 0;
                if (reader.IsEmptyElement) Flush();
            }
            else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "row")
            {
                Flush();
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "c")
            {
                int col = ColumnIndex(reader.GetAttribute("r")) ?? nextCol;
                nextCol = col + 1;
                string type = reader.GetAttribute("t") ?? "n";
                int style = int.TryParse(reader.GetAttribute("s"), NumberStyles.None, CultureInfo.InvariantCulture, out int s) ? s : 0;
                string? value = null, inline = null;
                if (!reader.IsEmptyElement)
                {
                    int depth = reader.Depth;
                    reader.Read();
                    while (!reader.EOF && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth))
                    {
                        if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "v")
                        {
                            value = reader.ReadElementContentAsString(); // okuyucu bir sonraki düğüme geçer
                            continue;
                        }
                        if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "is") inline = ReadRichText(reader);
                        reader.Read();
                    }
                }
                cells[col] = Convert(type, value, inline, style, shared, dateStyles);
            }
        }
        percent.Report(1);
        return rows;

        void Flush()
        {
            // Excel boş satırları yazmaz; satır numaraları korunsun diye aradaki boşluklar boş satır olarak eklenir.
            for (int gap = lastRowNo + 1; gap < rowNo && gap - lastRowNo <= 100000; gap++) rows.Add(new TabularRow(gap, [], []));
            int n = cells.Count == 0 ? 0 : cells.Keys.Max() + 1;
            var text = new string[n];
            var numeric = new bool[n];
            for (int i = 0; i < n; i++)
            {
                if (cells.TryGetValue(i, out var c))
                {
                    text[i] = c.Text;
                    numeric[i] = c.Numeric;
                }
                else text[i] = "";
            }
            rows.Add(new TabularRow(rowNo, text, numeric));
            lastRowNo = rowNo;
            cells.Clear();
            if ((rows.Count & 511) == 0)
            {
                ct.ThrowIfCancellationRequested();
                percent.Report(counting.BytesRead, total);
            }
        }
    }

    private static (string Text, bool Numeric) Convert(string type, string? value, string? inline, int style, List<string> shared, HashSet<int> dateStyles)
    {
        switch (type)
        {
            case "s":
                return (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int i) && i >= 0 && i < shared.Count ? shared[i] : "", false);
            case "inlineStr":
                return (inline ?? value ?? "", false);
            case "str":
            case "e":
            case "d":
                return (value ?? "", false);
            case "b":
                return (value == "1" ? "TRUE" : value == "0" ? "FALSE" : value ?? "", false);
            default:
                if (string.IsNullOrEmpty(value)) return ("", false);
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return (value, true);
                if (dateStyles.Contains(style) && d is > 0 and < 2958466)
                {
                    var date = DateTime.FromOADate(d);
                    return (date.TimeOfDay == TimeSpan.Zero ? date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : date.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture), true);
                }
                if (Math.Abs(d) < 1e15 && d == Math.Floor(d)) return (((long)d).ToString(CultureInfo.InvariantCulture), true);
                return (d.ToString("G15", CultureInfo.InvariantCulture), true);
        }
    }

    private static string ReadRichText(XmlReader reader)
    {
        // <is>/<si>: düz <t> ya da biçimli parçalar <r><t>; fonetik <rPh> atlanır.
        // Çağrıldığında okuyucu <is>/<si> başlangıcındadır; dönüşte aynı öğenin bitişindedir.
        var sb = new System.Text.StringBuilder();
        if (reader.IsEmptyElement) return "";
        int depth = reader.Depth;
        reader.Read();
        while (!reader.EOF && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth))
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "rPh")
            {
                reader.Skip();
                continue;
            }
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "t")
            {
                sb.Append(reader.ReadElementContentAsString());
                continue;
            }
            reader.Read();
        }
        return sb.ToString();
    }

    private static List<string> SharedStrings(ZipArchive zip)
    {
        var list = new List<string>();
        var entry = zip.GetEntry("xl/sharedStrings.xml");
        if (entry is null) return list;
        using var reader = XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "si")
            {
                list.Add(reader.IsEmptyElement ? "" : ReadRichText(reader));
            }
        }
        return list;
    }

    /// <summary>Tarih biçimli hücre stillerinin numaraları (yerleşik 14–22 ve 45–47 ya da gün/yıl içeren özel biçimler).</summary>
    private static HashSet<int> DateStyles(ZipArchive zip)
    {
        var result = new HashSet<int>();
        var entry = zip.GetEntry("xl/styles.xml");
        if (entry is null) return result;
        var doc = new XmlDocument { XmlResolver = null };
        using (var s = entry.Open()) doc.Load(s);
        var custom = new Dictionary<int, string>();
        foreach (XmlElement e in doc.GetElementsByTagName("numFmt", doc.DocumentElement!.NamespaceURI))
        {
            if (int.TryParse(e.GetAttribute("numFmtId"), out int id)) custom[id] = e.GetAttribute("formatCode");
        }
        var cellXfs = doc.GetElementsByTagName("cellXfs", doc.DocumentElement.NamespaceURI);
        if (cellXfs.Count == 0) return result;
        int index = 0;
        foreach (XmlNode node in cellXfs[0]!.ChildNodes)
        {
            if (node is not XmlElement xf || xf.LocalName != "xf") continue;
            if (int.TryParse(xf.GetAttribute("numFmtId"), out int fmt))
            {
                bool isDate = fmt is (>= 14 and <= 22) or (>= 45 and <= 47)
                              || (custom.TryGetValue(fmt, out string? code) && LooksLikeDate(code));
                if (isDate) result.Add(index);
            }
            index++;
        }
        return result;
    }

    private static bool LooksLikeDate(string code)
    {
        var sb = new System.Text.StringBuilder();
        bool quoted = false, bracket = false;
        foreach (char c in code)
        {
            if (c == '"') quoted = !quoted;
            else if (c == '[') bracket = true;
            else if (c == ']') bracket = false;
            else if (!quoted && !bracket) sb.Append(char.ToLowerInvariant(c));
        }
        string s = sb.ToString();
        return s.Contains('d') || s.Contains('y');
    }

    private static (string Name, string Path) FirstSheet(ZipArchive zip)
    {
        var wbEntry = zip.GetEntry("xl/workbook.xml") ?? throw new InvalidDataException("Geçerli bir Excel (.xlsx) dosyası değil: xl/workbook.xml yok.");
        var wb = new XmlDocument { XmlResolver = null };
        using (var s = wbEntry.Open()) wb.Load(s);
        var sheet = wb.GetElementsByTagName("sheet", wb.DocumentElement!.NamespaceURI).OfType<XmlElement>().FirstOrDefault()
                    ?? throw new InvalidDataException("Excel dosyasında çalışma sayfası yok.");
        string name = sheet.GetAttribute("name");
        string rid = sheet.GetAttribute("id", RelNs);

        string path = "xl/worksheets/sheet1.xml";
        var relEntry = zip.GetEntry("xl/_rels/workbook.xml.rels");
        if (relEntry is not null && rid.Length > 0)
        {
            var rels = new XmlDocument { XmlResolver = null };
            using (var s = relEntry.Open()) rels.Load(s);
            foreach (XmlElement rel in rels.GetElementsByTagName("Relationship", rels.DocumentElement!.NamespaceURI))
            {
                if (rel.GetAttribute("Id") != rid) continue;
                string target = rel.GetAttribute("Target").Replace('\\', '/');
                path = target.StartsWith('/') ? target[1..] : "xl/" + target;
                break;
            }
        }
        return (name, path);
    }

    /// <summary>"B12" → 1 (sıfır tabanlı sütun). Geçersizse null.</summary>
    public static int? ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return null;
        int col = 0, i = 0;
        for (; i < reference.Length && char.IsAsciiLetter(reference[i]); i++) col = col * 26 + (char.ToUpperInvariant(reference[i]) - 'A' + 1);
        return i == 0 ? null : col - 1;
    }
}

