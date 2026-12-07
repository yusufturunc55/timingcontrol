using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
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
/// Yalnızca yerel adreste dinler (<see cref="ServerSecurity"/>); kimlik doğrulama, Web Admin, Agent, chip aktarımı ve uzaktan yönetim HENÜZ YOK —
/// ileride <c>/api/v1/...</c> altında ayrı modüller olarak eklenecek. Windows YBT uygulamasından bağımsızdır.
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
        foreach (var endpoint in builder.Configuration.GetSection("Kestrel:Endpoints").GetChildren())
        {
            ServerSecurity.ValidateUrls(endpoint["Url"] ?? "");
        }
        string urls = ServerSecurity.ValidateUrls(builder.Configuration["urls"]);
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
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

        var app = builder.Build();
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

        MapEndpoints(app);

        app.Lifetime.ApplicationStarted.Register(() =>
        {
            // İkinci savunma: gerçekten dinlenen adresler yerel değilse sunucu durdurulur.
            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
            var external = addresses.Where(a => !ServerSecurity.IsLoopbackUrl(a)).ToList();
            if (external.Count > 0)
            {
                log.LogCritical("Güvenlik: yerel olmayan adreste dinleniyor ({Addresses}); sunucu durduruluyor.", string.Join(", ", external));
                app.Lifetime.StopApplication();
                return;
            }
            log.LogInformation("YBT.Server başladı v{Version} (Revizyon {Revision}); dinleme: {Addresses}; ortam: {Environment}; veritabanı: {Database}; günlük: {LogDir}",
                ServerVersion.Version, ServerVersion.Revision, addresses.Count > 0 ? string.Join(", ", addresses) : urls, app.Environment.EnvironmentName,
                dbSettings.Description, fileLog.Directory);
            if (dbSettings.Problem is { } problem) log.LogWarning("Veritabanı yapılandırması: {Problem}", problem);
            if (dbSettings.Warning is { } warning) log.LogWarning("Veritabanı yapılandırması: {Warning}", warning);
        });
        app.Lifetime.ApplicationStopping.Register(() => log.LogInformation("YBT.Server durduruluyor (çalışma süresi {Uptime}).",
            ServerClock.UptimeText(app.Services.GetRequiredService<ServerClock>().Uptime)));
        return app;
    }

    private static void MapEndpoints(WebApplication app)
    {
        app.MapGet("/health/live", (ServerClock clock) => Results.Ok(new
        {
            status = "live",
            version = ServerVersion.Version,
            utc = ServerClock.UtcNow,
            uptimeSeconds = Math.Round(clock.Uptime.TotalSeconds, 0),
        }));

        app.MapGet("/health/ready", async (DatabaseProbe probe, CancellationToken ct) =>
        {
            var db = await probe.CheckAsync(ct).ConfigureAwait(false);
            return Results.Json(new { status = db.State == DatabaseState.Connected ? "ready" : "not-ready", database = db },
                statusCode: db.State == DatabaseState.Connected ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
        });

        app.MapGet("/health", async (DatabaseProbe probe, ServerClock clock, CancellationToken ct) =>
        {
            var db = await probe.CheckAsync(ct).ConfigureAwait(false);
            bool ok = db.State == DatabaseState.Connected;
            return Results.Json(new
            {
                status = ok ? "healthy" : "degraded",
                version = ServerVersion.Version,
                revision = ServerVersion.Revision,
                utc = ServerClock.UtcNow,
                uptimeSeconds = Math.Round(clock.Uptime.TotalSeconds, 0),
                uptime = ServerClock.UptimeText(clock.Uptime),
                database = db,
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
