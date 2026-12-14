using Timing.App;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 84: fiziksel START (reader zaman damgası) ve Yarışı Sıfırla bildirimleri. Fiziksel START kabul edilince fare ile START ile aynı
/// sonuç: merkezi bildirim hemen, arayüz yenilenir. Sıfırlama merkeze resmi startlardan ÖNCE bildirilir; sunucu onaylayana kadar yarış meta'sında
/// bekler (YBT.exe kapanıp açılsa da). Yerel zamanlama sunucudan bağımsızdır.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Fiziksel START değerlendirildi (arayüz iş parçacığında).</summary>
    public event Action<PhysicalStartEvent>? PhysicalStartHandled;

    /// <summary>Son sıfırlama bildirimi sonucu (tanılama / test).</summary>
    public string LastResetReport { get; private set; } = "";

    private void AttachRevision84(EventRuntime runtime)
    {
        runtime.PhysicalStartReceived += ev => _dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(runtime, Runtime)) return;
            if (ev.SamePress) return;   // aynı basışın ikinci kaydı: yalnızca günlükte
            SetStatus(ev.Accepted
                ? $"FİZİKSEL START: {string.Join(", ", ev.Targets)} — resmi Gun Start {TimeFormat.DateClock(ev.Gun)} (reader zaman damgası)"
                : $"Fiziksel START reddedildi ({ev.Reader}): {ev.Reason}");
            if (ev.Accepted)
            {
                _structureDirty = true;
                OfficialStartGivenNow();
            }
            PhysicalStartHandled?.Invoke(ev);
        });
        runtime.RaceResetDone += _ => _dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(runtime, Runtime)) return;
            _structureDirty = true;
            OfficialStartGivenNow();   // merkezi tur: önce sıfırlama bildirilir
        });
    }

    /// <summary>Bekleyen sıfırlamaları bildirir. true = bekleyen yok (startlar gönderilebilir).</summary>
    private async Task<bool> ReportResetsAsync(EventRuntime rt, string uid)
    {
        var pending = rt.CentralPendingResets();
        if (pending.Count == 0) return true;
        var r = await CentralRaceClient.ResetStartsAsync(CentralSync, CentralServerUrl, uid, pending);
        if (r.Ok)
        {
            rt.MarkCentralResetsSent(pending);
            LastResetReport = $"{pending.Count} mesafenin sıfırlanması merkezi sunucuya bildirildi.";
            _log.Info(LastResetReport);
            return true;
        }
        _nextStartsReportUtc = DateTime.UtcNow + TimeSpan.FromSeconds(r.Status == 404 ? 120 : 30);
        LastResetReport = "Yarış sıfırlaması merkezi sunucuya bildirilemedi: " + r.Message;
        _log.Warn(LastResetReport + " Yeniden denenecek; yerel zamanlama etkilenmez.");
        return false;
    }
}
