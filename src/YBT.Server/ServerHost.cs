using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Ybt.Server.Admin;
using Ybt.Server.Configuration;
using Ybt.Server.Database;
using Ybt.Server.Diagnostics;
using Ybt.Server.Logging;

namespace Ybt.Server;

/// <summary>
/// Revizyon 56: YBT merkezi sunucusunun kurulumu — yalnızca temel altyapı:
/// <list type="bullet">
/// <item><c>GET /health/live</c> — süreç çalışıyor (veritabanına bakmaz).</item>
/// <item><c>GET /health/ready</c> — veritabanı bağlantısı (200 / 503).</item>
/// <item><c>GET /health</c> — özet: sürüm, çalışma süresi, UTC, veritabanı (200 / 503).</item>
/// <item><c>GET /api/v1/server/info</c> — sürüm, revizyon, başlama zamanı, çalışma süresi, ortam.</item>
/// <item><c>GET /api/v1/time</c> — UTC referans zamanı ve sistem saatinin NTP eşitleme durumu.</item>
/// </list>
/// Revizyon 58: Web Admin paneli (gömülü statik sayfalar, <c>/</c>) ve <see cref="AdminEndpoints"/> (<c>/api/v1</c>: giriş / oturum, Dashboard,
/// bilgisayar ve reader envanteri, kullanıcılar, işlem kayıtları, entegrasyon anahtarları). Veri mevcut <c>ybt</c> veritabanında, sürümlendirilmiş
/// migration'larla (<see cref="Database.Migrations"/>). Yalnızca yerel adreste dinler (<see cref="ServerSecurity"/>); Agent, canlı chip aktarımı ve
/// uzaktan yönetim HENÜZ YOK. Windows YBT uygulamasından bağımsızdır.
/// </summary>
public static class ServerHost
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);

        // ---- Güvenlik: yalnızca yerel dinleme (kural dışında sunucu başlamaz).
        if (!string.IsNullOrWhiteSpace(builder.Configuration["http_ports"]) || !string.IsNullOrWhiteSpace(builder.Configuration["https_ports"]))
        {
            throw new InvalidOperationException("Güvenlik: HTTP_PORTS / HTTPS_PORTS bütün ağ arayüzlerinde dinler ve bu aşamada kullanılamaz. ASPNETCORE_URLS=http://127.0.0.1:5080 kullanın.");
        }
        // Revizyon 59: Docker container modu (yalnızca açıkça istenirse ve gerçekten container içindeyse; ServerSecurity.IsContainerMode).
        bool containerMode = ServerSecurity.IsContainerMode(builder.Configuration);
        foreach (var endpoint in builder.Configuration.GetSection("Kestrel:Endpoints").GetChildren())
        {
            ServerSecurity.ValidateUrls(endpoint["Url"] ?? "", containerMode);
        }
        string urls = ServerSecurity.ValidateUrls(builder.Configuration["urls"], containerMode);
        builder.WebHost.UseUrls(urls);
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = 1024 * 1024;
        });

        // ---- Kayıtlar: konsol (systemd journal) + günlük dosyası.
        var fileLog = new FileLoggerProvider(FileLoggerProvider.ResolveDirectory(builder.Configuration));
        builder.Logging.AddProvider(fileLog);
        // Fabrikayla kayıt: kapsayıcı kapanınca dosya kapatılır (Dispose birden çok kez güvenli).
        builder.Services.AddSingleton(_ => fileLog);

        // ---- Servisler.
        var dbSettings = DatabaseSettings.Load(builder.Configuration);
        builder.Services.AddSingleton(dbSettings);
        builder.Services.AddSingleton<DatabaseProbe>();
        builder.Services.AddSingleton<ServerClock>();
        // Revizyon 58: Web Admin servisleri. TryAdd: testler bellek içi depo / sahte saat verebilir (configure geri çağrısında).
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddSingleton(new PasswordHasher());
        builder.Services.TryAddSingleton(new AuthOptions());
        builder.Services.TryAddSingleton<IAdminStore, PostgresAdminStore>();
        builder.Services.TryAddSingleton(_ => new SystemMetrics());
        builder.Services.AddSingleton<AuthService>();
        builder.Services.AddSingleton<InventoryService>();
        builder.Services.AddSingleton<ApiKeyService>();
        // Revizyon 70: güvenli cihaz eşleştirme / heartbeat (testler kendi ayarını verebilir).
        builder.Services.TryAddSingleton(DeviceOptions.From(builder.Configuration));
        builder.Services.AddSingleton<RaceService>();
        builder.Services.AddSingleton<WebResultsService>();   // Revizyon 91
        builder.Services.AddSingleton<ChipReadService>();     // Revizyon 92
        builder.Services.AddSingleton<RemoteCommandService>(); // Revizyon 96 (2. aşama)
        builder.Services.AddSingleton<RemoteViewService>();
        builder.Services.AddSingleton<LiveDataService>();     // Revizyon 96
        builder.Services.AddSingleton<PassedAthleteService>(); // Revizyon 99
        builder.Services.AddSingleton<DeviceService>();
        // Revizyon 87: ana YBT.exe tek seferlik yönetim eşleştirmesi.
        builder.Services.AddSingleton<ManagementPairingService>();
        // Revizyon 59: ASP.NET Core Data Protection YBT'de hiçbir veriyi korumaz (oturum = veritabanındaki belirteç özeti). Anahtarlar diske
        // (container'da kalıcı olmayan, şifresiz) yazılmasın diye bellekte tutulur.
        Microsoft.AspNetCore.DataProtection.DataProtectionBuilderExtensions.UseEphemeralDataProtectionProvider(builder.Services.AddDataProtection());
        builder.Services.AddAuthentication(SessionAuthHandler.SchemeName)
            .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, SessionAuthHandler>(SessionAuthHandler.SchemeName, null);
        builder.Services.AddAuthorization(SessionAuthHandler.AddPolicies);
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

        // Revizyon 59: ters vekil (Nginx) arkasında istemci IP'si ve şema (https) YALNIZCA yapılandırılmış güvenilir vekil ağından kabul edilir
        // (Origin denetimi ve Secure çerez gerçek şemayı görür). Tanımsızsa X-Forwarded-* başlıkları yok sayılır.
        var trustedProxy = ProxySettings.TrustedNetwork(builder.Configuration);
        if (trustedProxy is { } network)
        {
            builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(o =>
            {
                o.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
                o.KnownIPNetworks.Clear();
                o.KnownProxies.Clear();
                o.KnownIPNetworks.Add(network);
                o.ForwardLimit = 1;
            });
        }

        var app = builder.Build();
        if (trustedProxy is not null) app.UseForwardedHeaders();
        // Kayıt sağlayıcısı kapsayıcıdan bir kez çözülür: uygulama kapanınca (Dispose) günlük dosyası kapatılır.
        _ = app.Services.GetRequiredService<FileLoggerProvider>();
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("YBT.Server");

        // İstek kaydı ve güvenlik üst bilgileri en dışta: hata yanıtında da (exception handler başlıkları temizlese de) uygulanır.
        app.Use(async (context, next) =>
        {
            var sw = Stopwatch.StartNew();
            context.Response.OnStarting(() =>
            {
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                context.Response.Headers["Cache-Control"] = "no-store";
                // Revizyon 58: Web Admin sayfaları yalnızca kendi dosyalarını yükler (satır içi betik / stil yok), çerçeve içine alınamaz.
                context.Response.Headers["Content-Security-Policy"] =
                    "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
                context.Response.Headers["X-Frame-Options"] = "DENY";
                context.Response.Headers["Referrer-Policy"] = "no-referrer";
                return Task.CompletedTask;
            });
            try
            {
                await next(context).ConfigureAwait(false);
            }
            finally
            {
                log.LogInformation("HTTP {Method} {Path} → {Status} ({Elapsed} ms, iz {TraceId})",
                    context.Request.Method, context.Request.Path, context.Response.StatusCode, Math.Round(sw.Elapsed.TotalMilliseconds, 1), context.TraceIdentifier);
            }
        });
        app.UseExceptionHandler(errors => errors.Run(async context =>
        {
            var feature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
            log.LogError(feature?.Error, "İşlenmeyen hata: {Method} {Path} (iz {TraceId})", context.Request.Method, context.Request.Path, context.TraceIdentifier);
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            // Hata ayrıntısı (yığın, bağlantı bilgisi) yanıta yazılmaz; iz numarasıyla günlükte bulunur.
            await context.Response.WriteAsJsonAsync(new { error = "Sunucu hatası", traceId = context.TraceIdentifier }).ConfigureAwait(false);
        }));

        // Revizyon 58: /api/ için güvenlik üst bilgisi denetimi ve iş kuralı hatalarının JSON yanıtı; ardından kimlik doğrulama ve gömülü Web Admin sayfaları.
        app.Use(AdminEndpoints.ApiGuard);
        var webRoot = new EmbeddedFileProvider(typeof(ServerHost).Assembly, WebRootNamespace);
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = webRoot });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = webRoot });
        app.UseAuthentication();
        app.UseAuthorization();

        MapEndpoints(app);
        AdminEndpoints.Map(app);

        app.Lifetime.ApplicationStarted.Register(() =>
        {
            // İkinci savunma: gerçekten dinlenen adresler yerel değilse sunucu durdurulur.
            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
            var external = addresses.Where(a => !ServerSecurity.IsAllowedListenUrl(a, containerMode)).ToList();
            if (external.Count > 0)
            {
                log.LogCritical("Güvenlik: yerel olmayan adreste dinleniyor ({Addresses}); sunucu durduruluyor.", string.Join(", ", external));
                app.Lifetime.StopApplication();
                return;
            }
            log.LogInformation("YBT.Server başladı v{Version} (Revizyon {Revision}); dinleme: {Addresses}; ortam: {Environment}; kurulum: {Deployment}; veritabanı: {Database}; günlük: {LogDir}",
                ServerVersion.Version, ServerVersion.Revision, addresses.Count > 0 ? string.Join(", ", addresses) : urls, app.Environment.EnvironmentName,
                containerMode ? "Docker container (iç ağ; port yalnızca Nginx üzerinden)" : "yerel", dbSettings.Description, fileLog.Directory);
            if (dbSettings.Problem is { } problem) log.LogWarning("Veritabanı yapılandırması: {Problem}", problem);
            if (dbSettings.Warning is { } warning) log.LogWarning("Veritabanı yapılandırması: {Warning}", warning);
            // Revizyon 58: şema (migration) denetimi arka planda; veritabanı yoksa sunucu yine başlar (sağlık uç noktaları durumu gösterir).
            var store = app.Services.GetRequiredService<IAdminStore>();
            _ = Task.Run(async () =>
            {
                try
                {
                    await store.EnsureSchemaAsync(app.Lifetime.ApplicationStopping).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Sunucu kapanırken iptal edildi; sonraki ilk istekte yeniden denenir.
                }
            });
        });
        app.Lifetime.ApplicationStopping.Register(() => log.LogInformation("YBT.Server durduruluyor (çalışma süresi {Uptime}).",
            ServerClock.UptimeText(app.Services.GetRequiredService<ServerClock>().Uptime)));
        return app;
    }

    /// <summary>Gömülü Web Admin dosyalarının kaynak adı öneki (csproj: LogicalName).</summary>
    public const string WebRootNamespace = "Ybt.Server.wwwroot";

    private static void MapEndpoints(WebApplication app)
    {
        app.MapGet("/health/live", (ServerClock clock) => Results.Ok(new
        {
            status = "live",
            version = ServerVersion.Version,
            utc = ServerClock.UtcNow,
            uptimeSeconds = Math.Round(clock.Uptime.TotalSeconds, 0),
        }));

        // Revizyon 58: hazır = veritabanı bağlı VE şema (migration) uygulanmış (güncelleme betiği bunu bekler).
        app.MapGet("/health/ready", async (DatabaseProbe probe, IAdminStore store, CancellationToken ct) =>
        {
            var db = await probe.CheckAsync(ct).ConfigureAwait(false);
            var schema = db.State == DatabaseState.Connected ? await store.EnsureSchemaAsync(ct).ConfigureAwait(false) : store.Schema;
            bool ready = db.State == DatabaseState.Connected && schema.Usable;
            return Results.Json(new { status = ready ? "ready" : "not-ready", database = db, schema },
                statusCode: ready ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
        }).AllowAnonymous();

        app.MapGet("/health", async (DatabaseProbe probe, IAdminStore store, ServerClock clock, CancellationToken ct) =>
        {
            var db = await probe.CheckAsync(ct).ConfigureAwait(false);
            var schema = db.State == DatabaseState.Connected ? await store.EnsureSchemaAsync(ct).ConfigureAwait(false) : store.Schema;
            bool ok = db.State == DatabaseState.Connected && schema.Usable;
            return Results.Json(new
            {
                status = ok ? "healthy" : "degraded",
                version = ServerVersion.Version,
                revision = ServerVersion.Revision,
                utc = ServerClock.UtcNow,
                uptimeSeconds = Math.Round(clock.Uptime.TotalSeconds, 0),
                uptime = ServerClock.UptimeText(clock.Uptime),
                database = db,
                schema,
            }, statusCode: ok ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
        });

        var v1 = app.MapGroup("/api/v1");
        v1.MapGet("/server/info", (ServerClock clock, IHostEnvironment env) => Results.Ok(new
        {
            name = "YBT.Server",
            version = ServerVersion.Version,
            revision = ServerVersion.Revision,
            startedUtc = clock.StartedUtc,
            utc = ServerClock.UtcNow,
            uptimeSeconds = Math.Round(clock.Uptime.TotalSeconds, 0),
            uptime = ServerClock.UptimeText(clock.Uptime),
            environment = env.EnvironmentName,
            os = RuntimeInformation.OSDescription,
            runtime = RuntimeInformation.FrameworkDescription,
        }));

        v1.MapGet("/time", async (ServerClock clock, CancellationToken ct) =>
        {
            var sync = await clock.GetSyncAsync(ct).ConfigureAwait(false);
            var now = ServerClock.UtcNow;
            return Results.Ok(new
            {
                utc = now,
                unixMilliseconds = new DateTimeOffset(now).ToUnixTimeMilliseconds(),
                source = "Sunucu sistem saati (UTC)",
                ntpSynchronized = sync.Synchronized,
                ntpDetail = sync.Detail,
            });
        });
    }
}
