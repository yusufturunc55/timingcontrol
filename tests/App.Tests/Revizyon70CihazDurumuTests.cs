using System.Net;
using System.Text;
using System.Text.Json;
using Timing.App;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 70: YBT.exe Envanter ekranının canlı cihaz durumu (<c>GET /api/v1/inventory/status</c>). Durum yalnızca sunucunun heartbeat
/// kuralından gelir; istek başarısızsa hiçbir bilgisayar çevrimiçi GÖSTERİLMEZ (önbellek yok). SENTETİK veri, sahte HTTP işleyicisi.
/// Gerçek sunucu: Server.Tests (Revizyon70Tests) ve Docker (tools\docker-testleri.ps1).
/// </summary>
public sealed class Revizyon70CihazDurumuTests
{
    private const string Url = "http://127.0.0.1:8089";
    private const string Key = "ybt_test_anahtar_0123456789abcdef";

    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(string Path, string? Auth)> Seen { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Seen) Seen.Add((request.RequestUri!.AbsolutePath, request.Headers.Authorization?.ToString()));
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode code, object body) =>
        new(code) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    private static object Link(string connection, string? machine = null, string? ips = null, string? version = null, DateTime? last = null) => new
    {
        connection, connectionName = connection, paired = connection != "unpaired", machineName = machine, localIps = ips, agentVersion = version, lastHeartbeatUtc = last,
    };

    [Fact]
    public async Task Durum_ayrıştırılır_cevrimici_cevrimdisi_eslestirilmemis()
    {
        using var dir = new TempDir();
        var last = new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);
        var fake = new Fake(_ => Json(HttpStatusCode.OK, new
        {
            serverUtc = last, onlineWindowSeconds = 30,
            computers = new object[]
            {
                new { deviceUid = "11111111-1111-1111-1111-111111111111", name = "Finish", link = Link("online", "SPOR-COM1", "192.168.1.21", "0.12.9", last) },
                new { deviceUid = "22222222-2222-2222-2222-222222222222", name = "TP 10K", link = Link("offline", "SPOR-COM2", "192.168.1.22", "0.12.9", last.AddMinutes(-5)) },
                new { deviceUid = "33333333-3333-3333-3333-333333333333", name = "Yedek", link = Link("unpaired") },
            },
        }));
        var sync = new CentralInventorySync(dir.Path, null, () => fake);
        sync.Secrets.Save(Url, Key);

        var r = await CentralDeviceStatus.FetchAsync(sync, Url);
        Assert.True(r.Ok, r.Message);
        Assert.Equal(3, r.Links.Count);
        var on = r.Links["11111111-1111-1111-1111-111111111111"];
        Assert.Equal(CentralDeviceConnection.Online, on.Connection);
        Assert.Equal("SPOR-COM1", on.MachineName);
        Assert.Equal("192.168.1.21", on.LocalIps);
        Assert.Equal("0.12.9", on.AgentVersion);
        Assert.Equal(last, on.LastHeartbeatUtc);
        Assert.Equal(DateTimeKind.Utc, on.LastHeartbeatUtc!.Value.Kind);
        Assert.Equal(CentralDeviceConnection.Offline, r.Links["22222222-2222-2222-2222-222222222222"].Connection);
        var none = r.Links["33333333-3333-3333-3333-333333333333"];
        Assert.Equal(CentralDeviceConnection.Unpaired, none.Connection);
        Assert.Null(none.MachineName);
        Assert.Null(none.LastHeartbeatUtc);

        var (path, auth) = Assert.Single(fake.Seen);
        Assert.Equal("/api/v1/inventory/status", path);
        Assert.Equal("Bearer " + Key, auth); // salt okunur envanter anahtarı (cihaz anahtarı değil)
        // Durum önbelleğe yazılmaz (eski "çevrimiçi" gösterilmesin).
        Assert.False(File.Exists(sync.CacheFile(Url)));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "404")]
    [InlineData(HttpStatusCode.Unauthorized, "401")]
    [InlineData(HttpStatusCode.InternalServerError, "500")]
    public async Task Hata_durumunda_hicbir_bilgisayar_cevrimici_gosterilmez(HttpStatusCode code, string text)
    {
        using var dir = new TempDir();
        var sync = new CentralInventorySync(dir.Path, null, () => new Fake(_ => Json(code, new { error = "x" })));
        sync.Secrets.Save(Url, Key);
        var r = await CentralDeviceStatus.FetchAsync(sync, Url);
        Assert.False(r.Ok);
        Assert.Empty(r.Links);
        Assert.Contains(text, r.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Anahtar_ya_da_adres_yoksa_istek_gonderilmez()
    {
        using var dir = new TempDir();
        var fake = new Fake(_ => Json(HttpStatusCode.OK, new { computers = Array.Empty<object>() }));
        var sync = new CentralInventorySync(dir.Path, null, () => fake);
        Assert.False((await CentralDeviceStatus.FetchAsync(sync, Url)).Ok);
        Assert.False((await CentralDeviceStatus.FetchAsync(sync, "")).Ok);
        Assert.Empty(fake.Seen);
    }

    [Fact]
    public async Task Ulasilamayan_sunucu_hata_firlatmaz()
    {
        using var dir = new TempDir();
        var sync = new CentralInventorySync(dir.Path, null, () => new Fake(_ => throw new HttpRequestException("bağlantı reddedildi")));
        sync.Secrets.Save(Url, Key);
        var r = await CentralDeviceStatus.FetchAsync(sync, Url);
        Assert.False(r.Ok);
        Assert.Contains("bağlantı reddedildi", r.Message, StringComparison.Ordinal);
    }
}
