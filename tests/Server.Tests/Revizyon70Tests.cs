using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Ybt.Server.Admin;

namespace Server.Tests;

/// <summary>
/// Revizyon 70: güvenli cihaz eşleştirme ve canlı bilgisayar takibi — kod (10 dk, tek kullanımlık, yalnızca kendi kaydı, özet saklama, deneme sınırı),
/// cihaza özel anahtar, heartbeat (30 sn sonra çevrimdışı, IP değişimi kimliği bozmaz), Eşleştirmeyi Kaldır, yalnızca kendi reader'ları,
/// inventory:read anahtarı ↔ cihaz anahtarı ayrımı, HTTPS kuralı, Dashboard'da gerçek bağlı sayısı. Bellek içi test sunucusu (ağ portu yok).
/// </summary>
public sealed partial class WebAdminTests
{
    private static readonly string AgentA = "6f1c2d3e-4b5a-4c6d-8e7f-0a1b2c3d4e5f";
    private static readonly string AgentB = "0b9a8c7d-6e5f-4a3b-9c2d-1e0f2a3b4c5d";

    private static object Hello(string agentId, string ip = "192.168.1.50", string machine = "SPOR-COM1") => new
    {
        agentId, machineName = machine, agentVersion = "0.12.9", localIps = new[] { ip }, osVersion = "Windows 11",
    };

    /// <summary>Cihaz istemcisi: HTTPS (test sunucusu şeması), çerez yok.</summary>
    private static Browser Device(Microsoft.AspNetCore.Builder.WebApplication app)
    {
        var http = app.GetTestClient();
        http.BaseAddress = new Uri("https://localhost/");
        return new Browser(http);
    }

    private static async Task<JsonElement> Pc(Browser admin, string name) =>
        (await admin.GetJson("/api/v1/computers")).EnumerateArray().First(c => c.GetProperty("name").GetString() == name);

    private static async Task<(HttpResponseMessage Res, JsonElement Body)> Raw(Browser b, HttpMethod m, string path, object? body = null, string? bearer = null)
    {
        var res = await b.Send(m, path, body, bearer: bearer);
        string text = await res.Content.ReadAsStringAsync();
        return (res, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement);
    }

    private async Task<(Microsoft.AspNetCore.Builder.WebApplication App, Browser Admin, Browser Dev)> StartPairingAsync()
    {
        await CreateAdminAsync();
        var app = await StartAsync();
        var admin = new Browser(app.GetTestClient());
        await admin.Login("yonetici", AdminPassword);
        return (app, admin, Device(app));
    }

    [Fact]
    public async Task Revizyon70_eslestirme_heartbeat_cevrimdisi_ve_iptal()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var pc = await Pc(admin, "PC03");
        long id = pc.GetProperty("id").GetInt64();
        Assert.Equal("unpaired", pc.GetProperty("link").GetProperty("connection").GetString());

        // Kod: 10 dk, ABCD-EFGH biçimi, kodun kendisi depoda ve işlem kaydında YOK.
        var created = await admin.Json(await admin.Post($"/api/v1/computers/{id}/pairing-code"));
        string code = created.GetProperty("code").GetString()!;
        Assert.Matches("^[A-Z2-9]{4}-[A-Z2-9]{4}$", code);
        Assert.Equal(600, created.GetProperty("lifetimeSeconds").GetInt32());
        Assert.Equal(_time.Now.UtcDateTime.AddMinutes(10), created.GetProperty("expiresUtc").GetDateTime().ToUniversalTime());
        string plain = code.Replace("-", "", StringComparison.Ordinal);
        Assert.DoesNotContain(_store.Codes, c => c.CodeHash.Contains(plain, StringComparison.Ordinal));
        Assert.DoesNotContain(_store.AuditEntries, a => a.Detail.Contains(plain, StringComparison.Ordinal) || a.Detail.Contains(code, StringComparison.Ordinal));
        Assert.NotNull((await Pc(admin, "PC03")).GetProperty("link").GetProperty("pendingCodeExpiresUtc").GetString());

