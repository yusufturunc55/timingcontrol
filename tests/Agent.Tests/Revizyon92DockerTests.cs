using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using App.Tests;
using Timing.Protocol;
using Ybt.Agent.Core;
using Ybt.Agent.Core.Ipc;
using Ybt.Agent.Core.Readers;

namespace Agent.Tests;

/// <summary>
/// Revizyon 92: GERÇEK Docker ybt-test (PostgreSQL) ↔ gerçek Agent kodu: saha chip okumaları → yerel kayıt → merkeze otomatik aktarım → YBT.exe'nin
/// yarış anahtarıyla okuması. Sunucu kesintisi gerçek (Nginx konteyneri durdurulur): okumalar beklemede kalır, Nginx açılınca kendiliğinden gider,
/// mükerrer oluşmaz. Reader SAHTE (127.0.0.1 veri portu) — gerçek donanım DEĞİL. Ortam değişkenleri <c>tools\docker-testleri.ps1</c> 5i
/// (YBT_R92_URL, YBT_R92_ADMIN_USER, YBT_R92_ADMIN_PASS_FILE, YBT_R92_NGINX); yoksa denetimsiz geçer.
/// </summary>
[Collection(ReaderClockTimingCollection.Name)]
public sealed class Revizyon92DockerTests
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

    private static async Task<T> Until<T>(Func<Task<T>> get, Func<T, bool> ok, int seconds, string what, Func<T, string>? show = null)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            var v = await get();
            if (ok(v)) return v;
            Assert.True(DateTime.UtcNow < end, "Beklenen durum oluşmadı: " + what + " — son: " + (show is null ? v?.ToString() : show(v)));
            await Task.Delay(400);
        }
    }

    private static void Docker(string args)
    {
        using var p = Process.Start(new ProcessStartInfo("docker", args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        p.WaitForExit(60000);
    }

    [Fact]
    public async Task Gercek_Docker_saha_okumalari_postgresqle_aktarilir_kesintide_bekler_mukerrer_olmaz()
    {
        string? url = Env("YBT_R92_URL"), user = Env("YBT_R92_ADMIN_USER"), passFile = Env("YBT_R92_ADMIN_PASS_FILE"), nginx = Env("YBT_R92_NGINX");
        if (url is null || user is null || passFile is null || nginx is null) return; // Docker testi tools\docker-testleri.ps1 ile çalışır.

        using var admin = new Api(url);
        await admin.Ok(HttpMethod.Post, "/api/v1/auth/login", new { userName = user, password = File.ReadAllText(passFile).Trim() });
        string tag = DateTime.Now.ToString("HHmmss");
        foreach (var r in (await admin.Ok(HttpMethod.Get, "/api/v1/races")).AsArray().Where(r => r!["state"]!.GetValue<string>() is "active" or "running"))
            await admin.Ok(HttpMethod.Post, $"/api/v1/races/{r!["id"]}/state", new { state = r["state"]!.GetValue<string>() == "active" ? "stored" : "finished", rowVersion = r["rowVersion"]!.GetValue<int>() });

        using var data = new Revizyon71AgentTests.DataPort();
        var pc = await admin.Ok(HttpMethod.Post, "/api/v1/computers", new { name = "R92-PC-" + tag, address = "", description = "Revizyon 92 Docker testi" });
        long pcId = pc["id"]!.GetValue<long>();
        string pcUid = (await admin.Ok(HttpMethod.Get, "/api/v1/computers")).AsArray().Single(x => x!["id"]!.GetValue<long>() == pcId)!["deviceUid"]!.GetValue<string>();

        // Veri portu olarak 9999 (IPICO kontrol portu) kabul edilmez.
        var (badCode, bad) = await admin.Send(HttpMethod.Post, "/api/v1/readers", new { name = "R92-BAD-" + tag, ip = "127.0.0.1", tcpPort = 9999, computerId = pcId, connectionMethod = "field_computer", description = "" });
        Assert.Equal(400, badCode);
        Assert.Contains("kontrol", bad!["error"]!.GetValue<string>(), StringComparison.Ordinal);
        // Revizyon 94: önce YANLIŞ (dinlemeyen) port — sonra Web Admin API'siyle düzeltilir; Agent yeniden başlatılmadan güncel portu almalı.
        int closedPort = TestPorts.ClosedPort();
        var rd = await admin.Ok(HttpMethod.Post, "/api/v1/readers", new { name = "R92-RD-" + tag, ip = "127.0.0.1", tcpPort = closedPort, computerId = pcId, connectionMethod = "field_computer", description = "" });
        long rdId = rd["id"]!.GetValue<long>();
        string rdUid = (await admin.Ok(HttpMethod.Get, "/api/v1/readers")).AsArray().Single(x => x!["id"]!.GetValue<long>() == rdId)!["deviceUid"]!.GetValue<string>();

        string uid = Guid.NewGuid().ToString("D");
        object P(string p, string n, string role, double m) => new { uid = uid + "/" + p, name = n, role, meters = m };
        var race = new
        {
            name = "R92 " + tag, date = "2026-12-15", organization = "", officialStart = false, checkOnly = false,
            distances = new object[] { new { uid = uid + "/d1", name = "10K", meters = 10000.0, sharedStartFinish = true, points = new[] { P("p1", "Start / Finish", "start", 0), P("p2", "4K", "checkpoint", 4000), P("p1", "Start / Finish", "finish", 10000) } } },
            assignments = new object[]
            {
                new { pointUid = uid + "/p2", computerUid = pcUid, computerName = "SAHA", readers = new[] { new { uid = rdUid, name = "RD" } } },
                new { pointUid = uid + "/p1", computerUid = "", computerName = "Ana makine", readers = Array.Empty<object>() },
            },
        };
        using var ybt = new Api(url, (await admin.Ok(HttpMethod.Post, "/api/v1/api-keys", new { name = "R92-ybt-" + tag, publishOnly = true }))["secret"]!.GetValue<string>());
        await ybt.Ok(HttpMethod.Post, $"/api/v1/races/{uid}/publish", race);

        await using var root = new Field(url);
        root.Start();
        await root.PairAsync((await admin.Ok(HttpMethod.Post, $"/api/v1/computers/{pcId}/pairing-code"))["code"]!.GetValue<string>());
        static string Show(AgentStatus s) => $"okunan {s.ChipCount}, aktarılan {s.SentCount}, bekleyen {s.PendingCount}, \"{s.TransferMessage}\", " +
                                             string.Join(" | ", s.Readers.Select(r => $"{r.Name} {r.Color} {r.StatusText}"));
        var refused = await Until(root.Status, s => s.Task is not null && s.Readers.Count == 1 && s.Readers[0].StatusText.StartsWith("VERİ PORTU BAĞLANTIYI REDDETTİ", StringComparison.Ordinal), 60, "bağlantı reddi metni", Show);
        Assert.Equal($"Bağlantı reddedildi (127.0.0.1:{closedPort})", refused.Readers[0].ConnectionText);
        int rowVersion = (await admin.Ok(HttpMethod.Get, "/api/v1/readers")).AsArray().Single(x => x!["id"]!.GetValue<long>() == rdId)!["rowVersion"]!.GetValue<int>();
        await admin.Ok(HttpMethod.Put, $"/api/v1/readers/{rdId}", new { name = "R92-RD-" + tag, ip = "127.0.0.1", tcpPort = data.Port, computerId = pcId, connectionMethod = "field_computer", description = "", rowVersion });
        await Until(root.Status, s => s.Readers.Count == 1 && s.Readers[0].Connected, 60, "port düzeltilince otomatik bağlantı", Show);
        Assert.Equal($"Chip veri bağlantısı var (127.0.0.1:{data.Port})", (await root.Status()).Readers[0].ConnectionText);

        var t0 = new DateTime(2026, 12, 15, 10, 30, 0);
        string L(string chip, int ms) => IpicoLineBuilder.BuildTagLine(0, chip, 1, 1, t0.AddMilliseconds(ms));
        data.Send(L("058003700001", 0));
        data.Send(L("058003700002", 1250));
        await Until(root.Status, s => s.ChipCount == 2 && s.SentCount == 2 && s.PendingCount == 0, 60, "ilk aktarım", Show);

        async Task<JsonArray> Reads() => (await ybt.Ok(HttpMethod.Get, $"/api/v1/races/{uid}/reads?after=0"))["reads"]!.AsArray();
        var reads = await Reads();
        Assert.Equal(2, reads.Count);
        Assert.Equal(L("058003700001", 0), reads[0]!["rawLine"]!.GetValue<string>());          // ham satır değişmeden PostgreSQL'de
        Assert.Equal("2026-12-15 10:30:01.250", reads[1]!["readerTime"]!.GetValue<string>());   // milisaniye korunur
        Assert.All(reads, r => Assert.Equal(uid + "/p2", r!["pointUid"]!.GetValue<string>()));
        Assert.All(reads, r => Assert.Equal("R92-PC-" + tag, r!["computerName"]!.GetValue<string>()));

        // Gerçek sunucu kesintisi: Nginx durdurulur → okumalar yerelde, bekleyen artar, aktarılan artmaz; reader bağlı kalır.
        Docker("stop " + nginx);
        try
        {
            data.Send(L("058003700003", 2500));
            data.Send(L("058003700004", 3750));
            var s = await Until(root.Status, x => x.ChipCount == 4 && x.PendingCount == 2, 60, "kesintide bekleme", Show);
            Assert.Equal(2, s.SentCount);
            Assert.True(s.Readers[0].Connected);
        }
        finally
        {
            Docker("start " + nginx);
        }
        // Bağlantı gelince kullanıcı işlemi olmadan aktarılır; aynı satır yeniden okunsa da sunucuda tek kayıt.
        data.Send(L("058003700001", 0));
        await Until(root.Status, x => x.ChipCount == 5 && x.SentCount == 5 && x.PendingCount == 0, 120, "kesinti sonrası aktarım", Show);
        reads = await Reads();
        Assert.Equal(4, reads.Count);
        Assert.Equal(reads.Select(r => r!["seq"]!.GetValue<long>()).Order(), reads.Select(r => r!["seq"]!.GetValue<long>()));

        foreach (var r in (await admin.Ok(HttpMethod.Get, "/api/v1/races")).AsArray().Where(r => r!["raceUid"]!.GetValue<string>() == uid && r["state"]!.GetValue<string>() == "active"))
            await admin.Ok(HttpMethod.Post, $"/api/v1/races/{r!["id"]}/state", new { state = "stored", rowVersion = r["rowVersion"]!.GetValue<int>() });
    }

    private sealed class Field(string url) : IAsyncDisposable
    {
        private readonly TempRoot _root = new();
        private AgentRuntime? _agent;
        public AgentPipeClient Client { get; private set; } = null!;

        public void Start()
        {
            string pipe = "YBT.Agent.r92." + Guid.NewGuid().ToString("N");
            _agent = new AgentRuntime(new AgentOptions
            {
                Root = _root.Path, PipeName = pipe, ConsoleMode = true, Machine = new FakeMachine(), HeartbeatInterval = TimeSpan.FromSeconds(1), CentralTimeout = TimeSpan.FromSeconds(3),
                Readers = new AgentReaderOptions { TimeSource = new Revizyon71AgentTests.Ntp(), LocalAddresses = () => [], ReconnectBackoff = [TimeSpan.FromSeconds(1)] },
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

        public async ValueTask DisposeAsync()
        {
            if (_agent is not null) await _agent.DisposeAsync();
            _root.Dispose();
        }
    }
}
