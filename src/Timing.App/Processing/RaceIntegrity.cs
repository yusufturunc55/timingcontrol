using System.Globalization;
using System.Text;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.App.Processing;

/// <summary>Bulgu düzeyi. <see cref="Fixed"/> = bu açılışta otomatik ve güvenli şekilde düzeltildi.</summary>
public enum IntegrityLevel
{
    Ok,
    Info,
    Warning,
    Problem,
    Fixed,
}

/// <summary>
/// Revizyon 29: bütünlük denetiminin tek bulgusu.
/// </summary>
/// <param name="Stage">İşleme zincirindeki aşama (1–18, <see cref="RaceIntegrity.Stages"/>).</param>
/// <param name="Source">Kaynak dosya / kayıt (yoksa boş).</param>
/// <param name="SafeFix">Güvenli otomatik düzeltmesi var (yeniden işleme: yedek alınır, ham kayıt silinmez, geçiş uydurulmaz).</param>
public sealed record IntegrityFinding(int Stage, IntegrityLevel Level, string Title, string Detail, string Source, bool SafeFix, IReadOnlyList<string> Examples)
{
    public string StageName => RaceIntegrity.StageName(Stage);
}

/// <summary>Revizyon 29: yarış bütünlük raporu (yalnızca okunarak üretilir).</summary>
public sealed record IntegrityReport(string RaceName, DateTime At, ProcessingCounters Counters, IReadOnlyList<IntegrityFinding> Findings,
    ProcessingReport? Processing, LegacyComparison? Comparison, TimeSpan Elapsed)
{
    public int Problems => Findings.Count(f => f.Level == IntegrityLevel.Problem);
    public int Warnings => Findings.Count(f => f.Level == IntegrityLevel.Warning);

    /// <summary>Bu açılışta otomatik düzeltilen hata (yeniden işlemede uygulanan düzeltme).</summary>
    public int AutoFixed => Processing is { Pending: false } p ? p.FixCount : 0;

    public bool HasSafeFix => Findings.Any(f => f.SafeFix && f.Level is IntegrityLevel.Problem or IntegrityLevel.Warning);

    /// <summary>Kullanıcıya gösterilmeli mi: çözülemeyen hata var, onay bekleyen düzeltme var ya da bu açılışta otomatik düzeltme yapıldı.</summary>
    public bool NeedsAttention => Problems > 0 || AutoFixed > 0 || Processing is { Pending: true };

    /// <summary>Aşamanın en kötü düzeyi (bulgu yoksa Ok).</summary>
    public IntegrityLevel StageLevel(int stage)
    {
        var levels = Findings.Where(f => f.Stage == stage).Select(f => f.Level).ToList();
        if (levels.Contains(IntegrityLevel.Problem)) return IntegrityLevel.Problem;
        if (levels.Contains(IntegrityLevel.Warning)) return IntegrityLevel.Warning;
        if (levels.Contains(IntegrityLevel.Fixed)) return IntegrityLevel.Fixed;
        return levels.Count > 0 ? IntegrityLevel.Info : IntegrityLevel.Ok;
    }

    public static string LevelText(IntegrityLevel l) => l switch
    {
        IntegrityLevel.Problem => "HATA",
        IntegrityLevel.Warning => "UYARI",
        IntegrityLevel.Fixed => "DÜZELTİLDİ",
        IntegrityLevel.Info => "BİLGİ",
        _ => "TAMAM",
    };

    /// <summary>Sayaç satırları (ekran ve rapor için aynı sırayla).</summary>
    public IReadOnlyList<(string Label, string Value)> CounterRows()
    {
        var c = Counters;
        return
        [
            ("Toplam sporcu", c.Athletes.ToString("N0", CultureInfo.CurrentCulture)),
            ("Eşleşen chip", c.AthletesWithChip.ToString("N0", CultureInfo.CurrentCulture)),
            ("Toplam ham kayıt", c.RawRecords.ToString("N0", CultureInfo.CurrentCulture)),
            ("Başarıyla işlenen kayıt", c.ProcessedReads.ToString("N0", CultureInfo.CurrentCulture)),
            ("Mükerrer kayıt", c.Duplicates.ToString("N0", CultureInfo.CurrentCulture)),
            ("Atanamayan kayıt", c.Unassigned.ToString("N0", CultureInfo.CurrentCulture)),
            ("Bilinmeyen chip", $"{c.UnknownChips:N0} ({c.UnknownChipReads:N0} okuma)"),
            ("Gun Time hesaplanan", c.GunTimes.ToString("N0", CultureInfo.CurrentCulture)),
            ("Mat Time hesaplanan", c.MatTimes.ToString("N0", CultureInfo.CurrentCulture)),
            ("Finish yapan", c.Finishers.ToString("N0", CultureInfo.CurrentCulture)),
            ("Otomatik düzeltilen hata", AutoFixed.ToString("N0", CultureInfo.CurrentCulture)),
            ("Çözülemeyen hata", Problems.ToString("N0", CultureInfo.CurrentCulture)),
        ];
    }

    /// <summary>Teknik rapor (dışa aktarılabilir metin). Sporcu adı yazılmaz.</summary>
    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"YBT KONTROL RAPORU — {RaceName}");
        sb.AppendLine($"Tarih: {At:dd.MM.yyyy HH:mm:ss} · İşleme motoru: {EventRuntime.ProcessingVersion} · Süre: {Elapsed.TotalSeconds:0.0} sn");
        sb.AppendLine($"Program: {ProgramVersion.Current.ReportTag}");
        sb.AppendLine(Problems == 0 ? "Sonuç: çözülemeyen hata yok." : $"Sonuç: {Problems} çözülemeyen hata, {Warnings} uyarı.");
        sb.AppendLine();
        foreach (var (label, value) in CounterRows()) sb.AppendLine($"{label,-26}: {value}");
        sb.AppendLine();
        sb.AppendLine("AŞAMALAR");
        for (int s = 1; s <= RaceIntegrity.Stages.Count; s++) sb.AppendLine($"{s,2}. {RaceIntegrity.StageName(s),-40} {LevelText(StageLevel(s))}");
        if (Processing is { } p)
        {
            sb.AppendLine();
            sb.AppendLine("YENİDEN İŞLEME");
            sb.AppendLine(p.ToText());
        }
        sb.AppendLine();
        sb.AppendLine("AYRINTILAR");
        foreach (var f in Findings.OrderByDescending(f => f.Level == IntegrityLevel.Problem).ThenBy(f => f.Stage))
        {
            sb.AppendLine($"[{LevelText(f.Level)}] Aşama {f.Stage} ({f.StageName}) — {f.Title}");
            sb.AppendLine("    " + f.Detail);
            if (f.Source.Length > 0) sb.AppendLine("    Kaynak: " + f.Source);
            if (f.SafeFix) sb.AppendLine("    Güvenli otomatik düzeltme: var (yedek alınır, ham kayıt silinmez, geçiş uydurulmaz).");
            foreach (string e in f.Examples.Take(10)) sb.AppendLine("    · " + e);
        }
        if (Comparison is { } c)
        {
            sb.AppendLine();
            sb.AppendLine("ESKİ SONUÇLARLA KARŞILAŞTIRMA (eski sonuçlar doğru kabul edilmez)");
            sb.AppendLine(c.ToText());
            foreach (string e in c.Examples.Concat(c.MoreExamples).Take(15)) sb.AppendLine("    · " + e);
        }
        return sb.ToString();
    }
}

