using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using App.Tests;
using Timing.Clock;
using Timing.Protocol;
using Ybt.Agent.Core;
using Ybt.Agent.Core.Ipc;
using Ybt.Agent.Core.Pairing;
using Ybt.Agent.Core.Readers;

namespace Agent.Tests;

/// <summary>
/// Revizyon 71: Agent'ın reader yönetimi — sahte merkez (HttpMessageHandler), sahte reader veri portu ve sahte IPICO 9999 kontrol sunucusu (127.0.0.1).
/// Gerçek donanım DEĞİLDİR; renk geçişleri, yarış güvenliği, atama ve ham okuma kaydı denetlenir.
/// </summary>
[Collection(ReaderClockTimingCollection.Name)]
public sealed class Revizyon71AgentTests
{
    private const string Key = "ybtd_TESTANAHTARI0123456789abcdefghijklmnop";
    private const string Uid = "c0ffee00-0000-4000-8000-000000000071";
    private static readonly TimeSpan Turkey = TimeSpan.FromHours(3);

    private sealed class Central : HttpMessageHandler
    {
        public string RaceState { get; set; } = "active";
        public object? Task { get; set; } = new { raceUid = "yaris-1", raceName = "İSTANBUL MARATONU", raceDate = "2026-11-01", distances = new[] { "42K", "15K" }, points = new[] { "10K KONTROL NOKTASI" } };
        public bool Offline { get; set; }
        public bool Revoked { get; set; }
        public long Revision { get; set; } = 1;
        public int ToleranceMs { get; set; } = 500;
        public List<(string Uid, string Name, string Ip, int Port)> Readers { get; set; } = [];
        public JsonArray? LastReports { get; private set; }
        /// <summary>Revizyon 99: merkezin GEÇEN SPORCU yanıtı (null = alan gönderilmez).</summary>
        public object? Passed { get; set; }
        /// <summary>Revizyon 73: son heartbeat'teki görev alındı onayı.</summary>
        public JsonNode? LastAck { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Offline) throw new HttpRequestException("ağ yok");
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/device/pair", StringComparison.Ordinal))
                return Json(HttpStatusCode.OK, new { computerUid = Uid, computerName = "SPOR-COM1", agentId = JsonNode.Parse(body)!["agentId"]!.GetValue<string>(), deviceKey = Key, heartbeatSeconds = 10 });
            if (Revoked || request.Headers.Authorization?.Parameter != Key) return Json(HttpStatusCode.Unauthorized, new { error = "iptal" });
            if (path.EndsWith("/device/heartbeat", StringComparison.Ordinal))
            {
                LastReports = JsonNode.Parse(body)!["readers"] as JsonArray;
                LastAck = JsonNode.Parse(body)!["taskAck"];
                return Json(HttpStatusCode.OK, new
                {
                    computerUid = Uid, computerName = "SPOR-COM1", computerEnabled = true, heartbeatSeconds = 10, inventoryRevision = Revision, serverUtc = DateTime.UtcNow,
                    raceState = RaceState, task = Task, clockCheckSeconds = 30, clockToleranceMs = ToleranceMs, passedAthletes = Passed,
                });
            }
            return Json(HttpStatusCode.OK, new
            {
                computerUid = Uid, computerName = "SPOR-COM1", inventoryRevision = Revision,
                readers = Readers.Select(r => new { deviceUid = r.Uid, name = r.Name, ip = r.Ip, tcpPort = r.Port, connectionMethod = "TCP", description = "", connectionStateName = "" }),
            });
        }

