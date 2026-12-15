namespace Ybt.Server.Admin;

/// <summary>
/// Revizyon 96 (2. aşama): Uzaktan Yönetim uç noktaları.
/// <list type="bullet">
/// <item>Görüntüleme (oturum açmış kullanıcı): <c>GET /api/v1/remote/computers</c>, <c>/remote/computers/{id}</c>, <c>/remote/commands</c>, <c>/remote/commands/{uid}</c>.</item>
/// <item>İşlem (YALNIZCA yönetici rolü): <c>POST /api/v1/remote/commands/check</c>, <c>POST /remote/commands</c>, <c>POST /remote/commands/{uid}/cancel</c>.</item>
/// <item>Cihaz (YALNIZCA kendi cihaz anahtarıyla, HTTPS / izinli geliştirme HTTP'si): <c>POST /api/v1/device/commands/{uid}</c> — durum ve sonuç bildirimi.
/// Komutun kendisi heartbeat yanıtıyla gider (saha bilgisayarında port açılmaz).</item>
/// </list>
/// </summary>
public static class RemoteEndpoints
{
    public static void Map(RouteGroupBuilder api, RouteGroupBuilder device)
    {
        api.MapGet("/remote/computers", async (RemoteViewService view, CancellationToken ct) =>
            Results.Ok(await view.ComputersAsync(ct).ConfigureAwait(false))).RequireAuthorization(SessionAuthHandler.ReadPolicy);

        api.MapGet("/remote/computers/{id:long}", async (long id, RemoteViewService view, RemoteCommandService commands, IAdminStore store, CancellationToken ct) =>
        {
            var pc = await view.ComputerAsync(id, ct).ConfigureAwait(false);
            var (computers, readers) = await NamesAsync(store, ct).ConfigureAwait(false);
            var list = await commands.ListAsync(id, 30, ct).ConfigureAwait(false);
            return Results.Ok(new { computer = pc, commands = list.Select(c => RemoteCommandService.Dto(c, computers, readers)) });
        }).RequireAuthorization(SessionAuthHandler.ReadPolicy);

        api.MapGet("/remote/commands", async (long? computer, int? limit, RemoteCommandService commands, IAdminStore store, CancellationToken ct) =>
        {
            var (computers, readers) = await NamesAsync(store, ct).ConfigureAwait(false);
            var list = await commands.ListAsync(computer, Math.Clamp(limit ?? 100, 1, 500), ct).ConfigureAwait(false);
            return Results.Ok(new { commands = list.Select(c => RemoteCommandService.Dto(c, computers, readers)) });
        }).RequireAuthorization(SessionAuthHandler.ReadPolicy);

        api.MapGet("/remote/commands/{uid:guid}", async (Guid uid, RemoteCommandService commands, IAdminStore store, CancellationToken ct) =>
        {
            var c = await commands.GetAsync(uid.ToString("D"), ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Komut bulunamadı.");
            var (computers, readers) = await NamesAsync(store, ct).ConfigureAwait(false);
            return Results.Ok(RemoteCommandService.Dto(c, computers, readers));
        }).RequireAuthorization(SessionAuthHandler.ReadPolicy);

        api.MapPost("/remote/commands/check", async (CommandRequest req, RemoteCommandService commands, CancellationToken ct) =>
            Results.Ok(await commands.CheckAsync(req, ct).ConfigureAwait(false))).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        api.MapPost("/remote/commands", async (CommandRequest req, HttpContext http, RemoteCommandService commands, IAdminStore store, CancellationToken ct) =>
        {
            var c = await commands.CreateAsync(SessionAuthHandler.ActorOf(http), req, ct).ConfigureAwait(false);
            var (computers, readers) = await NamesAsync(store, ct).ConfigureAwait(false);
            return Results.Ok(RemoteCommandService.Dto(c, computers, readers));
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        api.MapPost("/remote/commands/{uid:guid}/cancel", async (Guid uid, HttpContext http, RemoteCommandService commands, IAdminStore store, CancellationToken ct) =>
        {
            var c = await commands.CancelAsync(SessionAuthHandler.ActorOf(http), uid.ToString("D"), ct).ConfigureAwait(false);
            var (computers, readers) = await NamesAsync(store, ct).ConfigureAwait(false);
            return Results.Ok(RemoteCommandService.Dto(c, computers, readers));
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        device.MapPost("/commands/{uid:guid}", async (Guid uid, CommandReport req, HttpContext http, RemoteCommandService commands, CancellationToken ct) =>
            Results.Ok(await commands.ReportAsync(SessionAuthHandler.CredentialOf(http)!, uid.ToString("D"), req, ct).ConfigureAwait(false)))
            .RequireAuthorization(SessionAuthHandler.DevicePolicy);
    }

    private static async Task<(IReadOnlyDictionary<long, string>, IReadOnlyDictionary<string, string>)> NamesAsync(IAdminStore store, CancellationToken ct)
    {
        var computers = (await store.ListComputersAsync(ct).ConfigureAwait(false)).ToDictionary(c => c.Id, c => c.Name);
        var readers = (await store.ListReadersAsync(ct).ConfigureAwait(false))
            .GroupBy(r => r.DeviceUid.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);
        return (computers, readers);
    }
}
