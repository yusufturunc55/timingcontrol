using System.Buffers.Binary;
using System.Text;

namespace Timing.Racing;

/// <summary>
/// PDF'e gömmek için en yalın TrueType okuyucu: karakter → glif eşlemesi (cmap), glif genişlikleri ve
/// yalnızca kullanılan gliflerden oluşan alt küme (subset) üretimi. Türkçe karakterlerin PDF'te doğru
/// görünmesi için yazı tipi dosyaya gömülür.
/// </summary>
public sealed class TrueTypeFont
{
    private readonly byte[] _d;
    private readonly Dictionary<string, (int Offset, int Length)> _tables = new(StringComparer.Ordinal);
    private readonly Dictionary<int, ushort> _cmap = [];
    private readonly ushort[] _advance;
    private readonly bool _longLoca;

    public int UnitsPerEm { get; }
    public int NumGlyphs { get; }
    public short XMin { get; }
    public short YMin { get; }
    public short XMax { get; }
    public short YMax { get; }
    public short Ascender { get; }
    public short Descender { get; }
    public short CapHeight { get; }
    public string PostScriptName { get; }

    private TrueTypeFont(byte[] data)
    {
        _d = data;
        uint version = U32(0);
        if (version is not (0x00010000 or 0x74727565)) throw new InvalidDataException("Desteklenmeyen yazı tipi (yalnızca TrueType .ttf).");
        int numTables = U16(4);
        for (int i = 0; i < numTables; i++)
        {
            int rec = 12 + 16 * i;
            string tag = Encoding.ASCII.GetString(_d, rec, 4);
            _tables[tag] = ((int)U32(rec + 8), (int)U32(rec + 12));
        }
        foreach (string required in new[] { "head", "hhea", "hmtx", "maxp", "cmap", "loca", "glyf" })
        {
            if (!_tables.ContainsKey(required)) throw new InvalidDataException($"Yazı tipinde '{required}' tablosu yok.");
        }

        int head = _tables["head"].Offset;
        UnitsPerEm = U16(head + 18);
        XMin = S16(head + 36);
        YMin = S16(head + 38);
        XMax = S16(head + 40);
        YMax = S16(head + 42);
        _longLoca = S16(head + 50) == 1;

        int hhea = _tables["hhea"].Offset;
        Ascender = S16(hhea + 4);
        Descender = S16(hhea + 6);
        int numberOfHMetrics = U16(hhea + 34);
        NumGlyphs = U16(_tables["maxp"].Offset + 4);

        _advance = new ushort[NumGlyphs];
        int hmtx = _tables["hmtx"].Offset;
        ushort last = 0;
        for (int g = 0; g < NumGlyphs; g++)
        {
            if (g < numberOfHMetrics) last = (ushort)U16(hmtx + 4 * g);
            _advance[g] = last;
        }

        CapHeight = Ascender;
        if (_tables.TryGetValue("OS/2", out var os2) && os2.Length >= 90 && U16(os2.Offset) >= 2) CapHeight = S16(os2.Offset + 88);
        PostScriptName = ReadPostScriptName() ?? "TCCFont";
        ReadCmap();
    }

    public static TrueTypeFont Load(string path) => new(File.ReadAllBytes(path));

    public static TrueTypeFont Load(byte[] data) => new(data);

    /// <summary>Karakterin glif numarası (yoksa 0 = .notdef).</summary>
    public ushort GlyphId(int codePoint) => _cmap.TryGetValue(codePoint, out ushort g) ? g : (ushort)0;

    public bool HasGlyph(int codePoint) => _cmap.ContainsKey(codePoint);

    public int Advance(ushort gid) => gid < _advance.Length ? _advance[gid] : 0;

