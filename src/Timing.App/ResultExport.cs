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
}

public enum ExportScope
{
    All,
    Distance,
    Category,
    Finishers,
    Filtered,
}

/// <summary>Dışa aktarma kapsamı. <see cref="FilteredIds"/> yalnız "mevcut filtrelenmiş liste" için (ekrandaki sırayla).</summary>
public sealed record ExportRequest(ExportScope Scope, int RaceId = 0, string Category = "", IReadOnlyList<int>? FilteredIds = null);

public sealed record PdfExportOptions(bool Landscape, string ResultType, PdfImage? Logo, string CompanyName);

/// <summary>Sonuç tablosu: başlıklar ve satırlar (her satırın mesafe adı PDF'te gruplama için ayrıca tutulur).</summary>
public sealed record ResultTable(IReadOnlyList<string> Header, IReadOnlyList<(string Distance, string[] Cells)> Rows, IReadOnlyList<string> CheckpointNames);

/// <summary>
/// Sonuçların Excel (.xlsx) ve PDF olarak dışa aktarılması. Süreler tam çözünürlüklüdür (gösterim ayarından bağımsız).
/// Gun Time ve Mat Time yan yana, ardından ara geçişler. Start matı okuması yoksa Mat Time boş yazılır (Revizyon 09).
/// </summary>
public static class ResultExporter
{
    public const int ColOverall = 0, ColCategoryRank = 1, ColBib = 2, ColChip = 3, ColName = 4, ColGender = 5, ColCategory = 6,
        ColDistance = 7, ColCountry = 8, ColClub = 9, ColGun = 10, ColMatTime = 11;

    public static string ScopeLabel(EventRuntime rt, ExportRequest req) => req.Scope switch
    {
        ExportScope.All => "Tüm yarış sonuçları",
        ExportScope.Distance => "Mesafe: " + (rt.Engine.Races.FirstOrDefault(r => r.Id == req.RaceId)?.Name ?? "?"),
        ExportScope.Category => "Kategori: " + req.Category,
        ExportScope.Finishers => "Sadece finish yapan sporcular",
        _ => "Mevcut filtrelenmiş sonuç listesi",
    };

