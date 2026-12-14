namespace Timing.App;

/// <summary>Revizyon 82: resmi start zamanlarının merkezi sunucuya bildirimi (sunucu saha bilgisayarlarına heartbeat göreviyle dağıtır).</summary>
public static partial class CentralRaceClient
{
    /// <summary>
    /// Mesafe / grup resmi startlarını bildirir. Sunucu verilmiş startı DEĞİŞTİRMEZ; aynı bildirim yinelenebilir (zaman aşımında güvenle tekrar).
    /// Hata fırlatmaz; yarış zamanlaması sunucudan bağımsızdır.
    /// </summary>
    public static Task<CentralCallResult> OfficialStartsAsync(CentralInventorySync sync, string serverUrl, string raceUid, IReadOnlyList<CentralOfficialStart> starts,
        CancellationToken ct = default) =>
        SendAsync(sync, serverUrl, HttpMethod.Post, $"api/v1/races/{raceUid}/official-starts",
            new { starts = starts.Select(s => new { distanceUid = s.DistanceUid, group = s.Group, start = s.Start }) }, ct);
}
