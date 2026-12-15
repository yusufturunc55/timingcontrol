using System.Globalization;

namespace Ybt.Server.Admin;

/// <summary>
/// Revizyon 96: Canlı Veriler uç noktaları.
/// <list type="bullet">
/// <item><c>PUT /api/v1/races/{uid}/live</c> — YBT.exe canlı anlık görüntüsü (<c>races:write</c>; Revizyon 87 yönetim kimliği).</item>
/// <item><c>GET /api/v1/live/{raceId}/summary|reads|density|alerts|export</c> — YALNIZCA oturum açmış Web Admin kullanıcısı (salt okunur).</item>
/// </list>
/// Herkese açık değildir; sporcu adı / göğüs no yalnızca yetkili ekranda. Telefon / e-posta sunucuya hiç gelmez.
/// </summary>
public static class LiveEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapPut("/races/{uid:guid}/live", async (Guid uid, LiveSnapshotUpload req, LiveDataService live, CancellationToken ct) =>
        {
            var (accepted, revision) = await live.SaveSnapshotAsync(uid.ToString(), req, ct).ConfigureAwait(false);
            return Results.Ok(new { accepted, revision });
        }).RequireAuthorization(SessionAuthHandler.RaceUploadPolicy);

        api.MapGet("/live/{raceId:long}/summary", async (long raceId, LiveDataService live, CancellationToken ct) =>
            Results.Ok(await live.SummaryAsync(raceId, ct).ConfigureAwait(false))).RequireAuthorization(SessionAuthHandler.ReadPolicy);

        api.MapGet("/live/{raceId:long}/reads", async (long raceId, HttpRequest http, LiveDataService live, CancellationToken ct) =>
            Results.Ok(await live.ReadsAsync(raceId, FilterOf(http.Query, LiveDataService.PageLimit), ct).ConfigureAwait(false)))
            .RequireAuthorization(SessionAuthHandler.ReadPolicy);

        api.MapGet("/live/{raceId:long}/density", async (long raceId, int? minutes, LiveDataService live, CancellationToken ct) =>
            Results.Ok(await live.DensityAsync(raceId, minutes ?? 60, ct).ConfigureAwait(false))).RequireAuthorization(SessionAuthHandler.ReadPolicy);

        api.MapGet("/live/{raceId:long}/alerts", async (long raceId, LiveDataService live, CancellationToken ct) =>
            Results.Ok(await live.AlertsAsync(raceId, ct).ConfigureAwait(false))).RequireAuthorization(SessionAuthHandler.ReadPolicy);

        // Dışa aktarma kişisel veri (ad / göğüs no) içerir: işlem kaydına kim, ne zaman, kaç satır yazılır (ad / chip değerleri yazılmaz).
        api.MapGet("/live/{raceId:long}/export", async (long raceId, HttpContext http, LiveDataService live, IAdminStore store, TimeProvider time, CancellationToken ct) =>
        {
            var q = http.Request.Query;
            string format = q["format"].ToString() == "xlsx" ? "xlsx" : "csv";
            int tz = int.TryParse(q["tz"], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int v) ? v : 0;
            var f = FilterOf(q, LiveDataService.PageLimit);
            var (content, type, name, rows) = await live.ExportAsync(raceId, f, format, tz, ct).ConfigureAwait(false);
            var actor = SessionAuthHandler.ActorOf(http);
            await store.AddAuditAsync(new AuditEntry(0, time.GetUtcNow().UtcDateTime, actor.UserName, "canli-veri-disa-aktarim", $"yarış #{raceId}",
                $"{(f.Tab == "valid" ? "Geçerli geçişler" : "Ham okumalar")}, {format.ToUpperInvariant()}, {rows} satır.", actor.ClientIp, true), ct).ConfigureAwait(false);
            return Results.File(content, type, name);
        }).RequireAuthorization(SessionAuthHandler.ReadPolicy);
    }

    public static LiveDataService.Filter FilterOf(IQueryCollection q, int maxLimit)
    {
        static string? S(IQueryCollection q, string k) => q[k].ToString() is { Length: > 0 and <= 200 } v ? v : null;
        static long? L(IQueryCollection q, string k) => long.TryParse(q[k], NumberStyles.None, CultureInfo.InvariantCulture, out long v) ? v : null;
        int limit = (int)Math.Clamp(L(q, "limit") ?? 200, 1, maxLimit);
        return new LiveDataService.Filter(S(q, "tab") == "valid" ? "valid" : "raw", S(q, "status"), S(q, "distance"), S(q, "point"), L(q, "computer"), S(q, "reader"),
            S(q, "chip"), S(q, "bib"), S(q, "name"), S(q, "from"), S(q, "to"), L(q, "before"), limit);
    }
}
