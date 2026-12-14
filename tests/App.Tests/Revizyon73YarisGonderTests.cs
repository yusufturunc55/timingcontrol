using System.Net;
using System.Text;
using System.Text.Json;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>Revizyon 73: yarışı sunucuya gönderme (yerel taraf). SENTETİK yarış, sahte HTTP.</summary>
public sealed class Revizyon73YarisGonderTests
{
    private const string Url = "http://127.0.0.1:8089";
    private const string InventoryKey = "ybt_envanter_0123456789abcdef", SendKey = "ybt_gonderme_0123456789abcdef";
    private const string Pc1 = "11111111-1111-1111-1111-111111111111", Pc2 = "22222222-2222-2222-2222-222222222222";
    private const string R1 = "aaaaaaaa-0000-0000-0000-000000000001", R2 = "aaaaaaaa-0000-0000-0000-000000000002", R3 = "aaaaaaaa-0000-0000-0000-000000000003";

    private sealed class Fake(Func<int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(string Method, string Path, string Key, string Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add((request.Method.Method, request.RequestUri!.AbsolutePath, request.Headers.Authorization?.Parameter ?? "", request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct)));
            return respond(Seen.Count);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string text) => new(code) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    private static CentralInventorySync Sync(TempDir dir, HttpMessageHandler handler, bool sendKey = true)
    {
        // HttpClient işleyiciyi elden çıkarmasın diye her istekte aynı sahte işleyici sarmalanır.
        var sync = new CentralInventorySync(dir.Path, null, () => new Pass(handler));
        sync.Secrets.Save(Url, InventoryKey);
        if (sendKey) sync.Secrets.Save(CentralRaceClient.SendKeySlot(Url), SendKey);
        return sync;
    }

    private sealed class Pass(HttpMessageHandler inner) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _invoker = new(inner, disposeHandler: false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => _invoker.SendAsync(request, ct);
    }

    private static DeviceInventory Inventory() => DeviceInventory.CreateDefault().WithCentral(CentralInventorySync.Parse(JsonSerializer.Serialize(new
    {
        schema = 1, revision = 1, generatedUtc = "2026-12-11T10:00:00Z", contentSha256 = "x",
        computers = new[] { (Pc1, "SAHA-1"), (Pc2, "SAHA-2") }.Select(c => new { deviceUid = c.Item1, name = c.Item2, address = "", enabled = true, description = "" }),
        readers = new[] { (R1, "RD-1", "10.0.0.1", Pc1), (R2, "RD-2", "10.0.0.2", Pc1), (R3, "RD-3", "10.0.0.3", Pc2) }
            .Select(r => new { deviceUid = r.Item1, name = r.Item2, ip = r.Item3, tcpPort = 10000, computerUid = r.Item4, connectionMethod = "field_computer", enabled = true, description = "" }),
    }), Url, null));

    private static string Central(string uid) => DeviceInventory.CentralPrefix + uid;