/// <summary>
/// Revizyon 29: yarış bütünlük denetimi — her açılışta ve istenince çalışır, YALNIZCA OKUR (hiçbir veri değiştirilmez). İşleme zincirinin 18
/// aşamasını gerçek verilerle denetler, her bulguyu aşaması ve kaynak dosyasıyla raporlar. Tahmin teşhis olarak sunulmaz: bir bulgunun nedeni
/// verilerden doğrulanamıyorsa "olası" diye yazılmaz, yalnızca ölçülen durum yazılır.
/// </summary>
public static class RaceIntegrity
{
    public static readonly IReadOnlyList<string> Stages =
    [
        "Yarış klasörünün tanınması", "Tag List", "Sporcular", "Chip – göğüs no eşleştirmesi", "Mesafeler ve gruplar", "Resmi startlar",
        "Mesafe parkurları", "Reader / bilgisayar kaynakları", "Ham dosyaların okunması", "Zaman doğrulama", "Noktaların otomatik eşleştirilmesi",
        "Mükerrer kayıtlar", "Geçerli geçişler", "Gun / Mat / F.Lap", "Geçiş Süreleri", "Sıralama ve sayaçlar", "Kalıcı kayıt", "Bütünlük denetimi",
    ];

    public static string StageName(int stage) => stage >= 1 && stage <= Stages.Count ? Stages[stage - 1] : "?";

    public static IntegrityReport Run(EventRuntime rt)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var e = rt.Engine;
        var c = rt.Counters();
        var f = new List<IntegrityFinding>();
        void Add(int stage, IntegrityLevel level, string title, string detail, string source = "", bool fix = false, IReadOnlyList<string>? examples = null) =>
            f.Add(new IntegrityFinding(stage, level, title, detail, source, fix, examples ?? []));

