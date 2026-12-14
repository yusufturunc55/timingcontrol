namespace Ybt.Server.Admin;

/// <summary>
/// Revizyon 91: web sonuç uç noktaları.
/// <list type="bullet">
/// <item><c>PUT /api/v1/races/{uid}/results</c> — YBT.exe sonuç gönderir (<c>races:write</c>).</item>
/// <item><c>GET /api/v1/web/races</c> — sunucudaki BÜTÜN yarışlar ve web durumu (Web Admin oturumu ya da yarış anahtarı).</item>
/// <item><c>POST /api/v1/web/races/{webId}/publication</c> — yayına al / kaldır / geçici / kesin (<c>races:publish</c>).</item>
/// <item><c>GET /api/v1/public/races/{webId}</c> ve <c>GET /{webId}</c> — herkese açık, salt okunur; yalnızca yayındaki yarış.</item>
/// </list>
/// </summary>
public static class WebResultsEndpoints
{
    public const string PageResource = ServerHost.WebRootNamespace + ".sonuc.html";

    public static void Map(WebApplication app, RouteGroupBuilder api)
    {
        api.MapPut("/races/{uid:guid}/results", async (Guid uid, WebResultsUpload req, HttpContext http, WebResultsService web, CancellationToken ct) =>
        {
            var r = await web.UploadAsync(uid.ToString(), req, SessionAuthHandler.ActorOf(http).UserName, SessionAuthHandler.ClientIp(http), ct).ConfigureAwait(false);
            return Results.Ok(new { webId = r.Race.WebId, accepted = r.Accepted, created = r.Created, revision = r.Race.ResultsRevision, publication = WebResultsService.Code(r.Race.Publication) });
        }).RequireAuthorization(SessionAuthHandler.RaceUploadPolicy);

        api.MapGet("/web/races", async (WebResultsService web, CancellationToken ct) => Results.Ok(await web.ListAsync(ct).ConfigureAwait(false)))
            .RequireAuthorization(SessionAuthHandler.RaceStatusPolicy);

        api.MapPost("/web/races/{webId:long}/publication", async (long webId, WebPublicationRequest req, HttpContext http, WebResultsService web, CancellationToken ct) =>
        {
            var w = await web.SetPublicationAsync(webId, req.Publication, SessionAuthHandler.ActorOf(http).UserName, SessionAuthHandler.ClientIp(http), ct).ConfigureAwait(false);
            return Results.Ok(new { webId = w.WebId, publication = WebResultsService.Code(w.Publication), publicationName = WebResultsService.Name(w.Publication) });
        }).RequireAuthorization(SessionAuthHandler.RacePublishPolicy);

        // Herkese açık (kimlik doğrulamasız) ve salt okunur: yalnızca GET, yalnızca yayındaki yarışın yayınlanabilir alanları.
        api.MapGet("/public/races/{webId:long}", async (long webId, WebResultsService web, CancellationToken ct) =>
            await web.PublicAsync(webId, ct).ConfigureAwait(false) is { } doc ? Results.Ok(doc) : Results.NotFound(new { error = "Bu yarışın sonuçları yayında değil." }))
            .AllowAnonymous();

        // Sonuç sayfası: https://<adres>/<sayısal kimlik>. Sayfa verisini kendi betiğiyle (sonuc.js) herkese açık API'den okur.
        app.MapGet("/{webId:long:min(1)}", (long webId) =>
        {
            var stream = typeof(ServerHost).Assembly.GetManifestResourceStream(PageResource);
            return stream is null ? Results.NotFound() : Results.Stream(stream, "text/html; charset=utf-8");
        }).AllowAnonymous();
    }
}
