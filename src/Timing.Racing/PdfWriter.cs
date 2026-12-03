using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Timing.Racing;

/// <summary>Logo gibi bir resim: 8 bit RGB (satır satır) ve isteğe bağlı saydamlık (alfa) kanalı.</summary>
public sealed record PdfImage(int Width, int Height, byte[] Rgb, byte[]? Alpha);

public readonly record struct PdfColor(double R, double G, double B)
{
    public static readonly PdfColor Black = new(0, 0, 0);
    public static PdfColor Gray(double v) => new(v, v, v);
    public static PdfColor Hex(int rgb) => new(((rgb >> 16) & 255) / 255.0, ((rgb >> 8) & 255) / 255.0, (rgb & 255) / 255.0);
}

/// <summary>
/// Bağımlılıksız, en yalın PDF 1.4 yazıcısı. Yazı tipi (TrueType) alt küme olarak gömülür; metin Identity-H
/// kodlamasıyla yazılır ve ToUnicode tablosu eklenir (Türkçe karakterler doğru görünür, kopyalanabilir ve aranabilir).
/// Koordinatlar sol üst köşeden, punto (1/72 inç) cinsindendir.
/// </summary>
public sealed class PdfWriter
{
    private sealed class FontSlot(TrueTypeFont font, string resource)
    {
        public TrueTypeFont Font { get; } = font;
        public string Resource { get; } = resource;
        public SortedDictionary<ushort, int> Used { get; } = [];
    }

    private readonly FontSlot _regular;
    private readonly FontSlot _bold;
    private readonly List<StringBuilder> _pages = [];
    private readonly List<PdfImage> _images = [];
    private StringBuilder? _current;

    public PdfWriter(double pageWidth, double pageHeight, TrueTypeFont regular, TrueTypeFont bold)
    {
        PageWidth = pageWidth;
        PageHeight = pageHeight;
        _regular = new FontSlot(regular, "F1");
        _bold = new FontSlot(bold, "F2");
    }

    public const double A4Width = 595.28;
    public const double A4Height = 841.89;

    public double PageWidth { get; }
    public double PageHeight { get; }
    public int PageCount => _pages.Count;
    public string Title { get; set; } = "";

    /// <summary>Windows yazı tipleri klasöründen Arial (yoksa Segoe UI / Tahoma) normal ve kalın yükler.</summary>
    public static (TrueTypeFont Regular, TrueTypeFont Bold) LoadSystemFonts()
    {
        string dir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        foreach (var (r, b) in new[] { ("arial.ttf", "arialbd.ttf"), ("segoeui.ttf", "segoeuib.ttf"), ("tahoma.ttf", "tahomabd.ttf") })
        {
            string rp = Path.Combine(dir, r), bp = Path.Combine(dir, b);
            if (File.Exists(rp) && File.Exists(bp)) return (TrueTypeFont.Load(rp), TrueTypeFont.Load(bp));
        }
        throw new FileNotFoundException("PDF için Türkçe karakter destekli yazı tipi bulunamadı (Arial, Segoe UI ya da Tahoma).");
    }

    public void NewPage()
    {
        _current = new StringBuilder(16384);
        _pages.Add(_current);
    }

    /// <summary>Daha önce oluşturulmuş bir sayfaya çizime devam eder (ör. sonradan "Sayfa X / Y" yazmak için).</summary>
    public void SelectPage(int index) => _current = _pages[index];

    private StringBuilder Page => _current ?? throw new InvalidOperationException("Önce NewPage çağrılmalı.");

    public double Measure(string text, double size, bool bold = false)
    {
        var slot = bold ? _bold : _regular;
        double units = 0;
        foreach (var rune in text.EnumerateRunes()) units += slot.Font.Advance(Glyph(slot.Font, rune.Value));
        return units * size / slot.Font.UnitsPerEm;
    }

