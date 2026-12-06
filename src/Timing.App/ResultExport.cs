using System.Globalization;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.App;

/// <param name="Created">Koşu listesine eklenen "Kayıtsız" göğüs numarası satırı.</param>
/// <param name="AlreadyRegistered">Koşu listesinde zaten bulunan göğüs numarası (yeniden eklenmedi).</param>
public sealed record TagListApprovalResult(TagListAnalysis Analysis, int Created, int AlreadyRegistered, IReadOnlyList<string> Notes)
{
    /// <summary>Chip ID'si arka planda bağlanan satır sayısı.</summary>
    public int Linked { get; init; }
    /// <summary>Çakışma nedeniyle chipsiz bırakılan göğüs numarası.</summary>
    public int ConflictedBibs { get; init; }
    /// <summary>Göğüs numarası yazılmamış chip (satır oluşturmadı).</summary>
    public int ChipsWithoutBib { get; init; }
    /// <summary>Revizyon 29: eski yarış TagMap'i kısmi bağlandı (çakışmalı / hatalı satırlar bağlanmadı; nedenleri Notes'ta).</summary>
    public bool Partial { get; init; }
}

public enum ExportScope
{
    All,
    Distance,
    Category,
    Finishers,
    Filtered,
}

/// <summary>
/// Dışa aktarma kapsamı. <see cref="FilteredIds"/> yalnız "mevcut filtrelenmiş liste" için (ekrandaki sırayla).
/// Revizyon 37: <see cref="RaceId"/> (0 = tüm mesafeler) ve <see cref="Category"/> ("" = tüm kategoriler; sporcunun YAŞ KATEGORİSİ alanı,
/// cinsiyet değil) kapsam türünden BAĞIMSIZ ek süzgeçlerdir: her kapsamda (tümü, finish yapanlar, filtrelenmiş liste) birlikte uygulanır.
/// </summary>
public sealed record ExportRequest(ExportScope Scope, int RaceId = 0, string Category = "", IReadOnlyList<int>? FilteredIds = null);

public sealed record PdfExportOptions(bool Landscape, string ResultType, PdfImage? Logo, string CompanyName);

/// <summary>Revizyon 32: sonuç tablosunun bir mesafe bölümü — kendi başlığı (temel sütunlar + mesafenin KENDİ ara noktaları + durum) ve satırları.</summary>
public sealed record ResultSection(string Distance, IReadOnlyList<string> Header, IReadOnlyList<string> CheckpointNames, IReadOnlyList<string[]> Rows);

/// <summary>Sonuç tablosu: mesafe bölümleri (her mesafe yalnızca kendi parkur noktalarının sütunlarıyla; Revizyon 32).</summary>
public sealed record ResultTable(IReadOnlyList<ResultSection> Sections)
{
    /// <summary>Revizyon 34: tabloda manuel ("(M)") ya da tahmini ("~") değer varsa açıklama satırları; yoksa boş.</summary>
    public IReadOnlyList<string> Legend { get; init; } = [];

    /// <summary>Toplam sporcu satırı.</summary>
    public int Count => Sections.Sum(s => s.Rows.Count);
}

/// <summary>
/// Sonuçların Excel (.xlsx) ve PDF olarak dışa aktarılması. Süreler tam çözünürlüklüdür (gösterim ayarından bağımsız).
/// Gun Time ve Mat Time yan yana, ardından ara geçişler. Start matı okuması yoksa Mat Time boş yazılır (Revizyon 09).
/// </summary>
public static class ResultExporter
{
    public const int ColOverall = 0, ColCategoryRank = 1, ColBib = 2, ColChip = 3, ColName = 4, ColGender = 5, ColCategory = 6,
        ColDistance = 7, ColCountry = 8, ColClub = 9, ColGun = 10, ColMatTime = 11;

