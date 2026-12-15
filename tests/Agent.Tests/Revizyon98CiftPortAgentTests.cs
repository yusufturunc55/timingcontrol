using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using App.Tests;
using Ybt.Agent.Core;
using Ybt.Agent.Core.Ipc;
using Ybt.Agent.Core.Readers;

namespace Agent.Tests;

/// <summary>
/// Revizyon 98: reader ÇİFT PORT standardı — gerçek Agent kodu, sahte merkez, sahte veri portu ve iki sahte IPICO kontrol sunucusu (127.0.0.1).
/// Saat komutları reader'ın merkezi envanterdeki KENDİ kontrol portuna gider; chip veri bağlantısı veri portuna. Gerçek donanım DEĞİLDİR.
/// </summary>
[Collection(ReaderClockTimingCollection.Name)]
public sealed class Revizyon98CiftPortAgentTests
{
    private const string Key = "ybtd_TESTANAHTARI0123456789abcdefghijklmnop";
    private const string Uid = "c0ffee00-0000-4000-8000-000000000098";
    private static readonly TimeSpan Turkey = TimeSpan.FromHours(3);

    private sealed class Central : HttpMessageHandler
    {
        public long Revision { get; set; } = 1;
        public List<(string Uid, string Name, int DataPort, int? ControlPort)> Readers { get; set; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/device/pair", StringComparison.Ordinal))
                return Json(new { computerUid = Uid, computerName = "SPOR-COM1", agentId = JsonNode.Parse(body)!["agentId"]!.GetValue<string>(), deviceKey = Key, heartbeatSeconds = 10 });
            if (path.EndsWith("/device/heartbeat", StringComparison.Ordinal))
            {
                return Json(new
                {
                    computerUid = Uid, computerName = "SPOR-COM1", computerEnabled = true, heartbeatSeconds = 10, inventoryRevision = Revision, serverUtc = DateTime.UtcNow,
                    raceState = "active", task = (object?)null, clockCheckSeconds = 30, clockToleranceMs = 500,
                });
            }
            return Json(new
            {
                computerUid = Uid, computerName = "SPOR-COM1", inventoryRevision = Revision,
                readers = Readers.Select(r => new
                {
                    deviceUid = r.Uid, name = r.Name, ip = "127.0.0.1", tcpPort = r.DataPort, dataPort = r.DataPort, controlPort = r.ControlPort,
                    connectionMethod = "TCP", description = "", connectionStateName = "",
                }),
            });
        }

