using System.Net;
using System.Text;
using System.Text.Json;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 60: merkezi bilgisayar ve reader envanteri senkronizasyonu (YBT.exe tarafı). Anahtar Windows DPAPI ile şifreli ve sunucuya özel;
/// senkronizasyon tek seferde tek istek, ETag / 304; başarısız / yarım kalan senkronizasyon sağlam önbelleği silmez; farklı sunucular karışmaz;
/// birleşik envanterde merkezi kayıtlar ayrı kaynak, devre dışı olanlar yeni seçimde kullanılamaz; yarışlar seçildikleri andaki cihaz bilgisini
/// korur. SENTETİK veri; ağ isteği sahte işleyiciyle (gerçek Docker testi tools\docker-testleri.ps1).
/// </summary>
public sealed class Revizyon60MerkeziEnvanterTests
{
    private const string Url = "http://127.0.0.1:8089";
    private const string Key = "ybt_test_anahtar_0123456789abcdef";
    private const string Pc1 = "11111111-1111-1111-1111-111111111111", Pc2 = "22222222-2222-2222-2222-222222222222";
    private const string Rd1 = "aaaaaaaa-0000-0000-0000-000000000001", Rd2 = "aaaaaaaa-0000-0000-0000-000000000002",
        Rd3 = "aaaaaaaa-0000-0000-0000-000000000003", Rd4 = "aaaaaaaa-0000-0000-0000-000000000004", Rd5 = "aaaaaaaa-0000-0000-0000-000000000005";

    private sealed record Pc(string Uid, string Name, string Address = "", bool Enabled = true);

    private sealed record Rd(string Uid, string Name, string Ip, int? Port, string? Computer, string Method = "field_computer", bool Enabled = true);

    private static string Snapshot(long revision, IEnumerable<Pc> pcs, IEnumerable<Rd> rds) => JsonSerializer.Serialize(new
    {
        schema = 1, revision, generatedUtc = "2026-12-08T10:00:00Z", contentSha256 = "sha-" + revision,
        computers = pcs.Select(c => new { deviceUid = c.Uid, name = c.Name, address = c.Address, enabled = c.Enabled, description = "" }),
        readers = rds.Select(r => new { deviceUid = r.Uid, name = r.Name, ip = r.Ip, tcpPort = r.Port, computerUid = r.Computer, connectionMethod = r.Method, enabled = r.Enabled, description = "" }),
    });

    private static string Standard(long revision = 1) => Snapshot(revision,
        [new Pc(Pc1, "SPOR-COM1", "10.5.0.10"), new Pc(Pc2, "SPOR-COM2")],
        [
            new Rd(Rd1, "COM1-RD1", "192.168.1.100", 10000, Pc1), new Rd(Rd2, "COM1-RD2", "192.168.1.101", 10000, Pc1),
            new Rd(Rd3, "COM2-RD1", "192.168.1.100", 10000, Pc2),                 // aynı yerel IP, başka bilgisayar
            new Rd(Rd4, "ANA-RD", "192.168.0.50", 10000, null, "direct_ethernet"),
            new Rd(Rd5, "BOSTA-RD", "", null, null, "unset"),
        ]);

