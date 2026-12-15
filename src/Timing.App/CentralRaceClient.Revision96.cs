using System.Text.Json;

namespace Timing.App;

/// <summary>Revizyon 96: canlı anlık görüntü gönderiminin sonucu. <see cref="Accepted"/> false + Ok = sunucuda daha yeni revizyon var.</summary>
public sealed record LiveSendResult(bool Ok, string Problem, bool Accepted, bool NotFound);

public static partial class CentralRaceClient
{
    /// <summary>
    /// Revizyon 96: YBT'nin canlı anlık görüntüsünü (<c>PUT /api/v1/races/{uid}/live</c>, <c>races:write</c> — Revizyon 87 yönetim kimliği) gönderir.
    /// Yarış tanımı merkezde yoksa tanım GÖNDERİLMEZ (yan etki yok): <see cref="LiveSendResult.NotFound"/>. Hata fırlatmaz.
    /// </summary>
    public static async Task<LiveSendResult> SendLiveAsync(CentralInventorySync sync, string serverUrl, string raceUid, LiveSnapshotBody body, CancellationToken ct = default)
    {
        if (!Guid.TryParse(raceUid, out var g)) return new(false, "Yarış merkezi kimliği geçersiz.", false, false);
        var r = await SendWebAsync(sync, serverUrl, HttpMethod.Put, $"api/v1/races/{g:D}/live", body, write: true, TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
        if (r.Problem is not null) return new(false, r.Problem, false, false);
        if (r.Code == 404)
            return new(false, ErrorText(r.Text) ?? "Sunucu canlı verileri desteklemiyor (HTTP 404) — merkezi sunucunun güncellenmesi gerekir.", false, true);
        if (r.Code is < 200 or >= 300) return new(false, ErrorText(r.Text) ?? $"Sunucu isteği kabul etmedi (HTTP {r.Code}).", false, false);
        try
        {
            using var doc = JsonDocument.Parse(r.Text);
            return new(true, "", doc.RootElement.GetProperty("accepted").GetBoolean(), false);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return new(false, "Sunucunun yanıtı doğrulanamadı.", false, false);
        }
    }

    /// <summary>Canlı görüntü revizyonu (sonuç revizyonlarından ayrı sayaç; her zaman artar).</summary>
    public static long NextLiveRevision(string raceUid) => NextRevision("canli:" + raceUid);
}