    /// <summary>
    /// Kapsam metni (ekranda ve PDF başlığında). Revizyon 37: mesafe / kategori süzgeci varsa "15.5K / FEMALE" biçiminde
    /// ("Tüm mesafeler" / "Tüm kategoriler" ile); kapsam türü tümü değilse önüne eklenir.
    /// </summary>
    public static string ScopeLabel(EventRuntime rt, ExportRequest req)
    {
        string kind = req.Scope switch
        {
            ExportScope.Finishers => "Sadece finish yapan sporcular",
            ExportScope.Filtered => "Mevcut filtrelenmiş sonuç listesi",
            _ => "",
        };
        string race = req.RaceId != 0 ? rt.Engine.Races.FirstOrDefault(r => r.Id == req.RaceId)?.Name ?? "?" : "";
        string cat = req.Category.Trim();
        string filters = race.Length == 0 && cat.Length == 0 ? "" : $"{(race.Length > 0 ? race : "Tüm mesafeler")} / {(cat.Length > 0 ? cat : "Tüm kategoriler")}";
        if (kind.Length == 0) return filters.Length > 0 ? filters : "Tüm yarış sonuçları";
        return filters.Length > 0 ? $"{kind} — {filters}" : kind;
    }

    /// <summary>
    /// Revizyon 37: seçilen mesafedeki (0 = tüm mesafeler) GERÇEK yaş kategorileri — sporcu kayıtlarındaki dolu
    /// <see cref="Athlete.AgeCategory"/> değerleri, büyük / küçük harf duyarsız tekil, alfabetik. Cinsiyet ayrı alandır, burada yoktur.
    /// </summary>
    public static List<string> CategoriesOf(EventRuntime rt, int raceId) =>
        rt.Engine.Athletes.Where(a => raceId == 0 || a.RaceId == raceId).Select(a => a.AgeCategory.Trim()).Where(c => c.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c, StringComparer.CurrentCulture).ToList();

    /// <summary>
    /// Kapsamdaki sporcular, aktarılacak sırayla: mesafe sırası, sonra genel sıra, sonra durum, sonra göğüs no
    /// (filtrelenmiş listede ekrandaki sıra). Mesafe ve kategori süzgeçleri her kapsamda uygulanır (Revizyon 37).
    /// </summary>
    public static List<int> SelectAthletes(EventRuntime rt, ExportRequest req)
    {
        var engine = rt.Engine;
        string cat = req.Category.Trim();
        bool Pass(Athlete a) => (req.RaceId == 0 || a.RaceId == req.RaceId)
                                && (cat.Length == 0 || string.Equals(a.AgeCategory.Trim(), cat, StringComparison.OrdinalIgnoreCase));
        if (req.Scope == ExportScope.Filtered)
        {
            return [.. (req.FilteredIds ?? []).Where(id => engine.GetAthlete(id) is { } a && Pass(a))];
        }
        // Eski kapsam türleri (asistan / testler): "Seçili mesafe" mesafe seçilmeden hiçbir sporcu vermez (önceki davranış).
        if (req.Scope == ExportScope.Distance && req.RaceId == 0) return [];
        if (req.Scope == ExportScope.Category && cat.Length == 0) return [];
        var raceOrder = engine.Races.ToDictionary(r => r.Id, r => r.SortOrder);
        return engine.Athletes
            .Select(a => (A: a, R: engine.GetResult(a.Id)!))
            .Where(x => Pass(x.A) && (req.Scope != ExportScope.Finishers || x.R.Status == AthleteStatus.Finished))
            .OrderBy(x => raceOrder.GetValueOrDefault(x.A.RaceId, int.MaxValue))
            .ThenBy(x => x.R.OverallRank ?? int.MaxValue)
            .ThenBy(x => StatusOrder(x.R.Status))
            .ThenBy(x => long.TryParse(x.A.Bib, NumberStyles.None, CultureInfo.InvariantCulture, out long b) ? b : long.MaxValue)
            .ThenBy(x => x.A.Bib, StringComparer.Ordinal)
            .Select(x => x.A.Id)
            .ToList();
    }

    private static int StatusOrder(AthleteStatus s) => s switch
    {
        AthleteStatus.Finished => 0,
        AthleteStatus.Started => 1,
        AthleteStatus.Registered => 2,
        AthleteStatus.Dnf => 3,
        AthleteStatus.Dns => 4,
        _ => 5,
    };

