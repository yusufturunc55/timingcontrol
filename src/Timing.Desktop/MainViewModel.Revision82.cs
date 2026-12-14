using Timing.App;
using Timing.Protocol;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 82: resmi start zamanlarını merkezi sunucuya bildirir — START anında hemen, sunucuya ulaşılamazsa merkezi durum turunda (10 sn) yeniden.
/// Bildirilen her start yalnızca sunucu onayladıktan sonra "gönderildi" sayılır; yarış zamanlaması sunucudan bağımsızdır.
/// </summary>
public sealed partial class MainViewModel
{
    private readonly HashSet<string> _startsSent = [];
    private EventRuntime? _startsSentFor;
    private DateTime _nextStartsReportUtc = DateTime.MinValue;
    private Task? _startsTask;

    /// <summary>Son bildirim sonucu (tanılama / test).</summary>
    public string LastOfficialStartsReport { get; private set; } = "";

    /// <summary>START verildi: beklemeden bildir.</summary>
    internal void OfficialStartGivenNow()
    {
        _nextStartsReportUtc = DateTime.MinValue;
        if (CentralConfigured && _startsTask is not { IsCompleted: false }) _startsTask = ReportOfficialStartsAsync(Runtime);
    }

    /// <summary>Gönderilmemiş resmi startları bildirir (yoksa hiçbir şey yapmaz).</summary>
    internal async Task ReportOfficialStartsAsync(EventRuntime? rt)
    {
        try
        {
            if (rt is not { DataClass: DataClass.Real } || !ReferenceEquals(rt, Runtime) || rt.CentralRaceUid is not { } uid) return;
            if (!ReferenceEquals(rt, _startsSentFor))
            {
                _startsSent.Clear();
                _startsSentFor = rt;
            }
            var now = DateTime.UtcNow;
            if (now < _nextStartsReportUtc) return;
            // Revizyon 84: sıfırlama bildirilmeden yeni denemenin startı gönderilmez (sunucu eski startı "verilmiş" sayıp reddederdi).
            if (!await ReportResetsAsync(rt, uid)) return;
            var pending = rt.CentralOfficialStarts().Where(s => !_startsSent.Contains(Key(s))).ToList();
            if (pending.Count == 0) return;
            _nextStartsReportUtc = now + TimeSpan.FromSeconds(30);
            var r = await CentralRaceClient.OfficialStartsAsync(CentralSync, CentralServerUrl, uid, pending);
            if (r.Ok)
            {
                foreach (var s in pending) _startsSent.Add(Key(s));
                _nextStartsReportUtc = DateTime.MinValue;
                LastOfficialStartsReport = $"{pending.Count} resmi start merkezi sunucuya bildirildi.";
                _log.Info(LastOfficialStartsReport + (r.Message.Contains("\"conflicts\":[\"", StringComparison.Ordinal) ? " Sunucuda farklı kayıtlı start var (değiştirilmedi): " + r.Message : ""));
            }
            else
            {
                if (r.Status == 404) _nextStartsReportUtc = now + TimeSpan.FromMinutes(2);   // yarış henüz sunucuya gönderilmedi
                LastOfficialStartsReport = "Resmi start merkezi sunucuya bildirilemedi: " + r.Message;
                _log.Warn(LastOfficialStartsReport + " Yeniden denenecek; yerel zamanlama etkilenmez.");
            }
        }
        catch (Exception ex)
        {
            _log.Error("Resmi start bildirimi (yerel çalışma etkilenmez)", ex);
        }

        static string Key(CentralOfficialStart s) => s.DistanceUid + "|" + s.Group + "|" + s.Start;
    }
}