        var races = e.Races.ToDictionary(r => r.Id);
        var registered = e.Athletes.Where(a => !a.IsUnregistered).ToList();
        var processing = rt.LastProcessing;

        // ---- Bu açılıştaki otomatik düzeltmeler
        if (processing is { Pending: false } done)
        {
            foreach (string a in done.Applied) Add(17, IntegrityLevel.Fixed, "Otomatik düzeltildi", a, done.BackupPath is null ? "" : "Yedek: " + done.BackupPath);
        }
        else if (processing is { Pending: true } wait)
        {
            Add(17, IntegrityLevel.Warning, "Sonuçlar kesinleştirilmiş: düzeltmeler onay bekliyor",
                "Yeni işleme kuralları kesinleştirilmiş sonuçlara kendiliğinden uygulanmadı. Önizleyip onaylarsanız (önce yedek alınır) uygulanır: " + string.Join(" ", wait.Applied),
                fix: true);
        }
        if (rt.StoredProcessingVersion < EventRuntime.ProcessingVersion && processing is not { Pending: true })
        {
            Add(17, IntegrityLevel.Warning, "Yeni işleme motoru bu yarışa uygulanmadı",
                $"Kayıtlı işleme motoru {rt.StoredProcessingVersion}, güncel {EventRuntime.ProcessingVersion}.", fix: true);
        }

        // ---- 1) Klasör
        if (rt.RaceFolderPath is { } folder)
        {
            var missing = RaceFolder.MissingParts(folder);
            if (missing.Count > 0) Add(1, IntegrityLevel.Warning, "Yarış klasöründe eksik bölüm", "Eksik: " + string.Join(", ", missing) + ". Veritabanı etkilenmez; klasör yeniden oluşturulmaz.", folder);
        }

        // ---- 2 / 4) Tag List ve chip eşleştirmesi
        var approvals = rt.Db.GetTagListApprovals();
        var tagFiles = rt.Db.GetTagListFiles();
        if (rt.IsLegacyRace && approvals.Count == 0)
        {
            if (tagFiles.Count > 0)
            {
                var (_, det) = TagListFormatDetector.ReadLegacy(rt.Db.GetTagListContent(tagFiles[^1].Id));
                if (det.Mapping is not null)
                    Add(2, IntegrityLevel.Problem, "Tag List bağlanmamış", "TagMap yarışa kayıtlı ve okunabiliyor ama chipler sporculara bağlanmamış; dereceler bu yüzden oluşmaz. " +
                        "Güvenli düzeltme çakışmasız satırları bağlar.", tagFiles[^1].FileName, fix: true);
                else
                    Add(2, IntegrityLevel.Problem, "Tag List tanınmadı", det.Problem + " Chipler bağlanamadı; dosya biçimi doğrulanmadan sütun tahmin edilmez.", tagFiles[^1].FileName);
            }
        }
        foreach (var a in approvals.Where(a => a.Summary.StartsWith(EventRuntime.PartialTagListPrefix, StringComparison.Ordinal)))
        {
            var conflicts = rt.Db.GetTagListEntries().Where(x => x.Conflict.Length > 0).Select(x => $"chip {x.ChipId}: {x.Conflict}").Take(20).ToList();
            Add(4, IntegrityLevel.Warning, "Tag List kısmi bağlandı (sorunlu satırlar bağlanmadı)",
                a.Summary[EventRuntime.PartialTagListPrefix.Length..] + ". Bu satırlardaki sporculara chip tahminle bağlanmaz; Tag List'i düzeltip yeniden yükleyin ya da chipi elle girin.",
                tagFiles.FirstOrDefault(t => t.Id == a.FileId)?.FileName ?? "", examples: conflicts);
        }
        var noChip = registered.Where(a => a.RaceId > 0 && a.ChipId.Length == 0).ToList();
        if (noChip.Count > 0)
        {
            bool none = c.AthletesWithChip == 0;
            Add(4, none && c.TagReads > 0 ? IntegrityLevel.Problem : IntegrityLevel.Warning, none ? "Hiçbir sporcuya chip bağlı değil" : "Chipi olmayan sporcu",
                $"{noChip.Count:N0} sporcunun chipi yok; bu sporcuların okumaları sonuca giremez.", examples: noChip.Take(10).Select(a => "No " + a.Bib).ToList());
        }
        var dupChips = e.Athletes.Where(a => a.ChipId.Length > 0).GroupBy(a => ChipIds.Key(a.ChipId)).Where(g => g.Count() > 1).ToList();
        if (dupChips.Count > 0)
        {
            Add(4, IntegrityLevel.Problem, "Aynı chip birden fazla sporcuda", $"{dupChips.Count:N0} chip birden fazla kayda bağlı; hangisinin doğru olduğu tahmin edilmez.",
                examples: dupChips.Take(10).Select(g => $"chip {g.Key}: No {string.Join(", ", g.Select(a => a.Bib))}").ToList());
        }
        if (c.UnknownChips > 0)
        {
            Add(4, c.UnknownChipReads * 2 > c.TagReads && c.TagReads > 100 ? IntegrityLevel.Problem : IntegrityLevel.Info, "Bilinmeyen chip okumaları",
                $"{c.UnknownChips:N0} chip ({c.UnknownChipReads:N0} okuma) hiçbir sporcuya bağlı değil. Ham kayıt saklanır; chip bağlanınca sonuca otomatik girer.");
        }