    public static string StatusText(AthleteStatus s) => s switch
    {
        AthleteStatus.Finished => "Bitirdi",
        AthleteStatus.Started => "Yarışta",
        AthleteStatus.Dns => "DNS",
        AthleteStatus.Dnf => "DNF",
        AthleteStatus.Dsq => "DSQ",
        _ => "Kayıtlı",
    };

    /// <summary>
    /// Revizyon 32: sonuç tablosu MESAFE BÖLÜMLERİ halinde. Her bölümün ara nokta sütunları yalnızca o mesafenin kendi parkurundaki
    /// TP'lerdir (<see cref="RaceEngine.GetCourseSlots"/>, parkur sırasıyla); değerler <see cref="AthleteResult.CourseSplits"/> (resmi
    /// starttan). Başka mesafenin noktası için sütun / boş alan açılmaz. Bölümler sporcuların verilen sırasındaki ilk görünüşe göre
    /// sıralanır; bölüm içinde verilen sıra korunur.
    /// </summary>
    public static ResultTable BuildTable(EventRuntime rt, IReadOnlyList<int> ids, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var percent = new PercentReporter(progress);
        var engine = rt.Engine;
        var races = engine.Races.ToDictionary(r => r.Id, r => r.Name);
        var sections = new List<(int RaceId, string Distance, List<string> Header, List<string> Names, int[] Slots, List<string[]> Rows, IReadOnlyList<CourseLayoutSlot> Layout)>();
        var byRace = new Dictionary<int, int>();
        int done = 0;
        // Revizyon 34: etkin tahmini geçişler (yalnızca geçişi olmayan hücrede "~" ile; resmi değerlerin yerine geçmez).
        var estimates = rt.Db.GetEstimates(activeOnly: true).GroupBy(e => (e.AthleteId, e.PointId)).ToDictionary(g => g.Key, g => g.Last().Time);
        bool anyManual = false, anyEstimate = false;
        foreach (int id in ids)
        {
            if ((++done & 511) == 0)
            {
                ct.ThrowIfCancellationRequested();
                percent.Report(done, ids.Count);
            }
            if (engine.GetAthlete(id) is not { } a || engine.GetResult(id) is not { } r) continue;
            int raceId = a.IsUnregistered || !races.ContainsKey(a.RaceId) ? Race.Unassigned : a.RaceId;
            if (!byRace.TryGetValue(raceId, out int si))
            {
                // Mesafenin kendi parkur TP'leri (Start / Finish ayrı sütunlarda: Gun Time / Mat Time). Mesafesizde ara nokta yok.
                IReadOnlyList<CourseLayoutSlot> layout = raceId == Race.Unassigned ? [] : engine.GetCourseSlots(raceId);
                var tps = layout.Select((s, i) => (s, i)).Where(x => x.s.Role == PointKind.Checkpoint).ToList();
                var header = new List<string>(BaseHeader);
                header.AddRange(tps.Select(x => x.s.Point.Name));
                header.Add("Yarış Durumu");
                si = sections.Count;
                byRace[raceId] = si;
                sections.Add((raceId, races.GetValueOrDefault(raceId, ""), header, [.. tps.Select(x => x.s.Point.Name)], [.. tps.Select(x => x.i)], [], layout));
            }
            var sec = sections[si];
            // Revizyon 34: veri türü ayrımı — manuel / yetkili düzeltilmiş geçiş "(M)", hesaplanan tahmini geçiş "~" (resmi süre değil).
            var manual = r.CourseManual;
            bool Man(int slot) => manual is not null && slot >= 0 && slot < manual.Length && manual[slot];
            bool finishManual = r.GunTime is not null && sec.Layout.Count > 0 && sec.Layout[^1].Role == PointKind.Finish && Man(sec.Layout.Count - 1);
            bool startManual = r.MatTime is not null && sec.Layout.Count > 0 && sec.Layout[0].Role == PointKind.Start && Man(0);
            string M(string text, bool m) => m && text.Length > 0 ? text + ManualMark : text;
            if (finishManual || startManual) anyManual = true;
            var cells = new List<string>(sec.Header.Count)
            {
                r.OverallRank?.ToString(CultureInfo.InvariantCulture) ?? "", r.CategoryRank?.ToString(CultureInfo.InvariantCulture) ?? "",
                a.Bib, a.ChipId, a.FullName, a.Gender, a.AgeCategory, sec.Distance, a.Country, a.Club,
                M(TimeFormat.Duration(r.GunTime), finishManual), M(TimeFormat.Duration(r.MatTime), finishManual || startManual),
            };
            var splits = r.CourseSplits;
            var gun = engine.GetOfficialStart(a.Id);
            foreach (int slot in sec.Slots)
            {
                var v = splits is not null && slot < splits.Length ? splits[slot] : null;
                if (v is null && gun is DateTime g && estimates.TryGetValue((a.Id, sec.Layout[slot].Point.Id), out var est))
                {
                    cells.Add(EstimateMark + TimeFormat.Duration(est - g));
                    anyEstimate = true;
                    continue;
                }
                if (v is not null && Man(slot)) anyManual = true;
                cells.Add(M(TimeFormat.Duration(v), Man(slot)));
            }
            cells.Add(StatusText(r.Status));
            sec.Rows.Add([.. cells]);
        }
        percent.Report(1);
        var legend = new List<string>();
        if (anyManual) legend.Add($"{ManualMark.Trim()} = manuel girilen ya da yetkili onayla düzeltilmiş geçiş (reader ölçümü değil; ham okumalar değişmedi)");
        if (anyEstimate) legend.Add($"{EstimateMark} = hesaplanan tahmini geçiş (doğrusal interpolasyon; resmi ölçüm ve parkur tamamlama kanıtı değildir)");
        return new ResultTable([.. sections.Select(s => new ResultSection(s.Distance, s.Header, s.Names, s.Rows))]) { Legend = legend };
    }

