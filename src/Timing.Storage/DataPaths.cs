using Timing.Protocol;

namespace Timing.Storage;

/// <summary>
/// Uygulamanın yerel dosya düzeni (Revizyon 21).
///  • <see cref="RacesRoot"/>: yarış arşivi (varsayılan C:\YBT). İçinde YALNIZCA yarış klasörleri bulunur (her biri YBT.db + Export / Import /
///    ReaderData / Backup + metin dosyaları); program bu köke genel klasör ya da sistem dosyası yazmaz.
///  • <see cref="Root"/> / <see cref="DataRoot"/>: uygulama verisi (ayarlar, olay kayıtları, simülasyon yarışları, geçici kayıtlar,
///    eski tek dosyalık yarışların yedek / dışa aktarımı) — varsayılan %LOCALAPPDATA%\YBT, yarış arşivinden ayrı.
/// Gerçek ve simülasyon yarışları ayrı köklerde tutulur (simülasyon yarış arşivine yazılmaz).
/// </summary>
public sealed class DataPaths(string root, string? baseFolder = null, string? racesRoot = null)
{
    /// <summary>Varsayılan yarış arşivi: C:\YBT (yalnızca yarış klasörleri).</summary>
    public const string DefaultRoot = @"C:\YBT";

    /// <summary>Revizyon 21: uygulama verisinin varsayılan klasörü (ayarlar, kayıtlar, simülasyon, geçici kayıt).</summary>
    public static string DefaultAppRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YBT");

    /// <summary>0.7.9'a kadarki varsayılan klasör (Timing Control Center). Buradaki veriler taşınmaz, silinmez; yarışlar listede görünür.</summary>
    public static string LegacyRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TimingControlCenter");

    /// <summary>Çevrimdışı reader dosyaları (FSLS) için önerilen klasör: &lt;uygulama verisi&gt;\Offline (yarış arşivinde değil).</summary>
    public string OfflineDir => Path.Combine(Root, "Offline");

    /// <summary>Yarış listesine ayrıca eklenen eski veri kökleri (önceki sürümlerin tek dosyalık yarışları; dosyalar yerinde kalır).</summary>
    public IReadOnlyList<string> LegacyDataRoots { get; init; } = [];

    /// <summary>
    /// Revizyon 21: uygulama verisi klasörünü hazırlar (varsayılan %LOCALAPPDATA%\YBT). Ayar dosyası yoksa önceki sürümlerin klasörlerinden
    /// (0.8.x: C:\YBT\ayarlar.json, 0.7.x: eski kullanıcı klasörü) KOPYALANIR; eski dosyaların hiçbiri taşınmaz ya da silinmez.
    /// Yazılamıyorsa eski kullanıcı klasörüne dönülür. Dönen not günlüğe yazılmak içindir (yoksa null).
    /// </summary>
    public static (string Root, string? Note) PrepareDefaultRoot(string? appRoot = null, params string[] previousRoots)
    {
        string root = appRoot ?? DefaultAppRoot;
        string[] previous = previousRoots.Length > 0 ? previousRoots : [DefaultRoot, LegacyRoot];
        if (CheckWritableFolder(root) is { } problem)
        {
            string fallback = previous[^1];
            return (fallback, $"{root} kullanılamıyor ({problem}); eski veri klasörü kullanılıyor: {fallback}");
        }
        string target = Path.Combine(root, "ayarlar.json");
        if (File.Exists(target)) return (root, null);
        foreach (string old in previous)
        {
            string source = Path.Combine(old, "ayarlar.json");
            if (!File.Exists(source) || string.Equals(Path.GetFullPath(root), Path.GetFullPath(old), StringComparison.OrdinalIgnoreCase)) continue;
            File.Copy(source, target, overwrite: false);
            return (root, $"Ayarlar önceki sürümün klasöründen kopyalandı: {source} → {target} (eski dosyalar yerinde duruyor).");
        }
        return (root, null);
    }

