using System.Globalization;
using System.Runtime.InteropServices;

namespace Ybt.Server.Diagnostics;

/// <summary>Ölçüm sonucu. <see cref="Available"/> false ise değer okunamadı (<see cref="Detail"/> nedeni) — tahmin / sahte değer üretilmez.</summary>
public sealed record UsageMetric(bool Available, double? Percent, long? TotalBytes, long? UsedBytes, string Detail);

/// <summary>
/// Revizyon 58: sunucunun gerçek kaynak kullanımı (Dashboard). Linux'ta <c>/proc/stat</c> (işlemci, iki örnek arası fark), <c>/proc/meminfo</c>
/// (RAM: MemTotal − MemAvailable), <c>/proc/uptime</c> (sistem çalışma süresi); disk her işletim sisteminde <see cref="DriveInfo"/> ile uygulama
/// klasörünün bulunduğu bölüm. Okunamayan değer "ölçülemedi" olarak döner. Değerler 5 sn önbelleklenir. Sistem ayarı değiştirmez.
/// </summary>
public sealed class SystemMetrics
{
    private readonly Func<string, string?> _readFile;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly string _diskPath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (DateTime At, UsageMetric Cpu)? _cpuCache;

    public SystemMetrics(Func<string, string?>? readFile = null, Func<TimeSpan, CancellationToken, Task>? delay = null, string? diskPath = null)
    {
        _readFile = readFile ?? ReadProcFile;
        _delay = delay ?? Task.Delay;
        _diskPath = diskPath ?? AppContext.BaseDirectory;
    }

    private static string? ReadProcFile(string path)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) return null;
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // ---- işlemci

    public async Task<UsageMetric> CpuAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_cpuCache is { } c && DateTime.UtcNow - c.At < TimeSpan.FromSeconds(5)) return c.Cpu;
            var first = ParseCpu(_readFile("/proc/stat"));
            if (first is null) return Unavailable("İşlemci kullanımı ölçülemedi (/proc/stat okunamadı; yalnızca Linux).");
            await _delay(TimeSpan.FromMilliseconds(250), ct).ConfigureAwait(false);
            var second = ParseCpu(_readFile("/proc/stat"));
            if (second is null) return Unavailable("İşlemci kullanımı ölçülemedi.");
            double? percent = CpuPercent(first.Value, second.Value);
            var metric = percent is null
                ? Unavailable("İşlemci kullanımı ölçülemedi (örnekler arası fark yok).")
                : new UsageMetric(true, Math.Round(percent.Value, 1), null, null, $"{Environment.ProcessorCount} çekirdek; 250 ms örnek (/proc/stat).");
            _cpuCache = (DateTime.UtcNow, metric);
            return metric;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary><c>/proc/stat</c> ilk "cpu" satırı → (toplam, boşta). Boşta = idle + iowait.</summary>
    public static (ulong Total, ulong Idle)? ParseCpu(string? stat)
    {
        if (stat is null) return null;
        string? line = stat.Split('\n').FirstOrDefault(l => l.StartsWith("cpu ", StringComparison.Ordinal));
        if (line is null) return null;
        var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).ToArray();
        if (fields.Length < 4) return null;
        var values = new ulong[fields.Length];
        for (int i = 0; i < fields.Length; i++)
        {
            if (!ulong.TryParse(fields[i], NumberStyles.None, CultureInfo.InvariantCulture, out values[i])) return null;
        }
        // user nice system idle iowait irq softirq steal guest guest_nice — guest değerleri user / nice içinde zaten sayılır.
        ulong total = 0;
        for (int i = 0; i < Math.Min(values.Length, 8); i++) total += values[i];
        ulong idle = values[3] + (values.Length > 4 ? values[4] : 0);
        return (total, idle);
    }

    public static double? CpuPercent((ulong Total, ulong Idle) a, (ulong Total, ulong Idle) b)
    {
        if (b.Total <= a.Total || b.Idle < a.Idle) return null;
        double total = b.Total - a.Total, idle = b.Idle - a.Idle;
        return Math.Clamp((total - idle) / total * 100.0, 0, 100);
    }

    // ---- bellek

    public UsageMetric Memory()
    {
        var info = ParseMemInfo(_readFile("/proc/meminfo"));
        if (info is null) return Unavailable("RAM kullanımı ölçülemedi (/proc/meminfo okunamadı; yalnızca Linux).");
        long used = info.Value.Total - info.Value.Available;
        return new UsageMetric(true, Math.Round(used * 100.0 / info.Value.Total, 1), info.Value.Total, used, "Kullanılan = MemTotal − MemAvailable (/proc/meminfo).");
    }

    /// <summary><c>/proc/meminfo</c> → bayt cinsinden (MemTotal, MemAvailable). MemAvailable yoksa (çok eski çekirdek) null.</summary>
    public static (long Total, long Available)? ParseMemInfo(string? meminfo)
    {
        if (meminfo is null) return null;
        long? total = null, available = null;
        foreach (var line in meminfo.Split('\n'))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long kb)) continue;
            if (parts[0] == "MemTotal:") total = kb * 1024;
            else if (parts[0] == "MemAvailable:") available = kb * 1024;
        }
        return total is > 0 && available is >= 0 && available <= total ? (total.Value, available.Value) : null;
    }

    // ---- disk

    public UsageMetric Disk()
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(_diskPath)) ?? "/");
            if (!drive.IsReady || drive.TotalSize <= 0) return Unavailable("Disk kullanımı ölçülemedi (bölüm hazır değil).");
            long used = drive.TotalSize - drive.AvailableFreeSpace;
            return new UsageMetric(true, Math.Round(used * 100.0 / drive.TotalSize, 1), drive.TotalSize, used, $"Bölüm: {drive.Name} (program klasörü).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Unavailable($"Disk kullanımı ölçülemedi ({ex.GetType().Name}).");
        }
    }

    // ---- sistem çalışma süresi

    public TimeSpan? SystemUptime()
    {
        string? text = _readFile("/proc/uptime");
        if (text is null) return null;
        string first = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return double.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out double s) && s >= 0 ? TimeSpan.FromSeconds(s) : null;
    }

    private static UsageMetric Unavailable(string detail) => new(false, null, null, null, detail);
}
