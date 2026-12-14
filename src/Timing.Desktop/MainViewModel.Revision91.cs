using Timing.App;
using Timing.Protocol;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 91: Web Servisleri — merkezi sonuç veritabanına StartList ve geçerli sonuçların gönderimi, sunucudaki yarışların listesi ve yayın durumu.
/// Sunucu yokken yarış zamanlaması ETKİLENMEZ. Geçmiş yarış gönderimi saha görevlerini DEĞİŞTİRMEZ (yayımlama / görev dağıtma çağrılmaz).
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Herkese açık sonuç adresinin ana bölümü (boş = sunucu adresi).</summary>
    public string CentralWebBaseUrl => (Settings.CentralWebBaseUrl ?? "").Trim().TrimEnd('/');

    /// <summary>Son web sonuç gönderiminin özeti (tanılama ve Web Servisleri ekranı).</summary>
    public WebSendResult? LastWebSend { get; private set; }

    /// <summary>Açık yarışın StartList'ini ve geçerli sonuçlarını merkezi sonuç veritabanına gönderir (aynı yarış = aynı web ID, mükerrer kayıt yok).</summary>
    public async Task<WebSendResult> SendWebResultsAsync()
    {
        if (Runtime is not { } rt) return new(false, "Açık yarış yok.", null, false, false, 0);
        if (rt.DataClass != DataClass.Real) return new(false, "Simülasyon yarışı sunucuya gönderilmez.", null, false, false, 0);
        try
        {
            var r = await Task.Run(() => CentralRaceClient.SendResultsAsync(rt, CentralSync, CentralServerUrl));
            LastWebSend = r;
            if (r.Ok) rt.LogInfo($"Web sonuçları gönderildi (web ID {r.WebId}, {r.Athletes} sporcu{(r.Accepted ? "" : ", sunucudaki kayıt daha yeni — değişmedi")}).");
            else rt.LogWarn("Web sonuçları gönderilemedi: " + r.Problem);
            return r;
        }
        catch (Exception ex)
        {
            _log.Error("Web sonuçları gönderilemedi (yerel çalışma etkilenmez)", ex);
            return LastWebSend = new(false, "Web sonuçları gönderilemedi: " + ex.Message, null, false, false, 0);
        }
    }

    private async Task SendWebResultsAfterPublishAsync(EventRuntime rt)
    {
        if (!ReferenceEquals(rt, Runtime)) return;
        var r = await SendWebResultsAsync();
        if (!r.Ok) rt.LogWarn("Yarış gönderildi ancak web sonuçları gönderilemedi; Web Servisleri → Sonuçları Güncelle ile yeniden deneyin.");
    }

    public Task<WebListResult> WebRacesAsync() => CentralRaceClient.WebRacesAsync(CentralSync, CentralServerUrl);

    public Task<CentralCallResult> SetWebPublicationAsync(long webId, string publication) =>
        CentralRaceClient.SetPublicationAsync(CentralSync, CentralServerUrl, webId, publication);

    public string? WebLink(long? webId) => CentralRaceClient.PublicLink(CentralServerUrl, CentralWebBaseUrl, webId);
}
