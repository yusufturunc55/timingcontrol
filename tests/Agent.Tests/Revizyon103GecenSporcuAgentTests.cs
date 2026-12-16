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
/// Revizyon 103: gerçek Agent süreci içi (AgentRuntime + IPC + yerel SQLite) — GEÇEN SPORCU yerel sayımı: okuma gelince hemen artar, merkez
/// kesilince sürer, Agent yeniden başlayınca kaldığı yerden (yerel okumalardan) devam eder, başlamamış mesafe start gelince sayılır.
/// Sahte merkez (HttpMessageHandler), sahte reader veri portu ve sahte IPICO kontrol sunucusu (127.0.0.1); gerçek donanım DEĞİLDİR.
/// </summary>
[Collection(ReaderClockTimingCollection.Name)]
public sealed class Revizyon103GecenSporcuAgentTests
{
    private const string Key = "ybtd_TESTANAHTARI0123456789abcdefghijklmnop";
    private const string Pc = "c0ffee00-0000-4000-8000-000000000103";
    private const string Race = "3f2504e0-4f89-41d3-9a0c-0305e82c0103";

    private sealed class Central : HttpMessageHandler
    {
        public bool Offline { get; set; }
        public string? Start10K { get; set; }
        public int Port { get; set; }
        public int ChipMapCalls { get; private set; }
        public JsonNode? LastPassed { get; private set; }

