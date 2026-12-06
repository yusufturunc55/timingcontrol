using System.Globalization;
using System.Text;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 29: veri işleme motorunun yarış üzerindeki sayaçları (yalnızca okunur; hiçbir şey değiştirmez).</summary>
public sealed record ProcessingCounters(int Athletes, int AthletesWithChip, long RawRecords, long TagReads, long ProcessedReads, long Duplicates,
    long Unassigned, int UnknownChips, long UnknownChipReads, int GunTimes, int MatTimes, int Finishers);

/// <summary>Revizyon 29: otomatik yeniden işlemenin (ya da kesinleştirilmiş yarışta önizlemesinin) sonucu.</summary>
/// <param name="FromVersion">Yarışın önceki işleme motoru sürümü (0 = hiç işlenmemiş / Revizyon 29 öncesi).</param>
/// <param name="Applied">Gerçekten yapılan düzeltmeler (her biri tek satır).</param>
/// <param name="Pending">Kesinleştirilmiş sonuç: hiçbir şey değiştirilmedi, onay bekleyen düzeltmeler.</param>
public sealed record ProcessingReport(int FromVersion, int ToVersion, string? BackupPath, ProcessingCounters Before, ProcessingCounters After,
    IReadOnlyList<string> Applied, IReadOnlyList<string> Notes, bool Pending, DateTime At)
{
    public int FixCount => Applied.Count;

    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine(Pending
            ? $"Veri işleme motoru {FromVersion} → {ToVersion}: sonuçlar KESİNLEŞTİRİLMİŞ — hiçbir şey değiştirilmedi, aşağıdaki düzeltmeler onay bekliyor."
            : $"Veri işleme motoru {FromVersion} → {ToVersion}: yarış yeni kurallarla yeniden işlendi ({At:dd.MM.yyyy HH:mm}).");
        if (BackupPath is not null) sb.AppendLine("Önce yedek alındı: " + BackupPath);
        foreach (string a in Applied) sb.AppendLine((Pending ? "• (bekliyor) " : "• ") + a);
        foreach (string n in Notes) sb.AppendLine("  – " + n);
        sb.AppendLine($"Chip bağlı sporcu {Before.AthletesWithChip:N0} → {After.AthletesWithChip:N0}; işlenen okuma {Before.ProcessedReads:N0} → {After.ProcessedReads:N0}; " +
                      $"atanamayan {Before.Unassigned:N0} → {After.Unassigned:N0}; Gun Time {Before.GunTimes:N0} → {After.GunTimes:N0}; " +
                      $"Mat Time {Before.MatTimes:N0} → {After.MatTimes:N0}; Finish {Before.Finishers:N0} → {After.Finishers:N0}.");
        return sb.ToString().TrimEnd();
    }
}

public sealed partial class EventRuntime
{
    /// <summary>
    /// Revizyon 29: veri işleme motorunun sürümü. Okuyucularda / eşleştirme kurallarında kalıcı bir düzeltme yapıldığında artırılır; yarış açılırken
    /// kayıtlı sürüm bundan küçükse yarış (önce yedek alınarak) yeni kurallarla bir kez yeniden işlenir. Mevcut YBT.db bunu engellemez.
    /// Revizyon 32 → 32: eski program yarışında parkuru hiç kaydedilmemiş mesafeler özgün EventData tanımına göre kaydedilir.
    /// </summary>
    public const int ProcessingVersion = 32;

    public const string ProcessingVersionKey = "processing_version";

    /// <summary>Son yeniden işlemenin metin raporu (Kontrol ekranı ve asistan için).</summary>
    public const string ProcessingReportKey = "processing_report";

    /// <summary>Bu açılışta yapılan yeniden işleme (yapılmadıysa null).</summary>
    public ProcessingReport? LastProcessing { get; private set; }

