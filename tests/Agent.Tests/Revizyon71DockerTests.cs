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
/// Revizyon 71: GERÇEK Docker ybt-test (Nginx → YBT.Server → PostgreSQL) ↔ gerçek Agent kodu. Yarış aktarımı (API anahtarı) tek başına görev
/// değiştirmez; yönetici etkinleştirip atayınca Agent görevi ve reader'ı kendiliğinden alır; reader rengi merkezde aynıdır; yarış sürerken eşitleme
/// ve atama değişikliği reddedilir; bağlantı kopunca merkezde siyah. READER SAHTEDİR (127.0.0.1) — gerçek donanım DEĞİLDİR.
/// Ortam değişkenleri <c>tools\docker-testleri.ps1</c> verir (YBT_R71_URL, YBT_R71_ADMIN_USER, YBT_R71_ADMIN_PASS_FILE); yoksa denetimsiz geçer.
/// </summary>
[Collection(ReaderClockTimingCollection.Name)]
public sealed class Revizyon71DockerTests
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

    [Fact]
    public async Task Gercek_Docker_yaris_aktar_etkinlestir_ata_agent_gorevi_alir()
    {
        string? url = Env("YBT_R71_URL"), user = Env("YBT_R71_ADMIN_USER"), passFile = Env("YBT_R71_ADMIN_PASS_FILE");
        if (url is null || user is null || passFile is null) return; // Docker testi tools\docker-testleri.ps1 ile çalışır.

        using var admin = new Api(url);
        await admin.Ok(HttpMethod.Post, "/api/v1/auth/login", new { userName = user, password = File.ReadAllText(passFile).Trim() });
        string tag = DateTime.Now.ToString("HHmmss");
        await using var control = new FakeIpicoControlServer(TimeSpan.FromHours(3) + TimeSpan.FromSeconds(7));
        int port = TestPorts.ClosedPort();
        var pc = await admin.Ok(HttpMethod.Post, "/api/v1/computers", new { name = "R71-SAHA-" + tag, address = "", description = "Revizyon 71 Docker testi" });
        long pcId = pc["id"]!.GetValue<long>();
        var rd = await admin.Ok(HttpMethod.Post, "/api/v1/readers", new { name = "R71-RD-" + tag, ip = "127.0.0.1", tcpPort = port, controlPort = control.Port, computerId = pcId, connectionMethod = "field_computer", description = "" });   // Revizyon 98: reader'ın kendi kontrol portu (sahte IPICO sunucusu) Web Admin kaydında
        string rdUid = (await admin.Ok(HttpMethod.Get, "/api/v1/readers")).AsArray().Single(r => r!["id"]!.GetValue<long>() == rd["id"]!.GetValue<long>())!["deviceUid"]!.GetValue<string>();

        // 1) Yarış aktarımı: yalnız okuma anahtarı reddedilir; yetkili anahtar aktarır. Aktarım etkinleştirmez.
        string raceUid = Guid.NewGuid().ToString("D");
        object Race(string name) => new
        {
            name, date = "2026-12-11", organization = "",
            distances = new[]
            {
                new { uid = raceUid + "/d1", name = "42K", meters = 42195.0, points = new[] { new { uid = raceUid + "/p2", name = "10K KONTROL NOKTASI", role = "checkpoint", meters = 10000.0 }, new { uid = raceUid + "/p1", name = "FINISH", role = "finish", meters = 42195.0 } } },
                new { uid = raceUid + "/d2", name = "15K", meters = 15000.0, points = new[] { new { uid = raceUid + "/p2", name = "10K KONTROL NOKTASI", role = "checkpoint", meters = 10000.0 }, new { uid = raceUid + "/p1", name = "FINISH", role = "finish", meters = 15000.0 } } },
            },
        };
        string readKey = (await admin.Ok(HttpMethod.Post, "/api/v1/api-keys", new { name = "R71-oku-" + tag, allowRaces = false }))["secret"]!.GetValue<string>();
        string raceKey = (await admin.Ok(HttpMethod.Post, "/api/v1/api-keys", new { name = "R71-yaris-" + tag, allowRaces = true }))["secret"]!.GetValue<string>();
        using (var reader = new Api(url, readKey)) Assert.Equal(403, (await reader.Send(HttpMethod.Put, "/api/v1/races/" + raceUid, Race("X"))).Code);
        using var ybt = new Api(url, raceKey);
        await ybt.Ok(HttpMethod.Put, "/api/v1/races/" + raceUid, Race("R71 MARATONU " + tag));
        async Task<JsonNode> RaceNow() => (await admin.Ok(HttpMethod.Get, "/api/v1/races")).AsArray().Single(r => r!["raceUid"]!.GetValue<string>() == raceUid)!;
        var race = await RaceNow();
        Assert.Equal("stored", race["state"]!.GetValue<string>());
        long raceId = race["id"]!.GetValue<long>();

        using var root = new TempRoot();
        string pipe = "YBT.Agent.r71." + Guid.NewGuid().ToString("N");
        await using var agent = new AgentRuntime(new AgentOptions
        {
            Root = root.Path, PipeName = pipe, ConsoleMode = true, HeartbeatInterval = TimeSpan.FromSeconds(1),
            Readers = new AgentReaderOptions { ControlPort = control.Port, TimeSource = new Revizyon71AgentTests.Ntp(), LocalAddresses = () => [], ClockCheckInterval = TimeSpan.FromSeconds(1), ReconnectBackoff = [TimeSpan.FromMilliseconds(300)] },
        });
        agent.Start();
        var client = new AgentPipeClient(pipe);
        async Task<AgentStatus> Status() => (await client.StatusAsync()).Status!;
        async Task<JsonNode> Central() => (await ybt.Ok(HttpMethod.Get, "/api/v1/inventory/status"))["readers"]!.AsArray().Single(r => r!["deviceUid"]!.GetValue<string>() == rdUid)!["status"]!;
        Assert.True((await client.SendAsync(AgentOps.SetServer, new ServerArgs(url, true))).Ok);
        string code = (await admin.Ok(HttpMethod.Post, $"/api/v1/computers/{pcId}/pairing-code"))["code"]!.GetValue<string>();
        var pair = await client.SendAsync(AgentOps.Pair, new PairArgs(code));
        Assert.True(pair.Ok, pair.Error);

        // 2) Etkinleştirilmemiş yarış saha görevini değiştirmez; atanmış reader yine de görünür ve SİYAHTIR.
        var s = await Until(Status, x => x.Readers.Count == 1, 30, "reader ataması");
        Assert.Null(s.Task);
        Assert.Equal("black", s.Readers[0].Color);

        // 3) Yönetici atar + etkinleştirir → Agent kendiliğinden alır.
        await admin.Ok(HttpMethod.Post, $"/api/v1/races/{raceId}/assignments", new { pointUid = raceUid + "/p2", computerId = pcId });
        Assert.Null((await Status()).Task);
        race = await RaceNow();
        await admin.Ok(HttpMethod.Post, $"/api/v1/races/{raceId}/state", new { state = "active", rowVersion = race["rowVersion"]!.GetValue<int>() });
        s = await Until(Status, x => x.Task is not null, 30, "yarış görevi");
        Assert.Equal("R71 MARATONU " + tag, s.Task!.RaceName);
        Assert.Equal(["42K", "15K"], s.Task.Distances);
        Assert.Equal(["10K KONTROL NOKTASI"], s.Task.Points);

        // 4) Etkin yarışa yeniden aktarım reddedilir (son aktarılan yarış görevi değiştiremez).
        Assert.Equal(409, (await ybt.Send(HttpMethod.Put, "/api/v1/races/" + raceUid, Race("BAŞKA AD"))).Code);

        // 5) Reader bağlanır → KIRMIZI (saat +7 sn); merkez aynı rengi gösterir; eşitlenince YEŞİL.
        var data = new Revizyon71AgentTests.DataPort(port);
        await Until(Status, x => x.Readers[0] is { Color: "red", NeedsSync: true }, 40, "kırmızı");
        await Until(Central, x => x["color"]!.GetValue<string>() == "red", 20, "merkez kırmızı");
        var sync = await client.SendAsync(AgentOps.SyncReader, new SyncReaderArgs(rdUid));
        Assert.True(sync.Ok, sync.Error);
        await Until(Status, x => x.Readers[0].Color == "green", 30, "yeşil");
        await Until(Central, x => x["color"]!.GetValue<string>() == "green", 20, "merkez yeşil");

        // 6) Resmi start → yarış sürüyor: saat eşitleme ve atama kaldırma reddedilir.
        Assert.True((await ybt.Ok(HttpMethod.Post, $"/api/v1/races/{raceUid}/started"))["changed"]!.GetValue<bool>());
        await Until(Status, x => x.RaceState == "running", 30, "yarış sürüyor");
        await control.ShiftAsync(TimeSpan.FromSeconds(4));
        s = await Until(Status, x => x.Readers[0].Color == "red", 30, "yarışta kırmızı");
        Assert.False(s.Readers[0].CanSync);
        Assert.False((await client.SendAsync(AgentOps.SyncReader, new SyncReaderArgs(rdUid))).Ok);
        race = await RaceNow();
        long assignment = race["points"]!.AsArray().SelectMany(p => p!["assignments"]!.AsArray()).Single()!["id"]!.GetValue<long>();
        Assert.NotEqual(200, (await admin.Send(HttpMethod.Delete, $"/api/v1/races/{raceId}/assignments/{assignment}")).Code);

        // 7) Reader koptu → her iki tarafta SİYAH.
        data.Dispose();
        await Until(Status, x => x.Readers[0].Color == "black", 30, "siyah");
        await Until(Central, x => x["color"]!.GetValue<string>() == "black", 20, "merkez siyah");

        // 8) Yarış biter → görev kalkar. Test kayıtları ybt-test'te kalır (silme yok).
        race = await RaceNow();
        await admin.Ok(HttpMethod.Post, $"/api/v1/races/{raceId}/state", new { state = "finished", rowVersion = race["rowVersion"]!.GetValue<int>() });
        await Until(Status, x => x.Task is null, 30, "görev kalktı");
        await admin.Send(HttpMethod.Post, $"/api/v1/computers/{pcId}/unpair");
    }
}