    /// <summary>Revizyon 34: manuel / düzeltilmiş değerin çıktıdaki işareti.</summary>
    public const string ManualMark = " (M)";

    /// <summary>Revizyon 34: tahmini geçişin çıktıdaki işareti (Geçiş Süreleri'ndeki gibi).</summary>
    public const string EstimateMark = "~";

    /// <summary>Her bölümde ilk sütunlar (sonra mesafenin kendi ara noktaları ve "Yarış Durumu").</summary>
    public static readonly IReadOnlyList<string> BaseHeader =
    [
        "Genel Sıra", "Kategori Sırası", "Göğüs No", "Chip ID", "Ad Soyad", "Cinsiyet", "Kategori", "Mesafe", "Ülke", "Kulüp", "Gun Time", "Mat Time",
    ];

    /// <summary>
    /// Dosyayı önce aynı klasörde geçici bir dosyaya yazar; yalnızca yazma TAMAMLANINCA hedef adına taşır. İptal ya da hata
    /// olursa geçici dosya silinir: yarım (bozuk) dosya kalmaz, aynı adlı eski dosya da bozulmaz.
    /// </summary>
    public static void WriteSafely(string path, Action<string> write)
    {
        string full = Path.GetFullPath(path);
        string temp = Path.Combine(Path.GetDirectoryName(full)!, $"~{Path.GetFileNameWithoutExtension(full)}.{Guid.NewGuid():N}.tmp");
        try
        {
            write(temp);
            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            catch (IOException)
            {
                // Geçici dosya silinemedi (kullanımda); asıl dosyaya dokunulmadı, kalan geçici dosya zararsızdır.
            }
            catch (UnauthorizedAccessException)
            {
                // Geçici dosya silinemedi (kilitli); asıl dosyaya dokunulmadı, kalan geçici dosya zararsızdır.
            }
        }
    }

