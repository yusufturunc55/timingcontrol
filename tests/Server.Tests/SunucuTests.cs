using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Ybt.Server;
using Ybt.Server.Configuration;
using Ybt.Server.Database;
using Ybt.Server.Diagnostics;
using Ybt.Server.Logging;

namespace Server.Tests;

/// <summary>
/// Revizyon 56: YBT.Server temel altyapısı — sağlık, veritabanı denetimi, sürüm, çalışma süresi, UTC zamanı, güvenli yapılandırma ve kayıtlar.
/// Sunucu bellek içi test sunucusunda çalıştırılır (ağ portu açılmaz). Gerçek PostgreSQL denetimi yalnızca <c>YBT_SERVER_TEST_DB</c> ortam değişkeni
/// (parolalı bağlantı metni, yerel) tanımlıysa yapılır; yoksa o test hiçbir şey denetlemeden geçer (raporda "denetlenmedi").
/// </summary>
public sealed class SunucuTests : IDisposable
{
    private readonly string _logDir = Path.Combine(Path.GetTempPath(), "ybt-server-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_logDir)) Directory.Delete(_logDir, recursive: true);
    }

    private async Task<(WebApplication App, HttpClient Client)> StartAsync(Dictionary<string, string?>? settings = null)
    {
        var values = new Dictionary<string, string?> { ["Ybt:Logging:Directory"] = _logDir };
        foreach (var kv in settings ?? []) values[kv.Key] = kv.Value;
        var app = ServerHost.Build([], b =>
        {
            b.Configuration.AddInMemoryCollection(values);
            b.WebHost.UseTestServer();
        });
        await app.StartAsync();
        return (app, app.GetTestClient());
    }

