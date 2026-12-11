using Timing.App;
using Timing.Protocol;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 54: referans saat (NTP) ve reader saat toleransı. Referans uygulama geneldir (yarış dosyasına yazılmaz); yalnızca GERÇEK yarış açıkken
/// arka planda ölçülür (simülasyonda ağ sorgusu yapılmaz). Başarılı ölçüm 10 dakikada, başarısız ölçüm 1 dakikada bir yenilenir. İnternet yoksa
/// referans doğrulanmamış kalır, reader'lar yeşil gösterilmez; yerel okuma ve sonuç hesabı etkilenmez. Bilgisayar ve reader saati DEĞİŞTİRİLMEZ.
/// </summary>
public sealed partial class MainViewModel
{
    private ReferenceClock? _referenceClock;
    private string _referenceServers = "\u0000";
    private Task? _referenceTask;
    private DateTime _referenceNextUtc = DateTime.MinValue;
    private bool? _referenceLastOk;

    /// <summary>Tanılama / test: verilirse NTP yerine bu referans kullanılır ve kendiliğinden yenilenmez.</summary>
    internal ReferenceClock? ReferenceOverride { get; set; }

    public ReferenceClock? ReferenceClock => ReferenceOverride ?? _referenceClock;

    /// <summary>Referans saati hemen yeniden ölçer (Zamanı Eşitle penceresi). Simülasyonda ölçülmez.</summary>
    public async Task<bool> RefreshReferenceNowAsync()
    {
        if (ReferenceClock is not { } clock || Runtime is not { DataClass: DataClass.Real } rt) return false;
        bool ok = await clock.RefreshAsync().ConfigureAwait(true);
        LogReference(rt, clock, ok);
        _referenceNextUtc = DateTime.UtcNow + (ok ? TimeSpan.FromMinutes(10) : TimeSpan.FromMinutes(1));
        return ok;
    }

    private void TickReference(EventRuntime rt)
    {
        rt.ClockTolerance = TimeSpan.FromMilliseconds(Settings.ClockToleranceMs);
        rt.ReferenceZone = ReferenceZoneFromSettings();
        rt.AuditReaderClocks();   // Revizyon 71: bağlı reader saatleri 30 sn'de bir kendiliğinden denetlenir (yalnızca getdate)
        if (ReferenceOverride is { } fixedClock)
        {
            rt.ReferenceClock = fixedClock;
            return;
        }
        if (_referenceClock is null || _referenceServers != Settings.ReferenceTimeServers)
        {
            _referenceServers = Settings.ReferenceTimeServers;
            var servers = _referenceServers.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            _referenceClock = new ReferenceClock(new SntpTimeSource(), servers);
            _referenceNextUtc = DateTime.MinValue;
        }
        rt.ReferenceClock = _referenceClock;
        if (rt.DataClass != DataClass.Real) return;
        if (_referenceTask is { IsCompleted: false } || DateTime.UtcNow < _referenceNextUtc) return;
        var clock = _referenceClock;
        _referenceNextUtc = DateTime.UtcNow + TimeSpan.FromMinutes(1);
        _referenceTask = Task.Run(async () =>
        {
            try
            {
                bool ok = await clock.RefreshAsync().ConfigureAwait(false);
                _referenceNextUtc = DateTime.UtcNow + (ok ? TimeSpan.FromMinutes(10) : TimeSpan.FromMinutes(1));
                LogReference(rt, clock, ok);
            }
            catch (Exception ex)
            {
                rt.LogError("Referans saat (NTP) ölçülemedi; reader saatleri doğrulanmış sayılmaz.", ex);
            }
        });
    }

    private void LogReference(EventRuntime rt, ReferenceClock clock, bool ok)
    {
        if (_referenceLastOk == ok) return;
        _referenceLastOk = ok;
        if (ok) rt.LogInfo("Revizyon 54: " + clock.StatusText);
        else rt.LogWarn("Revizyon 54: referans saat doğrulanamadı — reader'lar yeşil gösterilmez; yerel okuma ve hesaplar çalışmaya devam eder.", clock.StatusText);
    }

    private TimeZoneInfo ReferenceZoneFromSettings()
    {
        if (Settings.TimeZoneId.Length == 0) return EventRuntime.TurkeyZone();
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(Settings.TimeZoneId);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // Ayarlardaki saat dilimi bu sistemde yok: referans Türkiye saati kalır (gösterim ayarı ayrıca uyarır).
            return EventRuntime.TurkeyZone();
        }
    }
}