        private static HttpResponseMessage Json(object value) =>
            new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };
    }

    [Fact]
    public async Task Saat_reader_kendi_kontrol_portuna_gider_degisiklik_kendiliginden_alinir_yalniz_kontrol_portu_hazir_gosterilmez()
    {
        // Genel (eski varsayılan) kontrol sunucusu +30 sn; reader'ın kendi kontrol portu +7 sn; sonradan atanan ikinci port +2 sn.
        await using var general = new FakeIpicoControlServer(Turkey + TimeSpan.FromSeconds(30));
        await using var own = new FakeIpicoControlServer(Turkey + TimeSpan.FromSeconds(7));
        await using var moved = new FakeIpicoControlServer(Turkey + TimeSpan.FromSeconds(2));
        using var data = new Revizyon71AgentTests.DataPort();
        int closed = TestPorts.ClosedPort();
        var central = new Central
        {
            Readers =
            [
                ("r-1", "Reader 01", data.Port, own.Port),        // veri + kendi kontrol portu
                ("r-2", "Reader 02", closed, own.Port),           // YALNIZCA kontrol portu çalışıyor (veri portu kapalı)
                ("r-3", "Reader 03", own.Port, own.Port),         // veri portu = kontrol portu → yapılandırma hatası
            ],
        };
        using var root = new TempRoot();
        string pipe = "YBT.Agent.test." + Guid.NewGuid().ToString("N");
        await using var agent = new AgentRuntime(new AgentOptions
        {
            Root = root.Path, PipeName = pipe, ConsoleMode = true, Machine = new FakeMachine(), HealthTimeout = TimeSpan.FromSeconds(1), CentralHandler = central,
            HeartbeatInterval = TimeSpan.FromMilliseconds(150), RaceStateValidFor = TimeSpan.FromSeconds(60),
            Readers = new AgentReaderOptions
            {
                ControlPort = general.Port, TimeSource = new Revizyon71AgentTests.Ntp(), LocalAddresses = () => [], ClockCheckInterval = TimeSpan.FromSeconds(1),
                ReconnectBackoff = [TimeSpan.FromMilliseconds(150)], ConnectTimeout = TimeSpan.FromSeconds(5),
            },
        });
        agent.Start();
        var client = new AgentPipeClient(pipe);
        Assert.True((await client.SendAsync(AgentOps.SetServer, new ServerArgs("http://127.0.0.1:8089", true))).Ok);
        Assert.True((await client.SendAsync(AgentOps.Pair, new PairArgs("ABCD-EF23"))).Ok);

        async Task<AgentStatus> Wait(Func<AgentStatus, bool> condition, int seconds = 25)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            while (true)
            {
                var (s, error) = await client.StatusAsync();
                Assert.Null(error);
                if (condition(s!)) return s!;
                Assert.True(DateTime.UtcNow < until, "Beklenen durum oluşmadı: " + string.Join(" | ", s!.Readers.Select(c => $"{c.Name} {c.Color} {c.StatusText} {c.DriftMs} {c.Detail}")));
                await Task.Delay(80);
            }
        }
        static ReaderCard R(AgentStatus s, string uid) => s.Readers.Single(x => x.DeviceUid == uid);

        // 1) Saat reader'ın KENDİ kontrol portundan ölçülür (+7 sn), genel porta hiç komut gitmez; chip veri bağlantısı veri portunda.
        var st = await Wait(x => x.Readers.Count == 3 && R(x, "r-1").DriftMs is not null);
        Assert.InRange(R(st, "r-1").DriftMs!.Value, 6500, 7500);
        Assert.Equal("red", R(st, "r-1").Color);
        Assert.Contains($"127.0.0.1:{data.Port}", R(st, "r-1").ConnectionText, StringComparison.Ordinal);
        Assert.Contains(own.Commands, c => c.StartsWith("getdate", StringComparison.Ordinal));
        Assert.Empty(general.Commands);
        Assert.False(data.ReceivedAnything());   // veri portuna komut yazılmaz

        // 2) Yalnızca kontrol portu çalışan reader HAZIR GÖSTERİLMEZ (veri bağlantısı yok → siyah, bağlı değil).
        Assert.Equal("black", R(st, "r-2").Color);
        Assert.False(R(st, "r-2").Connected);
        Assert.False(R(st, "r-2").ClockVerified);

        // 3) Veri portu = kontrol portu: yapılandırma hatası, bağlanılmaz.
        Assert.Equal("black", R(st, "r-3").Color);
        Assert.Contains("PORT YAPILANDIRMA HATASI", R(st, "r-3").StatusText, StringComparison.Ordinal);
        Assert.Contains("kontrol portu aynı", R(st, "r-3").Detail, StringComparison.Ordinal);

        // 4) Web Admin'de kontrol portu değişti (envanter revizyonu arttı): Agent yeni portu kendiliğinden alır — yeniden eşleştirme yok.
        central.Readers = [("r-1", "Reader 01", data.Port, moved.Port), ("r-2", "Reader 02", closed, own.Port), ("r-3", "Reader 03", own.Port, own.Port)];
        central.Revision = 2;
        st = await Wait(x => R(x, "r-1").DriftMs is { } d && d is > 1500 and < 2500);
        Assert.Contains(moved.Commands, c => c.StartsWith("getdate", StringComparison.Ordinal));
        Assert.Empty(general.Commands);
        Assert.Equal("Paired", st.PairingState);
    }
}