        private static HttpResponseMessage Json(HttpStatusCode code, object value) =>
            new(code) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };
    }

    /// <summary>Sahte reader veri portu (yalnızca yazar; istemciden bayt gelirse kaydeder — Agent HİÇ yazmamalı).</summary>
    internal sealed class DataPort : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly List<TcpClient> _clients = [];
        private bool _stopped;

        public DataPort(int port = 0)
        {
            _listener = new TcpListener(IPAddress.Loopback, port);
            _listener.Start();
            _ = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        var c = await _listener.AcceptTcpClientAsync();
                        lock (_clients) _clients.Add(c);
                        Accepted++;
                    }
                }
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
                {
                    // Sunucu kapatıldı.
                }
            });
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public int Accepted { get; private set; }

        public bool ReceivedAnything()
        {
            lock (_clients) return _clients.Any(c => c.Available > 0);
        }

        public void Send(string line)
        {
            lock (_clients)
                foreach (var c in _clients) c.GetStream().Write(Encoding.ASCII.GetBytes(line + "\r\n"));
        }

        public void Dispose()
        {
            if (_stopped) return;
            _stopped = true;
            _listener.Stop();
            lock (_clients) foreach (var c in _clients) c.Dispose();
        }
    }

    internal sealed class Ntp : IReferenceTimeSource
    {
        public bool Fail { get; set; }

        public Task<ReferenceSample> QueryAsync(string server, TimeSpan timeout, CancellationToken ct) =>
            Fail ? Task.FromException<ReferenceSample>(new TimeoutException("yanıt yok")) : Task.FromResult(new ReferenceSample(server, DateTime.UtcNow, TimeSpan.Zero, TimeSpan.FromMilliseconds(10), 1));
    }

    private sealed class Rig : IAsyncDisposable
    {
        public TempRoot Root { get; } = new();
        public Central Central { get; } = new();
        public Ntp Ntp { get; } = new();
        public AgentPipeClient Client { get; private set; } = null!;
        public AgentRuntime Agent { get; private set; } = null!;

        public async Task StartAsync(int controlPort, bool pair = true, TimeSpan? raceValid = null)
        {
            string pipe = "YBT.Agent.test." + Guid.NewGuid().ToString("N");
            Agent = new AgentRuntime(new AgentOptions
            {
                Root = Root.Path, PipeName = pipe, ConsoleMode = true, Machine = new FakeMachine(), HealthTimeout = TimeSpan.FromSeconds(1), CentralHandler = Central,
                HeartbeatInterval = TimeSpan.FromMilliseconds(150), RaceStateValidFor = raceValid ?? TimeSpan.FromSeconds(60),
                Readers = new AgentReaderOptions
                {
                    ControlPort = controlPort, TimeSource = Ntp, LocalAddresses = () => [], ClockCheckInterval = TimeSpan.FromSeconds(1),
                    ReconnectBackoff = [TimeSpan.FromMilliseconds(150)], ConnectTimeout = TimeSpan.FromSeconds(2),
                },
            });
            Agent.Start();
            Client = new AgentPipeClient(pipe);
            if (!pair) return;
            Assert.True((await Client.SendAsync(AgentOps.SetServer, new ServerArgs("http://127.0.0.1:8089", true))).Ok);
            var r = await Client.SendAsync(AgentOps.Pair, new PairArgs("ABCD-EF23"));
            Assert.True(r.Ok, r.Error);
        }

        public async Task<AgentStatus> Wait(Func<AgentStatus, bool> condition, int seconds = 20)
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
            Root.Dispose();
        }
    }

    [Fact]
    public async Task Revizyon99_gecen_sporcu_merkezden_gelir_diske_yazilir_baglanti_kesilince_guncel_degil_deneme_degisince_gosterilmez()
    {
        await using var control = new FakeIpicoControlServer(Turkey);
        await using var rig = new Rig();
        rig.Central.Task = new { raceUid = "yaris-1", raceName = "İSTANBUL MARATONU", raceDate = "2026-11-01", distances = new[] { "42K" }, points = new[] { "10K" },
            attempts = new[] { new { distance = "42K", attempt = 1 } } };
        await rig.StartAsync(control.Port);
        var s = await rig.Wait(x => x.Task is not null);
        Assert.Null(s.PassedAthletes);   // merkez bildirmedi: sayı uydurulmaz

        rig.Central.Passed = new { total = 2, items = new[] { new { distance = "42K", point = "10K", role = "checkpoint", attempt = 1, count = 2 } }, snapshotUtc = DateTime.UtcNow, revision = 5 };
        s = await rig.Wait(x => x.PassedAthletes == 2 && x.PassedCurrent);
        Assert.Equal(0, s.ChipCount);   // geçen sporcu okunan chip sayısından bağımsız
        Assert.Single(s.PassedItems);

        // Merkez kesildi: son doğrulanmış değer korunur, güncel değil.
        rig.Central.Offline = true;
        s = await rig.Wait(x => !x.PassedCurrent, 60);
        Assert.Equal(2, s.PassedAthletes);
        Assert.True(File.Exists(Path.Combine(rig.Root.Path, "Data", "gecen-sporcu.json")));

        // Bağlantı geri geldi, yarış sıfırlandı (deneme 2) ve merkez henüz yeni sayıyı vermedi → eski denemenin sayısı GÖSTERİLMEZ.
        rig.Central.Passed = null;
        rig.Central.Task = new { raceUid = "yaris-1", raceName = "İSTANBUL MARATONU", raceDate = "2026-11-01", distances = new[] { "42K" }, points = new[] { "10K" },
            attempts = new[] { new { distance = "42K", attempt = 2 } } };
        rig.Central.Offline = false;
        s = await rig.Wait(x => x.Attempt == "42K:2");
        Assert.Null(s.PassedAthletes);
        rig.Central.Passed = new { total = 0, items = new[] { new { distance = "42K", point = "10K", role = "checkpoint", attempt = 2, count = 0 } }, snapshotUtc = DateTime.UtcNow, revision = 6 };
        s = await rig.Wait(x => x.PassedAthletes == 0 && x.PassedCurrent);
    }

    private static string Line(string chip) => IpicoLineBuilder.BuildTagLine(0, chip, 1, 1, new DateTime(2026, 11, 1, 9, 15, 30, 250));

    [Fact]
    public async Task Renk_gecisleri_siyah_kirmizi_yesil_kirmizi_siyah_ve_yeniden_dogrulama()
    {
        await using var control = new FakeIpicoControlServer(Turkey + TimeSpan.FromSeconds(7));
        await using var rig = new Rig();
        int port = TestPorts.ClosedPort();
        rig.Central.Readers = [("r-1", "Reader 01", "127.0.0.1", port)];
        await rig.StartAsync(control.Port);

        // 1) Bağlı değilken SİYAH, düğme yok.
        var s = await rig.Wait(x => x.Readers.Count == 1);
        Assert.Equal("black", s.Readers[0].Color);
        Assert.False(s.Readers[0].CanSync);

        // 2) Bağlanınca KIRMIZI; saat farklı → düğme.
        var data = new DataPort(port);
        s = await rig.Wait(x => x.Readers[0].NeedsSync);
        Assert.Equal("red", s.Readers[0].Color);
        Assert.True(s.Readers[0].CanSync);
        Assert.StartsWith("ZAMAN EŞİT DEĞİL", s.Readers[0].StatusText, StringComparison.Ordinal);   // Revizyon 99 metni
        Assert.InRange(s.Readers[0].DriftMs!.Value, 6500, 7500);
        Assert.Equal(7.0, (s.Readers[0].ReaderClock!.Value - s.Readers[0].NtpClock!.Value).TotalSeconds, 0.6);
        Assert.DoesNotContain(control.Commands, c => c.StartsWith("setdate", StringComparison.Ordinal)); // ölçüm saati değiştirmez
        Assert.True(rig.Central.LastReports!.Count == 1);

        // 3) Eşitle → YEŞİL; uyarı / düğme kalkar; merkeze de yeşil bildirilir.
        var r = await rig.Client.SendAsync(AgentOps.SyncReader, new SyncReaderArgs("r-1"));
        Assert.True(r.Ok, r.Error);
        s = await rig.Wait(x => x.Readers[0].Color == "green");
        Assert.False(s.Readers[0].NeedsSync);
        Assert.False(s.Readers[0].CanSync);
        await rig.Wait(_ => rig.Central.LastReports![0]!["clockVerified"]!.GetValue<bool>());

        // 4) Saat bozulunca yeniden KIRMIZI.
        await control.ShiftAsync(TimeSpan.FromSeconds(3));
        s = await rig.Wait(x => x.Readers[0].Color == "red");
        Assert.True(s.Readers[0].NeedsSync);

        // 5) Bağlantı kopunca SİYAH (eski saat gösterilmez).
        data.Dispose();
        s = await rig.Wait(x => x.Readers[0].Color == "black");
        Assert.Null(s.Readers[0].ReaderClock);
        Assert.False(s.Readers[0].CanSync);

        // 6) Saat doğru olsa bile yeniden bağlanınca önce KIRMIZI, doğrulanınca YEŞİL.
        await control.ShiftAsync(TimeSpan.FromSeconds(-3));
        using var again = new DataPort(port);
        bool sawRed = false;
        rig.Agent.Log.Info("yeniden bağlanma bekleniyor");
        await rig.Wait(x =>
        {
            sawRed |= x.Readers[0] is { Connected: true, Color: "red" };
            return x.Readers[0].Color == "green";
        });
        Assert.True(sawRed, "yeniden bağlanan reader doğrulanmadan yeşil oldu");
        Assert.False(again.ReceivedAnything()); // ham veri bağlantısına hiç yazılmaz
    }

    [Fact]
    public async Task Yaris_surerken_ve_durum_belirsizken_saat_degistirilmez()
    {
        await using var control = new FakeIpicoControlServer(Turkey + TimeSpan.FromSeconds(5));
        using var data = new DataPort();
        await using var rig = new Rig();
        rig.Central.RaceState = "running";
        rig.Central.Readers = [("r-1", "Reader 01", "127.0.0.1", data.Port)];
        await rig.StartAsync(control.Port, raceValid: TimeSpan.FromSeconds(2));

        var s = await rig.Wait(x => x.Readers.Count == 1 && x.Readers[0].NeedsSync);
        Assert.False(s.Readers[0].CanSync);
        // Revizyon 99: uyarı (zaman eşit değil) sürer; düğme görünür ama pasif, nedeni ayrı alanda.
        Assert.StartsWith("ZAMAN EŞİT DEĞİL", s.Readers[0].StatusText, StringComparison.Ordinal);
        Assert.Contains("Yarış sürüyor", s.Readers[0].SyncBlockedReason, StringComparison.Ordinal);
        var r = await rig.Client.SendAsync(AgentOps.SyncReader, new SyncReaderArgs("r-1"));
        Assert.False(r.Ok);
        Assert.Contains("Yarış sürüyor", r.Error, StringComparison.Ordinal);
        s = await rig.Wait(x => x.Readers[0].SyncError is not null);
        Assert.Contains("Yarış sürüyor", s.Readers[0].SyncError, StringComparison.Ordinal);   // hata kartta (Client beyaz pencere açmaz)

        // Durum bilinmiyor (tanınmayan değer) → engelli.
        rig.Central.RaceState = "baska";
        await rig.Wait(x => x.RaceState == "baska");
        Assert.False((await rig.Client.SendAsync(AgentOps.SyncReader, new SyncReaderArgs("r-1"))).Ok);

        // Yarış yok → düğme açılır; merkez kesilip durum eskiyince yeniden engelli, reader bağlantısı SÜRER.
        rig.Central.RaceState = "none";
        rig.Central.Task = null;
        await rig.Wait(x => x.Readers[0].CanSync);
        rig.Central.Offline = true;
        s = await rig.Wait(x => x.RaceState is null && !x.Readers[0].CanSync);
        Assert.True(s.Readers[0].Connected);
        Assert.Equal("red", s.Readers[0].Color);
        r = await rig.Client.SendAsync(AgentOps.SyncReader, new SyncReaderArgs("r-1"));
        Assert.False(r.Ok);
        Assert.Contains("doğrulanamadı", r.Error, StringComparison.Ordinal);
        Assert.DoesNotContain(control.Commands, c => c.StartsWith("setdate", StringComparison.Ordinal));

        // Atanmamış reader eşitlenemez.
        Assert.False((await rig.Client.SendAsync(AgentOps.SyncReader, new SyncReaderArgs("baska-reader"))).Ok);
    }

    [Fact]
    public async Task Guvenilir_referans_yokken_kirmizi_ve_saat_degismez()
    {
        await using var control = new FakeIpicoControlServer(Turkey);
        using var data = new DataPort();
        await using var rig = new Rig();
        rig.Ntp.Fail = true;
        rig.Central.Readers = [("r-1", "Reader 01", "127.0.0.1", data.Port)];
        await rig.StartAsync(control.Port);
        var s = await rig.Wait(x => x.Readers.Count == 1 && x.Readers[0].MeasuredUtc is not null);
        Assert.Equal("red", s.Readers[0].Color);
        Assert.Null(s.Readers[0].NtpClock); // bilgisayar saati NTP diye gösterilmez
        Assert.Equal("ZAMAN DOĞRULANAMADI (güvenilir NTP referansı yok)", s.Readers[0].StatusText);   // Revizyon 99: EŞİT DEĞİL ile ayrı
        Assert.False(s.Readers[0].CanSync);
        var r = await rig.Client.SendAsync(AgentOps.SyncReader, new SyncReaderArgs("r-1"));
        Assert.False(r.Ok);
        Assert.DoesNotContain(control.Commands, c => c.StartsWith("setdate", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Gorev_coklu_reader_chip_kaydi_cevrimdisi_acilis_ve_atama_degisikligi()
    {
        await using var control = new FakeIpicoControlServer(Turkey);
        using var a = new DataPort();
        using var b = new DataPort();
        await using var rig = new Rig();
        rig.Central.Readers = [("r-1", "Reader 01", "127.0.0.1", a.Port), ("r-2", "Reader 02", "127.0.0.1", b.Port), ("r-3", "Reader 03", "", 10000)];
        await rig.StartAsync(control.Port);
        var s = await rig.Wait(x => x.Task is not null && x.Readers.Count == 3 && x.Readers.Take(2).All(c => c.Connected));
        Assert.Equal("İSTANBUL MARATONU", s.Task!.RaceName);
        Assert.Equal(["42K", "15K"], s.Task.Distances);
        Assert.Equal(["10K KONTROL NOKTASI"], s.Task.Points);
        Assert.Equal("black", s.Readers[2].Color);           // IP'si olmayan reader'a bağlanılmaz
        Assert.Equal("active", s.RaceState);

        a.Send(Line("058003700001"));
        a.Send("bozuk satir");
        b.Send(Line("058003700002"));
        s = await rig.Wait(x => x.ChipCount == 2);
        Assert.Equal(2, s.LastChips.Count);
        Assert.Contains(s.LastChips, c => c.Chip == "058003700001" && c.ReaderKey == "r-1" && c.ReaderTime.StartsWith("2026-11-01 09:15:30.2", StringComparison.Ordinal));
        Assert.True(s.TransferImplemented);   // Revizyon 92

        // Biri kopar, öteki etkilenmez.
        a.Dispose();
        s = await rig.Wait(x => !x.Readers[0].Connected);
        Assert.True(s.Readers[1].Connected);

        // Atama değişir (r-1 çıkar): değişmeyen r-2'nin bağlantısına dokunulmaz.
        int accepted = b.Accepted;
        rig.Central.Readers = [("r-2", "Reader 02", "127.0.0.1", b.Port)];
        rig.Central.Revision = 2;
        s = await rig.Wait(x => x.Readers.Count == 1);
        Assert.Equal("Reader 02", s.Readers[0].Name);
        Assert.Equal(accepted, b.Accepted);

        // Merkez yokken yeniden başlayan Agent: son görev + reader'lar korunur, okuma sürer.
        rig.Central.Offline = true;
        await rig.Agent.DisposeAsync();
        await rig.StartAsync(control.Port, pair: false);
        s = await rig.Wait(x => x.Readers.Count == 1 && x.Readers[0].Connected);
        Assert.Equal("İSTANBUL MARATONU", s.Task!.RaceName);
        Assert.Null(s.RaceState);
        b.Send(Line("058003700003"));
        s = await rig.Wait(x => x.ChipCount == 3);
        Assert.Equal("058003700003", s.LastChips[0].Chip);
        Assert.Equal(3, s.LastChips[0].No);

        // Eşleştirme merkezden kaldırılınca reader'lar bırakılır, görev silinir; ham okumalar DURUR.
        rig.Central.Offline = false;
        rig.Central.Revoked = true;
        s = await rig.Wait(x => x.PairingState == "Revoked");
        Assert.Empty(s.Readers);
        Assert.Null(s.Task);
        Assert.Equal(3, rig.Agent.Store.Reads("yaris-1", 10).Count);
    }

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Revizyon73_gorev_kaydedilince_onay_gider_okuma_alindigi_andaki_noktada_kalir()
    {
        await using var control = new FakeIpicoControlServer(Turkey);
        using var a = new DataPort();
        await using var rig = new Rig();
        rig.Central.Readers = [("r-1", "Reader 01", "127.0.0.1", a.Port)];
        rig.Central.Task = null;
        await rig.StartAsync(control.Port);
        await rig.Wait(x => x.Readers.Count == 1 && x.Readers[0].Connected);
        Assert.Null(rig.Central.LastAck);   // görev yokken onay yok

        object Job(string uid, string name, int revision, string point, string pointUid) => new
        {
            raceUid = uid, raceName = name, raceDate = "2026-12-20", distances = new[] { "10K", "21K" }, points = new[] { point }, revision,
            readerPoints = new[] { new { readerUid = "r-1", pointUid } },
        };
        // Görev gelir: Client kendiliğinden gösterir; onay YALNIZCA diske yazılan görev için gider.
        rig.Central.Task = Job("yaris-A", "YARIŞ A", 3, "5K", "nokta-5");
        var s = await rig.Wait(x => x.Task?.RaceName == "YARIŞ A");
        Assert.Equal(["10K", "21K"], s.Task!.Distances);
        Assert.Equal("SPOR-COM1", s.CentralComputerName);
        await Until(() => rig.Central.LastAck?["revision"]?.GetValue<int>() == 3);
        Assert.Equal("yaris-A", rig.Central.LastAck!["raceUid"]!.GetValue<string>());
        Assert.Contains("yaris-A", File.ReadAllText(Path.Combine(rig.Root.Path, "Config", "gorev.json")), StringComparison.Ordinal);
        a.Send(Line("058003700001"));
        await rig.Wait(x => x.ChipCount == 1);

        // Yeni yarış: önceki yarışın okumaları eskisinde (ve kendi noktasında) kalır.
        rig.Central.Task = Job("yaris-B", "YARIŞ B", 1, "FINISH", "nokta-F");
        s = await rig.Wait(x => x.Task?.RaceName == "YARIŞ B");
        Assert.Equal(0, s.ChipCount);
        a.Send(Line("058003700002"));
        await rig.Wait(x => x.ChipCount == 1);
        Assert.Equal("nokta-5", Assert.Single(PointsOf(rig, "yaris-A")));
        Assert.Equal("nokta-F", Assert.Single(PointsOf(rig, "yaris-B")));

        // Aynı yarışta nokta değişirse eski okuma eski noktasında kalır.
        rig.Central.Task = Job("yaris-B", "YARIŞ B", 2, "15K", "nokta-15");
        await Until(() => rig.Central.LastAck?["revision"]?.GetValue<int>() == 2);
        a.Send(Line("058003700003"));
        await rig.Wait(x => x.ChipCount == 2);
        Assert.Equal(["nokta-15", "nokta-F"], PointsOf(rig, "yaris-B").Order(StringComparer.Ordinal));

        // Sunucu yokken yeniden başlayan bilgisayar son görevle çalışır; kapalıyken değişen görevi açılınca alır.
        rig.Central.Offline = true;
        await rig.Agent.DisposeAsync();
        await rig.StartAsync(control.Port, pair: false);
        s = await rig.Wait(x => x.Task?.RaceName == "YARIŞ B" && x.Readers.Count == 1 && x.Readers[0].Connected);
        rig.Central.Task = Job("yaris-B", "YARIŞ B YENİ", 4, "15K", "nokta-15");
        rig.Central.Offline = false;
        await rig.Wait(x => x.Task?.RaceName == "YARIŞ B YENİ", 30);
        await Until(() => rig.Central.LastAck?["revision"]?.GetValue<int>() == 4);
        Assert.Equal(2, rig.Agent.Store.Reads("yaris-B", 10).Count);
        Assert.False(a.ReceivedAnything());   // reader'a hiç bayt yazılmadı
    }

    [Fact]
    public async Task Revizyon82_gorevdeki_resmi_startlar_agent_durumuna_ve_goreve_gelir()
    {
        await using var control = new FakeIpicoControlServer(Turkey);
        using var a = new DataPort();
        await using var rig = new Rig();
        rig.Central.Readers = [("r-1", "Reader 01", "127.0.0.1", a.Port)];
        rig.Central.Task = new
        {
            raceUid = "yaris-S", raceName = "YARIŞ S", raceDate = "2026-12-20", distances = new[] { "10K", "21K" }, points = new[] { "FINISH" }, revision = 1,
            readerPoints = new[] { new { readerUid = "r-1", pointUid = "nokta-F" } },
        };
        await rig.StartAsync(control.Port);
        var s = await rig.Wait(x => x.Task?.RaceName == "YARIŞ S");
        Assert.Null(s.Task!.OfficialStarts);   // eski sunucu / start verilmemiş: alan yok

        // YBT.exe start verince sunucu görevi resmi startlarla yeniden gönderir (mesafe + yarış grubu); Agent yalnızca bilgi olarak saklar.
        rig.Central.Task = new
        {
            raceUid = "yaris-S", raceName = "YARIŞ S", raceDate = "2026-12-20", distances = new[] { "10K", "21K" }, points = new[] { "FINISH" }, revision = 1,
            readerPoints = new[] { new { readerUid = "r-1", pointUid = "nokta-F" } },
            officialStarts = new object[]
            {
                new { distance = "10K", group = (string?)null, start = "2026-12-20T09:00:00.000" },
                new { distance = "21K", group = "Elit", start = "2026-12-20T09:05:00.250" },
            },
        };
        s = await rig.Wait(x => x.Task?.OfficialStarts?.Count == 2);
        Assert.Equal(new OfficialStartInfo("10K", null, "2026-12-20T09:00:00.000"), s.Task!.OfficialStarts![0]);
        Assert.Equal(new OfficialStartInfo("21K", "Elit", "2026-12-20T09:05:00.250"), s.Task.OfficialStarts[1]);
        Assert.Contains("2026-12-20T09:05:00.250", File.ReadAllText(Path.Combine(rig.Root.Path, "Config", "gorev.json")), StringComparison.Ordinal);
        Assert.False(a.ReceivedAnything());   // reader'a hiç bayt yazılmadı
    }

    /// <summary>Yarışın ham okumalarına kaydedilmiş nokta kimlikleri (yalnızca okur).</summary>
    private static List<string> PointsOf(Rig rig, string raceUid)
    {
        using var con = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(rig.Root.Path, "Data", "agent.db"), Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly, Pooling = false,
        }.ToString());
        con.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT p.point_uid FROM chip_read_race r JOIN chip_read_point p ON p.read_id = r.read_id WHERE r.race_uid = $race ORDER BY r.read_id";
        cmd.Parameters.AddWithValue("$race", raceUid);
        using var reader = cmd.ExecuteReader();
        var list = new List<string>();
        while (reader.Read()) list.Add(reader.GetString(0));
        return list;
    }

    private static async Task Until(Func<bool> condition, int seconds = 20)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "Beklenen durum oluşmadı.");
            await Task.Delay(60);
        }
    }

    [Fact]
    public void Saha_kullanicisinin_tek_islemi_esitleme_yonetim_islemleri_korunur()
    {
        Assert.False(AgentOps.IsAdministrative(AgentOps.SyncReader));
        Assert.True(AgentOps.IsAdministrative(AgentOps.Pair));
        Assert.True(AgentOps.IsAdministrative(AgentOps.SetServer));
        Assert.True(AgentOps.IsAdministrative(AgentOps.CompleteSetup));
    }
}
