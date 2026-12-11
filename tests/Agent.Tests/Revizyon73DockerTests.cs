using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using App.Tests;
using Ybt.Agent.Core;
using Ybt.Agent.Core.Ipc;
using Ybt.Agent.Core.Readers;

namespace Agent.Tests;

/// <summary>
/// Revizyon 73: GERÇEK Docker ybt-test ↔ gerçek Agent kodu. "Yarışı Sunucuya Gönder" (races:publish) → görevler dağıtılır → Agent kendiliğinden alır ve
/// onaylar; yinelenen gönderim, güncelleme, kapalı bilgisayar, çakışma, yetkisiz erişim, süren yarış. Reader YOK (dinlemeyen 127.0.0.1 portu).
/// Ortam değişkenlerini <c>tools\docker-testleri.ps1</c> verir (YBT_R73_URL, YBT_R73_ADMIN_USER, YBT_R73_ADMIN_PASS_FILE); yoksa denetimsiz geçer.
/// </summary>
[Collection(ReaderClockTimingCollection.Name)]
public sealed class Revizyon73DockerTests
{
    private static string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;

    private sealed class Api(string url, string? bearer = null) : IDisposable
    {
        private readonly HttpClient _http = new(new HttpClientHandler { CookieContainer = new CookieContainer(), UseCookies = true }) { BaseAddress = new Uri(url), Timeout = TimeSpan.FromSeconds(20) };

        public async Task<(int Code, JsonNode? Body)> Send(HttpMethod method, string path, object? body = null)
        {
            using var req = new HttpRequestMessage(method, path);
            req.Headers.Add("X-YBT-Istek", "1");
            if (bearer is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            if (body is not null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var res = await _http.SendAsync(req);
            string text = await res.Content.ReadAsStringAsync();
            return ((int)res.StatusCode, text.Length > 0 && text[0] is '{' or '[' ? JsonNode.Parse(text) : null);
        }

        public async Task<JsonNode> Ok(HttpMethod method, string path, object? body = null)
        {
            var (code, node) = await Send(method, path, body);
            Assert.True(code == 200, $"{method} {path} → {code} {node}");
            return node!;
        }

        public void Dispose() => _http.Dispose();
    }

    private static async Task<T> Until<T>(Func<Task<T>> get, Func<T, bool> ok, int seconds, string what)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            var v = await get();
            if (ok(v)) return v;
            Assert.True(DateTime.UtcNow < end, "Beklenen durum oluşmadı: " + what + " — son: " + v);
            await Task.Delay(400);
        }
    }

    private sealed class Field(string url) : IAsyncDisposable
    {
        private readonly TempRoot _root = new();
        private AgentRuntime? _agent;
        public AgentPipeClient Client { get; private set; } = null!;

        public void Start()
        {
            string pipe = "YBT.Agent.r73." + Guid.NewGuid().ToString("N");
            _agent = new AgentRuntime(new AgentOptions
            {
                Root = _root.Path, PipeName = pipe, ConsoleMode = true, Machine = new FakeMachine(), HeartbeatInterval = TimeSpan.FromSeconds(1),
                Readers = new AgentReaderOptions { TimeSource = new Revizyon71AgentTests.Ntp(), LocalAddresses = () => [], ReconnectBackoff = [TimeSpan.FromSeconds(2)] },
            });
            _agent.Start();
            Client = new AgentPipeClient(pipe);
        }

        public async Task PairAsync(string code)
        {
            Assert.True((await Client.SendAsync(AgentOps.SetServer, new ServerArgs(url, true))).Ok);
            var r = await Client.SendAsync(AgentOps.Pair, new PairArgs(code));
            Assert.True(r.Ok, r.Error);
        }

        public async Task<AgentStatus> Status() => (await Client.StatusAsync()).Status!;

        public async Task StopAsync()
        {
            if (_agent is not null) await _agent.DisposeAsync();
            _agent = null;
        }

        public async ValueTask DisposeAsync()
        {
            await StopAsync();
            _root.Dispose();
        }
    }