        // ---- 3 / 5) Sporcular, mesafeler
        if (registered.Count == 0 && c.TagReads > 0) Add(3, IntegrityLevel.Problem, "Sporcu yok", "Ham okuma var ama yarışta kayıtlı sporcu yok.");
        int noRace = registered.Count(a => a.RaceId <= 0);
        if (noRace > 0) Add(5, IntegrityLevel.Info, "Mesafesi atanmamış sporcu", $"{noRace:N0} sporcunun mesafesi yok (ör. eski programın \"Unused\" grubu); sonuçları hesaplanmaz.");

        // ---- Okumaların noktalara dağılımı (bir tarama; yalnızca okur)
        var readerPoint = rt.Readers.ToDictionary(r => r.Config.Id, r => r.Config.PointId);
        var byChip = new Dictionary<string, Athlete>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in e.Athletes.Where(a => a.ChipId.Length > 0)) byChip.TryAdd(a.ChipId, a);
        var layouts = e.Races.ToDictionary(r => r.Id, r => e.GetCourseLayout(r.Id));
        var finishOf = layouts.ToDictionary(kv => kv.Key, kv => kv.Value.LastOrDefault(p => p.Kind == PointKind.Finish)?.Id ?? -1); // Revizyon 31: mesafenin kendi Finish'i
        var finishPoints = e.Points.Where(p => p.Kind == PointKind.Finish).ToDictionary(p => p.Id, p => p.Name);
        var wrongFinish = new Dictionary<int, int>();
        long wrongFinishReads = 0;
        var startOf = layouts.ToDictionary(kv => kv.Key, kv => kv.Value.FirstOrDefault(p => p.Kind == PointKind.Start)?.Id ?? -1);
        var finishRead = new HashSet<int>();
        var lastFinish = new Dictionary<int, DateTime>();
        var startRead = new HashSet<int>();
        var readByRace = new Dictionary<int, int>();
        var pointReads = new Dictionary<int, long>();
        var offCourse = new HashSet<int>();
        long finishReads = 0, outOfWindow = 0;
        var guns = races.Values.Where(r => r.GunTime is not null).Select(r => r.GunTime!.Value).ToList();
        DateTime? lo = guns.Count > 0 ? guns.Min().AddHours(-12) : null, hi = guns.Count > 0 ? guns.Max().AddHours(36) : null;
        rt.Db.StreamTagReads((reader, tag, time) =>
        {
            int pid = readerPoint.GetValueOrDefault(reader);
            pointReads[pid] = pointReads.GetValueOrDefault(pid) + 1;
            if (lo is not null && (time < lo || time > hi)) outOfWindow++;
            if (!byChip.TryGetValue(tag, out var a) || a.RaceId <= 0 || !layouts.TryGetValue(a.RaceId, out var layout)) return;
            readByRace[a.RaceId] = readByRace.GetValueOrDefault(a.RaceId) + 1;
            if (layout.All(p => p.Id != pid))
            {
                offCourse.Add(a.Id);
                // Revizyon 31: başka mesafenin Finish noktasında okunan sporcu (yanlış Finish) — ham okuma korunur, sonuca girmez.
                if (finishPoints.Count > 1 && finishPoints.ContainsKey(pid))
                {
                    wrongFinish.TryAdd(a.Id, pid);
                    wrongFinishReads++;
                }
                return;
            }
            if (pid == finishOf[a.RaceId])
            {
                finishRead.Add(a.Id);
                if (!lastFinish.TryGetValue(a.Id, out var lf) || time > lf) lastFinish[a.Id] = time;
                finishReads++;
            }
            if (pid == startOf[a.RaceId]) startRead.Add(a.Id);
        });

        // ---- 6) Resmi startlar
        foreach (var r in races.Values.Where(r => r.GunTime is null && readByRace.GetValueOrDefault(r.Id) > 0))
        {
            Add(6, IntegrityLevel.Problem, "Resmi start yok", $"{r.Name}: sporcuların {readByRace[r.Id]:N0} okuması var ama resmi start (Gun) verilmemiş; Gun Time hesaplanamaz.", r.Name);
        }

        // ---- 7) Parkurlar
        foreach (var (id, layout) in layouts)
        {
            if (layout.All(p => p.Kind != PointKind.Finish)) Add(7, IntegrityLevel.Problem, "Parkurda Finish yok", $"{races[id].Name} parkurunda Finish noktası yok.", races[id].Name);
        }
        // Revizyon 32: eski program yarışında her mesafenin parkuru kendi özgün EventData tanımıyla (mesafeler bağımsız).
        string eventData = rt.LegacyEventDataPath() is { } ed && rt.RaceFolderPath is { } edRoot ? RaceFolder.Relative(edRoot, ed) : RaceFolder.EventDataFile;
        foreach (var lc in rt.AuditLegacyCourses())
        {
            string diff = (lc.Extra.Count > 0 ? $" Özgün tanımda olmayan: {string.Join(", ", lc.Extra)}." : "") + (lc.Missing.Count > 0 ? $" Parkurda olmayan: {string.Join(", ", lc.Missing)}." : "");
            if (lc.IsDefault)
            {
                Add(7, lc.Repair is null ? IntegrityLevel.Problem : IntegrityLevel.Warning, "Parkur özgün mesafe tanımından kurulmamış",
                    $"{lc.Race}: parkur hiç kaydedilmemiş, organizasyonun noktalarıyla kuruluyor ({string.Join(", ", lc.Current)}); özgün tanım: {string.Join(", ", lc.Original)}.{diff}" +
                    (lc.Problem is null ? " Güvenli düzeltme özgün tanıma göre kaydeder." : " " + lc.Problem), eventData, fix: lc.Repair is not null);
            }
            else
            {
                Add(7, IntegrityLevel.Info, "Parkur özgün mesafe tanımından farklı (düzenleme korunur)",
                    $"{lc.Race}: YBT parkuru {string.Join(", ", lc.Current)}; özgün tanım {string.Join(", ", lc.Original)}.{diff} Kayıtlı parkur kullanıcı düzenlemesi sayılır, değiştirilmez.", eventData);
            }
        }

        // ---- 8) Kaynaklar ve saat
        foreach (var s in rt.GetClockStatuses().Where(s => s.State == ClockState.Drift))
        {
            Add(10, IntegrityLevel.Warning, "Reader saat farkı", $"{s.ReaderName}: saat farkı ölçüldü ({s.Offset}). Zamanlar düzeltilmez (özgün reader zamanı korunur).", s.ReaderName);
        }
        foreach (var (id, layout) in layouts)
        {
            if (e.Athletes.All(a => a.RaceId != id || e.GetResult(a.Id)?.GunTime is null)) continue;
            foreach (var p in layout.Where(p => p.Kind == PointKind.Checkpoint && pointReads.GetValueOrDefault(p.Id) == 0))
            {
                Add(8, IntegrityLevel.Warning, "Veri gelmeyen nokta", $"{races[id].Name}: \"{p.Name}\" noktasında hiç okuma yok (finişerler var). Geçiş uydurulmaz.", p.Name);
            }
        }

        // ---- 9) Ham dosyalar
        if (rt.RaceFolderPath is { } rf)
        {
            var latest = rt.LatestReaderFiles();
            var unreadAll = latest.Where(x => x.Lines > 0 && x.Added + x.Duplicates + x.Unassigned == 0).ToList();
            // IPICO paketi hiç içermeyen dosyalar (ör. chip listeleri) ham geçiş verisi değildir: yorumlanmaz, uyarı olarak listelenir.
            var foreign = unreadAll.Where(x => !HasIpicoReads(Path.Combine(rf, x.RelPath))).ToList();
            var unread = unreadAll.Except(foreign).ToList();
            if (foreign.Count > 0)
            {
                Add(9, IntegrityLevel.Warning, "IPICO verisi olmayan dosya", $"{foreign.Count:N0} dosyada IPICO reader paketi yok (ör. chip listesi / not); ham geçiş verisi sayılmadı, yorumlanmadı.",
                    string.Join(", ", foreign.Take(5).Select(x => x.RelPath)), examples: foreign.Take(10).Select(x => $"{x.RelPath}: {x.Lines:N0} satır").ToList());
            }
            if (unread.Count > 0)
            {
                Add(9, IntegrityLevel.Problem, "Hiç okunamamış ReaderData dosyası",
                    $"{unread.Count:N0} dosyadaki {unread.Sum(x => (long)x.Lines):N0} satırın hiçbiri işlenemedi (satır biçimi tanınmadı).",
                    string.Join(", ", unread.Take(5).Select(x => x.RelPath)), fix: rt.StoredProcessingVersion < EventRuntime.ProcessingVersion,
                    examples: unread.Take(10).Select(x => $"{x.RelPath}: {x.Lines:N0} satır — {x.Note}").ToList());
            }
            var partial = latest.Where(x => x.Lines > 0 && x.Added + x.Duplicates + x.Unassigned > 0 && EventRuntime.SkippedLines(x) > 0).ToList();
            if (partial.Count > 0)
            {
                Add(9, IntegrityLevel.Info, "IPICO paketi olmayan satırlar",
                    $"{partial.Count:N0} dosyada toplam {partial.Sum(x => (long)EventRuntime.SkippedLines(x)):N0} satır IPICO paketi değil (başlık / açıklama / tanınmayan); yorumlanmadı.",
                    examples: partial.Take(10).Select(x => $"{x.RelPath}: {EventRuntime.SkippedLines(x):N0} / {x.Lines:N0} satır").ToList());
            }
            var pending = rt.UnprocessedReaderFiles();
            if (pending.Count > 0)
            {
                Add(9, IntegrityLevel.Warning, "İşlenmemiş ReaderData dosyası", $"{pending.Count:N0} dosya klasörde var ama henüz işlenmedi (yeni / değişmiş)" +
                    (rt.ResultsFinal ? "; sonuçlar kesinleştirildiği için onay bekliyor." : "."), string.Join(", ", pending.Take(5)), fix: true, examples: pending.Take(10).ToList());
            }
            var gone = latest.Where(x => !File.Exists(Path.Combine(rf, x.RelPath))).ToList();
            if (gone.Count > 0)
            {
                Add(17, IntegrityLevel.Warning, "Veritabanında kayıtlı dosya klasörde yok",
                    $"{gone.Count:N0} işlenmiş ReaderData dosyası artık klasörde değil. Ham okumaları veritabanında korunuyor.", examples: gone.Take(10).Select(x => x.RelPath).ToList());
            }
        }

        // ---- 10) Zaman doğrulama
        if (outOfWindow > 0)
        {
            Add(10, IntegrityLevel.Warning, "Yarış gününün dışında okuma", $"{outOfWindow:N0} okumanın reader zamanı resmi startların 12 saat öncesi / 36 saat sonrası dışında. " +
                "Zamanlar düzeltilmez; reader saati ya da dosya kontrol edilmeli.");
        }

        // ---- 11) Nokta eşleştirmesi
        if (c.Unassigned > 0)
        {
            var open = rt.Db.GetUnassigned();
            var (routable, current) = rt.UnassignedSummary(); // nedenler GÜNCEL kurallarla (kayıttaki eski neden metni değil)
            var reasons = current.Take(8).Select(r => $"{r.Count:N0} × {ReasonKey(r.Reason)} (ör. {r.Example})").ToList();
            Add(11, routable > 0 ? IntegrityLevel.Problem : IntegrityLevel.Warning, "Noktaya atanamayan okumalar",
                $"{c.Unassigned:N0} ham okuma bir noktaya güvenle atanamadı (silinmedi)." + (routable > 0 ? $" Bunlardan {routable:N0} tanesi güncel kurallarla atanabilir." : " Nokta tahmin edilmez."),
                string.Join(", ", open.Select(u => Path.GetFileName(u.Source)).Distinct(StringComparer.OrdinalIgnoreCase).Take(6)), fix: routable > 0, examples: reasons);
        }
        if (offCourse.Count > 0)
        {
            Add(11, IntegrityLevel.Warning, "Parkur dışı nokta okuması", $"{offCourse.Count:N0} sporcu kendi mesafesinin parkurunda olmayan bir noktada okundu (sonuca katılmaz).");
        }

        if (wrongFinish.Count > 0)
        {
            var bib = e.Athletes.ToDictionary(a => a.Id, a => (a.Bib, a.RaceId));
            Add(13, IntegrityLevel.Warning, "Yanlış Finish noktasında okunan sporcu",
                $"{wrongFinish.Count:N0} sporcu ({wrongFinishReads:N0} okuma) kendi mesafesine atanmamış bir Finish ölçüm noktasında okundu. Bu okumalar geçerli finish sayılmaz; " +
                "ham kayıt silinmez. Sporcunun mesafesi ya da mesafenin Finish seçimi kontrol edilmeli.",
                string.Join(", ", wrongFinish.Values.Distinct().Select(id => finishPoints[id])),
                examples: [.. wrongFinish.Take(12).Select(kv => $"#{bib[kv.Key].Bib} ({(races.TryGetValue(bib[kv.Key].RaceId, out var r) ? r.Name : "?")}) → \"{finishPoints[kv.Value]}\"")]);
        }

        // ---- 13) Revizyon 90: derece / geçiş doğrulaması — ORTAK kural (DegreeReview; YBT Asistan denetimi ve Parkur Takibi aynı). Otomatik DQ yok.
        {
            var review = DegreeReview.Run(rt);
            var invalid = review.Items.Where(i => i.Invalid).ToList();
            var suspect = review.Items.Where(i => !i.Invalid).ToList();
            static string Ex(DegreeReviewItem i) => $"#{i.Bib}: {i.Text}";
            if (invalid.Count > 0)
            {
                Add(13, IntegrityLevel.Problem, "Kesin geçersiz derece",
                    $"{invalid.Count:N0} sporcuda negatif / sıfır Gun ya da Mat Time veya START halısı FINISH'ten sonra. Bu dereceler Parkur Takibi'ne verilmez; ham kayıt silinmez.",
                    examples: [.. invalid.Take(12).Select(Ex)]);
            }
            if (suspect.Count > 0)
            {
                Add(13, IntegrityLevel.Warning, "İnceleme gereken derece / geçiş",
                    $"{suspect.Count:N0} sporcuda parkur sırasına ters geçiş ya da mesafenin kendi verisine göre olanaksız etap hızı var. Operatör incelemesi gerekir; " +
                    "sporcu otomatik DQ yapılmaz, resmi sonuç değişmez. Bu geçişler Parkur Takibi tahmininde kullanılmaz.",
                    examples: [.. suspect.Take(12).Select(Ex)]);
            }
            if (review.MetreSuspects.Count > 0)
            {
                Add(7, IntegrityLevel.Warning, "Kontrol noktası metresi şüpheli",
                    $"{review.MetreSuspects.Count:N0} etapta sporcuların çoğu olanaksız hızlı görünüyor (medyan hız mesafenin genel medyanının {CrossingValidity.MetreSuspectFactor:0.#} katından büyük). " +
                    "Noktanın parkur metresi yanlış olabilir (Mesafe Düzenle). Bu etaplar hız denetiminde kullanılmadı; sporculara uyarı yazılmadı.",
                    examples: [.. review.MetreSuspects.Select(x => $"{(races.TryGetValue(x.RaceId, out var rr) ? rr.Name : "?")}: {x.From} → {x.To}")]);
            }
            if (review.ContradictedFinishes.Count > 0)
            {
                Add(13, IntegrityLevel.Warning, "Finiş sayılmayan finish okuması",
                    $"{review.ContradictedFinishes.Count:N0} sporcu Finish okumasından sonra parkurda en az {RaceEngine.ContinuationEvidence} ara noktayı sırasıyla geçti (yarışa devam etti). " +
                    "Bu okumalar finiş sayılmadı; ham kayıt silinmedi.",
                    examples: [.. review.ContradictedFinishes.Take(12).Select(x => $"#{x.Bib}: {x.Reads} okuma")]);
            }
        }

        // ---- 12) Mükerrer
        if (c.Duplicates > 0) Add(12, IntegrityLevel.Info, "Mükerrer ham okuma", $"{c.Duplicates:N0} okuma aynı reader / aynı noktada birebir tekrar (silinmez; motor bir kez sayar).");

        // ---- 13 / 14) Geçerli geçişler, Gun / Mat
        var noGun = finishRead.Where(id => e.GetResult(id) is { GunTime: null } r && r.Status is not (AthleteStatus.Dsq or AthleteStatus.Dnf or AthleteStatus.Dns)).ToList();
        if (noGun.Count > 0)
        {
            var raceOf = e.Athletes.ToDictionary(a => a.Id, a => a.RaceId);
            // Neden ölçülerek sınıflandırılır (tahmin yazılmaz): resmi start yok / tüm Finish okumaları resmi starttan önce /
            // ortak halıda yalnızca start penceresinde okunmuş / diğer (motorun geçerli finish kuralını karşılamadı).
            string Cause(int id)
            {
                var race = races[raceOf[id]];
                if (race.GunTime is not DateTime g) return "resmi start yok";
                var lf = lastFinish[id];
                if (lf < g) return "tüm Finish okumaları resmi starttan önce";
                if (race.Layout == StartFinishLayout.Shared && lf <= g.AddMinutes(20)) return "ortak Start / Finish halısında yalnızca start anında okunmuş (finish geçişi yok)";
                return "Finish okuması var ama motorun geçerli finish kuralını karşılamadı (ayrıntı sporcu satırında)";
            }
            var causes = noGun.GroupBy(id => (Race: races[raceOf[id]].Name, Why: Cause(id))).OrderByDescending(g => g.Count())
                .Select(g => $"{g.Key.Race}: {g.Count():N0} sporcu — {g.Key.Why}").ToList();
            bool onlyStarts = noGun.All(id => Cause(id).StartsWith("ortak", StringComparison.Ordinal));
            Add(14, onlyStarts ? IntegrityLevel.Info : IntegrityLevel.Warning, "Finish noktasında okunup Gun Time'ı olmayan sporcu", $"{noGun.Count:N0} sporcu.", examples: causes);
        }
        var noMat = startRead.Where(id => finishRead.Contains(id) && e.GetResult(id) is { GunTime: not null, MatTime: null }).ToList();
        if (noMat.Count > 0) Add(14, IntegrityLevel.Warning, "Start ve Finish okuması olup Mat Time'ı olmayan sporcu", $"{noMat.Count:N0} sporcu (start okuması resmi starttan önce olabilir).");
        // Öz denetim: sporcu ve Finish okuması var ama hiç Gun Time yok = işleme zinciri hatası.
        if (c.Athletes > 0 && c.GunTimes == 0 && (finishReads > 0 || c.UnknownChipReads > 0 && c.TagReads > 0))
        {
            var diag = new List<string>();
            if (c.AthletesWithChip == 0) diag.Add("Hiçbir sporcuya chip bağlı değil (Aşama 4) — okumalar sporculara eşleşemiyor.");
            var gunless = races.Values.Where(r => r.GunTime is null).Select(r => r.Name).ToList();
            if (gunless.Count > 0) diag.Add("Resmi startı olmayan mesafe (Aşama 6): " + string.Join(", ", gunless));
            if (finishReads == 0 && c.TagReads > 0) diag.Add("Sporcuların Finish noktasında okuması yok (Aşama 11): Finish okumaları atanamamış ya da bilinmeyen chip olabilir.");
            if (c.Unassigned > 0) diag.Add($"{c.Unassigned:N0} okuma noktaya atanamadı (Aşama 11).");
            Add(14, IntegrityLevel.Problem, "KRİTİK: sporcu ve ham okuma var ama hiç derece yok",
                $"{c.Athletes:N0} sporcu, {c.TagReads:N0} chip okuması, sporcuların Finish okuması {finishReads:N0}; Gun Time hesaplanan 0.", examples: diag);
        }

        // ---- 16) Sıralama
        int unranked = e.Athletes.Count(a => e.GetResult(a.Id) is { GunTime: not null, OverallRank: null, Status: AthleteStatus.Finished });
        if (unranked > 0) Add(16, IntegrityLevel.Warning, "Sırası hesaplanmamış finişer", $"{unranked:N0} finişerin sırası yok.");

        // ---- 18) Eski sonuçlarla karşılaştırma
        LegacyComparison? cmp = null;
        try
        {
            cmp = rt.CompareWithLegacyFile();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            Add(18, IntegrityLevel.Info, "Eski sonuç listesi okunamadı", ex.Message);
        }
        if (cmp is { } k)
        {
            bool diff = k.GunDifferent > 0 || k.MissingHere > 0 || k.StatusDifferent > 0 || k.SplitCompared > k.SplitSame;
            Add(18, diff ? IntegrityLevel.Info : IntegrityLevel.Ok, "Eski program sonuçlarıyla karşılaştırma", k.ToText() + " Eski sonuçlar doğru kabul edilmez; farklar düzeltilmez.",
                rt.LegacyQuickExportPath() ?? "", examples: [.. k.Examples.Concat(k.MoreExamples).Take(12)]);
        }

        return new IntegrityReport(rt.Name, DateTime.Now, c, f, processing, cmp, sw.Elapsed);
    }

    /// <summary>Dosyada güncel okuyucuyla çözülebilen IPICO chip okuması / cihaz paketi var mı (yalnızca okur; okunamazsa false).</summary>
    private static bool HasIpicoReads(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            foreach (string line in LegacyRaceFolder.ReadLines(path))
            {
                if (ReaderDataLine.Parse(line) is { Line.Kind: RecordKind.TagRead or RecordKind.ReaderReport }) return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        return false;
    }

    /// <summary>Atanamama nedenini gruplamak için sadeleştirir (tırnak içi adlar korunur, sayı ve zaman atılmaz).</summary>
    private static string ReasonKey(string reason) => reason.Length > 140 ? reason[..140] + "…" : reason;
}
