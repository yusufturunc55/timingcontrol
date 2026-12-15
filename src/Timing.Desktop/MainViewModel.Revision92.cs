using Timing.App;
using Timing.Protocol;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 92: saha (Agent) chip okumalarını merkezden OTOMATİK alır — yenile düğmesi yok. Yalnızca gerçek yarış, merkeze gönderilmiş yarış
/// (<see cref="EventRuntime.CentralRaceUid"/>) ve yönetim kimliği varken; simülasyon yarışı merkezden okuma ALMAZ. Ağ isteği arka planda, işleme
/// <see cref="EventRuntime.ApplyCentralReads"/> ile (okuma hattından bağımsız). Hata yarışı durdurmaz; günlüğe yazılır ve sonraki turda yeniden denenir.
/// </summary>
public sealed partial class MainViewModel
{
    public static readonly TimeSpan FieldReadsInterval = TimeSpan.FromSeconds(3);

    private DateTime _nextFieldReadsUtc = DateTime.MinValue;
    private Task? _fieldReadsTask;
    private string? _fieldReadsProblem;

    /// <summary>Son saha okuması alma sonucu (tanılama / durum için).</summary>
    public CentralReadsApplyResult? LastFieldReads { get; private set; }

    /// <summary>Son alma hatası (yoksa null).</summary>
    public string? FieldReadsProblem => _fieldReadsProblem;

    private void FieldReadsTick()
    {
        if (_fieldReadsTask is { IsCompleted: false } || DateTime.UtcNow < _nextFieldReadsUtc) return;
        _nextFieldReadsUtc = DateTime.UtcNow + FieldReadsInterval;
        var rt = Runtime;
        if (!CentralConfigured || rt is not { DataClass: DataClass.Real, ReadOnly: false } || rt.CentralRaceUid is null) return;
        _fieldReadsTask = Task.Run(() => FieldReadsRoundAsync(rt));
    }

    /// <summary>Bir alma turu: bekleyen bütün sayfalar (en çok 10 × 2000) alınıp işlenir.</summary>
    internal async Task FieldReadsRoundAsync(EventRuntime rt)
    {
        try
        {
            string url = CentralServerUrl;
            for (int page = 0; page < 10 && ReferenceEquals(rt, Runtime) && rt.CentralRaceUid is { } uid; page++)
            {
                var r = await CentralRaceClient.FieldReadsAsync(CentralSync, url, uid, rt.CentralReadsCursor).ConfigureAwait(false);
                if (!r.Ok)
                {
                    if (_fieldReadsProblem != r.Problem) _log.Warn("Saha okumaları merkezden alınamadı: " + r.Problem);
                    _fieldReadsProblem = r.Problem;
                    // Sunucu bu özelliği desteklemiyorsa / yarış yoksa sık denenmez.
                    if (r.Problem.Contains("HTTP 404", StringComparison.Ordinal)) _nextFieldReadsUtc = DateTime.UtcNow + TimeSpan.FromMinutes(1);
                    return;
                }
                if (_fieldReadsProblem is not null) _log.Info("Saha okumaları merkezden yeniden alınıyor.");
                _fieldReadsProblem = null;
                if (r.Reads.Count == 0) return;
                if (!ReferenceEquals(rt, Runtime)) return;
                LastFieldReads = rt.ApplyCentralReads(r.Reads, r.Last);
                if (!r.More) return;
            }
        }
        catch (Exception ex)
        {
            _fieldReadsProblem = ex.Message;
            _log.Error("Saha okumaları işlenemedi (sonraki turda yeniden denenecek; işlenen okumalar kayıtlı)", ex);
        }
    }
}