    /// <summary>Yarışın kayıtlı işleme motoru sürümü (Revizyon 29 öncesi = 0).</summary>
    public int StoredProcessingVersion =>
        int.TryParse(Db.GetSetting(ProcessingVersionKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;

    /// <summary>Eski program yarışı mı (EventData / ReaderData klasöründen aktarıldı).</summary>
    public bool IsLegacyRace => Db.GetSetting("legacy_imported_utc") is { Length: > 0 };

    // ---------------------------------------------------------------------------------------------------------------------
    //  Sayaçlar
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>Sayaçları hesaplar: ham okumalar bir kez taranır (yalnızca okur).</summary>
    public ProcessingCounters Counters()
    {
        var e = Engine;
        var athletes = e.Athletes.Where(a => !a.IsUnregistered || a.ChipId.Length > 0).ToList();
        var byChip = new Dictionary<string, Athlete>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in e.Athletes.Where(a => a.ChipId.Length > 0)) byChip.TryAdd(a.ChipId, a);
        var readerPoint = Readers.ToDictionary(r => r.Config.Id, r => r.Config.PointId);
        var courseOf = e.Races.ToDictionary(r => r.Id, r => e.GetCourseLayout(r.Id).Select(p => p.Id).ToHashSet());
        var sameReader = new HashSet<(int, string, long)>();
        var samePoint = new HashSet<(int, string, long)>();
        var unknownChips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long processed = 0, dups = 0, unknownReads = 0;
        long tagReads = Db.StreamTagReads((reader, tag, time) =>
        {
            int pid = readerPoint.GetValueOrDefault(reader);
            if (!sameReader.Add((reader, tag, time.Ticks)) || !samePoint.Add((pid, tag, time.Ticks)))
            {
                dups++;
                return;
            }
            if (!byChip.TryGetValue(tag, out var a))
            {
                unknownReads++;
                unknownChips.Add(tag);
                return;
            }
            if (a.RaceId > 0 && courseOf.TryGetValue(a.RaceId, out var course) && course.Contains(pid)) processed++;
        });
        int gun = 0, mat = 0, fin = 0;
        foreach (var a in e.Athletes)
        {
            if (e.GetResult(a.Id) is not { } r) continue;
            if (r.GunTime is not null) gun++;
            if (r.MatTime is not null) mat++;
            if (r.FinishTime is not null) fin++;
        }
        return new ProcessingCounters(athletes.Count(a => !a.IsUnregistered), athletes.Count(a => !a.IsUnregistered && a.ChipId.Length > 0), Db.RawCount, tagReads,
            processed, dups, Db.CountUnassigned(), unknownChips.Count, unknownReads, gun, mat, fin);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    //  Tag List (eski program TagMap)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Revizyon 29: eski programın TagMap'ini içerikle tanır (Num / Tag başlıklı ya da başlıksız "göğüs no, chip") ve ÇAKIŞMASIZ satırları bağlar
    /// (<see cref="BindLegacyTagList"/>). Tanınamazsa hiçbir chip bağlanmaz, nedeni notlara yazılır (tahmin yapılmaz).
    /// </summary>
    public TagListApprovalResult? BindLegacyTagMap(int fileId, List<string> notes)
    {
        var (_, detection) = TagListFormatDetector.ReadLegacy(Db.GetTagListContent(fileId));
        if (detection.Mapping is null)
        {
            notes.Add("TagMap.txt: " + detection.Problem);
            _log.Warn("TagMap.txt tanınmadı (chip bağlanmadı): " + detection.Problem);
            return null;
        }
        var result = BindLegacyTagList(fileId, detection.Mapping);
        string how = detection.Mapping.HasHeader ? "Num / Tag başlıklı" : "başlıksız (içerikle tanındı)";
        notes.Add($"TagMap.txt ({how}): {result.Linked:N0} chip sporcuya bağlandı." + (result.Partial
            ? $" Tag List'te sorun var ({string.Join("; ", result.Analysis.BlockingReasons)}): sorunlu {result.ConflictedBibs:N0} göğüs numarasına chip BAĞLANMADI (tahmin edilmez), " +
              "Kontrol ekranında listelenir."
            : ""));
        foreach (string n in result.Notes.Take(20)) notes.Add("TagMap.txt: " + n);
        return result;
    }

    /// <summary>Saklanan TagMap kaydı; yoksa yarış klasöründeki özgün TagMap.txt (Import\Eski program ya da kök) yarışa bağlanır.</summary>
    private int? LegacyTagMapFileId(List<string> notes)
    {
        var stored = Db.GetTagListFiles().LastOrDefault(f => string.Equals(f.FileName, RaceFolder.TagMapFile, StringComparison.OrdinalIgnoreCase))
                     ?? Db.GetTagListFiles().LastOrDefault();
        if (stored is not null) return stored.Id;
        if (RaceFolderPath is not { } folder) return null;
        foreach (string path in new[] { Path.Combine(folder, RaceFolder.ImportDir, "Eski program", RaceFolder.TagMapFile), Path.Combine(folder, RaceFolder.TagMapFile) })
        {
            if (!File.Exists(path)) continue;
            try
            {
                return AttachTagList(path).File.Id;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                notes.Add($"TagMap.txt okunamadı ({path}): {ex.Message}");
            }
        }
        return null;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    //  ReaderData durumu
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>Dosyanın son işlenişi: okunmayan (IPICO paketi olarak çözülemeyen) satır sayısı.</summary>
    public static int SkippedLines(ReaderFileRecord f) => Math.Max(0, f.Lines - f.Added - f.Duplicates - f.Unassigned);

    /// <summary>Her dosyanın son işlenişi (aynı içerikli kopyalar dahil).</summary>
    public IReadOnlyList<ReaderFileRecord> LatestReaderFiles() =>
        [.. Db.GetReaderFiles().GroupBy(f => f.RelPath, StringComparer.OrdinalIgnoreCase).Select(g => g.Last())];

    /// <summary>Klasörde olup hiç işlenmemiş ya da işlendikten sonra değişmiş ReaderData dosyaları (göreli yol). Yalnızca okur.</summary>
    public IReadOnlyList<string> UnprocessedReaderFiles()
    {
        if (RaceFolderPath is not { } folder || ReaderDataPath is not { } dir || !Directory.Exists(dir)) return [];
        var own = OwnReaderFiles();
        var state = Db.GetReaderFiles().Select(f => StateKey(f.RelPath, f.SizeBytes, f.WriteTicks)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        foreach (string path in EnumerateReaderDataFiles(dir))
        {
            string rel = RaceFolder.Relative(folder, path);
            if (own.Contains(rel)) continue;
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0 || state.Contains(StateKey(rel, info.Length, info.LastWriteTimeUtc.Ticks))) continue;
            list.Add(rel);
        }
        return list;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    //  Otomatik yeniden işleme
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Revizyon 29: yarışın kayıtlı işleme motoru sürümü güncelden eskiyse yarışı yeni kurallarla yeniden işler (açılışta bir kez).
    /// <list type="number">
    /// <item>Önce veritabanının yedeği (Backup klasörü) alınır.</item>
    /// <item>Eski program yarışında Tag List hiç onaylanmamışsa TagMap içerikle tanınıp çakışmasız satırlar bağlanır (chip bağlantıları tamamlanır).</item>
    /// <item>Eski program yarışında adsız kaynaklar (ör. yerel reader kayıtları) ortak Start / Finish halısı için içerikle doğrulanır.</item>
    /// <item>Hiç okunmamış ya da okunmayan satırı kalmış ReaderData dosyaları güncel okuyucuyla yeniden okunur (yalnızca yeni ham satırlar eklenir).</item>
    /// <item>Revizyon 32: eski program yarışında parkuru hiç kaydedilmemiş mesafe özgün EventData tanımına göre kaydedilir (kayıtlı parkura dokunulmaz).</item>
    /// <item>Atanamayan okumalar güncel kurallarla yeniden değerlendirilir; sonuçlar ve sayaçlar yeniden hesaplanır.</item>
    /// </list>
    /// Ham okumalar, elle düzeltmeler ve mevcut chip bağlantıları değişmez; geçiş uydurulmaz. Sonuçlar kesinleştirilmişse hiçbir şey değiştirilmez:
    /// yapılacaklar <see cref="ProcessingReport.Pending"/> olarak raporlanır ve <paramref name="approveFinal"/> ile (kullanıcı onayıyla) uygulanır.
    /// </summary>
    /// <param name="force">Sürüm güncel olsa da çalıştır (asistan / Kontrol ekranı "güvenli düzeltmeleri uygula").</param>
    public ProcessingReport? ReprocessIfNeeded(bool force = false, bool approveFinal = false, IProgress<int>? progress = null)
    {
        if (ReadOnly || DataClass != DataClass.Real) return null;
        int from = StoredProcessingVersion;
        if (from >= ProcessingVersion && !force) return null;
        bool hasData = IsLegacyRace || Db.RawCount > 0 || Db.CountUnassigned() > 0 || Db.GetReaderFiles().Count > 0;
        if (!hasData)
        {
            Db.SetSetting(ProcessingVersionKey, ProcessingVersion.ToString(CultureInfo.InvariantCulture));
            return null;
        }
        progress?.Report(0);
        var before = Counters();
        var notes = new List<string>();
        var plan = PlanRepairs(notes);
        if (ResultsFinal && !approveFinal)
        {
            // Kesinleştirilmiş sonuç: hiçbir şey değiştirilmez; sürüm yazılmaz (onaylanınca uygulanır).
            LastProcessing = new ProcessingReport(from, ProcessingVersion, null, before, before, plan, notes, Pending: plan.Count > 0, DateTime.Now);
            if (plan.Count > 0) _log.Warn($"Veri işleme motoru güncellemesi onay bekliyor (sonuçlar kesinleştirilmiş): \"{Name}\". {string.Join(" | ", plan)}");
            else Db.SetSetting(ProcessingVersionKey, ProcessingVersion.ToString(CultureInfo.InvariantCulture));
            return LastProcessing;
        }
        if (plan.Count == 0 && !force)
        {
            Db.SetSetting(ProcessingVersionKey, ProcessingVersion.ToString(CultureInfo.InvariantCulture));
            return null;
        }

        string? backup = RaceFolderPath is { } folder ? Backup(Path.Combine(folder, RaceFolder.BackupDir), int.MaxValue) : null;
        _log.Warn($"YARIŞ YENİ KURALLARLA YENİDEN İŞLENİYOR (işleme motoru {from} → {ProcessingVersion}): \"{Name}\". Yedek: {backup ?? "—"}. " +
                  "Ham okumalar, elle düzeltmeler ve mevcut chip bağlantıları korunur.");
        var applied = new List<string>();
        progress?.Report(5);

        // 0) Revizyon 32: eski program yarışında parkuru hiç kaydedilmemiş mesafe özgün EventData tanımına göre (her mesafe bağımsız).
        if (IsLegacyRace) applied.AddRange(RepairLegacyCourses());

        // 1) Chip bağlantıları (yalnızca eski program yarışı; Tag List hiç onaylanmamışsa)
        if (IsLegacyRace && !HasApprovedTagList && LegacyTagMapFileId(notes) is int fileId)
        {
            var r = BindLegacyTagMap(fileId, notes);
            if (r is { Linked: > 0 }) applied.Add($"TagMap'ten {r.Linked:N0} chip sporcuya bağlandı" + (r.Partial ? $" ({r.ConflictedBibs:N0} sorunlu göğüs numarası bağlanmadı)" : "") + ".");
        }
        progress?.Report(25);

        // 2) Adsız kaynakların içerikle doğrulanması (eski program yarışı)
        var files = ReaderDataPath is { } rd && Directory.Exists(rd) ? EnumerateReaderDataFiles(rd).ToList() : [];
        if (IsLegacyRace && files.Count > 0)
        {
            var sharedBefore = VerifiedSharedSources().Count;
            var shared = DetectSharedStartFinish(files, notes);
            int newSources = VerifiedSharedSources().Count - sharedBefore;
            if (shared.Count > 0 || newSources > 0)
            {
                applied.Add($"Ortak Start / Finish halısı içerikle doğrulandı ({string.Join(", ", shared.DefaultIfEmpty("mevcut mesafeler"))}; doğrulanan adsız kaynak {newSources}).");
            }
        }
        progress?.Report(40);

        // 3) Okunmamış / eksik okunmuş ve yeni ReaderData dosyaları
        var rescan = LatestReaderFiles().Where(f => SkippedLines(f) > 0 && f.Lines > 0).Select(f => f.RelPath).ToList();
        int unprocessed = UnprocessedReaderFiles().Count;
        ReaderDataScanResult? scan = null;
        if (RaceFolderPath is not null && (rescan.Count > 0 || unprocessed > 0))
        {
            if (rescan.Count > 0) Db.SetSetting(ReaderDataRescanKey, string.Join("\n", rescan.Union(RescanSet(), StringComparer.OrdinalIgnoreCase)));
            scan = ScanCoreWithProgress(allowWhenFinal: true, includeOwn: false, PercentReporter.Range(progress, 40, 80));
            if (scan is not null && (scan.Added > 0 || scan.Unassigned > 0 || scan.Files.Count > 0))
            {
                applied.Add($"ReaderData: {rescan.Count:N0} eksik okunmuş + {unprocessed:N0} işlenmemiş dosya güncel okuyucuyla okundu → yeni ham kayıt {scan.Added:N0}, " +
                            $"mükerrer {scan.Duplicates:N0}, atanamayan {scan.Unassigned:N0}.");
            }
        }
        progress?.Report(80);

        // 4) Atanamayan okumalar güncel kurallarla
        var outcome = ResolveUnassignedDetailed();
        if (outcome.Routed > 0 || outcome.Copies > 0)
        {
            applied.Add($"Atanamayan {outcome.Routed + outcome.Copies:N0} okuma güncel kurallarla yeniden değerlendirildi: {outcome.Routed:N0} noktasına atandı " +
                        $"(yeni ham kayıt {outcome.Added:N0}), {outcome.Copies:N0} ham kopya (mükerrer).");
        }
        RefreshReaderHistory();
        Rebuild();
        RecalculateNow();
        progress?.Report(95);

        var after = Counters();
        if (after.GunTimes != before.GunTimes || after.AthletesWithChip != before.AthletesWithChip)
        {
            applied.Add($"Sonuçlar yeniden hesaplandı: Gun Time {before.GunTimes:N0} → {after.GunTimes:N0}, Finish {before.Finishers:N0} → {after.Finishers:N0}.");
        }
        Db.SetSetting(ProcessingVersionKey, ProcessingVersion.ToString(CultureInfo.InvariantCulture));
        LastProcessing = new ProcessingReport(from, ProcessingVersion, backup is null || RaceFolderPath is null ? backup : RaceFolder.Relative(RaceFolderPath, backup),
            before, after, applied, notes, Pending: false, DateTime.Now);
        Db.SetSetting(ProcessingReportKey, LastProcessing.ToText());
        _log.Info("YARIŞ YENİDEN İŞLENDİ: " + LastProcessing.ToText().Replace(Environment.NewLine, " | "));
        if (RaceFolderPath is not null)
        {
            try
            {
                SyncRaceFiles(checkConsistency: false);
                WriteQuickExportSafe();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Error("Yeniden işleme sonrası yarış dosyaları yazılamadı (veritabanı güncel).", ex);
            }
        }
        StructureChanged?.Invoke();
        progress?.Report(100);
        return LastProcessing;
    }

    /// <summary>
    /// Yapılacak güvenli düzeltmeler — hiçbir şey değiştirmeden (önizleme): bağlanabilecek chip, yeniden okunacak dosya, güncel kurallarla atanabilecek okuma.
    /// </summary>
    public IReadOnlyList<string> PlanRepairs() => PlanRepairs([]);

    private List<string> PlanRepairs(List<string> notes)
    {
        var plan = new List<string>();
        if (IsLegacyRace)
        {
            foreach (var f in AuditLegacyCourses().Where(f => f.Repair is not null))
            {
                plan.Add($"{f.Race}: parkur hiç kaydedilmemiş (organizasyonun noktalarıyla kuruluyor: {string.Join(", ", f.Current)}); özgün EventData tanımına göre kaydedilecek: {string.Join(", ", f.Original)}.");
            }
        }
        if (IsLegacyRace && !HasApprovedTagList)
        {
            var stored = Db.GetTagListFiles().LastOrDefault();
            if (stored is not null)
            {
                var (data, det) = TagListFormatDetector.ReadLegacy(Db.GetTagListContent(stored.Id));
                if (det.Mapping is not null)
                {
                    var a = TagListAnalyzer.Analyze(data, det.Mapping);
                    int bindable = a.BibRows.Count(r => r.ChipId.Length > 0 && BibNumbers.IsValid(r.Bib));
                    plan.Add($"TagMap'ten çakışmasız {bindable:N0} chip bağlanacak" + (a.CanApprove ? "." : $" (bağlanmayacak sorunlu satırlar: {string.Join("; ", a.BlockingReasons)})."));
                }
                else notes.Add("TagMap.txt tanınmadı: " + det.Problem);
            }
            else if (RaceFolderPath is { } f && (File.Exists(Path.Combine(f, RaceFolder.TagMapFile)) || File.Exists(Path.Combine(f, RaceFolder.ImportDir, "Eski program", RaceFolder.TagMapFile))))
            {
                plan.Add("TagMap.txt yarışa bağlanıp çakışmasız chipler bağlanacak.");
            }
        }
        int rescan = LatestReaderFiles().Count(f => SkippedLines(f) > 0 && f.Lines > 0);
        int unprocessed = UnprocessedReaderFiles().Count;
        if (rescan + unprocessed > 0) plan.Add($"ReaderData: {rescan:N0} eksik okunmuş + {unprocessed:N0} işlenmemiş dosya güncel okuyucuyla okunacak.");
        int routable = RoutableUnassigned();
        if (routable > 0) plan.Add($"Atanamayan {routable:N0} okuma güncel kurallarla noktasına atanabilecek.");
        if (IsLegacyRace && plan.Count > 0) plan.Add("Ortak Start / Finish halısı için adsız kaynaklar içerikle doğrulanacak.");
        return plan;
    }

    /// <summary>Atanamayan okumalardan güncel kurallarla bir noktaya atanabilecek olanların sayısı (hiçbir şey yazmaz).</summary>
    public int RoutableUnassigned() => UnassignedSummary().Routable;

    /// <summary>
    /// Atanamayan (açık) okumaların GÜNCEL kurallarla değerlendirmesi (hiçbir şey yazmaz): atanabilecek sayısı ve atanamayanların güncel nedenleri
    /// (neden → sayı, örnek kaynak dosya). Chip okuması olmayan satırlarda (elle kayıt, hatalı paket) kayıtlı neden kullanılır.
    /// </summary>
    public (int Routable, IReadOnlyList<(string Reason, int Count, string Example)> Reasons) UnassignedSummary()
    {
        var open = Db.GetUnassigned();
        if (open.Count == 0) return (0, []);
        var ctx = new RouteContext(this);
        int n = 0;
        var reasons = new Dictionary<string, (int Count, string Example)>(StringComparer.Ordinal);
        foreach (var u in open)
        {
            var p = IpicoLineParser.Parse(u.RawLine);
            string why = u.Reason;
            if (p.Kind == RecordKind.TagRead && p.Tag is not null)
            {
                if (ctx.Route(new ReaderDataLine(p, u.PointName, u.RaceName.Length > 0 ? u.RaceName : null), Path.GetFileNameWithoutExtension(u.Source), out var t, out string r, out bool copy) && t is not null)
                {
                    n++;
                    continue;
                }
                if (r.Length > 0) why = r;
                if (copy) why = "ham kopya (mükerrer): " + why;
            }
            var cur = reasons.GetValueOrDefault(why);
            reasons[why] = (cur.Count + 1, cur.Example ?? Path.GetFileName(u.Source));
        }
        return (n, [.. reasons.OrderByDescending(kv => kv.Value.Count).Select(kv => (kv.Key, kv.Value.Count, kv.Value.Example ?? ""))]);
    }
}