    /// <summary>
    /// Revizyon 21: yarış arşivini (varsayılan C:\YBT) hazırlar — yoksa oluşturur, içine hiçbir dosya / klasör yazmaz. Kullanılamıyorsa
    /// uygulama verisi altındaki "Yarislar" klasörüne dönülür ve not döner.
    /// </summary>
    public static (string RacesRoot, string? Note) PrepareRacesRoot(string? racesRoot, string appRoot)
    {
        string wanted = string.IsNullOrWhiteSpace(racesRoot) ? DefaultRoot : racesRoot;
        if (CheckWritableFolder(wanted) is not { } problem) return (wanted, null);
        string fallback = Path.Combine(appRoot, "Yarislar");
        Directory.CreateDirectory(fallback);
        return (fallback, $"Yarış klasörü {wanted} kullanılamıyor ({problem}); yarışlar geçici olarak {fallback} altında tutulacak.");
    }

    public string Root { get; } = root;

    public string DataRoot { get; } = string.IsNullOrWhiteSpace(baseFolder) ? root : baseFolder;

    public string LogsDir => Path.Combine(Root, "kayitlar");

    public string SettingsPath => Path.Combine(Root, "ayarlar.json");

    /// <summary>Revizyon 45: yarışlardan bağımsız yerel cihaz envanteri (merkezi sunucu hazır olana kadar).</summary>
    public string InventoryPath => Path.Combine(Root, DeviceInventory.FileName);

    public string ExportDir => Path.Combine(DataRoot, "disa-aktarim");

    public string DefaultBackupDir => Path.Combine(DataRoot, "yedekler");

    /// <summary>
    /// Revizyon 21: yarış arşivi — yarış klasörleri ve eski program yarış klasörleri doğrudan bunun altında (varsayılan C:\YBT). Yarış Aç
    /// listesinin kaynağı bu klasördeki fiziksel klasörlerdir. Verilmezse (testler) &lt;veri&gt;\yarislar.
    /// </summary>
    public string RacesRoot { get; } = Path.GetFullPath(string.IsNullOrWhiteSpace(racesRoot) ? Path.Combine(string.IsNullOrWhiteSpace(baseFolder) ? root : baseFolder, "yarislar") : racesRoot);

    /// <summary>Revizyon 21: simülasyon yarış klasörleri gerçek yarış arşivinden ayrı (&lt;uygulama verisi&gt;\Simulasyon).</summary>
    public string SimRacesRoot => Path.Combine(DataRoot, "Simulasyon");

    /// <summary>Revizyon 21: açık yarışın klasörü bulunamazken gelen canlı ham kayıtların geçici klasörü (yarış arşivinde değil).</summary>
    public string TempRoot => Path.Combine(Root, "Gecici");

    /// <summary>Revizyon 21: yeni yarış klasörlerinin kökü (gerçek: Yarislar, simülasyon: Simulasyon).</summary>
    public string RaceFoldersRoot(DataClass dataClass) => dataClass == DataClass.Sim ? SimRacesRoot : RacesRoot;

    /// <summary>
    /// Revizyon 21: yeni yarış için standart klasörü oluşturur (Export, Import, ReaderData, Backup) ve klasördeki YBT.db yolunu döner.
    /// Aynı adda yarış varsa yeni klasör "Ad (2)" olur; mevcut yarışın üzerine yazılmaz.
    /// </summary>
    public string NewRaceFolderDb(string name, DataClass dataClass)
    {
        string folder = RaceFolder.NewFolder(RaceFoldersRoot(dataClass), name);
        RaceFolder.EnsureStructure(folder);
        return Path.Combine(folder, RaceFolder.DbFileName);
    }

    public string EventsDir(DataClass dataClass) => dataClass switch
    {
        DataClass.Real => Path.Combine(DataRoot, "yarislar", "gercek"),
        DataClass.Sim => Path.Combine(DataRoot, "yarislar", "simulasyon"),
        _ => throw new ArgumentOutOfRangeException(nameof(dataClass)),
    };

    public static string SafeFileName(string name)
    {
        string safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        if (safe.Length == 0) safe = "yaris";
        return safe.Length > 60 ? safe[..60] : safe;
    }

    /// <summary>Yarış adı için kullanılmamış bir dosya yolu üretir.</summary>
    public string NewEventPath(string name, DataClass dataClass)
    {
        string safe = SafeFileName(name);
        string dir = EventsDir(dataClass);
        string path = Path.Combine(dir, safe + EventDatabase.Extension);
        for (int i = 2; File.Exists(path); i++)
        {
            path = Path.Combine(dir, $"{safe} ({i}){EventDatabase.Extension}");
        }
        return path;
    }

