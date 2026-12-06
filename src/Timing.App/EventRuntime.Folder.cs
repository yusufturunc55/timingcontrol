using System.Globalization;
using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 21: bozuk yarış veritabanının kurtarılması sonucu.</summary>
/// <param name="FromBackup">Kurtarmada kullanılan yedek (yoksa null: metin dosyalarından ve ReaderData'dan yeniden kuruldu).</param>
/// <param name="DamagedCopy">Bozuk veritabanının taşındığı klasör (silinmedi).</param>
/// <param name="Lost">Kurtarılamayan bilgiler (kullanıcıya gösterilir).</param>
public sealed record RecoveryReport(string Folder, string DbPath, string? FromBackup, string DamagedCopy, int Athletes, int Races, long RawReads,
    ReaderDataScanResult? ReaderData, IReadOnlyList<string> Lost, IReadOnlyList<string> Notes);

public sealed partial class EventRuntime
{
    private Timer? _folderTimer;
    private int _folderTickRunning;
    private volatile bool _filesDirty;
    private DateTime _filesDirtyUtc;
    private volatile bool _resultsDirty;
    private DateTime _lastQuickExportUtc = DateTime.MinValue;
    private DateTime _lastFolderBackupUtc;
    private DateTime _lastSafetyScanUtc;
    private readonly Dictionary<string, string> _writtenFiles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Klasör yedekleme sıklığı (dakika; 0 = kapalı). Ayarlar penceresinden değişir.</summary>
    public int FolderBackupMinutes { get; set; }

    /// <summary>Klasördeki Backup içinde tutulacak en fazla yedek sayısı.</summary>
    public int FolderBackupKeep { get; set; } = 5;

