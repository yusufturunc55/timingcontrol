using System.Globalization;

namespace Timing.Racing;

/// <summary>Chip kimliği kuralları. Geçerli chip: reader protokolündeki tag kimliği gibi 12 onaltılık (hex) karakter.</summary>
public static class ChipIds
{
    public const int Length = 12;
    public const string RuleText = "12 karakter, yalnızca 0-9 ve A-F (reader protokolündeki tag kimliği biçimi)";

    public static bool IsValid(string chip)
    {
        string s = chip.Trim();
        return s.Length == Length && s.All(char.IsAsciiHexDigit);
    }

    /// <summary>Karşılaştırma anahtarı: hex büyük/küçük harf farkı aynı chiptir. Metnin kendisi değiştirilmez.</summary>
    public static string Key(string chip) => chip.Trim().ToUpperInvariant();
}

/// <summary>Tag List göğüs numarası kuralı: 1–10 karakter; yalnızca harf, rakam ve tire. Numara değiştirilmez.</summary>
public static class BibNumbers
{
    public const string RuleText = "1–10 karakter, yalnızca harf, rakam ve tire";

    public static bool IsValid(string bib)
    {
        string s = bib.Trim();
        return s.Length is >= 1 and <= 10 && s.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-');
    }
}

/// <summary>
/// Göğüs numarası sıralaması: sayısal numaralar küçükten büyüğe (2 önce 10), sonra sayısal olmayanlar metin olarak.
/// Numaranın kendisi değiştirilmez (baştaki sıfırlar korunur).
/// </summary>
public sealed class BibComparer : IComparer<string>
{
    public static readonly BibComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        x ??= "";
        y ??= "";
        bool nx = long.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out long a);
        bool ny = long.TryParse(y, NumberStyles.None, CultureInfo.InvariantCulture, out long b);
        if (nx && ny) return a != b ? a.CompareTo(b) : string.CompareOrdinal(x, y);
        if (nx != ny) return nx ? -1 : 1;
        return string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Tag List sütun eşleştirmesi. Sütun numaraları sıfır tabanlıdır; -1 = yok.</summary>
public sealed record TagListMapping(bool HasHeader, int ChipColumn, int BibColumn, char? Delimiter)
{
    public string Describe(TabularData data)
    {
        var labels = data.ColumnLabels(HasHeader);
        string Col(int i) => i >= 0 && i < labels.Length ? labels[i] : "yok";
        return string.Create(CultureInfo.InvariantCulture,
            $"başlık={(HasHeader ? "var" : "yok")}; ayırıcı={TabularReader.DelimiterName(data.Delimiter)}; chip={Col(ChipColumn)}; göğüs no={Col(BibColumn)}");
    }
}

/// <summary>Yarış chip listesine girecek tekil chip.</summary>
/// <param name="Bib">Tag List'teki göğüs numarası; yoksa ya da çakışmalıysa boş.</param>
/// <param name="Conflict">Göğüs numarası çakışması açıklaması (boş = sorun yok). Otomatik düzeltilmez.</param>
public sealed record TagListEntry(string ChipId, string Bib, int ReadCount, int FirstLine, string Conflict);

/// <summary>Koşu listesine girecek tek göğüs numarası satırı (Revizyon 05: koşu listesi göğüs numaralarından oluşturulur).</summary>
/// <param name="ChipId">Bu numaraya açıkça ve çakışmasız bağlı chip; çakışma varsa boş (tahmin edilmez).</param>
/// <param name="Conflict">Çakışma açıklaması (boş = sorun yok).</param>
public sealed record TagListBibRow(string Bib, string ChipId, string Conflict);

public sealed record TagListDuplicate(string ChipId, string Bibs, int Count, string Lines)
{
    /// <summary>Fazladan tekrar okuma: okutma sayısı − 1.</summary>
    public int Extra => Count - 1;
}

/// <summary>Tag List dosya yapısının otomatik tanınma sonucu.</summary>
/// <param name="Mapping">Tanınan eşleştirme; "Num" ve "Tag" başlıkları bulunamadıysa null (tahmin yapılmaz).</param>
/// <param name="Description">Tanınan sütunlar (arka planda kayıt için).</param>
/// <param name="Problem">Desteklenmeyen biçim ya da boş dosya açıklaması (boş = sorun yok).</param>
public sealed record TagListDetection(TagListMapping? Mapping, string Description, string Problem)
{
    public bool CanBuildRunList => Mapping is { ChipColumn: >= 0, BibColumn: >= 0 } && Problem.Length == 0;
}

