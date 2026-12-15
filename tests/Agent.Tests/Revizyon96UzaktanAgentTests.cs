using System.Net;
using System.Net.Http;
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
/// Revizyon 96 (2. aşama): Agent'ın uzaktan yönetim komutlarını mevcut heartbeat bağlantısıyla alması — sahte merkez (HttpMessageHandler) ve sahte
/// reader veri portu (127.0.0.1). Gerçek reader / gerçek saha bilgisayarı DEĞİLDİR. Denetlenen: sağlık bildirimi, "alındı" → sunucu izni → uygulama →
/// sonuç; sunucu izin vermezse uygulanmaz; tanımsız / onaysız riskli komut reddedilir; aynı komut iki kez uygulanmaz (yeniden başlatmada da);
/// Web Admin'den kesilen reader yeniden başlatmada kapalı kalır; konsol kipinde Agent yeniden başlatılmaz; son okumalarda ham satır yok.
/// </summary>
[Collection(ReaderClockTimingCollection.Name)]
public sealed class Revizyon96UzaktanAgentTests
{
    private const string Key = "ybtd_TESTANAHTARI0123456789abcdefghijklmnop";
    private const string Race = "c0ffee00-0000-4000-8000-000000000096";
    private const string ReaderUid = "c0ffee00-0000-4000-8000-0000000000a1";

    private sealed record Report(string Uid, string State, string Message, string? Result);

    private sealed class Central : HttpMessageHandler
    {
        private readonly object _lock = new();
        private readonly List<(string Uid, string Command, string Reader, bool Confirmed)> _commands = [];
        private readonly Dictionary<string, string> _state = [];
        private readonly List<Report> _reports = [];
        public int ReaderPort { get; set; }
        public HashSet<string> Deny { get; } = [];
        public JsonObject? LastHealth { get; private set; }

        public string Add(string command, string reader = "", bool confirmed = false)
        {
            string uid = Guid.NewGuid().ToString("D");
            lock (_lock)
            {
                _commands.Add((uid, command, reader, confirmed));
                _state[uid] = "pending";
            }
            return uid;
        }

        public List<Report> Reports { get { lock (_lock) return [.. _reports]; } }
        public JsonObject? Health { get { lock (_lock) return LastHealth?.DeepClone().AsObject(); } }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/device/pair", StringComparison.Ordinal))
                return Json(new { computerUid = "c0ffee00-0000-4000-8000-0000000000c1", computerName = "SPOR-COM1", agentId = JsonNode.Parse(body)!["agentId"]!.GetValue<string>(), deviceKey = Key, heartbeatSeconds = 10 });
            if (request.Headers.Authorization?.Parameter != Key) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            if (path.Contains("/device/commands/", StringComparison.Ordinal))
            {
                string uid = path[(path.LastIndexOf('/') + 1)..];
                var node = JsonNode.Parse(body)!;
                string state = node["state"]!.GetValue<string>();
                lock (_lock)
                {
                    _reports.Add(new Report(uid, state, node["message"]?.GetValue<string>() ?? "", node["result"]?.ToJsonString()));
                    string now = _state.GetValueOrDefault(uid, "");
                    if (state == "received")
                    {
                        bool execute = now is "pending" or "delivered" && !Deny.Contains(uid);
                        _state[uid] = execute ? "delivered" : "timeout";
                        return Json(new { execute, state = _state[uid] });
                    }
                    _state[uid] = state;
                    return Json(new { ok = true, state });
                }
            }
            if (path.EndsWith("/device/heartbeat", StringComparison.Ordinal))
            {
                var hello = JsonNode.Parse(body)!;
                object[] commands;
                lock (_lock)
                {
                    if (hello["health"] is JsonObject h) LastHealth = h.DeepClone().AsObject();
                    // Sunucu gibi: Bekliyor / Cihaza ulaştı durumundaki komutlar her heartbeat'te yeniden verilir (Agent mükerrer uygulamamalı).
                    commands = [.. _commands.Where(c => _state[c.Uid] is "pending" or "delivered").Select(c => (object)new
                    {
                        uid = c.Uid, command = c.Command, readerUid = c.Reader, issuedUtc = DateTime.UtcNow, expiresUtc = DateTime.UtcNow.AddMinutes(2),
                        confirmed = c.Confirmed, requestedBy = "yonetici",
                    })];
                }
                return Json(new
                {
                    computerUid = "c0ffee00-0000-4000-8000-0000000000c1", computerName = "SPOR-COM1", computerEnabled = true, heartbeatSeconds = 10, inventoryRevision = 1,
                    serverUtc = DateTime.UtcNow, raceState = "active", clockCheckSeconds = 30, clockToleranceMs = 500,
                    task = new
                    {
                        raceUid = Race, raceName = "UZAKTAN", raceDate = "2026-12-15", distances = new[] { "10K" }, points = new[] { "4K" }, revision = 1,
                        readerPoints = new[] { new { readerUid = ReaderUid, pointUid = $"{Race}/p2" } },
                    },
                    commands,
                });
            }
            if (path.EndsWith("/device/reads", StringComparison.Ordinal))
            {
                var ids = JsonNode.Parse(body)!["reads"]!.AsArray().Select(r => r!["id"]!.GetValue<long>()).ToList();
                return Json(new { accepted = ids, stored = ids.Count, rejected = Array.Empty<object>() });
            }
            return Json(new
            {
                computerUid = "c0ffee00-0000-4000-8000-0000000000c1", computerName = "SPOR-COM1", inventoryRevision = 1,
                readers = new[] { new { deviceUid = ReaderUid, name = "Reader01", ip = "127.0.0.1", tcpPort = ReaderPort, connectionMethod = "TCP", description = "", connectionStateName = "" } },
            });
        }

