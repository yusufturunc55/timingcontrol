namespace Timing.Storage;

/// <summary>
/// Revizyon 21: standart, taşınabilir yarış klasörü. Her yarış kendi klasöründedir; klasör içindeki yollar göreli tutulur:
/// <code>
/// &lt;Yarislar&gt;\&lt;Yarış Adı&gt;\
///     Export\  Import\  ReaderData\  Backup\
///     Contestants.txt  EventData.txt  EventSettings.txt  TagMap.txt  QuickExport.csv  YBT-Event.json
///     YBT.db   (yarışın ana ve yetkili veri kaynağı, SQLite)
/// </code>
/// Klasör bir başka bilgisayara (USB) bütünüyle kopyalanıp Yarış Aç ile açılabilir.
/// </summary>
public static class RaceFolder
{
    public const string DbFileName = "YBT.db";
    public const string ExportDir = "Export";
    public const string ImportDir = "Import";
    public const string ReaderDataDir = "ReaderData";
    public const string BackupDir = "Backup";
    public const string EventDataFile = "EventData.txt";
    public const string EventSettingsFile = "EventSettings.txt";
    public const string ContestantsFile = "Contestants.txt";
    public const string TagMapFile = "TagMap.txt";
    public const string QuickExportFile = "QuickExport.csv";
    /// <summary>YBT'ye özel, eski programda karşılığı olmayan alanlar (sürümlü JSON).</summary>
    public const string ExtrasFile = "YBT-Event.json";

    public static IReadOnlyList<string> SubFolders { get; } = [ExportDir, ImportDir, ReaderDataDir, BackupDir];

    /// <summary>Veritabanı dosyası bir yarış klasörünün YBT.db dosyasıysa klasörü, değilse (eski tek dosyalık .tcc yarışı) null döner.</summary>
    public static string? FolderOf(string dbPath) =>
        string.Equals(Path.GetFileName(dbPath), DbFileName, StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(Path.GetFullPath(dbPath)) : null;

    /// <summary>Klasörde YBT.db var mı (büyük / küçük harf duyarsız)?</summary>
    public static bool IsRaceFolder(string folder) => DbPathIn(folder) is not null;

    /// <summary>Klasördeki YBT.db dosyasının yolu (büyük / küçük harf duyarsız); yoksa null.</summary>
    public static string? DbPathIn(string folder)
    {
        if (!Directory.Exists(folder)) return null;
        string direct = Path.Combine(folder, DbFileName);
        if (File.Exists(direct)) return direct;
        return Directory.EnumerateFiles(folder, "*.db", SearchOption.TopDirectoryOnly)
            .FirstOrDefault(f => string.Equals(Path.GetFileName(f), DbFileName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Alt klasörleri (Export, Import, ReaderData, Backup) oluşturur; var olanlara dokunmaz.</summary>
    public static void EnsureStructure(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (string sub in SubFolders) Directory.CreateDirectory(Path.Combine(folder, sub));
    }

    /// <summary>
    /// Yarış adı için kullanılmamış klasörü OLUŞTURUR ve yolunu döner (aynı adda klasör varsa "Ad (2)", "Ad (3)"…; ad böylece ayrılır).
    /// Var olan klasörün üzerine yazılmaz.
    /// </summary>
    public static string NewFolder(string parent, string name)
    {
        string safe = DataPaths.SafeFileName(name).TrimEnd('.', ' ');
        if (safe.Length == 0) safe = "yaris";
        string path = Path.Combine(parent, safe);
        for (int i = 2; Directory.Exists(path) || File.Exists(path); i++) path = Path.Combine(parent, $"{safe} ({i})");
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Revizyon 21: yarış klasöründe eksik standart parçalar (alt klasörler, metin dosyaları); tamamsa boş.</summary>
    public static List<string> MissingParts(string folder)
    {
        var missing = new List<string>();
        if (!Directory.Exists(folder)) return [folder];
        if (DbPathIn(folder) is null) missing.Add(DbFileName);
        missing.AddRange(SubFolders.Where(s => !Directory.Exists(Path.Combine(folder, s))));
        missing.AddRange(new[] { EventDataFile, EventSettingsFile, ContestantsFile, TagMapFile }.Where(f => !File.Exists(Path.Combine(folder, f))));
        return missing;
    }

    /// <summary>Klasörü (alt klasörleriyle) kopyalar; hedefte var olan dosyanın üzerine yazmaz. Dosya tarihleri korunur.</summary>
    public static void CopyTree(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, dir)));
        }
        foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            if (file.EndsWith(RaceLock.Extension, StringComparison.OrdinalIgnoreCase)) continue; // açık yarışın kilidi kopyalanmaz (okunamaz)
            string dest = Path.Combine(target, Path.GetRelativePath(source, file));
            if (File.Exists(dest)) continue;
            File.Copy(file, dest);
            File.SetLastWriteTimeUtc(dest, File.GetLastWriteTimeUtc(file));
        }
    }

