using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using App.Tests;
using Timing.Protocol;
using Ybt.Agent.Core;
using Ybt.Agent.Core.Ipc;
using Ybt.Agent.Core.Pairing;
using Ybt.Agent.Core.Readers;

namespace Agent.Tests;

/// <summary>
/// Revizyon 92: Agent'ın ham chip okumalarını merkeze OTOMATİK aktarması — sahte reader veri portu (127.0.0.1) ve sahte merkez (HttpMessageHandler).
/// Gerçek reader / gerçek ağ DEĞİLDİR (saha doğrulaması ayrı). Denetlenen: yerel kayıt, sayaç bütünlüğü (okunan = aktarılan + bekleyen),
/// sunucu onayı olmadan "aktarıldı" yok, kesintide bekleme ve otomatik yeniden gönderim, mükerrer yok, ret, yeniden başlatma, deneme süzgeci,
/// kontrol portuna veri bağlantısı açılmaması.
/// </summary>
[Collection(ReaderClockTimingCollection.Name)]
public sealed class Revizyon92AktarimTests
{
    private const string Key = "ybtd_TESTANAHTARI0123456789abcdefghijklmnop";
    private const string Race = "c0ffee00-0000-4000-8000-000000000092";

    private sealed class Central : HttpMessageHandler
    {
        public string ComputerUid { get; set; } = "c0ffee00-0000-4000-8000-0000000000c1";
        public bool Offline { get; set; }
        public bool ReadsOffline { get; set; }
        public string RejectChip { get; set; } = "";
        public int Attempt { get; set; } = 1;
        public List<(string Uid, string Name, string Ip, int Port)> Readers { get; set; } = [];

        /// <summary>Revizyon 94: envanter revizyonu (Web Admin'de reader değişince sunucu artırır).</summary>
        public long Revision { get; set; } = 1;
        /// <summary>Sunucuda kalıcı kayıt: aynı reader + aynı ham satır tek kayıt (PostgreSQL UNIQUE gibi).</summary>
        public HashSet<(string Reader, string Raw)> Stored { get; } = [];
        public List<string> Points { get; } = [];
        public int ReadRequests { get; private set; }
        /// <summary>Revizyon 96: son heartbeat'teki aktarım bildirimi (yoksa null).</summary>
        public JsonObject? LastTransfer { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Offline) throw new HttpRequestException("ağ yok");
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/device/pair", StringComparison.Ordinal))
                return Json(HttpStatusCode.OK, new { computerUid = ComputerUid, computerName = "SPOR-COM1", agentId = JsonNode.Parse(body)!["agentId"]!.GetValue<string>(), deviceKey = Key, heartbeatSeconds = 10 });
            if (request.Headers.Authorization?.Parameter != Key) return Json(HttpStatusCode.Unauthorized, new { error = "iptal" });
            if (path.EndsWith("/device/reads", StringComparison.Ordinal))
            {
                if (ReadsOffline) throw new HttpRequestException("sunucu kapalı");
                ReadRequests++;
                var accepted = new List<long>();
                var rejected = new List<object>();
                int stored = 0;
                foreach (var r in JsonNode.Parse(body)!["reads"]!.AsArray())
                {
                    long id = r!["id"]!.GetValue<long>();
                    if (r["chip"]!.GetValue<string>() == RejectChip)
                    {
                        rejected.Add(new { id, reason = "Chip numarası geçersiz." });
                        continue;
                    }
                    lock (Stored)
                    {
                        if (Stored.Add((r["readerUid"]!.GetValue<string>(), r["rawLine"]!.GetValue<string>()))) stored++;
                        Points.Add(r["pointUid"]!.GetValue<string>());
                    }
                    accepted.Add(id);
                }
                return Json(HttpStatusCode.OK, new { accepted, stored, rejected });
            }
            if (path.EndsWith("/device/heartbeat", StringComparison.Ordinal))
            {
                // Revizyon 96: Agent'ın bildirdiği aktarım sayaçları (Web Admin Canlı Veriler).
                if (JsonNode.Parse(body)?["transfer"] is JsonObject transfer) lock (Stored) LastTransfer = transfer.DeepClone().AsObject();
                return Json(HttpStatusCode.OK, new
                {
                    computerUid = ComputerUid, computerName = "SPOR-COM1", computerEnabled = true, heartbeatSeconds = 10, inventoryRevision = Revision, serverUtc = DateTime.UtcNow,
                    raceState = "active", clockCheckSeconds = 30, clockToleranceMs = 500,
                    task = new
                    {
                        raceUid = Race, raceName = "15ARALIK", raceDate = "2026-12-15", distances = new[] { "10K" }, points = new[] { "4K" }, revision = 1,
                        readerPoints = Readers.Select(r => new { readerUid = r.Uid, pointUid = $"{Race}/p2" }),
                        attempts = new[] { new { distance = "10K", attempt = Attempt } },
                    },
                });
            }
            return Json(HttpStatusCode.OK, new
            {
                computerUid = ComputerUid, computerName = "SPOR-COM1", inventoryRevision = Revision,
                readers = Readers.Select(r => new { deviceUid = r.Uid, name = r.Name, ip = r.Ip, tcpPort = r.Port, connectionMethod = "TCP", description = "", connectionStateName = "" }),
            });
        }