/// <summary>
/// Kullandığımız Tag List biçimi (TagMap.txt): ilk satır başlıktır; "Num" = göğüs numarası, "Tag" = Chip ID
/// (büyük/küçük harf ve kenar boşlukları önemsiz). Ayırıcı otomatik bulunur (sekme, noktalı virgül, virgül, dikey çizgi;
/// bunlar yoksa boşluk). Num ve Tag başlıkları bulunamazsa sütunlar TAHMİN EDİLMEZ: dosya desteklenmiyor denir.
/// </summary>
public static class TagListFormatDetector
{
    public const string BibHeader = "Num";
    public const string ChipHeader = "Tag";
    private const char Bom = (char)0xFEFF;

    public static TagListDetection Detect(TabularData data)
    {
        var first = data.FirstNonBlank;
        if (first is null) return new TagListDetection(null, "", "Tag List dosyası boş; boş dosya onaylanamaz.");
        int num = Find(first, BibHeader), tag = Find(first, ChipHeader);
        if (num < 0 || tag < 0)
        {
            string seen = string.Join(" | ", first.Cells.Select(c => c.Trim()).Where(c => c.Length > 0));
            if (seen.Length > 60) seen = seen[..60] + "…";
            return new TagListDetection(null, "",
                $"Dosya desteklenen Tag List biçiminde değil: ilk satırda \"{BibHeader}\" ve \"{ChipHeader}\" başlıkları bulunamadı (ilk satır: \"{seen}\"). Sütunlar tahmin edilmez.");
        }
        return new TagListDetection(new TagListMapping(true, tag, num, data.Delimiter),
            $"{BibHeader} → göğüs no ({num + 1}. sütun), {ChipHeader} → Chip ID ({tag + 1}. sütun), ayırıcı: {TabularReader.DelimiterName(data.Delimiter)}", "");
    }

    /// <summary>Dosyayı okur ve biçimi tanır. Ayırıcıyla tanınamayan metin dosyası boşlukla ayrılmış olarak bir kez daha denenir.</summary>
    public static (TabularData Data, TagListDetection Detection) Read(byte[] content)
    {
        var data = TabularReader.Read(content, null);
        var detection = Detect(data);
        if (detection.Mapping is null && data.Delimiter is not null && data.FirstNonBlank is not null)
        {
            var spaced = TabularReader.Read(content, ' ');
            var second = Detect(spaced);
            if (second.Mapping is not null) return (spaced, second);
        }
        return (data, detection);
    }

    /// <summary>
    /// Revizyon 29: eski program yarış klasörünün TagMap.txt'si için İÇERİKLE tanıma. Önce Num / Tag başlıkları aranır (<see cref="Read"/>);
    /// yoksa başlıksız iki sütunlu biçim ("1,05800370a28b") denenir: satırların en az %95'i tam iki dolu hücreden oluşmalı, bir sütun
    /// geçerli Chip ID (12 hex), diğeri geçerli göğüs numarası olmalı ve İLK satır da bu yapıda olmalı (başlık satırı tahmin edilmez).
    /// Chip ID 12 karakter, göğüs numarası en fazla 10 karakter olduğundan sütunlar karışamaz. Uymayan satırlar analizde raporlanır.
    /// Bu tanıma yalnızca eski yarış aktarımı / kurtarmada kullanılır; Tag List ekranında başlıksız dosyada sütun tahmin edilmez (Revizyon 08).
    /// </summary>
    public static (TabularData Data, TagListDetection Detection) ReadLegacy(byte[] content)
    {
        var (data, detection) = Read(content);
        if (detection.Mapping is not null) return (data, detection);
        foreach (var candidate in new[] { data, TabularReader.Read(content, ' ') })
        {
            var headerless = DetectHeaderless(candidate);
            if (headerless.Mapping is not null) return (candidate, headerless);
        }
        return (data, detection);
    }

