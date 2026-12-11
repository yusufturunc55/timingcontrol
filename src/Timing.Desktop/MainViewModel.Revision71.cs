using Timing.App;
using Timing.Clock;
using Timing.Protocol;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 71: merkezi cihaz durumunun program genelindeki tek kaynağı (10 sn'de bir, arka planda). Saha bilgisayarlarındaki (YBT Agent) reader'lar
/// bütün YBT.exe ekranlarında merkezin bildirdiği renkle görünür; bilgi alınamaz ya da <see cref="CentralStatusMaxAge"/>'den eskiyse kullanılmaz
/// (eski yeşil gösterilmez). Ana makineye doğrudan bağlı reader'lar sunucudan BAĞIMSIZDIR. Yarış zamanlaması etkilenmez.
/// </summary>
public sealed partial class MainViewModel
{
    public static readonly TimeSpan CentralStatusInterval = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan CentralStatusMaxAge = TimeSpan.FromSeconds(30);

    private volatile CentralDeviceStatusResult? _centralStatus;
    private DateTime _nextCentralStatusUtc = DateTime.MinValue;
    private DateTime _nextReaderReportUtc = DateTime.MinValue;
    private DateTime _nextStartReportUtc = DateTime.MinValue;
    private EventRuntime? _startReported;
    private Task? _centralStatusTask;

    /// <summary>Son merkezi cihaz durumu (güncel değilse null).</summary>
    public CentralDeviceStatusResult? CentralStatus =>
        _centralStatus is { } s && DateTime.UtcNow - s.CheckedUtc <= CentralStatusMaxAge ? s : null;

    /// <summary>Yarış reader'ının DeviceId'sinden ("merkezi:guid") güncel merkezi durumu; merkezi reader değilse / güncel bilgi yoksa null.</summary>
    internal ReaderLight? RemoteReaderLight(string deviceId)
    {
        if (!deviceId.StartsWith(DeviceInventory.CentralPrefix, StringComparison.OrdinalIgnoreCase)) return null;
        return CentralStatus is { Ok: true } s && s.Readers.TryGetValue(deviceId[DeviceInventory.CentralPrefix.Length..], out var r) && r.Current ? r.Light : null;
    }

    public async Task<CentralDeviceStatusResult?> RefreshCentralStatusAsync()
    {
        string url = CentralServerUrl;
        _nextCentralStatusUtc = DateTime.UtcNow + CentralStatusInterval;
        if (url.Length == 0) return _centralStatus = null;
        return _centralStatus = await CentralDeviceStatus.FetchAsync(CentralSync, url).ConfigureAwait(true);
    }

    private void CentralStatusTick()
    {
        if (_centralStatusTask is { IsCompleted: false } || DateTime.UtcNow < _nextCentralStatusUtc) return;
        _nextCentralStatusUtc = DateTime.UtcNow + CentralStatusInterval;
        if (!CentralConfigured) return;
        _centralStatusTask = CentralStatusRoundAsync(Runtime);
    }

    private async Task CentralStatusRoundAsync(EventRuntime? rt)
    {
        try
        {
            await RefreshCentralStatusAsync();
            if (rt is not { DataClass: DataClass.Real } || !ReferenceEquals(rt, Runtime)) return;
            string url = CentralServerUrl;
            var now = DateTime.UtcNow;
            if (now >= _nextReaderReportUtc && rt.CentralReaderReports() is { Count: > 0 } reports)
            {
                var r = await CentralRaceClient.ReportReadersAsync(CentralSync, url, reports);
                // Yetki yoksa (yalnızca envanter okuyan anahtar) sık sık denenmez; bildirim isteğe bağlıdır.
                if (r.Status is 401 or 403 or 404) _nextReaderReportUtc = now + TimeSpan.FromMinutes(10);
            }
            if (ReferenceEquals(rt, Runtime) && !ReferenceEquals(rt, _startReported) && now >= _nextStartReportUtc && rt.CentralRaceUid is { } uid && rt.OfficialStartRunning)
            {
                _nextStartReportUtc = now + TimeSpan.FromSeconds(30);
                var (_, changed) = await CentralRaceClient.StartedAsync(CentralSync, url, uid);
                if (changed)
                {
                    _startReported = rt;
                    _log.Info("Merkezi sunucuya resmi start bildirildi; saha saat eşitlemesi kilitlendi.");
                }
            }
        }
        catch (Exception ex)
        {
            _log.Error("Merkezi cihaz durumu (yerel çalışma etkilenmez)", ex);
        }
    }

    /// <summary>Açık yarışı (mesafeler + kontrol noktaları) merkezi sunucuya aktarır. Yarış etkinleştirilmez; saha görevleri değişmez.</summary>
    public async Task<CentralCallResult> UploadRaceToCentralAsync()
    {
        if (Runtime is not { } rt) return new(false, 0, "Açık yarış yok; önce aktarılacak yarışı açın.");
        if (CentralServerUrl.Length == 0) return new(false, 0, "Merkezi sunucu adresi tanımlı değil (Ayarlar → Merkezi Sunucu).");
        var (uid, body, problem) = rt.BuildCentralUpload();
        if (problem is not null || uid is null || body is null) return new(false, 0, problem ?? "Yarış aktarılamadı.");
        var r = await CentralRaceClient.UploadAsync(CentralSync, CentralServerUrl, uid, body);
        if (r.Ok) rt.LogInfo($"Yarış merkezi sunucuya aktarıldı ({body.Distances.Count} mesafe).");
        else rt.LogWarn("Yarış merkezi sunucuya aktarılamadı: " + r.Message);
        return r.Ok ? r with { Message = $"\"{body.Name}\" merkezi sunucuya aktarıldı. Etkinleştirme ve bilgisayar ataması Web Admin → Yarışlar'da yapılır." } : r;
    }
}
