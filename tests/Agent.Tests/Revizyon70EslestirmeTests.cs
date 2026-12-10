using System.Collections.Concurrent;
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
/// Revizyon 70: Agent tarafı güvenli cihaz eşleştirme — sahte merkezi sunucu (HttpMessageHandler, ağ portu açmaz) ile: kodla eşleştirme,
/// cihaz anahtarının DPAPI ile ayrı ve şifreli saklanması, kod / anahtarın günlüğe yazılmaması, kimliği doğrulanmış heartbeat
/// (Bearer + X-YBT-Istek), atanmış reader listesi, yeniden başlatmada kalıcılık, geçersiz kod, sunucu iptali (401), adres değişimi.
/// Gerçek YBT.Server ile uçtan uca deneme: Server.Tests (Revizyon70Tests) ve Docker (tools\docker-testleri.ps1).
/// </summary>
public sealed class Revizyon70EslestirmeTests
{
    private const string Code = "ABCD-EF23";
    private const string DeviceKey = "ybtd_TESTANAHTARI0123456789abcdefghijklmnop";

    /// <summary>Sahte YBT.Server cihaz uç noktaları.</summary>
    private sealed class FakeCentral : HttpMessageHandler
    {
        public ConcurrentQueue<(string Path, string? Auth, string? Csrf, string Body)> Requests { get; } = new();
        public string ValidCode { get; set; } = "ABCDEF23";
        public bool Revoked { get; set; }
        public long Revision { get; set; } = 7;
        public string ComputerName { get; set; } = "Finish PC";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            string path = request.RequestUri!.AbsolutePath;
            Requests.Enqueue((path, request.Headers.Authorization?.ToString(), request.Headers.TryGetValues("X-YBT-Istek", out var v) ? v.First() : null, body));
            if (path.EndsWith("/device/pair", StringComparison.Ordinal))
            {
                var o = JsonNode.Parse(body)!;
                string code = o["code"]!.GetValue<string>().Replace("-", "", StringComparison.Ordinal);
                if (code != ValidCode) return Json(HttpStatusCode.BadRequest, new { error = "Eşleştirme kodu geçersiz, kullanılmış ya da süresi dolmuş." });
                ValidCode = "KULLANILDI";
                return Json(HttpStatusCode.OK, new { computerUid = "c0ffee00-0000-4000-8000-000000000001", computerName = ComputerName, agentId = o["agentId"]!.GetValue<string>(), deviceKey = DeviceKey, heartbeatSeconds = 10 });
            }
            if (request.Headers.Authorization?.Parameter != DeviceKey || Revoked) return Json(HttpStatusCode.Unauthorized, new { error = "Cihaz eşleştirmesi geçersiz ya da kaldırılmış.", code = "device-revoked" });
            if (path.EndsWith("/device/heartbeat", StringComparison.Ordinal))
            {
                return Json(HttpStatusCode.OK, new { computerUid = "c0ffee00-0000-4000-8000-000000000001", computerName = ComputerName, computerEnabled = true, heartbeatSeconds = 10, inventoryRevision = Revision, serverUtc = DateTime.UtcNow });
            }
            if (path.EndsWith("/device/readers", StringComparison.Ordinal))
            {
                return Json(HttpStatusCode.OK, new
                {
                    computerUid = "c0ffee00-0000-4000-8000-000000000001", computerName = ComputerName, inventoryRevision = Revision,
                    readers = new[] { new { deviceUid = "r-1", name = "Reader 01", ip = "192.168.1.50", tcpPort = 10000, connectionMethod = "TCP", description = "", connectionStateName = "Bağlantı doğrulanmadı" } },
                });
            }
            return Json(HttpStatusCode.NotFound, new { error = "yok" });
        }

