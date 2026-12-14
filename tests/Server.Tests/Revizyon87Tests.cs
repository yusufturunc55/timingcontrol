using System.Net;
using Microsoft.AspNetCore.TestHost;
using System.Text.Json;

namespace Server.Tests;

/// <summary>
/// Revizyon 87: ana YBT.exe'nin tek seferlik yönetim eşleştirmesi (<c>POST /api/v1/management/pair</c>). Kullanıcı Web Admin'de API anahtarı
/// oluşturmaz; yönetici bilgileri yalnızca bu istekte kullanılır, açılan oturum hemen kapanır; kuruluma özgü anahtar yalnızca özetle saklanır.
/// </summary>
public sealed partial class WebAdminTests
{
    private const string Install87 = "3F2504E0-4F89-11D3-9A0C-0305E82C3301";

    private static object Pair87(string user = "yonetici", string password = AdminPassword, string install = Install87) =>
        new { userName = user, password, installId = install, machineName = "ANA-MAKINE" };

    [Fact]
    public async Task Revizyon87_tek_seferlik_eslestirme_kuruluma_ozgu_anahtar_uretir_oturum_kapanir_envanter_ve_yaris_yetkisi_var()
    {
        var (app, _, dev) = await StartPairingAsync();
        await using var _ = app;
        int sessionsBefore = _store.Sessions.Count;

        var (res, body) = await Raw(dev, HttpMethod.Post, "/api/v1/management/pair", Pair87());
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        string secret = body.GetProperty("secret").GetString()!;
        Assert.StartsWith("ybt_", secret, StringComparison.Ordinal);
        Assert.Equal("inventory:read races:write races:publish", body.GetProperty("scope").GetString());
        Assert.Contains("[kurulum 3f2504e04f89]", body.GetProperty("name").GetString(), StringComparison.Ordinal);

        // Anahtar yalnızca özetle saklanır; parola ve anahtar işlem kaydına yazılmaz; doğrulama oturumu hemen kapandı.
        var key = Assert.Single(_store.Keys, k => k.Name.StartsWith("YBT Yönetim", StringComparison.Ordinal));
        Assert.NotEqual(secret, key.KeyHash);
        Assert.DoesNotContain(_store.AuditEntries, a => a.Detail.Contains(AdminPassword, StringComparison.Ordinal) || a.Detail.Contains(secret, StringComparison.Ordinal));
        Assert.Contains(_store.AuditEntries, a => a.Action == "yonetim-eslestirme" && a.UserName == "yonetici");
        Assert.All(_store.Sessions.Skip(sessionsBefore), s => Assert.NotNull(s.RevokedUtc));
        Assert.False(res.Headers.Contains("Set-Cookie"));   // YBT.exe oturum çerezi almaz

        // Kimlik: envanter okur, kapsamını görür, yarış yayımlar (ön kontrol); Web Admin yönetimine giremez.
        var me = await Raw(dev, HttpMethod.Get, "/api/v1/management/me", bearer: secret);
        Assert.Equal(HttpStatusCode.OK, me.Res.StatusCode);
        Assert.Equal(["inventory:read", "races:write", "races:publish"], me.Body.GetProperty("scopes").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Get, "/api/v1/inventory/snapshot", bearer: secret)).Res.StatusCode);
        string pc = (await Pc(await AdminOf(app), "PC01")).GetProperty("deviceUid").GetString()!;
        var check = await Send73(dev, secret, Publish73([new("p1", "", [])], check: true));
        Assert.Equal(HttpStatusCode.OK, check.Res.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Get, "/api/v1/users", bearer: secret)).Res.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Post, "/api/v1/api-keys", new { name = "x" }, bearer: secret)).Res.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Post, "/api/v1/computers", new { name = "X", address = "", description = "" }, bearer: secret)).Res.StatusCode);
        // Saha cihaz uç noktası (Agent politikası) yönetim anahtarını kabul etmez.
        Assert.NotEqual(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Get, "/api/v1/device/readers", bearer: secret)).Res.StatusCode);
        Assert.NotEmpty(pc);
    }

    [Fact]
    public async Task Revizyon87_yeniden_eslestirme_onceki_yonetim_anahtarini_iptal_eder_baska_kurulum_etkilenmez()
    {
        var (app, _, dev) = await StartPairingAsync();
        await using var _ = app;
        string first = (await Raw(dev, HttpMethod.Post, "/api/v1/management/pair", Pair87())).Body.GetProperty("secret").GetString()!;
        string other = (await Raw(dev, HttpMethod.Post, "/api/v1/management/pair", Pair87(install: "9A8B7C6D-1111-2222-3333-444455556666"))).Body.GetProperty("secret").GetString()!;
        var again = await Raw(dev, HttpMethod.Post, "/api/v1/management/pair", Pair87());
        Assert.Equal(1, again.Body.GetProperty("replaced").GetInt32());
        string second = again.Body.GetProperty("secret").GetString()!;
        Assert.NotEqual(first, second);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Raw(dev, HttpMethod.Get, "/api/v1/inventory/snapshot", bearer: first)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Get, "/api/v1/inventory/snapshot", bearer: second)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Get, "/api/v1/inventory/snapshot", bearer: other)).Res.StatusCode);
        Assert.Equal(2, _store.Keys.Count(k => k.RevokedUtc is null && k.Name.StartsWith("YBT Yönetim", StringComparison.Ordinal)));
        Assert.Contains(_store.AuditEntries, a => a.Action == "yonetim-eslestirme-yenilendi");
    }

    [Fact]
    public async Task Revizyon87_hatali_parola_izleyici_gecersiz_kurulum_ve_guvenlik_ust_bilgisi_reddedilir()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var running = app;
        var bad = await Raw(dev, HttpMethod.Post, "/api/v1/management/pair", Pair87(password: "yanlis-parola-87"));
        Assert.Equal(HttpStatusCode.Unauthorized, bad.Res.StatusCode);
        Assert.False(bad.Body.TryGetProperty("secret", out _));
        Assert.DoesNotContain(_store.AuditEntries, a => a.Detail.Contains("yanlis-parola-87", StringComparison.Ordinal));

        await admin.Json(await admin.Post("/api/v1/users", new { userName = "izleyici", displayName = "İzleyici", role = "viewer", password = "Gozlem-Sifre-87!" }));
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Post, "/api/v1/management/pair", Pair87("izleyici", "Gozlem-Sifre-87!"))).Res.StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(dev, HttpMethod.Post, "/api/v1/management/pair", Pair87(install: "kurulum"))).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await dev.Send(HttpMethod.Post, "/api/v1/management/pair", Pair87(), csrf: false)).StatusCode);
        Assert.DoesNotContain(_store.Keys, k => k.Name.StartsWith("YBT Yönetim", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Raw(dev, HttpMethod.Get, "/api/v1/management/me")).Res.StatusCode);
    }

    [Fact]
    public async Task Revizyon87_sifresiz_http_uzaktan_reddedilir_eski_anahtarlar_calismaya_devam_eder()
    {
        await CreateAdminAsync();
        var app = await StartAsync();
        await using (app)
        {
            // Test sunucusu şeması http ve istemci adresi yerel ağ değil → parola şifresiz kabul edilmez.
            var plain = new Browser(app.GetTestClient());
            var res = await Raw(plain, HttpMethod.Post, "/api/v1/management/pair", Pair87());
            Assert.Equal(HttpStatusCode.Forbidden, res.Res.StatusCode);
            Assert.Equal("https-required", res.Body.GetProperty("code").GetString());

            // Önceden Web Admin'de oluşturulmuş anahtarlar (geçiş tamamlanana kadar) çalışmaya devam eder.
            var admin = new Browser(app.GetTestClient());
            await admin.Login("yonetici", AdminPassword);
            string inv = (await admin.Json(await admin.Post("/api/v1/api-keys", new { name = "eski envanter" }))).GetProperty("secret").GetString()!;
            Assert.Equal(HttpStatusCode.OK, (await Raw(plain, HttpMethod.Get, "/api/v1/inventory/snapshot", bearer: inv)).Res.StatusCode);
        }
    }

    private static async Task<Browser> AdminOf(Microsoft.AspNetCore.Builder.WebApplication app)
    {
        var admin = new Browser(app.GetTestClient());
        await admin.Login("yonetici", AdminPassword);
        return admin;
    }
}