        // Eşleştirme (küçük harf + boşlukla yazılmış kod da kabul).
        var paired = await dev.Json(await dev.Post("/api/v1/device/pair", new
        {
            code = " " + code.ToLowerInvariant().Replace("-", " ", StringComparison.Ordinal) + " ", agentId = AgentA, machineName = "SPOR-COM1", agentVersion = "0.12.9",
            localIps = new[] { "192.168.1.50", "uydurma" }, osVersion = "Windows 11",
        }));
        Assert.Equal(pc.GetProperty("deviceUid").GetString(), paired.GetProperty("computerUid").GetString());
        Assert.Equal("PC03", paired.GetProperty("computerName").GetString());
        Assert.Equal(10, paired.GetProperty("heartbeatSeconds").GetInt32());
        string key = paired.GetProperty("deviceKey").GetString()!;
        Assert.StartsWith(DeviceService.KeyPrefix, key);
        var cred = Assert.Single(_store.Credentials);
        Assert.NotEqual(key, cred.KeyHash);
        Assert.DoesNotContain(key, cred.KeyHash, StringComparison.Ordinal);
        Assert.Equal("192.168.1.50", cred.LocalIps);
        Assert.DoesNotContain(_store.AuditEntries, a => a.Detail.Contains(key, StringComparison.Ordinal));

        var link = (await Pc(admin, "PC03")).GetProperty("link");
        Assert.Equal("online", link.GetProperty("connection").GetString());
        Assert.Equal("SPOR-COM1", link.GetProperty("machineName").GetString());
        Assert.Equal(AgentA, link.GetProperty("agentId").GetString());
        Assert.Equal(1, (await admin.GetJson("/api/v1/dashboard")).GetProperty("connectedComputers").GetInt32());

        // Tekrar kullanılan kod reddedilir.
        var reuse = await Raw(dev, HttpMethod.Post, "/api/v1/device/pair", new { code, agentId = AgentB, machineName = "X" });
        Assert.Equal(HttpStatusCode.BadRequest, reuse.Res.StatusCode);

        // Heartbeat: IP değişse de aynı cihaz; 30 sn sonra çevrimdışı; yeni heartbeat → çevrimiçi.
        _time.Advance(TimeSpan.FromSeconds(10));
        var hb = await dev.Json(await dev.Send(HttpMethod.Post, "/api/v1/device/heartbeat", Hello(AgentA, ip: "10.0.0.77"), bearer: key));
        Assert.Equal("PC03", hb.GetProperty("computerName").GetString());
        Assert.Equal("10.0.0.77", (await Pc(admin, "PC03")).GetProperty("link").GetProperty("localIps").GetString());
        _time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal("online", (await Pc(admin, "PC03")).GetProperty("link").GetProperty("connection").GetString());
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("offline", (await Pc(admin, "PC03")).GetProperty("link").GetProperty("connection").GetString());
        Assert.Equal(0, (await admin.GetJson("/api/v1/dashboard")).GetProperty("connectedComputers").GetInt32());
        await dev.Json(await dev.Send(HttpMethod.Post, "/api/v1/device/heartbeat", Hello(AgentA), bearer: key));
        Assert.Equal("online", (await Pc(admin, "PC03")).GetProperty("link").GetProperty("connection").GetString());

        // Anahtar başka Agent ID ile kullanılamaz.
        var stolen = await Raw(dev, HttpMethod.Post, "/api/v1/device/heartbeat", Hello(AgentB), bearer: key);
        Assert.Equal(HttpStatusCode.Forbidden, stolen.Res.StatusCode);

