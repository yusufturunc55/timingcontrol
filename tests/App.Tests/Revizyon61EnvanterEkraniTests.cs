using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Timing.App;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 61: Envanter ekranı ve senkronizasyon düzeltmesi (YBT.exe tarafı, arayüzden bağımsız kısım). Sahte sunucu YBT.Server gibi davranır:
/// içerik özeti = ETag, If-None-Match eşleşirse 304, her değişiklikte revizyon artar. Denetlenenler: ad değişikliği ETag'i değiştirir ve önbelleğe
/// yazılır (değişmeyen içerikte 304), durumda revizyon / özet bulunur (ekranların değişiklik algılaması), ışık kuralları (yeşil doğrulandı, turuncu
/// son sağlam önbellek, kırmızı önbellek yok, gri yapılandırılmadı; yenileme sırasında ışık bir önceki sonuçta kalır). SENTETİK veri.
/// Gerçek WPF + gerçek HTTP: --r61 tanılaması; gerçek Docker: tools\docker-testleri.ps1.
/// </summary>
public sealed class Revizyon61EnvanterEkraniTests
{
    private const string Url = "http://127.0.0.1:8089";
    private const string Key = "ybt_test_anahtar_r61_0123456789abcdef";
    private const string Pc1 = "11111111-1111-1111-1111-111111111111";
    private const string Rd1 = "aaaaaaaa-0000-0000-0000-000000000001";

    /// <summary>YBT.Server gibi davranan sahte sunucu: ETag = içerik özeti, 304, isteğe bağlı kapalı / yetkisiz.</summary>
    private sealed class Server : HttpMessageHandler
    {
        public string Name = "PC01";
        public long Revision = 1;
        public bool Down;
        public bool Revoked;
        public int Requests;
        public int NotModified;

