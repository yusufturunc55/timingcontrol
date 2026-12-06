using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 21: ReaderData klasörü taramasının özeti.</summary>
/// <param name="Files">İşlenen dosyalar (dosya × nokta).</param>
/// <param name="Pending">Sonuçları kesinleştirilmiş yarışta bulunan, kullanıcı onayı bekleyen yeni dosyalar (işlenmedi).</param>
/// <param name="SameContent">Daha önce işlenmiş içerikle birebir aynı olduğu için (ör. başka adla kopya) okunmayan dosyalar.</param>
/// <param name="Unassigned">Hiçbir noktaya güvenle atanamayan, saklanıp uyarı listesine yazılan ham satır.</param>
/// <param name="Reports">Cihaz paketi (ab…) — geçiş sayılmadan ham olarak saklandı.</param>
/// <param name="Bad">Hatalı / tanınmayan paket — ham olarak saklandı, geçiş sayılmadı.</param>
public sealed record ReaderDataScanResult(IReadOnlyList<FslsFileReport> Files, IReadOnlyList<string> Pending, IReadOnlyList<string> SameContent,
    IReadOnlyList<string> Unsupported, IReadOnlyList<string> Warnings, int Added, int Duplicates, int Unknown, int Unassigned, int Reports, int Bad,
    int Lines = 0, int Skipped = 0, int Manual = 0, int Copies = 0)
{
    /// <summary>Revizyon 23: satır sayıları tutarlı mı — her dosyada satır = eklenen + mükerrer + atanamayan + okunmayan (IPICO paketi olmayan).</summary>
    public bool Consistent => Lines == Added + Duplicates + Unassigned + Skipped;

    /// <summary>Taramanın sonundaki yeniden değerlendirmede noktasına atanan / ham kopya çıkan atanamayan okuma ve bunlardan yeni eklenen ham kayıt.</summary>
    public int ResolvedRouted { get; init; }

    public int ResolvedAdded { get; init; }

    public int ResolvedCopies { get; init; }

    /// <summary>Son durum: noktasına eklenen okuma (bilinmeyen chip okumaları dahil).</summary>
    public int FinalProcessed => Added + ResolvedAdded;

    public int FinalDuplicates => Duplicates + ResolvedCopies + ResolvedRouted - ResolvedAdded;

    public int FinalUnassigned => Math.Max(0, Unassigned - ResolvedRouted - ResolvedCopies);

    public int Reads => Files.Sum(f => f.Reads);
    public int FileCount => Files.Select(f => f.FileName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
    public static readonly ReaderDataScanResult Empty = new([], [], [], [], [], 0, 0, 0, 0, 0, 0);
}

public sealed partial class EventRuntime
{
    /// <summary>Sonuçlar kesinleştirildi ("1"): yeni ReaderData dosyaları algılanır ama kullanıcı onayı olmadan işlenmez.</summary>
    public const string ResultsFinalKey = "results_final";

    /// <summary>Bu programın canlı reader kaydı için yazdığı ReaderData dosyaları (göreli yol, satır başına bir). Taramada okunmaz (zaten kayıtlı).</summary>
    public const string OwnReaderFilesKey = "readerdata_own_files";

    private static readonly string[] ReaderDataExtensions = [".txt", ".csv", ".log"];
    private readonly Lock _scanLock = new();
    private readonly Lock _scanChainGate = new();
    private readonly Lock _pointRawGate = new();
    private Dictionary<int, HashSet<UInt128>>? _pointRaw = [];

    /// <summary>Yarış klasörü (YBT.db yarışı); tek dosyalık eski .tcc yarışında null.</summary>
    public string? RaceFolderPath => RaceFolder.FolderOf(Db.Path);

    public string? ReaderDataPath => RaceFolderPath is { } f ? Path.Combine(f, RaceFolder.ReaderDataDir) : null;

    /// <summary>Sonuçlar kesinleştirilmiş mi?</summary>
    public bool ResultsFinal => Db.GetSetting(ResultsFinalKey) == "1";

    /// <summary>Kesinleştirilmiş yarışta onay bekleyen yeni ReaderData dosyaları bulundu (göreli yollar).</summary>
    public event Action<IReadOnlyList<string>>? ReaderDataPending;

    /// <summary>Son ReaderData taramasının kısa özeti (durum çubuğu ve kayıt için).</summary>
    public string ReaderDataStatus { get; private set; } = "";

    /// <summary>
    /// Sonuçları kesinleştirir ya da kesinleştirmeyi kaldırır. Kesinleştirilmiş yarışta yeni ReaderData dosyaları otomatik işlenmez
    /// (algılanır ve onay istenir). Canlı reader bağlantısı ve elle düzeltme bu ayardan etkilenmez.
    /// </summary>
    public void SetResultsFinal(bool final)
    {
        EnsureWritable();
        if (final == ResultsFinal) return;
        Db.SetSetting(ResultsFinalKey, final ? "1" : "0");
        _log.Info(final
            ? $"SONUÇLAR KESİNLEŞTİRİLDİ: \"{Name}\". Yeni ReaderData dosyaları bundan sonra onay olmadan işlenmez."
            : $"Sonuç kesinleştirmesi kaldırıldı: \"{Name}\". Yeni ReaderData dosyaları yeniden otomatik işlenir.");
        if (final) WriteQuickExportSafe();
        MarkFilesDirty();
        StructureChanged?.Invoke();
    }

    // =====================================================================================================================
    //  Tarama
    // =====================================================================================================================

    /// <summary>
    /// Revizyon 21: yarışın ReaderData klasörünü (alt klasörler dahil) tarar ve işlenmemiş / değişmiş ham reader dosyalarını işler.
    /// <list type="bullet">
    /// <item>Dosya daha önce aynı yol, boyut ve tarihle işlendiyse okunmaz. İçeriği (SHA-256) daha önce işlenmiş içerikle aynıysa
    /// (aynı dosyanın başka adla kopyası) okunmaz, kayıt altına alınır. İçeriği değiştiyse (yeni satırlar) yeniden okunur; yalnızca yeni ham
    /// satırlar eklenir (mükerrer denetimi ham satır düzeyinde, noktanın TÜM reader'larında: canlı kayıt, başka dosya, aynı dosya).</item>
    /// <item>Kopyalanması süren (son 2 sn içinde değişmiş ya da başka program tarafından yazılmak üzere açık) dosya bu turda işlenmez.</item>
    /// <item>Ölçüm noktası dosya adından değil satırın içeriğinden alınır; nokta sporcunun kendi mesafesinin parkurunda aranır
    /// (<see cref="RouteContext"/>). Belirsiz / tanımsız nokta oluşturulmaz, yanlış noktaya atanmaz; ham satır saklanır ve uyarı yazılır.</item>
    /// <item>Sonuçları kesinleştirilmiş yarışta yeni dosyalar <paramref name="allowWhenFinal"/> verilmedikçe işlenmez, onay beklenir.</item>
    /// </list>
    /// Dosyalar yalnızca okunur, hiçbir dosya değiştirilmez ya da silinmez.
    /// </summary>
    /// <param name="includeOwn">Programın kendi canlı kayıt dosyalarını da oku (kurtarma; mükerrer satırlar eklenmez).</param>
    public ReaderDataScanResult ScanReaderData(bool allowWhenFinal = false, bool includeOwn = false, IProgress<int>? progress = null)
    {
        if (ReaderDataPath is not { } dir) throw new InvalidOperationException("Bu yarışın klasörü yok (eski tek dosyalık yarış); ReaderData taranamaz.");
        EnsureWritable();
        lock (_scanLock)
        {
            return ScanCore(dir, allowWhenFinal, includeOwn, progress);
        }
    }

    /// <summary>Revizyon 23: yeniden okunacak dosyalar (göreli yol, satır başına bir) — işlenmiş kaydı olsa da bir kez daha okunur (mükerrer eklenmez).</summary>
    public const string ReaderDataRescanKey = "readerdata_rescan";

    private HashSet<string> RescanSet() =>
        new((Db.GetSetting(ReaderDataRescanKey) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);

    private ReaderDataScanResult ScanCore(string dir, bool allowWhenFinal, bool includeOwn, IProgress<int>? progress)
    {
        string folder = RaceFolderPath!;
        if (!Directory.Exists(dir)) return ReaderDataScanResult.Empty; // klasör yoksa yeniden oluşturulmaz (bkz. FolderProblem)
        var own = includeOwn ? new HashSet<string>() : OwnReaderFiles();
        var known = Db.GetReaderFiles();
        var rescan = RescanSet();
        var state = known.Select(f => StateKey(f.RelPath, f.SizeBytes, f.WriteTicks)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var shaFirst = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in known) shaFirst.TryAdd(f.Sha256, f.RelPath);

        var files = EnumerateReaderDataFiles(dir).ToList();
        var todo = new List<(string Path, string Rel, FileInfo Info)>();
        var pending = new List<string>();
        var same = new List<string>();
        bool unstable = false;
        bool final = ResultsFinal && !allowWhenFinal;
        foreach (string path in files)
        {
            string rel = RaceFolder.Relative(folder, path);
            if (own.Contains(rel)) continue;
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0) continue;
            if (!rescan.Contains(rel) && state.Contains(StateKey(rel, info.Length, info.LastWriteTimeUtc.Ticks))) continue;
            if (!IsStable(info))
            {
                unstable = true;
                continue;
            }
            if (final)
            {
                pending.Add(rel);
                continue;
            }
            todo.Add((path, rel, info));
        }

        var reports = new List<FslsFileReport>();
        var unsupported = new List<string>();
        var warnings = new List<string>();
        int added = 0, dups = 0, unknown = 0, unassigned = 0, devicePackets = 0, bad = 0, totalLines = 0, skippedLines = 0, manualLines = 0, copyLines = 0;
        ResolveOutcome resolve = default;
        if (todo.Count > 0)
        {
            var ctx = new RouteContext(this);
            for (int i = 0; i < todo.Count; i++)
            {
                var (path, rel, info) = todo[i];
                byte[] bytes;
                try
                {
                    bytes = ReadShared(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    warnings.Add($"{rel}: dosya okunamadı — {ex.Message}");
                    _log.Warn($"ReaderData: dosya okunamadı: {rel}", ex.Message);
                    unstable = true;
                    continue;
                }
                string sha = Convert.ToHexString(SHA256.HashData(bytes));
                if (shaFirst.TryGetValue(sha, out string? firstRel) && !(rescan.Contains(rel) && string.Equals(firstRel, rel, StringComparison.OrdinalIgnoreCase)))
                {
                    same.Add(rel);
                    Db.AddReaderFile(new ReaderFileRecord(0, rel, sha, info.Length, info.LastWriteTimeUtc.Ticks, DateTime.UtcNow, 0, 0, 0, 0, 0,
                        $"İçerik daha önce işlenmiş dosyayla aynı ({firstRel}); yeniden okunmadı."));
                    _log.Info($"ReaderData: {rel} içeriği daha önce işlenen {firstRel} ile aynı; mükerrer kayıt oluşmaması için okunmadı.");
                    continue;
                }
                var r = ImportReaderDataFile(ctx, path, rel, bytes, sha);
                shaFirst[sha] = rel;
                if (r.Unsupported)
                {
                    unsupported.Add(rel);
                }
                reports.AddRange(r.Reports);
                warnings.AddRange(r.Warnings);
                added += r.Added;
                dups += r.Duplicates;
                unknown += r.Unknown;
                unassigned += r.Unassigned;
                devicePackets += r.DevicePackets;
                bad += r.Bad;
                if (!r.Unsupported)
                {
                    totalLines += r.Lines;
                    skippedLines += r.Skipped;
                    manualLines += r.Manual;
                    copyLines += r.Copies;
                }
                ctx.FileImported();
                Db.AddReaderFile(new ReaderFileRecord(0, rel, sha, info.Length, info.LastWriteTimeUtc.Ticks, DateTime.UtcNow, r.Lines, r.Added, r.Duplicates,
                    r.Unknown, r.Unassigned, string.Join(" | ", r.Warnings.Take(5))));
                progress?.Report((i + 1) * 95 / todo.Count);
            }
            RecalculateNow();
            if (unassigned > 0 || added > 0) resolve = ResolveUnassignedDetailed();
            RefreshReaderHistory();
        }
        if (rescan.Count > 0)
        {
            var left = RescanSet();
            left.ExceptWith(todo.Select(t => t.Rel));
            Db.SetSetting(ReaderDataRescanKey, string.Join("\n", left));
        }
        if (unstable) RequestReaderDataScan(TimeSpan.FromSeconds(2));
        progress?.Report(100);

        var result = new ReaderDataScanResult(reports, pending, same, unsupported, warnings, added, dups, unknown, unassigned, devicePackets, bad,
            totalLines, skippedLines, manualLines, copyLines)
        {
            ResolvedRouted = resolve.Routed, ResolvedAdded = resolve.Added, ResolvedCopies = resolve.Copies,
        };
        if (todo.Count > 0 || same.Count > 0)
        {
            ReaderDataStatus = $"ReaderData: {result.FileCount} dosya işlendi, {added:N0} yeni geçiş, {dups:N0} mükerrer atlandı" +
                               (unassigned > 0 ? $", {unassigned:N0} atanamayan (Sistem Uyarıları)" : "") + ".";
            _log.Info($"READERDATA İŞLENDİ: {result.FileCount} dosya ({same.Count} aynı içerikli kopya okunmadı), {result.Reads:N0} okuma, {added:N0} eklendi, " +
                      $"{dups:N0} mükerrer, {unknown:N0} bilinmeyen chip, {unassigned:N0} atanamayan, {devicePackets:N0} cihaz paketi, {bad:N0} hatalı paket.");
            if (added > 0 || unassigned > 0) StructureChanged?.Invoke();
        }
        if (pending.Count > 0)
        {
            ReaderDataStatus = $"ReaderData: sonuçlar kesinleştirilmiş; {pending.Count} yeni dosya onay bekliyor.";
            _log.Warn($"ReaderData: sonuçları kesinleştirilmiş yarışta {pending.Count} yeni / değişmiş dosya bulundu; onay olmadan işlenmedi.", string.Join(", ", pending.Take(20)));
            ReaderDataPending?.Invoke(pending);
        }
        return result;
    }

    private static string StateKey(string rel, long size, long ticks) => $"{rel}|{size}|{ticks}";

    /// <summary>ReaderData altındaki (alt klasörler dahil) aday dosyalar; geçici / gizli dosyalar hariç. Yol sırasıyla.</summary>
    private static IEnumerable<string> EnumerateReaderDataFiles(string dir)
    {
        IEnumerable<string> all;
        try
        {
            all = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }
        foreach (string f in all.Order(StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(f);
            if (name.StartsWith('.') || name.StartsWith('~')) continue;
            if (!ReaderDataExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)) continue;
            yield return f;
        }
    }

    /// <summary>
    /// Kopyalama tamamlandı mı: son değişiklik en az 2 sn önce ve dosya yazma amaçlı açık değil (paylaşımlı okuma, yazmaya kapalı açılabiliyor).
    /// </summary>
    private static bool IsStable(FileInfo info)
    {
        if ((DateTime.UtcNow - info.LastWriteTimeUtc).TotalSeconds < 2) return false;
        try
        {
            using var s = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static byte[] ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private HashSet<string> OwnReaderFiles() =>
        new((Db.GetSetting(OwnReaderFilesKey) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);

    private void RegisterOwnReaderFile(string rel)
    {
        var own = OwnReaderFiles();
        if (!own.Add(rel)) return;
        Db.SetSetting(OwnReaderFilesKey, string.Join("\n", own.Order(StringComparer.OrdinalIgnoreCase)));
    }

    // =====================================================================================================================
    //  Tek dosya
    // =====================================================================================================================

    private sealed record FileImport(int Lines, int Added, int Duplicates, int Unknown, int Unassigned, int DevicePackets, int Bad, bool Unsupported,
        List<FslsFileReport> Reports, List<string> Warnings, int Manual = 0, int Copies = 0, int Skipped = 0);

    /// <summary>Bir dosyanın satırlarını noktalara dağıtır ve ham kayıt olarak ekler (mükerrerler hariç).</summary>
    private FileImport ImportReaderDataFile(RouteContext ctx, string path, string rel, byte[] bytes, string sha)
    {
        var lines = new List<string>();
        using (var sr = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            while (sr.ReadLine() is { } line)
            {
                if (line.Trim().Length > 0) lines.Add(line);
            }
        }
        var warnings = new List<string>();
        // Revizyon 23: eski yarışta okumalar kaynak dosya + IPICO reader numarası başına ayrı (bağlantısız) reader'a yazılır.
        var byPoint = new Dictionary<(int Point, int Reader), List<ParsedLine>>();
        bool perSource = LegacySourceReaders;
        var unassignedRows = new List<UnassignedRead>();
        var copyRows = new List<UnassignedRead>();
        var contentPoints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var reasons = new Dictionary<string, int>(StringComparer.Ordinal);
        int skipped = 0, devicePackets = 0, bad = 0, tagReads = 0, manual = 0, copies = 0;
        string stemName = Path.GetFileNameWithoutExtension(path);
        DateTime? first = null, last = null;
        var nowUtc = DateTime.UtcNow;
        const string ManualReason = "eski programın elle girilmiş kaydı (ManualTags biçimi); satırda nokta yok, eski programdaki anlamı doğrulanmadı";
        foreach (string raw in lines)
        {
            // Revizyon 23: eski programın elle girilmiş kaydı (ManualTags biçimi: aa + reader + chip + qqqq + yyMMddHHmmss + yüzde + qq) — tanınır,
            // ham saklanır; noktası satırda yok ve eski programdaki anlamı doğrulanmadığı için sonuca girmez (atanamayan).
            if (LegacyManualTag.TryParse(raw, out string manualTag, out var manualTime))
            {
                manual++;
                reasons[ManualReason] = reasons.GetValueOrDefault(ManualReason) + 1;
                unassignedRows.Add(new UnassignedRead(0, raw.Trim(), "", "", manualTag, manualTime, rel, ManualReason, nowUtc, false));
                continue;
            }
            // Revizyon 29: aynı elle kayıt biçimi + nokta adı ("aa99…qq;35KM"). Biçim tanınır, ham saklanır; anlamı (gerçek okuma mı, elle mi,
            // hangi kaynaktan) doğrulanmadığı için geçiş ÜRETİLMEZ, atanamayan olarak raporlanır.
            if (ReaderLineSplit.TrySplit(raw, out string mRaw, out char? mSep, out string[] mFields) && mSep is not null && mFields.Length > 0 && mFields[0].Length > 0
                && LegacyManualTag.TryParse(mRaw, out string mTag, out var mTime))
            {
                manual++;
                string why = $"eski programın elle / harici kayıt biçimi (ManualTags biçimi + nokta \"{mFields[0]}\"); anlamı doğrulanmadı, sonuca girmez";
                reasons[why] = reasons.GetValueOrDefault(why) + 1;
                unassignedRows.Add(new UnassignedRead(0, raw.Trim(), mFields[0], mFields.Length > 1 ? mFields[1] : "", mTag, mTime, rel, why, nowUtc, false));
                continue;
            }
            if (ReaderDataLine.Parse(raw) is not { } l)
            {
                skipped++;
                continue;
            }
            if (l.PointName.Length > 0) contentPoints.Add(l.PointName);
            var p = l.Line;
            if (p.Kind == RecordKind.TagRead && p.Tag is not null)
            {
                tagReads++;
                if (p.LrcOk)
                {
                    if (first is null || p.Tag.ReaderTime < first) first = p.Tag.ReaderTime;
                    if (last is null || p.Tag.ReaderTime > last) last = p.Tag.ReaderTime;
                }
            }
            else if (p.Kind == RecordKind.ReaderReport) devicePackets++;
            else bad++;
            if (ctx.Route(l, stemName, out var target, out string reason, out bool copy) && target is not null)
            {
                var key = (target.Id, perSource ? IpicoReaderNo(p) : -1);
                if (!byPoint.TryGetValue(key, out var list)) byPoint[key] = list = [];
                list.Add(p);
            }
            else if (copy)
            {
                // Noktası bilinen okumanın ham kopyası: yeni geçiş üretmez (mükerrer), ham satır çözülmüş olarak saklanır.
                copies++;
                copyRows.Add(new UnassignedRead(0, p.Raw, l.PointName, l.RaceName ?? "", p.Tag?.TagId.ToLowerInvariant(), p.Tag?.ReaderTime,
                    rel, reason, nowUtc, true));
            }
            else
            {
                reasons[reason] = reasons.GetValueOrDefault(reason) + 1;
                unassignedRows.Add(new UnassignedRead(0, p.Raw, l.PointName, l.RaceName ?? "", p.Tag?.TagId.ToLowerInvariant(), p.Tag?.ReaderTime,
                    rel, reason, nowUtc, false));
            }
        }
        if (tagReads == 0 && devicePackets == 0 && manual == 0)
        {
            _log.Info($"ReaderData: {rel} IPICO reader verisi içermiyor; okunmadı (dosya değiştirilmedi).");
            return new FileImport(lines.Count, 0, 0, 0, 0, 0, 0, true, [], []);
        }

        int added = 0, duplicates = 0, unknown = 0, unassigned = 0;
        var reports = new List<FslsFileReport>();
        foreach (var ((pointId, readerNo), list) in byPoint.OrderBy(kv => kv.Key))
        {
            var point = Engine.Points.First(p => p.Id == pointId);
            var reader = readerNo >= 0 ? EnsureSourceReader(point, rel, readerNo) : EnsureDataReader(point);
            var r = AppendRouted(list, reader, point, path, sha);
            added += r.Added;
            duplicates += r.Duplicates;
            unknown += r.Unknown;
            reports.Add(new FslsFileReport(rel, point.Name, list.Count, r.Added, r.Duplicates, r.Unknown, r.BadLrc, [$"{point.Name} → {reader.Name}"], null));
        }
        // Aynı dosyada birebir tekrarlanan satırlar bir kez sayılır; tek veritabanı işlemiyle eklenir (büyük dosyalar).
        unassigned = Db.AddUnassignedBatch(unassignedRows);
        duplicates += unassignedRows.Count - unassigned;
        if (copyRows.Count > 0)
        {
            // Ham kopyalar çözülmüş kayıt olarak saklanır (silinmez); geçiş üretmez, mükerrer sayılır.
            Db.AddUnassignedBatch(copyRows);
            duplicates += copyRows.Count;
            string cw = $"{rel}: {copyRows.Count:N0} satır başka dosyada noktasıyla kayıtlı okumaların ham kopyası (aynı chip, aynı zaman) — mükerrer sayıldı, yeni geçiş eklenmedi.";
            reports.Add(new FslsFileReport(rel, "(ham kopya)", copyRows.Count, 0, copyRows.Count, 0, 0, [], cw));
            _log.Info("ReaderData: " + cw);
        }
        if (unassignedRows.Count > 0)
        {
            reports.Add(new FslsFileReport(rel, "(atanamayan)", unassignedRows.Count, 0, unassignedRows.Count - unassigned, 0, 0, [],
                string.Join("; ", reasons.Select(kv => $"{kv.Key}: {kv.Value}"))));
            foreach (var (reason, count) in reasons)
            {
                string w = $"{rel}: {count} satır atanamadı — {reason}. Ham satırlar saklandı, sonuçlara yansıtılmadı.";
                warnings.Add(w);
                _log.Warn("ReaderData: " + w);
            }
        }

        // Dosya adı ile içerik farkı: içerik esas alınır, fark kayda geçer.
        string stem = Path.GetFileNameWithoutExtension(path);
        if (contentPoints.Count > 0 && !contentPoints.Any(n => stem.Contains(n, StringComparison.OrdinalIgnoreCase)))
        {
            _log.Info($"ReaderData: {rel} dosya adı ile içerik farklı — içerikteki nokta: {string.Join(", ", contentPoints)}. İçerik esas alındı.");
        }
        if (skipped > 0) warnings.Add($"{rel}: {skipped} satır IPICO paketi değil (başlık / boş alan); okunmadı.");
        if (bad > 0) _log.Warn($"ReaderData: {rel} içinde {bad} hatalı / tanınmayan paket; ham olarak saklandı, geçiş sayılmadı.");
        if (devicePackets > 0) _log.Info($"ReaderData: {rel} içinde {devicePackets} cihaz paketi (ab…); geçiş sayılmadı, ham olarak saklandı.");
        if (first is DateTime f0 && last is DateTime l0)
        {
            var guns = Engine.Races.Where(r => r.GunTime is not null).Select(r => r.GunTime!.Value).Concat(Groups.Where(g => g.GunTime is not null).Select(g => g.GunTime!.Value)).ToList();
            if (guns.Count > 0 && guns.All(g => l0 < g.AddHours(-12) || f0 > g.AddDays(1)))
            {
                string w = $"{rel}: zamanlar ({TimeFormat.DateClock(f0)} – {TimeFormat.DateClock(l0)}) hiçbir resmi start zamanına yakın değil — yanlış yarışa ait olabilir ya da reader saati hatalı. Zamanlar değiştirilmedi.";
                warnings.Add(w);
                _log.Warn("ReaderData: " + w);
            }
        }
        int chipReads = byPoint.Values.Sum(l => l.Count(p => p.Kind == RecordKind.TagRead && p.LrcOk));
        if (chipReads >= 20 && unknown * 2 > chipReads && Engine.AthleteCount > 0)
        {
            string w = $"{rel}: okunan chiplerin çoğu ({unknown}/{chipReads}) bu yarışın Tag List'inde yok — dosya başka bir yarışa ait olabilir.";
            warnings.Add(w);
            _log.Warn("ReaderData: " + w);
        }
        return new FileImport(lines.Count, added, duplicates, unknown, unassigned, devicePackets, bad, false, reports, warnings, manual, copies, skipped);
    }

    /// <summary>Yönlendirilmiş satırları noktanın reader'ına ekler. Mükerrer = noktanın herhangi bir reader'ında aynı ham satır.</summary>
    private PassFileImportResult AppendRouted(List<ParsedLine> lines, ReaderConfig reader, TimingPoint point, string path, string sha)
    {
        var session = Guid.NewGuid();
        var nowUtc = DateTime.UtcNow;
        var rows = new List<RawRead>(lines.Count);
        int duplicates = 0, badLrc = 0, unknown = 0;
        lock (_applyGate)
        {
            var seen = PointRawSet(point.Id);
            var keys = new List<UInt128>(lines.Count);
            var inFile = new HashSet<UInt128>();
            foreach (var p in lines)
            {
                var key = RawKey(p.Raw);
                if (seen.Contains(key) || !inFile.Add(key))
                {
                    duplicates++;
                    continue;
                }
                if (p.Kind == RecordKind.TagRead && !p.LrcOk) badLrc++;
                rows.Add(new RawRead(reader.Id, session, p.Raw, p.Kind, p.LrcOk, p.Tag?.TagId.ToLowerInvariant(), p.Tag?.ReaderTime, p.Tag?.SeenFlag, nowUtc, 0));
                keys.Add(key);
            }
            // Revizyon 49 (denetim bulgusu): satırın anahtarı mükerrer kümesine ancak veritabanına YAZILDIKTAN sonra eklenir ve her parça yazılınca
            // hemen motora işlenir. Önceden anahtarlar yazmadan önce ekleniyordu: bir parça yazılamazsa sonraki taramada bu satırlar "mükerrer"
            // sayılıp hiç eklenmiyor, önceki parçalar da sonuca işlenmemiş kalıyordu. Hata çağırana iletilir (dosya işlenmiş sayılmaz, yeniden denenir).
            int pointId = _readerPoint.GetValueOrDefault(reader.Id, reader.PointId);
            for (int i = 0; i < rows.Count; i += 5000)
            {
                int n = Math.Min(5000, rows.Count - i);
                Db.AppendReads(rows.GetRange(i, n));
                for (int j = i; j < i + n; j++)
                {
                    seen.Add(keys[j]);
                    var row = rows[j];
                    if (row.Kind != RecordKind.TagRead || !row.LrcOk || row.TagId is null || row.ReaderTime is not DateTime t) continue;
                    if (!Engine.ApplyRead(row.TagId, pointId, t)) unknown++;
                }
            }
        }
        if (rows.Count > 0 || duplicates > 0)
        {
            Db.SavePassImport(new PassImport(0, reader.Id, point.Id, Path.GetFileName(path), RaceFolderPath is { } f ? RaceFolder.Relative(f, path) : path, sha,
                nowUtc, lines.Count, rows.Count, duplicates, 0, "ReaderData"));
        }
        return new PassFileImportResult(lines.Count, rows.Count, duplicates, 0, badLrc, unknown, null, null, null!, []);
    }

    /// <summary>
    /// Noktanın ham veri reader'ı: noktaya atanmış en küçük numaralı reader; yoksa bağlantısız "dosya" reader'ı oluşturulur (kullanıcıdan
    /// reader / dosya eşleştirmesi istenmez). Dosya reader'ı hiçbir cihaza bağlanmaz (kapalı, 0.0.0.0) ve Online görünmez.
    /// </summary>
    /// <summary>Revizyon 23: eski yarış — ham okumalar kaynak dosya + IPICO reader numarası başına ayrı reader kaydında tutulur.</summary>
    public const string LegacySourceReadersKey = "legacy_source_readers";

    internal bool LegacySourceReaders => Db.GetSetting(LegacySourceReadersKey) == "1";

    /// <summary>Kaynak dosyadan oluşturulan reader'ın DeviceId öneki (ör. "ReaderData:ReaderData\START-FINISH.txt#R01").</summary>
    public const string SourceReaderPrefix = "ReaderData:";

    /// <summary>IPICO paketindeki reader numarası (aa / ab'den sonraki 2 hex); okunamazsa 0.</summary>
    private static int IpicoReaderNo(ParsedLine p)
    {
        if (p.Tag is not null) return p.Tag.ReaderId;
        return p.Raw.Length >= 4 && int.TryParse(p.Raw.AsSpan(2, 2), System.Globalization.NumberStyles.HexNumber, null, out int n) ? n : 0;
    }

    /// <summary>
    /// Revizyon 23: eski yarışın ham veri kaynağı için reader kaydı — nokta + kaynak dosya + IPICO reader numarası (paketteki "aa01" / "aa02").
    /// Yalnızca kaynak dosyada doğrulanan bilgiler yazılır; IP, port ve bilgisayar dosyalarda yoktur (bağlantısız, 0.0.0.0, "doğrulanmadı").
    /// Aynı kaynak için ikinci reader oluşturulmaz; cihaza bağlanılmaz.
    /// </summary>
    private ReaderConfig EnsureSourceReader(TimingPoint point, string rel, int readerNo)
    {
        string key = $"{SourceReaderPrefix}{rel}#R{readerNo:X2}";
        if (Readers.Select(r => r.Config).FirstOrDefault(r => r.PointId == point.Id && r.DeviceId == key) is { } existing) return existing;
        string name = $"{point.Name} · R{readerNo:00} · {Path.GetFileName(rel)}";
        var created = SaveReader(new ReaderConfig(0, name.Length > 80 ? name[..80] : name, "0.0.0.0", 10000, point.Id, false, DeviceId: key)).Config;
        _log.Info($"Eski yarış: ham veri kaynağı için bağlantısız reader \"{created.Name}\" oluşturuldu (nokta {point.Name}, dosya {rel}, IPICO reader {readerNo:00}; " +
                  "IP / port / bilgisayar kaynak dosyalarda yok — doğrulanmadı).");
        return created;
    }

    private ReaderConfig EnsureDataReader(TimingPoint point)
    {
        if (Readers.Select(r => r.Config).Where(r => r.PointId == point.Id).OrderBy(r => r.Id).FirstOrDefault() is { } existing) return existing;
        var created = SaveReader(new ReaderConfig(0, point.Name, "0.0.0.0", 10000, point.Id, false, DeviceId: "ReaderData dosyası — bağlantısız")).Config;
        _log.Info($"ReaderData: \"{point.Name}\" noktasının reader'ı yoktu; dosya kayıtları için bağlantısız \"{created.Name}\" oluşturuldu (cihaza bağlanmaz).");
        return created;
    }

    // ---------------- mükerrer denetimi (nokta başına ham satır özeti) ----------------

    /// <summary>Ham satırın 128 bit özeti (MD5) — bellekte az yer kaplar; çakışma olasılığı pratikte yoktur.</summary>
    internal static UInt128 RawKey(string raw)
    {
        int max = Encoding.UTF8.GetMaxByteCount(raw.Length);
        Span<byte> buffer = max <= 512 ? stackalloc byte[max] : new byte[max];
        int n = Encoding.UTF8.GetBytes(raw, buffer);
        Span<byte> hash = stackalloc byte[16];
        MD5.HashData(buffer[..n], hash);
        return BinaryPrimitives.ReadUInt128LittleEndian(hash);
    }

    /// <summary>Noktanın tüm reader'larındaki ham satırların özet kümesi (ilk kullanımda veritabanından kurulur). _applyGate tutulmalıdır.</summary>
    private HashSet<UInt128> PointRawSet(int pointId)
    {
        lock (_pointRawGate)
        {
            _pointRaw ??= [];
            if (_pointRaw.TryGetValue(pointId, out var set)) return set;
            set = [];
            foreach (var r in Readers.Where(r => r.Config.PointId == pointId)) Db.StreamRawLinesForReader(r.Config.Id, line => set.Add(RawKey(line)));
            _pointRaw[pointId] = set;
            return set;
        }
    }

    /// <summary>Canlı alınan ham satırı, kurulmuşsa noktanın mükerrer kümesine ekler (USB ile sonradan gelen aynı satır mükerrer sayılır).</summary>
    private void RememberLiveRaw(int pointId, string raw)
    {
        lock (_pointRawGate)
        {
            if (_pointRaw is not null && _pointRaw.TryGetValue(pointId, out var set)) set.Add(RawKey(raw));
        }
    }

    /// <summary>Reader – nokta eşleşmesi değişince kümeler yeniden kurulur.</summary>
    private void InvalidatePointRaw()
    {
        lock (_pointRawGate) _pointRaw = null;
    }

    // =====================================================================================================================
    //  Atanamayan okumalar
    // =====================================================================================================================

    /// <summary>Henüz atanamamış (çözülmemiş) ham okuma sayısı.</summary>
    public long UnassignedCount => Db.CountUnassigned();

    public IReadOnlyList<UnassignedRead> GetUnassignedReads() => Db.GetUnassigned();

    /// <summary>
    /// Daha önce atanamayan chip okumalarını güncel bilgilerle (Tag List, sporcunun mesafesi, parkurlar) yeniden değerlendirir; artık tek bir
    /// noktaya güvenle atanabilenler ham kayıt olarak eklenir (mükerrer eklenmez) ve kayıt "çözüldü" işaretlenir. Kayıtlar silinmez.
    /// </summary>
    public int ResolveUnassigned() => ResolveUnassignedDetailed().Routed;

    /// <summary>Yeniden değerlendirme sonucu: noktasına atanan kayıt, bunlardan yeni eklenen ham satır, ham kopya (mükerrer) çıkan kayıt.</summary>
    private readonly record struct ResolveOutcome(int Routed, int Added, int Copies);

    private ResolveOutcome ResolveUnassignedDetailed()
    {
        if (ReadOnly) return default;
        var open = Db.GetUnassigned();
        if (open.Count == 0) return default;
        var ctx = new RouteContext(this);
        bool perSource = LegacySourceReaders;
        var routed = new Dictionary<(int Point, int Reader, string Source), List<(UnassignedRead U, ParsedLine P)>>();
        var copies = new Dictionary<string, List<long>>(StringComparer.Ordinal);
        foreach (var u in open)
        {
            var p = IpicoLineParser.Parse(u.RawLine);
            // Chip okumaları ve cihaz paketleri (ab…; geçiş sayılmaz, ham saklanır) yeniden değerlendirilir; ManualTags / hatalı paketler değil.
            if (!(p.Kind == RecordKind.TagRead && p.Tag is not null) && p.Kind != RecordKind.ReaderReport) continue;
            string stem = Path.GetFileNameWithoutExtension(u.Source);
            if (!ctx.Route(new ReaderDataLine(p, u.PointName, u.RaceName.Length > 0 ? u.RaceName : null), stem, out var target, out _, out bool copy) || target is null)
            {
                // Revizyon 23: noktası bilinen okumanın ham kopyası — yeni geçiş eklenmez, kayıt çözülmüş (mükerrer) işaretlenir.
                if (copy && target is not null)
                {
                    if (!copies.TryGetValue(target.Name, out var ids)) copies[target.Name] = ids = [];
                    ids.Add(u.Id);
                }
                continue;
            }
            var key = (target.Id, perSource ? IpicoReaderNo(p) : -1, perSource ? u.Source : "");
            if (!routed.TryGetValue(key, out var list)) routed[key] = list = [];
            list.Add((u, p));
        }
        int resolved = 0, appended = 0, copied = 0;
        foreach (var (name, ids) in copies)
        {
            copied += ids.Count;
            Db.ResolveUnassignedBatch(ids, $"mükerrer: {name} noktasındaki okumanın ham kopyası, yeni geçiş eklenmedi ({DateTime.Now:yyyy-MM-dd HH:mm})");
            _log.Info($"ReaderData: atanamayan {ids.Count:N0} okuma, \"{name}\" noktasında zaten kayıtlı okumaların ham kopyası çıktı (aynı chip, aynı zaman); mükerrer sayıldı.");
        }
        foreach (var ((pointId, readerNo, source), list) in routed)
        {
            var point = Engine.Points.First(p => p.Id == pointId);
            var reader = readerNo >= 0 ? EnsureSourceReader(point, source, readerNo) : EnsureDataReader(point);
            appended += AppendRouted([.. list.Select(x => x.P)], reader, point, list[0].U.Source, "").Added;
            Db.ResolveUnassignedBatch(list.Select(x => x.U.Id), $"{point.Name} noktasına atandı ({DateTime.Now:yyyy-MM-dd HH:mm})");
            resolved += list.Count;
        }
        if (resolved > 0)
        {
            _log.Info($"ReaderData: daha önce atanamayan {resolved} okuma güncel bilgilerle noktasına atandı.");
            RecalculateNow();
            StructureChanged?.Invoke();
        }
        return new ResolveOutcome(resolved, appended, copied);
    }

    // =====================================================================================================================
    //  Nokta eşleştirme
    // =====================================================================================================================

    /// <summary>
    /// Revizyon 21: satırdaki ölçüm noktası adını, chip → Tag List → sporcu → sporcunun mesafesi zinciriyle o mesafenin parkurundaki noktaya
    /// eşler. Kurallar:
    /// <list type="bullet">
    /// <item>Chip bir sporcuya kayıtlı ve sporcunun mesafesi varsa: yalnızca o mesafenin parkurunda aynı adlı nokta aranır (büyük / küçük harf
    /// duyarsız). Tek nokta → atanır. Yoksa (ör. 5K sporcusundan "25K" okuması) ya da birden fazlaysa atanmaz.</item>
    /// <item>Satırda mesafe adı yazılıysa (…;Finish;15.5K) ve sporcunun mesafesi farklıysa atanmaz (yanlış mesafe).</item>
    /// <item>Chip bilinmiyorsa ya da sporcunun mesafesi yoksa: adı taşıyan nokta tüm parkurlarda (mesafe adı yazılıysa yalnızca onda) TEK fiziksel
    /// noktaysa atanır (sonuca girmez, bilinmeyen chip olarak saklanır); birden fazla bağımsız noktaysa belirsizdir, atanmaz.</item>
    /// <item>Hiçbir parkurda olmayan nokta OLUŞTURULMAZ. Cihaz paketleri (ab…) adı taşıyan ilk noktaya ham olarak saklanır, geçiş sayılmaz.</item>
    /// </list>
    /// </summary>
    private sealed class RouteContext
    {
        private readonly EventRuntime _rt;
        private readonly Dictionary<int, Race> _races;
        private readonly Dictionary<int, List<TimingPoint>> _course = [];

        public RouteContext(EventRuntime rt)
        {
            _rt = rt;
            _races = rt.Engine.Races.ToDictionary(r => r.Id);
            foreach (var r in _races.Values) _course[r.Id] = [.. rt.GetCourse(r.Id).Points.Select(e => e.Point)];
            _sharedSources = rt.VerifiedSharedSources();
        }

        /// <summary>Revizyon 29: içerikle ortak Start / Finish halısı olduğu doğrulanmış adsız kaynaklar (mesafe, kaynak anahtarı).</summary>
        private readonly HashSet<(int RaceId, string Key)> _sharedSources;

        /// <summary>
        /// Adsız kaynak dosyasının kaynak anahtarı: sıralı (dönen) kayıt dosyalarının sondaki sıra numarası atılır ("Reader 172.29.7.21 100" →
        /// "Reader 172.29.7.21"). Numara boşluk / alt çizgi / tire ile ayrılmamışsa (ör. "ttyS0", "ttyS1") ad aynen kalır: ayrı kaynaklardır.
        /// Anahtar yalnızca dosyaları gruplar; nokta ataması içerik doğrulamasıyla yapılır (<see cref="EventRuntime.DetectSharedStartFinish"/>).
        /// </summary>
        internal static string SourceKey(string stem)
        {
            var m = System.Text.RegularExpressions.Regex.Match(stem.Trim(), @"^(.*\S)[\s_\-]+\d+$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            return (m.Success ? m.Groups[1].Value : stem.Trim()).ToUpperInvariant();
        }

        /// <summary>Kaynak, bu mesafe için doğrulanmış ortak halıysa mesafenin Finish noktası.</summary>
        private TimingPoint? FromVerifiedSource(string? fileStem, Race race)
        {
            if (fileStem is null || race.Layout != StartFinishLayout.Shared || !_sharedSources.Contains((race.Id, SourceKey(fileStem)))) return null;
            return (_course.GetValueOrDefault(race.Id) ?? []).LastOrDefault(p => p.Kind == PointKind.Finish); // Revizyon 31: mesafenin kendi Finish'i (son nokta)
        }
        private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Satırdaki mesafe alanının kapsamı. Önce alanın tamamı mesafe adı olarak aranır; bulunamazsa ve alan eski programın mesafe
        /// listesiyse ("Elites:Marathon:WHEELCHAIR") listedeki TÜM adlar mesafe olmalıdır (biri bile tanımsızsa kapsam boş, satır atanmaz).
        /// </summary>
        private List<int> Scope(string? raceName)
        {
            if (raceName is null) return [.. _races.Keys];
            var exact = _races.Values.Where(r => Race.NameKey(r.Name) == Race.NameKey(raceName)).Select(r => r.Id).ToList();
            if (exact.Count > 0) return exact;
            var names = ReaderLineSplit.RaceNames(raceName);
            if (names.Count <= 1) return [];
            var ids = new List<int>();
            foreach (string n in names)
            {
                var hit = _races.Values.Where(r => Race.NameKey(r.Name) == Race.NameKey(n)).Select(r => r.Id).ToList();
                if (hit.Count == 0) return [];
                ids.AddRange(hit);
            }
            return [.. ids.Distinct()];
        }

        /// <summary>Mesafe alanında tanımsız ad(lar) — atanamama nedeni için.</summary>
        private string MissingRaces(string raceName)
        {
            var names = ReaderLineSplit.RaceNames(raceName);
            var missing = names.Where(n => _races.Values.All(r => Race.NameKey(r.Name) != Race.NameKey(n))).ToList();
            return names.Count <= 1 ? $"\"{raceName}\" adlı mesafe yok" : $"mesafe listesinde ({raceName}) tanımsız mesafe: {string.Join(", ", missing)}";
        }

        private List<TimingPoint> Named(IEnumerable<int> raceIds, string point) =>
            [.. raceIds.SelectMany(id => _course.GetValueOrDefault(id) ?? []).Where(p => Same(p.Name, point)).DistinctBy(p => p.Id)];

        public bool Route(ReaderDataLine l, out TimingPoint? target, out string reason) => Route(l, null, out target, out reason, out _);

        // ---------------- Revizyon 23: nokta adı yazılmamış satırlar ----------------

        private static readonly System.Text.RegularExpressions.Regex TokenSplit = new(@"[^\p{L}\p{N}]+", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        internal static string[] Tokens(string text) => TokenSplit.Split(text).Where(t => t.Length > 0).ToArray();

        /// <summary>Nokta adının sözcükleri dosya adında ardışık olarak geçiyor mu (büyük / küçük harf duyarsız; "START-FINISH" → Start, Finish).</summary>
        internal static bool NameInStem(string[] stem, string pointName)
        {
            var name = Tokens(pointName);
            if (name.Length == 0) return false;
            for (int i = 0; i + name.Length <= stem.Length; i++)
            {
                bool ok = true;
                for (int j = 0; j < name.Length && ok; j++) ok = string.Equals(stem[i + j], name[j], StringComparison.OrdinalIgnoreCase);
                if (ok) return true;
            }
            return false;
        }

        /// <summary>
        /// Dosya adından mesafenin noktası: adında parkurdaki nokta adı / adları geçiyorsa. Start ve Finish adlarının ikisi birden geçiyorsa
        /// (ör. START-FINISH) ortak halıdır: okuma ana Finish noktasına yazılır ve yalnızca mesafe "ortak halı" (Shared) ise kabul edilir —
        /// start / finish ayrımını motor resmi start, geçiş sırası, ara nokta geçişleri ve Min Lap Time ile yapar.
        /// </summary>
        private TimingPoint? FromFileName(string[] stem, Race race, out string why)
        {
            why = "";
            var course = _course.GetValueOrDefault(race.Id) ?? [];
            var hits = course.Where(p => NameInStem(stem, p.Name)).DistinctBy(p => p.Id).ToList();
            if (hits.Count == 0) return null;
            bool hasStart = hits.Any(p => p.Kind == PointKind.Start), hasFinish = hits.Any(p => p.Kind == PointKind.Finish);
            if (hasStart && hasFinish)
            {
                if (race.Layout != StartFinishLayout.Shared)
                {
                    why = $"dosya adı ortak Start / Finish halısını gösteriyor ama {race.Name} \"ayrı lokasyon\" olarak tanımlı";
                    return null;
                }
                return hits.First(p => p.Kind == PointKind.Finish);
            }
            if (hits.Count == 1) return hits[0];
            why = $"dosya adında {race.Name} parkurunun birden fazla noktası geçiyor ({string.Join(", ", hits.Select(h => h.Name))})";
            return null;
        }

        private Dictionary<string, List<(DateTime T, TimingPoint P)>>? _labeled;

        /// <summary>Bir dosya işlendi: noktası bilinen okumalar dizini sonraki dosyalar için yeniden kurulur.</summary>
        public void FileImported() => _labeled = null;

        /// <summary>Noktası bilinen tüm ham chip okumaları (chip → zaman, nokta); kopya satır denetimi için bir kez kurulur.</summary>
        private Dictionary<string, List<(DateTime T, TimingPoint P)>> Labeled()
        {
            if (_labeled is not null) return _labeled;
            _labeled = new(StringComparer.Ordinal);
            var points = _rt.Engine.Points.ToDictionary(p => p.Id);
            foreach (var r in _rt.Readers.Select(x => x.Config))
            {
                if (!points.TryGetValue(r.PointId, out var point)) continue;
                _rt.Db.StreamRawLinesForReader(r.Id, line =>
                {
                    var p = IpicoLineParser.Parse(line);
                    if (p.Kind != RecordKind.TagRead || p.Tag is null || !p.LrcOk) return;
                    string tag = p.Tag.TagId.ToLowerInvariant();
                    if (!_labeled.TryGetValue(tag, out var list)) _labeled[tag] = list = [];
                    list.Add((p.Tag.ReaderTime, point));
                });
            }
            return _labeled;
        }

        /// <summary>
        /// Satır, başka bir dosyadaki noktası bilinen bir okumanın ham kopyası mı: aynı chip ve 1 sn içinde aynı reader zamanı, tek bir noktada.
        /// (Gerçek veride ör. ttyS0 / ttyS1 seri port kayıtları RemoteStations.txt'deki CP okumalarıyla birebir aynı anlardadır.)
        /// </summary>
        public TimingPoint? CopyOf(ParsedLine p)
        {
            if (p.Kind != RecordKind.TagRead || p.Tag is null) return null;
            if (!Labeled().TryGetValue(p.Tag.TagId.ToLowerInvariant(), out var list)) return null;
            var hits = list.Where(x => Math.Abs((x.T - p.Tag.ReaderTime).TotalSeconds) <= 1).Select(x => x.P).DistinctBy(x => x.Id).ToList();
            return hits.Count == 1 ? hits[0] : null;
        }

        /// <param name="fileStem">Kaynak dosyanın uzantısız adı; satırda nokta adı yoksa dosya adındaki nokta adları kullanılır.</param>
        /// <param name="copy">Satır, noktası bilinen bir okumanın ham kopyası (yeni geçiş değil; <paramref name="target"/> o nokta).</param>
        public bool Route(ReaderDataLine l, string? fileStem, out TimingPoint? target, out string reason, out bool copy)
        {
            target = null;
            reason = "";
            copy = false;
            var p = l.Line;
            if (l.PointName.Length == 0)
            {
                if (p.Kind == RecordKind.Unknown)
                {
                    reason = "hatalı / tanınmayan reader paketi" + (p.Note is { Length: > 0 } un ? $" ({un})" : "");
                    return false;
                }
                string[] stem = Tokens(fileStem ?? "");
                if (p.Kind == RecordKind.ReaderReport && stem.Length > 0)
                {
                    // Cihaz paketi (ab…): geçiş sayılmaz; dosya adındaki nokta tüm parkurlarda tek fiziksel noktaysa ham olarak orada saklanır.
                    var any = _races.Values.Select(r => FromVerifiedSource(fileStem, r) ?? FromFileName(stem, r, out _)).OfType<TimingPoint>().DistinctBy(x => x.Id).ToList();
                    if (any.Count == 1)
                    {
                        target = any[0];
                        return true;
                    }
                }
                if (p.Kind == RecordKind.TagRead && p.Tag is not null && stem.Length > 0)
                {
                    var who = _rt.Engine.FindByChip(p.Tag.TagId.ToLowerInvariant());
                    if (who is { RaceId: > 0 } && _races.TryGetValue(who.RaceId, out var ownRace))
                    {
                        // Revizyon 29: içerikle doğrulanmış adsız ortak halı kaynağı (ör. yerel reader'ın dönen kayıt dosyaları).
                        if (FromVerifiedSource(fileStem, ownRace) is { } vp)
                        {
                            target = vp;
                            return true;
                        }
                        if (FromFileName(stem, ownRace, out string why) is { } fp)
                        {
                            target = fp;
                            return true;
                        }
                        if (why.Length > 0)
                        {
                            reason = why;
                            return false;
                        }
                    }
                    else
                    {
                        // Bilinmeyen chip: sonuca girmez; dosya adındaki nokta tüm parkurlarda tek fiziksel noktaysa (ya da ortak halıda Finish) saklanır.
                        var any = _races.Values.Select(r => FromVerifiedSource(fileStem, r) ?? FromFileName(stem, r, out _)).OfType<TimingPoint>().DistinctBy(x => x.Id).ToList();
                        if (any.Count == 1)
                        {
                            target = any[0];
                            return true;
                        }
                    }
                }
                if (CopyOf(p) is { } original)
                {
                    target = original;
                    copy = true;
                    reason = $"\"{original.Name}\" noktasındaki okumanın ham kopyası (aynı chip, aynı zaman; başka dosyada noktasıyla kayıtlı)";
                    return false;
                }
                reason = "satırda ölçüm noktası adı yok, dosya adından da belirlenemedi";
                return false;
            }
            if (p.Kind == RecordKind.Unknown)
            {
                reason = "hatalı / tanınmayan reader paketi" + (p.Note is { Length: > 0 } n ? $" ({n})" : "");
                return false;
            }
            var scope = Scope(l.RaceName);
            if (l.RaceName is not null && scope.Count == 0)
            {
                reason = MissingRaces(l.RaceName);
                return false;
            }
            if (p.Kind == RecordKind.ReaderReport)
            {
                var any = Named(scope, l.PointName);
                if (any.Count == 0)
                {
                    reason = $"\"{l.PointName}\" hiçbir mesafenin parkurunda tanımlı değil (cihaz paketi)";
                    return false;
                }
                target = any.OrderBy(x => x.Id).First();
                return true;
            }
            if (p.Tag is null)
            {
                reason = "chip okuması çözülemedi";
                return false;
            }
            var athlete = _rt.Engine.FindByChip(p.Tag.TagId.ToLowerInvariant());
            if (athlete is { RaceId: > 0 } && _races.TryGetValue(athlete.RaceId, out var race))
            {
                if (!scope.Contains(race.Id))
                {
                    // Revizyon 29: satırdaki mesafe farklı ama adı geçen nokta, satırın mesafesinde de sporcunun kendi parkurunda da AYNI fiziksel
                    // nokta (ör. tüm mesafelerin ortak ana Finish'i): sporcu o halıdan geçmiştir, okuma o noktaya atanır. Aynı adlı ama ayrı noktalarda
                    // (Revizyon 16 bağımsız noktalar) atanmaz.
                    var labeled = Named(scope, l.PointName);
                    var mine = Named([race.Id], l.PointName);
                    if (labeled.Count == 1 && mine.Count == 1 && labeled[0].Id == mine[0].Id)
                    {
                        target = mine[0];
                        return true;
                    }
                    reason = $"satırdaki mesafe ({l.RaceName}) sporcunun mesafesi ({race.Name}) değil";
                    return false;
                }
                var own = Named([race.Id], l.PointName);
                if (own.Count == 1)
                {
                    target = own[0];
                    return true;
                }
                // Revizyon 31: sporcu kendi mesafesinin Finish'i olmayan bir Finish ölçüm noktasında okunmuş (yanlış Finish). Ad tüm
                // parkurlarda TEK fiziksel Finish noktasıysa okuma o noktada saklanır (gerçek fiziksel geçiş); motor bu sporcu için kullanmaz,
                // YBT Kontrol "Yanlış Finish" uyarısı verir. Ad belirsizse atanmaz.
                if (own.Count == 0 && Named(scope, l.PointName) is [{ Kind: PointKind.Finish } wrongFinish])
                {
                    target = wrongFinish;
                    return true;
                }
                reason = own.Count == 0
                    ? $"\"{l.PointName}\" sporcunun mesafesinin ({race.Name}) parkurunda tanımlı değil"
                    : $"\"{l.PointName}\" adında {race.Name} parkurunda birden fazla nokta var (belirsiz)";
                return false;
            }
            var candidates = Named(scope, l.PointName);
            if (candidates.Count == 1)
            {
                target = candidates[0];
                return true;
            }
            reason = candidates.Count == 0
                ? $"\"{l.PointName}\" hiçbir mesafenin parkurunda tanımlı değil"
                : $"chip bir sporcuya / mesafeye bağlı değil ve \"{l.PointName}\" birden fazla mesafede ayrı nokta (belirsiz)";
            return false;
        }
    }

    // =====================================================================================================================
    //  Otomatik klasör takibi
    // =====================================================================================================================

    private FileSystemWatcher? _watcher;
    private Timer? _scanTimer;
    private Task _scanTask = Task.CompletedTask;
    private int _scanQueued;
    private volatile bool _folderStopping;

    /// <summary>ReaderData değişikliklerini izlemeye başlar (yarış açıkken kopyalanan dosyalar kendiliğinden işlenir).</summary>
    private void StartReaderDataWatch()
    {
        if (ReaderDataPath is not { } dir) return;
        Directory.CreateDirectory(dir);
        _scanTimer = new Timer(_ => QueueScan(), null, Timeout.Infinite, Timeout.Infinite);
        try
        {
            _watcher = new FileSystemWatcher(dir)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite,
                InternalBufferSize = 64 * 1024,
            };
            FileSystemEventHandler onChange = (_, e) =>
            {
                if (!IsOwnPath(e.FullPath)) RequestReaderDataScan(TimeSpan.FromSeconds(2.5));
            };
            _watcher.Created += onChange;
            _watcher.Changed += onChange;
            _watcher.Renamed += (_, e) => RequestReaderDataScan(TimeSpan.FromSeconds(2.5));
            _watcher.Error += (_, e) =>
            {
                _log.Warn("ReaderData klasör izleme hatası; tam tarama yapılacak.", e.GetException().Message);
                RequestReaderDataScan(TimeSpan.FromSeconds(1));
            };
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or PlatformNotSupportedException)
        {
            _log.Warn("ReaderData klasörü izlenemiyor; dosyalar düzenli taramayla işlenecek.", ex.Message);
        }
    }

    private bool IsOwnPath(string fullPath) =>
        _liveLog is { } log && log.IsOwn(Path.GetFileName(fullPath));

    /// <summary>Verilen süre sonra ReaderData taraması ister (arka arkaya gelen istekler birleştirilir).</summary>
    public void RequestReaderDataScan(TimeSpan delay)
    {
        if (_folderStopping || _scanTimer is null) return;
        try
        {
            _scanTimer.Change(delay, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // Beklenen: yarış kapanırken zamanlayıcı zaten bırakılmış; tarama gerekmez.
        }
    }

    private void QueueScan()
    {
        if (_folderStopping || ReadOnly) return;
        if (Interlocked.Exchange(ref _scanQueued, 1) == 1) return;
        lock (_scanChainGate)
        {
            _scanTask = _scanTask.ContinueWith(_ =>
            {
                Interlocked.Exchange(ref _scanQueued, 0);
                if (_folderStopping) return;
                try
                {
                    if (IsBulkUpdating)
                    {
                        RequestReaderDataScan(TimeSpan.FromSeconds(2));
                        return;
                    }
                    ScanReaderData();
                }
                catch (Exception ex)
                {
                    _log.Error("ReaderData otomatik taraması başarısız", ex);
                }
            }, TaskScheduler.Default);
        }
    }

    /// <summary>Kuyruktaki ReaderData taraması bitene kadar bekler (test ve tanılama için).</summary>
    public async Task WaitReaderDataIdleAsync(TimeSpan timeout)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            Task t;
            lock (_scanChainGate) t = _scanTask;
            await Task.WhenAny(t, Task.Delay(timeout - sw.Elapsed)).ConfigureAwait(false);
            if (Volatile.Read(ref _scanQueued) == 0 && t.IsCompleted) return;
            await Task.Delay(50).ConfigureAwait(false);
        }
    }

    // =====================================================================================================================
    //  Canlı reader kaydının ReaderData dosyasına yazılması
    // =====================================================================================================================

    private ReaderDataLog? _liveLog;

    /// <summary>
    /// Canlı reader satırlarını yarışın ReaderData klasörüne, nokta ve reader adına göre dinamik dosyalara ekler
    /// ("&lt;Nokta&gt;-FSLS-&lt;Reader&gt;-&lt;Bilgisayar&gt;.txt"; satır = özgün ham paket + ";Nokta"). Dosyalar yalnızca sona eklenir,
    /// üzerine yazılmaz; program kapanıp açılınca kaldığı yerden devam eder. Hata olursa veri akışı durmaz (ham kayıt veritabanındadır).
    /// </summary>
    private sealed class ReaderDataLog(string dir, string fallbackDir, AppLog log, Action<string> register) : IDisposable
    {
        private readonly Dictionary<string, StreamWriter> _writers = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);
        private readonly Lock _gate = new();
        private bool _primary = true;
        private int _errors;

        /// <summary>Yarış klasörü kullanılamazken yazılan geçici klasör (yarış arşivi dışında, yarış kimliğine göre).</summary>
        public string FallbackDir => fallbackDir;

        public static string Safe(string s)
        {
            string t = DataPaths.SafeFileName(s).Replace(' ', '_');
            return t.Length == 0 ? "_" : t;
        }

        public bool IsOwn(string fileName)
        {
            lock (_gate) return _names.Contains(fileName);
        }

        /// <summary>Yarış klasörü erişilebilir mi? Değişince açık dosyalar kapanır, sonraki satırlar uygun klasöre yazılır.</summary>
        public void SetPrimaryAvailable(bool available)
        {
            lock (_gate)
            {
                if (_primary == available) return;
                CloseWriters();
                _primary = available;
            }
        }

        public void Append(string pointName, string readerName, string raw)
        {
            string name = $"{Safe(pointName)}-FSLS-{Safe(readerName)}-{Safe(Environment.MachineName)}.txt";
            lock (_gate)
            {
                try
                {
                    if (!_writers.TryGetValue(name, out var w))
                    {
                        // ReaderData klasörü yoksa yeniden OLUŞTURULMAZ (yarış klasörü silinmiş / taşınmış olabilir): geçici klasöre yazılır.
                        bool primary = _primary && Directory.Exists(dir);
                        string target = primary ? dir : fallbackDir;
                        if (!primary)
                        {
                            Directory.CreateDirectory(fallbackDir);
                            if (_primary)
                            {
                                _primary = false;
                                log.Error($"ReaderData klasörü bulunamadı ({dir}); canlı ham kayıtlar geçici olarak {fallbackDir} klasörüne yazılıyor.");
                            }
                        }
                        else
                        {
                            _names.Add(name);
                            register(Path.Combine(RaceFolder.ReaderDataDir, name));
                        }
                        var fs = new FileStream(Path.Combine(target, name), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                        _writers[name] = w = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = false };
                    }
                    w.Write(raw);
                    w.Write(';');
                    w.WriteLine(pointName);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (Interlocked.Increment(ref _errors) <= 5) log.Error($"ReaderData canlı kaydı yazılamadı ({name}); ham veri veritabanında korunuyor.", ex);
                }
            }
        }

        public void Flush()
        {
            lock (_gate)
            {
                foreach (var w in _writers.Values)
                {
                    try
                    {
                        w.Flush();
                        ((FileStream)w.BaseStream).Flush(flushToDisk: true);
                    }
                    catch (Exception ex) when (ex is IOException or ObjectDisposedException)
                    {
                        if (Interlocked.Increment(ref _errors) <= 5) log.Error("ReaderData canlı kaydı diske yazılamadı.", ex);
                    }
                }
            }
        }

        /// <summary>
        /// Geçici klasördeki canlı kayıt dosyalarını hedef ReaderData klasörüne KOPYALAR ("…-gecici-&lt;zaman&gt;.txt"; programın kendi dosyası
        /// olarak kaydedilir, satırlar veritabanında zaten var). Geçici dosyalar silinmez. Kopyalanan dosya sayısını döner.
        /// </summary>
        public int CopyFallbackInto(string readerDataDir)
        {
            lock (_gate)
            {
                CloseWriters();
                if (!Directory.Exists(fallbackDir)) return 0;
                Directory.CreateDirectory(readerDataDir);
                int n = 0;
                foreach (string file in Directory.GetFiles(fallbackDir, "*.txt"))
                {
                    string name = $"{Path.GetFileNameWithoutExtension(file)}-gecici-{DateTime.Now:yyyyMMdd-HHmmss}.txt";
                    string dest = Path.Combine(readerDataDir, name);
                    if (File.Exists(dest)) continue;
                    _names.Add(name);
                    register(Path.Combine(RaceFolder.ReaderDataDir, name));
                    File.Copy(file, dest);
                    n++;
                }
                return n;
            }
        }

        private void CloseWriters()
        {
            foreach (var w in _writers.Values)
            {
                try
                {
                    w.Dispose();
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException)
                {
                    if (Interlocked.Increment(ref _errors) <= 5) log.Error("ReaderData canlı kaydı kapatılamadı.", ex);
                }
            }
            _writers.Clear();
        }

        public void Dispose()
        {
            Flush();
            lock (_gate) CloseWriters();
        }
    }
}