    /// <summary>Sahte sunucu: yanıtı fonksiyon üretir, istekleri sayar.</summary>
    private sealed class FakeServer(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public int Count;
        public List<HttpRequestMessage> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Count);
            lock (Requests) Requests.Add(request);
            return respond(request);
        }
    }

    private static HttpResponseMessage Ok(string body, string etag)
    {
        var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        r.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"" + etag + "\"");
        return r;
    }

    private static (CentralInventorySync Sync, AppLog Log) NewSync(TempDir dir, FakeServer server, bool withKey = true)
    {
        var log = new AppLog(dir.File("kayitlar"));
        var sync = new CentralInventorySync(dir.Path, log, () => server);
        if (withKey) sync.Secrets.Save(Url, Key);
        return (sync, log);
    }

    private static string CacheBytes(CentralInventorySync sync) => File.ReadAllText(sync.CacheFile(Url));

    // ===================================================================== şifreli anahtar

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public void Anahtar_DPAPI_ile_sifreli_sunucuya_ozel_ve_acik_metin_degil()
    {
        using var dir = new TempDir();
        var store = new CentralSecretStore(dir.File(CentralSecretStore.FileName));
        store.Save(Url, Key);
        store.Save("http://127.0.0.1:8088", "baska-sunucu-anahtari");
        Assert.Equal(Key, store.Read(Url + "/", out var p1));
        Assert.Null(p1);
        Assert.Equal("baska-sunucu-anahtari", store.Read("HTTP://127.0.0.1:8088", out _));
        string file = File.ReadAllText(store.Path);
        Assert.DoesNotContain(Key, file);
        Assert.DoesNotContain("baska-sunucu-anahtari", file);
        Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes(Key)), file);
        Assert.Null(store.Read("http://127.0.0.1:9999", out _));

        // Başka bir sunucunun entropisiyle çözülemez (kayıt yer değiştirse bile karışmaz).
        var doc = JsonDocument.Parse(file).RootElement.GetProperty("Keys");
        string cipher = doc.GetProperty(CentralSecretStore.ServerHash(Url)).GetString()!;
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() =>
            CentralSecretStore.Unprotect(Convert.FromBase64String(cipher), Encoding.UTF8.GetBytes("YBT-merkezi-envanter-v1|" + CentralSecretStore.ServerHash("http://127.0.0.1:8088"))));

        Assert.True(store.Remove(Url));
        Assert.False(store.Has(Url));
        Assert.True(store.Has("http://127.0.0.1:8088"));
        Assert.Throws<ArgumentException>(() => store.Save(Url, "  "));
        Assert.Throws<ArgumentException>(() => store.Save(Url, "iki parca"));
        // Ayar dosyası anahtar taşımaz.
        Assert.DoesNotContain("Key", string.Join(",", typeof(AppSettings).GetProperties().Select(p => p.Name).Where(n => n.Contains("Central"))));
    }

    // ===================================================================== senkronizasyon

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Basarili_senkronizasyon_onbellege_yazar_ETag_ile_304_ve_anahtar_gunluge_yazilmaz()
    {
        using var dir = new TempDir();
        var server = new FakeServer(req => Task.FromResult(req.Headers.IfNoneMatch.Any(t => t.Tag == "\"sha-1\"")
            ? new HttpResponseMessage(HttpStatusCode.NotModified) : Ok(Standard(1), "sha-1")));
        var (sync, log) = NewSync(dir, server);

        var first = await sync.SyncAsync(Url, "test");
        Assert.Equal(CentralSyncStatus.Ok, first.Status);
        Assert.True(first.Changed);
        var req = server.Requests[0];
        Assert.Equal(HttpMethod.Get, req.Method);
        Assert.Equal(Url + "/api/v1/inventory/snapshot", req.RequestUri!.ToString());
        Assert.Equal("Bearer", req.Headers.Authorization!.Scheme);
        Assert.Equal(Key, req.Headers.Authorization.Parameter);
        Assert.Null(req.Content);

        var cache = sync.LoadCache(Url, out var problem)!;
        Assert.Null(problem);
        Assert.Equal(2, cache.Computers.Count);
        Assert.Equal(5, cache.Readers.Count);
        Assert.Equal(Pc1, cache.Readers.Single(r => r.Name == "COM1-RD1").ComputerUid);
        Assert.Equal(2, sync.State.Computers);
        Assert.Equal(5, sync.State.Readers);
        Assert.Equal(CentralSyncStatus.Ok, sync.State.Status);
        Assert.Contains("güncel", sync.State.Mode);

        string before = CacheBytes(sync);
        var second = await sync.SyncAsync(Url, "test");
        Assert.Equal(CentralSyncStatus.Ok, second.Status);
        Assert.False(second.Changed);
        Assert.Contains("304", second.Message);
        Assert.Equal(2, server.Count);
        Assert.Equal(cache.ContentSha256, sync.LoadCache(Url, out _)!.ContentSha256);
        Assert.NotEqual("", before);

        // Anahtar günlükte, önbellekte, durum metninde yok.
        string logs = string.Concat(Directory.GetFiles(log.LogsDir).Select(File.ReadAllText));
        Assert.Contains("Merkezi envanter senkronizasyonu", logs);
        Assert.DoesNotContain(Key, logs);
        Assert.DoesNotContain(Key, CacheBytes(sync));
        Assert.DoesNotContain(Key, sync.State.Message);
    }

    [Fact]
    public async Task Anahtar_yoksa_istek_yapilmaz_ve_yalnizca_yerel()
    {
        using var dir = new TempDir();
        var server = new FakeServer(_ => Task.FromResult(Ok(Standard(), "x")));
        var (sync, _) = NewSync(dir, server, withKey: false);
        var r = await sync.SyncAsync(Url, "test");
        Assert.Equal(CentralSyncStatus.NotConfigured, r.Status);
        Assert.Equal(0, server.Count);
        Assert.Equal("Yalnızca yerel envanter", sync.State.Mode);
        var none = await sync.SyncAsync("", "test");
        Assert.Equal(CentralSyncStatus.NotConfigured, none.Status);
        Assert.Equal(0, server.Count);
    }

    public static TheoryData<string> Failures => ["401", "403", "500", "baglanti", "yarida", "zamanasimi", "json", "iliski", "404"];

    [Theory]
    [MemberData(nameof(Failures))]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Basarisiz_ya_da_yarim_senkronizasyon_saglam_onbellegi_silmez_degistirmez(string failure)
    {
        using var dir = new TempDir();
        bool fail = false;
        var server = new FakeServer(async req =>
        {
            await Task.Yield();
            if (!fail) return Ok(Standard(1), "sha-1");
            return failure switch
            {
                "401" => new HttpResponseMessage(HttpStatusCode.Unauthorized),
                "403" => new HttpResponseMessage(HttpStatusCode.Forbidden),
                "404" => new HttpResponseMessage(HttpStatusCode.NotFound),
                "500" => new HttpResponseMessage(HttpStatusCode.InternalServerError),
                "baglanti" => throw new HttpRequestException("Hedef makine bağlantıyı reddetti."),
                "yarida" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new BreakingStream(Encoding.UTF8.GetBytes(Standard(2)))) },
                "zamanasimi" => throw new TaskCanceledException("zaman aşımı"),
                "json" => Ok("<html>baska sunucu</html>", "x"),
                "iliski" => Ok(Snapshot(3, [new Pc(Pc1, "SPOR-COM1")], [new Rd(Rd1, "R", "1.2.3.4", 10000, Pc2)]), "y"),
                _ => throw new InvalidOperationException(),
            };
        });
        var (sync, _) = NewSync(dir, server);
        Assert.Equal(CentralSyncStatus.Ok, (await sync.SyncAsync(Url, "ilk")).Status);
        string good = CacheBytes(sync);

        fail = true;
        var r = await sync.SyncAsync(Url, "bozuk");
        Assert.NotEqual(CentralSyncStatus.Ok, r.Status);
        Assert.False(r.Changed);
        Assert.Contains("önbellek korunuyor", r.Message);
        Assert.Equal(good, CacheBytes(sync));
        Assert.Equal(failure is "401" or "403" ? CentralSyncStatus.Unauthorized
            : failure is "json" or "iliski" or "404" ? CentralSyncStatus.InvalidResponse : CentralSyncStatus.Unreachable, r.Status);
        // Önbellekten çalışma sürer.
        Assert.True(sync.State.HasCache);
        Assert.Equal(5, sync.State.Readers);
        Assert.Contains("son sağlam önbellekten", sync.State.Mode);
        Assert.False(File.Exists(sync.CacheFile(Url) + ".tmp"));
    }

    /// <summary>İçeriğin yarısını verip bağlantı kopmuş gibi hata fırlatan akış.</summary>
    private sealed class BreakingStream(byte[] data) : MemoryStream(data)
    {
        public override int Read(byte[] buffer, int offset, int count) => Position > Length / 2 ? throw new IOException("bağlantı koptu") : base.Read(buffer, offset, Math.Min(count, 64));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Position > Length / 2 ? throw new IOException("bağlantı koptu") : base.ReadAsync(buffer[..Math.Min(buffer.Length, 64)], cancellationToken);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Position > Length / 2 ? throw new IOException("bağlantı koptu") : base.ReadAsync(buffer, offset, Math.Min(count, 64), cancellationToken);
    }

    [Fact]
    public async Task Ayni_anda_tek_senkronizasyon_ikinci_cagri_ayni_isi_bekler()
    {
        using var dir = new TempDir();
        var gate = new TaskCompletionSource();
        var server = new FakeServer(async _ =>
        {
            await gate.Task;
            return Ok(Standard(), "sha-1");
        });
        var (sync, _) = NewSync(dir, server);
        var a = sync.SyncAsync(Url, "otomatik");
        var b = sync.SyncAsync(Url, "elle");
        Assert.Same(a, b);
        Assert.True(sync.IsRunning);
        gate.SetResult();
        await Task.WhenAll(a, b);
        Assert.Equal(1, server.Count);
        Assert.False(sync.IsRunning);
    }

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Farkli_sunucularin_envanterleri_karismaz()
    {
        using var dir = new TempDir();
        const string other = "http://127.0.0.1:8088";
        var server = new FakeServer(req => Task.FromResult(req.RequestUri!.Port == 8089 ? Ok(Standard(), "a")
            : Ok(Snapshot(9, [new Pc(Pc2, "DEV-PC")], []), "b")));
        var (sync, _) = NewSync(dir, server);
        sync.Secrets.Save(other, "dev-anahtari");
        await sync.SyncAsync(Url, "test");
        await sync.SyncAsync(other, "test");
        Assert.NotEqual(sync.CacheFile(Url), sync.CacheFile(other));
        Assert.Equal(5, sync.LoadCache(Url, out _)!.Readers.Count);
        Assert.Single(sync.LoadCache(other, out _)!.Computers);
        Assert.Equal("DEV-PC", sync.LoadCache(other, out _)!.Computers[0].Name);
        // Bir sunucunun dosyası öbür adresle okunmaz (adres dosyada da denetlenir).
        File.Copy(sync.CacheFile(other), sync.CacheFile(Url), overwrite: true);
        Assert.Null(sync.LoadCache(Url, out var problem));
        Assert.Contains("başka bir sunucuya", problem);
        // İki sunucunun anahtarları ayrı.
        Assert.Equal("Bearer", server.Requests[1].Headers.Authorization!.Scheme);
        Assert.Equal("dev-anahtari", server.Requests[1].Headers.Authorization!.Parameter);
    }

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public void Bozuk_onbellek_silinmez_ve_yeni_saglam_goruntu_oncesi_kopyalanir()
    {
        using var dir = new TempDir();
        string path = CentralInventoryCache.FileFor(dir.Path, Url);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{bozuk");
        Assert.Null(CentralInventoryCache.Load(path, Url, out var problem));
        Assert.NotNull(problem);
        Assert.True(File.Exists(path));
        var fresh = CentralInventorySync.Parse(Standard(), Url, "\"e\"");
        fresh.Save(path, new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc));
        Assert.True(File.Exists(path + ".bozuk-20261208100000"));
        Assert.Equal("{bozuk", File.ReadAllText(path + ".bozuk-20261208100000"));
        Assert.NotNull(CentralInventoryCache.Load(path, Url, out _));
        // Doğrulanmamış içerik yazılmaz.
        var invalid = CentralInventorySync.Parse(Snapshot(1, [], [new Rd(Rd1, "R", "", null, Pc1)]), Url, null);
        Assert.Throws<InvalidDataException>(() => invalid.Save(path, DateTime.UtcNow));
        Assert.Equal(5, CentralInventoryCache.Load(path, Url, out _)!.Readers.Count);
    }

    // ===================================================================== birleşik envanter

    private static DeviceInventory Merged(string json)
    {
        var cache = CentralInventorySync.Parse(json, Url, null);
        var local = DeviceInventory.CreateDefault();
        local.Computers.Add(new InventoryComputer("PC21", "SPOR-COM2"));   // yerel aynı ad
        return local.WithCentral(cache);
    }

    [Fact]
    public void Birlesik_envanter_kaynaklar_ayri_coklu_reader_ayni_IP_farkli_bilgisayar()
    {
        var inv = Merged(Standard());
        string com1 = DeviceInventory.CentralPrefix + Pc1, com2 = DeviceInventory.CentralPrefix + Pc2;
        Assert.True(inv.IsMerged);
        Assert.Equal(21, inv.Computers.Count(c => !DeviceInventory.IsCentralKey(c.Key)));
        Assert.Equal(2, inv.Computers.Count(c => DeviceInventory.IsCentralKey(c.Key)));
        Assert.Equal("SPOR-COM1", inv.Computer(com1)!.Name);
        // Yerel "SPOR-COM2" ile ad / benzerlik üzerinden BİRLEŞTİRİLMEZ; merkezi kayıt ayrı ve görünen adı ayrışır.
        Assert.Equal("SPOR-COM2 (merkezi)", inv.Computer(com2)!.Name);
        Assert.NotNull(inv.Computer("PC21"));
        Assert.Equal("merkezi", DeviceInventory.SourceLabel(com1));
        Assert.Equal("yerel", DeviceInventory.SourceLabel("PC21"));

        // Bir bilgisayara birden çok reader; merkezi bilgisayarda bağsız yerel reader'lar listelenmez.
        Assert.Equal(["COM1-RD1", "COM1-RD2"], inv.ReadersFor(com1).Select(r => r.Name));
        Assert.Equal(["COM2-RD1"], inv.ReadersFor(com2).Select(r => r.Name));
        Assert.Equal(inv.ReadersFor(com1)[0].Ip, inv.ReadersFor(com2)[0].Ip);
        // Bilgisayarsız doğrudan Ethernet reader'ı ana makinede; bilgisayarsız diğer reader hiçbir listede değil.
        Assert.Contains(inv.ReadersFor(DeviceInventory.MainOwnerKey), r => r.Name == "ANA-RD");
        Assert.DoesNotContain(inv.Computers.Select(c => c.Key).Append(DeviceInventory.MainOwnerKey).SelectMany(k => inv.ReadersFor(k)), r => r.Name == "BOSTA-RD");
        // Yerel bilgisayarın listesinde merkezi reader yok.
        Assert.DoesNotContain(inv.ReadersFor("PC01"), r => DeviceInventory.IsCentralKey(r.Key));

        // Birleşik görünüm yerel dosyaya yazılmaz.
        using var dir = new TempDir();
        Assert.Throws<InvalidOperationException>(() => inv.Save(dir.File(DeviceInventory.FileName)));
        var plain = DeviceInventory.CreateDefault();
        Assert.Same(plain, plain.WithCentral(null));
    }

    [Fact]
    public void Devre_disi_merkezi_cihazlar_isaretli_ve_sim_vpn_dogrudan_ag()
    {
        var inv = Merged(Snapshot(1, [new Pc(Pc1, "SPOR-COM1", Enabled: false)],
            [new Rd(Rd1, "R1", "10.0.0.1", 10000, Pc1, Enabled: false), new Rd(Rd2, "R2", "10.0.0.2", 10000, Pc1), new Rd(Rd3, "SIM", "", null, null, "sim_vpn")]));
        Assert.False(inv.IsEnabled(DeviceInventory.CentralPrefix + Pc1));
        Assert.False(inv.IsEnabled(DeviceInventory.CentralPrefix + Rd1));
        Assert.True(inv.IsEnabled(DeviceInventory.CentralPrefix + Rd2));
        Assert.True(inv.IsEnabled("PC01"));
        Assert.Equal(DeviceLink.DirectNetwork, inv.Reader(DeviceInventory.CentralPrefix + Rd3)!.Link);
    }

    // ===================================================================== yarışa atama

    private static RuntimeOptions Options() => new() { FolderServices = false };

    private static (EventRuntime Rt, TimingPoint Tp) NewRace(TempDir dir)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R60 Test", DataClass.Real, new AppLog(dir.File("log")), Options());
        rt.SaveRaceInfo("R60 Test", new DateTime(2027, 5, 9), "Test");
        rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        var race = rt.Engine.Races.Single();
        var main = rt.MainFinish!;
        rt.SaveCourse(race.Id, [new CourseEditItem(0, "TP5", PointKind.Checkpoint, 5000), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 10000)]);
        return (rt, rt.Engine.Points.Single(p => p.Name == "TP5"));
    }

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Merkezi_bilgisayar_ve_coklu_reader_yaris_kaydina_kimlikle_yazilir_sonraki_degisiklikler_yarisi_degistirmez()
    {
        using var dir = new TempDir();
        var (rt, tp) = NewRace(dir);
        await using var owner = rt;
        var inv = Merged(Standard());
        rt.Inventory = inv;
        string com1 = DeviceInventory.CentralPrefix + Pc1;
        var result = rt.AssignInventoryDevices(tp.Id, inv.Computer(com1), [.. inv.ReadersFor(com1)]);
        Assert.Equal(["COM1-RD1", "COM1-RD2"], result.Added);
        var readers = rt.Readers.Where(r => r.Config.PointId == tp.Id).Select(r => r.Config).OrderBy(c => c.Name).ToList();
        Assert.Equal([DeviceInventory.CentralPrefix + Rd1, DeviceInventory.CentralPrefix + Rd2], readers.Select(c => c.DeviceId));
        Assert.Equal([DeviceInventory.CentralPrefix + Rd1, DeviceInventory.CentralPrefix + Rd2], readers.Select(EventRuntime.InventoryKeyOf));
        Assert.All(readers, c => Assert.Equal("SPOR-COM1", c.ComputerName));
        Assert.Equal("192.168.1.100", readers[0].Host);
        Assert.Equal(com1, rt.CentralComputerKeyOf("SPOR-COM1"));
        Assert.Equal(DeviceInventory.CentralPrefix + Rd1, rt.InventoryReaderUses().Keys.Order().First());

        // Web Admin'de ad / IP değişti, bir reader devre dışı, yeni reader eklendi: yarıştaki kayıtlar DEĞİŞMEZ.
        var changed = Merged(Snapshot(2, [new Pc(Pc1, "SPOR-COM1-YENI", "10.5.0.77")],
            [new Rd(Rd1, "COM1-RD1-YENI", "192.168.9.9", 10001, Pc1, Enabled: false), new Rd(Rd2, "COM1-RD2", "192.168.1.101", 10000, Pc1),
             new Rd(Rd3, "COM1-RD3", "192.168.1.102", 10000, Pc1, Enabled: false)]));
        rt.Inventory = changed;
        var after = rt.Readers.Where(r => r.Config.PointId == tp.Id).Select(r => r.Config).OrderBy(c => c.Name).ToList();
        Assert.Equal(readers, after);
        Assert.Contains(rt.GetComputers(), c => c.Name == "SPOR-COM1");
        // Kimlik GUID ile tutulduğundan yeniden adlandırılmış bilgisayar yine aynı kayıt olarak bulunur.
        Assert.Equal(com1, rt.CentralComputerKeyOf("SPOR-COM1"));

        // Devre dışı reader YENİ seçimde kullanılamaz; zaten kullanılan devre dışı reader korunarak yeniden kaydedilebilir.
        var pc = changed.Computer(com1)!;
        var ex = Assert.Throws<ArgumentException>(() => rt.AssignInventoryDevices(tp.Id, pc,
            [changed.Reader(DeviceInventory.CentralPrefix + Rd1)!, changed.Reader(DeviceInventory.CentralPrefix + Rd2)!, changed.Reader(DeviceInventory.CentralPrefix + Rd3)!]));
        Assert.Contains("devre dışı", ex.Message);
        Assert.Equal(readers, rt.Readers.Where(r => r.Config.PointId == tp.Id).Select(r => r.Config).OrderBy(c => c.Name).ToList());
    }

    [Fact]
    public async Task Devre_disi_merkezi_bilgisayar_yeni_secimde_kullanilamaz()
    {
        using var dir = new TempDir();
        var (rt, tp) = NewRace(dir);
        await using var owner = rt;
        var inv = Merged(Snapshot(1, [new Pc(Pc1, "SPOR-COM1", Enabled: false)], [new Rd(Rd1, "R1", "10.0.0.1", 10000, Pc1)]));
        rt.Inventory = inv;
        var ex = Assert.Throws<ArgumentException>(() => rt.AssignInventoryDevices(tp.Id, inv.Computer(DeviceInventory.CentralPrefix + Pc1), []));
        Assert.Contains("devre dışı", ex.Message);
        Assert.DoesNotContain(rt.GetComputers(), c => c.Name == "SPOR-COM1");
    }

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Sunucu_kapaliyken_senkronizasyon_yerel_yaris_islemlerini_etkilemez()
    {
        using var dir = new TempDir();
        // Gerçek TCP: dinlemeyen yerel port (bağlantı reddedilir) — Docker kapalı / sunucu yok durumu.
        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        string url = $"http://127.0.0.1:{port}";
        var sync = new CentralInventorySync(dir.Path, new AppLog(dir.File("kayitlar")));
        sync.Secrets.Save(url, Key);
        var r = await sync.SyncAsync(url, "test", TimeSpan.FromSeconds(3));
        Assert.Equal(CentralSyncStatus.Unreachable, r.Status);
        Assert.False(sync.State.HasCache);
        Assert.Equal("Yalnızca yerel envanter", sync.State.Mode);

        // Yerel yarış: yerel envanterden atama ve elle reader ekleme çalışır.
        var (rt, tp) = NewRace(dir);
        await using var owner = rt;
        var local = DeviceInventory.CreateDefault().WithCentral(sync.LoadCache(url, out _));
        rt.Inventory = local;
        rt.AssignInventoryDevices(tp.Id, local.Computer("PC03"), [local.Reader("RD05")!]);
        Assert.Contains(rt.Readers, x => x.Config.DeviceId == "envanter:RD05" && x.Config.PointId == tp.Id);
        Assert.Equal("RD05", EventRuntime.InventoryKeyOf(rt.Readers.Single(x => x.Config.DeviceId == "envanter:RD05").Config));
    }
}
