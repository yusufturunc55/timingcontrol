using Timing.Protocol;
using Timing.Racing;

namespace Timing.App;

/// <summary>Revizyon 19-C: toplu FSLS aktarımında bir dosyanın (ve içindeki bir nokta adının) sonucu.</summary>
/// <param name="Targets">Okumaların eklendiği nokta / reader'lar (ör. "5K → 5K-1"). Boşsa aktarılmadı (bkz. <paramref name="Problem"/>).</param>
public sealed record FslsFileReport(string FileName, string PointName, int Reads, int Added, int Duplicates, int Unknown, int BadLrc,
    IReadOnlyList<string> Targets, string? Problem);

/// <summary>Revizyon 19-C: klasör aktarımının özeti.</summary>
/// <param name="Unsupported">FSLS chip satırı içermeyen TXT dosyaları (okunmadı).</param>
/// <param name="UnmatchedPoints">Dosyalarda olup hiçbir mesafenin parkurunda bulunmayan ya da reader'ı olmayan noktalar (oluşturulmadı).</param>
public sealed record FslsFolderImportResult(string Folder, IReadOnlyList<FslsFileReport> Files, IReadOnlyList<string> Unsupported,
    IReadOnlyList<string> UnmatchedPoints, int Added, int Duplicates, int Unknown, IReadOnlyList<string> Warnings)
{
    public int Reads => Files.Sum(f => f.Reads);

    /// <summary>Revizyon 21: hiçbir noktaya güvenle atanamayıp saklanan ham satır (ReaderData taramasında).</summary>
    public int Unassigned { get; init; }
}

public sealed partial class EventRuntime
{
    /// <summary>
    /// Revizyon 19-C: klasördeki (alt klasörler hariç) tüm desteklenen FSLS TXT dosyalarını okur ve ham okumaları ilgili noktanın
    /// reader'ına ekler. Nokta, satırdaki noktalı virgülden sonraki addan bulunur ve mesafelerin parkur tanımlarındaki aynı adlı
    /// noktalarla (büyük / küçük harf duyarsız) eşleştirilir; parkurda olmayan nokta oluşturulmaz, raporlanır. Ad birden fazla
    /// mesafenin (bağımsız) noktasıyla eşleşirse her birine eklenir. Okumalar, noktaya atanmış reader'lardan en küçük numaralısına
    /// eklenir; noktanın HERHANGİ bir reader'ında aynı ham satır zaten varsa (ör. ana makinenin canlı Finish kaydı ya da aynı dosyanın
    /// ikinci yüklemesi) eklenmez. Dosyalar ad sırasıyla işlenir; sonuç yükleme sırasından bağımsızdır (aynı ham satır kümesi).
    /// Dosyalar yalnızca okunur. Hangi okumanın (ilk / son görülme) geçerli sayılacağı sonuç motorunun mevcut kuralına bırakılır.
    /// </summary>
    public FslsFolderImportResult ImportFslsFolder(string folder, IProgress<int>? progress = null)
    {
        EnsureWritable();
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException($"Klasör bulunamadı: {folder}");
        return ImportFslsFiles(folder, Directory.GetFiles(folder, "*.txt", SearchOption.TopDirectoryOnly), progress);
    }

