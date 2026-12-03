using Timing.Protocol;

namespace Timing.Storage;

/// <summary>
/// Uygulamanın yerel dosya düzeni.
///  • <see cref="Root"/>: ayarlar ve olay kayıtları (her zaman kullanıcının yerel klasöründe).
///  • <see cref="DataRoot"/>: yarış dosyaları, yedekler, dışa aktarım (Ayarlar → Ana veri klasörü ile değiştirilebilir).
/// Gerçek ve simülasyon yarış dosyaları ayrı klasörlerde tutulur.
/// </summary>
public sealed class DataPaths(string root, string? baseFolder = null)
{
    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TimingControlCenter");

    public string Root { get; } = root;

    public string DataRoot { get; } = string.IsNullOrWhiteSpace(baseFolder) ? root : baseFolder;

    public string LogsDir => Path.Combine(Root, "kayitlar");

    public string SettingsPath => Path.Combine(Root, "ayarlar.json");

    public string ExportDir => Path.Combine(DataRoot, "disa-aktarim");

    public string DefaultBackupDir => Path.Combine(DataRoot, "yedekler");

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

    /// <summary>Bilinen klasörlerdeki tüm yarış dosyalarını (en yenisi önce) listeler.</summary>
    public List<EventInfo> ListEvents()
    {
        var list = new List<EventInfo>();
        foreach (var dataClass in new[] { DataClass.Real, DataClass.Sim })
        {
            string dir = EventsDir(dataClass);
            if (!Directory.Exists(dir)) continue;
            foreach (string file in Directory.GetFiles(dir, "*" + EventDatabase.Extension))
            {
                if (EventDatabase.Peek(file) is { } info) list.Add(info);
            }
        }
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
    /// <summary>Açık yarışın tutarlı bir yedeğini alır ve dosya yolunu döner.</summary>
    public static string Create(EventDatabase db, string backupDir, DateTime now)
    {
        string name = $"{DataPaths.SafeFileName(db.Name)}_{EventDatabase.ClassName(db.DataClass)}_{now:yyyyMMdd_HHmmss}{EventDatabase.Extension}";
        string path = Path.Combine(backupDir, name);
        db.BackupTo(path);
        return path;
    }

    /// <summary>Aynı yarışın en yeni <paramref name="keep"/> yedeği dışındakileri siler. Silinen sayısını döner.</summary>
    public static int Prune(EventDatabase db, string backupDir, int keep)
    {
        if (!Directory.Exists(backupDir)) return 0;
        string prefix = $"{DataPaths.SafeFileName(db.Name)}_{EventDatabase.ClassName(db.DataClass)}_";
        var files = Directory.GetFiles(backupDir, prefix + "*" + EventDatabase.Extension).OrderByDescending(f => f, StringComparer.Ordinal).ToList();
        int deleted = 0;
        foreach (string file in files.Skip(Math.Max(1, keep)))
        {
            try
            {
                File.Delete(file);
                deleted++;
            }
            catch (IOException)
            {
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
        string target = paths.NewEventPath(info.Name + " (geri yüklenen)", info.DataClass);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(backupPath, target, overwrite: false);
        return target;
    }

    public static long FolderSize(string dir) =>
        Directory.Exists(dir) ? new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
}
