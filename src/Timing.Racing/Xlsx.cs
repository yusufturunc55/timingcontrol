using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace Timing.Racing;

/// <summary>Revizyon 32: çok sayfalı Excel'de bir sayfa — kendi başlığı ve satırları (her mesafe kendi sütunlarıyla).</summary>
public sealed record XlsxSheet(string Name, IReadOnlyList<string> Header, IEnumerable<IReadOnlyList<string>> Rows, IReadOnlyList<double>? ColumnWidths = null);

/// <summary>
/// Bağımlılıksız, en yalın Excel (.xlsx) yazıcısı: bir ya da birden çok sayfa, her sayfada ilk satır başlık (kalın, dondurulmuş).
/// Tüm hücreler metin olarak yazılır; böylece göğüs numaraları, chip numaraları ve süreler Excel tarafından
/// sayıya ya da tarihe çevrilip bozulmaz.
/// </summary>
public static class Xlsx
{
    public static void Write(string path, string sheetName, IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string>> rows) =>
        Write(path, sheetName, header, rows, null);

    /// <param name="columnWidths">Sütun genişlikleri (karakter); null = Excel varsayılanı.</param>
    public static void Write(string path, string sheetName, IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string>> rows, IReadOnlyList<double>? columnWidths) =>
        Write(path, [new XlsxSheet(sheetName, header, rows, columnWidths)]);

    /// <summary>
    /// Revizyon 32: birden çok sayfa (ör. mesafe başına bir sayfa; her sayfanın sütunları yalnızca o mesafenin noktaları). Sayfa adları
    /// Excel kurallarına göre temizlenir, 31 karakterle sınırlanır ve benzersizleştirilir. Sayfa yoksa boş tek sayfa yazılır.
    /// </summary>
    public static void Write(string path, IReadOnlyList<XlsxSheet> sheets)
    {
        if (sheets.Count == 0) sheets = [new XlsxSheet("Sayfa1", [], [])];
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        if (File.Exists(path)) File.Delete(path);

        var names = UniqueSheetNames(sheets.Select(s => s.Name).ToList());
        var types = new StringBuilder();
        var rels = new StringBuilder();
        var list = new StringBuilder();
        for (int i = 0; i < sheets.Count; i++)
        {
            int n = i + 1;
            types.Append(string.Create(CultureInfo.InvariantCulture, $"""<Override PartName="/xl/worksheets/sheet{n}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>"""));
            rels.Append(string.Create(CultureInfo.InvariantCulture, $"""<Relationship Id="rId{n}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{n}.xml"/>"""));
            list.Append(string.Create(CultureInfo.InvariantCulture, $"""<sheet name="{Escape(names[i])}" sheetId="{n}" r:id="rId{n}"/>"""));
        }
        int stylesId = sheets.Count + 1;

        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Add(zip, "[Content_Types].xml",
            $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>{types}<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>""");
        Add(zip, "_rels/.rels",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
        Add(zip, "xl/_rels/workbook.xml.rels",
            $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">{rels}<Relationship Id="rId{stylesId}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>""");
        Add(zip, "xl/workbook.xml",
            $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets>{list}</sheets></workbook>""");
        Add(zip, "xl/styles.xml",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="2"><xf numFmtId="49" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="49" fontId="1" fillId="0" borderId="0" xfId="0" applyNumberFormat="1" applyFont="1"/></cellXfs></styleSheet>""");

        for (int i = 0; i < sheets.Count; i++) WriteSheet(zip, i + 1, sheets[i]);
    }

    private static void WriteSheet(ZipArchive zip, int number, XlsxSheet sheet)
    {
        var entry = zip.CreateEntry(string.Create(CultureInfo.InvariantCulture, $"xl/worksheets/sheet{number}.xml"), CompressionLevel.Fastest);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");
        if (sheet.ColumnWidths is { Count: > 0 } widths)
        {
            writer.Write("<cols>");
            for (int i = 0; i < widths.Count; i++)
            {
                writer.Write(string.Create(CultureInfo.InvariantCulture, $"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{widths[i]:0.##}\" customWidth=\"1\"/>"));
            }
            writer.Write("</cols>");
        }
        writer.Write("<sheetData>");
        int rowNo = 1;
        WriteRow(writer, rowNo++, sheet.Header, style: 1);
        foreach (var row in sheet.Rows) WriteRow(writer, rowNo++, row, style: 0);
        writer.Write("</sheetData></worksheet>");
    }

    private static void WriteRow(TextWriter writer, int rowNo, IReadOnlyList<string> cells, int style)
    {
        writer.Write(string.Create(CultureInfo.InvariantCulture, $"<row r=\"{rowNo}\">"));
        for (int i = 0; i < cells.Count; i++)
        {
            if (string.IsNullOrEmpty(cells[i])) continue;
            writer.Write(string.Create(CultureInfo.InvariantCulture, $"<c r=\"{ColumnName(i)}{rowNo}\" s=\"{style}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">"));
            writer.Write(Escape(cells[i]));
            writer.Write("</t></is></c>");
        }
        writer.Write("</row>");
    }

    public static string ColumnName(int index)
    {
        string name = "";
        for (index++; index > 0; index = (index - 1) / 26) name = (char)('A' + (index - 1) % 26) + name;
        return name;
    }

    private static string SafeSheetName(string name)
    {
        string safe = string.Concat(name.Select(c => "[]:*?/\\".Contains(c) ? '_' : c)).Trim().Trim('\'');
        if (safe.Length == 0) safe = "Sayfa";
        return safe.Length > 31 ? safe[..31] : safe;
    }

    /// <summary>Excel sayfa adları büyük / küçük harf duyarsız benzersiz olmalıdır; çakışan ada " (2)" eklenir (31 karakter sınırı korunur).</summary>
    public static List<string> UniqueSheetNames(IReadOnlyList<string> names)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(names.Count);
        foreach (string n in names)
        {
            string safe = SafeSheetName(n);
            string candidate = safe;
            for (int k = 2; !used.Add(candidate); k++)
            {
                string suffix = string.Create(CultureInfo.InvariantCulture, $" ({k})");
                candidate = (safe.Length + suffix.Length > 31 ? safe[..(31 - suffix.Length)] : safe) + suffix;
            }
            result.Add(candidate);
        }
        return result;
    }

    // XML'de geçersiz denetim karakterleri atılır.
    private static string Escape(string text) =>
        SecurityElement.Escape(new string(text.Where(c => c >= ' ' || c is '\t' or '\n' or '\r').ToArray())) ?? "";

    private static void Add(ZipArchive zip, string name, string content)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Fastest).Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
