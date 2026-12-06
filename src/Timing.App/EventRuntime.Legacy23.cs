using System.Globalization;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>
/// Revizyon 23: daha önce (0.8.2 ve öncesi) dönüştürülmüş eski yarışın yeni kurallarla yeniden işlenmesinin özeti.
/// </summary>
/// <param name="BackupPath">Yeniden işlemeden önce alınan veritabanı yedeği (silinmez).</param>
public sealed record LegacyUpgradeReport(string BackupPath, long UnassignedBefore, long UnassignedAfter, long RawBefore, long RawAfter, int Resolved,
    IReadOnlyList<string> Notes, ReaderDataScanResult? Rescan)
{
    /// <summary>Ham kopya çıkan (mükerrer sayılıp çözülen) atanamayan okuma.</summary>
    public int Copies { get; init; }

    /// <summary>Noktasına atanan okumalardan yeni eklenen ham kayıt (geri kalanı zaten kayıtlıydı).</summary>
    public int Added { get; init; }

    public int Athletes { get; init; }

    public int Chips { get; init; }

    /// <summary>ReaderData dosyalarındaki toplam satır (her dosyanın son işlenişi; aynı içerikli kopyalar hariç).</summary>
    public long FileLines { get; init; }
}

public sealed partial class EventRuntime
{
    /// <summary>Revizyon 23 kuralları bu yarışa uygulandı ("1"): eski yarış yeniden işleme bir kez yapılır.</summary>
    public const string LegacyR23Key = "legacy_r23";

    /// <summary>Kökteki özgün eski program dosyaları (ad, satır başına bir): YBT bunların üzerine yazmaz.</summary>
    public const string LegacyOriginalFilesKey = "legacy_original_files";

    private static readonly string[] LegacyRootFiles =
        [RaceFolder.EventDataFile, RaceFolder.EventSettingsFile, RaceFolder.ContestantsFile, RaceFolder.TagMapFile, RaceFolder.QuickExportFile];

    /// <summary>Son açılışta yapılan eski yarış yeniden işlemesi (yapılmadıysa null).</summary>
    public LegacyUpgradeReport? LastLegacyUpgrade { get; private set; }

    /// <summary>
    /// Eski programın "Unused" grubu: gerçek yarış mesafesi değildir (eski programda mesafesi olmayan kayıtların tutulduğu grup).
    /// Mesafe olarak oluşturulmaz; bu gruptaki sporcular silinmez, "mesafesi atanmamış" olarak aktarılır.
    /// </summary>
    internal static bool IsUnusedGroup(string name) => string.Equals(name.Trim(), "Unused", StringComparison.OrdinalIgnoreCase);

