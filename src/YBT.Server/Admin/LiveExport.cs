using System.IO.Compression;
using System.Security;
using System.Text;

namespace Ybt.Server.Admin;

/// <summary>
/// Revizyon 96: Canlı Veriler dışa aktarma. CSV = UTF-8 (BOM), ";" ayraçlı (Türkçe Excel). XLSX = en küçük geçerli Office Open XML çalışma kitabı
/// (tek sayfa, satır içi metin hücreleri; formül yok — hücre başındaki =, +, -, @ formül olarak yorumlanmasın diye CSV'de tırnak + kesme işareti).
/// </summary>
public static class LiveExport
{
    public const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static byte[] Csv(IReadOnlyList<string> headers, IReadOnlyList<string[]> rows)
    {
        var sb = new StringBuilder();
        sb.AppendJoin(';', headers.Select(Cell)).Append("\r\n");
        foreach (var r in rows) sb.AppendJoin(';', r.Select(Cell)).Append("\r\n");
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];

        static string Cell(string v)
        {
            v ??= "";
            // CSV formül enjeksiyonu: =, +, -, @ ile başlayan hücre metin olarak yazılır (negatif derece "-0:00:05" dahil).
            if (v.Length > 0 && v[0] is '=' or '+' or '-' or '@') v = "'" + v;
            return v.IndexOfAny([';', '"', '\r', '\n']) >= 0 || v.StartsWith('\'') ? "\"" + v.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : v;
        }
    }

    public static byte[] Xlsx(string sheetName, IReadOnlyList<string> headers, IReadOnlyList<string[]> rows)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Entry(zip, "[Content_Types].xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>
                """);
            Entry(zip, "_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>
                """);
            Entry(zip, "xl/workbook.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="{Esc(SheetName(sheetName))}" sheetId="1" r:id="rId1"/></sheets></workbook>
                """);
            Entry(zip, "xl/_rels/workbook.xml.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>
                """);
            Entry(zip, "xl/styles.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border/></borders><cellStyleXfs count="1"><xf/></cellStyleXfs><cellXfs count="2"><xf/><xf fontId="1" applyFont="1"/></cellXfs></styleSheet>
                """);
            var sheet = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews><sheetData>""");
            Row(sheet, 1, headers, bold: true);
            for (int i = 0; i < rows.Count; i++) Row(sheet, i + 2, rows[i], bold: false);
            sheet.Append("</sheetData></worksheet>");
            Entry(zip, "xl/worksheets/sheet1.xml", sheet.ToString());
        }
        return ms.ToArray();
    }

    private static void Row(StringBuilder sb, int index, IReadOnlyList<string> cells, bool bold)
    {
        sb.Append("<row r=\"").Append(index).Append("\">");
        for (int c = 0; c < cells.Count; c++)
        {
            sb.Append("<c r=\"").Append(Column(c)).Append(index).Append("\" t=\"inlineStr\"");
            if (bold) sb.Append(" s=\"1\"");
            sb.Append("><is><t xml:space=\"preserve\">").Append(Esc(cells[c] ?? "")).Append("</t></is></c>");
        }
        sb.Append("</row>");
    }

    private static string Column(int i)
    {
        string s = "";
        for (i++; i > 0; i = (i - 1) / 26) s = (char)('A' + (i - 1) % 26) + s;
        return s;
    }

    /// <summary>XML metni: ayrılmış karakterler kaçırılır, XML 1.0'da geçersiz denetim karakterleri atılır.</summary>
    private static string Esc(string v) => SecurityElement.Escape(new string([.. v.Where(ch => ch is '\t' or '\n' or '\r' || ch >= ' ')])) ?? "";

    private static string SheetName(string v)
    {
        var s = new string([.. v.Where(ch => ch is not ('[' or ']' or ':' or '*' or '?' or '/' or '\\'))]);
        return s.Length > 31 ? s[..31] : s.Length == 0 ? "Sayfa1" : s;
    }

    private static void Entry(ZipArchive zip, string name, string text)
    {
        var e = zip.CreateEntry(name, CompressionLevel.Fastest);
        using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
        w.Write(text.Trim());
    }
}