    /// <summary>Yalnızca verilen gliflerin çizim verisini içeren geçerli TrueType dosyası (glif numaraları değişmez).</summary>
    public byte[] Subset(IEnumerable<ushort> glyphs)
    {
        var keep = new HashSet<ushort>(glyphs) { 0 };
        var queue = new Queue<ushort>(keep);
        while (queue.Count > 0)
        {
            foreach (ushort c in Components(queue.Dequeue()))
            {
                if (keep.Add(c)) queue.Enqueue(c);
            }
        }

        // Yeni glyf + uzun biçimli loca.
        var glyf = new MemoryStream();
        var loca = new byte[(NumGlyphs + 1) * 4];
        for (int g = 0; g < NumGlyphs; g++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(g * 4), (uint)glyf.Length);
            if (!keep.Contains((ushort)g)) continue;
            var (off, len) = GlyphRange(g);
            if (len <= 0) continue;
            glyf.Write(_d, off, len);
            while (glyf.Length % 4 != 0) glyf.WriteByte(0);
        }
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(NumGlyphs * 4), (uint)glyf.Length);

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string tag in new[] { "cmap", "cvt ", "fpgm", "head", "hhea", "hmtx", "maxp", "name", "OS/2", "post", "prep" })
        {
            if (_tables.TryGetValue(tag, out var t)) tables[tag] = _d.AsSpan(t.Offset, t.Length).ToArray();
        }
        tables["glyf"] = glyf.ToArray();
        tables["loca"] = loca;
        var headTable = tables["head"];
        BinaryPrimitives.WriteUInt32BigEndian(headTable.AsSpan(8), 0); // checkSumAdjustment sonra hesaplanır
        BinaryPrimitives.WriteInt16BigEndian(headTable.AsSpan(50), 1); // indexToLocFormat = uzun

        int n = tables.Count;
        int entrySelector = (int)Math.Floor(Math.Log2(n));
        int searchRange = (1 << entrySelector) * 16;
        var output = new MemoryStream();
        var header = new byte[12 + 16 * n];
        BinaryPrimitives.WriteUInt32BigEndian(header, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4), (ushort)n);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(6), (ushort)searchRange);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(8), (ushort)entrySelector);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(10), (ushort)(n * 16 - searchRange));
        int offset = header.Length;
        int index = 0, headOffset = 0;
        foreach (var (tag, data) in tables)
        {
            int rec = 12 + 16 * index++;
            Encoding.ASCII.GetBytes(tag, header.AsSpan(rec, 4));
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(rec + 4), Checksum(data));
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(rec + 8), (uint)offset);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(rec + 12), (uint)data.Length);
            if (tag == "head") headOffset = offset;
            offset += (data.Length + 3) & ~3;
        }
        output.Write(header);
        foreach (var data in tables.Values)
        {
            output.Write(data);
            for (int pad = data.Length; pad % 4 != 0; pad++) output.WriteByte(0);
        }
        var font = output.ToArray();
        uint adjustment = unchecked(0xB1B0AFBA - Checksum(font));
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(headOffset + 8), adjustment);
        return font;
    }

    private (int Offset, int Length) GlyphRange(int g)
    {
        int loca = _tables["loca"].Offset;
        int glyf = _tables["glyf"].Offset;
        long start, end;
        if (_longLoca)
        {
            start = U32(loca + 4 * g);
            end = U32(loca + 4 * (g + 1));
        }
        else
        {
            start = U16(loca + 2 * g) * 2L;
            end = U16(loca + 2 * (g + 1)) * 2L;
        }
        return ((int)(glyf + start), (int)Math.Max(0, end - start));
    }

    /// <summary>Bileşik glifin kullandığı alt glifler.</summary>
    private IEnumerable<ushort> Components(ushort g)
    {
        if (g >= NumGlyphs) yield break;
        var (off, len) = GlyphRange(g);
        if (len < 10 || S16(off) >= 0) yield break;
        int p = off + 10;
        while (p + 4 <= off + len)
        {
            int flags = U16(p);
            yield return (ushort)U16(p + 2);
            p += 4 + ((flags & 0x0001) != 0 ? 4 : 2);
            if ((flags & 0x0008) != 0) p += 2;
            else if ((flags & 0x0040) != 0) p += 4;
            else if ((flags & 0x0080) != 0) p += 8;
            if ((flags & 0x0020) == 0) break;
        }
    }

    private void ReadCmap()
    {
        int cmap = _tables["cmap"].Offset;
        int n = U16(cmap + 2);
        int fmt4 = -1, fmt12 = -1;
        for (int i = 0; i < n; i++)
        {
            int rec = cmap + 4 + 8 * i;
            int platform = U16(rec), encoding = U16(rec + 2);
            int sub = cmap + (int)U32(rec + 4);
            int format = U16(sub);
            if (platform == 3 && encoding == 10 && format == 12) fmt12 = sub;
            else if (platform == 3 && encoding == 1 && format == 4) fmt4 = sub;
            else if (platform == 0 && format == 4 && fmt4 < 0) fmt4 = sub;
        }
        if (fmt12 >= 0)
        {
            uint groups = U32(fmt12 + 12);
            for (uint i = 0; i < groups; i++)
            {
                int g = fmt12 + 16 + (int)(12 * i);
                uint start = U32(g), end = U32(g + 4), gid = U32(g + 8);
                for (uint c = start; c <= end && c - start < 0x10000; c++) _cmap[(int)c] = (ushort)(gid + c - start);
            }
            return;
        }
        if (fmt4 < 0) throw new InvalidDataException("Yazı tipinde Unicode karakter tablosu yok.");
        int segX2 = U16(fmt4 + 6);
        int ends = fmt4 + 14, starts = ends + segX2 + 2, deltas = starts + segX2, ranges = deltas + segX2;
        for (int s = 0; s < segX2 / 2; s++)
        {
            int end = U16(ends + 2 * s), start = U16(starts + 2 * s), delta = S16(deltas + 2 * s), rangeOffset = U16(ranges + 2 * s);
            for (int c = start; c <= end && c != 0xFFFF; c++)
            {
                int gid;
                if (rangeOffset == 0) gid = (c + delta) & 0xFFFF;
                else
                {
                    int addr = ranges + 2 * s + rangeOffset + 2 * (c - start);
                    gid = U16(addr);
                    if (gid != 0) gid = (gid + delta) & 0xFFFF;
                }
                if (gid != 0) _cmap[c] = (ushort)gid;
            }
        }
    }

    private string? ReadPostScriptName()
    {
        if (!_tables.TryGetValue("name", out var t)) return null;
        int count = U16(t.Offset + 2), strings = t.Offset + U16(t.Offset + 4);
        for (int i = 0; i < count; i++)
        {
            int rec = t.Offset + 6 + 12 * i;
            int platform = U16(rec), nameId = U16(rec + 6), length = U16(rec + 8), offset = U16(rec + 10);
            if (nameId != 6) continue;
            string s = platform is 0 or 3
                ? Encoding.BigEndianUnicode.GetString(_d, strings + offset, length)
                : Encoding.ASCII.GetString(_d, strings + offset, length);
            s = new string(s.Where(c => c is > ' ' and < (char)127 and not ('[' or ']' or '(' or ')' or '{' or '}' or '<' or '>' or '/' or '%')).ToArray());
            if (s.Length > 0) return s;
        }
        return null;
    }

    private static uint Checksum(byte[] data)
    {
        uint sum = 0;
        for (int i = 0; i < data.Length; i += 4)
        {
            uint v = 0;
            for (int k = 0; k < 4; k++) v = (v << 8) | (i + k < data.Length ? data[i + k] : 0u);
            sum = unchecked(sum + v);
        }
        return sum;
    }

    private int U16(int p) => BinaryPrimitives.ReadUInt16BigEndian(_d.AsSpan(p));
    private short S16(int p) => BinaryPrimitives.ReadInt16BigEndian(_d.AsSpan(p));
    private uint U32(int p) => BinaryPrimitives.ReadUInt32BigEndian(_d.AsSpan(p));
}
