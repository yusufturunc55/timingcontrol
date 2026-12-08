using System.Net;
using Microsoft.AspNetCore.TestHost;
using Ybt.Server.Diagnostics;

namespace Server.Tests;

/// <summary>
/// Revizyon 60: merkezi envanter senkronizasyonu için sunucu kuralları — aynı yerel IP'li reader'lar farklı bilgisayarlarda, bir bilgisayara birden
/// çok reader, ad / IP değişiminde kimliğin korunması, anlık görüntüde bilgisayar-reader ilişkisi ve devre dışı işareti, salt okuma anahtarı;
/// Docker container'da saat denetimi (timedatectl çağrılmaz, NTP "eşitli" gösterilmez).
/// </summary>
public sealed partial class WebAdminTests
{
    [Fact]
    public async Task Revizyon60_ayni_yerel_ip_farkli_bilgisayarlarda_ayni_bilgisayarda_red()
    {
        await CreateAdminAsync();
        await using var app = await StartAsync();
        var b = new Browser(app.GetTestClient());
        await b.Login("yonetici", AdminPassword);
        long com1 = (await b.Json(await b.Post("/api/v1/computers", new { name = "SPOR-COM1" }))).GetProperty("id").GetInt64();
        long com2 = (await b.Json(await b.Post("/api/v1/computers", new { name = "SPOR-COM2" }))).GetProperty("id").GetInt64();

        await b.Json(await b.Post("/api/v1/readers", new { name = "COM1-RD1", ip = "192.168.1.100", tcpPort = 10000, computerId = com1, connectionMethod = "field_computer" }));
        await b.Json(await b.Post("/api/v1/readers", new { name = "COM1-RD2", ip = "192.168.1.101", tcpPort = 10000, computerId = com1, connectionMethod = "field_computer" }));
        // Başka bilgisayarın yerel ağında aynı IP:port.
        await b.Json(await b.Post("/api/v1/readers", new { name = "COM2-RD1", ip = "192.168.1.100", tcpPort = 10000, computerId = com2, connectionMethod = "field_computer" }));
        // Aynı bilgisayarda aynı IP:port reddedilir.
        var clash = await b.Post("/api/v1/readers", new { name = "COM1-RD3", ip = "192.168.1.100", tcpPort = 10000, computerId = com1, connectionMethod = "field_computer" });
        Assert.Equal(HttpStatusCode.BadRequest, clash.StatusCode);
        Assert.Contains("COM1-RD1", await clash.Content.ReadAsStringAsync());

        var pcs = (await b.GetJson("/api/v1/computers")).EnumerateArray().ToList();
        var c1 = pcs.Single(c => c.GetProperty("name").GetString() == "SPOR-COM1");
        Assert.Equal(["COM1-RD1", "COM1-RD2"], c1.GetProperty("readers").EnumerateArray().Select(r => r.GetProperty("name").GetString()));
    }

    [Fact]
    public async Task Revizyon60_anlik_goruntu_iliski_devre_disi_ve_kimlik_ad_ip_degisiminde_korunur()
    {
        await CreateAdminAsync();
        await using var app = await StartAsync();
        var b = new Browser(app.GetTestClient());
        await b.Login("yonetici", AdminPassword);
        var pc = await b.Json(await b.Post("/api/v1/computers", new { name = "SPOR-COM1", address = "10.5.0.10" }));
        long pcId = pc.GetProperty("id").GetInt64();
        string pcUid = pc.GetProperty("deviceUid").GetString()!;
        await b.Json(await b.Post("/api/v1/readers", new { name = "COM1-RD1", ip = "192.168.1.100", tcpPort = 10000, computerId = pcId, connectionMethod = "field_computer" }));

        var key = await b.Json(await b.Post("/api/v1/api-keys", new { name = "ybt-exe" }));
        string secret = key.GetProperty("secret").GetString()!;
        var anon = new Browser(app.GetTestClient());
        var snap1 = await anon.Json(await anon.Get("/api/v1/inventory/snapshot", secret));
        string? etag = anon.Last!.Headers.ETag?.Tag;
        Assert.NotNull(etag);
        var r1 = snap1.GetProperty("readers").EnumerateArray().Single(r => r.GetProperty("name").GetString() == "COM1-RD1");
        Assert.True(Guid.TryParse(r1.GetProperty("deviceUid").GetString(), out _));
        Assert.Equal(pcUid, r1.GetProperty("computerUid").GetString());

        // Ad ve IP değişir, kimlik aynı kalır; devre dışı bilgisayar anlık görüntüde işaretli (silinmez).
        var upd = await b.Json(await b.Put($"/api/v1/computers/{pcId}", new { name = "SPOR-COM1-YENI", address = "10.5.0.77", description = "", rowVersion = pc.GetProperty("rowVersion").GetInt32() }));
        await b.Json(await b.Post($"/api/v1/computers/{pcId}/enabled", new { enabled = false, rowVersion = upd.GetProperty("rowVersion").GetInt32() }));
        var snap2 = await anon.Json(await anon.Get("/api/v1/inventory/snapshot", secret));
        var c2 = snap2.GetProperty("computers").EnumerateArray().Single(c => c.GetProperty("deviceUid").GetString() == pcUid);
        Assert.Equal("SPOR-COM1-YENI", c2.GetProperty("name").GetString());
        Assert.Equal("10.5.0.77", c2.GetProperty("address").GetString());
        Assert.False(c2.GetProperty("enabled").GetBoolean());
        Assert.NotEqual(snap1.GetProperty("contentSha256").GetString(), snap2.GetProperty("contentSha256").GetString());
        Assert.True(snap2.GetProperty("revision").GetInt64() > snap1.GetProperty("revision").GetInt64());

        // Anahtar yalnızca okur; iptal edilince 401.
        Assert.Equal(HttpStatusCode.Forbidden, (await anon.Send(HttpMethod.Post, "/api/v1/computers", new { name = "X" }, bearer: secret)).StatusCode);
        await b.Json(await b.Post($"/api/v1/api-keys/{key.GetProperty("key").GetProperty("id").GetInt64()}/revoke"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.Get("/api/v1/inventory/snapshot", secret)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.Get("/api/v1/inventory/snapshot", "gecersiz-anahtar")).StatusCode);
    }

    [Fact]
    public async Task Revizyon60_container_saat_denetimi_timedatectl_cagirmaz_ve_esitli_gostermez()
    {
        var info = await ServerClock.ProbeAsync(k => k == "DOTNET_RUNNING_IN_CONTAINER" ? "true" : null, _ => false, CancellationToken.None);
        Assert.Null(info.Synchronized);
        Assert.Contains("container", info.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Win32Exception", info.Detail);
        Assert.True(ServerClock.IsContainer(_ => null, p => p == "/.dockerenv"));
        Assert.False(ServerClock.IsContainer(_ => null, _ => false));
        // Container dışında (bu test Windows'ta) eski davranış: doğrulanmadı, eşitli varsayılmaz.
        var host = await ServerClock.ProbeAsync(_ => null, _ => false, CancellationToken.None);
        Assert.NotEqual(true, host.Synchronized);
    }
}
