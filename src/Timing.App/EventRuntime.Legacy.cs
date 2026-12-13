using System.Globalization;
using System.Security.Cryptography;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 20-B: QuickExport.csv'deki eski sonuçlarla karşılaştırma (YBT sonuçlarını değiştirmez).</summary>
/// <param name="Compared">Eski sonuçta Gun Time'ı olan ve YBT'de aynı göğüs numarası bulunan sporcu.</param>
/// <param name="GunSame">Gun Time farkı en fazla 1 sn.</param>
/// <param name="MissingHere">Eski programda süresi olan, YBT'de Gun Time'ı olmayan.</param>
/// <param name="ExtraHere">Eski sonuçtaki mesafelerde YBT'de Gun Time'ı olan ama eski listede bulunmayan.</param>
public sealed record LegacyComparison(int OldRows, int Compared, int GunSame, int GunDifferent, int MatSame, int MatDifferent, int MissingHere, int ExtraHere,
    IReadOnlyList<string> Examples)
{
    /// <summary>Revizyon 29: eski listede Gun Time'ı olan (finişer) satır.</summary>
    public int OldFinishers { get; init; }
    /// <summary>Revizyon 29: eski listedeki mesafelerde YBT'de Gun Time'ı olan sporcu.</summary>
    public int YbtFinishers { get; init; }
    /// <summary>Revizyon 29: sayısal "Pl" ile YBT mesafe sırası karşılaştırılan / aynı.</summary>
    public int RankCompared { get; init; }
    public int RankSame { get; init; }
    /// <summary>Revizyon 29: eski "Pl" DQ / DNF / DNS iken YBT durumu farklı (ya da tersi).</summary>
    public int StatusDifferent { get; init; }
    /// <summary>Revizyon 29: ara geçişler — eski sütun adı sporcunun parkurundaki noktayla eşleşenler (resmi starttan, ±1 sn).</summary>
    public int SplitCompared { get; init; }
    public int SplitSame { get; init; }
    /// <summary>Eski listede değeri olan, YBT'de geçişi olmayan.</summary>
    public int SplitMissingHere { get; init; }
    /// <summary>YBT'de geçişi olan, eski listede boş.</summary>
    public int SplitExtraHere { get; init; }
    public IReadOnlyList<string> MoreExamples { get; init; } = [];

    /// <summary>Kısa metin (yalnızca sayılar). Farklar gizlenmez; eski sonuçlar doğru kabul edilmez.</summary>
    public string ToText() =>
        $"Eski sonuç listesi (QuickExport): {OldRows:N0} satır, finişer {OldFinishers:N0}; YBT finişer {YbtFinishers:N0}. Gun Time {GunSame:N0} aynı / {GunDifferent:N0} farklı, " +
        $"eskide olup YBT'de olmayan {MissingHere:N0}, YBT'de olup eskide olmayan {ExtraHere:N0}. Mat {MatSame:N0} aynı / {MatDifferent:N0} farklı. " +
        $"Sıra {RankSame:N0} / {RankCompared:N0} aynı. Durum (DQ / DNF / DNS) farkı {StatusDifferent:N0}. " +
        $"Ara geçiş {SplitSame:N0} / {SplitCompared:N0} aynı, eskide olup YBT'de olmayan {SplitMissingHere:N0}, YBT'de olup eskide boş {SplitExtraHere:N0}.";
}

/// <summary>Revizyon 20-B: eski program yarış klasörünün YBT'ye ilk aktarımının özeti.</summary>
public sealed record LegacyImportReport(string Folder, IReadOnlyList<string> Found, IReadOnlyList<string> Missing, IReadOnlyList<string> Skipped,
    IReadOnlyList<string> Other, IReadOnlyList<string> Notes, int Races, int Points, int Athletes, int Chips, int StatusSet,
    FslsFolderImportResult? Passes, LegacyComparison? Comparison)
{
    /// <summary>Revizyon 23: yarış klasöründeki ReaderData taraması (satır sayıları, son durum sayaçları); tek dosyalık yarışta null.</summary>
    public ReaderDataScanResult? Scan { get; init; }
}

public sealed partial class EventRuntime
{
    /// <summary>Yarış dosyasında eski program klasörünün tam yolu (ilk aktarım başarıyla bitince yazılır).</summary>
    public const string LegacySourceKey = "legacy_source";

    /// <summary>İşlenmiş ham reader dosyaları ("sha256|göreli yol" satırları); yeni / değişmiş dosya algılama için.</summary>
    public const string LegacyFilesKey = "legacy_files";

    /// <summary>Bu yarış eski program klasöründen oluşturulduysa klasörün yolu; değilse null.</summary>
    public string? LegacySource => Db.GetSetting(LegacySourceKey) is { Length: > 0 } s ? s : null;

