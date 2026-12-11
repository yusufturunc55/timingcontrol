using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Ybt.Server.Admin;
using Ybt.Server.Configuration;
using Ybt.Server.Diagnostics;

namespace Server.Tests;

/// <summary>
/// Revizyon 59: Docker altyapısı ve Web Admin giriş sorunu regresyonları — boru hattındaki BOM (giriş hatasının kök nedeni), görünmez karakter
/// kuralı, cihaz silme kuralları, container modu (yalnızca iki koşul birlikteyse), güvenilir vekil ağı, sağlık denetimi komutu ve Docker
/// dosyalarının statik güvenlik denetimleri (PostgreSQL / YBT.Server port yayınlamaz, Nginx yalnızca 127.0.0.1, betiklerde veri silen komut yok).
/// </summary>
public sealed partial class WebAdminTests
{
    private static string DockerDir => Path.Combine(RepoRoot(), "docker");

    // ===================================================================== giriş sorununun kök nedeni

    [Fact]
    public async Task Revizyon59_parola_stdin_bom_atilir_ve_giris_basarili()
    {
        IAdminStore Factory(IConfiguration _) => _store;
        var output = new StringWriter();
        // PowerShell 5.1 boru hattı: "﻿" + parola + CRLF. Önceden BOM parolanın parçası olarak saklanıyordu → girişte 401.
        var stdin = new StringReader("﻿Boru-Hatti-Parola-59\r\n");
        Assert.Equal(0, await AdminCli.RunAsync([AdminCli.CreateAdmin, "borutest", AdminCli.PasswordFromStdin], Factory, _ => null, output, FastHasher, stdin));
        var user = await _store.FindUserAsync("borutest", CancellationToken.None);
        Assert.True(PasswordHasher.Verify("Boru-Hatti-Parola-59", user!.PasswordHash));
        Assert.False(PasswordHasher.Verify("﻿Boru-Hatti-Parola-59", user.PasswordHash));
        Assert.DoesNotContain("Boru-Hatti-Parola-59", output.ToString());

        await using var app = await StartAsync();
        var b = new Browser(app.GetTestClient());
        await b.Login("borutest", "Boru-Hatti-Parola-59");
        Assert.NotNull(b.Cookie);

        // Bayrak yoksa standart girdi okunmaz (etkileşimli gizli giriş kuralı değişmedi).
        Assert.Equal(1, await AdminCli.RunAsync([AdminCli.CreateAdmin, "borutest2"], Factory, _ => null, output, FastHasher, new StringReader("Boru-Hatti-Parola-59\n")));
        Assert.Null(await _store.FindUserAsync("borutest2", CancellationToken.None));
    }

    [Theory]
    [InlineData("Gecerli​Parola-1234")]   // sıfır genişlikli boşluk
    [InlineData("Gecerli-Parola-1234﻿")]   // sonda BOM
    [InlineData("Gecerli\tParola-1234")]        // denetim karakteri
    [InlineData(" Gecerli-Parola-1234")]        // baştaki boşluk
    [InlineData("Gecerli-Parola-1234 ")]        // sondaki boşluk
    public void Revizyon59_gorunmez_karakterli_parola_reddedilir(string password)
    {
        Assert.NotNull(PasswordHasher.Problem(password, "kullanici"));
    }

    [Fact]
    public void Revizyon59_normal_parola_ve_ic_bosluk_kabul()
    {
        Assert.Null(PasswordHasher.Problem("Gecerli Parola 1234", "kullanici"));
        Assert.Null(PasswordHasher.Problem("Türkçe-Şifre-Ğüç-12", "kullanici"));
    }

    // ===================================================================== cihaz silme