    /// <summary>Kapalı yerel port (bağlantı reddedilir).</summary>
    private static int ClosedPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        // Derleme çıktısı depo dışında olabilir (TCC_ARTIFACTS): kaynak dosyanın yolundan yukarı çıkılır.
        var dir = new DirectoryInfo(Path.GetDirectoryName(here)!);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "TimingControlCenter.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Depo kökü bulunamadı.");
    }

    // ===================================================================== sağlık / sürüm / zaman

    [Fact]
    public async Task Saglik_canli_ve_surum_bilgisi()
    {
        var (app, client) = await StartAsync();
        await using var _ = app;
        var live = await client.GetFromJsonAsync<JsonElement>("/health/live");
        Assert.Equal("live", live.GetProperty("status").GetString());

        var info = await client.GetFromJsonAsync<JsonElement>("/api/v1/server/info");
        // Sürüm tek kaynaktan: Timing.Desktop.csproj Version + YbtRevision.
        var proj = System.Xml.Linq.XDocument.Load(Path.Combine(RepoRoot(), "src", "Timing.Desktop", "Timing.Desktop.csproj"));
        string version = proj.Descendants("Version").First().Value, revision = proj.Descendants("YbtRevision").First().Value;
        Assert.Equal(version, info.GetProperty("version").GetString());
        Assert.Equal(revision, info.GetProperty("revision").GetString());
        Assert.Equal(version, ServerVersion.Version);
        Assert.True(info.GetProperty("uptimeSeconds").GetDouble() >= 0);
        var started = info.GetProperty("startedUtc").GetDateTime();
        Assert.Equal(DateTimeKind.Utc, started.Kind);
        Assert.InRange(DateTime.UtcNow - started, TimeSpan.Zero, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Utc_referans_zamani()
    {
        var (app, client) = await StartAsync();
        await using var _ = app;
        string body = await client.GetStringAsync("/api/v1/time");
        var time = JsonDocument.Parse(body).RootElement;
        var utc = time.GetProperty("utc").GetDateTime();
        Assert.Equal(DateTimeKind.Utc, utc.Kind);
        Assert.EndsWith("Z", time.GetProperty("utc").GetString());
        Assert.InRange((DateTime.UtcNow - utc).Duration(), TimeSpan.Zero, TimeSpan.FromSeconds(5));
        long unix = time.GetProperty("unixMilliseconds").GetInt64();
        Assert.InRange(Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - unix), 0, 5000);
        // Eşitleme durumu doğrulanamıyorsa null (eşitli varsayılmaz); Windows'ta timedatectl yok → null.
        if (!OperatingSystem.IsLinux()) Assert.Equal(JsonValueKind.Null, time.GetProperty("ntpSynchronized").ValueKind);
    }

    [Fact]
    public async Task Saat_esitleme_dogrulanamazsa_esitli_gosterilmez_ve_onbellege_alinir()
    {
        int calls = 0;
        var clock = new ServerClock(_ => { calls++; return Task.FromResult(new ClockSyncInfo(null, "test")); });
        Assert.Null((await clock.GetSyncAsync(CancellationToken.None)).Synchronized);
        await clock.GetSyncAsync(CancellationToken.None);
        Assert.Equal(1, calls);
        Assert.Equal("1 gün 02:03:04", ServerClock.UptimeText(new TimeSpan(1, 2, 3, 4)));
        Assert.Equal("00:00:05", ServerClock.UptimeText(TimeSpan.FromSeconds(5)));
    }

    // ===================================================================== veritabanı

    [Fact]
    public async Task Veritabani_yapilandirilmadiysa_hazir_degil_503()
    {
        var (app, client) = await StartAsync();
        await using var _ = app;
        var res = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("NotConfigured", body.GetProperty("database").GetProperty("state").GetString());
        // Canlılık veritabanından bağımsız.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
    }

    [Fact]
    public async Task Ulasilamayan_veritabani_503_ve_parola_yanitta_ve_gunlukte_yok()
    {
        const string secret = "Gizli-Test-Parola-91x";
        var (app, client) = await StartAsync(new() { ["ConnectionStrings:Ybt"] = $"Host=127.0.0.1;Port={ClosedPort()};Database=ybt;Username=ybt_app;Password={secret};Timeout=2" });
        string text;
        await using (app)
        {
            var res = await client.GetAsync("/health");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
            text = await res.Content.ReadAsStringAsync();
            var db = JsonDocument.Parse(text).RootElement.GetProperty("database");
            Assert.Equal("Unreachable", db.GetProperty("state").GetString());
            Assert.Contains("Database=ybt", db.GetProperty("target").GetString());
            Assert.Contains("Parola: ortam değişkeninde", db.GetProperty("target").GetString());
        }
        Assert.DoesNotContain(secret, text);
        string logs = string.Concat(Directory.GetFiles(_logDir).Select(File.ReadAllText));
        Assert.Contains("Veritabanı denetimi başarısız", logs);
        Assert.DoesNotContain(secret, logs);
    }

    [Fact]
    public void Parola_dosyadan_okunur_aciklamada_yok_json_dosyasindaki_parola_reddedilir()
    {
        string file = Path.Combine(_logDir, "db-password");
        Directory.CreateDirectory(_logDir);
        File.WriteAllText(file, "dosya-parolasi\n");
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Ybt"] = "Host=localhost;Port=5432;Database=ybt;Username=ybt_app",
            [DatabaseSettings.PasswordFileKey] = file,
        }).Build();
        var s = DatabaseSettings.Load(cfg, _ => null);
        Assert.True(s.IsConfigured);
        Assert.Contains("Password=dosya-parolasi", s.ConnectionString);   // satır sonu atıldı
        Assert.DoesNotContain("dosya-parolasi", s.Description);
        Assert.Contains("Parola: dosyadan", s.Description);

        // systemd LoadCredential: $CREDENTIALS_DIRECTORY/ybt-db-password
        var cfg2 = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Ybt"] = "Host=localhost;Database=ybt;Username=ybt_app" }).Build();
        File.WriteAllText(Path.Combine(_logDir, DatabaseSettings.CredentialName), "kimlik");
        var s2 = DatabaseSettings.Load(cfg2, name => name == "CREDENTIALS_DIRECTORY" ? _logDir : null);
        Assert.Contains("Password=kimlik", s2.ConnectionString);

        // JSON ayar dosyasında parola → kullanılmaz.
        string json = Path.Combine(_logDir, "appsettings.json");
        File.WriteAllText(json, """{ "ConnectionStrings": { "Ybt": "Host=localhost;Database=ybt;Username=ybt_app;Password=jsonparola" } }""");
        var s3 = DatabaseSettings.Load(new ConfigurationBuilder().AddJsonFile(json).Build(), _ => null);
        Assert.False(s3.IsConfigured);
        Assert.Contains("JSON", s3.Problem);
        Assert.DoesNotContain("jsonparola", s3.Description);

        // Uzak PostgreSQL reddedilir (yalnızca localhost / Unix soketi).
        var s4 = DatabaseSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Ybt"] = "Host=192.0.2.5;Database=ybt;Username=ybt_app" }).Build(), _ => null);
        Assert.False(s4.IsConfigured);
        Assert.Contains("yerel", s4.Problem);
        var s5 = DatabaseSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Ybt"] = "Host=/var/run/postgresql;Database=ybt;Username=ybt_app" }).Build(), _ => null);
        Assert.True(s5.IsConfigured);
    }

    [Fact]
    public async Task Gercek_postgresql_baglantisi_ortam_degiskeni_varsa()
    {
        // Yalnızca geliştirici / sunucu üzerinde: YBT_SERVER_TEST_DB = parolalı yerel bağlantı metni. Yoksa denetlenmez.
        if (Environment.GetEnvironmentVariable("YBT_SERVER_TEST_DB") is not { Length: > 0 } cs) return;
        var (app, client) = await StartAsync(new() { ["ConnectionStrings:Ybt"] = cs });
        await using var _ = app;
        var res = await client.GetAsync("/health/ready");
        var db = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.GetProperty("database");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("Connected", db.GetProperty("state").GetString());
        Assert.False(string.IsNullOrEmpty(db.GetProperty("serverVersion").GetString()));
    }

    // ===================================================================== güvenli yapılandırma

    [Theory]
    [InlineData("http://127.0.0.1:5080", true)]
    [InlineData("http://localhost:5080", true)]
    [InlineData("http://[::1]:5080", true)]
    [InlineData("http://0.0.0.0:5080", false)]
    [InlineData("http://*:5080", false)]
    [InlineData("http://+:5080", false)]
    [InlineData("http://[::]:5080", false)]
    [InlineData("http://192.0.2.10:5080", false)]
    [InlineData("http://ornek.example:5080", false)]
    public void Yalnizca_yerel_dinleme_adresi(string url, bool allowed)
    {
        Assert.Equal(allowed, ServerSecurity.IsLoopbackUrl(url));
        if (allowed) Assert.Equal(url, ServerSecurity.ValidateUrls(url));
        else Assert.Throws<InvalidOperationException>(() => ServerSecurity.ValidateUrls("http://127.0.0.1:5080;" + url));
    }

    [Fact]
    public void Yerel_olmayan_adreste_sunucu_baslamaz()
    {
        Assert.Throws<InvalidOperationException>(() => ServerHost.Build([], b => b.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["urls"] = "http://0.0.0.0:5080" })));
        Assert.Throws<InvalidOperationException>(() => ServerHost.Build([], b => b.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["http_ports"] = "8080" })));
        Assert.Throws<InvalidOperationException>(() => ServerHost.Build([], b => b.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Kestrel:Endpoints:Dis:Url"] = "http://0.0.0.0:80" })));
        Assert.Equal(ServerSecurity.DefaultUrl, ServerSecurity.ValidateUrls(null));
        Assert.True(ServerSecurity.IsLocalDatabaseHost("localhost"));
        Assert.True(ServerSecurity.IsLocalDatabaseHost("127.0.0.1:5432"));
        Assert.True(ServerSecurity.IsLocalDatabaseHost("::1"));
        Assert.False(ServerSecurity.IsLocalDatabaseHost("db.example"));
    }

    [Fact]
    public async Task Islenmeyen_hata_ayrinti_vermez_iz_numarasiyla_gunluge_yazilir()
    {
        var app = ServerHost.Build([], b =>
        {
            b.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Ybt:Logging:Directory"] = _logDir });
            b.WebHost.UseTestServer();
        });
        app.MapGet("/test/hata", string () => throw new InvalidOperationException("ic-ayrinti-xyz"));
        await app.StartAsync();
        string body;
        await using (app)
        {
            var res = await app.GetTestClient().GetAsync("/test/hata");
            Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
            body = await res.Content.ReadAsStringAsync();
            Assert.False(res.Headers.Contains("Server"));
            Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
        }
        Assert.DoesNotContain("ic-ayrinti-xyz", body);
        string traceId = JsonDocument.Parse(body).RootElement.GetProperty("traceId").GetString()!;
        string logs = string.Concat(Directory.GetFiles(_logDir, FileLoggerProvider.Prefix + "*.log").Select(File.ReadAllText));
        Assert.Contains("ic-ayrinti-xyz", logs);
        Assert.Contains(traceId, logs);
        Assert.Contains("HTTP GET /test/hata → 500", logs);
    }

    [Fact]
    public void Gunluk_yazilamazsa_sunucu_durmaz_eski_gunlukler_temizlenir()
    {
        Directory.CreateDirectory(_logDir);
        string old = Path.Combine(_logDir, FileLoggerProvider.Prefix + "20200101.log");
        string other = Path.Combine(_logDir, "baska-dosya.log");
        File.WriteAllText(old, "eski");
        File.WriteAllText(other, "dokunma");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-40));
        File.SetLastWriteTimeUtc(other, DateTime.UtcNow.AddDays(-40));
        using (var p = new FileLoggerProvider(_logDir)) p.CreateLogger("t").LogInformation("merhaba");
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(other));   // yalnızca kendi günlük dosyaları

        // Klasör yerine dosya → yazılamaz: istisna fırlatılmaz, dosya günlüğü kapanır.
        string blocked = Path.Combine(_logDir, "dosya-engel");
        File.WriteAllText(blocked, "");
        using var p2 = new FileLoggerProvider(Path.Combine(blocked, "alt"));
        p2.CreateLogger("t").LogError("yazilamaz");
        Assert.NotNull(p2.DisabledReason);
    }

    // ===================================================================== bağımsızlık ve gizli bilgi

    [Fact]
    public void Sunucu_windows_uygulamasindan_bagimsiz_ve_kaynakta_parola_yok()
    {
        string root = RepoRoot();
        string server = Path.Combine(root, "src", "YBT.Server");
        string csproj = File.ReadAllText(Path.Combine(server, "YBT.Server.csproj"));
        Assert.DoesNotContain("ProjectReference", csproj);          // Timing.* projelerine başvurmaz (yerel SQLite / reader akışı değişmez)

        var files = Directory.EnumerateFiles(server, "*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToList();
        var secret = new System.Text.RegularExpressions.Regex(@"(?i)(password|pwd)=[^;""\s{<]", System.Text.RegularExpressions.RegexOptions.Compiled);
        foreach (var f in files)
        {
            string text = File.ReadAllText(f);
            Assert.False(secret.IsMatch(text), "Parola değeri bulundu: " + Path.GetRelativePath(root, f));
        }
        // Kurulum dosyaları: yerel dinleme, parola yalnızca kimlik bilgisi dosyasından; Linux satır sonu.
        string unit = File.ReadAllText(Path.Combine(server, "deploy", "ybt-server.service"));
        Assert.Contains("LoadCredential=ybt-db-password:/etc/ybt-server/db-password", unit);
        string env = File.ReadAllText(Path.Combine(server, "deploy", "ybt-server.env.example"));
        Assert.Contains("ASPNETCORE_URLS=http://127.0.0.1:5080", env);
        foreach (var name in new[] { "ybt-server.service", "ybt-server.env.example", "kur.sh" })
        {
            Assert.DoesNotContain("\r\n", File.ReadAllText(Path.Combine(server, "deploy", name)));
        }
        string json = File.ReadAllText(Path.Combine(server, "appsettings.json"));
        Assert.DoesNotContain("ConnectionStrings", json);
    }
}