    /// <summary>
    /// Revizyon 20-B: verilen FSLS dosyalarını (ör. eski yarış klasörünün ReaderData klasörü ve alt klasörleri) <see cref="ImportFslsFolder"/>
    /// kurallarıyla aktarır. Dosya adları raporda <paramref name="baseFolder"/>'a göre göreli yazılır. Dosyalar yol sırasıyla işlenir.
    /// </summary>
    public FslsFolderImportResult ImportFslsFiles(string baseFolder, IEnumerable<string> paths, IProgress<int>? progress = null)
    {
        EnsureWritable();
        string folder = baseFolder;
        var files = paths.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();

        // Parkurlardaki noktalar, mesafe başına (parkuru kaydedilmemiş mesafede varsayılan = tüm noktalar).
        var courses = Engine.Races.Select(r => (Race: r, Points: GetCourse(r.Id).Points.Select(e => e.Point).ToList())).ToList();
        var readers = Readers.Select(r => r.Config).ToList();
        var existingByPoint = new Dictionary<int, HashSet<string>>();
        HashSet<string> Existing(int pointId)
        {
            if (!existingByPoint.TryGetValue(pointId, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                foreach (var r in readers.Where(r => r.PointId == pointId)) set.UnionWith(Db.GetTagLinesForReader(r.Id));
                existingByPoint[pointId] = set;
            }
            return set;
        }

        var reports = new List<FslsFileReport>();
        var unsupported = new List<string>();
        var unmatched = new List<string>();
        var warnings = new List<string>();
        for (int fi = 0; fi < files.Count; fi++)
        {
            string path = files[fi];
            string fileName = Path.GetRelativePath(folder, path);
            var (lines, sha) = ReadPassFileLines(path);
            var parsed = FslsParser.Parse(path, lines);
            if (!parsed.IsSupported)
            {
                unsupported.Add(fileName);
                continue;
            }
            if (parsed.Skipped > 0) warnings.Add($"{fileName}: {parsed.Skipped} satır FSLS chip okuması değil; eklenmedi.");
            foreach (var (pointName, raceName) in parsed.Groups)
            {
                var key = (pointName, raceName);
                var groupLines = lines.Where(l => FslsParser.ParseLine(l) is { } r && FslsGroupComparer.Instance.Equals((r.PointName, r.RaceName), key)).ToList();
                string name = raceName is null ? pointName : $"{pointName} ({raceName})";
                // Satırda mesafe adı yazılıysa yalnızca o mesafenin parkuru; yoksa tüm mesafeler.
                var scope = raceName is null ? courses
                    : courses.Where(c => string.Equals(c.Race.Name.Trim(), raceName, StringComparison.OrdinalIgnoreCase)).ToList();
                if (scope.Count == 0)
                {
                    unmatched.Add($"{name} ({fileName}): \"{raceName}\" adlı mesafe yok — mesafe / nokta oluşturulmadı, okumalar aktarılmadı.");
                    reports.Add(new FslsFileReport(fileName, name, groupLines.Count, 0, 0, 0, 0, [], "Mesafe yok"));
                    continue;
                }
                var points = scope.SelectMany(c => c.Points).DistinctBy(p => p.Id)
                    .Where(p => string.Equals(p.Name.Trim(), pointName, StringComparison.OrdinalIgnoreCase)).ToList();
                if (points.Count == 0)
                {
                    string where = raceName is null ? "hiçbir mesafenin parkurunda" : $"{raceName} parkurunda";
                    unmatched.Add($"{name} ({fileName}): {where} yok — nokta oluşturulmadı, okumalar aktarılmadı.");
                    reports.Add(new FslsFileReport(fileName, name, groupLines.Count, 0, 0, 0, 0, [], "Parkurda yok"));
                    continue;
                }
                int added = 0, duplicates = 0, unknown = 0, badLrc = 0;
                var targets = new List<string>();
                var missingReader = new List<string>();
                foreach (var point in points)
                {
                    var reader = readers.Where(r => r.PointId == point.Id).OrderBy(r => r.Id).FirstOrDefault();
                    if (reader is null)
                    {
                        missingReader.Add(point.Name + (RacesUsingPoint(point.Id, 0) is { Count: > 0 } races ? $" ({string.Join(", ", races)})" : ""));
                        continue;
                    }
                    var r = ImportPassLines(groupLines, reader, point, path, sha, Existing(point.Id), null);
                    added += r.Added;
                    duplicates += r.Duplicates;
                    unknown += r.Unknown;
                    badLrc += r.BadLrc;
                    targets.Add($"{point.Name} → {reader.Name}");
                }
                string? problem = null;
                if (missingReader.Count > 0)
                {
                    problem = "Reader atanmamış: " + string.Join(", ", missingReader);
                    unmatched.Add($"{name} ({fileName}): {string.Join(", ", missingReader)} noktasına reader atanmamış — Reader Yönetimi'nden atayın.");
                }
                reports.Add(new FslsFileReport(fileName, name, groupLines.Count, added, duplicates, unknown, badLrc, targets, problem));
            }
            progress?.Report((fi + 1) * 90 / Math.Max(1, files.Count));
        }
        RecalculateNow();
        progress?.Report(100);

        var result = new FslsFolderImportResult(folder, reports, unsupported, unmatched,
            reports.Sum(r => r.Added), reports.Sum(r => r.Duplicates), reports.Sum(r => r.Unknown), warnings);
        _log.Info($"FSLS KLASÖRÜ İÇE AKTARILDI: {folder}. Dosya {reports.Select(r => r.FileName).Distinct().Count()}, okuma {result.Reads}, eklenen {result.Added}, " +
                  $"mükerrer {result.Duplicates}, bilinmeyen chip {result.Unknown}, desteklenmeyen {unsupported.Count}, eşleşmeyen {unmatched.Count}.");
        foreach (string u in unmatched) _log.Warn("FSLS: " + u, folder);
        return result;
    }
}