        // Eşleştirmeyi Kaldır: anahtar iptal, sonraki heartbeat 401 (device-revoked), durum gri.
        await admin.Json(await admin.Post($"/api/v1/computers/{id}/unpair"));
        var revoked = await Raw(dev, HttpMethod.Post, "/api/v1/device/heartbeat", Hello(AgentA), bearer: key);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.Res.StatusCode);
        Assert.Equal("device-revoked", revoked.Body.GetProperty("code").GetString());
        Assert.Equal("unpaired", (await Pc(admin, "PC03")).GetProperty("link").GetProperty("connection").GetString());
        Assert.Contains(_store.AuditEntries, a => a.Action == "eslestirme-kaldirildi" && a.Target == "PC03");

        // Bağlanmış bilgisayar silinemez (geçmiş korunur).
        var del = await Raw(admin, HttpMethod.Delete, $"/api/v1/computers/{id}?rowVersion={pc.GetProperty("rowVersion").GetInt32()}");
        Assert.Equal(HttpStatusCode.BadRequest, del.Res.StatusCode);
    }

    [Fact]
    public async Task Revizyon70_gecersiz_suresi_dolmus_ve_yenisiyle_gecersizlesen_kod()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        long id = (await Pc(admin, "PC04")).GetProperty("id").GetInt64();

        // Geçersiz biçim / uydurma kod.
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(dev, HttpMethod.Post, "/api/v1/device/pair", new { code = "AAAA-AAAA", agentId = AgentA })).Res.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(dev, HttpMethod.Post, "/api/v1/device/pair", new { code = "0OIL", agentId = AgentA })).Res.StatusCode);

        // Süresi dolmuş kod (10 dk + 1 sn).
        string old = (await admin.Json(await admin.Post($"/api/v1/computers/{id}/pairing-code"))).GetProperty("code").GetString()!;
        _time.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
        var expired = await Raw(dev, HttpMethod.Post, "/api/v1/device/pair", new { code = old, agentId = AgentA });
        Assert.Equal(HttpStatusCode.BadRequest, expired.Res.StatusCode);
        Assert.Contains("süresi dolmuş", expired.Body.GetProperty("error").GetString());

        // Yeni kod eskisini geçersiz kılar (süresi dolmamış olsa bile).
        string first = (await admin.Json(await admin.Post($"/api/v1/computers/{id}/pairing-code"))).GetProperty("code").GetString()!;
        string second = (await admin.Json(await admin.Post($"/api/v1/computers/{id}/pairing-code"))).GetProperty("code").GetString()!;
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(dev, HttpMethod.Post, "/api/v1/device/pair", new { code = first, agentId = AgentA })).Res.StatusCode);
        var ok = await dev.Json(await dev.Post("/api/v1/device/pair", new { code = second, agentId = AgentA, machineName = "SAHA-2" }));
        Assert.Equal("PC04", ok.GetProperty("computerName").GetString());
        Assert.Contains(_store.AuditEntries, a => a.Action == "eslestirme-basarisiz" && !a.Success);

        // Kod başka bilgisayar kaydına gitmez: PC05 kodu her zaman PC05'i eşleştirir. Aynı Agent yeniden eşleşirse önceki kaydı iptal edilir.
        long id5 = (await Pc(admin, "PC05")).GetProperty("id").GetInt64();
        string c5 = (await admin.Json(await admin.Post($"/api/v1/computers/{id5}/pairing-code"))).GetProperty("code").GetString()!;
        var p5 = await dev.Json(await dev.Post("/api/v1/device/pair", new { code = c5, agentId = AgentA, machineName = "SAHA-2" }));
        Assert.Equal("PC05", p5.GetProperty("computerName").GetString());
        Assert.Equal("unpaired", (await Pc(admin, "PC04")).GetProperty("link").GetProperty("connection").GetString());
        Assert.Single(_store.Credentials, c => c.RevokedUtc is null);

        // Devre dışı bilgisayar için kod üretilmez.
        var pc6 = await Pc(admin, "PC06");
        await admin.Json(await admin.Post($"/api/v1/computers/{pc6.GetProperty("id").GetInt64()}/enabled", new { enabled = false, rowVersion = pc6.GetProperty("rowVersion").GetInt32() }));
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(admin, HttpMethod.Post, $"/api/v1/computers/{pc6.GetProperty("id").GetInt64()}/pairing-code", new { })).Res.StatusCode);

        // Kod üretmek yalnızca Yönetici (oturumsuz istek reddedilir).
        Assert.Equal(HttpStatusCode.Unauthorized, (await Raw(dev, HttpMethod.Post, $"/api/v1/computers/{id}/pairing-code", new { })).Res.StatusCode);
    }

    [Fact]
    public async Task Revizyon70_basarisiz_denemeler_sinirlanir()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        long id = (await Pc(admin, "PC07")).GetProperty("id").GetInt64();
        string good = (await admin.Json(await admin.Post($"/api/v1/computers/{id}/pairing-code"))).GetProperty("code").GetString()!;
        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await Raw(dev, HttpMethod.Post, "/api/v1/device/pair", new { code = "BBBB-BBB" + (i + 2), agentId = AgentA })).Res.StatusCode);
        }
        // 6. deneme doğru kodla bile kilitli (429); süre dolunca doğru kod çalışır.
        var locked = await Raw(dev, HttpMethod.Post, "/api/v1/device/pair", new { code = good, agentId = AgentA });
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.Res.StatusCode);
        _time.Advance(TimeSpan.FromMinutes(15) + TimeSpan.FromSeconds(1));
        good = (await admin.Json(await admin.Post($"/api/v1/computers/{id}/pairing-code"))).GetProperty("code").GetString()!;
        await dev.Json(await dev.Post("/api/v1/device/pair", new { code = good, agentId = AgentA }));
    }

    [Fact]
    public async Task Revizyon70_anahtar_ayrimi_ve_yalnizca_kendi_readerlari()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var pc8 = await Pc(admin, "PC08");
        long id = pc8.GetProperty("id").GetInt64();
        var readers = (await admin.GetJson("/api/v1/readers")).EnumerateArray().ToList();
        var r1 = readers.First(r => r.GetProperty("name").GetString() == "Reader01");
        var r2 = readers.First(r => r.GetProperty("name").GetString() == "Reader02");
        await admin.Json(await admin.Put($"/api/v1/readers/{r1.GetProperty("id").GetInt64()}", new
        {
            name = "Reader01", ip = "192.168.1.101", tcpPort = 10000, computerId = id, connectionMethod = "field_computer", description = "", rowVersion = r1.GetProperty("rowVersion").GetInt32(),
        }));
        await admin.Json(await admin.Put($"/api/v1/readers/{r2.GetProperty("id").GetInt64()}", new
        {
            name = "Reader02", ip = "192.168.1.102", tcpPort = 10000, computerId = (await Pc(admin, "PC09")).GetProperty("id").GetInt64(), connectionMethod = "field_computer",
            description = "", rowVersion = r2.GetProperty("rowVersion").GetInt32(),
        }));

        string code = (await admin.Json(await admin.Post($"/api/v1/computers/{id}/pairing-code"))).GetProperty("code").GetString()!;
        string key = (await dev.Json(await dev.Post("/api/v1/device/pair", new { code, agentId = AgentA }))).GetProperty("deviceKey").GetString()!;

        var mine = await dev.Json(await dev.Send(HttpMethod.Get, "/api/v1/device/readers", bearer: key));
        var list = mine.GetProperty("readers").EnumerateArray().ToList();
        var only = Assert.Single(list);
        Assert.Equal("Reader01", only.GetProperty("name").GetString());
        Assert.Equal("unknown", only.GetProperty("connectionState").GetString());

        // Cihaz anahtarı Web Admin / envanter / kod üretimine giremez.
        Assert.NotEqual(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Get, "/api/v1/inventory/snapshot", bearer: key)).Res.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Get, "/api/v1/computers", bearer: key)).Res.StatusCode);

        // inventory:read anahtarı cihaz kimliği olarak kullanılamaz; ama canlı durumu okuyabilir.
        string inv = (await admin.Json(await admin.Post("/api/v1/api-keys", new { name = "Ana makine" }))).GetProperty("secret").GetString()!;
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Post, "/api/v1/device/heartbeat", Hello(AgentA), bearer: inv)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Get, "/api/v1/device/readers", bearer: inv)).Res.StatusCode);
        var status = await dev.Json(await dev.Send(HttpMethod.Get, "/api/v1/inventory/status", bearer: inv));
        var pcStatus = status.GetProperty("computers").EnumerateArray().First(c => c.GetProperty("name").GetString() == "PC08");
        Assert.Equal("online", pcStatus.GetProperty("link").GetProperty("connection").GetString());
        Assert.Equal(30, status.GetProperty("onlineWindowSeconds").GetInt32());
        Assert.Equal("unpaired", status.GetProperty("computers").EnumerateArray().First(c => c.GetProperty("name").GetString() == "PC09")
            .GetProperty("link").GetProperty("connection").GetString());

        // Uydurma cihaz anahtarı.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Raw(dev, HttpMethod.Post, "/api/v1/device/heartbeat", Hello(AgentA), bearer: DeviceService.KeyPrefix + "uydurma")).Res.StatusCode);
    }

    [Fact]
    public async Task Revizyon70_https_kurali_gelistirme_http_yalnizca_acikca_izinliyse()
    {
        // Varsayılan: HTTP ile cihaz isteği reddedilir (test sunucusu şeması http).
        await CreateAdminAsync();
        var app = await StartAsync();
        await using (app)
        {
            var plain = new Browser(app.GetTestClient());
            var res = await Raw(plain, HttpMethod.Post, "/api/v1/device/pair", new { code = "AAAA-AAAA", agentId = AgentA });
            Assert.Equal(HttpStatusCode.Forbidden, res.Res.StatusCode);
            Assert.Equal("https-required", res.Body.GetProperty("code").GetString());
        }
        // Ayar açık olsa da istemci adresi yerel ağ değilse (test sunucusunda adres yok) reddedilir.
        var app2 = await StartAsync(settings: new() { ["Ybt:Devices:AllowDevelopmentHttp"] = "true" });
        await using (app2)
        {
            var plain = new Browser(app2.GetTestClient());
            Assert.Equal(HttpStatusCode.Forbidden, (await Raw(plain, HttpMethod.Post, "/api/v1/device/pair", new { code = "AAAA-AAAA", agentId = AgentA })).Res.StatusCode);
        }
        Assert.True(DeviceService.IsLocalNetwork(IPAddress.Parse("192.168.1.10")));
        Assert.True(DeviceService.IsLocalNetwork(IPAddress.Parse("::ffff:10.1.2.3")));
        Assert.True(DeviceService.IsLocalNetwork(IPAddress.Loopback));
        Assert.False(DeviceService.IsLocalNetwork(IPAddress.Parse("8.8.8.8")));
        Assert.False(DeviceService.IsLocalNetwork(IPAddress.Parse("172.32.0.1")));
        Assert.False(new DeviceOptions().AllowDevelopmentHttp);
        string prod = File.ReadAllText(Path.Combine(RepoRoot(), "docker", "compose.uretim.yaml"));
        Assert.DoesNotContain("AllowDevelopmentHttp", prod, StringComparison.Ordinal);
    }

    [Fact]
    public void Revizyon70_kod_bicimi_ve_ozet()
    {
        for (int i = 0; i < 200; i++)
        {
            string c = DeviceService.NewCode();
            Assert.Equal(8, c.Length);
            Assert.All(c.ToCharArray(), ch => Assert.Contains(ch.ToString(), DeviceService.CodeAlphabet, StringComparison.Ordinal));
        }
        Assert.Equal("ABCDEFGH", DeviceService.Normalize("abcd-efgh"));
        Assert.Equal("ABCDEFGH", DeviceService.Normalize(" ABCD EFGH "));
        Assert.Null(DeviceService.Normalize("ABCD-EFG"));
        Assert.Null(DeviceService.Normalize("ABCD-EFG0"));
        Assert.Null(DeviceService.Normalize("ABCD-EFGI"));
        Assert.Null(DeviceService.Normalize(null));
        string hash = new PasswordHasher(DeviceService.CodeHashIterations).Hash("ABCDEFGH");
        Assert.True(PasswordHasher.Verify("ABCDEFGH", hash));
        Assert.False(PasswordHasher.Verify("ABCDEFGJ", hash));
        Assert.Equal(TimeSpan.FromMinutes(10), new DeviceOptions().CodeLifetime);
        Assert.Equal(TimeSpan.FromSeconds(30), new DeviceOptions().OnlineWindow);
        Assert.Equal(10, new DeviceOptions().HeartbeatSeconds);
    }

    [Fact]
    public void Revizyon70_docker_yerel_ag_katmani_dar_kapsamli_ve_guvenlik_duvarini_degistirmez()
    {
        string docker = Path.Combine(RepoRoot(), "docker");
        string compose = File.ReadAllText(Path.Combine(docker, "compose.yaml"));
        Assert.Contains("\"127.0.0.1:${YBT_WEB_PORT", compose);                  // yerel yayın aynen
        Assert.Contains("Ybt__Devices__AllowDevelopmentHttp: \"true\"", compose); // yalnızca geliştirme / test

        string lan = File.ReadAllText(Path.Combine(docker, "compose.yerel-ag.yaml"));
        Assert.Contains("\"${YBT_LAN_IP:?", lan);                                 // tek, açıkça verilen adres
        Assert.DoesNotContain("0.0.0.0", lan);
        // YAML çift tırnak içinde ters eğik çizgi kaçış sayılır ("\Y" → ayrıştırma hatası; docker compose dosyayı okuyamaz).
        Assert.DoesNotContain("\\", string.Join('\n', lan.Split('\n').Where(l => !l.TrimStart().StartsWith('#'))), StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(?m)^\s*-\s*""?\$\{YBT_LAN_PORT", lan);                // adressiz (tüm arayüzler) yayın yok
        Assert.DoesNotContain("postgres", string.Join('\n', lan.Split('\n').Where(l => !l.TrimStart().StartsWith('#'))), StringComparison.Ordinal);

        string script = File.ReadAllText(Path.Combine(docker, "YBT-YerelAg.ps1"));
        Assert.True(File.ReadAllBytes(Path.Combine(docker, "YBT-YerelAg.ps1")).All(b => b < 128), "ASCII");
        var code = script.Split('\n').Where(l => !l.TrimStart().StartsWith('#')).ToList();
        foreach (var l in code)
        {
            string t = l.Trim();
            // Güvenlik duvarı / ağ profili yalnızca ÖNERİ metni olarak yazılır, çalıştırılmaz.
            foreach (var cmd in new[] { "New-NetFirewallRule", "Set-NetFirewallRule", "Remove-NetFirewallRule", "Set-NetFirewallProfile", "netsh", "Set-NetConnectionProfile" })
            {
                Assert.False(t.StartsWith(cmd, StringComparison.OrdinalIgnoreCase) || t.Contains("& " + cmd, StringComparison.OrdinalIgnoreCase) || t.Contains("| " + cmd, StringComparison.OrdinalIgnoreCase), t);
            }
        }
        Assert.Contains("Test-OzelIpv4", script);              // yalnızca özel IPv4
        Assert.Contains("Get-NetIPAddress", script);           // bu bilgisayarda tanımlı adres
        Assert.Contains("-RemoteAddress", script);             // önerilen kural saha bilgisayarına daraltılmış
        Assert.Contains("-Profile Private", script);
        string ortak = File.ReadAllText(Path.Combine(docker, "YBT-Docker-Ortak.ps1"));
        Assert.Contains("compose.yerel-ag.yaml", ortak);
        Assert.DoesNotContain("compose.yerel-ag.yaml", File.ReadAllText(Path.Combine(docker, "compose.uretim.yaml")));
    }
}