        private static HttpResponseMessage Json(HttpStatusCode code, object value) =>
            new(code) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };
    }

    private static string Pipe() => "YBT.Agent.test." + Guid.NewGuid().ToString("N");

    private static AgentRuntime Start(TempRoot t, string pipe, FakeCentral central, FakeMachine? machine = null)
    {
        var rt = new AgentRuntime(new AgentOptions
        {
            Root = t.Path, PipeName = pipe, ConsoleMode = true, Machine = machine ?? new FakeMachine(), HealthTimeout = TimeSpan.FromSeconds(1),
            CentralHandler = central, HeartbeatInterval = TimeSpan.FromMilliseconds(150),
        });
        rt.Start();
        return rt;
    }

    private static async Task<AgentStatus> WaitFor(AgentPipeClient client, Func<AgentStatus, bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            var (s, error) = await client.StatusAsync();
            Assert.Null(error);
            if (condition(s!) || DateTime.UtcNow > until) return s!;
            await Task.Delay(50);
        }
    }

    private static async Task SetServer(AgentPipeClient client, string url = "http://127.0.0.1:8089")
    {
        var r = await client.SendAsync(AgentOps.SetServer, new ServerArgs(url, true));
        Assert.True(r.Ok, r.Error);
    }

    [Fact]
    public async Task Kodla_eslestirme_anahtar_sifreli_heartbeat_readerlar_ve_yeniden_baslatmada_kalici()
    {
        using var t = new TempRoot();
        string pipe = Pipe();
        var central = new FakeCentral();
        string agentId;
        await using (var rt = Start(t, pipe, central))
        {
            var client = new AgentPipeClient(pipe);
            await SetServer(client);
            var pair = await client.SendAsync(AgentOps.Pair, new PairArgs(Code));
            Assert.True(pair.Ok, pair.Error);
            var s = pair.DataAs<AgentStatus>()!;
            agentId = s.AgentId;
            Assert.Equal("Paired", s.PairingState);
            Assert.Equal("Finish PC", s.CentralComputerName);
            Assert.Equal("c0ffee00-0000-4000-8000-000000000001", s.CentralComputerUid);

            // Heartbeat + atanmış reader'lar.
            s = await WaitFor(client, x => x.Heartbeat?.Online == true && x.AssignedReaders is { Count: 1 });
            Assert.True(s.Heartbeat!.Online);
            var reader = Assert.Single(s.AssignedReaders!);
            Assert.Equal("Reader 01", reader.Name);
            Assert.Equal("Bağlantı doğrulanmadı", reader.ConnectionStateName); // fiziksel bağlantı uydurulmaz

            var pairReq = central.Requests.First(r => r.Path.EndsWith("/pair", StringComparison.Ordinal));
            Assert.Null(pairReq.Auth);                                   // eşleştirme anahtarsız (kod ile)
            Assert.Equal("1", pairReq.Csrf);
            Assert.Contains(agentId, pairReq.Body, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("SPOR-COM1", pairReq.Body, StringComparison.Ordinal);
            Assert.Contains("192.168.1.21", pairReq.Body, StringComparison.Ordinal);
            var hb = central.Requests.First(r => r.Path.EndsWith("/heartbeat", StringComparison.Ordinal));
            Assert.Equal("Bearer " + DeviceKey, hb.Auth);
            Assert.Equal("1", hb.Csrf);

            // Anahtar ayrı, şifreli; eşleştirme dosyası ve günlük gizli değer içermez.
            var keyFile = new DeviceKeyStore(t.Paths).File;
            Assert.True(File.Exists(keyFile));
            Assert.DoesNotContain(DeviceKey, Encoding.UTF8.GetString(File.ReadAllBytes(keyFile)), StringComparison.Ordinal);
            string pairingJson = File.ReadAllText(PairingStore.File(t.Paths));
            Assert.DoesNotContain(DeviceKey, pairingJson, StringComparison.Ordinal);
            Assert.Contains("ybtd_TESTANA", pairingJson, StringComparison.Ordinal); // yalnızca önek
            string log = string.Join("\n", Directory.GetFiles(t.Paths.Logs).Select(File.ReadAllText));
            Assert.DoesNotContain(DeviceKey, log, StringComparison.Ordinal);
            Assert.DoesNotContain("ABCDEF23", log, StringComparison.Ordinal);
            Assert.DoesNotContain(Code, log, StringComparison.Ordinal);
            Assert.Contains("Cihaz eşleştirildi", log, StringComparison.Ordinal);
        }

        // Yeniden başlatma (bilgisayar yeniden açılışı / Client güncellemesi): kod istenmeden eşleşik, heartbeat sürer.
        int before = central.Requests.Count(r => r.Path.EndsWith("/heartbeat", StringComparison.Ordinal));
        await using (var again = Start(t, pipe, central, new FakeMachine(ip: "10.0.0.99")))
        {
            var client = new AgentPipeClient(pipe);
            var s = await WaitFor(client, x => x.Heartbeat?.Online == true);
            Assert.Equal("Paired", s.PairingState);
            Assert.Equal(agentId, s.AgentId);
            Assert.True(s.Heartbeat!.Online);
            Assert.NotNull(s.AssignedReaders); // önbellekten
            Assert.True(central.Requests.Count(r => r.Path.EndsWith("/heartbeat", StringComparison.Ordinal)) > before);
            // IP değişti: kimlik ve eşleştirme bozulmaz, yeni IP sunucuya bildirilir.
            Assert.Contains("10.0.0.99", central.Requests.Last(r => r.Path.EndsWith("/heartbeat", StringComparison.Ordinal)).Body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Gecersiz_kod_eslestirmez_nedeni_durumda_kod_gunluge_yazilmaz()
    {
        using var t = new TempRoot();
        string pipe = Pipe();
        var central = new FakeCentral();
        await using var rt = Start(t, pipe, central);
        var client = new AgentPipeClient(pipe);

        // Sunucu adresi yoksa gönderilmez.
        var noServer = await client.SendAsync(AgentOps.Pair, new PairArgs(Code));
        Assert.False(noServer.Ok);
        Assert.Contains("sunucu adresini", noServer.Error, StringComparison.Ordinal);
        Assert.Empty(central.Requests);

        await SetServer(client);
        // Biçimsiz kod sunucuya gönderilmez.
        Assert.False((await client.SendAsync(AgentOps.Pair, new PairArgs("12"))).Ok);
        Assert.Empty(central.Requests);

        var r = await client.SendAsync(AgentOps.Pair, new PairArgs("ZZZZ-ZZZZ"));
        Assert.False(r.Ok);
        Assert.Contains("geçersiz", r.Error, StringComparison.Ordinal);
        var (s, _) = await client.StatusAsync();
        Assert.Equal("NotPaired", s!.PairingState);
        Assert.Null(s.CentralComputerName);
        Assert.Contains("geçersiz", s.LastPairingError, StringComparison.Ordinal);
        Assert.False(File.Exists(PairingStore.File(t.Paths)));
        Assert.False(new DeviceKeyStore(t.Paths).Exists);
        Assert.DoesNotContain("ZZZZ", string.Join("\n", rt.Log.Tail(100)), StringComparison.Ordinal);
        await Task.Delay(400);
        Assert.DoesNotContain(central.Requests, x => x.Path.EndsWith("/heartbeat", StringComparison.Ordinal)); // eşleşmeden heartbeat yok
    }

    [Fact]
    public async Task Sunucu_eslestirmeyi_kaldirinca_anahtar_silinir_ve_yeni_kod_gerekir()
    {
        using var t = new TempRoot();
        string pipe = Pipe();
        var central = new FakeCentral();
        await using var rt = Start(t, pipe, central);
        var client = new AgentPipeClient(pipe);
        await SetServer(client);
        Assert.True((await client.SendAsync(AgentOps.Pair, new PairArgs(Code))).Ok);
        await WaitFor(client, x => x.Heartbeat?.Online == true);

        central.Revoked = true;
        var s = await WaitFor(client, x => x.PairingState == "Revoked");
        Assert.Equal("Revoked", s.PairingState);
        Assert.Null(s.CentralComputerName);
        Assert.Null(s.AssignedReaders);
        Assert.False(s.Heartbeat!.Online);
        Assert.False(new DeviceKeyStore(t.Paths).Exists);
        int sent = central.Requests.Count;
        await Task.Delay(500);
        Assert.Equal(sent, central.Requests.Count); // iptal edilen anahtarla bir daha istek yok

        // Yeni kodla yeniden eşleştirme.
        central.Revoked = false;
        central.ValidCode = "GHJK2345";
        Assert.True((await client.SendAsync(AgentOps.Pair, new PairArgs("GHJK-2345"))).Ok);
        s = await WaitFor(client, x => x.Heartbeat?.Online == true);
        Assert.Equal("Paired", s.PairingState);
    }

    [Fact]
    public async Task Sunucu_adresi_degisince_eslestirme_kullanilmaz_ve_cevrimdisi_gosterilir()
    {
        using var t = new TempRoot();
        string pipe = Pipe();
        var central = new FakeCentral();
        await using var rt = Start(t, pipe, central);
        var client = new AgentPipeClient(pipe);
        await SetServer(client);
        Assert.True((await client.SendAsync(AgentOps.Pair, new PairArgs(Code))).Ok);
        await SetServer(client, "http://127.0.0.1:8088");
        var (s, _) = await client.StatusAsync();
        Assert.Equal("ServerChanged", s!.PairingState);
        Assert.Null(s.CentralComputerName);
        Assert.Contains("127.0.0.1:8089", s.PairingMessage, StringComparison.Ordinal);
        int sent = central.Requests.Count;
        await Task.Delay(500);
        Assert.Equal(sent, central.Requests.Count); // başka sunucuya anahtar gönderilmez
    }

    [Fact]
    public void Eslestirme_yonetim_islemidir_ve_kod_bicimi_denetlenir()
    {
        Assert.True(AgentOps.IsAdministrative(AgentOps.Pair));
        Assert.Null(CentralDeviceClient.CodeProblem("abcd-ef23"));
        Assert.Null(CentralDeviceClient.CodeProblem(" ABCDEF23 "));
        Assert.NotNull(CentralDeviceClient.CodeProblem(""));
        Assert.NotNull(CentralDeviceClient.CodeProblem("ABC"));
        Assert.NotNull(CentralDeviceClient.CodeProblem("ABCD-EF2!"));
    }

    [Fact]
    public void Client_ve_Agent_kaynaklari_gizli_degeri_gunluge_yazmaz()
    {
        string root = FindRepo();
        string agent = File.ReadAllText(Path.Combine(root, "src", "YBT.Agent.Core", "AgentRuntime.cs"));
        Assert.DoesNotContain("args!.Code}", agent, StringComparison.Ordinal);
        Assert.DoesNotContain("{reply.DeviceKey}", agent, StringComparison.Ordinal);
        Assert.DoesNotContain("{key}", agent, StringComparison.Ordinal);
        string client = File.ReadAllText(Path.Combine(root, "src", "YBT.Client", "ClientCommands.cs"));
        Assert.DoesNotContain("Log.Info($\"--pair", client, StringComparison.Ordinal);
        // inventory:read anahtarı cihaz kimliği olarak kullanılmaz: Agent merkezi envanter anahtarına başvurmaz.
        Assert.DoesNotContain("CentralSecretStore", agent, StringComparison.Ordinal);
    }

    private static string FindRepo([System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(source)!); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "TimingControlCenter.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("Depo kökü bulunamadı: " + source);
    }
}