    [Fact]
    public async Task Gercek_Docker_yarisi_gonder_gorevler_dagitilir_alindi_onayi_gelir()
    {
        string? url = Env("YBT_R73_URL"), user = Env("YBT_R73_ADMIN_USER"), passFile = Env("YBT_R73_ADMIN_PASS_FILE");
        if (url is null || user is null || passFile is null) return; // Docker testi tools\docker-testleri.ps1 ile çalışır.

        using var admin = new Api(url);
        await admin.Ok(HttpMethod.Post, "/api/v1/auth/login", new { userName = user, password = File.ReadAllText(passFile).Trim() });
        string tag = DateTime.Now.ToString("HHmmss");
        async Task<JsonArray> Races() => (await admin.Ok(HttpMethod.Get, "/api/v1/races")).AsArray();
        async Task Finish(Func<JsonNode, bool> which)
        {
            foreach (var r in (await Races()).Where(r => r!["state"]!.GetValue<string>() is "active" or "running" && which(r!)))
                await admin.Ok(HttpMethod.Post, $"/api/v1/races/{r!["id"]}/state", new { state = r["state"]!.GetValue<string>() == "active" ? "stored" : "finished", rowVersion = r["rowVersion"]!.GetValue<int>() });
        }
        await Finish(_ => true);   // yalnızca ybt-test: önceki testten kalan etkin test yarışı

        async Task<(long Id, string Uid)> Pc(string name)
        {
            var p = await admin.Ok(HttpMethod.Post, "/api/v1/computers", new { name = name + tag, address = "", description = "Revizyon 73 Docker testi" });
            long id = p["id"]!.GetValue<long>();
            return (id, (await admin.Ok(HttpMethod.Get, "/api/v1/computers")).AsArray().Single(x => x!["id"]!.GetValue<long>() == id)!["deviceUid"]!.GetValue<string>());
        }
        async Task<(long Id, string Uid)> Rd(string name, long pc)
        {
            var r = await admin.Ok(HttpMethod.Post, "/api/v1/readers", new { name = name + tag, ip = "127.0.0.1", tcpPort = TestPorts.ClosedPort(), computerId = pc, connectionMethod = "field_computer", description = "" });
            long id = r["id"]!.GetValue<long>();
            return (id, (await admin.Ok(HttpMethod.Get, "/api/v1/readers")).AsArray().Single(x => x!["id"]!.GetValue<long>() == id)!["deviceUid"]!.GetValue<string>());
        }
        async Task<string> Code(long pc) => (await admin.Ok(HttpMethod.Post, $"/api/v1/computers/{pc}/pairing-code"))["code"]!.GetValue<string>();
        async Task<string> Key(object o) => (await admin.Ok(HttpMethod.Post, "/api/v1/api-keys", o))["secret"]!.GetValue<string>();
        var pc1 = await Pc("R73-A-");
        var pc2 = await Pc("R73-B-");
        var pc3 = await Pc("R73-C-");
        var r1 = await Rd("R73-RD1-", pc1.Id);
        var r2 = await Rd("R73-RD2-", pc1.Id);
        var r3 = await Rd("R73-RD3-", pc2.Id);

        string uid = Guid.NewGuid().ToString("D");
        object Race(string name, bool check = false, bool started = false, string? pc2Point = null, string? bad = null, string? id = null, string date = "2026-12-20")
        {
            id ??= uid;
            object P(string p, string n, string role, double m) => new { uid = id + "/" + p, name = n, role, meters = m };
            return new
            {
                name, date, organization = "", officialStart = started, checkOnly = check,
                distances = new object[]
                {
                    new { uid = id + "/d1", name = "42K", meters = 42195.0, sharedStartFinish = true, points = new[] { P("p1", "Start / Finish", "start", 0), P("p2", "5K", "checkpoint", 5000), P("p3", "15K", "checkpoint", 15000), P("p1", "Start / Finish", "finish", 42195) } },
                    new { uid = id + "/d2", name = "21K", meters = 21097.5, sharedStartFinish = true, points = new[] { P("p1", "Start / Finish", "start", 0), P("p2", "5K", "checkpoint", 5000), P("p1", "Start / Finish", "finish", 21097.5) } },
                },
                assignments = new object[]
                {
                    new { pointUid = id + "/p2", computerUid = pc1.Uid, computerName = "A", readers = new[] { new { uid = r1.Uid, name = "RD1" }, new { uid = r2.Uid, name = "RD2" } } },
                    new { pointUid = id + "/" + (pc2Point ?? "p3"), computerUid = pc2.Uid, computerName = "B", readers = new[] { new { uid = bad ?? r3.Uid, name = "RD3" } } },
                    new { pointUid = id + "/p1", computerUid = "", computerName = "Ana makine", readers = Array.Empty<object>() },
                },
            };
        }
        string path = $"/api/v1/races/{uid}/publish";

        // 1) Yetki: okuma ve eski aktarım anahtarı gönderemez; sonda kayıt yok.
        using var readApi = new Api(url, await Key(new { name = "R73-oku-" + tag, allowRaces = false }));
        using var oldApi = new Api(url, await Key(new { name = "R73-eski-" + tag, allowRaces = true }));
        using var ybt = new Api(url, await Key(new { name = "R73-gonder-" + tag, publishOnly = true }));
        using var wrong = new Api(url, "ybt_yok");
        Assert.Equal(403, (await readApi.Send(HttpMethod.Post, path, Race("X"))).Code);
        Assert.Equal(403, (await oldApi.Send(HttpMethod.Post, path, Race("X"))).Code);
        Assert.Equal(401, (await wrong.Send(HttpMethod.Post, path, Race("X"))).Code);
        Assert.Equal(403, (await ybt.Send(HttpMethod.Get, "/api/v1/inventory/snapshot")).Code);

        // 2) Hatalı / kısmi gönderim ve ön kontrol hiçbir şey yazmaz.
        var (code, refused) = await ybt.Send(HttpMethod.Post, path, Race("R73", bad: r1.Uid));   // RD1 başka bilgisayarın
        Assert.Equal(409, code);
        Assert.NotEmpty(refused!["problems"]!.AsArray());
        Assert.Empty((await ybt.Ok(HttpMethod.Post, path, Race("R73", check: true)))["problems"]!.AsArray());
        Assert.DoesNotContain(await Races(), r => r!["raceUid"]!.GetValue<string>() == uid);

        // 3) Açık bilgisayar (A) eşleşmiş, B kapalı / eşleşmemiş, C yarışta yok. Kapalı bilgisayar göndermeyi ENGELLEMEZ.
        await using var a = new Field(url);
        await using var c = new Field(url);
        a.Start();
        c.Start();
        await a.PairAsync(await Code(pc1.Id));
        await c.PairAsync(await Code(pc3.Id));
        await Until(a.Status, s => s.PairingState == "Paired", 20, "A eşleşme");
        var sent = await ybt.Ok(HttpMethod.Post, path, Race("R73 MARATONU " + tag));
        Assert.Equal(1, sent["revision"]!.GetValue<int>());
        var status = await Until(a.Status, s => s.Task is not null, 30, "A görevi");
        Assert.Equal("R73 MARATONU " + tag, status.Task!.RaceName);
        Assert.Equal(["42K", "21K"], status.Task.Distances);
        Assert.Equal(["5K"], status.Task.Points);
        Assert.Equal(2, status.Readers.Count);
        Assert.Equal("R73-A-" + tag, status.CentralComputerName);
        async Task<JsonNode> Server() => await ybt.Ok(HttpMethod.Get, $"/api/v1/races/{uid}/status");
        static string TaskOf(JsonNode s, string pc) => s["computers"]!.AsArray().Single(x => x!["computerUid"]!.GetValue<string>() == pc)!["task"]!.GetValue<string>();
        var st = await Until(Server, s => TaskOf(s, pc1.Uid) == "received", 30, "A alındı onayı");
        Assert.Equal("waiting", TaskOf(st, pc2.Uid));
        Assert.Null((await c.Status()).Task);   // yarışta olmayan bilgisayara görev gitmez

        // 4) Yeniden gönderme: mükerrer yok, revizyon aynı. Web Admin listesinde tek kayıt, dağıtım ayrıntısıyla.
        for (int i = 0; i < 2; i++)
        {
            var again = await ybt.Ok(HttpMethod.Post, path, Race("R73 MARATONU " + tag));
            Assert.False(again["changed"]!.GetValue<bool>());
            Assert.Equal(1, again["revision"]!.GetValue<int>());
        }
        var row = Assert.Single(await Races(), r => r!["raceUid"]!.GetValue<string>() == uid)!;
        Assert.Equal(2, row["computers"]!.AsArray().Count);
        Assert.Equal("active", row["state"]!.GetValue<string>());

        // 5) Güncelleme → yeni revizyon; açık Client kendiliğinden yenilenir.
        var upd = await ybt.Ok(HttpMethod.Post, path, Race("R73 YENİ AD " + tag));
        Assert.Equal(2, upd["revision"]!.GetValue<int>());
        await Until(a.Status, s => s.Task?.RaceName == "R73 YENİ AD " + tag, 30, "A güncelleme");
        await Until(Server, s => TaskOf(s, pc1.Uid) == "received", 30, "A yeni revizyon onayı");

        // 6) Kapalı bilgisayar sonradan açılır → görevi alır.
        await using var b = new Field(url);
        b.Start();
        await b.PairAsync(await Code(pc2.Id));
        var bs = await Until(b.Status, s => s.Task is not null, 30, "B görevi");
        Assert.Equal(["15K"], bs.Task!.Points);
        await Until(Server, s => TaskOf(s, pc2.Uid) == "received", 30, "B alındı onayı");
        await a.StopAsync();
        await ybt.Ok(HttpMethod.Post, path, Race("R73 ÜÇÜNCÜ " + tag));
        Assert.NotEqual("received", TaskOf(await Server(), pc1.Uid));   // A kapalı: alındı GÖSTERİLMEZ
        a.Start();
        await Until(a.Status, s => s.Task?.RaceName == "R73 ÜÇÜNCÜ " + tag, 40, "A açılınca yeni görev");
        await Until(Server, s => TaskOf(s, pc1.Uid) == "received", 30, "A üçüncü onay");

        // 7) Başka yarış etkinken ikinci yarış: kontrolsüz değişmez.
        string other = Guid.NewGuid().ToString("D");
        Assert.Equal(409, (await ybt.Send(HttpMethod.Post, $"/api/v1/races/{other}/publish", Race("R73 BAŞKA " + tag, id: other, date: "2027-12-20"))).Code);
        Assert.Equal("active", (await Races()).Single(r => r!["raceUid"]!.GetValue<string>() == uid)!["state"]!.GetValue<string>());

        // 8) Resmi start sonrası: görev değişikliği reddedilir, aynı yapılandırma kabul edilir.
        Assert.Equal(3, (await ybt.Ok(HttpMethod.Post, path, Race("R73 ÜÇÜNCÜ " + tag, started: true)))["revision"]!.GetValue<int>());
        await Until(a.Status, s => s.RaceState == "running", 30, "yarış sürüyor");
        Assert.Equal(409, (await ybt.Send(HttpMethod.Post, path, Race("R73 ÜÇÜNCÜ " + tag, started: true, pc2Point: "p2"))).Code);
        Assert.Equal(["15K"], (await b.Status()).Task!.Points);

        // 9) Biter. Test kayıtları ybt-test'te kalır (silme yok).
        await Finish(r => r["raceUid"]!.GetValue<string>() == uid);
        await Until(a.Status, s => s.Task is null, 30, "görev kalktı");
        foreach (var p in new[] { pc1, pc2, pc3 }) await admin.Send(HttpMethod.Post, $"/api/v1/computers/{p.Id}/unpair");
    }
}
