using Timing.App;
using Timing.Protocol;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 96: Web Admin "Canlı Veriler" için canlı anlık görüntüyü (sporcu / chip eşleşmesi + YBT'nin RESMİ geçişleri) merkeze OTOMATİK gönderir.
/// Yalnızca gerçek yarış, merkeze gönderilmiş yarış (<see cref="EventRuntime.CentralRaceUid"/>) ve yönetim kimliği varken; simülasyon yarışı
/// GÖNDERMEZ. İçerik değişince (en sık <see cref="LiveInterval"/>) ya da en geç <see cref="LiveKeepAlive"/> sonra gönderilir. Sonuç hesabı ve web
/// sonuç yayını DEĞİŞMEZ (ayrı uç nokta, herkese açık sayfaya girmez). Hata yarışı durdurmaz; günlüğe yazılır.
/// </summary>
public sealed partial class MainViewModel
{
    public static readonly TimeSpan LiveInterval = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan LiveKeepAlive = TimeSpan.FromSeconds(60);

    private DateTime _nextLiveUtc = DateTime.MinValue;
    private Task? _liveTask;
    private string? _liveFingerprint;
    private string? _liveRaceUid;
    private DateTime _liveSentUtc = DateTime.MinValue;
    private string? _liveProblem;

    /// <summary>Son başarılı canlı gönderim (UTC; yoksa null) — tanılama / durum.</summary>
    public DateTime? LiveSentUtc => _liveSentUtc == DateTime.MinValue ? null : _liveSentUtc;

    /// <summary>Son canlı gönderim hatası (yoksa null).</summary>
    public string? LiveProblem => _liveProblem;

    private void LiveSnapshotTick()
    {
        if (_liveTask is { IsCompleted: false } || DateTime.UtcNow < _nextLiveUtc) return;
        _nextLiveUtc = DateTime.UtcNow + LiveInterval;
        var rt = Runtime;
        if (!CentralConfigured || rt is not { DataClass: DataClass.Real } || rt.CentralRaceUid is null) return;
        _liveTask = Task.Run(() => LiveSnapshotRoundAsync(rt));
    }

    /// <summary>Bir gönderim turu (içerik aynıysa ve canlı tutma süresi dolmadıysa gönderilmez).</summary>
    internal async Task LiveSnapshotRoundAsync(EventRuntime rt)
    {
        try
        {
            if (rt.CentralRaceUid is not { } uid || !ReferenceEquals(rt, Runtime)) return;
            var body = LiveSnapshotBuilder.Build(rt, uid, CentralRaceClient.NextLiveRevision(uid));
            string fp = LiveSnapshotBuilder.Fingerprint(body);
            if (fp == _liveFingerprint && uid == _liveRaceUid && DateTime.UtcNow - _liveSentUtc < LiveKeepAlive) return;
            var r = await CentralRaceClient.SendLiveAsync(CentralSync, CentralServerUrl, uid, body).ConfigureAwait(false);
            if (!r.Ok)
            {
                if (_liveProblem != r.Problem) _log.Warn("Canlı veriler merkeze gönderilemedi: " + r.Problem);
                _liveProblem = r.Problem;
                // Sunucu desteklemiyorsa / yarış merkezde yoksa sık denenmez.
                if (r.NotFound) _nextLiveUtc = DateTime.UtcNow + TimeSpan.FromMinutes(1);
                return;
            }
            if (_liveProblem is not null) _log.Info("Canlı veriler yeniden merkeze gönderiliyor.");
            _liveProblem = null;
            _liveFingerprint = fp;
            _liveRaceUid = uid;
            _liveSentUtc = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            _liveProblem = ex.Message;
            _log.Error("Canlı anlık görüntü hazırlanamadı (sonraki turda yeniden denenecek; yarış verisi etkilenmez)", ex);
        }
    }
}
