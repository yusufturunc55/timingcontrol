using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ybt.Server;
using Ybt.Server.Admin;
using Ybt.Server.Database;
using Ybt.Server.Diagnostics;

namespace Server.Tests;

/// <summary>
/// Revizyon 58: Web Admin — giriş / oturum / yetki / işlem kaydı, Dashboard (gerçek değerler, sahte cihaz durumu yok), merkezi cihaz envanteri,
/// YBT entegrasyonu hazırlığı (anlık görüntü + anahtar), migration kuralları, gömülü sayfalar, sunucu konsolu ve kurulum betikleri.
/// Sunucu bellek içi test sunucusunda (ağ portu açılmaz), veri <see cref="MemoryAdminStore"/>'da. Gerçek PostgreSQL senaryosu yalnızca
/// <c>YBT_SERVER_TEST_DB</c> tanımlıysa çalışır (ayrı bir TEST veritabanı verin; üretim veritabanı değil).
/// </summary>
public sealed partial class WebAdminTests : IDisposable
{
    private const string AdminPassword = "Test-Merkez-Parola-58!";
    private readonly string _logDir = Path.Combine(Path.GetTempPath(), "ybt-webadmin-test-" + Guid.NewGuid().ToString("N"));
    private readonly MemoryAdminStore _store = new();
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero));
    private static readonly PasswordHasher FastHasher = new(1000);

    public void Dispose()
    {
        if (Directory.Exists(_logDir)) Directory.Delete(_logDir, recursive: true);
    }

    private async Task<WebApplication> StartAsync(IAdminStore? store = null, Dictionary<string, string?>? settings = null)
    {
        var values = new Dictionary<string, string?> { ["Ybt:Logging:Directory"] = _logDir };
        foreach (var kv in settings ?? []) values[kv.Key] = kv.Value;
        var app = ServerHost.Build([], b =>
        {
            b.Configuration.AddInMemoryCollection(values);
            b.WebHost.UseTestServer();
            b.Services.AddSingleton<IAdminStore>(store ?? _store);
            b.Services.AddSingleton<TimeProvider>(_time);
            b.Services.AddSingleton(FastHasher);
        });
        await app.StartAsync();
        return app;
    }

    /// <summary>Tarayıcı gibi davranan istemci: çerezi saklar, değiştiren isteklere güvenlik üst bilgisini ekler.</summary>
    private sealed class Browser(HttpClient http)
    {
        private string? _cookie;
        public string? Cookie => _cookie;
        public HttpResponseMessage? Last { get; private set; }

        public async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body = null, bool csrf = true, string? bearer = null)
        {
            var req = new HttpRequestMessage(method, path);
            if (body is not null) req.Content = JsonContent.Create(body);
            if (csrf) req.Headers.Add(AdminEndpoints.CsrfHeader, "1");
            if (_cookie is not null) req.Headers.Add("Cookie", _cookie);
            if (bearer is not null) req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearer);
            var res = await http.SendAsync(req);
            if (res.Headers.TryGetValues("Set-Cookie", out var cookies))
            {
                foreach (var c in cookies)
                {
                    string pair = c.Split(';')[0];
                    if (pair.StartsWith(SessionAuthHandler.CookieName + "=", StringComparison.Ordinal)) _cookie = pair.EndsWith('=') ? null : pair;
                }
            }
            Last = res;
            return res;
        }

        public Task<HttpResponseMessage> Get(string path, string? bearer = null) => Send(HttpMethod.Get, path, bearer: bearer);
        public Task<HttpResponseMessage> Post(string path, object? body = null, bool csrf = true) => Send(HttpMethod.Post, path, body ?? new { }, csrf);
        public Task<HttpResponseMessage> Put(string path, object body) => Send(HttpMethod.Put, path, body);

        public async Task<JsonElement> Json(HttpResponseMessage res, HttpStatusCode expected = HttpStatusCode.OK)
        {
            string text = await res.Content.ReadAsStringAsync();
            Assert.True(res.StatusCode == expected, $"Beklenen {expected}, gelen {res.StatusCode}: {text}");
            return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement;
        }

        public async Task<JsonElement> GetJson(string path) => await Json(await Get(path));

        public async Task Login(string user, string password) => await Json(await Post("/api/v1/auth/login", new { userName = user, password }));
    }

    private async Task<AdminUser> CreateAdminAsync(string name = "yonetici", string password = AdminPassword)
    {
        var auth = new AuthService(_store, FastHasher, _time, new AuthOptions(), Microsoft.Extensions.Logging.Abstractions.NullLogger<AuthService>.Instance);
        return await auth.CreateAdminFromConsoleAsync(name, password, CancellationToken.None);
    }

    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(here)!);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "TimingControlCenter.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Depo kökü bulunamadı.");
    }

    private static string ServerDir => Path.Combine(RepoRoot(), "src", "YBT.Server");

    // ===================================================================== migration'lar

    [Fact]
    public void Migrationlar_ardisik_yalnizca_ekler_ve_uygulanmis_metin_degismez()
    {
        Assert.Equal(Enumerable.Range(1, Migrations.All.Count), Migrations.All.Select(m => m.Version));
        foreach (var m in Migrations.All)
        {
            string sql = m.Sql.ToUpperInvariant();
            foreach (var forbidden in new[] { "DROP ", "TRUNCATE", "DELETE ", "ALTER ", "CREATE DATABASE", "UPDATE " })
            {
                Assert.False(sql.Contains(forbidden, StringComparison.Ordinal), $"Migration {m.Version} yasaklı ifade içeriyor: {forbidden.Trim()}");
            }
            // Bütün tablolar ybt_ önekli (mevcut veritabanındaki başka tablolarla çakışmaz).
            foreach (System.Text.RegularExpressions.Match t in System.Text.RegularExpressions.Regex.Matches(m.Sql, @"CREATE TABLE (\w+)"))
            {
                Assert.StartsWith("ybt_", t.Groups[1].Value);
            }
        }
        // Uygulanmış migration metni değiştirilirse sunucudaki checksum tutmaz: değişiklik YENİ sürümle yapılmalı. Bu liste bilinçli olarak sabittir.
        var pinned = Migrations.All.ToDictionary(m => m.Version, m => m.Checksum);
        Assert.Equal(12, pinned.Count);   // Revizyon 103: geçiş 12 (chip listesi + saha yerel geçen sporcu sayımı, ayrı tablolar)
        Assert.Equal(Migrations.All[0].Checksum, new Migration(1, "x", Migrations.All[0].Sql.Replace("\n", "\r\n", StringComparison.Ordinal)).Checksum);
        Assert.Contains("CREATE TABLE IF NOT EXISTS ybt_schema_migrations", Migrations.CreateHistorySql);
    }

    [Fact]
    public void Baslangic_envanteri_20_bilgisayar_20_reader_adresler_bos()
    {
        string seed = Migrations.All.Single(m => m.Version == 2).Sql;
        Assert.Contains("'PC' || lpad(g::text, 2, '0')", seed);
        Assert.Contains("'Reader' || lpad(g::text, 2, '0')", seed);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(seed, @"generate_series\(1, 20\)").Count);
        // Başlangıç kayıtlarında IP / port / bağlantı yöntemi YAZILMAZ (varsayılan boş / NULL / 'unset').
        Assert.Contains("INSERT INTO ybt_computers (name, device_uid)", seed);
        Assert.Contains("INSERT INTO ybt_readers (name, device_uid)", seed);
        Assert.Contains("connection_method  text NOT NULL DEFAULT 'unset'", seed);
        Assert.Contains("tcp_port           integer NULL", seed);
    }

    // ===================================================================== parola

    [Fact]
    public void Parola_ozeti_pbkdf2_tuzlu_sabit_zamanli_ve_kural_denetimi()
    {
        var hasher = new PasswordHasher(1000);
        string a = hasher.Hash("Bir-Uzun-Parola-1"), b = hasher.Hash("Bir-Uzun-Parola-1");
        Assert.StartsWith("pbkdf2-sha256$1000$", a);
        Assert.NotEqual(a, b);                                         // kullanıcı başına tuz
        Assert.DoesNotContain("Bir-Uzun-Parola-1", a);
        Assert.True(PasswordHasher.Verify("Bir-Uzun-Parola-1", a));
        Assert.False(PasswordHasher.Verify("bir-uzun-parola-1", a));
        Assert.False(PasswordHasher.Verify("x", "bozuk"));
        Assert.False(PasswordHasher.Verify("x", "pbkdf2-sha256$abc$AA==$AA=="));
        Assert.False(PasswordHasher.Verify("x", "md5$1$a$b"));
        Assert.Equal(600_000, new PasswordHasher().Iterations);       // varsayılan OWASP önerisi

        Assert.NotNull(PasswordHasher.Problem("kisa", "ali"));
        Assert.NotNull(PasswordHasher.Problem("yonetici-1234567", "yonetici"));
        Assert.NotNull(PasswordHasher.Problem("aaaaaaaaaaaaaaaa", "ali"));
        Assert.NotNull(PasswordHasher.Problem(new string('x', 257) + "ab1", "ali"));
        Assert.Null(PasswordHasher.Problem("Saha-Ekibi-2026!", "ali"));
    }

    // ===================================================================== giriş / oturum / güvenlik

    [Fact]
    public async Task Varsayilan_yonetici_yok_ilk_yonetici_yalnizca_konsoldan()
    {
        await using var app = await StartAsync();
        var b = new Browser(app.GetTestClient());
        var status = await b.GetJson("/api/v1/auth/status");
        Assert.True(status.GetProperty("databaseReady").GetBoolean());
        Assert.False(status.GetProperty("usersExist").GetBoolean());
        // Akla gelen varsayılan parolalarla giriş olmaz; web'den kullanıcı oluşturma oturumsuz yapılamaz.
        foreach (var (u, p) in new[] { ("admin", "admin"), ("admin", "password"), ("yonetici", "yonetici"), ("root", "") })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await b.Post("/api/v1/auth/login", new { userName = u, password = p })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await b.Post("/api/v1/users", new { userName = "saldirgan", role = "admin", password = "Uzun-Parola-12345" })).StatusCode);
        Assert.Equal(0, await _store.CountUsersAsync(CancellationToken.None));

        // Kaynakta / pakette sabit parola yok: sunucu kodunda "admin" ile başlayan kullanıcı oluşturan ya da parola sabiti yoktur.
        foreach (var f in Directory.EnumerateFiles(ServerDir, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            string text = File.ReadAllText(f);
            Assert.DoesNotMatch(@"CreateAdminFromConsoleAsync\(\s*""", text);
        }
    }

    [Fact]
    public async Task Giris_cerez_guvenli_oturum_cikis_ve_islem_kaydi()
    {
        await CreateAdminAsync();
        await using var app = await StartAsync();
        var b = new Browser(app.GetTestClient());

        var bad = await b.Post("/api/v1/auth/login", new { userName = "yonetici", password = "yanlis-parola-1234" });
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
        string badText = await bad.Content.ReadAsStringAsync();
        var unknown = await b.Post("/api/v1/auth/login", new { userName = "olmayan", password = "yanlis-parola-1234" });
        // Var olan / olmayan kullanıcı için aynı genel metin.
        Assert.Equal(badText, await unknown.Content.ReadAsStringAsync());

        var ok = await b.Post("/api/v1/auth/login", new { userName = "YONETICI", password = AdminPassword });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        string setCookie = ok.Headers.GetValues("Set-Cookie").Single();
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", setCookie, StringComparison.OrdinalIgnoreCase);
        // Çerezdeki belirteç veritabanında açık değil, özet olarak saklanır.
        string token = b.Cookie!.Split('=', 2)[1];
        Assert.DoesNotContain(_store.Sessions, s => s.TokenHash == token);
        Assert.Contains(_store.Sessions, s => s.TokenHash == Tokens.Sha256(token));

        var me = await b.GetJson("/api/v1/auth/me");
        Assert.Equal("yonetici", me.GetProperty("userName").GetString());
        Assert.Equal("admin", me.GetProperty("role").GetString());
        Assert.False(me.TryGetProperty("passwordHash", out _));

        await b.Json(await b.Post("/api/v1/auth/logout"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await b.Get("/api/v1/auth/me")).StatusCode);

        var actions = _store.AuditEntries.Select(a => a.Action).ToList();
        Assert.Contains("yonetici-olusturuldu", actions);
        Assert.Equal(2, actions.Count(a => a == "giris-basarisiz"));
        Assert.Contains("giris", actions);
        Assert.Contains("cikis", actions);
        // Parola hiçbir işlem kaydına / günlüğe yazılmaz.
        Assert.DoesNotContain(_store.AuditEntries, a => a.Detail.Contains(AdminPassword, StringComparison.Ordinal) || a.Detail.Contains("yanlis-parola", StringComparison.Ordinal));
        await app.DisposeAsync();   // günlük dosyası kapanır
        string logs = string.Concat(Directory.GetFiles(_logDir).Select(File.ReadAllText));
        Assert.Contains("oturum açtı", logs);
        Assert.DoesNotContain(AdminPassword, logs);
        Assert.DoesNotContain("yanlis-parola", logs);
    }

    [Fact]
    public async Task Degistiren_istek_guvenlik_ust_bilgisi_ve_ayni_kaynak_ister()
    {
        await CreateAdminAsync();
        await using var app = await StartAsync();
        var b = new Browser(app.GetTestClient());
        // Üst bilgisiz giriş isteği (başka siteden form) reddedilir.
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Post("/api/v1/auth/login", new { userName = "yonetici", password = AdminPassword }, csrf: false)).StatusCode);
        await b.Login("yonetici", AdminPassword);
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Post("/api/v1/computers", new { name = "PC99" }, csrf: false)).StatusCode);

        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/computers") { Content = JsonContent.Create(new { name = "PC99" }) };
        req.Headers.Add(AdminEndpoints.CsrfHeader, "1");
        req.Headers.Add("Cookie", b.Cookie);
        req.Headers.Add("Origin", "http://kotu-site.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await app.GetTestClient().SendAsync(req)).StatusCode);
        Assert.DoesNotContain((await _store.ListComputersAsync(CancellationToken.None)), c => c.Name == "PC99");
    }

    [Fact]
    public async Task Hatali_parola_kilidi_ve_oturum_sureleri()
    {
        await CreateAdminAsync();
        await using var app = await StartAsync();
        var b = new Browser(app.GetTestClient());
        for (int i = 0; i < 5; i++) await b.Post("/api/v1/auth/login", new { userName = "yonetici", password = "hatali-parola-xyz" + i });
        // Kilitliyken doğru parola da kabul edilmez.
        Assert.Equal(HttpStatusCode.Unauthorized, (await b.Post("/api/v1/auth/login", new { userName = "yonetici", password = AdminPassword })).StatusCode);
        Assert.Contains(_store.AuditEntries, a => a.Detail.Contains("kilitlendi", StringComparison.Ordinal));
        _time.Advance(TimeSpan.FromMinutes(16));
        await b.Login("yonetici", AdminPassword);

        // Hareketsizlik: 60 dakika.
        _time.Advance(TimeSpan.FromMinutes(59));
        Assert.Equal(HttpStatusCode.OK, (await b.Get("/api/v1/auth/me")).StatusCode);
        _time.Advance(TimeSpan.FromMinutes(61));
        Assert.Equal(HttpStatusCode.Unauthorized, (await b.Get("/api/v1/auth/me")).StatusCode);

        // Mutlak süre: 12 saat (her 50 dakikada istek olsa da).
        await b.Login("yonetici", AdminPassword);
        for (int i = 0; i < 16; i++)
        {
            _time.Advance(TimeSpan.FromMinutes(50));
            if ((await b.Get("/api/v1/auth/me")).StatusCode != HttpStatusCode.OK)
            {
                Assert.True(i >= 14, $"Oturum erken kapandı ({i})");   // 15 × 50 dk = 750 dk > 12 saat
                return;
            }
        }
        Assert.Fail("Oturum 12 saatten uzun açık kaldı.");
    }

    [Fact]
    public async Task Yetki_izleyici_yalnizca_okur_parola_degisimi_zorunlu_son_yonetici_korunur()
    {
        var admin = await CreateAdminAsync();
        await using var app = await StartAsync();
        var a = new Browser(app.GetTestClient());
        await a.Login("yonetici", AdminPassword);
        var created = await a.Json(await a.Post("/api/v1/users", new { userName = "izleyici1", displayName = "Saha", role = "viewer", password = "Baslangic-Parola-1" }));
        long viewerId = created.GetProperty("id").GetInt64();
        Assert.True(created.GetProperty("mustChangePassword").GetBoolean());

        var v = new Browser(app.GetTestClient());
        await v.Login("izleyici1", "Baslangic-Parola-1");
        // Parola değişmeden veri yok.
        Assert.Equal(HttpStatusCode.Forbidden, (await v.Get("/api/v1/computers")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await v.Post("/api/v1/auth/password", new { currentPassword = "Baslangic-Parola-1", newPassword = "kisa" })).StatusCode);
        await v.Json(await v.Post("/api/v1/auth/password", new { currentPassword = "Baslangic-Parola-1", newPassword = "Yeni-Izleyici-Parola-2" }));
        Assert.Equal(HttpStatusCode.OK, (await v.Get("/api/v1/computers")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await v.Get("/api/v1/dashboard")).StatusCode);
        // İzleyici değiştiremez, kullanıcı / işlem kaydı / ayar göremez.
        Assert.Equal(HttpStatusCode.Forbidden, (await v.Post("/api/v1/computers", new { name = "PC77" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.Get("/api/v1/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.Get("/api/v1/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.Get("/api/v1/api-keys")).StatusCode);

        // Son etkin yönetici kendini düşüremez / devre dışı bırakamaz.
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Put($"/api/v1/users/{admin.Id}", new { displayName = "Y", role = "viewer", enabled = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Put($"/api/v1/users/{admin.Id}", new { displayName = "Y", role = "admin", enabled = false })).StatusCode);
        // Devre dışı bırakılan kullanıcının oturumu hemen kapanır.
        await a.Json(await a.Put($"/api/v1/users/{viewerId}", new { displayName = "Saha", role = "viewer", enabled = false }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await v.Get("/api/v1/computers")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await v.Post("/api/v1/auth/login", new { userName = "izleyici1", password = "Yeni-Izleyici-Parola-2" })).StatusCode);

        // Parola sıfırlama: oturumlar kapanır, ilk girişte değişim zorunlu.
        await a.Json(await a.Put($"/api/v1/users/{viewerId}", new { displayName = "Saha", role = "viewer", enabled = true }));
        await a.Json(await a.Post($"/api/v1/users/{viewerId}/password", new { password = "Sifirlanan-Parola-3" }));
        await v.Login("izleyici1", "Sifirlanan-Parola-3");
        Assert.True((await v.GetJson("/api/v1/auth/me")).GetProperty("mustChangePassword").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await a.Post("/api/v1/users", new { userName = "IZLEYICI1", role = "viewer", password = "Baska-Parola-1234" })).StatusCode);
    }

    // ===================================================================== Dashboard

    [Fact]
    public async Task Dashboard_gercek_degerler_bagli_cihaz_sayisi_uydurulmaz()
    {
        await CreateAdminAsync();
        await using var app = await StartAsync();
        var b = new Browser(app.GetTestClient());
        Assert.Equal(HttpStatusCode.Unauthorized, (await b.Get("/api/v1/dashboard")).StatusCode);
        await b.Login("yonetici", AdminPassword);
        var d = await b.GetJson("/api/v1/dashboard");
        Assert.Equal(ServerVersion.Version, d.GetProperty("server").GetProperty("version").GetString());
        Assert.Equal("Çalışıyor", d.GetProperty("server").GetProperty("status").GetString());
        Assert.Equal(20, d.GetProperty("inventory").GetProperty("computersRegistered").GetInt32());
        Assert.Equal(20, d.GetProperty("inventory").GetProperty("readersRegistered").GetInt32());
        // Revizyon 70: bağlı bilgisayar sayısı gerçek heartbeat kayıtlarından (hiç eşleşme yok → 0); reader fiziksel bağlantısı doğrulanmıyor → null.
        Assert.Equal(0, d.GetProperty("connectedComputers").GetInt32());
        Assert.Equal(0, d.GetProperty("connectedReaders").GetInt32());   // Revizyon 71: yalnızca güncel bildirimden
        Assert.Contains("siyah bağlı değil", d.GetProperty("connectionNote").GetString());
        // Veritabanı yapılandırılmadı (test): bağlı gösterilmez.
        Assert.Equal("NotConfigured", d.GetProperty("database").GetProperty("state").GetString());
        // Disk her işletim sisteminde gerçekten ölçülür; Linux dışı işlemci / RAM "ölçülemedi".
        Assert.True(d.GetProperty("disk").GetProperty("available").GetBoolean());
        if (!OperatingSystem.IsLinux())
        {
            Assert.False(d.GetProperty("cpu").GetProperty("available").GetBoolean());
            Assert.Equal(JsonValueKind.Null, d.GetProperty("cpu").GetProperty("percent").ValueKind);
            Assert.False(d.GetProperty("memory").GetProperty("available").GetBoolean());
            Assert.Equal(JsonValueKind.Null, d.GetProperty("time").GetProperty("ntpSynchronized").ValueKind);
        }
    }

    [Fact]
    public async Task Sistem_olcumleri_proc_dosyalarindan()
    {
        const string stat1 = "cpu  100 0 100 800 0 0 0 0 0 0\ncpu0 1 2 3 4\n";
        const string stat2 = "cpu  150 0 150 900 0 0 0 0 0 0\n";
        int calls = 0;
        var m = new SystemMetrics(path => path switch
        {
            "/proc/stat" => calls++ == 0 ? stat1 : stat2,
            "/proc/meminfo" => "MemTotal:        8000000 kB\nMemFree:  100 kB\nMemAvailable:    6000000 kB\n",
            "/proc/uptime" => "3725.55 1000.00\n",
            _ => null,
        }, (_, _) => Task.CompletedTask);
        var cpu = await m.CpuAsync(CancellationToken.None);
        Assert.True(cpu.Available);
        Assert.Equal(50.0, cpu.Percent);                              // fark: toplam 200, boşta 100
        var mem = m.Memory();
        Assert.Equal(25.0, mem.Percent);
        Assert.Equal(8000000L * 1024, mem.TotalBytes);
        Assert.Equal(TimeSpan.FromSeconds(3725.55), m.SystemUptime());

        var none = new SystemMetrics(_ => null, (_, _) => Task.CompletedTask);
        Assert.False((await none.CpuAsync(CancellationToken.None)).Available);
        Assert.False(none.Memory().Available);
        Assert.Null(none.SystemUptime());
        Assert.Null(SystemMetrics.ParseMemInfo("MemTotal: 100 kB\n"));          // MemAvailable yoksa tahmin yok
        Assert.Null(SystemMetrics.ParseCpu("cpu  a b c d"));
        Assert.Null(SystemMetrics.CpuPercent((10, 5), (10, 5)));
    }

    // ===================================================================== envanter

    [Fact]
    public async Task Bilgisayar_ekle_duzenle_devre_disi_birak_sinirsiz_ve_islem_kaydi()
    {
        await CreateAdminAsync();
        await using var app = await StartAsync();
        var b = new Browser(app.GetTestClient());
        await b.Login("yonetici", AdminPassword);
        var list = await b.GetJson("/api/v1/computers");
        Assert.Equal(20, list.GetArrayLength());
        var pc01 = list.EnumerateArray().First(c => c.GetProperty("name").GetString() == "PC01");
        Assert.Equal("", pc01.GetProperty("address").GetString());                     // adres uydurulmadı
        Assert.Equal("unknown", pc01.GetProperty("state").GetString());
        Assert.Equal("Bilinmiyor", pc01.GetProperty("stateName").GetString());
        Assert.Equal(JsonValueKind.Null, pc01.GetProperty("lastSeenUtc").ValueKind);
        Assert.True(Guid.TryParse(pc01.GetProperty("deviceUid").GetString(), out _));

        // 20 ile sınırlı değil.
        var pc21 = await b.Json(await b.Post("/api/v1/computers", new { name = "PC21", address = "10.0.0.21", description = "Finish yedek" }));
        await b.Json(await b.Post("/api/v1/computers", new { name = "Saha-Dizustu", address = "saha-pc.yerel", description = "" }));
        Assert.Equal(22, (await b.GetJson("/api/v1/computers")).GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict, (await b.Post("/api/v1/computers", new { name = "pc21" })).StatusCode);
        foreach (var badAddress in new[] { "10.0.0", "300.1.1.1", "kötü adres", "a..b", "http://10.0.0.1" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await b.Post("/api/v1/computers", new { name = "X-" + badAddress.Length, address = badAddress })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post("/api/v1/computers", new { name = "  " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post("/api/v1/computers", new { name = new string('x', 65) })).StatusCode);

        long id = pc21.GetProperty("id").GetInt64();
        int version = pc21.GetProperty("rowVersion").GetInt32();
        var upd = await b.Json(await b.Put($"/api/v1/computers/{id}", new { name = "PC21", address = "10.0.0.22", description = "Finish yedek", rowVersion = version }));
        // Eski sürümle kaydetme (başka kullanıcı değiştirdi) reddedilir; veri ezilmez.
        Assert.Equal(HttpStatusCode.Conflict, (await b.Put($"/api/v1/computers/{id}", new { name = "PC21", address = "10.0.0.99", description = "", rowVersion = version })).StatusCode);
        var dis = await b.Json(await b.Post($"/api/v1/computers/{id}/enabled", new { enabled = false, rowVersion = upd.GetProperty("rowVersion").GetInt32() }));
        Assert.False(dis.GetProperty("enabled").GetBoolean());
        var after = (await b.GetJson("/api/v1/computers")).EnumerateArray().Single(c => c.GetProperty("id").GetInt64() == id);
        Assert.Equal("10.0.0.22", after.GetProperty("address").GetString());
        Assert.False(after.GetProperty("enabled").GetBoolean());                        // silinmedi, devre dışı

        var audit = _store.AuditEntries.Where(a => a.Target == "PC21").ToList();
        Assert.Contains(audit, a => a.Action == "bilgisayar-eklendi");
        Assert.Contains(audit, a => a.Action == "bilgisayar-guncellendi" && a.Detail.Contains("10.0.0.21 → 10.0.0.22", StringComparison.Ordinal));
        Assert.Contains(audit, a => a.Action == "bilgisayar-devre-disi");
        Assert.All(audit, a => Assert.Equal("yonetici", a.UserName));
    }

    [Theory]
    [InlineData("10.0.0.101", true)]
    [InlineData("192.168.1.5", true)]
    [InlineData("fe80::1", true)]
    [InlineData("", true)]
    [InlineData("10.0.0", false)]
    [InlineData("10", false)]
    [InlineData("10.0.0.256", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("reader.yerel", false)]
    public async Task Reader_ip_dogrulamasi(string ip, bool valid)
    {
        await CreateAdminAsync();
        await using var app = await StartAsync();
        var b = new Browser(app.GetTestClient());
        await b.Login("yonetici", AdminPassword);
        var res = await b.Post("/api/v1/readers", new { name = "RD-test", ip, tcpPort = 10000, connectionMethod = "direct_ethernet" });
        Assert.Equal(valid ? HttpStatusCode.OK : HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Reader_atama_yontem_port_cakisma_ve_devre_disi_bilgisayar()
    {
        await CreateAdminAsync();
        await using var app = await StartAsync();
        var b = new Browser(app.GetTestClient());
        await b.Login("yonetici", AdminPassword);
        var computers = await b.GetJson("/api/v1/computers");
        long pc03 = computers.EnumerateArray().First(c => c.GetProperty("name").GetString() == "PC03").GetProperty("id").GetInt64();
        var readers = await b.GetJson("/api/v1/readers");
        Assert.Equal(20, readers.GetArrayLength());
        var r01 = readers.EnumerateArray().First(r => r.GetProperty("name").GetString() == "Reader01");
        Assert.Equal("", r01.GetProperty("ip").GetString());
        Assert.Equal(JsonValueKind.Null, r01.GetProperty("tcpPort").ValueKind);
        Assert.Equal("unset", r01.GetProperty("connectionMethod").GetString());
        Assert.Equal("black", r01.GetProperty("status").GetProperty("color").GetString());   // Revizyon 71: bildirim yok → siyah
        Assert.False(r01.GetProperty("status").GetProperty("current").GetBoolean());

        var methods = await b.GetJson("/api/v1/readers/methods");
        Assert.Equal(["unset", "direct_ethernet", "field_computer", "sim_vpn"], methods.EnumerateArray().Select(m => m.GetProperty("code").GetString()));

        // Bir bilgisayara birden çok reader.
        long r01Id = r01.GetProperty("id").GetInt64();
        await b.Json(await b.Put($"/api/v1/readers/{r01Id}", new { name = "Reader01", ip = "10.0.3.11", tcpPort = 10000, computerId = pc03, connectionMethod = "field_computer", description = "", rowVersion = 1 }));
        var r02 = readers.EnumerateArray().First(r => r.GetProperty("name").GetString() == "Reader02");
        await b.Json(await b.Put($"/api/v1/readers/{r02.GetProperty("id").GetInt64()}", new { name = "Reader02", ip = "10.0.3.12", tcpPort = 10000, computerId = pc03, connectionMethod = "field_computer", description = "", rowVersion = 1 }));
        var pc = (await b.GetJson("/api/v1/computers")).EnumerateArray().Single(c => c.GetProperty("id").GetInt64() == pc03);
        Assert.Equal(["Reader01", "Reader02"], pc.GetProperty("readers").EnumerateArray().Select(r => r.GetProperty("name").GetString()));

        // Saha bilgisayarı yönteminde bilgisayar zorunlu; port aralığı; aynı IP:port ikinci etkin reader'da reddedilir.
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post("/api/v1/readers", new { name = "RD-x", connectionMethod = "field_computer" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post("/api/v1/readers", new { name = "RD-y", tcpPort = 70000 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post("/api/v1/readers", new { name = "RD-z", connectionMethod = "baska" })).StatusCode);
        // Revizyon 60: çakışma yalnızca AYNI bilgisayarda; başka bilgisayardaki (ya da bilgisayarsız) reader aynı yerel IP:port'u kullanabilir.
        var clash = await b.Post("/api/v1/readers", new { name = "RD-c", ip = "10.0.3.11", tcpPort = 10000, computerId = pc03, connectionMethod = "field_computer" });
        Assert.Equal(HttpStatusCode.BadRequest, clash.StatusCode);
        Assert.Contains("Reader01", await clash.Content.ReadAsStringAsync());
        await b.Json(await b.Post("/api/v1/readers", new { name = "RD-baska-ag", ip = "10.0.3.11", tcpPort = 10000, connectionMethod = "sim_vpn" }));
        // Gerçek IP girilmeden kayıt (boş) ve SIM / VPN yöntemi kayıt olarak kabul edilir.
        await b.Json(await b.Post("/api/v1/readers", new { name = "Reader21", connectionMethod = "sim_vpn", description = "SIM router hazırlığı" }));

        // Devre dışı bilgisayara yeni reader atanamaz; mevcut bağ korunur.
        await b.Json(await b.Post($"/api/v1/computers/{pc03}/enabled", new { enabled = false, rowVersion = pc.GetProperty("rowVersion").GetInt32() }));
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post("/api/v1/readers", new { name = "RD-d", computerId = pc03, connectionMethod = "field_computer" })).StatusCode);
        var kept = (await b.GetJson("/api/v1/readers")).EnumerateArray().Single(r => r.GetProperty("id").GetInt64() == r01Id);
        Assert.Equal(pc03, kept.GetProperty("computerId").GetInt64());
        Assert.False(kept.GetProperty("computerEnabled").GetBoolean());
        Assert.Contains(_store.AuditEntries, a => a.Action == "reader-guncellendi" && a.Detail.Contains("Bilgisayar: — → PC03", StringComparison.Ordinal));
    }

    // ===================================================================== YBT entegrasyonu hazırlığı

    [Fact]
    public async Task Envanter_anlik_goruntusu_oturum_ya_da_anahtarla_ozet_ve_etag()
    {
        await CreateAdminAsync();
        await using var app = await StartAsync();
        var b = new Browser(app.GetTestClient());
        Assert.Equal(HttpStatusCode.Unauthorized, (await b.Get("/api/v1/inventory/snapshot")).StatusCode);
        await b.Login("yonetici", AdminPassword);
        var snap = await b.GetJson("/api/v1/inventory/snapshot");
        Assert.Equal(1, snap.GetProperty("schema").GetInt32());
        Assert.Equal(20, snap.GetProperty("computers").GetArrayLength());
        Assert.Equal(20, snap.GetProperty("readers").GetArrayLength());
        string hash = snap.GetProperty("contentSha256").GetString()!;
        Assert.Equal(64, hash.Length);
        // Bağlantı durumu anlık görüntüde yok (envanter değil, çalışma anı bilgisi).
        Assert.False(snap.GetProperty("readers")[0].TryGetProperty("state", out _));
        string etag = b.Last!.Headers.ETag!.Tag;

        var created = await b.Json(await b.Post("/api/v1/api-keys", new { name = "Ana makine YBT" }));
        string secret = created.GetProperty("secret").GetString()!;
        Assert.StartsWith(ApiKeyService.KeyPrefix, secret);
        // Anahtar açık saklanmaz; listede yalnızca önek.
        Assert.DoesNotContain(_store.Keys, k => k.KeyHash == secret || k.KeyHash.Contains(secret[4..], StringComparison.Ordinal));
        Assert.DoesNotContain(secret, (await (await b.Get("/api/v1/api-keys")).Content.ReadAsStringAsync()));
        Assert.DoesNotContain(_store.AuditEntries, a => a.Detail.Contains(secret, StringComparison.Ordinal));

        var anon = new Browser(app.GetTestClient());
        var withKey = await anon.Json(await anon.Get("/api/v1/inventory/snapshot", bearer: secret));
        Assert.Equal(hash, withKey.GetProperty("contentSha256").GetString());
        // Anahtar yalnızca envanter okur: Web Admin uç noktalarına giremez.
        Assert.Equal(HttpStatusCode.Forbidden, (await anon.Get("/api/v1/computers", bearer: secret)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anon.Get("/api/v1/dashboard", bearer: secret)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.Get("/api/v1/inventory/snapshot", bearer: secret + "x")).StatusCode);

        // Değişmeyen envanter → 304; değişince özet değişir.
        var cond = new HttpRequestMessage(HttpMethod.Get, "/api/v1/inventory/snapshot");
        cond.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", secret);
        cond.Headers.IfNoneMatch.Add(new System.Net.Http.Headers.EntityTagHeaderValue(etag));
        Assert.Equal(HttpStatusCode.NotModified, (await app.GetTestClient().SendAsync(cond)).StatusCode);
        await b.Json(await b.Post("/api/v1/computers", new { name = "PC22", address = "10.0.0.22" }));
        var snap2 = await anon.Json(await anon.Get("/api/v1/inventory/snapshot", bearer: secret));
        Assert.NotEqual(hash, snap2.GetProperty("contentSha256").GetString());
        Assert.True(snap2.GetProperty("revision").GetInt64() > snap.GetProperty("revision").GetInt64());

        // İptal edilen anahtar çalışmaz.
        long keyId = created.GetProperty("key").GetProperty("id").GetInt64();
        await b.Json(await b.Post($"/api/v1/api-keys/{keyId}/revoke"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.Get("/api/v1/inventory/snapshot", bearer: secret)).StatusCode);
        Assert.Contains(_store.AuditEntries, a => a.Action == "anahtar-iptal");
    }

    [Fact]
    public async Task Veritabani_kesikse_giris_ve_veri_503_saglik_calisir()
    {
        await CreateAdminAsync();
        await using var app = await StartAsync();
        var b = new Browser(app.GetTestClient());
        await b.Login("yonetici", AdminPassword);
        _store.Unavailable = true;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await b.Get("/api/v1/computers")).StatusCode);
        var status = await b.GetJson("/api/v1/auth/status");
        Assert.False(status.GetProperty("databaseReady").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await b.Get("/health/live")).StatusCode);
        _store.Unavailable = false;
        Assert.Equal(HttpStatusCode.OK, (await b.Get("/api/v1/computers")).StatusCode);
    }

    // ===================================================================== gömülü sayfalar

    [Fact]
    public async Task Web_admin_sayfalari_gomulu_guvenlik_basliklari_ve_ybt_simgesi()
    {
        await using var app = await StartAsync();
        var http = app.GetTestClient();
        var index = await http.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, index.StatusCode);
        string html = await index.Content.ReadAsStringAsync();
        Assert.Contains("<html lang=\"tr\">", html);
        Assert.Contains("/ybt-simge.png", html);
        string csp = index.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("script-src 'self'", csp);
        Assert.Contains("frame-ancestors 'none'", csp);
        Assert.Equal("DENY", index.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/giris.html")).StatusCode);

        // Simge kullanıcının YBT görselidir (kopya değil, birebir aynı bayt).
        byte[] png = await http.GetByteArrayAsync("/ybt-simge.png");
        Assert.Equal(File.ReadAllBytes(Path.Combine(RepoRoot(), "src", "Timing.Desktop", "Assets", "ybt-simge-256.png")), png);
        byte[] ico = await http.GetByteArrayAsync("/favicon.ico");
        Assert.Equal(File.ReadAllBytes(Path.Combine(RepoRoot(), "src", "Timing.Desktop", "Assets", "YBT.ico")), ico);
        Assert.False(File.Exists(Path.Combine(ServerDir, "wwwroot", "ybt-simge.png")));

        // Satır içi betik / stil yok (CSP); sunucudan gelen metin HTML olarak yazılmaz.
        foreach (var name in new[] { "index.html", "giris.html" })
        {
            string page = File.ReadAllText(Path.Combine(ServerDir, "wwwroot", name));
            Assert.DoesNotMatch(@"<script>(?!</script>)", page);
            Assert.DoesNotContain("style=", page);
            Assert.DoesNotMatch(@"\son[a-z]+\s*=", page);
        }
        foreach (var name in new[] { "app.js", "giris.js" })
        {
            string js = File.ReadAllText(Path.Combine(ServerDir, "wwwroot", name));
            Assert.DoesNotContain("innerHTML", js);
            Assert.DoesNotContain("outerHTML", js);
            Assert.DoesNotContain("insertAdjacentHTML", js);
            Assert.DoesNotContain("eval(", js);
            Assert.DoesNotContain("localStorage", js);   // oturum belirteci tarayıcı betiğinde tutulmaz (HttpOnly çerez)
        }
    }

    [Fact]
    public void Menu_dokuz_bolum_gelistirilmeyenler_pasif()
    {
        string js = File.ReadAllText(Path.Combine(ServerDir, "wwwroot", "app.js"));
        var items = System.Text.RegularExpressions.Regex.Matches(js, @"\{ id: '(\w+)', label: ""?'?([^,]+?)'?""?, ready: (true|false)")
            .Select(m => (Id: m.Groups[1].Value, Label: m.Groups[2].Value.Trim('\'', '"'), Ready: m.Groups[3].Value == "true")).ToList();
        Assert.Equal(["Dashboard", "Bilgisayarlar", "Reader'lar", "Yarışlar", "Canlı Veriler", "Uzaktan Yönetim", "Kullanıcılar", "Log Kayıtları", "Ayarlar"], items.Select(i => i.Label));
        // Revizyon 96: Canlı Veriler (1. aşama) ve Uzaktan Yönetim (2. aşama) geliştirildi; pasif bölüm kalmadı.
        Assert.DoesNotContain(items, i => !i.Ready);
        // Uzaktan Yönetim ekranının uç noktaları sunucuda var (çalışmayan düğme bırakılmaz).
        string endpoints = File.ReadAllText(Path.Combine(ServerDir, "Admin", "RemoteEndpoints.cs"));
        foreach (var path in new[] { "/remote/computers", "/remote/commands", "/remote/commands/check" }) Assert.Contains($"\"{path}", endpoints);
    }

    // ===================================================================== sunucu konsolu

    [Fact]
    public async Task Konsol_ilk_yonetici_parola_iki_kez_gizli_eslesmezse_olusmaz()
    {
        var output = new StringWriter();
        IAdminStore Factory(IConfiguration _) => _store;

        var answers = new Queue<string?>(["Konsol-Parola-1234", "Farkli-Parola-1234"]);
        Assert.Equal(1, await AdminCli.RunAsync([AdminCli.CreateAdmin, "ilkyonetici"], Factory, _ => answers.Dequeue(), output, FastHasher));
        Assert.Equal(0, await _store.CountUsersAsync(CancellationToken.None));

        answers = new Queue<string?>(["kisa"]);
        Assert.Equal(1, await AdminCli.RunAsync([AdminCli.CreateAdmin, "ilkyonetici"], Factory, _ => answers.Dequeue(), output, FastHasher));
        Assert.Equal(1, await AdminCli.RunAsync([AdminCli.CreateAdmin, "ilkyonetici"], Factory, _ => null, output, FastHasher));   // terminal yok
        Assert.Equal(2, await AdminCli.RunAsync([AdminCli.CreateAdmin], Factory, _ => "x", output, FastHasher));
        Assert.Equal(2, await AdminCli.RunAsync([AdminCli.CreateAdmin, "kötü ad"], Factory, _ => "x", output, FastHasher));

        answers = new Queue<string?>(["Konsol-Parola-1234", "Konsol-Parola-1234"]);
        Assert.Equal(0, await AdminCli.RunAsync([AdminCli.CreateAdmin, "ilkyonetici"], Factory, _ => answers.Dequeue(), output, FastHasher));
        var user = await _store.FindUserAsync("ilkyonetici", CancellationToken.None);
        Assert.Equal(UserRole.Admin, user!.Role);
        Assert.True(PasswordHasher.Verify("Konsol-Parola-1234", user.PasswordHash));
        Assert.DoesNotContain("Konsol-Parola-1234", output.ToString());
        Assert.Contains(_store.AuditEntries, a => a.Action == "yonetici-olusturuldu" && a.UserName == "sunucu-konsolu");

        // Aynı ad ikinci kez oluşturulmaz; parola sıfırlama kilidi kaldırır ve hesabı etkinleştirir.
        answers = new Queue<string?>(["Konsol-Parola-1234", "Konsol-Parola-1234"]);
        Assert.Equal(1, await AdminCli.RunAsync([AdminCli.CreateAdmin, "ilkyonetici"], Factory, _ => answers.Dequeue(), output, FastHasher));
        await _store.UpdateUserAsync(user with { Enabled = false, LockedUntilUtc = DateTime.UtcNow.AddHours(1), FailedLogins = 3 }, null, CancellationToken.None);
        answers = new Queue<string?>(["Sifirlanmis-Parola-99", "Sifirlanmis-Parola-99"]);
        Assert.Equal(0, await AdminCli.RunAsync([AdminCli.ResetPassword, "ilkyonetici"], Factory, _ => answers.Dequeue(), output, FastHasher));
        user = await _store.FindUserAsync("ilkyonetici", CancellationToken.None);
        Assert.True(user!.Enabled);
        Assert.Null(user.LockedUntilUtc);
        Assert.True(PasswordHasher.Verify("Sifirlanmis-Parola-99", user.PasswordHash));
    }

    [Fact]
    public void Ortam_dosyasi_systemd_bicimi_okunur()
    {
        var values = AdminCli.ReadEnvironmentFile(
        [
            "# yorum",
            "",
            "ASPNETCORE_URLS=http://127.0.0.1:5080",
            "ConnectionStrings__Ybt=Host=localhost;Port=5432;Database=ybt;Username=ybt_app",
            "TIRNAKLI=\"a b\"",
            "bozuk satir",
        ]).ToDictionary(v => v.Key, v => v.Value);
        Assert.Equal("Host=localhost;Port=5432;Database=ybt;Username=ybt_app", values["ConnectionStrings__Ybt"]);
        Assert.Equal("a b", values["TIRNAKLI"]);
        Assert.Equal(3, values.Count);
    }

    // ===================================================================== kurulum / güncelleme betikleri

    [Fact]
    public void Guncelleme_betigi_yedek_geri_donus_ve_yapilandirmayi_korur()
    {
        string deploy = Path.Combine(ServerDir, "deploy");
        string update = File.ReadAllText(Path.Combine(deploy, "guncelle.sh"));
        Assert.Contains("pg_dump -Fc", update);                                  // veritabanı yedeği (salt okunur)
        Assert.Contains("rollback()", update);                                   // otomatik geri dönüş
        Assert.Contains("/health/ready", update);
        Assert.Contains("PREV=\"$APP.onceki\"", update);
        // Parola ve ortam dosyası yazılmaz (yalnızca varlığı denetlenir).
        Assert.DoesNotMatch(@">\s*""?\$ETC/(db-password|ybt-server\.env)", update);
        Assert.DoesNotMatch(@"install[^\n]*\$ETC/(db-password|ybt-server\.env)", update);
        Assert.DoesNotContain("dropdb", update);
        Assert.DoesNotContain("DROP ", update);

        string kur = File.ReadAllText(Path.Combine(deploy, "kur.sh"));
        Assert.Contains("exec bash \"$PKG/deploy/guncelle.sh\"", kur);           // mevcut kurulumda güvenli güncelleme
        string admin = File.ReadAllText(Path.Combine(deploy, "yonetici-olustur.sh"));
        Assert.Contains("--ortam-dosyasi \"$ETC/ybt-server.env\" --parola-dosyasi \"$ETC/db-password\"", admin);
        Assert.Contains("[ ! -t 0 ]", admin);                                    // parola yalnızca terminalden
        string unit = File.ReadAllText(Path.Combine(deploy, "ybt-server.service"));
        Assert.Contains("LoadCredential=ybt-db-password:/etc/ybt-server/db-password", unit);

        foreach (var file in Directory.GetFiles(deploy, "*.sh").Concat(Directory.GetFiles(deploy, "*.service")).Concat(Directory.GetFiles(deploy, "*.example")))
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("\r\n", text);
            // Nginx / güvenlik duvarı / VPN / PostgreSQL ayarları değiştirilmez.
            foreach (var cmd in new[] { "ufw ", "iptables", "nft ", "nginx", "wg-quick", "openvpn", "pg_hba", "postgresql.conf", "ALTER SYSTEM" })
            {
                Assert.False(text.Contains(cmd, StringComparison.OrdinalIgnoreCase) && !IsCommentOnly(text, cmd), $"{Path.GetFileName(file)}: {cmd}");
            }
        }
        string gitattributes = File.ReadAllText(Path.Combine(RepoRoot(), ".gitattributes"));
        Assert.Contains("*.sh text eol=lf", gitattributes);
    }

    /// <summary>İfade yalnızca yorum satırlarında mı geçiyor ("Nginx ... DEGISTIRILMEZ" açıklaması gibi).</summary>
    private static bool IsCommentOnly(string text, string word) =>
        text.Split('\n').Where(l => l.Contains(word, StringComparison.OrdinalIgnoreCase)).All(l => l.TrimStart().StartsWith('#') || l.Contains("echo", StringComparison.Ordinal));

    [Fact]
    public void Kurulum_betikleri_bash_sozdizimi()
    {
        string? bash = new[] { @"C:\Program Files\Git\bin\bash.exe", "/bin/bash", "/usr/bin/bash" }.FirstOrDefault(File.Exists);
        if (bash is null) return;   // bash yoksa denetlenmez (raporda belirtilir)
        foreach (var file in Directory.GetFiles(Path.Combine(ServerDir, "deploy"), "*.sh"))
        {
            var psi = new System.Diagnostics.ProcessStartInfo(bash) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
            psi.ArgumentList.Add("-n");
            psi.ArgumentList.Add(file);
            using var p = System.Diagnostics.Process.Start(psi)!;
            string err = p.StandardError.ReadToEnd();
            p.WaitForExit(30_000);
            Assert.True(p.ExitCode == 0, $"{Path.GetFileName(file)}: {err}");
        }
    }

    // ===================================================================== gerçek PostgreSQL (isteğe bağlı)

    [Fact]
    public async Task Gercek_postgresql_migration_ve_envanter_senaryosu_ortam_degiskeni_varsa()
    {
        // YBT_SERVER_TEST_DB = AYRI test veritabanının parolalı yerel bağlantı metni. Yoksa denetlenmez.
        if (Environment.GetEnvironmentVariable("YBT_SERVER_TEST_DB") is not { Length: > 0 } cs) return;
        var settings = DatabaseSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Ybt"] = cs }).Build(), _ => null);
        await using var pg = new PostgresAdminStore(settings, Microsoft.Extensions.Logging.Abstractions.NullLogger<PostgresAdminStore>.Instance);
        var schema = await pg.EnsureSchemaAsync(CancellationToken.None);
        Assert.True(schema.Usable, schema.Message);
        Assert.True((await pg.ListComputersAsync(CancellationToken.None)).Count >= 20);
        // İkinci çalıştırma yeni migration uygulamaz (aynı checksum).
        await using (var again = new PostgresAdminStore(settings, Microsoft.Extensions.Logging.Abstractions.NullLogger<PostgresAdminStore>.Instance))
        {
            Assert.Equal(SchemaState.Current, (await again.EnsureSchemaAsync(CancellationToken.None)).State);
        }
        string suffix = Guid.NewGuid().ToString("N")[..8];
        var auth = new AuthService(pg, FastHasher, TimeProvider.System, new AuthOptions(), Microsoft.Extensions.Logging.Abstractions.NullLogger<AuthService>.Instance);
        var admin = await auth.CreateAdminFromConsoleAsync("pgtest" + suffix, AdminPassword, CancellationToken.None);
        var actor = new Actor(admin.UserName, admin.Id, UserRole.Admin, "127.0.0.1");
        var inv = new InventoryService(pg, TimeProvider.System);
        long rev = await pg.GetInventoryRevisionAsync(CancellationToken.None);
        var pc = await inv.CreateComputerAsync(actor, new ComputerInput("PGPC-" + suffix, "10.9.9.9", ""), CancellationToken.None);
        await Assert.ThrowsAsync<StoreDuplicateException>(() => inv.CreateComputerAsync(actor, new ComputerInput("pgpc-" + suffix, "", ""), CancellationToken.None));
        var rd = await inv.CreateReaderAsync(actor, new ReaderInput("PGRD-" + suffix, "10.9.9.10", 10000, pc.Id, ConnectionMethod.FieldComputer, ""), CancellationToken.None);
        var moved = await inv.UpdateReaderAsync(actor, rd.Id, new ReaderInput("PGRD-" + suffix, "10.9.9.11", null, null, ConnectionMethod.SimVpn, "x"), rd.RowVersion, CancellationToken.None);
        Assert.Null(moved.TcpPort);
        await Assert.ThrowsAsync<StoreConflictException>(() => inv.UpdateReaderAsync(actor, rd.Id, new ReaderInput("PGRD-" + suffix, "", null, null, ConnectionMethod.Unset, ""), rd.RowVersion, CancellationToken.None));
        Assert.True(await pg.GetInventoryRevisionAsync(CancellationToken.None) >= rev + 3);
        var log = await pg.ListAuditAsync(50, "PGRD-" + suffix, CancellationToken.None);
        Assert.Contains(log, a => a.Action == "reader-guncellendi");
        var login = await auth.LoginAsync(admin.UserName, AdminPassword, "127.0.0.1", "test", CancellationToken.None);
        Assert.True(login.Success);
        Assert.NotNull(await auth.ValidateAsync(login.Token, CancellationToken.None));
    }
}