    /// <summary>
    /// Revizyon 21: yarış klasörü servisleri — alt klasörler, benzersiz kimlik, metin dosyalarının veritabanıyla karşılaştırılıp yazılması,
    /// canlı ReaderData kaydı, ReaderData izleme ve ilk tarama (arka planda), düzenli QuickExport, otomatik yedek. Yalnızca YBT.db yarışında
    /// ve salt okunur mod kapalıyken çalışır.
    /// </summary>
    private void StartFolderServices()
    {
        if (RaceFolderPath is not { } folder || ReadOnly) return;
        RaceFolder.EnsureStructure(folder);
        _ = Db.EventId;
        FolderBackupMinutes = _options.BackupIntervalMinutes;
        FolderBackupKeep = _options.BackupKeep;
        _lastFolderBackupUtc = DateTime.UtcNow;
        string tempRoot = string.IsNullOrWhiteSpace(_options.TempRoot) ? Path.Combine(DataPaths.DefaultAppRoot, "Gecici") : _options.TempRoot;
        _liveLog = new ReaderDataLog(Path.Combine(folder, RaceFolder.ReaderDataDir), Path.Combine(tempRoot, Db.EventId, RaceFolder.ReaderDataDir), _log, RegisterOwnReaderFile);
        try
        {
            SyncRaceFiles(checkConsistency: true);
        }
        catch (Exception ex)
        {
            _log.Error("Yarış klasörü dosyaları yazılamadı", ex);
        }
        StructureChanged += MarkFilesDirty;
        ReaderChanged += _ => MarkFilesDirty();
        ResultsChanged += _ => _resultsDirty = true;
        StartReaderDataWatch();
        _folderTimer = new Timer(_ => FolderTick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        _lastSafetyScanUtc = DateTime.UtcNow;
        RequestReaderDataScan(TimeSpan.Zero); // Yarış Aç: ReaderData kendiliğinden taranır (program kapalıyken eklenen dosyalar)
        _log.Info($"Yarış klasörü: {folder} (kimlik {Db.EventId}). ReaderData izleniyor.");
    }

    // ---------------- açık yarış klasörünün güvenliği ----------------

    private volatile string? _folderProblem;

    /// <summary>Açık yarışın klasörü kullanılamıyorsa açıklama (silindi, taşındı, ReaderData yok); sorun yoksa null.</summary>
    public string? FolderProblem => _folderProblem;

    /// <summary>Klasör sorunu başladı (açıklama) ya da giderildi (null). Arka plan iş parçacığından çağrılır.</summary>
    public event Action<string?>? FolderProblemChanged;

    /// <summary>Klasör sorunu sürerken canlı ham kayıtların yazıldığı geçici klasör (yarış arşivi dışında).</summary>
    public string? FolderTempPath => _liveLog?.FallbackDir;

    private string? CheckFolderHealth()
    {
        if (RaceFolderPath is not { } folder) return null;
        string? problem = null;
        if (!Directory.Exists(folder)) problem = $"Yarış klasörü bulunamadı (silinmiş ya da taşınmış olabilir): {folder}";
        else if (!File.Exists(Db.Path)) problem = $"Yarış veritabanı klasörde bulunamadı: {Db.Path}";
        else if (!Directory.Exists(Path.Combine(folder, RaceFolder.ReaderDataDir))) problem = $"Yarışın ReaderData klasörü bulunamadı: {Path.Combine(folder, RaceFolder.ReaderDataDir)}";
        if (problem == _folderProblem) return problem;
        _folderProblem = problem;
        _liveLog?.SetPrimaryAvailable(problem is null);
        if (problem is not null)
        {
            _log.Error("YARIŞ KLASÖRÜ SORUNU: " + problem + $" Klasöre yazma durduruldu; veritabanı açık ve güvende, canlı ham kayıtlar geçici olarak {_liveLog?.FallbackDir} klasörüne yazılıyor.");
        }
        else _log.Info($"Yarış klasörü yeniden erişilebilir: {folder}.");
        try
        {
            FolderProblemChanged?.Invoke(problem);
        }
        catch (Exception ex)
        {
            _log.Error("Klasör sorunu bildirimi başarısız", ex);
        }
        return problem;
    }

    /// <summary>
    /// Revizyon 21: kullanıcı onayıyla yarış klasörünü onarır — klasör yerindeyse eksik alt klasörler ve metin dosyaları veritabanından yeniden
    /// yazılır, klasör sorunu sürerken geçici klasöre yazılan canlı ham kayıt dosyaları ReaderData'ya KOPYALANIR (geçici dosyalar silinmez).
    /// Klasörün kendisi yoksa onarılmaz (yeni boş yarış klasörü oluşturulmaz); <see cref="SaveSafeCopy"/> kullanılır.
    /// </summary>
    public void RepairRaceFolder()
    {
        EnsureWritable();
        if (RaceFolderPath is not { } folder) return;
        if (!Directory.Exists(folder) || !File.Exists(Db.Path))
        {
            throw new DirectoryNotFoundException($"Yarış klasörü yerinde değil: {folder}. Klasörü geri getirin ya da \"Güvenli kopya kaydet\" ile başka bir konuma kaydedin.");
        }
        RaceFolder.EnsureStructure(folder);
        int copied = _liveLog?.CopyFallbackInto(Path.Combine(folder, RaceFolder.ReaderDataDir)) ?? 0;
        SyncRaceFiles(checkConsistency: false);
        WriteQuickExportSafe();
        _log.Info($"Yarış klasörü onarıldı: {folder}. Geçici canlı kayıt dosyası kopyalanan: {copied}.");
        CheckFolderHealth();
    }

    /// <summary>
    /// Revizyon 21: açık yarışın tutarlı bir kopyasını (SQLite güvenli yedekleme) seçilen üst klasörde yeni bir yarış klasörü olarak kaydeder:
    /// YBT.db, metin dosyaları, erişilebilen ReaderData dosyaları ve geçici canlı kayıtlar. Açık yarış değişmez. Yeni YBT.db yolunu döner.
    /// </summary>
    public string SaveSafeCopy(string parentFolder)
    {
        string folder = RaceFolder.NewFolder(parentFolder, Name);
        RaceFolder.EnsureStructure(folder);
        string target = Path.Combine(folder, RaceFolder.DbFileName);
        Db.BackupTo(target);
        if (RaceFolderPath is { } own && Directory.Exists(Path.Combine(own, RaceFolder.ReaderDataDir)))
        {
            RaceFolder.CopyTree(Path.Combine(own, RaceFolder.ReaderDataDir), Path.Combine(folder, RaceFolder.ReaderDataDir));
        }
        _liveLog?.Flush();
        _liveLog?.CopyFallbackInto(Path.Combine(folder, RaceFolder.ReaderDataDir));
        using (var copy = EventDatabase.Open(target)) copy.SetSetting("event_id", Db.EventId);
        _log.Warn($"Yarışın güvenli kopyası kaydedildi: {folder} (açık yarış değişmedi).");
        return target;
    }

    private void MarkFilesDirty()
    {
        if (!_filesDirty) _filesDirtyUtc = DateTime.UtcNow;
        _filesDirty = true;
    }

    private void FolderTick()
    {
        if (_folderStopping || Interlocked.Exchange(ref _folderTickRunning, 1) == 1) return;
        try
        {
            if (IsBulkUpdating) return;
            var now = DateTime.UtcNow;
            // Revizyon 21: açık yarışın klasörü silindi / taşındıysa geçersiz konuma yazılmaz, klasör kendiliğinden yeniden oluşturulmaz.
            if (CheckFolderHealth() is not null) return;
            if (_filesDirty && (now - _filesDirtyUtc).TotalSeconds >= 1.5)
            {
                _filesDirty = false;
                SyncRaceFiles(checkConsistency: false);
            }
            if (_resultsDirty && (now - _lastQuickExportUtc) >= _options.QuickExportInterval)
            {
                _resultsDirty = false;
                WriteQuickExportSafe();
            }
            if (FolderBackupMinutes > 0 && (now - _lastFolderBackupUtc).TotalMinutes >= FolderBackupMinutes)
            {
                _lastFolderBackupUtc = now;
                Backup(Path.Combine(RaceFolderPath!, RaceFolder.BackupDir), FolderBackupKeep);
            }
            // İzleme olayı kaçsa da (ör. ağ / USB sürücüsü) ReaderData düzenli aralıklarla da taranır.
            if ((now - _lastSafetyScanUtc).TotalSeconds >= 20)
            {
                _lastSafetyScanUtc = now;
                RequestReaderDataScan(TimeSpan.Zero);
            }
        }
        catch (Exception ex)
        {
            _log.Error("Yarış klasörü bakım işlemi başarısız", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _folderTickRunning, 0);
        }
    }

    /// <summary>
    /// EventData.txt, Contestants.txt, TagMap.txt, EventSettings.txt ve YBT-Event.json'u veritabanından üretir; içerik değiştiyse güvenli
    /// biçimde yazar. <paramref name="checkConsistency"/>: diskteki dosya veritabanından farklıysa (elle değiştirilmiş / yarım kalmış) tutarsızlık
    /// kaydedilir ve dosyanın önceki hali Backup klasörüne kopyalanır (silinmez); ardından veritabanından yeniden yazılır. Dönen: farklı bulunanlar.
    /// </summary>
    public IReadOnlyList<string> SyncRaceFiles(bool checkConsistency)
    {
        if (RaceFolderPath is not { } folder || ReadOnly || !Directory.Exists(folder)) return [];
        var differences = new List<string>();
        var files = new (string Name, Func<EventRuntime, string> Make)[]
        {
            (RaceFolder.EventDataFile, RaceFiles.EventData), (RaceFolder.ContestantsFile, RaceFiles.Contestants), (RaceFolder.TagMapFile, RaceFiles.TagMap),
            (RaceFolder.EventSettingsFile, RaceFiles.EventSettings), (RaceFolder.ExtrasFile, RaceFiles.Extras),
        };
        // Revizyon 22: yerinde dönüştürülen eski yarışta kökteki özgün eski program dosyaları değiştirilmez (yetkili kaynak YBT.db).
        var originals = LegacyOriginalFiles();
        foreach (var (name, make) in files)
        {
            if (originals.Contains(name)) continue;
            string text = make(this);
            string path = Path.Combine(folder, name);
            if (_writtenFiles.TryGetValue(name, out string? last) && last == text && File.Exists(path)) continue;
            if (checkConsistency && File.Exists(path))
            {
                string disk;
                try
                {
                    disk = File.ReadAllText(path);
                }
                catch (IOException)
                {
                    disk = "";
                }
                if (Normalize(disk) != Normalize(text))
                {
                    differences.Add(name);
                    string keep = Path.Combine(folder, RaceFolder.BackupDir, "Onceki-Dosyalar", $"{Path.GetFileNameWithoutExtension(name)}-{DateTime.Now:yyyyMMdd-HHmmss}{Path.GetExtension(name)}");
                    Directory.CreateDirectory(Path.GetDirectoryName(keep)!);
                    if (!File.Exists(keep)) File.Copy(path, keep);
                }
            }
            RaceFolder.WriteTextAtomic(path, text);
            _writtenFiles[name] = text;
        }
        if (differences.Count > 0)
        {
            _log.Warn($"TUTARSIZLIK: yarış klasöründeki {string.Join(", ", differences)} veritabanıyla (YBT.db) uyuşmuyordu. Yetkili kaynak YBT.db; " +
                      "dosyalar yeniden yazıldı, önceki halleri Backup\\Onceki-Dosyalar klasöründe.", folder);
        }
        return differences;
    }

    private static string Normalize(string s) => s.Replace("\r\n", "\n").TrimStart('﻿').TrimEnd();

    /// <summary>
    /// Revizyon 21: yarışa yüklenen kaynak dosyanın (Tag List, başlangıç listesi) bir kopyasını yarış klasörünün Import klasörüne koyar.
    /// Özgün dosya değişmez; aynı içerik zaten varsa yeniden kopyalanmaz; var olan dosyanın üzerine yazılmaz. Hata yalnızca kaydedilir.
    /// </summary>
    public string? CopySourceToImport(string sourcePath)
    {
        if (RaceFolderPath is not { } folder || ReadOnly || !File.Exists(sourcePath)) return null;
        try
        {
            string dir = Path.Combine(folder, RaceFolder.ImportDir);
            Directory.CreateDirectory(dir);
            if (Path.GetFullPath(sourcePath).StartsWith(Path.GetFullPath(dir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return sourcePath;
            byte[] bytes = File.ReadAllBytes(sourcePath);
            string name = Path.GetFileName(sourcePath);
            foreach (string existing in Directory.EnumerateFiles(dir, "*" + Path.GetExtension(name), SearchOption.TopDirectoryOnly))
            {
                if (new FileInfo(existing).Length == bytes.Length && File.ReadAllBytes(existing).AsSpan().SequenceEqual(bytes)) return existing;
            }
            string target = Path.Combine(dir, name);
            if (File.Exists(target)) target = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(name)} {DateTime.Now:yyyyMMdd-HHmmss}{Path.GetExtension(name)}");
            File.WriteAllBytes(target, bytes);
            _log.Info($"Kaynak dosya yarış klasörüne kopyalandı: {sourcePath} → {RaceFolder.Relative(folder, target)}");
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn("Kaynak dosya Import klasörüne kopyalanamadı: " + sourcePath, ex.Message);
            return null;
        }
    }

    /// <summary>QuickExport.csv'yi güncel sonuçlarla yazar (her okumada değil; düzenli aralıklarla, kesinleştirmede ve kapanışta).</summary>
    public void WriteQuickExport()
    {
        if (RaceFolderPath is not { } folder || ReadOnly || !Directory.Exists(folder)) return;
        if (LegacyOriginalFiles().Contains(RaceFolder.QuickExportFile)) return; // özgün eski program sonucu korunur
        RaceFolder.WriteTextAtomic(Path.Combine(folder, RaceFolder.QuickExportFile), RaceFiles.QuickExport(this));
        _lastQuickExportUtc = DateTime.UtcNow;
    }

    private void WriteQuickExportSafe()
    {
        try
        {
            WriteQuickExport();
        }
        catch (Exception ex)
        {
            _log.Error("QuickExport.csv yazılamadı", ex);
        }
    }

    /// <summary>Klasör servislerini durdurur, son dosyaları yazar (kapanışta). Veritabanı burada kapatılmaz.</summary>
    private async Task StopFolderServicesAsync()
    {
        if (RaceFolderPath is null) return;
        _folderStopping = true;
        _watcher?.Dispose();
        _watcher = null;
        if (_scanTimer is { } st) await st.DisposeAsync().ConfigureAwait(false);
        if (_folderTimer is { } ft) await ft.DisposeAsync().ConfigureAwait(false);
        Task scan;
        lock (_scanChainGate) scan = _scanTask;
        try
        {
            await scan.WaitAsync(TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _log.Warn("Kapanış: ReaderData taraması 60 sn içinde bitmedi.");
        }
        _liveLog?.Dispose();
        if (ReadOnly || _liveLog is null || CheckFolderHealth() is not null) return;
        try
        {
            SyncRaceFiles(checkConsistency: false);
            WriteQuickExport();
            Db.Checkpoint();
        }
        catch (Exception ex)
        {
            _log.Error("Kapanış: yarış klasörü dosyaları yazılamadı", ex);
        }
    }

    // =====================================================================================================================
    //  Kurtarma
    // =====================================================================================================================

    /// <summary>
    /// Revizyon 21: yarış klasöründeki YBT.db açılamıyorsa (bozuk) kurtarır. Bozuk veritabanı silinmez, Backup\Bozuk-&lt;zaman&gt; klasörüne
    /// taşınır. Önce Backup klasöründeki en yeni sağlam yedek denenir ve ardından ReaderData'daki TÜM dosyalar (canlı kayıt dahil) yeniden
    /// taranır (yedekten sonraki geçişler mükerrer oluşturmadan eklenir). Yedek yoksa yarış EventData / Contestants / TagMap / YBT-Event.json
    /// ve ReaderData dosyalarından yeniden kurulur. Kurtarılamayan bilgiler raporlanır.
    /// </summary>
    public static RecoveryReport RecoverFolder(string folder, AppLog log, RuntimeOptions options, IProgress<int>? progress = null)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        string db = RaceFolder.DbPathIn(folder) ?? Path.Combine(folder, RaceFolder.DbFileName);
        // Revizyon 49: yarış başka bir YBT örneğinde açıksa veritabanı bozuk değildir; hiçbir dosya taşınmadan durulur (RaceLockedException).
        using (RaceLock.Acquire(db)) { }
        string damaged = Path.Combine(folder, RaceFolder.BackupDir, $"Bozuk-{DateTime.Now:yyyyMMdd-HHmmss}");
        for (int n = 2; Directory.Exists(damaged); n++) damaged = Path.Combine(folder, RaceFolder.BackupDir, $"Bozuk-{DateTime.Now:yyyyMMdd-HHmmss}-{n}");
        Directory.CreateDirectory(damaged);
        foreach (string suffix in new[] { "", "-wal", "-shm" })
        {
            if (File.Exists(db + suffix)) File.Move(db + suffix, Path.Combine(damaged, Path.GetFileName(db) + suffix));
        }
        log.Warn($"KURTARMA: {folder} yarış veritabanı açılamadı; bozuk dosya silinmedi, {damaged} klasörüne taşındı.");
        progress?.Report(5);

        var lost = new List<string>();
        var notes = new List<string>();
        string target = Path.Combine(folder, RaceFolder.DbFileName);
        var quiet = options.WithoutFolderServices();
        string? fromBackup = null;
        foreach (var candidate in Backups(folder))
        {
            try
            {
                var info = EventDatabase.Peek(candidate);
                if (info is null) continue;
                File.Copy(candidate, target);
                using (var test = EventDatabase.Open(target))
                {
                    if (test.QuickCheck() != "ok") throw new InvalidDataException("yedek bütünlük denetiminden geçmedi");
                }
                fromBackup = candidate;
                break;
            }
            catch (Exception ex)
            {
                notes.Add($"Yedek kullanılamadı: {Path.GetFileName(candidate)} — {ex.Message}");
                foreach (string suffix in new[] { "", "-wal", "-shm" })
                {
                    if (File.Exists(target + suffix)) File.Move(target + suffix, Path.Combine(damaged, "denenen-" + Path.GetFileName(candidate) + suffix));
                }
            }
        }
        progress?.Report(15);

        EventRuntime rt;
        ReaderDataScanResult? scan;
        if (fromBackup is not null)
        {
            rt = Open(target, log, quiet);
            DateTime when = File.GetLastWriteTime(fromBackup);
            notes.Add($"En yeni sağlam yedek kullanıldı: {Path.GetFileName(fromBackup)} ({when:yyyy-MM-dd HH:mm}).");
            lost.Add($"Yedek zamanından ({when:yyyy-MM-dd HH:mm}) sonra yapılan elle değişiklikler (sporcu bilgisi, manuel zaman, start saati, ayar) — ReaderData'da olmadıkları için geri gelmez.");
            scan = rt.ScanCoreWithProgress(allowWhenFinal: true, includeOwn: true, progress is null ? null : new Progress<int>(p => progress.Report(15 + p * 75 / 100)));
        }
        else
        {
            var settings = ReadKeyValues(Path.Combine(folder, RaceFolder.EventSettingsFile));
            string name = settings.GetValueOrDefault("YBT.EventName") is { Length: > 0 } n ? n : Path.GetFileName(folder);
            var cls = settings.GetValueOrDefault("YBT.DataClass") == "SIMULASYON" ? Timing.Protocol.DataClass.Sim : Timing.Protocol.DataClass.Real;
            rt = CreateNew(target, name, cls, log, quiet);
            if (settings.GetValueOrDefault("YBT.EventId") is { Length: > 0 } id) rt.Db.SetSetting("event_id", id);
            // Revizyon 36: yarışın genel Start Geçiş Penceresi EventSettings.txt'de saklanır; yoksa önceki kural (60:00), uydurulmaz.
            int window = int.TryParse(settings.GetValueOrDefault("YBT.StartWindowSeconds"), NumberStyles.None, CultureInfo.InvariantCulture, out int w) && w > 0 && w <= Racing.RaceEngine.MaxStartWindow.TotalSeconds
                ? w : (int)Racing.RaceEngine.LegacyStartWindow.TotalSeconds;
            rt.Db.SetSetting(StartWindowKey, window.ToString(CultureInfo.InvariantCulture));
            rt.Engine.StartWindow = TimeSpan.FromSeconds(window);
            notes.Add("Sağlam yedek bulunamadı; yarış klasördeki EventData / Contestants / TagMap / YBT-Event.json ve ReaderData dosyalarından yeniden kuruldu.");
            if (File.Exists(Path.Combine(folder, RaceFolder.EventDataFile)))
            {
                var report = rt.ImportLegacyFolder(folder, progress is null ? null : new Progress<int>(p => progress.Report(15 + p * 75 / 100)), recovery: true);
                notes.AddRange(report.Notes);
                rt.Db.SetSetting(LegacySourceKey, "");
                rt.ApplyExtras(Path.Combine(folder, RaceFolder.ExtrasFile), notes);
                scan = rt.LastLegacyScan;
            }
            else
            {
                lost.Add("EventData.txt yok: mesafeler, parkurlar ve resmi start saatleri kurtarılamadı.");
                scan = rt.ScanCoreWithProgress(true, true, null);
            }
            lost.Add("Manuel zamanlar, Tag List onay geçmişi, içe aktarma geçmişi, reader saat doğrulamaları ve Sistem Uyarıları kayıtları (metin dosyalarında tutulmaz).");
            if (!File.Exists(Path.Combine(folder, RaceFolder.ExtrasFile))) lost.Add("YBT-Event.json yok: Lap Time / Min-Max Lap / yarış grubu startları / reader ayarları kurtarılamadı.");
        }
        int athletes = rt.Engine.AthleteCount, races = rt.Engine.Races.Count;
        long raw = rt.Db.RawCount;
        rt.SyncRaceFiles(checkConsistency: false);
        rt.WriteQuickExport();
        rt.DisposeAsync().AsTask().GetAwaiter().GetResult();
        progress?.Report(100);
        log.Warn($"KURTARMA TAMAMLANDI: {folder}. Kaynak: {(fromBackup is null ? "metin dosyaları + ReaderData" : Path.GetFileName(fromBackup) + " + ReaderData")}. " +
                 $"Sporcu {athletes}, mesafe {races}, ham kayıt {raw}. Kurtarılamayan: {string.Join(" | ", lost)}");
        return new RecoveryReport(folder, target, fromBackup, damaged, athletes, races, raw, scan, lost, notes);
    }

    private ReaderDataScanResult? ScanCoreWithProgress(bool allowWhenFinal, bool includeOwn, IProgress<int>? progress)
    {
        if (ReaderDataPath is not { } dir) return null;
        lock (_scanLock) return ScanCore(dir, allowWhenFinal, includeOwn, progress);
    }

    /// <summary>Backup klasöründeki yedekler, en yenisi önce (bozuk kopyalar hariç).</summary>
    private static IEnumerable<string> Backups(string folder)
    {
        string dir = Path.Combine(folder, RaceFolder.BackupDir);
        if (!Directory.Exists(dir)) return [];
        return Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly)
            .Where(f => Path.GetExtension(f).Equals(EventDatabase.Extension, StringComparison.OrdinalIgnoreCase) || Path.GetExtension(f).Equals(".db", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTimeUtc);
    }

    private static Dictionary<string, string> ReadKeyValues(string path)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return map;
        foreach (string line in File.ReadAllLines(path))
        {
            if (line.TrimStart().StartsWith('\'')) continue;
            int i = line.IndexOf(',');
            if (i > 0) map[line[..i].Trim()] = line[(i + 1)..].Trim();
        }
        return map;
    }

    /// <summary>YBT-Event.json'daki YBT'ye özel ayarları (Lap Time, Min / Max Lap, düzen, grup startları) uygular. Yoksa / okunamazsa not düşer.</summary>
    private void ApplyExtras(string path, List<string> notes)
    {
        if (!File.Exists(path)) return;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            if (root.TryGetProperty("races", out var races))
            {
                foreach (var r in races.EnumerateArray())
                {
                    string name = r.GetProperty("name").GetString() ?? "";
                    if (Engine.Races.FirstOrDefault(x => Racing.Race.NameKey(x.Name) == Racing.Race.NameKey(name)) is not { } race) continue;
                    var updated = race with
                    {
                        LapType = Enum.TryParse<Racing.LapType>(r.GetProperty("lapType").GetString(), out var lt) ? lt : race.LapType,
                        SplitBase = Enum.TryParse<Racing.SplitBase>(r.GetProperty("splitBase").GetString(), out var sbase) ? sbase : race.SplitBase,
                        MinLapSeconds = r.GetProperty("minLapSeconds").GetInt32(),
                        MaxLapSeconds = r.GetProperty("maxLapSeconds").GetInt32(),
                        LapDistanceM = r.GetProperty("lapDistanceM").GetDouble(), // Revizyon 49: metre ondalıklı (43-C); GetInt32 "400.5"te kurtarmayı durduruyordu
                        Layout = Enum.TryParse<Racing.StartFinishLayout>(r.GetProperty("layout").GetString(), out var lay) ? lay : race.Layout,
                        Laps = Math.Max(1, r.GetProperty("laps").GetInt32()),
                        // Revizyon 36: mesafeye özel Start Geçiş Penceresi (eski YBT-Event.json dosyasında yok → genel değer).
                        StartWindowSeconds = r.TryGetProperty("startWindowSeconds", out var sw) && sw.TryGetInt32(out int swv) && swv >= 0 ? swv : race.StartWindowSeconds,
                    };
                    SaveRace(updated, approveFinal: true); // kurtarma: kayıtlı değer geri yüklenir (kullanıcı değişikliği değil)
                }
            }
            if (root.TryGetProperty("groups", out var groups))
            {
                foreach (var g in groups.EnumerateArray())
                {
                    string name = g.GetProperty("name").GetString() ?? "";
                    var group = Groups.FirstOrDefault(x => Racing.Race.NameKey(x.Name) == Racing.Race.NameKey(name)) ?? SaveGroup(new Racing.RaceGroup(0, name, 0));
                    if (g.GetProperty("gunTime").GetString() is { Length: > 0 } iso && DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out var gun))
                    {
                        SetGroupGun(group.Id, gun, "kurtarma (YBT-Event.json)");
                    }
                }
            }
            notes.Add("YBT-Event.json okundu: Lap Time / Min-Max Lap / düzen ve yarış grubu startları uygulandı.");
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException)
        {
            notes.Add("YBT-Event.json okunamadı (YBT'ye özel ayarlar uygulanmadı): " + ex.Message);
        }
    }
}