    /// <summary>
    /// Revizyon 20-B: eski program klasöründen yeni YBT yarış dosyası oluşturur ve (<see cref="ImportLegacyFolder"/>) tüm verileri aktarır.
    /// Eski dosyalar değiştirilmez. Aktarım yarıda kalırsa yarış dosyası klasöre bağlanmaz (sonraki açılış yeniden aktarır).
    /// </summary>
    public static LegacyImportReport CreateFromLegacyFolder(string folder, string path, AppLog log, RuntimeOptions options, IProgress<int>? progress = null)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        string name = Path.GetFileName(folder);
        // Revizyon 21: hedef YBT.db eski klasörün içindeyse klasör YERİNDE YBT yarış klasörüne dönüştürülür (özgün metin dosyaları önce
        // Import\Eski program klasörüne kopyalanır). Aktarım yarıda kalırsa yarım veritabanı Backup klasörüne taşınır, klasör eski haline döner.
        bool inPlace = RaceFolder.FolderOf(path) is { } target && string.Equals(Path.TrimEndingDirectorySeparator(target), folder, StringComparison.OrdinalIgnoreCase);
        if (inPlace && File.Exists(path)) throw new IOException($"Klasörde zaten bir YBT yarışı var: {path}");
        // Aktarım bitene kadar klasör izleme kapalı (yarım yapıyla ReaderData okunmasın); sonraki açılışta servisler çalışır.
        var rt = CreateNew(path, name, DataClass.Real, log, options.WithoutFolderServices());
        // Revizyon 36: eski program dosyalarında Start Window Time değeri yok (uydurulmaz); YBT'nin önceki kuralı (60:00) yazılır — önceki
        // dönüştürmelerle aynı sonuç. Kullanıcı Ayarlar / Mesafe Düzenle'den değiştirir.
        rt.Db.SetSetting(StartWindowKey, ((int)RaceEngine.LegacyStartWindow.TotalSeconds).ToString(CultureInfo.InvariantCulture));
        rt.Engine.StartWindow = RaceEngine.LegacyStartWindow;
        bool ok = false;
        try
        {
            var report = rt.ImportLegacyFolder(folder, progress);
            ok = true;
            return report;
        }
        finally
        {
            rt.DisposeAsync().AsTask().GetAwaiter().GetResult();
            if (!ok && inPlace)
            {
                try
                {
                    string aside = Path.Combine(folder, RaceFolder.BackupDir, $"Yarim-Aktarim-{DateTime.Now:yyyyMMdd-HHmmss}");
                    Directory.CreateDirectory(aside);
                    foreach (string suffix in new[] { "", "-wal", "-shm" })
                    {
                        if (File.Exists(path + suffix)) File.Move(path + suffix, Path.Combine(aside, Path.GetFileName(path) + suffix));
                    }
                    log.Warn($"Eski yarış dönüştürülemedi; yarım veritabanı silinmedi, {aside} klasörüne taşındı. Klasör eski program yarışı olarak kalır.");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log.Error("Yarım aktarım veritabanı kenara alınamadı: " + path, ex);
                }
            }
        }
    }

    /// <summary>
    /// Revizyon 20-B: eski programın yarış klasörünü bu (boş) yarışa aktarır. Sıra: EventData.txt → mesafeler (resmi start =
    /// StartTimeInTicks, uzunluk = son noktanın metresi) ve parkurlar (aynı ad + tür = aynı fiziksel nokta, km mesafeye özel; son nokta ana
    /// Finish); her noktaya dosya reader'ı (bağlantısız); TagMap.txt → Tag List (mevcut onay kuralları); Contestants.txt → sporcular, kategori,
    /// cinsiyet (ExtraInfo), durum (DNS / DNF / DQ); ReaderData (alt klasörler dahil) → FSLS ham okumaları (<see cref="ImportFslsFiles"/>);
    /// QuickExport.csv → yalnızca karşılaştırma. Eksik bilgi tahmin edilmez; anlamı doğrulanmamış alanlar kullanılmaz ve raporlanır.
    /// </summary>
    /// <param name="recovery">Kurtarma: klasörün kendi (YBT tarafından yazılmış) dosyalarından yeniden kurulur; Import\Eski program klasörüne kopyalanmaz.</param>
    public LegacyImportReport ImportLegacyFolder(string folder, IProgress<int>? progress = null, bool recovery = false)
    {
        EnsureWritable();
        if (Engine.Races.Count > 0 || Engine.AthleteCount > 0) throw new InvalidOperationException("Eski yarış yalnızca boş bir YBT yarışına aktarılır.");
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var scan = LegacyRaceFolder.Scan(folder);
        if (scan.EventData is null) throw new InvalidDataException($"Eski program yarış klasörü değil: {LegacyRaceFolder.EventDataFile} bulunamadı ({folder}).");
        var notes = new List<string>();
        var found = new List<string>();
        var missing = new List<string>();
        void Note(string text)
        {
            notes.Add(text);
            _log.Warn("Eski yarış: " + text, folder);
        }
        foreach (var (label, file) in new[] { ("EventData.txt", scan.EventData), ("EventSettings.txt", scan.EventSettings), ("Contestants.txt", scan.Contestants),
                     ("TagMap.txt", scan.TagMap), ("QuickExport.csv", scan.QuickExport), ("ReaderData", scan.ReaderDataDir) })
        {
            if (file is null) missing.Add(label);
            else found.Add(label == "ReaderData" ? $"ReaderData ({scan.ReaderFiles.Count} TXT dosyası, alt klasörler dahil)" : Path.GetFileName(file));
        }
        // Revizyon 23: yarış klasöründe ham okumalar kaynak dosya + IPICO reader numarası başına ayrı (bağlantısız) reader kaydına yazılır.
        bool folderRace = RaceFolderPath is not null;
        if (folderRace) Db.SetSetting(LegacySourceReadersKey, "1");
        progress?.Report(1);

        // ---- 1) Mesafeler ve parkurlar (EventData.txt)
        var distances = LegacyFormats.ParseEventData(LegacyRaceFolder.ReadLines(scan.EventData), notes);
        if (distances.Count == 0) throw new InvalidDataException("EventData.txt içinde mesafe bulunamadı.");
        if (distances.Any(d => d.MinTime is not ("" or "0") || d.MaxTime is not ("" or "0")))
        {
            Note("EventData Mintime / Maxtime değerlerinin birimi doğrulanmadığı için Min / Max Lap Time olarak uygulanmadı: " +
                 string.Join(", ", distances.Where(d => d.MinTime is not ("" or "0") || d.MaxTime is not ("" or "0")).Select(d => $"{d.Name} ({d.MinTime} / {d.MaxTime})")));
        }
        Note("EventData Status ve NoLaps alanlarının YBT karşılığı doğrulanmadığı için kullanılmadı (tur sayısı 1).");
        var finish = MainFinish ?? throw new InvalidOperationException("Ana Finish noktası bulunamadı.");
        string? finishName = distances.Where(d => !IsUnusedGroup(d.Name)).Select(d => d.Checkpoints.LastOrDefault()?.Name).FirstOrDefault(n => n is not null);
        if (finishName is not null && finishName != finish.Name && finishName.Length <= 40)
        {
            Db.SavePoint(finish with { Name = finishName });
            Rebuild();
            finish = MainFinish!;
        }
        // Revizyon 31: eski programda mesafelerin son noktası farklı adlıysa (ör. "Finish" ve "Finish 15K") bunlar eski programın kendi tanımına
        // göre farklı Finish istasyonlarıdır; okuma satırları da istasyon adını taşır. Her ad için ayrı Finish ölçüm noktası (ilk ad = ana Finish).
        var finishByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [finish.Name] = finish.Id };
        var physical = new Dictionary<(string, PointKind), int>();
        int sort = 0, races = 0;
        var unusedGroups = new List<string>();
        foreach (var d in distances)
        {
            if (IsUnusedGroup(d.Name))
            {
                unusedGroups.Add(d.Name);
                continue;
            }
            var lapType = d.LapTimeType.Replace(" ", "").ToUpperInvariant() switch
            {
                "CUMULATIVE" or "" => LapType.Cumulative,
                "LAPTIME" or "LAP" => LapType.LapTime,
                _ => (LapType?)null,
            };
            if (lapType is null) Note($"{d.Name}: LapTimeType \"{d.LapTimeType}\" tanınmadı; Cumulative kullanıldı.");
            if (d.GunTime is null) Note($"{d.Name}: StartTimeInTicks yok / geçersiz; resmi start verilmedi (Gun Time hesaplanmaz).");
            if (d.DistanceM == 0) Note($"{d.Name}: Finish metresi EventData'da yazılı değil; mesafe uzunluğu boş bırakıldı.");
            Race race;
            try
            {
                race = SaveRace(new Race(0, d.Name, ++sort, d.DistanceM, 1, d.GunTime, 0, LapType: lapType ?? LapType.Cumulative, LapDistanceM: d.LapDistanceM));
            }
            catch (ArgumentException ex)
            {
                Note($"{d.Name}: mesafe oluşturulamadı — {ex.Message}");
                continue;
            }
            races++;
            var items = new List<CourseEditItem>();
            for (int i = 0; i < d.Checkpoints.Count; i++)
            {
                var cp = d.Checkpoints[i];
                bool last = i == d.Checkpoints.Count - 1;
                if (last)
                {
                    string fname = cp.Name.Trim();
                    if (fname.Length is 0 or > 40 || finishByName.TryGetValue(fname, out int fid))
                    {
                        int id = fname.Length is 0 or > 40 ? finish.Id : finishByName[fname];
                        items.Add(new CourseEditItem(id, Engine.Points.First(p => p.Id == id).Name, PointKind.Finish, cp.Meters ?? 0));
                    }
                    else
                    {
                        items.Add(new CourseEditItem(0, fname, PointKind.Finish, cp.Meters ?? 0)); // yeni Finish ölçüm noktası
                        Note($"{d.Name}: Finish noktası \"{fname}\" ana Finish'ten (\"{finish.Name}\") farklı adla tanımlı → ayrı Finish ölçüm noktası oluşturuldu.");
                    }
                    continue;
                }
                var kind = i == 0 && d.StartMats ? PointKind.Start : PointKind.Checkpoint;
                if (kind == PointKind.Checkpoint && cp.Meters is null) Note($"{d.Name}: \"{cp.Name}\" noktasının metresi yazılı değil; km boş bırakıldı.");
                items.Add(new CourseEditItem(physical.GetValueOrDefault((cp.Name.ToUpperInvariant(), kind)), cp.Name, kind, kind == PointKind.Start ? 0 : cp.Meters ?? 0));
            }
            try
            {
                var view = SaveCourse(race.Id, items);
                foreach (var e in view.Points.Where(e => e.Point.Kind != PointKind.Finish)) physical.TryAdd((e.Point.Name.ToUpperInvariant(), e.Point.Kind), e.Point.Id);
                if (view.Points.LastOrDefault() is { Point.Kind: PointKind.Finish } lf) finishByName.TryAdd(lf.Point.Name, lf.Point.Id);
            }
            catch (ArgumentException ex)
            {
                Note($"{d.Name}: parkur kaydedilemedi — {ex.Message}");
            }
        }
        progress?.Report(10);

        // ---- 2) Her noktaya dosya reader'ı (bağlantı kurulmaz; FSLS okumaları bunun ham kaydı olarak saklanır)
        foreach (var p in folderRace ? new List<TimingPoint>() : Engine.Points.Where(p => Readers.All(r => r.Config.PointId != p.Id)).ToList())
        {
            SaveReader(new ReaderConfig(0, p.Name, "0.0.0.0", 10000, p.Id, false, DeviceId: "Eski yarış dosyası — bağlantısız"));
        }
        if (scan.EventSettings is not null)
        {
            Db.SetSetting("legacy_event_settings", string.Join("\n", LegacyRaceFolder.ReadLines(scan.EventSettings)));
            Note("EventSettings.txt okundu ve yarış dosyasında saklandı; içindeki ayarların (web / canlı görünüm) YBT karşılığı yok, uygulanmadı.");
        }
        progress?.Report(12);

        // ---- 3) Tag List (TagMap.txt) — mevcut Tag List kuralları; onaylanamazsa aktarılmaz, nedeni raporlanır
        int chips = 0;
        if (scan.TagMap is not null)
        {
            try
            {
                var (file, _) = AttachTagList(scan.TagMap);
                chips = BindLegacyTagMap(file.Id, notes)?.Linked ?? 0; // tanınmazsa null: hiçbir chip bağlanmaz, nedeni notlarda (aktarım durmaz)
            }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException)
            {
                Note("TagMap.txt Tag List olarak onaylanamadı (sporculara chip bağlanmadı): " + ex.Message);
            }
        }
        progress?.Report(20);

        // ---- 4) Sporcular (Contestants.txt)
        int athletes = 0, statusSet = 0;
        if (scan.Contestants is not null)
        {
            var list = LegacyFormats.ParseContestants(LegacyRaceFolder.ReadLines(scan.Contestants), notes);
            var dupBibs = list.GroupBy(c => c.Bib, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            if (dupBibs.Count > 0) Note($"Contestants.txt: {dupBibs.Count} göğüs numarası birden fazla satırda (son satır geçerli): {string.Join(", ", dupBibs.Take(10))}");
            int unusedAthletes = list.Count(c => IsUnusedGroup(c.Distance));
            if (unusedGroups.Count > 0 || unusedAthletes > 0)
            {
                Note($"\"Unused\" eski programın kullanılmayan grubu; gerçek mesafe olarak oluşturulmadı. Bu gruptaki {unusedAthletes:N0} sporcu silinmedi, " +
                     "\"mesafesi atanmamış\" olarak aktarıldı (chip bağlantıları korunur).");
            }
            var unknownRaces = list.Select(c => c.Distance).Where(n => n.Length > 0 && !IsUnusedGroup(n)).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(n => Engine.Races.All(r => Race.NameKey(r.Name) != Race.NameKey(n))).ToList();
            if (unknownRaces.Count > 0) Note($"Contestants.txt'deki mesafe EventData'da yok, yalnızca Finish ile oluşturuldu: {string.Join(", ", unknownRaces)}");
            int lapCorr = list.Count(c => c.LapCorrection is not ("" or "0"));
            if (lapCorr > 0) Note($"Contestants.txt: {lapCorr} sporcuda Lapcorrection değeri var; anlamı doğrulanmadığı için uygulanmadı.");
            var badState = list.Where(c => !c.StateKnown).Select(c => c.State).Distinct().ToList();
            if (badState.Count > 0) Note($"Contestants.txt: tanınmayan durum değerleri değiştirilmeden bırakıldı: {string.Join(", ", badState)}");
            var imported = list.Select(c =>
            {
                string aff = c.Affiliation is "-" ? "" : c.Affiliation;
                bool country = aff.Length == 3 && aff.All(char.IsAsciiLetterUpper);
                // Revizyon 21: YBT'nin yazdığı Contestants.txt'de ülke varsa kulüp ExtraInfo "Club#…" alanındadır.
                return new ImportedAthlete(c.Bib, "", string.Join(' ', new[] { c.FirstName, c.MiddleName }.Where(s => s.Length > 0)), c.LastName, IsUnusedGroup(c.Distance) ? "" : c.Distance,
                    country ? aff : "", country ? c.Extra("Club") : aff, c.Extra("Gender"), c.Category is "-" ? "" : c.Category);
            }).ToList();
            ImportAthletes(imported);
            athletes = Engine.Athletes.Count(a => !a.IsUnregistered);
            var last = list.GroupBy(c => c.Bib, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
            var status = last.ToDictionary(kv => kv.Key, kv => kv.Value.Status, StringComparer.OrdinalIgnoreCase);
            // Revizyon 21: ExtraInfo "Group#…" (YBT yarış grubu) ve "Birth#…" — yalnızca yazılıysa; tahmin yapılmaz.
            var groupKeys = new Dictionary<string, RaceGroup>(StringComparer.Ordinal);
            foreach (var g in _groups) groupKeys.TryAdd(Race.NameKey(g.Name), g);
            var changed = new List<Athlete>();
            int statusChanged = 0;
            foreach (var a in Engine.Athletes)
            {
                if (!last.TryGetValue(a.Bib, out var c)) continue;
                var s = status[a.Bib];
                int groupId = c.Extra("Group") is { Length: > 0 } gn ? FindOrCreateGroup(groupKeys, gn).Id : a.GroupId;
                string birth = c.Extra("Birth") is { Length: > 0 } b ? b : a.BirthDate;
                // Revizyon 77: Email / Phone alanları yalnızca biçimi doğruysa (eski program bu alanlara başka bilgi yazmış olabilir); boş alan doldurulur.
                string email = a.Email.Length == 0 && ContactBackfill.IsEmail(c.Email) ? c.Email.Trim() : a.Email;
                string phone = a.Phone.Length == 0 && ContactBackfill.IsPhone(c.Phone) ? c.Phone.Trim() : a.Phone;
                var x = a with { StatusOverride = s ?? a.StatusOverride, GroupId = groupId, BirthDate = birth, Email = email, Phone = phone };
                if (x == a) continue;
                if (x.StatusOverride != a.StatusOverride) statusChanged++;
                changed.Add(x);
            }
            _groups = Db.GetGroups();
            if (changed.Count > 0)
            {
                Db.SaveAthletes(changed);
                Rebuild();
            }
            statusSet = statusChanged;
        }
        progress?.Report(30);

        // ---- 4b) Revizyon 23: ortak Start / Finish halısı (dosya adı + içerik doğrulaması)
        DetectSharedStartFinish(scan.ReaderFiles, notes);

        // ---- 5) Ham reader geçişleri (ReaderData ve alt klasörleri)
        FslsFolderImportResult? passes = null;
        var inner = progress is null ? null : new Progress<int>(p => progress.Report(30 + p * 65 / 100));
        if (RaceFolderPath is { } own)
        {
            // Revizyon 21: yarış klasörü. Eski klasör farklıysa kaynak dosyaların KOPYASI alınır (Import\Eski program, ReaderData) ve
            // yarışın kendi ReaderData klasörü taranır; eski dosyalar değişmez. Klasör aynıysa (kurtarma) yerinde, canlı kayıtlar dahil taranır.
            bool same = string.Equals(Path.GetFullPath(own).TrimEnd('\\'), folder, StringComparison.OrdinalIgnoreCase);
            if (!same) CopyLegacySources(scan, own, notes);
            else if (!recovery) ConvertInPlace(scan, own, notes);
            if (same) MarkLegacyOriginals(own); // Revizyon 22: kökteki özgün eski program dosyalarının üzerine yazılmaz
            if (scan.ReaderFiles.Count > 0 || same)
            {
                LastLegacyScan = ScanCoreWithProgress(allowWhenFinal: true, includeOwn: same, inner);
                passes = LastLegacyScan is { } s ? ToFolderResult(own, s) : null;
            }
            if (!same && scan.ReaderFiles.Count > 0) RememberLegacyFiles(folder, scan.ReaderFiles);
        }
        else if (scan.ReaderFiles.Count > 0)
        {
            passes = ImportFslsFiles(folder, scan.ReaderFiles, inner);
            RememberLegacyFiles(folder, scan.ReaderFiles);
        }
        if (scan.ReaderFiles.Count == 0 && passes is null) Note("Ham reader verisi (ReaderData / FSLS dosyası) bulunamadı; geçiş yok.");
        progress?.Report(96);

        // ---- 6) Eski sonuçlarla karşılaştırma (QuickExport.csv)
        LegacyComparison? comparison = scan.QuickExport is null ? null : CompareWithLegacy(LegacyFormats.ParseQuickExport(LegacyRaceFolder.ReadLines(scan.QuickExport)));

        bool inPlace = RaceFolderPath is { } rf && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(rf)), folder, StringComparison.OrdinalIgnoreCase);
        // Yerinde dönüştürülen klasör artık YBT yarış klasörüdür (ayrı eski kaynak yok); yeni dosyalar kendi ReaderData'sından izlenir.
        Db.SetSetting(LegacySourceKey, inPlace ? "" : folder);
        if (inPlace && !recovery) Db.SetSetting("legacy_converted_in_place", folder);
        Db.SetSetting("legacy_imported_utc", DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        Db.SetSetting(LegacyR23Key, "1");
        // Revizyon 25: ham kaydı olmayan yapay dosya reader kayıtları bırakılmaz (yeni aktarım; yedek gerekmez).
        int emptyReaders = RemoveEmptyFileReaders();
        if (emptyReaders > 0) Note($"Ham kaydı olmayan {emptyReaders} yapay dosya reader kaydı oluşturulmadı / kaldırıldı.");
        Db.SetSetting(ReaderRecordsR25Key, "1");
        if (RaceFolderPath is not null)
        {
            SyncRaceFiles(checkConsistency: false);
            WriteQuickExportSafe();
        }
        var report = new LegacyImportReport(folder, found, missing, scan.Skipped, scan.Other, notes, races, Engine.Points.Count, athletes, chips, statusSet, passes, comparison) { Scan = LastLegacyScan };
        _log.Info($"ESKİ YARIŞ AKTARILDI: {folder} → {Db.Path}. Mesafe {races}, nokta {report.Points}, sporcu {athletes}, chip {chips}, durum {statusSet}, " +
                  $"geçiş {passes?.Added ?? 0} (mükerrer {passes?.Duplicates ?? 0}). Eksik: {(missing.Count == 0 ? "yok" : string.Join(", ", missing))}." +
                  (comparison is null ? "" : $" QuickExport: {comparison.GunSame}/{comparison.Compared} Gun Time aynı."));
        StructureChanged?.Invoke();
        progress?.Report(100);
        return report;
    }

    /// <summary>
    /// Revizyon 20-B: yarışın eski program klasöründe (ReaderData ve alt klasörleri, kökteki TXT) daha önce işlenmemiş ya da içeriği değişmiş
    /// ham reader dosyaları. Klasör yoksa ya da yarış eski klasörden oluşturulmadıysa boş.
    /// </summary>
    public List<string> FindNewLegacyReaderFiles()
    {
        if (LegacySource is not { } folder || !Directory.Exists(folder)) return [];
        var seen = SeenLegacyFiles();
        return [.. LegacyRaceFolder.Scan(folder).ReaderFiles.Where(f => !seen.Contains(Sha(f)))];
    }

    /// <summary>
    /// Revizyon 20-B: kullanıcı onayıyla yeni / değişmiş dosyaları işler (mükerrer ham satır eklenmez). Revizyon 21: yarış klasörü varsa
    /// dosyaların kopyası yarışın ReaderData klasörüne alınır ve oradan işlenir (eski dosyalar değişmez).
    /// </summary>
    public FslsFolderImportResult ImportNewLegacyReaderFiles(IReadOnlyList<string> files, IProgress<int>? progress = null)
    {
        string folder = LegacySource ?? throw new InvalidOperationException("Bu yarış eski program klasöründen oluşturulmadı.");
        FslsFolderImportResult result;
        if (RaceFolderPath is { } own)
        {
            foreach (string f in files) CopyIntoReaderData(folder, f, own);
            var scan = ScanReaderData(allowWhenFinal: true, progress: progress);
            result = ToFolderResult(own, scan);
        }
        else result = ImportFslsFiles(folder, files, progress);
        RememberLegacyFiles(folder, files);
        return result;
    }

    /// <summary>Son eski klasör aktarımının (ya da kurtarmanın) ReaderData taraması.</summary>
    public ReaderDataScanResult? LastLegacyScan { get; private set; }

    private static FslsFolderImportResult ToFolderResult(string folder, ReaderDataScanResult s) =>
        new(Path.Combine(folder, RaceFolder.ReaderDataDir), s.Files, s.Unsupported,
            [.. s.Warnings.Where(w => w.Contains("atanamadı", StringComparison.Ordinal))], s.Added, s.Duplicates, s.Unknown, s.Warnings)
        { Unassigned = s.Unassigned };

    /// <summary>
    /// Eski klasörün metin dosyalarını Import\Eski program klasörüne, ham reader dosyalarını yarışın ReaderData klasörüne KOPYALAR (göreli
    /// yol korunur; "ReaderData\" öneki atılır). Var olan aynı içerikli dosya yeniden kopyalanmaz, farklı içerikli aynı ad "(2)" ile alınır.
    /// </summary>
    private void CopyLegacySources(LegacyFolderScan scan, string own, List<string> notes)
    {
        string import = Path.Combine(own, RaceFolder.ImportDir, "Eski program");
        Directory.CreateDirectory(import);
        foreach (string? f in new[] { scan.EventData, scan.EventSettings, scan.Contestants, scan.TagMap, scan.QuickExport })
        {
            if (f is null) continue;
            string dest = Path.Combine(import, Path.GetFileName(f));
            if (!File.Exists(dest)) File.Copy(f, dest);
        }
        foreach (string f in scan.ReaderFiles) CopyIntoReaderData(scan.Folder, f, own);
        notes.Add($"Eski klasörün dosyalarının kopyası yarış klasörüne alındı (Import\\Eski program, ReaderData: {scan.ReaderFiles.Count} dosya). Eski dosyalar değiştirilmedi.");
    }

    /// <summary>
    /// Revizyon 21: eski program klasörü YERİNDE yarış klasörüne dönüştürülürken — standart alt klasörler eklenir, kökteki özgün metin
    /// dosyalarının (EventData, EventSettings, Contestants, TagMap, QuickExport) bayt bayt kopyası Import\Eski program klasörüne alınır
    /// (Revizyon 22: kök dosyalar da değiştirilmez — YBT bunların üzerine yazmaz, bkz. MarkLegacyOriginals). ReaderData dışındaki ham reader dosyalarının kopyası
    /// ReaderData'ya alınır. Hiçbir dosya silinmez; TMP ve tanınmayan dosyalara dokunulmaz.
    /// </summary>
    private void ConvertInPlace(LegacyFolderScan scan, string own, List<string> notes)
    {
        RaceFolder.EnsureStructure(own);
        string import = Path.Combine(own, RaceFolder.ImportDir, "Eski program");
        Directory.CreateDirectory(import);
        foreach (string? f in new[] { scan.EventData, scan.EventSettings, scan.Contestants, scan.TagMap, scan.QuickExport })
        {
            if (f is null) continue;
            string dest = Path.Combine(import, Path.GetFileName(f));
            if (File.Exists(dest)) continue;
            File.Copy(f, dest);
            File.SetLastWriteTimeUtc(dest, File.GetLastWriteTimeUtc(f));
        }
        string readerData = Path.Combine(own, RaceFolder.ReaderDataDir) + Path.DirectorySeparatorChar;
        var outside = scan.ReaderFiles.Where(f => !Path.GetFullPath(f).StartsWith(readerData, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (string f in outside) CopyIntoReaderData(scan.Folder, f, own);
        notes.Add("Eski program klasörü yerinde YBT yarış klasörüne dönüştürüldü (aynı klasöre YBT.db eklendi). Özgün dosyalar değiştirilmedi, ayrıca kopyaları Import\\Eski program klasöründe; " +
                  $"ReaderData yerinde okundu{(outside.Count > 0 ? $", ReaderData dışındaki {outside.Count} ham dosyanın kopyası ReaderData'ya alındı" : "")}. Hiçbir dosya silinmedi.");
    }

    private static void CopyIntoReaderData(string legacyFolder, string file, string own)
    {
        string rel = Path.GetRelativePath(legacyFolder, file);
        string prefix = RaceFolder.ReaderDataDir + Path.DirectorySeparatorChar;
        if (rel.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) rel = rel[prefix.Length..];
        if (rel.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(rel)) rel = Path.GetFileName(file);
        string dest = Path.Combine(own, RaceFolder.ReaderDataDir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        string sha = Sha(file);
        for (int i = 2; File.Exists(dest); i++)
        {
            if (Sha(dest) == sha) return;
            dest = Path.Combine(Path.GetDirectoryName(dest)!, $"{Path.GetFileNameWithoutExtension(file)} ({i}){Path.GetExtension(file)}");
        }
        File.Copy(file, dest);
        File.SetLastWriteTimeUtc(dest, DateTime.UtcNow.AddSeconds(-5)); // kopya tamamlandı; tarama beklemesin
    }

    private HashSet<string> SeenLegacyFiles() =>
        [.. (Db.GetSetting(LegacyFilesKey) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('|')[0])];

    private void RememberLegacyFiles(string folder, IEnumerable<string> files)
    {
        var lines = (Db.GetSetting(LegacyFilesKey) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
        var seen = lines.Select(l => l.Split('|')[0]).ToHashSet();
        foreach (string f in files)
        {
            string sha = Sha(f);
            if (seen.Add(sha)) lines.Add(sha + "|" + Path.GetRelativePath(folder, f));
        }
        Db.SetSetting(LegacyFilesKey, string.Join("\n", lines));
    }

    private static string Sha(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>Eski sonuçlarla (QuickExport.csv) karşılaştırır; fark en fazla 1 sn ise aynı sayılır. YBT sonuçları değişmez.</summary>
    public LegacyComparison CompareWithLegacy(IReadOnlyList<LegacyResult> old)
    {
        var byBib = Engine.Athletes.GroupBy(a => a.Bib, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        int compared = 0, gunSame = 0, gunDiff = 0, matSame = 0, matDiff = 0, missing = 0;
        var examples = new List<string>();
        var matExamples = new List<string>();
        static bool Same(TimeSpan a, TimeSpan b) => Math.Abs((a - b).TotalSeconds) <= 1.0;
        foreach (var o in old.Where(o => o.GunTime is not null))
        {
            if (!byBib.TryGetValue(o.Bib, out var a)) continue;
            var r = Engine.GetResult(a.Id);
            if (r?.GunTime is not { } gun)
            {
                missing++;
                if (examples.Count < 8) examples.Add($"#{o.Bib}: eski Gun {o.GunTime:h\\:mm\\:ss}, YBT'de yok");
                continue;
            }
            compared++;
            if (Same(gun, o.GunTime!.Value)) gunSame++;
            else
            {
                gunDiff++;
                if (examples.Count < 5) examples.Add($"#{o.Bib}: eski Gun {o.GunTime:h\\:mm\\:ss}, YBT {gun:h\\:mm\\:ss}");
            }
            if (o.Result is { } res && r.MatTime is { } mat)
            {
                if (Same(mat, res)) matSame++;
                else
                {
                    matDiff++;
                    if (matExamples.Count < 5) matExamples.Add($"#{o.Bib}: eski Result (Mat) {res:h\\:mm\\:ss}, YBT Mat {mat:h\\:mm\\:ss}");
                }
            }
        }
        var oldBibs = old.Select(o => o.Bib).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var oldRaces = old.Select(o => Race.NameKey(o.Distance)).Where(k => k.Length > 0).ToHashSet();
        var raceIds = Engine.Races.Where(r => oldRaces.Contains(Race.NameKey(r.Name))).Select(r => r.Id).ToHashSet();
        int extra = Engine.Athletes.Count(a => raceIds.Contains(a.RaceId) && !oldBibs.Contains(a.Bib) && Engine.GetResult(a.Id)?.GunTime is not null);
        // Revizyon 29: finişer sayısı, sıra, durum ve ara geçişler (yalnızca sayılır; hiçbir YBT değeri değişmez).
        int rankCompared = 0, rankSame = 0, statusDiff = 0, splitCompared = 0, splitSame = 0, splitMissing = 0, splitExtra = 0;
        var more = new List<string>();
        var races = Engine.Races.ToDictionary(r => r.Id);
        foreach (var o in old)
        {
            if (!byBib.TryGetValue(o.Bib, out var a) || Engine.GetResult(a.Id) is not { } r) continue;
            var oldStatus = o.Place.Trim().ToUpperInvariant() switch
            {
                "DQ" or "DSQ" => AthleteStatus.Dsq,
                "DNF" => AthleteStatus.Dnf,
                "DNS" => AthleteStatus.Dns,
                _ => (AthleteStatus?)null,
            };
            // Yalnızca AÇIKÇA verilmiş durumlar karşılaştırılır (YBT: elle / aktarılan durum; motorun hesapladığı "başlamadı / bitirmedi" değil).
            var ybtStatus = a.StatusOverride is AthleteStatus.Dsq or AthleteStatus.Dnf or AthleteStatus.Dns ? a.StatusOverride : null;
            if (o.Place.Length > 0 && (oldStatus is not null || ybtStatus is not null)) // boş "Pl" = eski listede bilgi yok, karşılaştırılmaz
            {
                if (oldStatus != ybtStatus)
                {
                    statusDiff++;
                    if (more.Count < 5) more.Add($"#{o.Bib}: eski durum {(o.Place.Length > 0 ? o.Place : "—")}, YBT {(ybtStatus?.ToString() ?? "—")}");
                }
            }
            else if (int.TryParse(o.Place, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pl) && r.OverallRank is int rank)
            {
                rankCompared++;
                if (pl == rank) rankSame++;
                else if (more.Count < 8) more.Add($"#{o.Bib}: eski sıra {pl}, YBT mesafe sırası {rank}");
            }
            if (o.Splits.Count == 0 || r.CourseTimes is not { } times || !races.TryGetValue(a.RaceId, out var race) || race.GunTime is not DateTime gun) continue;
            var layout = Engine.GetCourseLayout(a.RaceId);
            for (int i = 0; i < layout.Count && i < times.Length; i++)
            {
                if (!o.Splits.TryGetValue(layout[i].Name, out var oldSplit)) continue;
                var mine = times[i] is DateTime t ? t - gun : (TimeSpan?)null;
                if (oldSplit is { } os && mine is { } ms)
                {
                    splitCompared++;
                    if (Same(os, ms)) splitSame++;
                    else if (more.Count < 10) more.Add($"#{o.Bib} {layout[i].Name}: eski {os:h\\:mm\\:ss}, YBT {ms:h\\:mm\\:ss}");
                }
                else if (oldSplit is not null) splitMissing++;
                else if (mine is not null) splitExtra++;
            }
        }
        int ybtFinishers = Engine.Athletes.Count(a => raceIds.Contains(a.RaceId) && Engine.GetResult(a.Id)?.GunTime is not null);
        return new LegacyComparison(old.Count, compared, gunSame, gunDiff, matSame, matDiff, missing, extra, [.. examples, .. matExamples])
        {
            OldFinishers = old.Count(o => o.GunTime is not null), YbtFinishers = ybtFinishers, RankCompared = rankCompared, RankSame = rankSame,
            StatusDifferent = statusDiff, SplitCompared = splitCompared, SplitSame = splitSame, SplitMissingHere = splitMissing, SplitExtraHere = splitExtra,
            MoreExamples = more,
        };
    }

    /// <summary>
    /// Revizyon 29: bu yarışın özgün eski sonuç listesi (QuickExport.csv): Import\Eski program kopyası ya da kökteki özgün dosya. YBT'nin kendi yazdığı
    /// QuickExport.csv karşılaştırmada kullanılmaz (kendisiyle karşılaştırma olur). Yoksa null.
    /// </summary>
    public string? LegacyQuickExportPath()
    {
        if (!IsLegacyRace || RaceFolderPath is not { } folder) return null;
        string copy = Path.Combine(folder, RaceFolder.ImportDir, "Eski program", RaceFolder.QuickExportFile);
        if (File.Exists(copy)) return copy;
        string root = Path.Combine(folder, RaceFolder.QuickExportFile);
        return LegacyOriginalFiles().Contains(RaceFolder.QuickExportFile) && File.Exists(root) ? root : null;
    }

    /// <summary>Revizyon 29: özgün eski sonuç listesiyle karşılaştırma (yoksa null). Farklar gizlenmez, eşitlenmez.</summary>
    public LegacyComparison? CompareWithLegacyFile() =>
        LegacyQuickExportPath() is { } p ? CompareWithLegacy(LegacyFormats.ParseQuickExport(LegacyRaceFolder.ReadLines(p))) : null;
}
