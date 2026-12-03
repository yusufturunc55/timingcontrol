using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace Timing.Racing;

/// <summary>
/// Bağımlılıksız, en yalın Excel (.xlsx) yazıcısı: tek sayfa, ilk satır başlık (kalın, dondurulmuş).
/// Tüm hücreler metin olarak yazılır; böylece göğüs numaraları, chip numaraları ve süreler Excel tarafından
/// sayıya ya da tarihe çevrilip bozulmaz.
/// </summary>
public static class Xlsx
{
    public static void Write(string path, string sheetName, IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string>> rows) =>
        Write(path, sheetName, header, rows, null);

    /// <param name="columnWidths">Sütun genişlikleri (karakter); null = Excel varsayılanı.</param>
    public static void Write(string path, string sheetName, IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string>> rows, IReadOnlyList<double>? columnWidths)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        if (File.Exists(path)) File.Delete(path);

        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Add(zip, "[Content_Types].xml",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>""");
        Add(zip, "_rels/.rels",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
        Add(zip, "xl/_rels/workbook.xml.rels",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>""");
        Add(zip, "xl/workbook.xml",
            $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="{Escape(SafeSheetName(sheetName))}" sheetId="1" r:id="rId1"/></sheets></workbook>""");
        Add(zip, "xl/styles.xml",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="2"><xf numFmtId="49" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="49" fontId="1" fillId="0" borderId="0" xfId="0" applyNumberFormat="1" applyFont="1"/></cellXfs></styleSheet>""");

        var entry = zip.CreateEntry("xl/worksheets/sheet1.xml", CompressionLevel.Fastest);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");
        if (columnWidths is { Count: > 0 })
        {
            writer.Write("<cols>");
            for (int i = 0; i < columnWidths.Count; i++)
            {
                writer.Write(string.Create(CultureInfo.InvariantCulture, $"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{columnWidths[i]:0.##}\" customWidth=\"1\"/>"));
            }
            writer.Write("</cols>");
        }
        writer.Write("<sheetData>");
        int rowNo = 1;
        WriteRow(writer, rowNo++, header, style: 1);
        foreach (var row in rows) WriteRow(writer, rowNo++, row, style: 0);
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
        string safe = string.Concat(name.Select(c => "[]:*?/\\".Contains(c) ? '_' : c)).Trim();
        if (safe.Length == 0) safe = "Sayfa1";
        return safe.Length > 31 ? safe[..31] : safe;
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
