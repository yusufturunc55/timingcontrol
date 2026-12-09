using System.Text;

namespace Ybt.Agent.Core;

/// <summary>
/// Revizyon 62: Agent / Client günlüğü (<c>Logs\agent-YYYYMMDD.log</c>). Satır başına zaman + düzey. Anahtar / parola YAZILMAZ
/// (çağıranlar bu tür değerleri hiç vermez). Yazılamayan günlük programı durdurmaz.
/// </summary>
public sealed class AgentLog(string folder, string prefix = "agent")
{
    private readonly object _gate = new();

    public string Folder { get; } = folder;

    public string CurrentFile => Path.Combine(Folder, $"{prefix}-{DateTime.Now:yyyyMMdd}.log");

    public void Info(string message) => Write("BILGI", message);

    public void Warn(string message) => Write("UYARI", message);

    public void Error(string message, Exception? ex = null) =>
        Write("HATA", ex is null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex.StackTrace}");

    private void Write(string level, string message)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(CurrentFile, line, new UTF8Encoding(false));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Günlük yazılamıyor (disk dolu / izin): Agent çalışmayı sürdürür; konsolda görünür.
                Console.Error.Write(line);
            }
        }
    }

    /// <summary>Son <paramref name="max"/> satır (en yeni dosyalardan).</summary>
    public IReadOnlyList<string> Tail(int max)
    {
        var lines = new List<string>();
        if (!Directory.Exists(Folder)) return lines;
        foreach (var file in Directory.GetFiles(Folder, prefix + "-*.log").OrderByDescending(f => f, StringComparer.Ordinal))
        {
            string[] content;
            try
            {
                using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(fs, Encoding.UTF8);
                content = reader.ReadToEnd().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            }
            catch (IOException)
            {
                continue;
            }
            lines.InsertRange(0, content);
            if (lines.Count >= max) break;
        }
        return lines.Count > max ? lines.GetRange(lines.Count - max, max) : lines;
    }
}