    /// <summary>
    /// Kökün altında (en fazla <paramref name="maxDepth"/> düzey) YBT.db içeren yarış klasörlerini bulur. Backup / Export / Import /
    /// ReaderData klasörlerine inilmez. Erişilemeyen klasörler atlanır.
    /// </summary>
    public static List<string> FindRaceFolders(string root, int maxDepth = 3)
    {
        var found = new List<string>();
        if (!Directory.Exists(root)) return found;
        void Walk(string dir, int depth)
        {
            IEnumerable<string> subs;
            try
            {
                subs = Directory.GetDirectories(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }
            foreach (string sub in subs.Order(StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileName(sub);
                if (SubFolders.Any(s => string.Equals(s, name, StringComparison.OrdinalIgnoreCase))) continue;
                if (IsRaceFolder(sub))
                {
                    found.Add(sub);
                    continue;
                }
                if (depth < maxDepth) Walk(sub, depth + 1);
            }
        }
        Walk(root, 1);
        return found;
    }

    /// <summary>
    /// Revizyon 41: boş / yapılandırılmamış yarış klasörü — YBT.db, eski program EventData.txt ya da önceki sürüm .tcc dosyası YOK; klasörün kökünde
    /// hiç dosya yok ve alt klasörlerin tamamı standart yarış alt klasörleri (Export / Import / ReaderData / Backup; içerikleri olabilir).
    /// Yarış Aç'ta "[Kurulmamış]" listelenir; açılınca klasörde (yerinde) YBT.db oluşturulur ve kurulum sihirbazı başlar. Başka hiçbir klasör sayılmaz.
    /// </summary>
    public static bool IsUnconfiguredFolder(string folder)
    {
        try
        {
            if (!Directory.Exists(folder) || IsRaceFolder(folder)) return false;
            if (Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly).Any()) return false;
            return Directory.EnumerateDirectories(folder).All(d => SubFolders.Any(s => string.Equals(s, Path.GetFileName(d), StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Revizyon 41: kökün DOĞRUDAN altındaki boş / yapılandırılmamış yarış klasörleri (<see cref="IsUnconfiguredFolder"/>). Alt düzeylere inilmez.</summary>
    public static List<string> FindUnconfiguredFolders(string root)
    {
        if (!Directory.Exists(root)) return [];
        try
        {
            return [.. Directory.GetDirectories(root).Where(IsUnconfiguredFolder).Order(StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Klasöre göre göreli yol (ayırıcı her zaman '\'); klasör dışındaysa tam yol.</summary>
    public static string Relative(string folder, string path)
    {
        string rel = Path.GetRelativePath(folder, path);
        return rel.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(rel) ? Path.GetFullPath(path) : rel.Replace('/', '\\');
    }

    /// <summary>
    /// Metni dosyaya güvenli yazar: önce geçici dosyaya, sonra yerine konur (yarıda kesilen yazma eski içeriği bozmaz).
    /// UTF-8 BOM'lu yazılır (eski program dosyalarındaki gibi).
    /// </summary>
    public static void WriteTextAtomic(string path, string text)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        string temp = Path.Combine(dir, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N")[..8] + ".yaziliyor");
        File.WriteAllText(temp, text, new System.Text.UTF8Encoding(true));
        try
        {
            if (File.Exists(path)) File.Replace(temp, path, null, ignoreMetadataErrors: true);
            else File.Move(temp, path);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