    /// <summary>Başlıksız iki sütunlu (göğüs no, chip) yapı; tanınamazsa Mapping null ve nedeni.</summary>
    public static TagListDetection DetectHeaderless(TabularData data)
    {
        var rows = data.DataRows(false).Where(r => !r.IsBlank).ToList();
        if (rows.Count == 0) return new TagListDetection(null, "", "Tag List dosyası boş; boş dosya onaylanamaz.");
        static bool TwoCells(TabularRow r) => r.Cells.Count(c => c.Trim().Length > 0) == 2 && r.Cell(0).Length > 0 && r.Cell(1).Length > 0;
        for (int chip = 0; chip <= 1; chip++)
        {
            int bib = 1 - chip;
            bool Fits(TabularRow r) => TwoCells(r) && ChipIds.IsValid(r.Cell(chip)) && BibNumbers.IsValid(r.Cell(bib));
            int fit = rows.Count(Fits);
            if (!Fits(rows[0]) || fit * 100L < rows.Count * 95L) continue;
            return new TagListDetection(new TagListMapping(false, chip, bib, data.Delimiter),
                $"başlıksız: göğüs no ({bib + 1}. sütun), Chip ID ({chip + 1}. sütun), ayırıcı: {TabularReader.DelimiterName(data.Delimiter)}; " +
                $"{fit:N0} / {rows.Count:N0} satır bu yapıda (içerikle tanındı)", "");
        }
        return new TagListDetection(null, "",
            $"Dosya desteklenen Tag List biçiminde değil: \"{BibHeader}\" / \"{ChipHeader}\" başlıkları yok ve satırların en az %95'i (göğüs no, Chip ID) yapısında değil. Sütunlar tahmin edilmez.");
    }

