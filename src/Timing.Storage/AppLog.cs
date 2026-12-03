using System.Globalization;
using System.Text;

namespace Timing.Storage;

public enum LogLevel
{
    Bilgi,
    Uyari,
    Hata,
}

public sealed record LogEntry(DateTime Time, LogLevel Level, string Message, string? Detail);

/// <summary>
/// Olay ve hata kayıtları. Her kayıt günlük dosyaya eklenir ve dinleyicilere bildirilir.
/// Dosyaya yazılamasa bile uygulama çalışmaya devam eder.
/// </summary>
public sealed class AppLog(string logsDir)
{
    private readonly Lock _gate = new();

    public event Action<LogEntry>? EntryAdded;

    public string LogsDir { get; } = logsDir;

    public void Info(string message) => Write(LogLevel.Bilgi, message, null);

    public void Warn(string message, string? detail = null) => Write(LogLevel.Uyari, message, detail);

    public void Error(string message, Exception? ex = null) => Write(LogLevel.Hata, message, ex?.ToString());

    public void Error(string message, string detail) => Write(LogLevel.Hata, message, detail);

    private void Write(LogLevel level, string message, string? detail)
    {
        var entry = new LogEntry(DateTime.Now, level, message, detail);
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(LogsDir);
                string path = Path.Combine(LogsDir, $"tcc-{entry.Time:yyyyMMdd}.log");
                var sb = new StringBuilder();
                sb.Append(entry.Time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
                sb.Append(" [").Append(level.ToString().ToUpperInvariant()).Append("] ").Append(message);
                if (!string.IsNullOrEmpty(detail))
                {
                    sb.Append(" | ").Append(detail.ReplaceLineEndings(" ⏎ "));
                }
                sb.AppendLine();
                File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception)
            {
                // Kayıt dosyasına yazılamaması okuma/kayıt işlemini durdurmamalı.
            }
        }
        try
        {
            EntryAdded?.Invoke(entry);
        }
        catch (Exception)
        {
        }
    }
}
