using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace Ybt.Server.Logging;

/// <summary>
/// Revizyon 56: günlük dosyası (konsol / systemd journal'a ek). Klasör: <c>Ybt:Logging:Directory</c>, yoksa systemd <c>LogsDirectory=</c>'nin verdiği
/// <c>$LOGS_DIRECTORY</c>, yoksa uygulama klasöründe <c>logs</c>. Günlük dosya <c>ybt-server-YYYYMMDD.log</c> (UTC tarih); <see cref="RetentionDays"/>
/// günden eski YALNIZCA bu adla başlayan dosyalar silinir. Klasöre yazılamazsa dosya günlüğü kapanır, sunucu çalışmaya devam eder (konsola yazılır).
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    public const string Prefix = "ybt-server-";
    public const int RetentionDays = 30;

    private readonly object _lock = new();
    private readonly ConcurrentDictionary<string, FileLogger> _loggers = new();
    private readonly LogLevel _minimum;
    private string? _currentDay;
    private StreamWriter? _writer;
    private bool _disabled;

    public FileLoggerProvider(string directory, LogLevel minimum = LogLevel.Information)
    {
        Directory = directory;
        _minimum = minimum;
    }

    public string Directory { get; }

    /// <summary>Dosya günlüğü kapandıysa nedeni (yazılamayan klasör).</summary>
    public string? DisabledReason { get; private set; }

    public static string ResolveDirectory(IConfiguration config) =>
        config["Ybt:Logging:Directory"] is { Length: > 0 } configured ? configured
        : Environment.GetEnvironmentVariable("LOGS_DIRECTORY") is { Length: > 0 } systemd ? systemd.Split(':')[0]
        : Path.Combine(AppContext.BaseDirectory, "logs");

    public ILogger CreateLogger(string categoryName) => _loggers.GetOrAdd(categoryName, name => new FileLogger(this, name));

    internal bool IsEnabled(LogLevel level) => !_disabled && level >= _minimum && level != LogLevel.None;

    internal void Write(string category, LogLevel level, string message, Exception? ex)
    {
        var now = DateTime.UtcNow;
        var line = new StringBuilder()
            .Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)).Append(' ')
            .Append(Level(level)).Append(' ')
            .Append(category).Append(": ").Append(message);
        if (ex is not null) line.AppendLine().Append(ex);
        lock (_lock)
        {
            if (_disabled) return;
            try
            {
                string day = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                if (_writer is null || day != _currentDay)
                {
                    _writer?.Dispose();
                    System.IO.Directory.CreateDirectory(Directory);
                    _writer = new StreamWriter(new FileStream(Path.Combine(Directory, Prefix + day + ".log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
                        new UTF8Encoding(false)) { AutoFlush = true };
                    _currentDay = day;
                    Prune(now);
                }
                _writer.WriteLine(line.ToString());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _disabled = true;
                DisabledReason = $"Günlük klasörüne yazılamadı ({Directory}): {e.GetType().Name}. Kayıtlar yalnızca konsola / systemd journal'a yazılıyor.";
                Console.Error.WriteLine(DisabledReason);
            }
        }
    }

    private void Prune(DateTime now)
    {
        foreach (var file in System.IO.Directory.EnumerateFiles(Directory, Prefix + "*.log"))
        {
            if (now - File.GetLastWriteTimeUtc(file) <= TimeSpan.FromDays(RetentionDays)) continue;
            try
            {
                File.Delete(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Silinemeyen eski günlük (başka süreç tutuyor / izin): yazmayı engellemez, bir sonraki gün yeniden denenir.
                Console.Error.WriteLine($"Eski günlük silinemedi: {Path.GetFileName(file)} ({e.GetType().Name}).");
            }
        }
    }

    private static string Level(LogLevel level) => level switch
    {
        LogLevel.Trace => "IZ  ",
        LogLevel.Debug => "AYIK",
        LogLevel.Information => "BILGI",
        LogLevel.Warning => "UYARI",
        LogLevel.Error => "HATA",
        _ => "KRITIK",
    };

    public void Dispose()
    {
        lock (_lock)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    private sealed class FileLogger(FileLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => owner.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            owner.Write(category, logLevel, formatter(state, exception), exception);
        }
    }
}
