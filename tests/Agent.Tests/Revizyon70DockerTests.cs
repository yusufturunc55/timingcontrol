using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ybt.Agent.Core;
using Ybt.Agent.Core.Ipc;
using Ybt.Agent.Core.Pairing;
using Ybt.Agent.Core.Security;

namespace Agent.Tests;

/// <summary>
/// Revizyon 70: GERÇEK uçtan uca deneme — gerçek <c>YBT.Agent.exe</c> süreci (konsol kipi, geçici veri klasörü) ↔ gerçek Docker ybt-test
/// (Nginx → YBT.Server → PostgreSQL, 127.0.0.1). Web Admin işlemleri test yöneticisiyle API üzerinden. Sıra: geçersiz kod, eşleştirme,
/// heartbeat (Web Admin çevrimiçi + makine adı / IP / Agent sürümü), kullanılmış kodun yeniden reddi, atanmış reader, bağlantı kesilmesi
/// (Agent durdu → 30 sn sonra çevrimdışı), yeniden bağlanma (kod istemeden), başka bilgisayar kaydı için kod, eşleştirmeyi kaldırma
/// (Agent anahtarı siler, yeni kod gerekir), isteğe bağlı süresi dolmuş kod (<c>YBT_R70_SURE_DOLUMU=1</c>; 10 dk bekler).
/// Ortam değişkenleri <c>tools\docker-testleri.ps1</c> verir: YBT_R70_URL, YBT_R70_ADMIN_USER, YBT_R70_ADMIN_PASS_FILE. Yoksa denetimsiz geçer.
/// Oluşturulan test bilgisayarları "R70-…" adıyla ybt-test veritabanında kalır (silme yok — veri koruma kuralı).
/// </summary>
public sealed class Revizyon70DockerTests
{
    private static string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;

    private sealed class Admin : IDisposable
    {
        private readonly HttpClient _http;