    private static int Find(TabularRow header, string name)
    {
        for (int i = 0; i < header.Cells.Length; i++)
        {
            if (string.Equals(header.Cells[i].Trim().TrimStart(Bom), name, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }
}
public sealed record TagListConflict(string Kind, string Key, string Values, string Lines);

public sealed record TagListProblem(int LineNo, string Value, string Reason);

/// <summary>Tag List veri kontrolü sonucu. Ham satırlar değiştirilmez; yalnızca sayılır ve sınıflandırılır.</summary>
public sealed class TagListAnalysis
{
    /// <summary>Chip hücresi dolu veri satırı sayısı (geçerli + geçersiz).</summary>
    public int TotalRecords { get; init; }
    public int UniqueChips { get; init; }
    /// <summary>Birden fazla okutulan (tekrar eden) chip sayısı.</summary>
    public int MultiReadChips { get; init; }
    /// <summary>Fazladan tekrar okuma sayısı (her chip için okutma − 1 toplamı).</summary>
    public int ExtraReads { get; init; }
    public int InvalidChips { get; init; }

    /// <summary>Boş kayıt: tamamen boş satırlar ve chip hücresi boş satırlar.</summary>
    public int EmptyRecords { get; init; }
    public bool HasBibColumn { get; init; }
    public required IReadOnlyList<TagListEntry> Entries { get; init; }
    public required IReadOnlyList<TagListDuplicate> Duplicates { get; init; }
    /// <summary>Aynı chip farklı göğüs numaralarına atanmış.</summary>
    public required IReadOnlyList<TagListConflict> ChipToManyBibs { get; init; }
    /// <summary>Aynı göğüs numarasına farklı chipler atanmış.</summary>
    public required IReadOnlyList<TagListConflict> BibToManyChips { get; init; }
    public required IReadOnlyList<TagListProblem> Problems { get; init; }
    /// <summary>Koşu listesi satırları: Tag List'teki her farklı göğüs numarası bir kez, küçükten büyüğe.</summary>
    public IReadOnlyList<TagListBibRow> BibRows { get; init; } = [];
    /// <summary>Göğüs numarası yazılmamış geçerli chip sayısı (koşu listesinde satır oluşturmaz; chip kaydı saklanır).</summary>
    public int ChipsWithoutBib { get; init; }
    /// <summary>Göğüs numarası boş ya da kurala uymayan kayıt sayısı (chip geçerli olsa da).</summary>
    public int InvalidBibs { get; init; }
    /// <summary>Okunamayan kayıt (bozuk karakter / denetim karakteri); chip sayısına katılmaz.</summary>
    public int UnreadableRecords { get; init; }
    /// <summary>Göğüs no yazılı ama chip hücresi boş kayıt (tamamen boş satırlar hariç).</summary>
    public int ChipEmptyRecords { get; init; }

    /// <summary>
    /// Onayı engelleyen durumlar (Revizyon 08). Boş liste = onaylanabilir. Tamamen boş satırlar (ör. dosya sonundaki)
    /// sayılmaz ve onayı engellemez. Tekrar okunan tek bir chip bile onayı engeller; kayıtlar otomatik silinmez.
    /// </summary>
    public IReadOnlyList<string> BlockingReasons
    {
        get
        {
            var r = new List<string>();
            if (TotalRecords == 0) r.Add("chip kaydı yok (boş dosya onaylanamaz)");
            if (MultiReadChips > 0) r.Add($"{MultiReadChips:N0} chip birden fazla okutulmuş");
            if (TotalRecords != UniqueChips && MultiReadChips == 0 && InvalidChips == 0) r.Add("toplam kayıt benzersiz chip sayısına eşit değil");
            if (InvalidChips > 0) r.Add($"{InvalidChips:N0} geçersiz chip");
            if (ChipEmptyRecords > 0) r.Add($"{ChipEmptyRecords:N0} kayıtta chip boş");
            if (!HasBibColumn) r.Add("göğüs numarası sütunu yok");
            if (InvalidBibs > 0) r.Add($"{InvalidBibs:N0} hatalı ya da boş göğüs numarası");
            int conflicts = ChipToManyBibs.Count + BibToManyChips.Count;
            if (conflicts > 0) r.Add($"{conflicts:N0} çakışan göğüs numarası");
            if (UnreadableRecords > 0) r.Add($"{UnreadableRecords:N0} okunamayan kayıt");
            return r;
        }
    }

    public bool CanApprove => BlockingReasons.Count == 0;

    public string Summary() => string.Create(CultureInfo.InvariantCulture,
        $"kayıt={TotalRecords}; benzersiz={UniqueChips}; tekrar_eden_chip={MultiReadChips}; fazladan_okuma={ExtraReads}; geçersiz={InvalidChips}; boş={EmptyRecords}; chip→çok_bib={ChipToManyBibs.Count}; bib→çok_chip={BibToManyChips.Count}");
}

/// <summary>
/// Tag List veri kontrolü. Sütunların anlamı kullanıcının eşleştirmesinden gelir (biçim tahmin edilmez).
/// Tekrar okunan chip listeye bir kez girer; çakışan göğüs numaraları otomatik düzeltilmez, boş bırakılıp raporlanır.
/// </summary>
public static class TagListAnalyzer
{
    private sealed class Group
    {
        public required string Chip;
        public int Count;
        public int FirstLine;
        public readonly List<int> Lines = [];
        public readonly List<string> Bibs = [];
    }

    public static TagListAnalysis Analyze(TabularData data, TagListMapping mapping)
    {
        if (mapping.ChipColumn < 0) throw new ArgumentException("Chip sütunu seçilmedi.");
        var groups = new Dictionary<string, Group>(StringComparer.Ordinal);
        var order = new List<Group>();
        var problems = new List<TagListProblem>();
        int total = 0, invalid = 0, empty = 0, badBib = 0, unreadable = 0, chipEmpty = 0;
        bool hasBib = mapping.BibColumn >= 0;

        foreach (var row in data.DataRows(mapping.HasHeader))
        {
            if (row.IsBlank)
            {
                empty++;
                continue;
            }
            if (row.Cells.Any(c => c.Any(ch => ch == (char)0xFFFD || (char.IsControl(ch) && ch != '\t'))))
            {
                unreadable++;
                problems.Add(new TagListProblem(row.LineNo, string.Join(" ", row.Cells).Trim(), "okunamayan kayıt (bozuk ya da denetim karakteri)"));
                continue;
            }
            string chip = row.Cell(mapping.ChipColumn);
            if (chip.Length == 0)
            {
                empty++;
                chipEmpty++;
                problems.Add(new TagListProblem(row.LineNo, hasBib ? row.Cell(mapping.BibColumn) : "", "chip hücresi boş"));
                continue;
            }
            total++;
            if (!ChipIds.IsValid(chip))
            {
                invalid++;
                problems.Add(new TagListProblem(row.LineNo, chip, "geçersiz chip (" + ChipIds.RuleText + ")"));
                continue;
            }
            string key = ChipIds.Key(chip);
            if (!groups.TryGetValue(key, out var g))
            {
                groups[key] = g = new Group { Chip = chip, FirstLine = row.LineNo };
                order.Add(g);
            }
            g.Count++;
            if (g.Lines.Count < 50) g.Lines.Add(row.LineNo);
            if (hasBib)
            {
                string bib = row.Cell(mapping.BibColumn);
                if (bib.Length == 0)
                {
                    badBib++;
                    problems.Add(new TagListProblem(row.LineNo, chip, "göğüs numarası boş"));
                }
                else if (!BibNumbers.IsValid(bib))
                {
                    badBib++;
                    problems.Add(new TagListProblem(row.LineNo, bib, "hatalı göğüs numarası (" + BibNumbers.RuleText + ")"));
                }
                if (bib.Length > 0 && !g.Bibs.Contains(bib, StringComparer.Ordinal)) g.Bibs.Add(bib);
            }
        }

        // Aynı göğüs numarası → farklı chipler.
        var bibChips = new Dictionary<string, List<Group>>(StringComparer.Ordinal);
        foreach (var g in order)
        {
            foreach (string bib in g.Bibs)
            {
                if (!bibChips.TryGetValue(bib, out var list)) bibChips[bib] = list = [];
                list.Add(g);
            }
        }
        var bibConflicts = bibChips.Where(kv => kv.Value.Count > 1)
            .Select(kv => new TagListConflict("Aynı göğüs no → farklı chipler", kv.Key, string.Join(", ", kv.Value.Select(x => x.Chip)),
                string.Join(", ", kv.Value.Select(x => x.FirstLine.ToString(CultureInfo.InvariantCulture)))))
            .ToList();
        var conflictedBibs = bibConflicts.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);

        var chipConflicts = order.Where(g => g.Bibs.Count > 1)
            .Select(g => new TagListConflict("Aynı chip → farklı göğüs no", g.Chip, string.Join(", ", g.Bibs), Lines(g)))
            .ToList();

        var entries = order.Select(g =>
        {
            if (g.Bibs.Count > 1) return new TagListEntry(g.Chip, "", g.Count, g.FirstLine, "chip farklı göğüs numaralarına atanmış: " + string.Join(", ", g.Bibs));
            if (g.Bibs.Count == 1 && conflictedBibs.Contains(g.Bibs[0]))
            {
                return new TagListEntry(g.Chip, "", g.Count, g.FirstLine, $"göğüs no {g.Bibs[0]} başka chiplere de atanmış");
            }
            return new TagListEntry(g.Chip, g.Bibs.Count == 1 ? g.Bibs[0] : "", g.Count, g.FirstLine, "");
        }).ToList();

        // Koşu listesi: her farklı göğüs numarası bir satır. Chip yalnızca numaraya açıkça ve tek başına bağlıysa yazılır.
        var bibRows = bibChips
            .Select(kv =>
            {
                var chips = kv.Value;
                if (chips.Count > 1) return new TagListBibRow(kv.Key, "", "göğüs no birden fazla chipe atanmış: " + string.Join(", ", chips.Select(x => x.Chip)));
                var g = chips[0];
                if (g.Bibs.Count > 1) return new TagListBibRow(kv.Key, "", $"chip {g.Chip} birden fazla göğüs numarasına atanmış: " + string.Join(", ", g.Bibs));
                return new TagListBibRow(kv.Key, g.Chip, "");
            })
            .OrderBy(r => r.Bib, BibComparer.Instance)
            .ToList();

        var duplicates = order.Where(g => g.Count > 1)
            .Select(g => new TagListDuplicate(g.Chip, string.Join(", ", g.Bibs), g.Count, Lines(g)))
            .OrderByDescending(d => d.Count).ThenBy(d => d.ChipId, StringComparer.Ordinal)
            .ToList();

        return new TagListAnalysis
        {
            TotalRecords = total,
            UniqueChips = order.Count,
            MultiReadChips = duplicates.Count,
            ExtraReads = duplicates.Sum(d => d.Count - 1),
            InvalidChips = invalid,
            EmptyRecords = empty,
            HasBibColumn = hasBib,
            Entries = entries,
            Duplicates = duplicates,
            ChipToManyBibs = chipConflicts,
            BibToManyChips = bibConflicts,
            Problems = problems,
            BibRows = bibRows,
            ChipsWithoutBib = order.Count(g => g.Bibs.Count == 0),
            InvalidBibs = badBib,
            UnreadableRecords = unreadable,
            ChipEmptyRecords = chipEmpty,
        };

        static string Lines(Group g) =>
            string.Join(", ", g.Lines.Take(12).Select(l => l.ToString(CultureInfo.InvariantCulture))) + (g.Count > 12 ? ", …" : "");
    }
}