    /// <summary>YBT'nin üzerine yazmayacağı kök dosyalar (özgün eski program dosyaları).</summary>
    private HashSet<string> LegacyOriginalFiles() =>
        new((Db.GetSetting(LegacyOriginalFilesKey) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);

    /// <summary>Klasörün kökündeki özgün eski program dosyalarını korumaya alır (Import\Eski program'da kopyası olanlar).</summary>
    private void MarkLegacyOriginals(string folder)
    {
        string import = Path.Combine(folder, RaceFolder.ImportDir, "Eski program");
        var names = LegacyRootFiles.Where(n => File.Exists(Path.Combine(import, n))).ToList();
        if (names.Count > 0) Db.SetSetting(LegacyOriginalFilesKey, string.Join("\n", names));
    }

    /// <summary>
    /// 0.8.2'nin yerinde dönüştürmede veritabanından yeniden yazdığı kök dosyaları Import\Eski program'daki özgün kopyalarından geri koyar.
    /// YBT'nin yazdığı hali silinmez, Backup\Onceki-Dosyalar klasörüne kopyalanır. Dönen: geri konan dosya adları.
    /// </summary>
    private List<string> RestoreLegacyOriginals(string folder)
    {
        var restored = new List<string>();
        string import = Path.Combine(folder, RaceFolder.ImportDir, "Eski program");
        foreach (string name in LegacyRootFiles)
        {
            string original = Path.Combine(import, name), root = Path.Combine(folder, name);
            if (!File.Exists(original)) continue;
            byte[] want = File.ReadAllBytes(original);
            if (File.Exists(root))
            {
                byte[] have = File.ReadAllBytes(root);
                if (have.AsSpan().SequenceEqual(want)) continue;
                string keep = Path.Combine(folder, RaceFolder.BackupDir, "Onceki-Dosyalar",
                    $"{Path.GetFileNameWithoutExtension(name)}-YBT-{DateTime.Now:yyyyMMdd-HHmmss}{Path.GetExtension(name)}");
                Directory.CreateDirectory(Path.GetDirectoryName(keep)!);
                if (!File.Exists(keep)) File.WriteAllBytes(keep, have);
            }
            File.WriteAllBytes(root, want); // bayt bayt özgün içerik (kodlama dahil)
            File.SetLastWriteTimeUtc(root, File.GetLastWriteTimeUtc(original));
            restored.Add(name);
        }
        return restored;
    }

    /// <summary>Revizyon 29: içerikle ortak Start / Finish halısı doğrulanmış adsız kaynaklar ("mesafe id|kaynak anahtarı" satırları).</summary>
    public const string VerifiedSharedSourcesKey = "verified_shared_sources";

    internal HashSet<(int RaceId, string Key)> VerifiedSharedSources()
    {
        var set = new HashSet<(int, string)>();
        foreach (string line in (Db.GetSetting(VerifiedSharedSourcesKey) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int bar = line.IndexOf('|');
            if (bar > 0 && int.TryParse(line[..bar], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) set.Add((id, line[(bar + 1)..]));
        }
        return set;
    }

    private void AddVerifiedSharedSource(int raceId, string key)
    {
        var set = VerifiedSharedSources();
        if (!set.Add((raceId, key))) return;
        Db.SetSetting(VerifiedSharedSourcesKey, string.Join("\n", set.OrderBy(x => x.RaceId).ThenBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => x.RaceId.ToString(CultureInfo.InvariantCulture) + "|" + x.Key)));
    }

    /// <summary>
    /// Revizyon 23 / 29: Start ve Finish'in ortak halı (aynı fiziksel nokta) olduğunu İÇERİKLE doğrular. Aday kaynaklar:
    /// <list type="bullet">
    /// <item>adında iki noktanın adı da geçen ham dosya (ör. START-FINISH.txt);</item>
    /// <item>Revizyon 29: ADSIZ kaynak — satırlarında nokta adı olmayan ve adında hiçbir parkur noktası geçmeyen dosyalar (ör. yerel reader'ın
    /// "Reader 172.29.7.21 100.txt" dönen kayıtları); sıra numarası atılmış ad (<see cref="RouteContext.SourceKey"/>) aynı olan dosyalar tek kaynaktır.</item>
    /// </list>
    /// Koşullar: mesafenin parkurunda Start ve Finish var, resmi start verilmiş ve kaynakta mesafenin okunan sporcularının en az yarısını AYNI IPICO
    /// reader hem resmi starttan sonraki 1 saat içinde hem en az 5 dk sonra okumuş. Doğrulanırsa mesafe "ortak halı" yapılır (Min Lap Time kaynakta yoksa
    /// uydurulmaz), adsız kaynak doğrulanmış kaynak olarak kaydedilir; doğrulanamazsa hiçbir şey değişmez, okumalar atanamayan kalır ve raporlanır.
    /// </summary>
    private List<string> DetectSharedStartFinish(IReadOnlyList<string> files, List<string> notes)
    {
        var changed = new List<string>();
        var allCourse = Engine.Races.SelectMany(r => GetCourse(r.Id).Points.Select(e => e.Point)).DistinctBy(p => p.Id).ToList();
        // Adsız kaynak grupları (içerik: hiçbir satırda nokta adı yok; ad: hiçbir parkur noktası geçmiyor)
        var unnamed = files.Where(f =>
            {
                var stem = RouteContext.Tokens(Path.GetFileNameWithoutExtension(f));
                return allCourse.All(p => !RouteContext.NameInStem(stem, p.Name)) && UnnamedTagSource(f);
            })
            .GroupBy(f => (Path.GetDirectoryName(f) ?? "", RouteContext.SourceKey(Path.GetFileNameWithoutExtension(f))))
            .Select(g => (Key: (string?)g.Key.Item2, Files: g.ToList()))
            .ToList();
        var verified = VerifiedSharedSources();
        // Adsız kaynak varsa: nokta adı yazılı okumalar (chip → zaman, nokta) — start / finish sırasını ara nokta geçişlerine göre doğrulamak için.
        var namedReads = unnamed.Count > 0 ? NamedReads(files) : null;
        foreach (var race in Engine.Races.ToList())
        {
            if (race.GunTime is not DateTime gun) continue;
            var course = GetCourse(race.Id).Points.Select(e => e.Point).ToList();
            var start = course.FirstOrDefault(p => p.Kind == PointKind.Start);
            var finish = course.LastOrDefault(p => p.Kind == PointKind.Finish); // Revizyon 31: mesafenin kendi Finish'i
            if (start is null || finish is null) continue;
            var groups = new List<(string? Key, List<string> Files)>();
            if (race.Layout != StartFinishLayout.Shared)
            {
                var named = files.Where(f =>
                {
                    var stem = RouteContext.Tokens(Path.GetFileNameWithoutExtension(f));
                    return RouteContext.NameInStem(stem, start.Name) && RouteContext.NameInStem(stem, finish.Name);
                }).ToList();
                if (named.Count > 0) groups.Add((null, named));
            }
            groups.AddRange(unnamed.Where(u => !verified.Contains((race.Id, u.Key!))));
            foreach (var (key, candidates) in groups)
            {
                var (both, readAthletes) = key is null ? SharedEvidence(candidates, race, gun) : UnnamedSharedEvidence(candidates, race, gun, course, namedReads!);
                if (readAthletes == 0) continue; // bu kaynakta mesafenin sporcusu yok: bu mesafe için kanıt değil
                string fileNames = candidates.Count <= 3 ? string.Join(", ", candidates.Select(Path.GetFileName)) : $"{key} ({candidates.Count:N0} dosya)";
                if (both > 0 && both * 2 >= readAthletes)
                {
                    if (race.Layout != StartFinishLayout.Shared)
                    {
                        SaveRaceCore(Engine.Races.First(r => r.Id == race.Id) with { Layout = StartFinishLayout.Shared }, requireMinLapForShared: false);
                        changed.Add(race.Name);
                    }
                    if (key is not null) AddVerifiedSharedSource(race.Id, key);
                    string text = $"{race.Name}: {fileNames} kaynağında aynı reader sporcuların {both:N0} / {readAthletes:N0}'ini hem resmi starttan sonraki 1 saat " +
                                  "içinde hem en az 5 dk sonra okudu → Start ve Finish ortak halı (aynı nokta) olarak doğrulandı; okumalar Finish noktasına yazılır. " +
                                  (race.MinLapSeconds > 0 ? "" : "Min Lap Time kaynak dosyalarda yok, uydurulmadı; ") +
                                  "start / finish ayrımı resmi start, geçiş sırası ve ara nokta geçişleriyle yapılır (starttan önceki okumalar sayılmaz).";
                    notes.Add(text);
                    _log.Info("Ham veri: " + text);
                }
                else
                {
                    string text = key is null
                        ? $"{race.Name}: {fileNames} adı ortak Start / Finish halısını gösteriyor ama içerik bunu doğrulamadı ({both:N0} / {readAthletes:N0} sporcu); " +
                          "mesafe değiştirilmedi, bu dosyanın noktası belirlenemeyen okumaları atanamayan olarak saklanır."
                        : $"{race.Name}: {fileNames} kaynağında nokta adı yok ve içerik ortak Start / Finish halısını doğrulamadı ({both:N0} / {readAthletes:N0} sporcu); " +
                          "okumalar atanamayan olarak saklanır (nokta tahmin edilmez).";
                    notes.Add(text);
                    _log.Warn("Ham veri: " + text);
                }
            }
        }
        return changed;
    }

    /// <summary>Dosyada IPICO chip okuması var ve hiçbir satır nokta adı taşımıyor (adsız kaynak).</summary>
    private static bool UnnamedTagSource(string file)
    {
        bool tag = false;
        try
        {
            foreach (string line in LegacyRaceFolder.ReadLines(file))
            {
                var l = ReaderDataLine.Parse(line);
                if (l is null) continue;
                if (l.PointName.Length > 0) return false;
                if (l.Line.Kind == RecordKind.TagRead) tag = true;
            }
        }
        catch (IOException)
        {
            return false;
        }
        return tag;
    }

    /// <summary>Kaynakta (dosyalar) mesafenin okunan sporcuları ve aynı reader'ın start + ≥5 dk sonra okuduğu sporcu sayısı.</summary>
    /// <summary>Dosyalardaki nokta adı yazılı chip okumaları: chip → (reader zamanı, nokta adı). Yalnızca okur.</summary>
    private static Dictionary<string, List<(DateTime T, string Point)>> NamedReads(IReadOnlyList<string> files)
    {
        var map = new Dictionary<string, List<(DateTime, string)>>(StringComparer.Ordinal);
        foreach (string f in files)
        {
            IEnumerable<string> lines;
            try
            {
                lines = LegacyRaceFolder.ReadLines(f);
            }
            catch (IOException)
            {
                continue;
            }
            foreach (string line in lines)
            {
                var l = ReaderDataLine.Parse(line);
                if (l is null || l.PointName.Length == 0 || l.Line.Kind != RecordKind.TagRead || l.Line.Tag is null || !l.Line.LrcOk) continue;
                string tag = l.Line.Tag.TagId.ToLowerInvariant();
                if (!map.TryGetValue(tag, out var list)) map[tag] = list = [];
                list.Add((l.Line.Tag.ReaderTime, l.PointName));
            }
        }
        return map;
    }

    /// <summary>Adsız kaynakta resmi starttan sonra start sayılabilecek süre (ara nokta bilgisi olmayan mesafe için).</summary>
    private static readonly TimeSpan UnnamedStartWindow = TimeSpan.FromMinutes(20);

    /// <summary>
    /// Revizyon 29: ADSIZ kaynağın ortak Start / Finish halısı olduğuna dair içerik kanıtı (dosya adına bakılmaz). Kaynağın, başka dosyalarda
    /// noktasıyla kayıtlı okumaların ham kopyası olan okumaları (aynı chip ±1 sn) kanıt sayılmaz. Mesafenin ara noktalarında (TP) adlı okumalar
    /// varsa: aynı IPICO reader sporcuyu İLK TP geçişinden ÖNCE (resmi starttan sonra) ve SON TP geçişinden SONRA okumuş olmalı (yalnızca TP okuması
    /// olan sporcular sayılır). TP okuması hiç yoksa: resmi starttan sonraki 20 dk içinde ve en az 5 dk sonra okumuş olmalı.
    /// Böylece bir ara nokta reader'ının kayıtları ortak halı sanılmaz.
    /// </summary>
    private (int Both, int Read) UnnamedSharedEvidence(IReadOnlyList<string> candidates, Race race, DateTime gun, IReadOnlyList<TimingPoint> course,
        Dictionary<string, List<(DateTime T, string Point)>> named)
    {
        var tpNames = course.Where(p => p.Kind == PointKind.Checkpoint).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var raceChips = Engine.Athletes.Where(a => a.RaceId == race.Id && a.ChipId.Length > 0).Select(a => a.ChipId.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        bool raceHasTp = tpNames.Count > 0 && raceChips.Any(c => named.TryGetValue(c, out var l) && l.Any(x => tpNames.Contains(x.Point) && x.T >= gun));
        var seen = new Dictionary<string, Dictionary<int, List<DateTime>>>(StringComparer.Ordinal);
        foreach (string f in candidates)
        {
            foreach (string line in LegacyRaceFolder.ReadLines(f))
            {
                var l = ReaderDataLine.Parse(line);
                if (l is null || l.PointName.Length > 0) continue;
                var p = l.Line;
                if (p.Kind != RecordKind.TagRead || p.Tag is null || !p.LrcOk || p.Tag.ReaderTime < gun.AddSeconds(-2)) continue;
                string tag = p.Tag.TagId.ToLowerInvariant();
                if (!raceChips.Contains(tag)) continue;
                var t = p.Tag.ReaderTime;
                if (named.TryGetValue(tag, out var others) && others.Any(x => Math.Abs((x.T - t).TotalSeconds) <= 1)) continue; // başka noktanın ham kopyası
                if (!seen.TryGetValue(tag, out var byReader)) seen[tag] = byReader = [];
                if (!byReader.TryGetValue(p.Tag.ReaderId, out var times)) byReader[p.Tag.ReaderId] = times = [];
                times.Add(t);
            }
        }
        int both = 0, read = 0;
        foreach (var (tag, byReader) in seen)
        {
            if (raceHasTp)
            {
                var tps = named.TryGetValue(tag, out var l) ? l.Where(x => tpNames.Contains(x.Point) && x.T >= gun).Select(x => x.T).ToList() : [];
                if (tps.Count == 0) continue; // TP bilgisi olmayan sporcu kanıt değil
                read++;
                DateTime firstTp = tps.Min(), lastTp = tps.Max();
                if (byReader.Values.Any(ts => ts.Any(t => t < firstTp) && ts.Any(t => t > lastTp))) both++;
            }
            else
            {
                read++;
                if (byReader.Values.Any(ts => ts.Where(t => t <= gun + UnnamedStartWindow).Select(t => (DateTime?)t).Min() is DateTime first && ts.Any(t => t >= first.AddMinutes(5)))) both++;
            }
        }
        return (both, read);
    }

    private (int Both, int Read) SharedEvidence(IReadOnlyList<string> candidates, Race race, DateTime gun)
    {
        var seen = new Dictionary<string, Dictionary<int, List<DateTime>>>(StringComparer.Ordinal);
        foreach (string f in candidates)
        {
            foreach (string line in LegacyRaceFolder.ReadLines(f))
            {
                var l = ReaderDataLine.Parse(line);
                if (l is null || l.PointName.Length > 0) continue; // nokta adı yazılı satırlar zaten içerikten atanır
                var p = l.Line;
                if (p.Kind != RecordKind.TagRead || p.Tag is null || !p.LrcOk || p.Tag.ReaderTime < gun.AddSeconds(-2)) continue;
                string tag = p.Tag.TagId.ToLowerInvariant();
                if (Engine.FindByChip(tag) is not { } a || a.RaceId != race.Id) continue;
                if (!seen.TryGetValue(tag, out var byReader)) seen[tag] = byReader = [];
                if (!byReader.TryGetValue(p.Tag.ReaderId, out var times)) byReader[p.Tag.ReaderId] = times = [];
                times.Add(p.Tag.ReaderTime);
            }
        }
        int both = seen.Values.Count(byReader => byReader.Values.Any(times =>
            times.Where(t => t <= gun.AddHours(1)).Select(t => (DateTime?)t).Min() is DateTime first && times.Any(t => t >= first.AddMinutes(5))));
        return (both, seen.Count);
    }

    /// <summary>
    /// Revizyon 23: daha önce dönüştürülmüş eski yarışı (yarış açılırken, bir kez) yeni kurallarla yeniden işler. Önce veritabanının güvenli
    /// yedeği Backup klasörüne alınır. Sporcular, chip'ler, elle düzeltmeler ve mevcut geçerli geçişler korunur; ham kayıtlar silinmez / değişmez.
    /// Adımlar: özgün kök dosyaları geri koy ve koru, "Unused" mesafesindeki sporcuları mesafesiz yap (silinmez), ortak Start / Finish
    /// halısını doğrula, daha önce okunamayan dosyaları (ör. ManualTags) yeniden oku, atanamayan okumaları yeni kurallarla yeniden değerlendir.
    /// </summary>
    public LegacyUpgradeReport? UpgradeLegacyRaceIfNeeded()
    {
        if (ReadOnly || RaceFolderPath is not { } folder || !Directory.Exists(folder)) return null;
        if (Db.GetSetting("legacy_imported_utc") is not { Length: > 0 } || Db.GetSetting(LegacyR23Key) == "1") return null;
        var notes = new List<string>();
        long unassignedBefore = Db.CountUnassigned(), rawBefore = Db.RawCount;
        string backup = Backup(Path.Combine(folder, RaceFolder.BackupDir), int.MaxValue);
        _log.Warn($"ESKİ YARIŞ YENİDEN İŞLENİYOR (Revizyon 23): \"{Name}\". Önce yedek alındı: {backup}. Sporcular, chip'ler, elle düzeltmeler ve ham kayıtlar korunur.");
        notes.Add($"Yeniden işlemeden önce veritabanı yedeklendi: {RaceFolder.Relative(folder, backup)}");

        // 1) Özgün eski program dosyaları
        if (Db.GetSetting("legacy_converted_in_place") is { Length: > 0 })
        {
            var restored = RestoreLegacyOriginals(folder);
            MarkLegacyOriginals(folder);
            if (restored.Count > 0)
            {
                string text = $"Kökteki özgün eski program dosyaları geri kondu ({string.Join(", ", restored)}); YBT bunların üzerine artık yazmaz. " +
                              "YBT'nin yazdığı halleri Backup\\Onceki-Dosyalar klasöründe.";
                notes.Add(text);
                _log.Warn("Eski yarış: " + text);
            }
        }

        // 2) Kaynak dosya başına reader kaydı (yeni eklenen okumalar için; mevcut ham kayıtlar yerinde kalır)
        Db.SetSetting(LegacySourceReadersKey, "1");

        // 3) "Unused" grubu gerçek mesafe değil — sporcular silinmez, mesafesiz kalır
        foreach (var unused in Engine.Races.Where(r => IsUnusedGroup(r.Name)).ToList())
        {
            int moved = DeleteRace(unused.Id);
            string text = $"\"{unused.Name}\" eski programın kullanılmayan grubu; mesafe olarak kaldırıldı. {moved:N0} sporcu silinmedi, \"mesafesi atanmamış\" oldu (chip ve ham kayıtlar korundu).";
            notes.Add(text);
            _log.Warn("Eski yarış: " + text);
        }

        // 4) Ortak Start / Finish halısı
        var files = ReaderDataPath is { } rd && Directory.Exists(rd) ? EnumerateReaderDataFiles(rd).ToList() : [];
        DetectSharedStartFinish(files, notes);

        // 5) Daha önce "IPICO verisi yok" sayılıp okunmamış dosyalar (ör. ManualTags) yeniden okunur
        var unread = Db.GetReaderFiles().GroupBy(f => f.RelPath, StringComparer.OrdinalIgnoreCase).Select(g => g.Last())
            .Where(f => f.Lines > 0 && f.Added + f.Duplicates + f.Unknown + f.Unassigned == 0).Select(f => f.RelPath).ToList();
        ReaderDataScanResult? rescan = null;
        if (unread.Count > 0)
        {
            Db.SetSetting(ReaderDataRescanKey, string.Join("\n", unread));
            rescan = ScanReaderData(allowWhenFinal: true);
            notes.Add($"Daha önce okunmayan {unread.Count} dosya yeniden okundu: {string.Join(", ", unread.Select(Path.GetFileName))}.");
        }

        // 6) Atanamayan okumalar yeni kurallarla (dosya adındaki nokta, ortak halı, ham kopya)
        // (yeniden okunan dosya varsa taramanın sonunda da yeniden değerlendirme yapılmıştır; ikisi toplanır)
        var now = ResolveUnassignedDetailed();
        var outcome = new ResolveOutcome(now.Routed + (rescan?.ResolvedRouted ?? 0), now.Added + (rescan?.ResolvedAdded ?? 0), now.Copies + (rescan?.ResolvedCopies ?? 0));
        RefreshReaderHistory();
        int resolved = outcome.Routed;
        RecalculateNow();
        long unassignedAfter = Db.CountUnassigned(), rawAfter = Db.RawCount;
        Db.SetSetting(LegacyR23Key, "1");
        string summary = $"Atanamayan okuma {unassignedBefore:N0} → {unassignedAfter:N0}; noktasına atanan {resolved:N0} (yeni ham kayıt {outcome.Added:N0}); " +
                         $"ham kopya (mükerrer) {outcome.Copies:N0}; ham kayıt {rawBefore:N0} → {rawAfter:N0}.";
        notes.Add(summary);
        _log.Info($"ESKİ YARIŞ YENİDEN İŞLENDİ: \"{Name}\". {summary}");
        long fileLines = Db.GetReaderFiles().GroupBy(f => f.RelPath, StringComparer.OrdinalIgnoreCase).Select(g => g.Last()).Sum(f => (long)f.Lines);
        LastLegacyUpgrade = new LegacyUpgradeReport(backup, unassignedBefore, unassignedAfter, rawBefore, rawAfter, resolved, notes, rescan)
        {
            Copies = outcome.Copies, Added = outcome.Added, Athletes = Engine.Athletes.Count(a => !a.IsUnregistered),
            Chips = Engine.Athletes.Count(a => !a.IsUnregistered && a.ChipId.Length > 0), FileLines = fileLines,
        };
        StructureChanged?.Invoke();
        return LastLegacyUpgrade;
    }
}