        public Admin(string url)
        {
            _http = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer(), UseCookies = true }) { BaseAddress = new Uri(url), Timeout = TimeSpan.FromSeconds(20) };
        }

        public async Task<(int Code, JsonNode? Body)> SendAsync(HttpMethod method, string path, object? body = null)
        {
            using var req = new HttpRequestMessage(method, path);
            req.Headers.Add("X-YBT-Istek", "1");
            if (body is not null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var res = await _http.SendAsync(req);
            string text = await res.Content.ReadAsStringAsync();
            return ((int)res.StatusCode, text.Length > 0 ? JsonNode.Parse(text) : null);
        }

        public async Task<JsonNode> ComputerAsync(long id)
        {
            var (code, list) = await SendAsync(HttpMethod.Get, "/api/v1/computers");
            Assert.Equal(200, code);
            return list!.AsArray().Single(c => c!["id"]!.GetValue<long>() == id)!;
        }

        public void Dispose() => _http.Dispose();
    }

    private static async Task<AgentStatus> WaitAsync(string pipe, Func<AgentStatus, bool> ok, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        AgentStatus? last = null;
        while (DateTime.UtcNow < until)
        {
            var (s, _) = await new AgentPipeClient(pipe).StatusAsync();
            if (s is not null)
            {
                last = s;
                if (ok(s)) return s;
            }
            await Task.Delay(300);
        }
        return last ?? throw new TimeoutException("Agent durumu alınamadı.");
    }

    private static async Task<JsonNode> WaitLinkAsync(Admin admin, long id, string connection, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        JsonNode pc;
        do
        {
            pc = await admin.ComputerAsync(id);
            if (pc["link"]!["connection"]!.GetValue<string>() == connection) return pc;
            await Task.Delay(1000);
        }
        while (DateTime.UtcNow < until);
        return pc;
    }

    private static async Task StopAsync(Process agent)
    {
        if (agent.HasExited) return;
        await agent.StandardInput.WriteLineAsync("stop");
        await agent.StandardInput.FlushAsync();
        if (!agent.WaitForExit(20_000)) agent.Kill(entireProcessTree: true);
    }

    [Fact]
    public async Task Gercek_Docker_eslestirme_heartbeat_kopma_yeniden_baglanma_kaldirma()
    {
        string? url = Env("YBT_R70_URL");
        string? user = Env("YBT_R70_ADMIN_USER");
        string? passFile = Env("YBT_R70_ADMIN_PASS_FILE");
        if (url is null || user is null || passFile is null) return; // Docker testi tools\docker-testleri.ps1 ile çalışır.

        using var admin = new Admin(url);
        var (login, _) = await admin.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new { userName = user, password = File.ReadAllText(passFile).Trim() });
        Assert.Equal(200, login);

        string tag = DateTime.Now.ToString("HHmmss");
        var (c1, pc) = await admin.SendAsync(HttpMethod.Post, "/api/v1/computers", new { name = "R70-SAHA-" + tag, address = "", description = "Revizyon 70 Docker testi" });
        Assert.Equal(200, c1);
        long pcId = pc!["id"]!.GetValue<long>();
        string pcUid = pc["deviceUid"]!.GetValue<string>();
        var (c2, other) = await admin.SendAsync(HttpMethod.Post, "/api/v1/computers", new { name = "R70-BASKA-" + tag, address = "", description = "" });
        Assert.Equal(200, c2);
        long otherId = other!["id"]!.GetValue<long>();
        var (c3, _) = await admin.SendAsync(HttpMethod.Post, "/api/v1/readers", new { name = "R70-RD-" + tag, ip = "192.0.2.70", tcpPort = 10000, computerId = pcId, connectionMethod = "field_computer", description = "" });
        Assert.Equal(200, c3);
        Assert.Equal("unpaired", (await admin.ComputerAsync(pcId))["link"]!["connection"]!.GetValue<string>());

        using var t = new TempRoot();
        string pipe = "YBT.Agent.r70." + Guid.NewGuid().ToString("N");
        var agent = AgentExe.StartConsole(t.Path, pipe);
        try
        {
            var s = await WaitAsync(pipe, x => x.AgentId.Length > 0, TimeSpan.FromSeconds(20));
            var client = new AgentPipeClient(pipe);
            var set = await client.SendAsync(AgentOps.SetServer, new ServerArgs(url, true));
            Assert.True(set.Ok, set.Error);

            // 1) Geçersiz kod.
            var bad = await client.SendAsync(AgentOps.Pair, new PairArgs("ZZZZ-ZZZZ"));
            Assert.False(bad.Ok);
            Assert.Contains("geçersiz", bad.Error, StringComparison.Ordinal);

            // 2) Başka bilgisayar kaydı için oluşturulan kod yalnızca O kayda bağlar (bu kayda değil).
            var (k0, otherCode) = await admin.SendAsync(HttpMethod.Post, $"/api/v1/computers/{otherId}/pairing-code");
            Assert.Equal(200, k0);

            // 3) Bu bilgisayar için kod → eşleştirme.
            var (k1, code) = await admin.SendAsync(HttpMethod.Post, $"/api/v1/computers/{pcId}/pairing-code");
            Assert.Equal(200, k1);
            string pairCode = code!["code"]!.GetValue<string>();
            Assert.Matches("^[A-Z2-9]{4}-[A-Z2-9]{4}$", pairCode);
            Assert.Equal(600, code["lifetimeSeconds"]!.GetValue<int>());
            var pair = await client.SendAsync(AgentOps.Pair, new PairArgs(pairCode));
            Assert.True(pair.Ok, pair.Error);
            s = pair.DataAs<AgentStatus>()!;
            Assert.Equal("Paired", s.PairingState);
            Assert.Equal(pcUid, s.CentralComputerUid);
            Assert.Equal("R70-SAHA-" + tag, s.CentralComputerName);

            // 4) Heartbeat → Web Admin çevrimiçi, gerçek makine adı / IP / Agent sürümü.
            var linked = await WaitLinkAsync(admin, pcId, "online", TimeSpan.FromSeconds(30));
            var link = linked["link"]!;
            Assert.Equal("online", link["connection"]!.GetValue<string>());
            Assert.Equal(Environment.MachineName, link["machineName"]!.GetValue<string>());
            Assert.Equal(AgentVersion.Text, link["agentVersion"]!.GetValue<string>());
            Assert.Equal(s.AgentId, link["agentId"]!.GetValue<string>());
            Assert.NotNull(link["lastHeartbeatUtc"]);
            Assert.Equal("unpaired", (await admin.ComputerAsync(otherId))["link"]!["connection"]!.GetValue<string>()); // diğer kayıt etkilenmedi

            // 5) Kullanılmış kod ikinci kez kullanılamaz; diğer kaydın kodu bu Agent'ı o kayda bağlardı — burada denenmez, kod iptal edilmez.
            var reuse = await client.SendAsync(AgentOps.Pair, new PairArgs(pairCode));
            Assert.False(reuse.Ok);
            Assert.Equal("Paired", (await client.StatusAsync()).Status!.PairingState); // başarısız deneme mevcut eşleştirmeyi bozmaz

            // 6) Atanmış reader (fiziksel bağlantı doğrulanmadı).
            s = await WaitAsync(pipe, x => x.AssignedReaders is { Count: > 0 } && x.Heartbeat?.Online == true, TimeSpan.FromSeconds(30));
            var rd = Assert.Single(s.AssignedReaders!);
            Assert.Equal("R70-RD-" + tag, rd.Name);
            Assert.NotEqual("connected", rd.ConnectionStateName, StringComparer.OrdinalIgnoreCase);

            // 7) Dashboard: bağlı bilgisayar sayısı gerçek heartbeat'ten.
            var (d, dash) = await admin.SendAsync(HttpMethod.Get, "/api/v1/dashboard");
            Assert.Equal(200, d);
            Assert.True(dash!["connectedComputers"]!.GetValue<int>() >= 1);

            // 8) Bağlantı kesilmesi: Agent durdu → 30 sn sonra çevrimdışı.
            await StopAsync(agent);
            var offline = await WaitLinkAsync(admin, pcId, "offline", TimeSpan.FromSeconds(60));
            Assert.Equal("offline", offline["link"]!["connection"]!.GetValue<string>());

            // 9) Yeniden bağlanma: aynı veri klasörüyle başlayan Agent kod istemeden çevrimiçi olur.
            agent.Dispose();
            agent = AgentExe.StartConsole(t.Path, pipe);
            s = await WaitAsync(pipe, x => x.PairingState == "Paired" && x.Heartbeat?.Online == true, TimeSpan.FromSeconds(30));
            Assert.Equal("Paired", s.PairingState);
            Assert.Equal("online", (await WaitLinkAsync(admin, pcId, "online", TimeSpan.FromSeconds(30)))["link"]!["connection"]!.GetValue<string>());

            // Gizli değerler: kod ve anahtar Agent günlüğünde / eşleştirme dosyasında yok.
            string logs = string.Join("\n", Directory.GetFiles(t.Paths.Logs).Select(f => File.ReadAllText(f)));
            Assert.DoesNotContain(pairCode, logs, StringComparison.Ordinal);
            Assert.DoesNotContain(pairCode.Replace("-", "", StringComparison.Ordinal), logs, StringComparison.Ordinal);
            string key = new DeviceKeyStore(t.Paths).Load()!;
            Assert.DoesNotContain(key, logs, StringComparison.Ordinal);
            Assert.DoesNotContain(key, File.ReadAllText(PairingStore.File(t.Paths)), StringComparison.Ordinal);

            // 10) Eşleştirmeyi kaldır → Agent anahtarı siler, "Revoked"; Web Admin "unpaired".
            var (u, _) = await admin.SendAsync(HttpMethod.Post, $"/api/v1/computers/{pcId}/unpair");
            Assert.Equal(200, u);
            s = await WaitAsync(pipe, x => x.PairingState == "Revoked", TimeSpan.FromSeconds(30));
            Assert.Equal("Revoked", s.PairingState);
            Assert.False(new DeviceKeyStore(t.Paths).Exists);
            Assert.Equal("unpaired", (await admin.ComputerAsync(pcId))["link"]!["connection"]!.GetValue<string>());

            // 11) Diğer kaydın kodu (kaldırılmadan önce oluşturuldu, hâlâ geçerli) bu Agent'ı YALNIZCA o kayda bağlar.
            var pair2 = await client.SendAsync(AgentOps.Pair, new PairArgs(otherCode!["code"]!.GetValue<string>()));
            Assert.True(pair2.Ok, pair2.Error);
            Assert.Equal(other["deviceUid"]!.GetValue<string>(), pair2.DataAs<AgentStatus>()!.CentralComputerUid);
            Assert.Equal("online", (await WaitLinkAsync(admin, otherId, "online", TimeSpan.FromSeconds(30)))["link"]!["connection"]!.GetValue<string>());
            Assert.Equal("unpaired", (await admin.ComputerAsync(pcId))["link"]!["connection"]!.GetValue<string>());
            await admin.SendAsync(HttpMethod.Post, $"/api/v1/computers/{otherId}/unpair");

            // 12) İsteğe bağlı: süresi dolmuş kod (10 dk + pay bekler).
            if (Env("YBT_R70_SURE_DOLUMU") == "1")
            {
                var (k3, late) = await admin.SendAsync(HttpMethod.Post, $"/api/v1/computers/{pcId}/pairing-code");
                Assert.Equal(200, k3);
                await Task.Delay(TimeSpan.FromSeconds(605));
                var expired = await client.SendAsync(AgentOps.Pair, new PairArgs(late!["code"]!.GetValue<string>()));
                Assert.False(expired.Ok);
                Assert.Contains("süresi dolmuş", expired.Error, StringComparison.Ordinal);
                Assert.NotEqual("Paired", (await client.StatusAsync()).Status!.PairingState);
            }
        }
        finally
        {
            await StopAsync(agent);
            agent.Dispose();
        }
    }
}