    /// <summary>İki mesafe, ortak 5K noktası (SAHA-1, iki reader), ortak START / FINISH ana makinede.</summary>
    private static EventRuntime Ready(TempDir dir, bool assign = true, DateTime? date = null)
    {
        string path = dir.File(RaceFolder.DbFileName);
        var rt = EventRuntime.CreateNew(path, "Sentetik 73", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions { FolderServices = false });
        rt.SaveRaceInfo("Sentetik 73", date ?? new DateTime(2026, 12, 20), "Test");
        rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 1200));
        rt.SaveRace(new Race(0, "21K", 1, 21097.5, 1, null, 1200));
        var main = rt.MainFinish!;
        var a = rt.Engine.Races.Single(r => r.Name == "10K");
        var b = rt.Engine.Races.Single(r => r.Name == "21K");
        rt.SaveCourse(a.Id, [new CourseEditItem(0, "5K", PointKind.Checkpoint, 5000), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 10000)]);
        var p5 = rt.Engine.Points.Single(p => p.Name == "5K");
        rt.SaveCourse(b.Id, [new CourseEditItem(p5.Id, "5K", PointKind.Checkpoint, 5000), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 21097.5)]);
        rt.SetSharedStartFinish(a.Id, true);
        rt.SetSharedStartFinish(b.Id, true);
        rt.Inventory = Inventory();
        if (assign) rt.AssignInventoryDevices(p5.Id, rt.Inventory.Computer(Central(Pc1)), [.. rt.Inventory.ReadersFor(Central(Pc1))]);
        return rt;
    }

    [Fact]
    public async Task Paket_mesafe_ortak_nokta_coklu_reader_ve_kalici_kimlik_icerir()
    {
        using var dir = new TempDir();
        string uid;
        await using (var rt = Ready(dir))
        {
            var (u, body, problems) = rt.BuildCentralPublish();
            Assert.Empty(problems);
            uid = u!;
            Assert.Equal("2026-12-20", body!.Date);
            Assert.Equal([10000d, 21097.5], body.Distances.Select(d => d.Meters));
            Assert.All(body.Distances, d => Assert.True(d.SharedStartFinish));
            // START ve FINISH aynı fiziksel nokta kimliği; 5K iki mesafede tek fiziksel nokta.
            Assert.All(body.Distances, d => Assert.Equal(d.Points[0].Uid, d.Points[^1].Uid));
            Assert.Equal(["start", "checkpoint", "finish"], body.Distances[0].Points.Select(p => p.Role));
            string p5 = body.Distances[0].Points[1].Uid;
            Assert.Equal(p5, body.Distances[1].Points[1].Uid);
            var field = Assert.Single(body.Assignments, a => a.ComputerUid.Length > 0);   // ortak nokta TEK görev
            Assert.Equal((p5, Pc1, "SAHA-1"), (field.PointUid, field.ComputerUid, field.ComputerName));
            Assert.Equal([R1, R2], field.Readers.Select(r => r.Uid).Order());
            Assert.False(body.OfficialStart);
            string json = JsonSerializer.Serialize(body);
            Assert.DoesNotContain("athlete", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("10.0.0.", json, StringComparison.Ordinal);

            // Gönderilmiş hali değişince güncelleme gerekir; kimlik aynı kalır.
            rt.MarkCentralSent(new(Url, EventRuntime.HashOf(body), 1, DateTime.UtcNow));
            Assert.Equal(rt.CentralRaceSent!.Hash, rt.CentralConfigHash());
            var race = rt.Engine.Races.Single(r => r.Name == "10K");
            rt.SaveRace(race with { GunTime = new DateTime(2026, 12, 20, 9, 0, 0) });
            Assert.True(rt.BuildCentralPublish().Body!.OfficialStart);
            Assert.Equal(rt.CentralRaceSent!.Hash, rt.CentralConfigHash());   // resmi start görevleri yeniden dağıtmaz
            rt.SaveRaceInfo("Yeni Ad", new DateTime(2026, 12, 20), "Test");
            Assert.NotEqual(rt.CentralRaceSent!.Hash, rt.CentralConfigHash());
        }
        await using (var rt = EventRuntime.Open(dir.File(RaceFolder.DbFileName), new AppLog(dir.File("log")), new RuntimeOptions { FolderServices = false }))
        {
            Assert.Equal(uid, rt.CentralRaceUid);
            Assert.Equal(1, rt.CentralRaceSent!.Revision);
            rt.ResetCentralIdentity();   // kopyalanmış klasör ayrı yarışsa
            Assert.NotEqual(uid, rt.CentralRaceUid);
            Assert.Null(rt.CentralRaceSent);
        }
    }

    [Fact]
    public async Task On_kontrol_mesafe_nokta_ve_cihazi_soyler()
    {
        using var dir = new TempDir();
        await using var rt = Ready(dir, assign: false);
        var p = Assert.Single(rt.CentralSendProblems());
        Assert.Equal("10K, 21K / 5K", p.Where);
        Assert.Contains("seçilmedi", p.Text, StringComparison.Ordinal);
        Assert.Null(rt.BuildCentralPublish().Body);
        Assert.Null(rt.CentralRaceUid);   // sorunlu gönderim kimlik bile üretmez

        // Yerel (merkezi olmayan) bilgisayar / reader: saha görevi dağıtılamaz, hangi cihaz olduğu yazılır.
        int p5 = rt.Engine.Points.Single(x => x.Name == "5K").Id;
        rt.AddComputerAtPoint("YEREL-PC", "", ComputerRole.Field, p5);
        rt.SaveReader(new ReaderConfig(0, "YEREL-RD", "10.0.0.77", 10000, p5, false) { ComputerName = "YEREL-PC" });
        var list = rt.CentralSendProblems();
        Assert.All(list, x => Assert.Equal("10K, 21K / 5K", x.Where));
        Assert.Contains(list, x => x.Text.Contains("\"YEREL-PC\" bilgisayarı merkezi envanterde değil", StringComparison.Ordinal));
        Assert.Contains(list, x => x.Text.Contains("\"YEREL-RD\" reader'ı merkezi envanterde değil", StringComparison.Ordinal));

        await using var sim = EventRuntime.CreateNew(dir.File("sim.db"), "Sim", DataClass.Sim, new AppLog(dir.File("log2")), new RuntimeOptions { FolderServices = false });
        Assert.Contains("Simülasyon", Assert.Single(sim.CentralSendProblems()).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Gonderme_anahtari_envanter_anahtarindan_ayri()
    {
        using var dir = new TempDir();
        await using var rt = Ready(dir);
        var (uid, body, _) = rt.BuildCentralPublish();
        var fake = new Fake(_ => Json(HttpStatusCode.OK, "{\"ok\":true,\"changed\":true,\"revision\":1,\"existing\":null,\"problems\":[]}"));
        var none = await CentralRaceClient.PublishAsync(Sync(dir, fake, sendKey: false), Url, uid!, body!);
        Assert.False(none.Ok);
        Assert.Contains("eşleştirilmedi", none.Message, StringComparison.Ordinal);   // Revizyon 87: anahtar yerine tek seferlik eşleştirme
        Assert.Empty(fake.Seen);   // envanter anahtarı yarış göndermek için KULLANILMAZ

        var r = await CentralRaceClient.PublishAsync(Sync(dir, fake), Url, uid!, body!);
        Assert.True(r.Ok, r.Message);
        Assert.Equal(("POST", $"/api/v1/races/{uid}/publish", SendKey), (fake.Seen[0].Method, fake.Seen[0].Path, fake.Seen[0].Key));
        string stored = File.ReadAllText(Path.Combine(dir.Path, CentralSecretStore.FileName));
        Assert.DoesNotContain(SendKey, stored, StringComparison.Ordinal);

        var denied = await CentralRaceClient.PublishAsync(Sync(dir, new Fake(_ => Json(HttpStatusCode.Forbidden, ""))), Url, uid!, body!);
        Assert.False(denied.Ok);
        Assert.Contains("yetkisi yok", denied.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Kesinti_bir_kez_yinelenir_basarisizlik_basari_gosterilmez()
    {
        using var dir = new TempDir();
        await using var rt = Ready(dir);
        var (uid, body, _) = rt.BuildCentralPublish();
        var flaky = new Fake(n => n == 1 ? throw new HttpRequestException("kesildi") : Json(HttpStatusCode.OK, "{\"ok\":true,\"changed\":false,\"revision\":4,\"existing\":null,\"problems\":[]}"));
        var r = await CentralRaceClient.PublishAsync(Sync(dir, flaky), Url, uid!, body!);
        Assert.True(r.Ok);
        Assert.Equal(4, r.Revision);
        Assert.Equal(2, flaky.Seen.Count);
        Assert.Equal(flaky.Seen[0].Body, flaky.Seen[1].Body);   // aynı kimlik, aynı içerik

        var dead = new Fake(_ => throw new HttpRequestException("kapalı"));
        r = await CentralRaceClient.PublishAsync(Sync(dir, dead), Url, uid!, body!);
        Assert.False(r.Ok);
        Assert.Equal(2, dead.Seen.Count);
        r = await CentralRaceClient.PublishAsync(Sync(dir, new Fake(_ => Json(HttpStatusCode.OK, "<html>vekil</html>"))), Url, uid!, body!);
        Assert.False(r.Ok);
        var refused = await CentralRaceClient.PublishAsync(Sync(dir, new Fake(_ => Json(HttpStatusCode.Conflict,
            "{\"ok\":false,\"changed\":true,\"revision\":0,\"existing\":null,\"problems\":[{\"where\":\"10K / 5K\",\"text\":\"devre dışı\"}],\"error\":\"x\"}"))), Url, uid!, body!);
        Assert.False(refused.Ok);
        Assert.Equal(new RaceSendProblem("10K / 5K", "devre dışı"), Assert.Single(refused.Problems));
    }

    [Fact]
    public async Task Sunucu_durumu_alindi_ve_bekleyeni_ayirir()
    {
        using var dir = new TempDir();
        string json = JsonSerializer.Serialize(new { state = "active", revision = 2, published = true, computers = new[]
        {
            new { computerUid = Pc1, name = "SAHA-1", connection = "online", task = "received", lastHeartbeatUtc = "2026-12-11T10:00:00Z" },
            new { computerUid = Pc2, name = "SAHA-2", connection = "offline", task = "waiting", lastHeartbeatUtc = "2026-12-11T09:00:00Z" },
        } });
        var s = await CentralRaceClient.RaceStatusAsync(Sync(dir, new Fake(_ => Json(HttpStatusCode.OK, json))), Url, Pc1);
        Assert.True(s.Ok, s.Message);
        Assert.Equal(["received", "waiting"], s.Computers.Select(c => c.Task));
        Assert.False((await CentralRaceClient.RaceStatusAsync(Sync(dir, new Fake(_ => Json(HttpStatusCode.NotFound, "{\"error\":\"yok\"}"))), Url, Pc1)).Ok);
    }
}