        private (string Json, string Sha) Body()
        {
            var computers = new[] { new { deviceUid = Pc1, name = Name, address = "10.61.0.1", enabled = true, description = "" } };
            var readers = new[] { new { deviceUid = Rd1, name = "RD-A", ip = "192.168.50.11", tcpPort = 10000, computerUid = Pc1, connectionMethod = "field_computer", enabled = true, description = "" } };
            string sha = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { Revision, computers, readers }))).ToLowerInvariant();
            return (JsonSerializer.Serialize(new { schema = 1, revision = Revision, generatedUtc = "2026-12-09T10:00:00Z", contentSha256 = sha, computers, readers }), sha);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Requests);
            if (Down) throw new HttpRequestException("Hedef makine etkin olarak reddettiğinden bağlantı kurulamadı.");
            if (Revoked) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            var (json, sha) = Body();
            string etag = "\"" + sha + "\"";
            if (request.Headers.IfNoneMatch.Any(t => t.Tag == etag))
            {
                Interlocked.Increment(ref NotModified);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
            }
            var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            r.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(etag);
            return Task.FromResult(r);
        }
    }

    private static CentralInventorySync NewSync(TempDir dir, Server server, bool withKey = true)
    {
        var sync = new CentralInventorySync(dir.Path, new AppLog(dir.File("kayitlar")), () => server);
        if (withKey) sync.Secrets.Save(Url, Key);
        return sync;
    }

    [Fact]
    public async Task Ad_degisikligi_etag_i_degistirir_onbellege_yazilir_degismeyende_304()
    {
        using var dir = new TempDir();
        var server = new Server();
        var sync = NewSync(dir, server);
        var changed = 0;
        sync.InventoryChanged += () => Interlocked.Increment(ref changed);

        var first = await sync.SyncAsync(Url, "test");
        Assert.True(first is { Status: CentralSyncStatus.Ok, Changed: true }, first.Message);
        Assert.Equal("PC01", sync.LoadCache(Url, out _)!.Computers.Single().Name);
        string sha1 = sync.State.ContentSha256;
        Assert.Equal(1, sync.State.Revision);

        // Web Admin'de PC01 → SPOR-COM1 (revizyon artar, özet değişir): eski ETag ile istek 304 DEĞİL, yeni içerik gelir.
        server.Name = "SPOR-COM1";
        server.Revision = 2;
        var second = await sync.SyncAsync(Url, "test");
        Assert.True(second is { Status: CentralSyncStatus.Ok, Changed: true }, second.Message);
        Assert.Equal("SPOR-COM1", sync.LoadCache(Url, out _)!.Computers.Single().Name);
        Assert.Equal(2, sync.State.Revision);
        Assert.NotEqual(sha1, sync.State.ContentSha256);
        Assert.Equal(0, server.NotModified);

        // Değişiklik yoksa 304: içerik indirilmez, önbellek içeriği aynı, değişiklik bildirimi yok.
        string cache = File.ReadAllText(sync.CacheFile(Url));
        var third = await sync.SyncAsync(Url, "test");
        Assert.True(third is { Status: CentralSyncStatus.Ok, Changed: false } && third.Message.Contains("304", StringComparison.Ordinal), third.Message);
        Assert.Equal(1, server.NotModified);
        Assert.Equal("SPOR-COM1", sync.LoadCache(Url, out _)!.Computers.Single().Name);
        Assert.Equal(JsonDocument.Parse(cache).RootElement.GetProperty("ContentSha256").GetString(), sync.State.ContentSha256);
        Assert.Equal(2, changed);
    }

    [Fact]
    public async Task Isik_yesil_turuncu_kirmizi_gri_kurallari()
    {
        using var dir = new TempDir();
        var server = new Server();
        var sync = NewSync(dir, server);
        Assert.Equal(CentralInventoryLight.Gray, sync.Refresh("").Light);                       // adres yok
        Assert.Equal(CentralInventoryLight.Gray, sync.Refresh(Url).Light);                      // anahtar var, önbellek yok, henüz denenmedi

        server.Down = true;
        var down = await sync.SyncAsync(Url, "test", TimeSpan.FromSeconds(2));
        Assert.Equal(CentralSyncStatus.Unreachable, down.Status);
        Assert.Equal(CentralInventoryLight.Red, sync.State.Light);                              // erişilemiyor + önbellek yok

        server.Down = false;
        await sync.SyncAsync(Url, "test");
        Assert.Equal(CentralInventoryLight.Green, sync.State.Light);                            // doğrulandı

        server.Down = true;
        await sync.SyncAsync(Url, "test", TimeSpan.FromSeconds(2));
        Assert.Equal(CentralInventoryLight.Orange, sync.State.Light);                           // erişilemiyor + son sağlam önbellek
        Assert.True(sync.State.HasCache);

        server.Down = false;
        server.Revoked = true;
        await sync.SyncAsync(Url, "test");
        Assert.Equal(CentralSyncStatus.Unauthorized, sync.State.Status);
        Assert.Equal(CentralInventoryLight.Orange, sync.State.Light);                           // anahtar iptal + önbellek

        // Yeni oturum (program yeniden açıldı): önbellek var ama bu oturumda doğrulanmadı → turuncu.
        var reopened = NewSync(dir, new Server());
        Assert.Equal(CentralInventoryLight.Orange, reopened.Refresh(Url).Light);
    }

    [Fact]
    public async Task Yenileme_sirasinda_isik_onceki_sonuçta_kalir_ve_ozet_yalnizca_icerik_degisince_degisir()
    {
        using var dir = new TempDir();
        var server = new Server();
        var sync = NewSync(dir, server);
        await sync.SyncAsync(Url, "test");
        var states = new List<CentralSyncState>();
        sync.StateChanged += s => { lock (states) states.Add(s); };
        await sync.SyncAsync(Url, "test");                                                       // 304
        var running = states.First(s => s.Status == CentralSyncStatus.Running);
        Assert.Equal(CentralInventoryLight.Green, running.Light);                                // otomatik senkronizasyonda yanıp sönmez
        Assert.All(states, s => Assert.Equal(states[0].ContentSha256, s.ContentSha256));         // 304 → ekranlar yeniden kurulmaz
        Assert.All(states, s => Assert.Equal(1, s.Revision));
    }

    [Fact]
    public void Onbellek_olmayan_sunucu_durumu_bos_ozet_ve_revizyonsuz()
    {
        using var dir = new TempDir();
        var sync = NewSync(dir, new Server());
        var st = sync.Refresh(Url);
        Assert.False(st.HasCache);
        Assert.Null(st.Revision);
        Assert.Equal("", st.ContentSha256);
    }
}