    [Fact]
    public async Task Revizyon59_baglanmamis_cihaz_silinir_islem_kaydi_ve_kurallar()
    {
        await CreateAdminAsync();
        await using var app = await StartAsync();
        var b = new Browser(app.GetTestClient());
        await b.Login("yonetici", AdminPassword);

        var pc = await b.Json(await b.Post("/api/v1/computers", new { name = "SIL-PC", address = "", description = "" }));
        long pcId = pc.GetProperty("id").GetInt64();
        string pcUid = pc.GetProperty("deviceUid").GetString()!;
        var rd = await b.Json(await b.Post("/api/v1/readers", new { name = "SIL-RD", ip = "10.7.7.7", tcpPort = 10000, computerId = pcId, connectionMethod = "field_computer" }));
        long rdId = rd.GetProperty("id").GetInt64();

        // Reader'ı olan bilgisayar silinmez (bağ kaybolmasın).
        var blocked = await b.Send(HttpMethod.Delete, $"/api/v1/computers/{pcId}?rowVersion={pc.GetProperty("rowVersion").GetInt32()}");
        Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);
        Assert.Contains("SIL-RD", await blocked.Content.ReadAsStringAsync());

        // Güvenlik üst bilgisi olmadan silme reddedilir (CSRF).
        Assert.NotEqual(HttpStatusCode.OK, (await b.Send(HttpMethod.Delete, $"/api/v1/readers/{rdId}?rowVersion=1", csrf: false)).StatusCode);
        // Eski satır sürümü reddedilir.
        Assert.Equal(HttpStatusCode.Conflict, (await b.Send(HttpMethod.Delete, $"/api/v1/readers/{rdId}?rowVersion=99")).StatusCode);

