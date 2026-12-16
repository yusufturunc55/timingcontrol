using System.Text.Json;
using Ybt.Server.Database;
using Ybt.Server.Diagnostics;

namespace Ybt.Server.Admin;

public sealed record LoginRequest(string? UserName, string? Password);
public sealed record PasswordChangeRequest(string? CurrentPassword, string? NewPassword);
public sealed record UserCreateRequest(string? UserName, string? DisplayName, string? Role, string? Password);
public sealed record UserUpdateRequest(string? DisplayName, string? Role, bool Enabled);
public sealed record PasswordResetRequest(string? Password);
public sealed record ComputerRequest(string? Name, string? Address, string? Description, int RowVersion);
/// <param name="ControlPort">Revizyon 98: IPICO kontrol (saat) portu (boş = yeni reader'da 9999, düzenlemede mevcut değer).</param>
public sealed record ReaderRequest(string? Name, string? Ip, int? TcpPort, long? ComputerId, string? ConnectionMethod, string? Description, int RowVersion, int? ControlPort = null);
public sealed record EnabledRequest(bool Enabled, int RowVersion);
public sealed record ApiKeyRequest(string? Name, bool AllowRaces = false, bool PublishOnly = false);
public sealed record RaceStateRequest(string? State, int RowVersion);
public sealed record RaceAssignRequest(string? PointUid, long ComputerId);
public sealed record ReaderStatusRequest(IReadOnlyList<ReaderStatusReport>? Readers);

/// <summary>
/// Revizyon 58: Web Admin uç noktaları (<c>/api/v1</c>). Okuma: oturum açmış her kullanıcı (parola değişimi bekleyen hariç); değiştirme: yalnızca
/// Yönetici. Değiştiren her istek <see cref="CsrfHeader"/> üst bilgisi ister (başka siteden form gönderimi engellenir). Uygulanmayan menüler
/// (Canlı Veriler, Uzaktan Yönetim) için uç nokta YOKTUR.
/// </summary>
public static class AdminEndpoints
{
    public const string CsrfHeader = "X-YBT-Istek";

    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/v1");
        ManagementPairingService.Map(api);   // Revizyon 87
        WebResultsEndpoints.Map(app, api);   // Revizyon 91
        LiveEndpoints.Map(api);   // Revizyon 96

        // ---- kimlik doğrulama
        api.MapGet("/auth/status", async (IAdminStore store, CancellationToken ct) =>
        {
            var schema = await store.EnsureSchemaAsync(ct).ConfigureAwait(false);
            int? users = null;
            if (schema.Usable)
            {
                try
                {
                    users = await store.CountUsersAsync(ct).ConfigureAwait(false);
                }
                catch (StoreUnavailableException)
                {
                    // Veritabanı bu arada kesildiyse kullanıcı sayısı bilinmiyor olarak döner (giriş sayfası durumu gösterir).
                }
            }
            return Results.Ok(new { databaseReady = schema.Usable, databaseMessage = schema.Message, usersExist = users is null ? (bool?)null : users > 0 });
        }).AllowAnonymous();