    /// <summary>
    /// Excel: tek mesafe → tek sayfa ("Sonuçlar"); birden çok mesafe → mesafe başına bir sayfa (Revizyon 32), her sayfa yalnızca o
    /// mesafenin ara noktalarını içerir. Simülasyon verisinde sayfa adları "SİMÜLASYON" / "SİM" ile başlar.
    /// </summary>
    public static int WriteXlsx(EventRuntime rt, string path, IReadOnlyList<int> ids, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var table = BuildTable(rt, ids, PercentReporter.Range(progress, 0, 30), ct);
        bool sim = rt.DataClass == DataClass.Sim;
        var percent = new PercentReporter(progress, 30, 98);
        var all = table.Sections.SelectMany(s => s.Rows).ToList();
        int written = 0;
        IEnumerable<IReadOnlyList<string>> Rows(ResultSection s)
        {
            foreach (var row in s.Rows)
            {
                if ((written++ & 511) == 0)
                {
                    ct.ThrowIfCancellationRequested();
                    percent.Report(written, all.Count);
                }
                yield return row;
            }
        }
        List<XlsxSheet> sheets = table.Sections.Count <= 1
            ? [new XlsxSheet((sim ? "SİMÜLASYON " : "") + "Sonuçlar", table.Sections.FirstOrDefault()?.Header ?? BaseHeader.Append("Yarış Durumu").ToList(),
                table.Sections.Count == 0 ? [] : Rows(table.Sections[0]), table.Sections.Count == 0 ? null : AutoWidths(table.Sections[0]))]
            : [.. table.Sections.Select(s => new XlsxSheet((sim ? "SİM " : "") + (s.Distance.Length > 0 ? s.Distance : "Mesafesiz"), s.Header, Rows(s), AutoWidths(s)))];
        // Revizyon 34: manuel / tahmini değer varsa ayrı "Veri türleri" sayfası (sonuç sayfalarının biçimi değişmez).
        if (table.Legend.Count > 0)
        {
            sheets.Add(new XlsxSheet("Veri türleri", ["İşaret ve anlamı"],
                [.. table.Legend.Select(l => (IReadOnlyList<string>)[l]), ["İşaretsiz süre = reader (ham chip) ölçümü."]], [110]));
        }
        WriteSafely(path, temp => Xlsx.Write(temp, sheets));
        progress?.Report(100);
        rt.LogInfo($"Excel dışa aktarma: {table.Count} sporcu, {sheets.Count} sayfa → {path}");
        return table.Count;
    }

    private static double[] AutoWidths(ResultSection s)
    {
        var w = s.Header.Select(h => (double)h.Length).ToArray();
        foreach (var cells in s.Rows.Take(2000))
        {
            for (int i = 0; i < cells.Length && i < w.Length; i++) w[i] = Math.Max(w[i], cells[i].Length);
        }
        return [.. w.Select(x => Math.Clamp(x + 2, 6, 45))];
    }

    /// <summary>
    /// PDF'te bir mesafe bölümünün sütunları: dikeyde temel alanlar; yatayda ek olarak kategori sırası, kulüp ve mesafenin KENDİ ara geçişleri
    /// (Revizyon 32: başka mesafenin noktası sütun olmaz). Index = bölüm satırındaki hücre sırası.
    /// </summary>
    public static List<(string Header, int Index, bool Right, bool Flexible)> PdfColumns(ResultSection s, bool landscape)
    {
        var cols = new List<(string Header, int Index, bool Right, bool Flexible)>
        {
            ("Sıra", ColOverall, true, false), ("Göğüs No", ColBib, false, false), ("Ad Soyad", ColName, false, true),
        };
        if (landscape)
        {
            cols.Add(("Cins.", ColGender, false, false));
            cols.Add(("Kategori", ColCategory, false, false));
            cols.Add(("Kat. Sıra", ColCategoryRank, true, false));
            cols.Add(("Kulüp", ColClub, false, true));
        }
        else cols.Add(("Kategori", ColCategory, false, false));
        cols.Add(("Gun Time", ColGun, true, false));
        cols.Add(("Mat Time", ColMatTime, true, false));
        if (landscape)
        {
            for (int k = 0; k < s.CheckpointNames.Count; k++) cols.Add((s.CheckpointNames[k], ColMatTime + 1 + k, true, false));
        }
        cols.Add(("Durum", s.Header.Count - 1, false, false));
        return cols;
    }