    /// <summary>Kapsamdaki sporcular, aktarılacak sırayla: mesafe sırası, sonra genel sıra, sonra durum, sonra göğüs no.</summary>
    public static List<int> SelectAthletes(EventRuntime rt, ExportRequest req)
    {
        var engine = rt.Engine;
        if (req.Scope == ExportScope.Filtered) return [.. (req.FilteredIds ?? []).Where(id => engine.GetAthlete(id) is not null)];
        var raceOrder = engine.Races.ToDictionary(r => r.Id, r => r.SortOrder);
        return engine.Athletes
            .Select(a => (A: a, R: engine.GetResult(a.Id)!))
            .Where(x => req.Scope switch
            {
                ExportScope.Distance => x.A.RaceId == req.RaceId,
                ExportScope.Category => string.Equals(x.A.AgeCategory, req.Category, StringComparison.OrdinalIgnoreCase),
                ExportScope.Finishers => x.R.Status == AthleteStatus.Finished,
                _ => true,
            })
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

    public static ResultTable BuildTable(EventRuntime rt, IReadOnlyList<int> ids, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var percent = new PercentReporter(progress);
        var engine = rt.Engine;
        var races = engine.Races.ToDictionary(r => r.Id, r => r.Name);
        var checkpoints = engine.Checkpoints;
        var header = new List<string>
        {
            "Genel Sıra", "Kategori Sırası", "Göğüs No", "Chip ID", "Ad Soyad", "Cinsiyet", "Kategori", "Mesafe", "Ülke", "Kulüp", "Gun Time", "Mat Time",
        };
        header.AddRange(checkpoints.Select(c => c.Name));
        header.Add("Yarış Durumu");

        var rows = new List<(string, string[])>(ids.Count);
        int done = 0;
        foreach (int id in ids)
        {
            if ((++done & 511) == 0)
            {
                ct.ThrowIfCancellationRequested();
                percent.Report(done, ids.Count);
            }
            if (engine.GetAthlete(id) is not { } a || engine.GetResult(id) is not { } r) continue;
            string distance = races.GetValueOrDefault(a.RaceId, "");
            var cells = new List<string>
            {
                r.OverallRank?.ToString(CultureInfo.InvariantCulture) ?? "", r.CategoryRank?.ToString(CultureInfo.InvariantCulture) ?? "",
                a.Bib, a.ChipId, a.FullName, a.Gender, a.AgeCategory, distance, a.Country, a.Club,
                TimeFormat.Duration(r.GunTime), TimeFormat.Duration(r.MatTime),
            };
            for (int k = 0; k < checkpoints.Count; k++) cells.Add(k < r.Splits.Length ? TimeFormat.Duration(r.Splits[k]) : "");
            cells.Add(StatusText(r.Status));
            rows.Add((distance, cells.ToArray()));
        }
        percent.Report(1);
        return new ResultTable(header, rows, [.. checkpoints.Select(c => c.Name)]);
    }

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
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Satırları sayarak ilerleme bildirir ve iptali denetler (yazıcıya akış halinde verilir).</summary>
    private static IEnumerable<T> Tracked<T>(IReadOnlyList<T> items, PercentReporter percent, CancellationToken ct)
    {
        for (int i = 0; i < items.Count; i++)
        {
            if ((i & 511) == 0)
            {
                ct.ThrowIfCancellationRequested();
                percent.Report(i, items.Count);
            }
            yield return items[i];
        }
        percent.Report(1);
    }

    public static int WriteXlsx(EventRuntime rt, string path, IReadOnlyList<int> ids, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var table = BuildTable(rt, ids, PercentReporter.Range(progress, 0, 30), ct);
        string sheet = (rt.DataClass == DataClass.Sim ? "SİMÜLASYON " : "") + "Sonuçlar";
        var percent = new PercentReporter(progress, 30, 98);
        WriteSafely(path, temp => Xlsx.Write(temp, sheet, table.Header,
            Tracked(table.Rows, percent, ct).Select(r => (IReadOnlyList<string>)r.Cells), AutoWidths(table)));
        progress?.Report(100);
        rt.LogInfo($"Excel dışa aktarma: {table.Rows.Count} sporcu → {path}");
        return table.Rows.Count;
    }

    private static double[] AutoWidths(ResultTable t)
    {
        var w = t.Header.Select(h => (double)h.Length).ToArray();
        foreach (var (_, cells) in t.Rows.Take(2000))
        {
            for (int i = 0; i < cells.Length && i < w.Length; i++) w[i] = Math.Max(w[i], cells[i].Length);
        }
        return [.. w.Select(x => Math.Clamp(x + 2, 6, 45))];
    }

    /// <summary>PDF yazar: A4 (dikey ya da yatay), her sayfada logo, yarış adı, tarih, sonuç türü ve "Sayfa X / Y".</summary>
    public static int WritePdf(EventRuntime rt, string path, IReadOnlyList<int> ids, PdfExportOptions options, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var table = BuildTable(rt, ids, PercentReporter.Range(progress, 0, 25), ct);
        ct.ThrowIfCancellationRequested();
        var (regular, bold) = PdfWriter.LoadSystemFonts();
        double pw = options.Landscape ? PdfWriter.A4Height : PdfWriter.A4Width;
        double ph = options.Landscape ? PdfWriter.A4Width : PdfWriter.A4Height;
        var pdf = new PdfWriter(pw, ph, regular, bold) { Title = rt.Name + " — " + options.ResultType };
        int logo = options.Logo is null ? 0 : pdf.AddImage(options.Logo);

        // Sütunlar: dikeyde istenen temel alanlar; yatayda ek olarak kategori sırası, mesafe, kulüp ve ara geçişler.
        var cols = new List<(string Header, int Index, bool Right, bool Flexible)>
        {
            ("Sıra", ColOverall, true, false), ("Göğüs No", ColBib, false, false), ("Ad Soyad", ColName, false, true),
        };
        if (options.Landscape)
        {
            cols.Add(("Cins.", ColGender, false, false));
            cols.Add(("Kategori", ColCategory, false, false));
            cols.Add(("Kat. Sıra", ColCategoryRank, true, false));
            cols.Add(("Kulüp", ColClub, false, true));
        }
        else cols.Add(("Kategori", ColCategory, false, false));
        cols.Add(("Gun Time", ColGun, true, false));
        cols.Add(("Mat Time", ColMatTime, true, false));
        if (options.Landscape)
        {
            for (int k = 0; k < table.CheckpointNames.Count; k++) cols.Add((table.CheckpointNames[k], ColMatTime + 1 + k, true, false));
        }
        cols.Add(("Durum", table.Header.Count - 1, false, false));

        const double margin = 32, pad = 4;
        double available = pw - 2 * margin;
        double size = 8.5;
        double[] widths = [];
        for (; size >= 6; size -= 0.5)
        {
            widths = cols.Select(c => Math.Max(pdf.Measure(c.Header, size, true),
                table.Rows.Take(3000).Select(r => pdf.Measure(r.Cells[c.Index], size)).DefaultIfEmpty(0).Max()) + 2 * pad).ToArray();
            // Esnek sütunlar (ad, kulüp) en fazla 190 pt; kalanı sığmazsa yazı küçültülür.
            for (int i = 0; i < cols.Count; i++) if (cols[i].Flexible) widths[i] = Math.Min(widths[i], 190);
            if (widths.Sum() <= available) break;
        }
        double total = widths.Sum();
        if (total > available)
        {
            // En küçük puntoda da sığmıyorsa esnek sütunlar daraltılır (metin "…" ile kısalır).
            double excess = total - available;
            double flex = cols.Select((c, i) => c.Flexible ? widths[i] : 0).Sum();
            for (int i = 0; i < cols.Count; i++) if (cols[i].Flexible && flex > 0) widths[i] = Math.Max(40, widths[i] - excess * widths[i] / flex);
        }
        else
        {
            double extra = available - total;
            double flex = cols.Select((c, i) => c.Flexible ? widths[i] : 0).Sum();
            for (int i = 0; i < cols.Count; i++) if (cols[i].Flexible && flex > 0) widths[i] += extra * widths[i] / flex;
        }

        var accent = PdfColor.Hex(0xE8742A);
        double rowH = size + 5.5;
        double headerBottom = 0, y = 0;
        bool sim = rt.DataClass == DataClass.Sim;
        string eventDate = EventDate(rt);

        void PageHeader()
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
            headerBottom = top + 54;
            y = headerBottom;
            TableHeader();
        }

        void TableHeader()
        {
            pdf.FillRect(margin, y, available, rowH + 2, PdfColor.Gray(0.88));
            double x = margin;
            for (int i = 0; i < cols.Count; i++)
            {
                string h = pdf.Fit(cols[i].Header, size, true, widths[i] - 2 * pad);
                if (cols[i].Right) pdf.TextRight(x + widths[i] - pad, y + rowH - 2, h, size, bold: true);
                else pdf.Text(x + pad, y + rowH - 2, h, size, bold: true);
                x += widths[i];
            }
            y += rowH + 4;
        }

        double bottomLimit = ph - margin - 22;
        PageHeader();
        string? lastDistance = null;
        int index = 0;
        var percent = new PercentReporter(progress, 30, 95);
        foreach (var (distance, cells) in Tracked(table.Rows, percent, ct))
        {
            if (distance != lastDistance)
            {
                if (y + rowH * 3 > bottomLimit) PageHeader();
                if (lastDistance is not null) y += 4;
                pdf.Text(margin, y + rowH, distance.Length > 0 ? distance : "(mesafe yok)", size + 2, bold: true, accent);
                y += rowH + 5;
                lastDistance = distance;
                index = 0;
            }
            if (y + rowH > bottomLimit) PageHeader();
            if (index++ % 2 == 1) pdf.FillRect(margin, y, available, rowH, PdfColor.Gray(0.955));
            double x = margin;
            for (int i = 0; i < cols.Count; i++)
            {
                string text = pdf.Fit(cells[cols[i].Index], size, false, widths[i] - 2 * pad);
                if (cols[i].Right) pdf.TextRight(x + widths[i] - pad, y + rowH - 3.5, text, size);
                else pdf.Text(x + pad, y + rowH - 3.5, text, size);
                x += widths[i];
            }
            y += rowH;
        }
        if (table.Rows.Count == 0) pdf.Text(margin, y + rowH, "Bu kapsamda sporcu yok.", size);

        string generated = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

        for (int p = 0; p < pdf.PageCount; p++)
        {
            pdf.SelectPage(p);
            double fy = ph - margin + 4;
            pdf.Line(margin, fy - 12, pw - margin, fy - 12, 0.5, PdfColor.Gray(0.7));
            pdf.Text(margin, fy, $"Timing Control Center · {(sim ? "SİMÜLASYON" : "GERÇEK")} · oluşturma {generated}", 7, color: PdfColor.Gray(0.35));
            pdf.TextRight(pw - margin, fy, $"Sayfa {p + 1} / {pdf.PageCount}", 8, bold: true);
        }
        ct.ThrowIfCancellationRequested();
        WriteSafely(path, pdf.Save);
        progress?.Report(100);
        rt.LogInfo($"PDF dışa aktarma: {table.Rows.Count} sporcu, {pdf.PageCount} sayfa ({(options.Landscape ? "yatay" : "dikey")}) → {path}");
        return table.Rows.Count;
    }

    /// <summary>Yarış tarihi: ilk verilen start (gun) zamanının günü; yoksa yarış dosyasının oluşturulduğu gün.</summary>
    public static string EventDate(EventRuntime rt)
    {
        var gun = rt.Engine.Races.Where(r => r.GunTime is not null).Select(r => r.GunTime!.Value).OrderBy(t => t).FirstOrDefault();
        var day = gun != default ? gun : rt.Db.CreatedUtc.ToLocalTime();
        return day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
    }
}