        private static HttpResponseMessage Json(HttpStatusCode code, object value) =>
            new(code) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };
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
                OnlineWindow = TimeSpan.FromSeconds(5),   // Revizyon 99: varsayılan 30 sn = Wait süresi → yük altında sınırda kalıyordu
                Readers = new AgentReaderOptions
                {
                    ControlPort = controlPort, TimeSource = new Revizyon71AgentTests.Ntp(), LocalAddresses = () => [], ClockCheckInterval = TimeSpan.FromSeconds(1),
                    ReconnectBackoff = [TimeSpan.FromMilliseconds(150)], ConnectTimeout = TimeSpan.FromSeconds(5),   // Windows reddi ~2 sn sonra bildirir (üretim varsayılanı 5 sn)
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
                Assert.True(DateTime.UtcNow < until,
                    $"Beklenen durum oluşmadı: okunan {s!.ChipCount}, aktarılan {s.SentCount}, bekleyen {s.PendingCount}, ret {s.RejectedCount}, eşleştirme {s.PairingState}, " +
                    $"aktarım \"{s.TransferMessage}\"; " + string.Join(" | ", s.Readers.Select(c => $"{c.Name} {c.Color} {c.StatusText} {c.Detail}")));
                await Task.Delay(60);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (Agent is not null) await Agent.DisposeAsync();
        }
    }

    private static readonly DateTime T0 = new(2026, 12, 15, 10, 30, 0);

    private static string Line(string chip, int ms) => IpicoLineBuilder.BuildTagLine(0, chip, 1, 1, T0.AddMilliseconds(ms));

    private static bool Integrity(AgentStatus s) => s.ChipCount == s.SentCount + s.PendingCount;

    [Fact]
    public async Task Okumalar_yerelde_saklanir_kesintide_bekler_baglanti_gelince_otomatik_aktarilir_mukerrer_olusmaz()
    {
        using var root = new TempRoot();
        var central = new Central();
        using var data = new Revizyon71AgentTests.DataPort();
        central.Readers = [("r-1", "Reader01", "127.0.0.1", data.Port)];
        await using var control = new FakeIpicoControlServer(TimeSpan.FromHours(3));
        var rig = new Rig(root, central);
        await rig.StartAsync(control.Port, pair: true);
        var s = await rig.Wait(x => x.Readers.Count == 1 && x.Readers[0].Connected && x.Task is not null);
        Assert.True(s.TransferImplemented);
        Assert.Equal($"Chip veri bağlantısı var (127.0.0.1:{data.Port})", s.Readers[0].ConnectionText);
        Assert.Equal("10K:1", s.Attempt);

        // 1) Merkez kapalıyken okumalar alınır, yerelde saklanır, "bekleyen" artar; "aktarılan" ARTMAZ. Reader bağlantısı sürer.
        central.Offline = true;
        data.Send(Line("058003700001", 0));
        data.Send(Line("058003700002", 1250));
        s = await rig.Wait(x => x.ChipCount == 2 && x.Heartbeat is { Online: false });
        Assert.Equal(0, s.SentCount);
        Assert.Equal(2, s.PendingCount);
        Assert.True(Integrity(s));
        Assert.True(s.Readers[0].Connected);
        Assert.All(s.LastChips, c => Assert.Equal("", c.Transfer));   // Bekliyor
        Assert.Equal("058003700002", s.LastChips[0].Chip);              // en yeni en üstte
        Assert.Equal("2026-12-15 10:30:01.250", s.LastChips[0].ReaderTime); // orijinal reader zamanı, milisaniye korunur
        Assert.Empty(central.Stored);

        // 2) Merkez geri gelir: kullanıcı işlemi olmadan bekleyenler gider; yalnızca sunucu onayıyla "aktarıldı".
        central.Offline = false;
        s = await rig.Wait(x => x.SentCount == 2 && x.PendingCount == 0);
        Assert.True(Integrity(s));
        Assert.All(s.LastChips, c => Assert.Equal(TransferStates.Sent, c.Transfer));
        Assert.NotNull(s.LastTransferUtc);
        Assert.Equal(2, central.Stored.Count);
        Assert.All(central.Points, p => Assert.Equal($"{Race}/p2", p));   // okumanın alındığı kontrol noktası

        // 3) Okuma uç noktası tek başına kapalı (heartbeat açık): okumalar bekler, sonra gider.
        central.ReadsOffline = true;
        data.Send(Line("058003700003", 2500));
        s = await rig.Wait(x => x.ChipCount == 3 && x.PendingCount == 1 && (x.TransferMessage ?? "").Contains("aktarılamadı", StringComparison.Ordinal));
        Assert.Equal(2, s.SentCount);
        central.ReadsOffline = false;
        await rig.Wait(x => x.SentCount == 3 && x.PendingCount == 0);

        // 4) Reader aynı ham satırı yeniden gönderdi: Agent ham olarak saklar (silmez), sunucu tek kayıt tutar.
        data.Send(Line("058003700001", 0));
        s = await rig.Wait(x => x.ChipCount == 4 && x.SentCount == 4);
        Assert.Equal(3, central.Stored.Count);

        // 5) Sunucunun reddettiği okuma "aktarım hatası": yeniden gönderilmez, bekleyende sayılır (okunan = aktarılan + bekleyen).
        central.RejectChip = "058003700009";
        data.Send(Line("058003700009", 4000));
        s = await rig.Wait(x => x.RejectedCount == 1);
        Assert.Equal(1, s.PendingCount);
        Assert.True(Integrity(s));
        Assert.Equal(TransferStates.Rejected, s.LastChips[0].Transfer);
        int requests = central.ReadRequests;
        await Task.Delay(800);
        Assert.Equal(requests, central.ReadRequests);   // reddedilen sürekli yeniden gönderilmez

        // 6) Agent yeniden başlatıldı (bilgisayar yeniden açıldı): kayıtlar ve sayaçlar korunur; merkez kapalıyken alınanlar açılışta gider.
        central.Offline = true;
        data.Send(Line("058003700004", 5000));
        await rig.Wait(x => x.ChipCount == 6 && x.PendingCount == 2);
        await rig.DisposeAsync();
        central.Offline = false;
        var rig2 = new Rig(root, central);
        await using (rig2)
        {
            await rig2.StartAsync(control.Port, pair: false);
            s = await rig2.Wait(x => x.PairingState == nameof(PairingStateKind.Paired) && x.ChipCount == 6 && x.SentCount == 5);
            Assert.Equal(1, s.PendingCount);    // yalnızca reddedilen
            Assert.True(Integrity(s));
            Assert.Equal(4, central.Stored.Count);

            // 7) Yarış sıfırlandı (yeni deneme): sayaçlar ve tablo yeni denemeye göre; eski kayıtlar silinmez, karışmaz.
            central.Attempt = 2;
            s = await rig2.Wait(x => x.Attempt == "10K:2");
            Assert.Equal(0, s.ChipCount);
            Assert.Empty(s.LastChips);
            await rig2.Wait(x => x.Readers.Count == 1 && x.Readers[0].Connected);
            data.Send(Line("058003700005", 9000));
            s = await rig2.Wait(x => x.ChipCount == 1 && x.SentCount == 1);
            Assert.Equal("058003700005", s.LastChips[0].Chip);
            Assert.Equal(5, central.Stored.Count);
        }
        Assert.False(data.ReceivedAnything());   // ham veri bağlantısına hiç yazılmaz
    }

    /// <summary>
    /// Revizyon 96: heartbeat aktarım sayaçlarını merkeze bildirir — yerel toplam, gönderilen (yalnızca sunucu onayıyla), gerçekten bekleyen ve
    /// reddedilen AYRI; görev yokken bildirim yok.
    /// </summary>
    [Fact]
    public async Task Revizyon96_heartbeat_aktarim_sayaclarini_bildirir_bekleyen_ve_reddedilen_ayri()
    {
        using var root = new TempRoot();
        var central = new Central();
        using var data = new Revizyon71AgentTests.DataPort();
        central.Readers = [("r-1", "Reader01", "127.0.0.1", data.Port)];
        await using var control = new FakeIpicoControlServer(TimeSpan.FromHours(3));
        await using var rig = new Rig(root, central);
        await rig.StartAsync(control.Port, pair: true);
        await rig.Wait(x => x.Readers.Count == 1 && x.Readers[0].Connected && x.Task is not null);

        async Task<JsonObject> Report(Func<JsonObject, bool> condition)
        {
            var until = DateTime.UtcNow.AddSeconds(30);
            while (true)
            {
                JsonObject? t;
                lock (central.Stored) t = central.LastTransfer?.DeepClone().AsObject();
                if (t is not null && condition(t)) return t;
                Assert.True(DateTime.UtcNow < until, "Beklenen aktarım bildirimi gelmedi: " + t?.ToJsonString());
                await Task.Delay(60);
            }
        }
        static long N(JsonObject t, string name) => t[name]!.GetValue<long>();

        // Okuma uç noktası kapalı: okuma yerelde, "bekleyen" olarak bildirilir; gönderilen artmaz.
        central.ReadsOffline = true;
        data.Send(Line("058003700001", 0));
        var t1 = await Report(t => N(t, "localTotal") == 1 && N(t, "pending") == 1);
        Assert.Equal(Race, t1["raceUid"]!.GetValue<string>());
        Assert.Equal("10K:1", t1["attempt"]!.GetValue<string>());
        Assert.Equal(0, N(t1, "sent"));
        Assert.Equal(0, N(t1, "rejected"));

        // Sunucu onayından sonra gönderilen; reddedilen ayrı (bekleyende sayılmaz).
        central.ReadsOffline = false;
        central.RejectChip = "058003700009";
        data.Send(Line("058003700009", 4000));
        var t2 = await Report(t => N(t, "sent") == 1 && N(t, "rejected") == 1);
        Assert.Equal(2, N(t2, "localTotal"));
        Assert.Equal(0, N(t2, "pending"));
        Assert.NotNull(t2["lastTransferUtc"]);
        Assert.DoesNotContain("ybtd_", t2.ToJsonString(), StringComparison.Ordinal);   // anahtar bildirime girmez
    }

    [Fact]
    public async Task Veri_portu_kontrol_portuysa_baglanilmaz_kart_siyah_ve_nedeni_yazilir()
    {
        using var root = new TempRoot();
        var central = new Central();
        // Reader'ın "veri portu" olarak kontrol (9999 rolündeki) portu girilmiş: kontrol sunucusu dinliyor, saat okunabilir — ama chip gelmez.
        await using var control = new FakeIpicoControlServer(TimeSpan.FromHours(3));
        central.Readers = [("r-1", "Reader01", "127.0.0.1", control.Port)];
        var rig = new Rig(root, central);
        await using (rig)
        {
            await rig.StartAsync(control.Port, pair: true);
            var s = await rig.Wait(x => x.Readers.Count == 1);
            await Task.Delay(1500);
            s = await rig.Wait(x => x.Readers.Count == 1);
            Assert.Equal("black", s.Readers[0].Color);   // kontrol portuna bağlanıldı diye YEŞİL / kırmızı olmaz
            Assert.False(s.Readers[0].Connected);
            Assert.Equal($"PORT YAPILANDIRMA HATASI (veri portu {control.Port})", s.Readers[0].StatusText);
            Assert.Equal("Port yapılandırma hatası", s.Readers[0].ConnectionText);
            Assert.Contains("kontrol", s.Readers[0].Detail, StringComparison.Ordinal);
            Assert.Contains("Web Admin", s.Readers[0].Detail, StringComparison.Ordinal);
            Assert.Equal(0, control.Connections);
        }
    }

    /// <summary>
    /// Revizyon 94: yapılandırma hatası, bağlantı reddi ve veri gelmemesi AYRI metinler; Web Admin'de port düzeltilince (envanter revizyonu artar)
    /// Agent yeniden başlatılmadan güncel portu alır ve veri bağlantısını kurar. 0 / geçersiz port varsayılana çevrilmez.
    /// </summary>
    [Fact]
    public async Task Port_hatalari_ayri_gosterilir_ve_envanter_degisince_agent_guncel_portu_kendiliginden_alir()
    {
        using var root = new TempRoot();
        var central = new Central();
        await using var control = new FakeIpicoControlServer(TimeSpan.FromHours(3));
        central.Readers = [("r-1", "Reader01", "127.0.0.1", 0)];   // bozuk aktarım: 0
        var rig = new Rig(root, central);
        await using (rig)
        {
            await rig.StartAsync(control.Port, pair: true);
            var s = await rig.Wait(x => x.Readers.Count == 1 && x.Readers[0].StatusText.StartsWith("PORT YAPILANDIRMA HATASI", StringComparison.Ordinal));
            Assert.Contains("geçersiz veri portu (0)", s.Readers[0].Detail, StringComparison.Ordinal);   // 0 → 10000'e ÇEVRİLMEZ

            // Dinlemeyen port: reader'a ulaşılıyor ama bağlantı reddediliyor.
            int closed = TestPorts.ClosedPort();
            central.Readers = [("r-1", "Reader01", "127.0.0.1", closed)];
            central.Revision = 2;
            s = await rig.Wait(x => x.Readers.Count == 1 && x.Readers[0].StatusText.StartsWith("VERİ PORTU BAĞLANTIYI REDDETTİ", StringComparison.Ordinal));
            Assert.Equal($"Bağlantı reddedildi (127.0.0.1:{closed})", s.Readers[0].ConnectionText);
            Assert.Equal("black", s.Readers[0].Color);

            // Web Admin'de doğru veri portu girildi → Agent yeniden başlatılmadan bağlanır, okuma gelir.
            using var data = new Revizyon71AgentTests.DataPort();
            central.Readers = [("r-1", "Reader01", "127.0.0.1", data.Port)];
            central.Revision = 3;
            s = await rig.Wait(x => x.Readers.Count == 1 && x.Readers[0].Connected);
            Assert.Equal($"Chip veri bağlantısı var (127.0.0.1:{data.Port})", s.Readers[0].ConnectionText);
            data.Send(Line("058003700009", 0));
            await rig.Wait(x => x.ChipCount == 1);
            Assert.False(data.ReceivedAnything());
        }
    }
}