    /// <summary>
    /// PDF yazar: A4 (dikey ya da yatay), her sayfada logo, yarış adı, tarih, sonuç türü ve "Sayfa X / Y". Her mesafe kendi başlığı ve
    /// kendi sütun başlığıyla yazılır; yatayda ara geçiş sütunları yalnızca o mesafenin parkur noktalarıdır (Revizyon 32).
    /// </summary>
    public static int WritePdf(EventRuntime rt, string path, IReadOnlyList<int> ids, PdfExportOptions options, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var table = BuildTable(rt, ids, PercentReporter.Range(progress, 0, 25), ct);
        ct.ThrowIfCancellationRequested();
        var (regular, bold) = PdfWriter.LoadSystemFonts();
        double pw = options.Landscape ? PdfWriter.A4Height : PdfWriter.A4Width;
        double ph = options.Landscape ? PdfWriter.A4Width : PdfWriter.A4Height;
        var pdf = new PdfWriter(pw, ph, regular, bold) { Title = rt.Name + " — " + options.ResultType };
        int logo = options.Logo is null ? 0 : pdf.AddImage(options.Logo);

        const double margin = 32, pad = 4;
        double available = pw - 2 * margin;

        (double Size, double[] Widths) Fit(ResultSection s, List<(string Header, int Index, bool Right, bool Flexible)> cols)
        {
            double size = 8.5;
            double[] widths = [];
            for (; size >= 6; size -= 0.5)
            {
                widths = cols.Select(c => Math.Max(pdf.Measure(c.Header, size, true),
                    s.Rows.Take(3000).Select(r => pdf.Measure(r[c.Index], size)).DefaultIfEmpty(0).Max()) + 2 * pad).ToArray();
                // Esnek sütunlar (ad, kulüp) en fazla 190 pt; kalanı sığmazsa yazı küçültülür.
                for (int i = 0; i < cols.Count; i++) if (cols[i].Flexible) widths[i] = Math.Min(widths[i], 190);
                if (widths.Sum() <= available) break;
            }
            size = Math.Max(size, 6);
            double total = widths.Sum();
            double flex = cols.Select((c, i) => c.Flexible ? widths[i] : 0).Sum();
            if (total > available)
            {
                // En küçük puntoda da sığmıyorsa esnek sütunlar daraltılır (metin "…" ile kısalır).
                double excess = total - available;
                for (int i = 0; i < cols.Count; i++) if (cols[i].Flexible && flex > 0) widths[i] = Math.Max(40, widths[i] - excess * widths[i] / flex);
            }
            else
            {
                double extra = available - total;
                for (int i = 0; i < cols.Count; i++) if (cols[i].Flexible && flex > 0) widths[i] += extra * widths[i] / flex;
            }
            return (size, widths);
        }

        var accent = PdfColor.Hex(0xE8742A);
        bool sim = rt.DataClass == DataClass.Sim;
        string eventDate = EventDate(rt);
        double y = 0;
        double bottomLimit = ph - margin - 22;
        List<(string Header, int Index, bool Right, bool Flexible)> curCols = [];
        double[] curWidths = [];
        double size = 8.5, rowH = size + 5.5;

        void NewPage()
        {
            pdf.NewPage();
            double top = margin;
            double x = margin;
            if (logo != 0 && options.Logo is { } img)
            {
                double h = 38, w = Math.Min(140, h * img.Width / img.Height);
                h = w * img.Height / img.Width;
                pdf.DrawImage(logo, margin, top, w, h);
                x = margin + w + 12;
            }
            pdf.Text(x, top + 14, rt.Name, 14, bold: true);
            pdf.Text(x, top + 28, $"Yarış tarihi: {eventDate}   ·   {options.ResultType}", 9);
            if (options.CompanyName.Length > 0) pdf.TextRight(pw - margin, top + 14, options.CompanyName, 9, bold: true);
            if (sim) pdf.TextRight(pw - margin, top + 28, "SİMÜLASYON VERİSİ — GERÇEK SONUÇ DEĞİLDİR", 9, bold: true, PdfColor.Hex(0xC62828));
            pdf.Line(margin, top + 44, pw - margin, top + 44, 1.2, accent);
            y = top + 54;
        }

        void SectionTitle(string distance, bool continued)
        {
            pdf.Text(margin, y + rowH, (distance.Length > 0 ? distance : "(mesafe yok)") + (continued ? " (devam)" : ""), size + 2, bold: true, accent);
            y += rowH + 5;
        }

        void TableHeader()
        {
            pdf.FillRect(margin, y, available, rowH + 2, PdfColor.Gray(0.88));
            double x = margin;
            for (int i = 0; i < curCols.Count; i++)
            {
                string h = pdf.Fit(curCols[i].Header, size, true, curWidths[i] - 2 * pad);
                if (curCols[i].Right) pdf.TextRight(x + curWidths[i] - pad, y + rowH - 2, h, size, bold: true);
                else pdf.Text(x + pad, y + rowH - 2, h, size, bold: true);
                x += curWidths[i];
            }
            y += rowH + 4;
        }

        NewPage();
        int total = table.Count, done = 0;
        var percent = new PercentReporter(progress, 30, 95);
        bool firstSection = true;
        foreach (var section in table.Sections)
        {
            curCols = PdfColumns(section, options.Landscape);
            (size, curWidths) = Fit(section, curCols);
            rowH = size + 5.5;
            if (!firstSection)
            {
                if (y + rowH * 5 > bottomLimit) NewPage();
                else y += 8;
            }
            firstSection = false;
            SectionTitle(section.Distance, false);
            TableHeader();
            int index = 0;
            foreach (var cells in section.Rows)
            {
                if ((done++ & 511) == 0)
                {
                    ct.ThrowIfCancellationRequested();
                    percent.Report(done, total);
                }
                if (y + rowH > bottomLimit)
                {
                    NewPage();
                    SectionTitle(section.Distance, true);
                    TableHeader();
                }
                if (index++ % 2 == 1) pdf.FillRect(margin, y, available, rowH, PdfColor.Gray(0.955));
                double x = margin;
                for (int i = 0; i < curCols.Count; i++)
                {
                    string text = pdf.Fit(cells[curCols[i].Index], size, false, curWidths[i] - 2 * pad);
                    if (curCols[i].Right) pdf.TextRight(x + curWidths[i] - pad, y + rowH - 3.5, text, size);
                    else pdf.Text(x + pad, y + rowH - 3.5, text, size);
                    x += curWidths[i];
                }
                y += rowH;
            }
        }
        if (total == 0) pdf.Text(margin, y + rowH, "Bu kapsamda sporcu yok.", size);

        string generated = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

        for (int p = 0; p < pdf.PageCount; p++)
        {
            pdf.SelectPage(p);
            double fy = ph - margin + 4;
            pdf.Line(margin, fy - 12, pw - margin, fy - 12, 0.5, PdfColor.Gray(0.7));
            pdf.Text(margin, fy, $"YBT · {(sim ? "SİMÜLASYON" : "GERÇEK")} · oluşturma {generated}", 7, color: PdfColor.Gray(0.35));
            // Revizyon 34: veri türü açıklaması (manuel "(M)", tahmini "~").
            if (table.Legend.Count > 0) pdf.Text(margin, fy - 15, string.Join("   ·   ", table.Legend), 6.5, color: PdfColor.Gray(0.25));
            pdf.TextRight(pw - margin, fy, $"Sayfa {p + 1} / {pdf.PageCount}", 8, bold: true);
        }
        ct.ThrowIfCancellationRequested();
        WriteSafely(path, pdf.Save);
        progress?.Report(100);
        rt.LogInfo($"PDF dışa aktarma: {total} sporcu, {pdf.PageCount} sayfa ({(options.Landscape ? "yatay" : "dikey")}) → {path}");
        return total;
    }

    /// <summary>Yarış tarihi: ilk verilen start (gun) zamanının günü; yoksa yarış dosyasının oluşturulduğu gün.</summary>
    public static string EventDate(EventRuntime rt)
    {
        var gun = rt.Engine.Races.Where(r => r.GunTime is not null).Select(r => r.GunTime!.Value).OrderBy(t => t).FirstOrDefault();
        var day = gun != default ? gun : rt.Db.CreatedUtc.ToLocalTime();
        return day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
    }
}

