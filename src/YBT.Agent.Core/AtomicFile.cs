using System.Text;
using System.Text.Json;

namespace Ybt.Agent.Core;

/// <summary>Revizyon 62: atomik dosya yazımı (geçici dosya + değiştirme) ve ortak JSON ayarları. Yarıda kalan yazım eski dosyayı bozmaz.</summary>
public static class AtomicFile
{
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static void WriteAllText(string path, string text)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        string temp = Path.Combine(dir, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            var bytes = new UTF8Encoding(false).GetBytes(text);
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        if (File.Exists(path)) File.Replace(temp, path, destinationBackupFileName: null, ignoreMetadataErrors: true);
        else File.Move(temp, path);
    }

    public static void WriteJson<T>(string path, T value) => WriteAllText(path, JsonSerializer.Serialize(value, Json));
}