        private static HttpResponseMessage Json(object value) =>
            new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };
    }

    private sealed class Rig(TempRoot root, Central central) : IAsyncDisposable
    {
        public AgentPipeClient Client { get; private set; } = null!;
        public AgentRuntime Agent { get; private set; } = null!;

        public async Task StartAsync(int controlPort, bool pair)
        {
            string pipe = "YBT.Agent.test." + Guid.NewGuid().ToString("N");
            Agent = new AgentRuntime(new AgentOptions
            {
                Root = root.Path, PipeName = pipe, ConsoleMode = true, Machine = new FakeMachine(), HealthTimeout = TimeSpan.FromSeconds(1), CentralHandler = central,
                HeartbeatInterval = TimeSpan.FromMilliseconds(150), CentralTimeout = TimeSpan.FromSeconds(2),
                Readers = new AgentReaderOptions
                {
                    ControlPort = controlPort, TimeSource = new Revizyon71AgentTests.Ntp(), LocalAddresses = () => [], ClockCheckInterval = TimeSpan.FromSeconds(1),
                    ReconnectBackoff = [TimeSpan.FromMilliseconds(150)], ConnectTimeout = TimeSpan.FromSeconds(5),
                },
            });
            Agent.Start();
            Client = new AgentPipeClient(pipe);
            if (!pair) return;
            Assert.True((await Client.SendAsync(AgentOps.SetServer, new ServerArgs("http://127.0.0.1:8089", true))).Ok);
            var r = await Client.SendAsync(AgentOps.Pair, new PairArgs("ABCD-EF23"));
            Assert.True(r.Ok, r.Error);
        }

        public async Task<AgentStatus> Wait(Func<AgentStatus, bool> condition, int seconds = 30)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            while (true)
            {
                var (s, error) = await Client.StatusAsync();
                Assert.Null(error);
                if (condition(s!)) return s!;
                Assert.True(DateTime.UtcNow < until, "Beklenen durum oluşmadı: " + string.Join(" | ", s!.Readers.Select(c => $"{c.Name} {c.Color} {c.StatusText} {c.Detail}")));
                await Task.Delay(60);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (Agent is not null) await Agent.DisposeAsync();
        }
    }

    private static async Task<Report> Final(Central central, string uid, int seconds = 30)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            var r = central.Reports.LastOrDefault(x => x.Uid == uid && x.State is "succeeded" or "failed");
            if (r is not null) return r;
            Assert.True(DateTime.UtcNow < until, $"Komut sonucu gelmedi ({uid}): " + string.Join(", ", central.Reports.Where(x => x.Uid == uid).Select(x => x.State)));
            await Task.Delay(60);
        }
    }

    [Fact]
    public async Task Komutlar_heartbeat_ile_alinir_sunucu_izniyle_bir_kez_uygulanir_riskli_ve_tanimsiz_reddedilir()
    {
        using var root = new TempRoot();
        var central = new Central();
        using var data = new Revizyon71AgentTests.DataPort();
        central.ReaderPort = data.Port;
        await using var control = new FakeIpicoControlServer(TimeSpan.FromHours(3));
        await using (var rig = new Rig(root, central))
        {
            await rig.StartAsync(control.Port, pair: true);
            await rig.Wait(x => x.Readers.Count == 1 && x.Readers[0].Connected && x.Task is not null);

            // Sağlık bildirimi heartbeat'te (ölçülen değerler; Client bağlı değil → çalışmıyor).
            var until = DateTime.UtcNow.AddSeconds(20);
            while (central.Health is null && DateTime.UtcNow < until) await Task.Delay(60);
            var h = central.Health!;
            Assert.True(h["consoleMode"]!.GetValue<bool>());
            Assert.False(h["clientRunning"]!.GetValue<bool>());
            Assert.False(string.IsNullOrEmpty(h["agentVersion"]?.GetValue<string>()));
            Assert.DoesNotContain("ybtd_", h.ToJsonString(), StringComparison.Ordinal);

            // Güvenli komut: alındı → uygulanıyor → başarılı, sonuçla; heartbeat aynı komutu yeniden verse de BİR kez uygulanır.
            string status = central.Add("reader.status", ReaderUid);
            var ok = await Final(central, status);
            Assert.Equal("succeeded", ok.State);
            Assert.Contains("\"Connected\":true", ok.Result!, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(["received", "running", "succeeded"], central.Reports.Where(x => x.Uid == status).Select(x => x.State));

            // Sunucu izin vermezse (süresi dolmuş / iptal) uygulanmaz.
            string denied = central.Add("agent.status");
            central.Deny.Add(denied);
            await Task.Delay(1500);
            Assert.Equal(["received"], central.Reports.Where(x => x.Uid == denied).Select(x => x.State));

            // Tanımsız komut ve onaysız riskli komut Agent'ta da reddedilir (sunucuya güvenmeden).
            string unknown = central.Add("powershell");
            Assert.Equal("failed", (await Final(central, unknown)).State);
            string unconfirmed = central.Add("reader.disconnect", ReaderUid, confirmed: false);
            var ru = await Final(central, unconfirmed);
            Assert.Equal("failed", ru.State);
            Assert.Contains("onaylanmadan", ru.Message, StringComparison.Ordinal);
            Assert.True((await rig.Client.StatusAsync()).Status!.Readers[0].Connected);   // reader kesilmedi

            // Konsol kipinde Agent uzaktan yeniden başlatılmaz.
            string restart = central.Add("agent.restart", confirmed: true);
            var rr = await Final(central, restart);
            Assert.Equal("failed", rr.State);
            Assert.True((await rig.Client.StatusAsync()).Status is not null);

            // Son okumalar: chip ve reader zamanı; ham satır YOK.
            data.Send(IpicoLineBuilder.BuildTagLine(0, "058003700001", 1, 1, new DateTime(2026, 12, 15, 10, 30, 0)));
            await rig.Wait(x => x.ChipCount == 1);
            string last = central.Add("reader.last-reads", ReaderUid);
            var lr = await Final(central, last);
            Assert.Equal("succeeded", lr.State);
            Assert.Contains("058003700001", lr.Result!, StringComparison.Ordinal);
            Assert.DoesNotContain("rawLine", lr.Result!, StringComparison.OrdinalIgnoreCase);

            // Onaylı bağlantı kesme: kalıcı; kart nedeni gösterir, sağlık bildiriminde "kesilen" listesinde.
            string pause = central.Add("reader.disconnect", ReaderUid, confirmed: true);
            Assert.Equal("succeeded", (await Final(central, pause)).State);
            await rig.Wait(x => !x.Readers[0].Connected && x.Readers[0].StatusText.Contains("WEB ADMIN", StringComparison.Ordinal));
            until = DateTime.UtcNow.AddSeconds(20);
            while (!(central.Health?["pausedReaders"]?.AsArray().Any(x => x!.GetValue<string>() == ReaderUid) ?? false) && DateTime.UtcNow < until) await Task.Delay(60);
            Assert.Contains(central.Health!["pausedReaders"]!.AsArray(), x => x!.GetValue<string>() == ReaderUid);
        }

        // Yeniden başlatma: uygulanmış komutlar yeniden uygulanmaz; kesilen reader kapalı kalır; "Bağlan" ile açılır. Yerel okuma korunur.
        int before = central.Reports.Count;
        await using (var rig2 = new Rig(root, central))
        {
            await rig2.StartAsync(control.Port, pair: false);
            await rig2.Wait(x => x.Readers.Count == 1 && x.Task is not null && x.ChipCount == 1);
            await Task.Delay(1500);
            Assert.False((await rig2.Client.StatusAsync()).Status!.Readers[0].Connected);
            string resume = central.Add("reader.connect", ReaderUid);
            Assert.Equal("succeeded", (await Final(central, resume)).State);
            await rig2.Wait(x => x.Readers[0].Connected);
            // Yeni bildirimler yalnızca yeni komuta ait (eski komutlar ikinci kez "alındı" bildirilmedi).
            Assert.All(central.Reports.Skip(before), x => Assert.Equal(resume, x.Uid));
        }
    }
}