        private object Task() => new
        {
            raceUid = Race, raceName = "YEREL SAYIM", raceDate = "2026-11-01", distances = new[] { "42K", "10K" }, points = new[] { "10K" }, revision = 1,
            readerPoints = new[] { new { readerUid = "r-1", pointUid = Race + "/p2" } },
            attempts = new[] { new { distance = "10K", attempt = 1 }, new { distance = "42K", attempt = 1 } },
            distanceDefs = new object[]
            {
                new { uid = Race + "/d1", name = "42K", minLapSeconds = 0, sharedStartFinish = false, officialStart = "2026-11-01T09:00:00.000", groupStarts = Array.Empty<object>(), attempt = 1,
                    points = new[] { new { uid = Race + "/p2", role = "checkpoint", name = "10K" } } },
                new { uid = Race + "/d2", name = "10K", minLapSeconds = 0, sharedStartFinish = false, officialStart = Start10K, groupStarts = Array.Empty<object>(), attempt = 1,
                    points = new[] { new { uid = Race + "/p2", role = "finish", name = "10K" } } },
            },
            chipMapHash = "liste-1",
        };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Offline) throw new HttpRequestException("ağ yok");
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/device/pair", StringComparison.Ordinal))
                return Json(new { computerUid = Pc, computerName = "SPOR-COM1", agentId = JsonNode.Parse(body)!["agentId"]!.GetValue<string>(), deviceKey = Key, heartbeatSeconds = 10 });
            if (request.Headers.Authorization?.Parameter != Key) return Json(new { error = "iptal" }, HttpStatusCode.Unauthorized);
            if (path.EndsWith("/device/heartbeat", StringComparison.Ordinal))
            {
                if (JsonNode.Parse(body)!["passed"] is { } p) LastPassed = p;
                return Json(new
                {
                    computerUid = Pc, computerName = "SPOR-COM1", computerEnabled = true, heartbeatSeconds = 10, inventoryRevision = 1, serverUtc = DateTime.UtcNow,
                    raceState = "active", task = Task(), clockCheckSeconds = 30, clockToleranceMs = 500,
                });
            }
            if (path.EndsWith("/device/chip-map", StringComparison.Ordinal))
            {
                ChipMapCalls++;
                return Json(new
                {
                    raceUid = Race, hash = "liste-1", athletes = new object[]
                    {
                        new { key = "1", distanceUid = Race + "/d1", group = (string?)null, chips = new[] { "058003700001", "058003700002" } },
                        new { key = "2", distanceUid = Race + "/d1", group = (string?)null, chips = new[] { "058003700003" } },
                        new { key = "3", distanceUid = Race + "/d2", group = (string?)null, chips = new[] { "058003700004" } },
                    },
                });
            }
            if (path.EndsWith("/device/reads", StringComparison.Ordinal))
                return Json(new { accepted = Array.Empty<long>(), stored = 0, rejected = Array.Empty<object>() });   // aktarım bu testin konusu değil
            return Json(new
            {
                computerUid = Pc, computerName = "SPOR-COM1", inventoryRevision = 1,
                readers = new[] { new { deviceUid = "r-1", name = "Reader 01", ip = "127.0.0.1", tcpPort = Port, connectionMethod = "TCP", description = "", connectionStateName = "" } },
            });
        }

        private static HttpResponseMessage Json(object value, HttpStatusCode code = HttpStatusCode.OK) =>
            new(code) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };
    }

    private static string Line(string chip, DateTime t) => IpicoLineBuilder.BuildTagLine(0, chip, 1, 1, t);

    private static DateTime At(int h, int m, int s) => new(2026, 11, 1, h, m, s, 250);

    [Fact]
    public async Task Yerel_gecen_sporcu_okuma_gelince_artar_cevrimdisi_surer_yeniden_baslatmada_korunur_baslamamis_mesafe_start_gelince_sayilir()
    {
        await using var control = new FakeIpicoControlServer(TimeSpan.FromHours(3));
        using var data = new Revizyon71AgentTests.DataPort();
        var central = new Central { Port = data.Port };
        using var root = new TempRoot();
        string pipe = "YBT.Agent.test." + Guid.NewGuid().ToString("N");
        AgentRuntime Create() => new(new AgentOptions
        {
            Root = root.Path, PipeName = pipe, ConsoleMode = true, Machine = new FakeMachine(), HealthTimeout = TimeSpan.FromSeconds(1), CentralHandler = central,
            HeartbeatInterval = TimeSpan.FromMilliseconds(150),
            Readers = new AgentReaderOptions
            {
                ControlPort = control.Port, TimeSource = new Revizyon71AgentTests.Ntp(), LocalAddresses = () => [], ClockCheckInterval = TimeSpan.FromSeconds(1),
                ReconnectBackoff = [TimeSpan.FromMilliseconds(150)], ConnectTimeout = TimeSpan.FromSeconds(5),
            },
        });
        var agent = Create();
        try
        {
            agent.Start();
            var client = new AgentPipeClient(pipe);
            async Task<AgentStatus> Wait(Func<AgentStatus, bool> condition, int seconds = 30)
            {
                var until = DateTime.UtcNow.AddSeconds(seconds);
                while (true)
                {
                    var (s, error) = await client.StatusAsync();
                    Assert.Null(error);
                    if (condition(s!)) return s!;
                    Assert.True(DateTime.UtcNow < until, $"Beklenen durum oluşmadı: okunan {s!.ChipCount}, geçen {s.PassedAthletes} ({s.PassedSource}) {s.PassedNote}");
                    await Task.Delay(60);
                }
            }
            Assert.True((await client.SendAsync(AgentOps.SetServer, new ServerArgs("http://127.0.0.1:8089", true))).Ok);
            Assert.True((await client.SendAsync(AgentOps.Pair, new PairArgs("ABCD-EF23"))).Ok);
            var s = await Wait(x => x.PassedSource == "yerel" && x.Readers.Count == 1 && x.Readers[0].Connected);
            Assert.Equal(0, s.PassedAthletes);
            Assert.Contains("Başlamamış mesafe sayılmıyor: 10K", s.PassedNote, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(root.Path, "Config", "chip-listesi.json")));

            // Sporcu 1: aynı chip 3 kez + ikinci chip'i; sporcu 2 start öncesi; 10K sporcusu (start yok); bilinmeyen chip.
            data.Send(Line("058003700001", At(9, 15, 30)));
            data.Send(Line("058003700001", At(9, 15, 31)));
            data.Send(Line("058003700001", At(9, 15, 32)));
            data.Send(Line("058003700002", At(9, 15, 33)));
            data.Send(Line("058003700003", At(8, 50, 0)));
            data.Send(Line("058003700004", At(9, 20, 0)));
            data.Send(Line("05800370FFFF", At(9, 21, 0)));
            s = await Wait(x => x.ChipCount == 7);
            Assert.Equal(1, s.PassedAthletes);   // okunan 7 ≠ geçen 1
            Assert.Equal("yerel", s.PassedSource);
            Assert.True(s.PassedCurrent);
            await Until(() => central.LastPassed?["total"]?.GetValue<int>() == 1);   // merkeze yerel sayım bildirildi (yalnızca sayılar)
            Assert.DoesNotContain("058003700001", central.LastPassed!.ToJsonString(), StringComparison.Ordinal);

            // Merkez kesildi: sayım sürer.
            central.Offline = true;
            data.Send(Line("058003700003", At(9, 30, 0)));
            s = await Wait(x => x.ChipCount == 8 && x.PassedAthletes == 2);
            Assert.Equal("yerel", s.PassedSource);

            // Agent merkez yokken yeniden başladı: aynı sayı yerel okumalardan; chip listesi diskten.
            await agent.DisposeAsync();
            agent = Create();
            agent.Start();
            client = new AgentPipeClient(pipe);
            s = await Wait(x => x.Task is not null && x.PassedSource == "yerel");
            Assert.Equal(2, s.PassedAthletes);
            Assert.Equal(1, central.ChipMapCalls);   // liste yeniden istenmedi

            // Merkez geri geldi, 10K'nın resmi startı (09:10) bildirildi → 09:20'deki önceki okuma sayılır.
            central.Start10K = "2026-11-01T09:10:00.000";
            central.Offline = false;
            s = await Wait(x => x.PassedAthletes == 3);
            Assert.DoesNotContain("Başlamamış", s.PassedNote, StringComparison.Ordinal);
            Assert.Equal(1, central.ChipMapCalls);   // liste özeti değişmedi
            Assert.Equal(8, s.ChipCount);            // ham okumalar değişmedi
        }
        finally
        {
            await agent.DisposeAsync();
        }
    }

    private static async Task Until(Func<bool> condition, int seconds = 20)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "Beklenen durum oluşmadı.");
            await Task.Delay(50);
        }
    }
}