        api.MapPost("/auth/login", async (LoginRequest req, HttpContext http, AuthService auth, CancellationToken ct) =>
        {
            var result = await auth.LoginAsync(req.UserName, req.Password, SessionAuthHandler.ClientIp(http), http.Request.Headers.UserAgent.ToString(), ct).ConfigureAwait(false);
            if (!result.Success) return Results.Json(new { error = result.Error }, statusCode: StatusCodes.Status401Unauthorized);
            http.Response.Cookies.Append(SessionAuthHandler.CookieName, result.Token!, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Secure = http.Request.IsHttps,
                Path = "/",
                IsEssential = true,
            });
            return Results.Ok(UserDto(result.User!));
        }).AllowAnonymous();

        api.MapPost("/auth/logout", async (HttpContext http, AuthService auth, CancellationToken ct) =>
        {
            var principal = await auth.ValidateAsync(http.Request.Cookies[SessionAuthHandler.CookieName], ct).ConfigureAwait(false);
            if (principal is not null) await auth.LogoutAsync(principal, SessionAuthHandler.ClientIp(http), ct).ConfigureAwait(false);
            http.Response.Cookies.Delete(SessionAuthHandler.CookieName, new CookieOptions { Path = "/", SameSite = SameSiteMode.Strict, HttpOnly = true });
            return Results.Ok(new { ok = true });
        }).RequireAuthorization(SessionAuthHandler.SessionPolicy);

        api.MapGet("/auth/me", async (HttpContext http, IAdminStore store, CancellationToken ct) =>
        {
            var actor = SessionAuthHandler.ActorOf(http);
            var user = await store.GetUserAsync(actor.UserId ?? 0, ct).ConfigureAwait(false);
            return user is null ? Results.NotFound() : Results.Ok(UserDto(user));
        }).RequireAuthorization(SessionAuthHandler.SessionPolicy);

        api.MapPost("/auth/password", async (PasswordChangeRequest req, HttpContext http, AuthService auth, CancellationToken ct) =>
        {
            var principal = await auth.ValidateAsync(http.Request.Cookies[SessionAuthHandler.CookieName], ct).ConfigureAwait(false);
            if (principal is null) return Results.Json(new { error = "Oturum açmanız gerekiyor." }, statusCode: StatusCodes.Status401Unauthorized);
            await auth.ChangeOwnPasswordAsync(principal, req.CurrentPassword, req.NewPassword, SessionAuthHandler.ClientIp(http), ct).ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        }).RequireAuthorization(SessionAuthHandler.SessionPolicy);

        // ---- Dashboard
        api.MapGet("/dashboard", async (DatabaseProbe probe, IAdminStore store, ServerClock clock, SystemMetrics metrics, DeviceService devices, RaceService races, CancellationToken ct) =>
        {
            var db = await probe.CheckAsync(ct).ConfigureAwait(false);
            var schema = await store.EnsureSchemaAsync(ct).ConfigureAwait(false);
            var sync = await clock.GetSyncAsync(ct).ConfigureAwait(false);
            var cpu = await metrics.CpuAsync(ct).ConfigureAwait(false);
            object? inventory = null;
            int? connectedComputers = null, pairedComputers = null, connectedReaders = null;
            object? activeRaces = null;
            List<object> readerStatus = [];
            if (schema.Usable)
            {
                var computers = await store.ListComputersAsync(ct).ConfigureAwait(false);
                // Revizyon 70: bağlı bilgisayar = son başarılı heartbeat 30 sn içinde (gerçek kayıtlardan).
                var links = await devices.LinksAsync(computers, ct).ConfigureAwait(false);
                connectedComputers = links.Values.Count(l => l.Connection == DeviceConnection.Online);
                pairedComputers = links.Values.Count(l => l.Connection != DeviceConnection.Unpaired);
                var readers = await store.ListReadersAsync(ct).ConfigureAwait(false);
                var status = (await store.ListReaderStatusAsync(ct).ConfigureAwait(false)).ToDictionary(s => s.ReaderId);
                connectedReaders = readers.Count(r => races.ColorOf(r, status.GetValueOrDefault(r.Id)) != Timing.Clock.ReaderLightColor.Black);
                readerStatus = [.. readers.Where(r => (r.Enabled && r.ComputerId is not null) || status.ContainsKey(r.Id)).Select(r => (object)new
                {
                    name = r.Name, computer = computers.FirstOrDefault(c => c.Id == r.ComputerId)?.Name, status = races.StatusDto(r, status.GetValueOrDefault(r.Id)),
                })];
                activeRaces = (await store.ListRacesAsync(ct).ConfigureAwait(false)).Where(r => r.IsLive).Select(r => new { name = r.Name, stateName = RaceService.Name(r.State) }).ToList();
                inventory = new
                {
                    computersRegistered = computers.Count,
                    computersEnabled = computers.Count(c => c.Enabled),
                    readersRegistered = readers.Count,
                    readersEnabled = readers.Count(r => r.Enabled),
                };
            }
            return Results.Ok(new
            {
                server = new
                {
                    status = "Çalışıyor",
                    version = ServerVersion.Version,
                    revision = ServerVersion.Revision,
                    startedUtc = clock.StartedUtc,
                    uptime = ServerClock.UptimeText(clock.Uptime),
                    systemUptime = metrics.SystemUptime() is { } su ? ServerClock.UptimeText(su) : null,
                    os = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
                },
                cpu,
                memory = metrics.Memory(),
                disk = metrics.Disk(),
                database = db,
                schema,
                time = new { utc = ServerClock.UtcNow, ntpSynchronized = sync.Synchronized, detail = sync.Detail },
                inventory,
                // Bağlı bilgisayar / reader sayısı yalnızca gerçek, güncel heartbeat bildirimlerinden (Revizyon 70 / 71).
                connectedComputers,
                pairedComputers,
                connectedReaders,
                readerStatus,
                activeRaces,
                connectionNote = "Bağlı = son 30 sn içinde bildirilen durum. Reader rengi: siyah bağlı değil; kırmızı bağlı, saati eşit değil ya da doğrulanmadı; yeşil bağlı ve saati doğrulandı.",
            });
        }).RequireAuthorization(SessionAuthHandler.ReadPolicy);

        // ---- bilgisayarlar
        api.MapGet("/computers", async (InventoryService inv, DeviceService devices, RaceService races, CancellationToken ct) =>
        {
            var views = await inv.ListComputersAsync(ct).ConfigureAwait(false);
            var links = await devices.LinksAsync(views.Select(v => v.Computer), ct).ConfigureAwait(false);
            var status = await races.StatusViewAsync(ct).ConfigureAwait(false);
            return Results.Ok(views.Select(v => ComputerDto(v, links.GetValueOrDefault(v.Computer.Id), status)));
        }).RequireAuthorization(SessionAuthHandler.ReadPolicy);

        api.MapPost("/computers", async (ComputerRequest req, HttpContext http, InventoryService inv, CancellationToken ct) =>
        {
            var c = await inv.CreateComputerAsync(SessionAuthHandler.ActorOf(http), new ComputerInput(req.Name, req.Address, req.Description), ct).ConfigureAwait(false);
            return Results.Ok(ComputerDto(new ComputerView(c, []), null));
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        api.MapPut("/computers/{id:long}", async (long id, ComputerRequest req, HttpContext http, InventoryService inv, CancellationToken ct) =>
        {
            var c = await inv.UpdateComputerAsync(SessionAuthHandler.ActorOf(http), id, new ComputerInput(req.Name, req.Address, req.Description), req.RowVersion, ct).ConfigureAwait(false);
            return Results.Ok(new { id = c.Id, rowVersion = c.RowVersion });
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        api.MapPost("/computers/{id:long}/enabled", async (long id, EnabledRequest req, HttpContext http, InventoryService inv, CancellationToken ct) =>
        {
            var c = await inv.SetComputerEnabledAsync(SessionAuthHandler.ActorOf(http), id, req.Enabled, req.RowVersion, ct).ConfigureAwait(false);
            return Results.Ok(new { id = c.Id, enabled = c.Enabled, rowVersion = c.RowVersion });
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        // ---- Revizyon 70: güvenli cihaz eşleştirme (Web Admin)
        api.MapPost("/computers/{id:long}/pairing-code", async (long id, HttpContext http, DeviceService devices, CancellationToken ct) =>
        {
            var created = await devices.CreatePairingCodeAsync(SessionAuthHandler.ActorOf(http), id, ct).ConfigureAwait(false);
            return Results.Ok(new
            {
                code = created.Code,
                expiresUtc = created.ExpiresUtc,
                lifetimeSeconds = (int)devices.Options.CodeLifetime.TotalSeconds,
                computerId = created.Computer.Id,
                computerName = created.Computer.Name,
            });
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        api.MapPost("/computers/{id:long}/unpair", async (long id, HttpContext http, DeviceService devices, CancellationToken ct) =>
        {
            int revoked = await devices.UnpairAsync(SessionAuthHandler.ActorOf(http), id, ct).ConfigureAwait(false);
            return Results.Ok(new { ok = true, revoked });
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        // ---- Revizyon 70: cihaz (YBT Agent) uç noktaları. Taşıma kuralı: HTTPS ya da açıkça izinli yerel geliştirme HTTP'si.
        var device = api.MapGroup("/device").AddEndpointFilter(async (context, next) =>
        {
            var devices = context.HttpContext.RequestServices.GetRequiredService<DeviceService>();
            if (devices.TransportProblem(context.HttpContext) is { } problem)
            {
                return Results.Json(new { error = problem, code = "https-required" }, statusCode: StatusCodes.Status403Forbidden);
            }
            return await next(context).ConfigureAwait(false);
        });

        device.MapPost("/pair", async (PairingRequest req, HttpContext http, DeviceService devices, CancellationToken ct) =>
        {
            var r = await devices.PairAsync(req, SessionAuthHandler.ClientIp(http), ct).ConfigureAwait(false);
            return Results.Ok(new { computerUid = r.ComputerUid, computerName = r.ComputerName, agentId = r.AgentId, deviceKey = r.DeviceKey, heartbeatSeconds = r.HeartbeatSeconds });
        }).AllowAnonymous();

        device.MapPost("/heartbeat", async (DeviceHello req, HttpContext http, DeviceService devices, CancellationToken ct) =>
            Results.Ok(await devices.HeartbeatAsync(SessionAuthHandler.CredentialOf(http)!, req, SessionAuthHandler.ClientIp(http), ct).ConfigureAwait(false)))
            .RequireAuthorization(SessionAuthHandler.DevicePolicy);

        // Revizyon 92: Agent'ın reader'dan aldığı ham chip okumaları (yalnızca kendi cihaz anahtarıyla; mükerrer = aynı reader + aynı ham satır).
        device.MapPost("/reads", async (DeviceReadsRequest req, HttpContext http, ChipReadService reads, CancellationToken ct) =>
        {
            var r = await reads.SaveAsync(SessionAuthHandler.CredentialOf(http)!, req, ct).ConfigureAwait(false);
            return Results.Ok(new { accepted = r.Accepted, stored = r.Stored, rejected = r.Rejected.Select(x => new { id = x.Id, reason = x.Reason }) });
        }).RequireAuthorization(SessionAuthHandler.DevicePolicy);

        // Revizyon 92: YBT.exe merkezdeki saha okumalarını yarış anahtarıyla OKUR (imleç = sunucu sıra numarası).
        api.MapGet("/races/{uid:guid}/reads", async (Guid uid, long? after, int? limit, ChipReadService reads, CancellationToken ct) =>
            Results.Ok(await reads.ListAsync(uid.ToString(), after ?? 0, limit ?? 2000, ct).ConfigureAwait(false)))
            .RequireAuthorization(SessionAuthHandler.RaceReportPolicy);

        device.MapGet("/readers", async (HttpContext http, DeviceService devices, CancellationToken ct) =>
            Results.Ok(await devices.ReadersForAsync(SessionAuthHandler.CredentialOf(http)!, ct).ConfigureAwait(false)))
            .RequireAuthorization(SessionAuthHandler.DevicePolicy);

        // Revizyon 103: bu bilgisayarın görev mesafelerinin sporcu ↔ chip listesi (yerel GEÇEN SPORCU sayımı için; ad / iletişim bilgisi yok).
        device.MapGet("/chip-map", async (HttpContext http, RaceService races, CancellationToken ct) =>
            Results.Ok(await races.ChipMapForComputerAsync(SessionAuthHandler.CredentialOf(http)!.ComputerId, ct).ConfigureAwait(false)))
            .RequireAuthorization(SessionAuthHandler.DevicePolicy);

        RemoteEndpoints.Map(api, device);   // Revizyon 96 (2. aşama): Uzaktan Yönetim

        // ---- reader'lar
        // Revizyon 59: silme (yalnızca hiç bağlanmamış cihaz; satır sürümü sorgu dizgisinde).
        api.MapDelete("/computers/{id:long}", async (long id, int rowVersion, HttpContext http, InventoryService inv, CancellationToken ct) =>
        {
            await inv.DeleteComputerAsync(SessionAuthHandler.ActorOf(http), id, rowVersion, ct).ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        api.MapGet("/readers", async (InventoryService inv, RaceService races, CancellationToken ct) =>
        {
            var status = await races.StatusViewAsync(ct).ConfigureAwait(false);
            return Results.Ok((await inv.ListReadersAsync(ct).ConfigureAwait(false)).Select(v => ReaderDto(v, status.GetValueOrDefault(v.Reader.Id))));
        }).RequireAuthorization(SessionAuthHandler.ReadPolicy);

        api.MapGet("/readers/methods", () => Results.Ok(Enum.GetValues<ConnectionMethod>().Select(m => new
        {
            code = AdminCodes.Code(m),
            name = AdminCodes.MethodName(m),
            requiresComputer = m == ConnectionMethod.FieldComputer,
        }))).RequireAuthorization(SessionAuthHandler.ReadPolicy);

        api.MapPost("/readers", async (ReaderRequest req, HttpContext http, InventoryService inv, CancellationToken ct) =>
        {
            var r = await inv.CreateReaderAsync(SessionAuthHandler.ActorOf(http), ReaderInputOf(req), ct).ConfigureAwait(false);
            return Results.Ok(new { id = r.Id, rowVersion = r.RowVersion });
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        api.MapPut("/readers/{id:long}", async (long id, ReaderRequest req, HttpContext http, InventoryService inv, CancellationToken ct) =>
        {
            var r = await inv.UpdateReaderAsync(SessionAuthHandler.ActorOf(http), id, ReaderInputOf(req), req.RowVersion, ct).ConfigureAwait(false);
            return Results.Ok(new { id = r.Id, rowVersion = r.RowVersion });
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        api.MapDelete("/readers/{id:long}", async (long id, int rowVersion, HttpContext http, InventoryService inv, CancellationToken ct) =>
        {
            await inv.DeleteReaderAsync(SessionAuthHandler.ActorOf(http), id, rowVersion, ct).ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        api.MapPost("/readers/{id:long}/enabled", async (long id, EnabledRequest req, HttpContext http, InventoryService inv, CancellationToken ct) =>
        {
            var r = await inv.SetReaderEnabledAsync(SessionAuthHandler.ActorOf(http), id, req.Enabled, req.RowVersion, ct).ConfigureAwait(false);
            return Results.Ok(new { id = r.Id, enabled = r.Enabled, rowVersion = r.RowVersion });
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        // ---- YBT entegrasyonu (hazırlık): envanter anlık görüntüsü — oturum ya da inventory:read anahtarı.
        api.MapGet("/inventory/snapshot", async (HttpContext http, InventoryService inv, CancellationToken ct) =>
        {
            var snap = await inv.SnapshotAsync(ct).ConfigureAwait(false);
            string etag = $"\"{snap.ContentSha256}\"";
            if (http.Request.Headers.IfNoneMatch.ToString() == etag) return Results.StatusCode(StatusCodes.Status304NotModified);
            http.Response.Headers.ETag = etag;
            return Results.Ok(snap);
        }).RequireAuthorization(SessionAuthHandler.InventoryPolicy);

        // Revizyon 70: canlı bilgisayar durumu (YBT.exe Envanter ekranı) — oturum ya da inventory:read anahtarı. Anlık görüntüden ayrı: ETag yok.
        api.MapGet("/inventory/status", async (IAdminStore store, DeviceService devices, RaceService races, TimeProvider time, CancellationToken ct) =>
        {
            var status = (await store.ListReaderStatusAsync(ct).ConfigureAwait(false)).ToDictionary(s => s.ReaderId);
            var readers = await store.ListReadersAsync(ct).ConfigureAwait(false);
            var computers = await store.ListComputersAsync(ct).ConfigureAwait(false);
            var links = await devices.LinksAsync(computers, ct).ConfigureAwait(false);
            return Results.Ok(new
            {
                serverUtc = time.GetUtcNow().UtcDateTime,
                onlineWindowSeconds = (int)devices.Options.OnlineWindow.TotalSeconds,
                computers = computers.Select(c => new { deviceUid = c.DeviceUid, name = c.Name, link = LinkDto(links.GetValueOrDefault(c.Id)) }),
                // Revizyon 71: reader'ların güncel durumu (YBT.exe aynı rengi gösterir).
                readers = readers.Select(r => new { deviceUid = r.DeviceUid, name = r.Name, status = races.StatusDto(r, status.GetValueOrDefault(r.Id)) }),
            });
        }).RequireAuthorization(SessionAuthHandler.InventoryPolicy);

        // ---- Revizyon 71: yarışlar
        api.MapGet("/races", async (IAdminStore store, RaceService races, CancellationToken ct) =>
        {
            var view = await races.ViewDataAsync(ct).ConfigureAwait(false);
            var computers = view.Computers.ToDictionary(c => c.Id);
            var readers = view.Readers;
            var status = await races.StatusViewAsync(ct).ConfigureAwait(false);
            var assignments = view.Assignments;
            return Results.Ok((await store.ListRacesAsync(ct).ConfigureAwait(false)).Select(r => new
            {
                id = r.Id, raceUid = r.RaceUid, name = r.Name, date = r.RaceDate, organization = r.Organization, state = RaceService.Code(r.State), stateName = RaceService.Name(r.State),
                rowVersion = r.RowVersion, uploadedUtc = r.UploadedUtc, uploadedBy = r.UploadedBy, activatedUtc = r.ActivatedUtc, startedUtc = r.StartedUtc, finishedUtc = r.FinishedUtc,
                distances = r.Definition.Distances,
                // Revizyon 73: yapılandırma revizyonu, görev dağıtımı ve ana makine (sunucudan bağımsız) noktaları
                revision = r.ConfigRevision, publishedUtc = r.PublishedUtc, fromYbt = r.Definition.Plan is not null,
                mainMachine = (r.Definition.Plan ?? []).Where(i => i.ComputerUid.Length == 0).Select(i => new { pointUid = i.PointUid, readers = i.Readers.Select(x => x.Name) }),
                computers = races.ComputerTasks(r, view),
                points = r.Definition.Points.Select(p => new
                {
                    uid = p.Uid, name = p.Name, role = p.Role,
                    distances = r.Definition.Distances.Where(d => d.Points.Any(x => x.Uid == p.Uid)).Select(d => d.Name),
                    assignments = assignments.Where(a => a.RaceId == r.Id && a.PointUid == p.Uid).Select(a => new
                    {
                        id = a.Id, computerId = a.ComputerId, computerName = computers.GetValueOrDefault(a.ComputerId)?.Name,
                        readers = readers.Where(x => x.ComputerId == a.ComputerId && x.Enabled).Select(x => new { id = x.Id, name = x.Name, ip = x.Ip, status = status.GetValueOrDefault(x.Id) }),
                    }),
                }),
            }));
        }).RequireAuthorization(SessionAuthHandler.ReadPolicy);

        api.MapPut("/races/{uid}", async (string uid, RaceUpload req, HttpContext http, RaceService races, CancellationToken ct) =>
        {
            var r = await races.UploadAsync(uid, req, SessionAuthHandler.ActorOf(http).UserName, SessionAuthHandler.ClientIp(http), ct).ConfigureAwait(false);
            return Results.Ok(new { id = r.Id, raceUid = r.RaceUid, state = RaceService.Code(r.State) });
        }).RequireAuthorization(SessionAuthHandler.RaceUploadPolicy);

        api.MapPost("/races/{uid:guid}/started", async (Guid uid, HttpContext http, RaceService races, CancellationToken ct) =>
            Results.Ok(new { changed = await races.MarkStartedAsync(uid.ToString(), SessionAuthHandler.ActorOf(http).UserName, SessionAuthHandler.ClientIp(http), ct).ConfigureAwait(false) }))
            .RequireAuthorization(SessionAuthHandler.RaceReportPolicy);

        // Revizyon 82: mesafe / grup resmi startları (verilmiş start değişmez; saha görevine eklenir).
        api.MapPost("/races/{uid:guid}/official-starts", async (Guid uid, OfficialStartsReport req, HttpContext http, RaceService races, CancellationToken ct) =>
        {
            var r = await races.RecordOfficialStartsAsync(uid.ToString(), req, SessionAuthHandler.ActorOf(http).UserName, SessionAuthHandler.ClientIp(http), ct).ConfigureAwait(false);
            return Results.Ok(new { saved = r.Saved, unchanged = r.Unchanged, conflicts = r.Conflicts, state = r.State });
        }).RequireAuthorization(SessionAuthHandler.RaceReportPolicy);

        // Revizyon 84: Yarışı Sıfırla — mesafenin resmi startı geçmişe alınır, deneme numarası artar (diğer mesafeler değişmez).
        api.MapPost("/races/{uid:guid}/official-starts/reset", async (Guid uid, StartResetReport req, HttpContext http, RaceService races, CancellationToken ct) =>
        {
            var r = await races.ResetOfficialStartsAsync(uid.ToString(), req, SessionAuthHandler.ActorOf(http).UserName, SessionAuthHandler.ClientIp(http), ct).ConfigureAwait(false);
            return Results.Ok(new { reset = r.Reset, unchanged = r.Unchanged, problems = r.Problems, state = r.State });
        }).RequireAuthorization(SessionAuthHandler.RaceReportPolicy);

        api.MapPost("/readers/status", async (ReaderStatusRequest req, RaceService races, CancellationToken ct) =>
            Results.Ok(new { saved = await races.ReportFromMainAsync(req.Readers, ct).ConfigureAwait(false) })).RequireAuthorization(SessionAuthHandler.RaceReportPolicy);

        // ---- Revizyon 73: yarışı gönder + saha görevlerini yayımla (tek işlem), dağıtım durumu
        api.MapPost("/races/{uid:guid}/publish", async (Guid uid, RacePublish req, HttpContext http, RaceService races, CancellationToken ct) =>
        {
            var r = await races.PublishAsync(uid.ToString(), req, SessionAuthHandler.ActorOf(http).UserName, SessionAuthHandler.ClientIp(http), ct).ConfigureAwait(false);
            bool refused = r.Problems.Count > 0;
            return Results.Json(new
            {
                ok = !refused, checkOnly = req.CheckOnly, changed = r.Changed, revision = r.Race?.ConfigRevision ?? 0, existing = r.Existing, problems = r.Problems,
                error = refused ? "Yarış gönderilemedi: " + r.Problems[0].Where + " — " + r.Problems[0].Text : null,
            }, statusCode: refused && !req.CheckOnly ? StatusCodes.Status409Conflict : StatusCodes.Status200OK);
        }).RequireAuthorization(SessionAuthHandler.RacePublishPolicy);

        api.MapGet("/races/{uid:guid}/status", async (Guid uid, RaceService races, CancellationToken ct) =>
            await races.StatusOfAsync(uid.ToString(), ct).ConfigureAwait(false) is { } status ? Results.Ok(status) : throw new StoreNotFoundException("Yarış merkezi sunucuda yok."))
            .RequireAuthorization(SessionAuthHandler.RaceStatusPolicy);

        api.MapPost("/races/{id:long}/state", async (long id, RaceStateRequest req, HttpContext http, RaceService races, CancellationToken ct) =>
        {
            var target = req.State switch
            {
                "stored" => RaceState.Stored,
                "active" => RaceState.Active,
                "running" => RaceState.Running,
                "finished" => RaceState.Finished,
                _ => throw new AdminValidationException("Yarış durumu geçersiz."),
            };
            var r = await races.SetStateAsync(SessionAuthHandler.ActorOf(http), id, target, req.RowVersion, ct).ConfigureAwait(false);
            return Results.Ok(new { id = r.Id, state = RaceService.Code(r.State), rowVersion = r.RowVersion });
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        api.MapPost("/races/{id:long}/assignments", async (long id, RaceAssignRequest req, HttpContext http, RaceService races, CancellationToken ct) =>
        {
            var a = await races.AssignAsync(SessionAuthHandler.ActorOf(http), id, req.PointUid, req.ComputerId, ct).ConfigureAwait(false);
            return Results.Ok(new { id = a.Id });
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        api.MapDelete("/races/{id:long}/assignments/{assignmentId:long}", async (long id, long assignmentId, HttpContext http, RaceService races, CancellationToken ct) =>
        {
            await races.UnassignAsync(SessionAuthHandler.ActorOf(http), id, assignmentId, ct).ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        api.MapGet("/settings/clock", async (RaceService races, CancellationToken ct) => Results.Ok(await races.ClockSettingsAsync(ct).ConfigureAwait(false)))
            .RequireAuthorization(SessionAuthHandler.ReadPolicy);

        api.MapPut("/settings/clock", async (ClockSettings req, HttpContext http, RaceService races, CancellationToken ct) =>
            Results.Ok(await races.SaveClockSettingsAsync(SessionAuthHandler.ActorOf(http), req, ct).ConfigureAwait(false))).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        // ---- kullanıcılar
        api.MapGet("/users", async (IAdminStore store, TimeProvider time, CancellationToken ct) =>
        {
            var now = time.GetUtcNow().UtcDateTime;
            var users = await store.ListUsersAsync(ct).ConfigureAwait(false);
            var list = new List<object>();
            foreach (var u in users) list.Add(UserDto(u, await store.CountActiveSessionsAsync(u.Id, now, ct).ConfigureAwait(false), now));
            return Results.Ok(list);
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        api.MapPost("/users", async (UserCreateRequest req, HttpContext http, AuthService auth, CancellationToken ct) =>
        {
            var u = await auth.CreateUserAsync(SessionAuthHandler.ActorOf(http), req.UserName, req.DisplayName, ParseRole(req.Role), req.Password, ct).ConfigureAwait(false);
            return Results.Ok(UserDto(u));
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        api.MapPut("/users/{id:long}", async (long id, UserUpdateRequest req, HttpContext http, AuthService auth, CancellationToken ct) =>
        {
            var u = await auth.UpdateUserAsync(SessionAuthHandler.ActorOf(http), id, req.DisplayName, ParseRole(req.Role), req.Enabled, ct).ConfigureAwait(false);
            return Results.Ok(UserDto(u));
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        api.MapPost("/users/{id:long}/password", async (long id, PasswordResetRequest req, HttpContext http, AuthService auth, CancellationToken ct) =>
        {
            await auth.ResetPasswordAsync(SessionAuthHandler.ActorOf(http), id, req.Password, ct).ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        // ---- işlem kayıtları
        api.MapGet("/audit", async (int? limit, string? q, IAdminStore store, CancellationToken ct) =>
            Results.Ok((await store.ListAuditAsync(limit ?? 200, q, ct).ConfigureAwait(false)).Select(a => new
            {
                id = a.Id, atUtc = a.AtUtc, user = a.UserName, action = a.Action, target = a.Target, detail = a.Detail, clientIp = a.ClientIp, success = a.Success,
            }))).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        // ---- entegrasyon anahtarları (Ayarlar)
        api.MapGet("/api-keys", async (ApiKeyService keys, CancellationToken ct) =>
            Results.Ok((await keys.ListAsync(ct).ConfigureAwait(false)).Select(KeyDto))).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        api.MapPost("/api-keys", async (ApiKeyRequest req, HttpContext http, ApiKeyService keys, CancellationToken ct) =>
        {
            var created = await keys.CreateAsync(SessionAuthHandler.ActorOf(http), req.Name, ct, req.AllowRaces, req.PublishOnly).ConfigureAwait(false);
            return Results.Ok(new { key = KeyDto(created.Key), secret = created.Secret });
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        api.MapPost("/api-keys/{id:long}/revoke", async (long id, HttpContext http, ApiKeyService keys, CancellationToken ct) =>
        {
            await keys.RevokeAsync(SessionAuthHandler.ActorOf(http), id, ct).ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        }).RequireAuthorization(SessionAuthHandler.AdminPolicy);

        // ---- Ayarlar (salt okunur yapılandırma özeti; parola / bağlantı metni yok)
        api.MapGet("/settings", (DatabaseSettings db, IConfiguration config, Logging.FileLoggerProvider fileLog, AuthService auth) => Results.Ok(new
        {
            listen = config["urls"] is { Length: > 0 } u ? u : Configuration.ServerSecurity.DefaultUrl,
            database = db.Description,
            logDirectory = fileLog.Directory,
            sessionIdleMinutes = auth.Options.IdleTimeout.TotalMinutes,
            sessionAbsoluteHours = auth.Options.AbsoluteTimeout.TotalHours,
            maxFailedLogins = auth.Options.MaxFailedLogins,
            lockoutMinutes = auth.Options.LockoutDuration.TotalMinutes,
            schemaLatest = Migrations.Latest,
        })).RequireAuthorization(SessionAuthHandler.AdminPolicy);
    }

    /// <summary>
    /// <c>/api/</c> istekleri için: (1) değiştiren isteklerde <see cref="CsrfHeader"/> zorunlu ve Origin (varsa) aynı site olmalı; (2) iş kuralı /
    /// depo istisnaları JSON yanıta çevrilir (400 / 403 / 404 / 409 / 503). Beklenmeyen hatalar genel hata işleyicisine gider (ayrıntı yanıtta yok).
    /// </summary>
    public static async Task ApiGuard(HttpContext http, Func<Task> next)
    {
        if (!http.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            await next().ConfigureAwait(false);
            return;
        }
        if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method) && !HttpMethods.IsOptions(http.Request.Method))
        {
            string origin = http.Request.Headers.Origin.ToString();
            bool sameOrigin = origin.Length == 0 || string.Equals(origin, $"{http.Request.Scheme}://{http.Request.Host}", StringComparison.OrdinalIgnoreCase);
            if (http.Request.Headers[CsrfHeader] != "1" || !sameOrigin)
            {
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
                await http.Response.WriteAsJsonAsync(new { error = "İstek reddedildi (güvenlik üst bilgisi eksik ya da farklı kaynak)." }).ConfigureAwait(false);
                return;
            }
        }
        try
        {
            await next().ConfigureAwait(false);
        }
        catch (Exception ex) when (Map(ex) is { } status && !http.Response.HasStarted)
        {
            http.Response.Clear();
            http.Response.StatusCode = status;
            await http.Response.WriteAsJsonAsync(new { error = ex.Message, field = (ex as StoreDuplicateException)?.Field }).ConfigureAwait(false);
        }
    }

    private static int? Map(Exception ex) => ex switch
    {
        AdminValidationException => StatusCodes.Status400BadRequest,
        BadHttpRequestException => StatusCodes.Status400BadRequest,
        JsonException => StatusCodes.Status400BadRequest,
        UnauthorizedAccessException => StatusCodes.Status403Forbidden,
        StoreNotFoundException => StatusCodes.Status404NotFound,
        StoreConflictException or StoreDuplicateException => StatusCodes.Status409Conflict,
        StoreUnavailableException => StatusCodes.Status503ServiceUnavailable,
        PairingRejectedException => StatusCodes.Status400BadRequest,
        PairingLockedException => StatusCodes.Status429TooManyRequests,
        _ => null,
    };

    // ===================================================================== yanıt biçimleri

    private static UserRole ParseRole(string? role) => role switch
    {
        "admin" => UserRole.Admin,
        "viewer" => UserRole.Viewer,
        _ => throw new AdminValidationException("Rol \"admin\" ya da \"viewer\" olmalı."),
    };

    private static ReaderInput ReaderInputOf(ReaderRequest r)
    {
        ConnectionMethod method;
        try
        {
            method = AdminCodes.ParseMethod(r.ConnectionMethod ?? "unset");
        }
        catch (FormatException)
        {
            throw new AdminValidationException("Bağlantı yöntemi geçersiz.");
        }
        return new ReaderInput(r.Name, r.Ip, r.TcpPort, r.ComputerId, method, r.Description, r.ControlPort);
    }

    private static object UserDto(AdminUser u) => UserDto(u, null, null);

    private static object UserDto(AdminUser u, int? activeSessions, DateTime? now) => new
    {
        id = u.Id,
        userName = u.UserName,
        displayName = u.DisplayName,
        role = AdminCodes.Code(u.Role),
        roleName = AdminCodes.RoleName(u.Role),
        enabled = u.Enabled,
        locked = now is not null && u.LockedUntilUtc > now,
        mustChangePassword = u.MustChangePassword,
        lastLoginUtc = u.LastLoginUtc,
        createdUtc = u.CreatedUtc,
        createdBy = u.CreatedBy,
        activeSessions,
    };

    private static string StateName(DeviceState s) => s switch
    {
        DeviceState.Online => "Bağlı",
        DeviceState.Offline => "Bağlı değil",
        _ => "Bilinmiyor",
    };

    /// <summary>Revizyon 70: bağlantı görünümü. Anahtar / kod yok; yalnızca durum ve Agent'ın bildirdiği bilgiler.</summary>
    private static object LinkDto(DeviceLink? link)
    {
        var l = link ?? new DeviceLink(DeviceConnection.Unpaired, null, null);
        return new
        {
            connection = l.Connection switch { DeviceConnection.Online => "online", DeviceConnection.Offline => "offline", _ => "unpaired" },
            connectionName = l.Connection switch { DeviceConnection.Online => "Çevrimiçi", DeviceConnection.Offline => "Çevrimdışı", _ => "Henüz eşleştirilmemiş" },
            paired = l.Credential is not null,
            pairedUtc = l.Credential?.CreatedUtc,
            agentId = l.Credential?.AgentId,
            machineName = l.Credential?.MachineName,
            localIps = l.Credential?.LocalIps,
            agentVersion = l.Credential?.AgentVersion,
            osVersion = l.Credential?.OsVersion,
            lastHeartbeatUtc = l.Credential?.LastHeartbeatUtc,
            pendingCodeExpiresUtc = l.CodeExpiresUtc,
        };
    }

    private static object ComputerDto(ComputerView v, DeviceLink? link, IReadOnlyDictionary<long, object>? status = null) => new
    {
        id = v.Computer.Id,
        name = v.Computer.Name,
        deviceUid = v.Computer.DeviceUid,
        address = v.Computer.Address,
        description = v.Computer.Description,
        enabled = v.Computer.Enabled,
        state = AdminCodes.Code(v.Computer.State),
        stateName = StateName(v.Computer.State),
        lastSeenUtc = v.Computer.LastSeenUtc,
        rowVersion = v.Computer.RowVersion,
        readers = v.Readers.Select(r => new { id = r.Id, name = r.Name, enabled = r.Enabled, status = status?.GetValueOrDefault(r.Id) }),
        link = LinkDto(link),
    };

    private static object ReaderDto(ReaderView v, object? status) => new
    {
        id = v.Reader.Id,
        name = v.Reader.Name,
        deviceUid = v.Reader.DeviceUid,
        ip = v.Reader.Ip,
        tcpPort = v.Reader.TcpPort,
        dataPort = v.Reader.DataPort,
        controlPort = v.Reader.ControlPort,
        computerId = v.Reader.ComputerId,
        computerName = v.Computer?.Name,
        computerEnabled = v.Computer?.Enabled,
        connectionMethod = AdminCodes.Code(v.Reader.Method),
        connectionMethodName = AdminCodes.MethodName(v.Reader.Method),
        // Revizyon 71: READER RENK STANDARDI (renk, bağlantı, saat) — tek karar yeri RaceService / ReaderStatusStandard.
        status,
        lastSeenUtc = v.Reader.LastSeenUtc,
        description = v.Reader.Description,
        enabled = v.Reader.Enabled,
        rowVersion = v.Reader.RowVersion,
    };

    private static object KeyDto(ApiKey k) => new
    {
        id = k.Id, name = k.Name, prefix = k.Prefix, scope = k.Scope, createdUtc = k.CreatedUtc, createdBy = k.CreatedBy, lastUsedUtc = k.LastUsedUtc,
        revokedUtc = k.RevokedUtc,
    };
}
