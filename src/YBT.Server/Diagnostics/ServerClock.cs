using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Ybt.Server.Diagnostics;

/// <summary>Revizyon 56: sunucu sürümü (tek kaynak: Timing.Desktop.csproj Version + YbtRevision; derlemede okunur).</summary>
public static class ServerVersion
{
    private static readonly Assembly Self = typeof(ServerVersion).Assembly;

    public static string Version { get; } =
        (Self.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    public static string Revision { get; } =
        Self.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "YbtRevision")?.Value ?? "";
}

/// <summary>Sunucu sistem saatinin NTP eşitleme durumu (doğrulanamazsa null — "eşitli" gösterilmez).</summary>
public sealed record ClockSyncInfo(bool? Synchronized, string Detail);

/// <summary>
/// Revizyon 56: sunucunun çalışma süresi ve UTC referans zamanı. Zaman sunucunun sistem saatidir (UTC); sistem saatinin NTP ile eşitli olup olmadığı
/// Linux'ta <c>timedatectl</c> ile okunur (60 sn önbellek). Okunamazsa "doğrulanmadı" — eşitli varsayılmaz. Sunucu saati DEĞİŞTİRMEZ.
/// </summary>
public sealed class ServerClock
{
    private readonly Stopwatch _uptime = Stopwatch.StartNew();
    private readonly Func<CancellationToken, Task<ClockSyncInfo>> _probe;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ClockSyncInfo? _cached;
    private DateTime _cachedAt;

    public ServerClock(Func<CancellationToken, Task<ClockSyncInfo>>? probe = null)
    {
        StartedUtc = DateTime.UtcNow;
        _probe = probe ?? (ct => ProbeAsync(Environment.GetEnvironmentVariable, File.Exists, ct));
    }

    /// <summary>
    /// Revizyon 60: süreç bir container'da mı (Microsoft .NET imajlarının <c>DOTNET_RUNNING_IN_CONTAINER</c> değişkeni ya da Docker'ın
    /// <c>/.dockerenv</c> dosyası). Container'da systemd / timedatectl yoktur; saat ana makinenin (Docker Desktop / WSL çekirdeği) saatidir.
    /// </summary>
    public static bool IsContainer(Func<string, string?> environment, Func<string, bool> fileExists) =>
        string.Equals(environment("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase) || fileExists("/.dockerenv");

    /// <summary>Kurulum türüne göre saat denetimi: container'da timedatectl ÇAĞRILMAZ (yok) ve NTP eşitlemesi doğrulanmış sayılmaz.</summary>
    public static Task<ClockSyncInfo> ProbeAsync(Func<string, string?> environment, Func<string, bool> fileExists, CancellationToken ct)
    {
        if (IsContainer(environment, fileExists))
        {
            return Task.FromResult(new ClockSyncInfo(null,
                "Doğrulanmadı — Docker container: saat ana makineden (Docker Desktop / WSL) gelir, container içinden NTP eşitlemesi denetlenemez. " +
                "Gösterilen UTC saati sunucunun saatidir; ana makinenin saat eşitlemesini Windows'ta denetleyin."));
        }
        return ProbeTimedatectlAsync(ct);
    }

    public DateTime StartedUtc { get; }

    public TimeSpan Uptime => _uptime.Elapsed;

    public static DateTime UtcNow => DateTime.UtcNow;

    public async Task<ClockSyncInfo> GetSyncAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_cached is not null && DateTime.UtcNow - _cachedAt < TimeSpan.FromSeconds(60)) return _cached;
            _cached = await _probe(ct).ConfigureAwait(false);
            _cachedAt = DateTime.UtcNow;
            return _cached;
        }
        finally
        {
            _gate.Release();
        }
    }

    public static string UptimeText(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays} gün {t.Hours:00}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";

    private static async Task<ClockSyncInfo> ProbeTimedatectlAsync(CancellationToken ct)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) return new ClockSyncInfo(null, "Doğrulanmadı (yalnızca Linux'ta timedatectl ile okunur).");
        try
        {
            var psi = new ProcessStartInfo("timedatectl", "show --property=NTPSynchronized --value")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            };
            using var p = Process.Start(psi);
            if (p is null) return new ClockSyncInfo(null, "Doğrulanmadı (timedatectl başlatılamadı).");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            string output = (await p.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false)).Trim();
            await p.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return output switch
            {
                "yes" => new ClockSyncInfo(true, "Sistem saati NTP ile eşitli (timedatectl)."),
                "no" => new ClockSyncInfo(false, "Sistem saati NTP ile EŞİTLİ DEĞİL (timedatectl)."),
                _ => new ClockSyncInfo(null, "Doğrulanmadı (timedatectl yanıtı tanınmadı)."),
            };
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or OperationCanceledException or IOException)
        {
            return new ClockSyncInfo(null, $"Doğrulanmadı (timedatectl okunamadı: {ex.GetType().Name}).");
        }
    }
}