    /// <summary>Metni verilen genişliğe sığdırır; sığmazsa sonuna "…" koyarak kısaltır.</summary>
    public string Fit(string text, double size, bool bold, double maxWidth)
    {
        if (Measure(text, size, bold) <= maxWidth) return text;
        const string ellipsis = "…";
        int lo = 0, hi = text.Length;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (Measure(text[..mid] + ellipsis, size, bold) <= maxWidth) lo = mid;
            else hi = mid - 1;
        }
        return lo == 0 ? "" : text[..lo].TrimEnd() + ellipsis;
    }

    /// <param name="baseline">Yazının taban çizgisinin sayfa üstünden uzaklığı.</param>
    public void Text(double x, double baseline, string text, double size, bool bold = false, PdfColor? color = null)
    {
        if (text.Length == 0) return;
        var slot = bold ? _bold : _regular;
        var hex = new StringBuilder(text.Length * 4);
        foreach (var rune in text.EnumerateRunes())
        {
            ushort gid = Glyph(slot.Font, rune.Value);
            int unicode = slot.Font.HasGlyph(rune.Value) ? rune.Value : '?';
            slot.Used.TryAdd(gid, unicode);
            hex.Append(gid.ToString("X4", CultureInfo.InvariantCulture));
        }
        var c = color ?? PdfColor.Black;
        Page.Append(Inv($"BT {c.R:0.###} {c.G:0.###} {c.B:0.###} rg /{slot.Resource} {size:0.##} Tf {x:0.##} {PageHeight - baseline:0.##} Td <")).Append(hex).Append("> Tj ET\n");
    }

    public void TextRight(double right, double baseline, string text, double size, bool bold = false, PdfColor? color = null) =>
        Text(right - Measure(text, size, bold), baseline, text, size, bold, color);

    public void FillRect(double x, double top, double width, double height, PdfColor color) =>
        Page.Append(Inv($"{color.R:0.###} {color.G:0.###} {color.B:0.###} rg {x:0.##} {PageHeight - top - height:0.##} {width:0.##} {height:0.##} re f\n"));

    public void Line(double x1, double y1, double x2, double y2, double width, PdfColor color) =>
        Page.Append(Inv($"{color.R:0.###} {color.G:0.###} {color.B:0.###} RG {width:0.##} w {x1:0.##} {PageHeight - y1:0.##} m {x2:0.##} {PageHeight - y2:0.##} l S\n"));

    public int AddImage(PdfImage image)
    {
        if (image.Width <= 0 || image.Height <= 0 || image.Rgb.Length != image.Width * image.Height * 3) throw new ArgumentException("Geçersiz resim verisi.");
        _images.Add(image);
        return _images.Count;
    }

    public void DrawImage(int imageId, double x, double top, double width, double height) =>
        Page.Append(Inv($"q {width:0.##} 0 0 {height:0.##} {x:0.##} {PageHeight - top - height:0.##} cm /Im{imageId} Do Q\n"));

    private static ushort Glyph(TrueTypeFont font, int codePoint)
    {
        ushort g = font.GlyphId(codePoint);
        return g != 0 ? g : font.GlyphId('?');
    }

    private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ dosya
    public void Save(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        Save(file);
    }

    public void Save(Stream output)
    {
        if (_pages.Count == 0) NewPage();
        var w = new ObjWriter(output);
        w.Raw("%PDF-1.4\n%âãÏÓ\n");

        // Nesne numaraları: 1 katalog, 2 sayfalar, 3 bilgi; sonra yazı tipleri, resimler, sayfalar.
        int next = 4;
        int Alloc() => next++;
        var fontObjs = new[] { _regular, _bold }.Select(s => (Slot: s, Type0: Alloc(), Cid: Alloc(), Desc: Alloc(), File: Alloc(), ToUni: Alloc())).ToList();
        var imageObjs = _images.Select(img => (Img: img, Obj: Alloc(), Mask: img.Alpha is null ? 0 : Alloc())).ToList();
        var pageObjs = _pages.Select(p => (Content: p, Page: Alloc(), Stream: Alloc())).ToList();

        w.Object(1, "<< /Type /Catalog /Pages 2 0 R >>");
        w.Object(2, $"<< /Type /Pages /Count {pageObjs.Count} /Kids [{string.Join(" ", pageObjs.Select(p => p.Page + " 0 R"))}] >>");
        w.Object(3, $"<< /Producer (Timing Control Center) /Title {PdfString(Title)} /CreationDate (D:{DateTime.Now:yyyyMMddHHmmss}) >>");

        foreach (var f in fontObjs)
        {
            var font = f.Slot.Font;
            string baseName = SubsetTag(f.Slot.Resource) + "+" + font.PostScriptName;
            double k = 1000.0 / font.UnitsPerEm;
            w.Object(f.Type0, $"<< /Type /Font /Subtype /Type0 /BaseFont /{baseName} /Encoding /Identity-H /DescendantFonts [{f.Cid} 0 R] /ToUnicode {f.ToUni} 0 R >>");
            var widths = new StringBuilder();
            foreach (ushort gid in f.Slot.Used.Keys) widths.Append(Inv($"{gid} [{Math.Round(font.Advance(gid) * k)}] "));
            w.Object(f.Cid, $"<< /Type /Font /Subtype /CIDFontType2 /BaseFont /{baseName} /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor {f.Desc} 0 R /DW 0 /W [{widths}] /CIDToGIDMap /Identity >>");
            w.Object(f.Desc, Inv($"<< /Type /FontDescriptor /FontName /{baseName} /Flags 32 /FontBBox [{Math.Round(font.XMin * k)} {Math.Round(font.YMin * k)} {Math.Round(font.XMax * k)} {Math.Round(font.YMax * k)}] /ItalicAngle 0 /Ascent {Math.Round(font.Ascender * k)} /Descent {Math.Round(font.Descender * k)} /CapHeight {Math.Round(font.CapHeight * k)} /StemV 80 /FontFile2 {f.File} 0 R >>"));
            byte[] subset = font.Subset(f.Slot.Used.Keys);
            w.Stream(f.File, $"/Length1 {subset.Length} /Filter /FlateDecode", Deflate(subset));
            w.Stream(f.ToUni, "", Encoding.ASCII.GetBytes(ToUnicodeCMap(f.Slot.Used)));
        }

        foreach (var (img, obj, mask) in imageObjs)
        {
            if (mask != 0) w.Stream(mask, $"/Type /XObject /Subtype /Image /Width {img.Width} /Height {img.Height} /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode", Deflate(img.Alpha!));
            w.Stream(obj, $"/Type /XObject /Subtype /Image /Width {img.Width} /Height {img.Height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode{(mask != 0 ? $" /SMask {mask} 0 R" : "")}", Deflate(img.Rgb));
        }

        string fonts = $"/Font << /F1 {fontObjs[0].Type0} 0 R /F2 {fontObjs[1].Type0} 0 R >>";
        string xobjects = imageObjs.Count == 0 ? "" : " /XObject << " + string.Join(" ", imageObjs.Select((x, i) => $"/Im{i + 1} {x.Obj} 0 R")) + " >>";
        foreach (var (content, page, stream) in pageObjs)
        {
            w.Object(page, Inv($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageWidth:0.##} {PageHeight:0.##}] /Resources << {fonts}{xobjects} >> /Contents {stream} 0 R >>"));
            w.Stream(stream, "", Encoding.ASCII.GetBytes(content.ToString()));
        }
        w.Finish(next, 1, 3);
    }

    private static string SubsetTag(string seed)
    {
        // Alt küme yazı tipi adları 6 büyük harf + "+" ile başlar (PDF kuralı).
        int h = seed.GetHashCode(StringComparison.Ordinal) & 0x7FFFFFFF;
        var sb = new StringBuilder();
        for (int i = 0; i < 6; i++)
        {
            sb.Append((char)('A' + h % 26));
            h = h / 26 + 7 * (i + 3);
        }
        return sb.ToString();
    }

    private static string ToUnicodeCMap(SortedDictionary<ushort, int> used)
    {
        var sb = new StringBuilder();
        sb.Append("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
        var items = used.ToList();
        for (int i = 0; i < items.Count; i += 100)
        {
            var chunk = items.Skip(i).Take(100).ToList();
            sb.Append(chunk.Count.ToString(CultureInfo.InvariantCulture)).Append(" beginbfchar\n");
            foreach (var (gid, cp) in chunk)
            {
                string utf16 = string.Concat(char.ConvertFromUtf32(cp).Select(ch => ((int)ch).ToString("X4", CultureInfo.InvariantCulture)));
                sb.Append('<').Append(gid.ToString("X4", CultureInfo.InvariantCulture)).Append("> <").Append(utf16).Append(">\n");
            }
            sb.Append("endbfchar\n");
        }
        sb.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        return sb.ToString();
    }

    private static string PdfString(string s)
    {
        // Unicode metin dizesi: UTF-16BE + BOM, onaltılık.
        var bytes = Encoding.BigEndianUnicode.GetBytes(s);
        return "<FEFF" + Convert.ToHexString(bytes) + ">";
    }

    private static byte[] Deflate(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data);
        return ms.ToArray();
    }

    private sealed class ObjWriter(Stream output)
    {
        private readonly Dictionary<int, long> _offsets = [];
        private long _pos;

        public void Raw(string s) => Bytes(Encoding.Latin1.GetBytes(s));

        private void Bytes(byte[] b)
        {
            output.Write(b);
            _pos += b.Length;
        }

        public void Object(int id, string body)
        {
            _offsets[id] = _pos;
            Raw($"{id} 0 obj\n{body}\nendobj\n");
        }

        public void Stream(int id, string dict, byte[] data)
        {
            _offsets[id] = _pos;
            Raw($"{id} 0 obj\n<< /Length {data.Length}{(dict.Length > 0 ? " " + dict : "")} >>\nstream\n");
            Bytes(data);
            Raw("\nendstream\nendobj\n");
        }

        public void Finish(int size, int root, int info)
        {
            long xref = _pos;
            var sb = new StringBuilder();
            sb.Append("xref\n0 ").Append(size.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("0000000000 65535 f \n");
            for (int i = 1; i < size; i++)
            {
                sb.Append(_offsets.TryGetValue(i, out long off) ? off.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n" : "0000000000 65535 f \n");
            }
            sb.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {size} /Root {root} 0 R /Info {info} 0 R >>\nstartxref\n{xref}\n%%EOF\n");
            Raw(sb.ToString());
        }
    }
}