        await b.Json(await b.Send(HttpMethod.Delete, $"/api/v1/readers/{rdId}?rowVersion={rd.GetProperty("rowVersion").GetInt32()}"));
        await b.Json(await b.Send(HttpMethod.Delete, $"/api/v1/computers/{pcId}?rowVersion={pc.GetProperty("rowVersion").GetInt32()}"));
        Assert.DoesNotContain((await b.GetJson("/api/v1/computers")).EnumerateArray(), c => c.GetProperty("id").GetInt64() == pcId);
        Assert.DoesNotContain((await b.GetJson("/api/v1/readers")).EnumerateArray(), r => r.GetProperty("id").GetInt64() == rdId);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Send(HttpMethod.Delete, $"/api/v1/computers/{pcId}?rowVersion=1")).StatusCode);

        Assert.Contains(_store.AuditEntries, a => a.Action == "reader-silindi" && a.Target == "SIL-RD" && a.Detail.Contains("10.7.7.7", StringComparison.Ordinal)
            && a.Detail.Contains("SIL-PC", StringComparison.Ordinal));
        Assert.Contains(_store.AuditEntries, a => a.Action == "bilgisayar-silindi" && a.Target == "SIL-PC" && a.Detail.Contains(pcUid, StringComparison.Ordinal)
            && a.UserName == "yonetici");
    }

    [Fact]
    public async Task Revizyon59_baglanti_gecmisi_olan_cihaz_silinmez_devre_disi_birakilir()
    {
        await CreateAdminAsync();
        await using var app = await StartAsync();
        var b = new Browser(app.GetTestClient());
        await b.Login("yonetici", AdminPassword);
        var pc = await b.Json(await b.Post("/api/v1/computers", new { name = "GORULMUS-PC" }));
        var rd = await b.Json(await b.Post("/api/v1/readers", new { name = "GORULMUS-RD" }));
        _store.MarkComputerSeen(pc.GetProperty("id").GetInt64(), DateTime.UtcNow);
        _store.MarkReaderSeen(rd.GetProperty("id").GetInt64(), DateTime.UtcNow);

        var r1 = await b.Send(HttpMethod.Delete, $"/api/v1/computers/{pc.GetProperty("id").GetInt64()}?rowVersion={pc.GetProperty("rowVersion").GetInt32()}");
        var r2 = await b.Send(HttpMethod.Delete, $"/api/v1/readers/{rd.GetProperty("id").GetInt64()}?rowVersion={rd.GetProperty("rowVersion").GetInt32()}");
        Assert.Equal(HttpStatusCode.BadRequest, r1.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, r2.StatusCode);
        Assert.Contains("Devre dışı", await r1.Content.ReadAsStringAsync());
        Assert.Contains((await b.GetJson("/api/v1/computers")).EnumerateArray(), c => c.GetProperty("name").GetString() == "GORULMUS-PC");
        Assert.DoesNotContain(_store.AuditEntries, a => a.Action.EndsWith("-silindi", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Revizyon59_izleyici_cihaz_silemez()
    {
        await CreateAdminAsync();
        await using var app = await StartAsync();
        var a = new Browser(app.GetTestClient());
        await a.Login("yonetici", AdminPassword);
        var rd = await a.Json(await a.Post("/api/v1/readers", new { name = "IZ-RD" }));
        await a.Json(await a.Post("/api/v1/users", new { userName = "izleyici9", displayName = "Saha", role = "viewer", password = "Baslangic-Parola-9" }));
        var v = new Browser(app.GetTestClient());
        await v.Login("izleyici9", "Baslangic-Parola-9");
        var res = await v.Send(HttpMethod.Delete, $"/api/v1/readers/{rd.GetProperty("id").GetInt64()}?rowVersion=1");
        Assert.True(res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized, res.StatusCode.ToString());
        Assert.Contains((await a.GetJson("/api/v1/readers")).EnumerateArray(), r => r.GetProperty("name").GetString() == "IZ-RD");
    }

    [Fact]
    public void Revizyon59_cihaz_kimligi_ip_den_bagimsiz_ve_guncellemede_degismez()
    {
        string inv = File.ReadAllText(Path.Combine(ServerDir, "Admin", "InventoryService.cs"));
        Assert.Contains("Guid.NewGuid()", inv);
        // Güncellemede DeviceUid yeniden üretilmez; adres zorunlu değil.
        string pg = File.ReadAllText(Path.Combine(ServerDir, "Admin", "PostgresAdminStore.cs"));
        Assert.DoesNotMatch(@"UPDATE ybt_(computers|readers) SET[^;]*device_uid", pg);
    }

    [Fact]
    public async Task Revizyon59_cihaz_kimligi_adres_degisince_ayni_kalir()
    {
        await CreateAdminAsync();
        await using var app = await StartAsync();
        var b = new Browser(app.GetTestClient());
        await b.Login("yonetici", AdminPassword);
        var pc = await b.Json(await b.Post("/api/v1/computers", new { name = "DHCP-PC", address = "10.1.1.5" }));
        long id = pc.GetProperty("id").GetInt64();
        await b.Json(await b.Put($"/api/v1/computers/{id}",
            new { name = "DHCP-PC", address = "10.1.1.77", description = "", rowVersion = pc.GetProperty("rowVersion").GetInt32() }));
        var upd = (await b.GetJson("/api/v1/computers")).EnumerateArray().Single(c => c.GetProperty("id").GetInt64() == id);
        Assert.Equal("10.1.1.77", upd.GetProperty("address").GetString());
        Assert.Equal(pc.GetProperty("deviceUid").GetString(), upd.GetProperty("deviceUid").GetString());
        Assert.Equal("unknown", upd.GetProperty("state").GetString());   // bağlanmamış cihaz çevrimiçi gösterilmez
    }

    // ===================================================================== container modu / vekil / sağlık denetimi

    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

    [Fact]
    public void Revizyon59_container_modu_yalnizca_iki_kosul_birlikteyse()
    {
        var mode = Config((ServerSecurity.DeploymentModeKey, "Container"), (ServerSecurity.DatabaseHostsKey, "postgres;Kotu.Ad;10.0.0.5"));
        Assert.True(ServerSecurity.IsContainerMode(mode, _ => "true"));
        Assert.False(ServerSecurity.IsContainerMode(mode, _ => null));                          // container değil
        Assert.False(ServerSecurity.IsContainerMode(Config(), _ => "true"));                     // istenmedi
        Assert.Equal(["postgres"], ServerSecurity.AllowedDatabaseServices(mode, _ => "true"));  // IP / noktalı ad servis sayılmaz
        Assert.Empty(ServerSecurity.AllowedDatabaseServices(mode, _ => null));

        Assert.Throws<InvalidOperationException>(() => ServerSecurity.ValidateUrls("http://0.0.0.0:5080", containerMode: false));
        Assert.Equal("http://0.0.0.0:5080", ServerSecurity.ValidateUrls("http://0.0.0.0:5080", containerMode: true));
        Assert.Throws<InvalidOperationException>(() => ServerSecurity.ValidateUrls("https://0.0.0.0:5080", containerMode: true));
        Assert.Throws<InvalidOperationException>(() => ServerSecurity.ValidateUrls("http://10.2.0.1:5080", containerMode: true));
        Assert.False(ServerSecurity.IsContainerListenUrl("http://0.0.0.0:99999"));

        Assert.False(ServerSecurity.IsLocalDatabaseHost("postgres"));
        Assert.True(ServerSecurity.IsLocalDatabaseHost("postgres", ["postgres"]));
        Assert.True(ServerSecurity.IsLocalDatabaseHost("postgres:5432", ["postgres"]));
        Assert.False(ServerSecurity.IsLocalDatabaseHost("db.example.com", ["postgres"]));
        Assert.False(ServerSecurity.IsLocalDatabaseHost("postgres,10.0.0.9", ["postgres"]));
    }

    [Fact]
    public void Revizyon59_guvenilir_vekil_agi_joker_reddedilir()
    {
        Assert.Null(ProxySettings.TrustedNetwork(Config()));
        Assert.Null(ProxySettings.TrustedNetwork(Config((ProxySettings.TrustedNetworkKey, "0.0.0.0/0"))));
        Assert.Null(ProxySettings.TrustedNetwork(Config((ProxySettings.TrustedNetworkKey, "::/0"))));
        Assert.Null(ProxySettings.TrustedNetwork(Config((ProxySettings.TrustedNetworkKey, "bozuk"))));
        Assert.Equal(24, ProxySettings.TrustedNetwork(Config((ProxySettings.TrustedNetworkKey, "172.29.59.0/24")))!.Value.PrefixLength);
    }

    private sealed class FixedHandler(HttpStatusCode code, string body) : HttpMessageHandler
    {
        public Uri? Seen { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Seen = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8) });
        }
    }

    [Fact]
    public async Task Revizyon59_saglik_denetimi_komutu()
    {
        var ok = new FixedHandler(HttpStatusCode.OK, "{\"status\":\"ready\"}");
        var output = new StringWriter();
        Assert.Equal(0, await HealthProbe.RunAsync([HealthProbe.Argument], output, ok));
        Assert.Equal(HealthProbe.DefaultUrl, ok.Seen!.ToString());
        Assert.Contains("HTTP 200", output.ToString());
        Assert.Equal(1, await HealthProbe.RunAsync([HealthProbe.Argument], output, new FixedHandler(HttpStatusCode.ServiceUnavailable, "veritabani yok")));
        // Yalnızca yerel http adresi (dış adrese istek gönderilmez).
        var never = new FixedHandler(HttpStatusCode.OK, "");
        Assert.Equal(2, await HealthProbe.RunAsync([HealthProbe.Argument, "http://10.2.0.1:5080/health/ready"], output, never));
        Assert.Equal(2, await HealthProbe.RunAsync([HealthProbe.Argument, "https://127.0.0.1:5080/health/ready"], output, never));
        Assert.Null(never.Seen);
    }

    // ===================================================================== Docker dosyaları (statik güvenlik denetimi)

    [Fact]
    public void Revizyon59_compose_yalnizca_nginx_yerel_porta_yayinlar_parola_yok()
    {
        string compose = File.ReadAllText(Path.Combine(DockerDir, "compose.yaml"));
        var services = Regex.Split(compose, @"\n  (?=[a-z-]+:\n)");
        string Service(string name) => services.Single(s => s.StartsWith(name + ":\n", StringComparison.Ordinal));
        Assert.DoesNotContain("ports:", Service("postgres"));
        Assert.DoesNotContain("ports:", Service("ybt-server"));
        Assert.Contains("\"127.0.0.1:${YBT_WEB_PORT", Service("nginx"));
        Assert.Matches(@"ic:\s*\n\s*internal: true", compose);
        Assert.Contains("POSTGRES_PASSWORD_FILE", compose);
        Assert.DoesNotMatch(@"(?m)^\s*POSTGRES_PASSWORD\s*:", compose);   // parola değeri yok, yalnızca dosya
        Assert.DoesNotContain("Password=", compose);
        Assert.DoesNotContain("0.0.0.0:", compose);

        string docker = File.ReadAllText(Path.Combine(DockerDir, "ybt-server.Dockerfile"));
        Assert.Contains("USER $APP_UID", docker);
        Assert.Contains("Urls=http://0.0.0.0:5080", docker);                     // önek siz: appsettings "Urls" değerini ezer (kök neden)
        Assert.Contains("--saglik-denetimi", docker);
        Assert.DoesNotMatch(@"(?i)password\s*=", docker);

        string ignore = File.ReadAllText(Path.Combine(RepoRoot(), ".dockerignore"));
        Assert.StartsWith("*", ignore.Split('\n').First(l => l.Trim().Length > 0 && !l.StartsWith('#')).Trim());   // izin listesi

        string init = File.ReadAllText(Path.Combine(DockerDir, "postgres", "init", "10-ybt-app.sh"));
        Assert.Contains("/run/secrets/ybt_app_db_password", init);
        Assert.Contains("NOSUPERUSER", init);
        Assert.DoesNotContain("\r\n", init);
    }

    [Fact]
    public void Revizyon59_betikler_ascii_ve_veri_silen_komut_yok()
    {
        var scripts = Directory.GetFiles(DockerDir, "*.ps1");
        Assert.Contains(scripts, f => Path.GetFileName(f) == "YBT-Baslat.ps1");
        foreach (var name in new[] { "Baslat", "Durdur", "YenidenBaslat", "Durum", "Guncelle", "Yedekle", "GeriYukle", "AdminOlustur", "WebAdmin-Ac" })
        {
            Assert.True(File.Exists(Path.Combine(DockerDir, $"YBT-{name}.ps1")), name);
        }
        foreach (var file in scripts)
        {
            byte[] bytes = File.ReadAllBytes(file);
            Assert.True(bytes.All(x => x < 128), $"{Path.GetFileName(file)} ASCII değil (PowerShell 5.1 BOM'suz dosyayı ANSI okur)");
            string code = string.Join('\n', File.ReadAllLines(file).Where(l => !l.TrimStart().StartsWith('#')));
            foreach (var forbidden in new[] { "'down'", "\"down\"", "compose down", "volume rm", "volume prune", "system prune", "image prune", "container prune", "-v'", "--volumes", "docker rm " })
            {
                Assert.False(code.Contains(forbidden, StringComparison.OrdinalIgnoreCase), $"{Path.GetFileName(file)}: {forbidden}");
            }
            Assert.DoesNotContain("ConvertTo-SecureString", code);   // parola betikte işlenmez; konteyner terminalinde gizli girilir
        }
        string restore = File.ReadAllText(Path.Combine(DockerDir, "YBT-GeriYukle.ps1"));
        Assert.Contains("GelistirmeVerisiniDegistir", restore);   // geliştirme verisine geri yükleme açık onay ister
        // Revizyon 71: eski şemalı yedek yeni şemaya yüklenebilir — tek işlem, yalnızca public.ybt_ tabloları.
        string sh = File.ReadAllText(Path.Combine(DockerDir, "geri-yukle.sh"));
        Assert.Contains("--single-transaction -v ON_ERROR_STOP=1", sh);
        Assert.Contains("= 'ybt_'", sh);
    }
}
