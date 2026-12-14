using System.Net;
using System.Text;
using System.Text.Json;
using Timing.App;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 87: YBT.exe merkezi sunucu kimliği tek kaynaktan (<see cref="CentralCredentials"/>) ve tek seferlik yönetim eşleştirmesi
/// (<see cref="CentralManagementPairing"/>). Eski elle girilmiş anahtarlar eşleştirme sunucuda doğrulanmadan KALDIRILMAZ.
/// </summary>
public sealed class Revizyon87MerkeziYetkiTests
{
    private const string Url = "http://127.0.0.1:8089";
    private const string Install = "3F2504E0-4F89-11D3-9A0C-0305E82C3301";
    private const string Password = "Yonetici-Parola-87!";
    private const string NewKey = "ybt_yeni-yonetim-kimligi-0123456789abcdef";

    private sealed class Server(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(string Method, string Path, string Key, string Body, bool Csrf)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Seen.Add((request.Method.Method, request.RequestUri!.AbsolutePath, request.Headers.Authorization?.Parameter ?? "", body, request.Headers.Contains("X-YBT-Istek")));
            return respond(request, body);
        }
    }

    private sealed class Pass(HttpMessageHandler inner) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _invoker = new(inner, disposeHandler: false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => _invoker.SendAsync(request, ct);
    }

    private static HttpResponseMessage Json(HttpStatusCode code, object value) =>
        new(code) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };

    private static readonly string Snapshot = JsonSerializer.Serialize(new { schema = 1, revision = 1, generatedUtc = DateTime.UtcNow, contentSha256 = "", computers = Array.Empty<object>(), readers = Array.Empty<object>() });

    /// <summary>Sunucu: doğru parolada <see cref="NewKey"/>; /me kapsamları <paramref name="scopes"/>; envanter yalnızca yeni kimlikle.</summary>
    private static Server Backend(string[]? scopes = null, HttpStatusCode pair = HttpStatusCode.OK) => new((req, body) => req.RequestUri!.AbsolutePath switch
    {
        "/api/v1/management/pair" when pair != HttpStatusCode.OK => Json(pair, new { error = "Kullanıcı adı veya parola hatalı ya da hesap geçici olarak kilitli." }),
        "/api/v1/management/pair" when body.Contains(Password, StringComparison.Ordinal) => Json(HttpStatusCode.OK, new { secret = NewKey, name = "YBT Yönetim — ANA [kurulum 3f2504e04f89]", prefix = NewKey[..12], scope = "x", replaced = 0 }),
        "/api/v1/management/pair" => Json(HttpStatusCode.Unauthorized, new { error = "Kullanıcı adı veya parola hatalı ya da hesap geçici olarak kilitli." }),
        "/api/v1/management/me" when req.Headers.Authorization?.Parameter == NewKey => Json(HttpStatusCode.OK, new { name = "x", scopes = scopes ?? ["inventory:read", "races:write", "races:publish"] }),
        "/api/v1/inventory/snapshot" when req.Headers.Authorization?.Parameter == NewKey => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Snapshot, Encoding.UTF8, "application/json") },
        _ => new HttpResponseMessage(HttpStatusCode.Unauthorized),
    });

    private static CentralInventorySync Sync(TempDir dir, HttpMessageHandler handler, bool legacy = true)
    {
        var sync = new CentralInventorySync(dir.Path, null, () => new Pass(handler));
        if (legacy)
        {
            sync.Secrets.Save(Url, "eski-envanter");
            sync.Secrets.Save(CentralRaceClient.SendKeySlot(Url), "eski-gonderme");
        }
        return sync;
    }

    [Fact]
    public void Kimlik_onceligi_yonetim_sonra_eski_anahtarlar()
    {
        using var dir = new TempDir();
        var s = new CentralSecretStore(Path.Combine(dir.Path, CentralSecretStore.FileName));
        Assert.Equal(CentralAuthKind.None, CentralCredentials.KindOf(s, Url));
        Assert.Null(CentralCredentials.InventoryKey(s, Url, out _));
        Assert.False(CentralCredentials.HasPublish(s, Url));

        s.Save(Url, "eski-envanter");
        Assert.Equal(CentralAuthKind.Legacy, CentralCredentials.KindOf(s, Url));
        Assert.Equal("eski-envanter", CentralCredentials.InventoryKey(s, Url, out _));
        Assert.Equal("eski-envanter", CentralCredentials.RaceKey(s, Url, out _));   // Revizyon 71 aktarma yolu eskisi gibi
        Assert.Null(CentralCredentials.PublishKey(s, Url, out _));                   // envanter anahtarı yarış YAYIMLAYAMAZ (Revizyon 73 kuralı)
        s.Save(CentralRaceClient.SendKeySlot(Url), "eski-gonderme");
        Assert.Equal("eski-gonderme", CentralCredentials.PublishKey(s, Url, out _));
        Assert.Equal("eski-gonderme", CentralCredentials.RaceKey(s, Url, out _));

        s.Save(CentralCredentials.ManagementSlot(Url), NewKey);
        Assert.Equal(CentralAuthKind.Paired, CentralCredentials.KindOf(s, Url));
        Assert.Equal(NewKey, CentralCredentials.InventoryKey(s, Url, out _));
        Assert.Equal(NewKey, CentralCredentials.PublishKey(s, Url, out _));
        Assert.Equal(NewKey, CentralCredentials.RaceKey(s, Url, out _));
        Assert.DoesNotContain(NewKey, File.ReadAllText(s.Path), StringComparison.Ordinal);   // DPAPI
    }

    [Theory]
    [InlineData("https://ybt.ornek.example", true)]
    [InlineData("http://127.0.0.1:8088", true)]
    [InlineData("http://localhost:8088", true)]
    [InlineData("http://192.168.1.20:8088", true)]
    [InlineData("http://10.0.0.5", true)]
    [InlineData("http://172.20.1.1", true)]
    [InlineData("http://172.32.0.1", false)]
    [InlineData("http://8.8.8.8", false)]
    [InlineData("http://ybt.ornek.example", false)]
    public void Uzak_sunucuda_parola_yalnizca_https_ile(string url, bool allowed) =>
        Assert.Equal(allowed, CentralCredentials.TransportProblem(new Uri(url)) is null);

    [Fact]
    public async Task Eslestirme_dogrulaninca_eski_anahtarlar_kaldirilir_parola_saklanmaz()
    {
        using var dir = new TempDir();
        var server = Backend();
        var sync = Sync(dir, server);
        var r = await CentralManagementPairing.PairAsync(sync, Url, "yonetici", Password, Install, "ANA", null);
        Assert.True(r.Ok, r.Message);
        Assert.True(r.LegacyRemoved);
        Assert.Equal(CentralAuthKind.Paired, CentralCredentials.KindOf(sync.Secrets, Url));
        Assert.False(sync.Secrets.Has(Url));
        Assert.False(sync.Secrets.Has(CentralRaceClient.SendKeySlot(Url)));
        var pair = server.Seen.Single(x => x.Path == "/api/v1/management/pair");
        Assert.True(pair.Csrf);
        Assert.Contains(Install, pair.Body, StringComparison.Ordinal);
        Assert.Equal(NewKey, server.Seen.Single(x => x.Path == "/api/v1/management/me").Key);
        string stored = File.ReadAllText(sync.Secrets.Path);
        Assert.DoesNotContain(Password, stored, StringComparison.Ordinal);
        Assert.DoesNotContain(NewKey, stored, StringComparison.Ordinal);
        Assert.DoesNotContain(Password, r.Message, StringComparison.Ordinal);

        // Program yeniden açılınca: aynı depo, istek / soru yok — envanter yeni kimlikle.
        var reopened = new CentralInventorySync(dir.Path, null, () => new Pass(server));
        var s = await reopened.SyncAsync(Url, "test");
        Assert.Equal(CentralSyncStatus.Ok, s.Status);
        Assert.Equal(NewKey, server.Seen.Last(x => x.Path == "/api/v1/inventory/snapshot").Key);
    }

    [Fact]
    public async Task Hatali_parola_ya_da_eksik_yetki_eski_yetkilendirmeyi_kaldirmaz()
    {
        using var dir = new TempDir();
        var sync = Sync(dir, Backend());
        var bad = await CentralManagementPairing.PairAsync(sync, Url, "yonetici", "yanlis", Install, "ANA", null);
        Assert.False(bad.Ok);
        Assert.Equal(401, bad.HttpStatus);
        Assert.Equal(CentralAuthKind.Legacy, CentralCredentials.KindOf(sync.Secrets, Url));
        Assert.Equal("eski-envanter", sync.Secrets.Read(Url, out _));

        // Sunucu kimliği verdi ama kapsamı eksik: yeni kimlik GERİ ALINIR, eski anahtarlar kalır.
        using var dir2 = new TempDir();
        var sync2 = Sync(dir2, Backend(scopes: ["inventory:read"]));
        var partial = await CentralManagementPairing.PairAsync(sync2, Url, "yonetici", Password, Install, "ANA", null);
        Assert.False(partial.Ok);
        Assert.Contains("races:write", partial.Message, StringComparison.Ordinal);
        Assert.False(sync2.Secrets.Has(CentralCredentials.ManagementSlot(Url)));
        Assert.Equal("eski-gonderme", sync2.Secrets.Read(CentralRaceClient.SendKeySlot(Url), out _));

        // Eski sunucu (uç nokta yok) → açık ileti, hiçbir şey değişmez.
        using var dir3 = new TempDir();
        var sync3 = Sync(dir3, Backend(pair: HttpStatusCode.NotFound));
        var old = await CentralManagementPairing.PairAsync(sync3, Url, "yonetici", Password, Install, "ANA", null);
        Assert.False(old.Ok);
        Assert.Contains("güncelleyin", old.Message, StringComparison.Ordinal);
        Assert.Equal(CentralAuthKind.Legacy, CentralCredentials.KindOf(sync3.Secrets, Url));
    }

    [Fact]
    public async Task Uzak_http_sunucuya_parola_gonderilmez()
    {
        using var dir = new TempDir();
        var server = Backend();
        var sync = Sync(dir, server, legacy: false);
        var r = await CentralManagementPairing.PairAsync(sync, "http://ybt.ornek.example", "yonetici", Password, Install, "ANA", null);
        Assert.False(r.Ok);
        Assert.Contains("HTTPS", r.Message, StringComparison.Ordinal);
        Assert.Empty(server.Seen);
    }

    [Fact]
    public async Task Eslesmis_kimlik_envanter_ve_yaris_gondermede_kullanilir()
    {
        using var dir = new TempDir();
        var server = new Server((req, _) => req.RequestUri!.AbsolutePath.StartsWith("/api/v1/races/", StringComparison.Ordinal) && req.Headers.Authorization?.Parameter == NewKey
            ? Json(HttpStatusCode.OK, new { ok = true, changed = true, revision = 1, existing = (object?)null, problems = Array.Empty<object>() })
            : req.RequestUri!.AbsolutePath == "/api/v1/inventory/snapshot" && req.Headers.Authorization?.Parameter == NewKey
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Snapshot, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var sync = Sync(dir, server, legacy: false);
        Assert.False(CentralRaceClient.HasSendKey(sync, Url));
        sync.Secrets.Save(CentralCredentials.ManagementSlot(Url), NewKey);
        Assert.True(CentralRaceClient.HasSendKey(sync, Url));
        Assert.Equal(CentralSyncStatus.Ok, (await sync.SyncAsync(Url, "test")).Status);
        Assert.True(sync.State.HasKey);
        var status = await CentralRaceClient.RaceStatusAsync(sync, Url, "uid-1");
        Assert.Contains(server.Seen, x => x.Path == "/api/v1/races/uid-1/status" && x.Key == NewKey);
        Assert.NotNull(status);
    }
}