    /// <summary>
    /// Revizyon 21: önceki sürümün tek dosyalık yarışını (.tcc) yeni yarış klasörüne GEÇİRİR: standart klasör oluşturulur, dosya (ve varsa
    /// WAL günlüğü) YBT.db olarak KOPYALANIR, kaynak yolu yeni veritabanına yazılır (listede bir daha görünmez). Kaynak dosya değiştirilmez,
    /// taşınmaz, silinmez. Yeni YBT.db yolunu döner.
    /// </summary>
    public string MigrateOldEvent(string oldPath)
    {
        var info = EventDatabase.Peek(oldPath) ?? throw new InvalidDataException("Seçilen dosya geçerli bir YBT yarış dosyası değil: " + oldPath);
        string target = NewRaceFolderDb(info.Name, info.DataClass);
        File.Copy(oldPath, target);
        if (File.Exists(oldPath + "-wal")) File.Copy(oldPath + "-wal", target + "-wal");
        using (var db = EventDatabase.Open(target))
        {
            db.SetSetting(EventDatabase.MigratedFromKey, Path.GetFullPath(oldPath));
            _ = db.EventId;
        }
        return target;
    }

    /// <summary>Bilinen klasörlerdeki tüm yarış dosyalarını (en yenisi önce) listeler.</summary>
    public List<EventInfo> ListEvents()
    {
        var list = new List<EventInfo>();
        var dirs = new List<string>();
        foreach (var dataClass in new[] { DataClass.Real, DataClass.Sim })
        {
            dirs.Add(EventsDir(dataClass));
            foreach (string legacy in LegacyDataRoots)
            {
                dirs.Add(Path.Combine(legacy, "yarislar", dataClass == DataClass.Real ? "gercek" : "simulasyon"));
            }
        }
        var old = new List<EventInfo>();
        foreach (string dir in dirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(dir)) continue;
            foreach (string file in Directory.GetFiles(dir, "*" + EventDatabase.Extension))
            {
                if (EventDatabase.Peek(file) is { } info) old.Add(info);
            }
        }
        // Revizyon 21: yarış klasörleri (YBT.db). Okunamayan (bozuk) veritabanı da listede görünür; açılırken kurtarma önerilir.
        foreach (string root in new[] { RacesRoot, SimRacesRoot }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (string folder in RaceFolder.FindRaceFolders(root))
            {
                string db = RaceFolder.DbPathIn(folder)!;
                list.Add(EventDatabase.Peek(db) ?? new EventInfo(db, Path.GetFileName(folder), root == SimRacesRoot ? DataClass.Sim : DataClass.Real,
                    File.GetCreationTimeUtc(db), Damaged: true));
            }
        }
        // Önceki sürümün tek dosyalık yarışları: yeni klasör yapısına geçirilmiş olanlar (meta "migrated_from") listelenmez.
        var migrated = list.Select(e => e.MigratedFrom).OfType<string>().Select(p => Path.GetFullPath(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        list.AddRange(old.Where(e => !migrated.Contains(Path.GetFullPath(e.Path))));
        return [.. list.OrderByDescending(e => e.CreatedUtc)];
    }

    /// <summary>Klasöre yazılabildiğini küçük bir deneme dosyasıyla doğrular. Sorun varsa açıklama döner.</summary>
    public static string? CheckWritableFolder(string folder)
    {
        try
        {
            if (!Path.IsPathFullyQualified(folder)) return "Tam klasör yolu girin (ör. D:\\TimingVeri).";
            Directory.CreateDirectory(folder);
            string probe = Path.Combine(folder, ".tcc-yazma-denemesi-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return null;
        }
        catch (Exception ex)
        {
            return "Klasöre yazılamıyor: " + ex.Message;
        }
    }
}

/// <summary>Yarış dosyası yedekleri: zaman damgalı kopyalar, eski yedeklerin seyreltilmesi ve geri yükleme.</summary>
public static class BackupManager
{
    /// <summary>
    /// Açık yarışın tutarlı bir yedeğini alır ve dosya yolunu döner. Aynı saniyede alınmış bir yedek varsa üzerine yazılmaz; ada sıra eki
    /// (<c>_2</c>, <c>_3</c> …) eklenir (Revizyon 29: aynı saniyede ikinci yedek "Yedek dosyası zaten var" hatasıyla işlemi durduruyordu).
    /// Ek, sıralamada eklenmemiş addan sonra gelir; <see cref="Prune"/> en yenileri doğru seçer.
    /// </summary>
    public static string Create(EventDatabase db, string backupDir, DateTime now, bool safety = false)
    {
        string stem = $"{DataPaths.SafeFileName(db.Name)}_{EventDatabase.ClassName(db.DataClass)}_{(safety ? SafetyMarker : "")}{now:yyyyMMdd_HHmmss}";
        string path = Path.Combine(backupDir, stem + EventDatabase.Extension);
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(backupDir, $"{stem}_{n}{EventDatabase.Extension}");
        db.BackupTo(path);
        return path;
    }

    /// <summary>
    /// Revizyon 49: işlem öncesi güvenlik yedeğinin ad işareti. Bu yedekler <see cref="Prune"/> ile SİLİNMEZ (önceden aynı ad önekiyle düzenli
    /// yedeklerle birlikte seyreltiliyor, birkaç düzenli yedekten sonra geri dönüş noktası kayboluyordu).
    /// </summary>
    public const string SafetyMarker = "islem-oncesi_";

    /// <summary>Aynı yarışın en yeni <paramref name="keep"/> düzenli yedeği dışındakileri siler (işlem öncesi güvenlik yedekleri hariç). Silinen sayısını döner.</summary>
    /// <param name="protect">Az önce alınan yedek: hiçbir durumda silinmez (Revizyon 49: aynı saniyede birden çok yedek alınınca ad sırası
    /// yeni yedeği en eskiymiş gibi gösterip siliyordu).</param>
    public static int Prune(EventDatabase db, string backupDir, int keep, string? protect = null)
    {
        if (!Directory.Exists(backupDir)) return 0;
        string prefix = $"{DataPaths.SafeFileName(db.Name)}_{EventDatabase.ClassName(db.DataClass)}_";
        var files = Directory.GetFiles(backupDir, prefix + "*" + EventDatabase.Extension)
            .Where(f => !Path.GetFileName(f).StartsWith(prefix + SafetyMarker, StringComparison.Ordinal))
            .Where(f => protect is null || !string.Equals(Path.GetFullPath(f), Path.GetFullPath(protect), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTimeUtc).ThenByDescending(f => f, StringComparer.Ordinal).ToList();
        // Korunan yeni yedek de tutulan sayıya dahildir; en az bir yedek her zaman kalır.
        int keepOthers = protect is null ? Math.Max(1, keep) : Math.Max(0, keep - 1);
        int deleted = 0;
        foreach (string file in files.Skip(keepOthers))
        {
            try
            {
                File.Delete(file);
                deleted++;
            }
            catch (IOException)
            {
                // Kullanımdaki eski yedek bu sefer silinemedi; bir sonraki seyreltmede yeniden denenir. Hiçbir yedek kaybolmaz.
            }
        }
        return deleted;
    }

    /// <summary>
    /// Yedeği yeni bir yarış dosyası olarak geri yükler. Var olan hiçbir yarış dosyasının üzerine yazmaz;
    /// veri sınıfı yedekteki sınıftır ve ona ait klasöre konur. Yeni dosyanın yolunu döner.
    /// </summary>
    public static string Restore(string backupPath, DataPaths paths)
    {
        var info = EventDatabase.Peek(backupPath) ?? throw new InvalidDataException("Seçilen dosya geçerli bir yarış yedeği değil.");
        // Revizyon 21: geri yüklenen yarış kendi yarış klasörüne (yarış arşivi) konur.
        string target = paths.NewRaceFolderDb(info.Name + " (geri yüklenen)", info.DataClass);
        File.Copy(backupPath, target, overwrite: false);
        // Geri yüklenen kopya ayrı bir yarıştır: benzersiz sistem kimliği yenilenir (kaynak yarışla karışmaz).
        using (var db = EventDatabase.Open(target)) db.SetSetting("event_id", Guid.NewGuid().ToString("D"));
        return target;
    }

    public static long FolderSize(string dir) =>
        Directory.Exists(dir) ? new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
}
