using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;

namespace Server.Tests;

/// <summary>
/// Revizyon 96 (2. aşama): Web Admin "Uzaktan Yönetim" (bellek içi sunucu; gerçek PostgreSQL: Docker testi). Komutlar yalnızca tanımlı listeden,
/// heartbeat ile teslim; "Başarılı" yalnızca Agent bildirince; süresi dolan komut sonradan uygulanmaz; mükerrer komut açılmaz; yarış sürerken yasak
/// işlem onayla da reddedilir; her adım işlem kaydında; çevrimdışı bilgisayarın sağlık bilgisi güncel gösterilmez; turuncu yalnızca yeşil + START hazır.
/// </summary>
public sealed partial class WebAdminTests
{
    private static object Health96(params string[] paused) => new
    {
        osVersion = "Windows 11 Pro", agentVersion = "0.15.6", agentRevision = "97", clientVersion = "0.15.6", clientRunning = true,
        clientSeenUtc = "2026-12-08T10:00:00Z", clientUser = "SAHA\\operator", consoleMode = false, serviceName = "YBTAgent", cpuPercent = 12.5,
        memoryTotalMb = 16384, memoryUsedMb = 6000, diskTotalMb = 500000, diskFreeMb = 200000, diskDrive = "C:\\", agentStartedUtc = "2026-12-08T09:00:00Z",
        uptimeSeconds = 3600, pausedReaders = paused,
    };

    private static async Task<JsonElement> BeatHealth(Browser dev, string key, object? health, params object[] readers) =>
        await dev.Json(await dev.Send(HttpMethod.Post, "/api/v1/device/heartbeat",
            new { agentId = AgentA, machineName = "SPOR-COM1", agentVersion = "0.15.6", localIps = new[] { "192.168.1.50" }, osVersion = "", readers, health }, bearer: key));

    private static object Cmd(long pc, string command, string? reader = null, bool confirm = false, string? requestId = null, int? expires = null) => new
    {
        requestId = requestId ?? Guid.NewGuid().ToString("D"), computerId = pc, readerUid = reader, command, confirm, expiresSeconds = expires,
    };

    private static Task<(HttpResponseMessage Res, JsonElement Body)> Report(Browser dev, string key, string uid, string state, string message = "", object? result = null) =>
        Raw(dev, HttpMethod.Post, $"/api/v1/device/commands/{uid}", new { state, message, result }, key);

    [Fact]
    public async Task Revizyon96_uzaktan_komut_yasam_dongusu_yetki_mukerrer_sure_ve_islem_kaydi()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (pc, reader, key) = await PairWithReader(admin, dev);

        // Sağlık bildirimi olmayan (eski) Agent: komut desteklenmiyor; heartbeat'e komut eklenmez.
        var list0 = await admin.GetJson("/api/v1/remote/computers");
        var row0 = list0.GetProperty("computers").EnumerateArray().Single(c => c.GetProperty("id").GetInt64() == pc);
        Assert.False(row0.GetProperty("supportsCommands").GetBoolean());
        Assert.Equal(JsonValueKind.Null, row0.GetProperty("health").ValueKind);
        Assert.Equal(21, list0.GetProperty("catalog").GetArrayLength());

        var beat = await BeatHealth(dev, key, Health96(), Rs(reader, true, false));
        Assert.Empty(beat.GetProperty("commands").EnumerateArray());
        var row1 = (await admin.GetJson($"/api/v1/remote/computers/{pc}")).GetProperty("computer");
        Assert.True(row1.GetProperty("supportsCommands").GetBoolean());
        Assert.Equal("online", row1.GetProperty("connection").GetString());
        Assert.Equal("192.168.1.50", row1.GetProperty("ip").GetString());
        var h = row1.GetProperty("health");
        Assert.True(h.GetProperty("current").GetBoolean());
        Assert.Equal(12.5, h.GetProperty("cpuPercent").GetDouble());
        Assert.True(h.GetProperty("clientRunning").GetBoolean());
        Assert.Equal("Çalışıyor", h.GetProperty("serviceState").GetString());
        Assert.Equal("red", row1.GetProperty("readers")[0].GetProperty("color").GetString());   // bağlı, saat doğrulanmamış

        // Yetki: oturumsuz ve izleyici komut gönderemez; cihaz anahtarı Web Admin uçlarını kullanamaz.
        var anon = new Browser(app.GetTestClient());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Raw(anon, HttpMethod.Post, "/api/v1/remote/commands", Cmd(pc, "agent.status"))).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Post, "/api/v1/remote/commands", Cmd(pc, "agent.status"), key)).Res.StatusCode);
        await admin.Json(await admin.Post("/api/v1/users", new { userName = "izleyici96", displayName = "Saha", role = "viewer", password = "Baslangic-Parola-96" }));
        var viewer = new Browser(app.GetTestClient());
        await viewer.Login("izleyici96", "Baslangic-Parola-96");
        await viewer.Json(await viewer.Post("/api/v1/auth/password", new { currentPassword = "Baslangic-Parola-96", newPassword = "Izleyici-Yeni-Parola-96" }));
        await viewer.Login("izleyici96", "Izleyici-Yeni-Parola-96");
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(viewer, HttpMethod.Post, "/api/v1/remote/commands", Cmd(pc, "agent.status"))).Res.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Raw(viewer, HttpMethod.Get, "/api/v1/remote/computers")).Res.StatusCode);   // görüntüleme serbest

        // Yalnızca tanımlı komutlar; reader gereksinimi; riskli işlem onaysız reddedilir.
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(admin, HttpMethod.Post, "/api/v1/remote/commands", Cmd(pc, "powershell"))).Res.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(admin, HttpMethod.Post, "/api/v1/remote/commands", Cmd(pc, "reader.status"))).Res.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(admin, HttpMethod.Post, "/api/v1/remote/commands", Cmd(pc, "agent.status", reader))).Res.StatusCode);
        var chk = (await Raw(admin, HttpMethod.Post, "/api/v1/remote/commands/check", Cmd(pc, "reader.disconnect", reader))).Body;
        Assert.True(chk.GetProperty("allowed").GetBoolean());
        Assert.True(chk.GetProperty("needsConfirm").GetBoolean());
        Assert.NotEmpty(chk.GetProperty("warnings").EnumerateArray());
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(admin, HttpMethod.Post, "/api/v1/remote/commands", Cmd(pc, "reader.disconnect", reader))).Res.StatusCode);
        Assert.Empty(await _store.ListCommandsAsync(pc, 50, default));   // reddedilen istek kayıt açmaz

        // Oluşturma: Bekliyor; aynı istek kimliği tek komut; aynı işlem etkinken yenisi açılmaz (409).
        string req = Guid.NewGuid().ToString("D");
        var c1 = await admin.Json(await admin.Post("/api/v1/remote/commands", Cmd(pc, "reader.status", reader, requestId: req)));
        string uid = c1.GetProperty("uid").GetString()!;
        Assert.Equal("pending", c1.GetProperty("state").GetString());
        Assert.Equal(uid, (await admin.Json(await admin.Post("/api/v1/remote/commands", Cmd(pc, "reader.status", reader, requestId: req)))).GetProperty("uid").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Raw(admin, HttpMethod.Post, "/api/v1/remote/commands", Cmd(pc, "reader.status", reader))).Res.StatusCode);
        Assert.Single(await _store.ListCommandsAsync(pc, 50, default));

        // Teslim: heartbeat yanıtında; "received" → Cihaza ulaştı; "running"; "succeeded" yalnızca Agent bildirince.
        var delivered = Assert.Single((await BeatHealth(dev, key, Health96(), Rs(reader, true, false))).GetProperty("commands").EnumerateArray());
        Assert.Equal(uid, delivered.GetProperty("uid").GetString());
        Assert.Equal(reader.ToLowerInvariant(), delivered.GetProperty("readerUid").GetString());
        Assert.Equal("pending", (await admin.GetJson($"/api/v1/remote/commands/{uid}")).GetProperty("state").GetString());   // heartbeat'te görmek "ulaştı" değildir
        var rec = await Report(dev, key, uid, "received");
        Assert.True(rec.Body.GetProperty("execute").GetBoolean());
        Assert.True((await Report(dev, key, uid, "received")).Body.GetProperty("execute").GetBoolean());   // tekrar bildirim aynı komut
        Assert.Equal("delivered", (await admin.GetJson($"/api/v1/remote/commands/{uid}")).GetProperty("state").GetString());
        Assert.True((await Report(dev, key, uid, "running")).Body.GetProperty("ok").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await Report(dev, key, uid, "bitti")).Res.StatusCode);
        var done = await Report(dev, key, uid, "succeeded", "Reader bağlı.", new { connected = true });
        Assert.Equal("succeeded", done.Body.GetProperty("state").GetString());
        var got = await admin.GetJson($"/api/v1/remote/commands/{uid}");
        Assert.Equal("succeeded", got.GetProperty("state").GetString());
        Assert.True(got.GetProperty("result").GetProperty("connected").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, got.GetProperty("deliveredUtc").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, got.GetProperty("startedUtc").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, got.GetProperty("completedUtc").ValueKind);
        Assert.False((await Report(dev, key, uid, "failed", "geç")).Body.GetProperty("ok").GetBoolean());   // bitmiş komut değişmez
        Assert.Equal("succeeded", (await admin.GetJson($"/api/v1/remote/commands/{uid}")).GetProperty("state").GetString());

        // Riskli komut onayla açılır; yalnızca Bekliyor iptal edilir.
        var risky = await admin.Json(await admin.Post("/api/v1/remote/commands", Cmd(pc, "reader.disconnect", reader, confirm: true)));
        Assert.True(risky.GetProperty("confirmed").GetBoolean());
        string riskyUid = risky.GetProperty("uid").GetString()!;
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(viewer, HttpMethod.Post, $"/api/v1/remote/commands/{riskyUid}/cancel", new { })).Res.StatusCode);
        Assert.Equal("cancelled", (await admin.Json(await admin.Post($"/api/v1/remote/commands/{riskyUid}/cancel"))).GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Raw(admin, HttpMethod.Post, $"/api/v1/remote/commands/{riskyUid}/cancel", new { })).Res.StatusCode);
        Assert.False((await Report(dev, key, riskyUid, "received")).Body.GetProperty("execute").GetBoolean());   // iptal edilen uygulanmaz

        // Süresi dolan komut: cihaza verilmez ve sonradan "alındı" denince uygulatılmaz.
        var old = await admin.Json(await admin.Post("/api/v1/remote/commands", Cmd(pc, "agent.versions", expires: 30)));
        string oldUid = old.GetProperty("uid").GetString()!;
        _time.Advance(TimeSpan.FromSeconds(45));
        Assert.DoesNotContain((await BeatHealth(dev, key, Health96())).GetProperty("commands").EnumerateArray(), c => c.GetProperty("uid").GetString() == oldUid);
        var late = await Report(dev, key, oldUid, "received");
        Assert.False(late.Body.GetProperty("execute").GetBoolean());
        Assert.Equal("timeout", (await admin.GetJson($"/api/v1/remote/commands/{oldUid}")).GetProperty("state").GetString());

        // Ulaşan ama sonuç bildirmeyen komut: süre + tolerans sonunda zaman aşımı ("başarılı" yazılmaz); geç gelen sonuç notla kaydedilir.
        var slow = await admin.Json(await admin.Post("/api/v1/remote/commands", Cmd(pc, "agent.logs", expires: 60)));
        string slowUid = slow.GetProperty("uid").GetString()!;
        Assert.True((await Report(dev, key, slowUid, "received")).Body.GetProperty("execute").GetBoolean());
        _time.Advance(TimeSpan.FromMinutes(5));
        var to = await admin.GetJson($"/api/v1/remote/commands/{slowUid}");
        Assert.Equal("timeout", to.GetProperty("state").GetString());
        Assert.Contains("doğrulanamadı", to.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal("succeeded", (await Report(dev, key, slowUid, "succeeded", "200 satır")).Body.GetProperty("state").GetString());
        Assert.StartsWith("(Süre aşımından sonra bildirildi)", (await admin.GetJson($"/api/v1/remote/commands/{slowUid}")).GetProperty("message").GetString(), StringComparison.Ordinal);

        // Çevrimdışı: sağlık bilgisi "son bilinen" (Client durumu / servis bilinmiyor), uyarı süreli uygulanma.
        var off = (await admin.GetJson($"/api/v1/remote/computers/{pc}")).GetProperty("computer");
        Assert.Equal("offline", off.GetProperty("connection").GetString());
        Assert.False(off.GetProperty("health").GetProperty("current").GetBoolean());
        Assert.Equal(JsonValueKind.Null, off.GetProperty("health").GetProperty("clientRunning").ValueKind);
        Assert.StartsWith("Bilinmiyor", off.GetProperty("health").GetProperty("serviceState").GetString(), StringComparison.Ordinal);
        var offChk = (await Raw(admin, HttpMethod.Post, "/api/v1/remote/commands/check", Cmd(pc, "agent.status"))).Body;
        Assert.Contains(offChk.GetProperty("warnings").EnumerateArray(), w => w.GetString()!.Contains("çevrimdışı", StringComparison.Ordinal));

        // İşlem kaydı: oluşturma, iptal, sonuç, zaman aşımı (kullanıcı, hedef, komut).
        var audit = _store.AuditEntries.ToList();
        var created = audit.Where(a => a.Action == "uzaktan-komut").ToList();
        Assert.Equal(4, created.Count);
        Assert.All(created, a => Assert.Equal("yonetici", a.UserName));
        Assert.Contains(created, a => a.Target == "PC01 / Reader01" && a.Detail.Contains("riskli işlem onaylandı", StringComparison.Ordinal));
        Assert.Single(audit, a => a.Action == "uzaktan-komut-iptal");
        var results = audit.Where(a => a.Action == "uzaktan-komut-sonuc").ToList();
        Assert.Contains(results, a => a.Detail.Contains("Başarılı", StringComparison.Ordinal) && a.Success);
        Assert.Contains(results, a => a.Detail.Contains("Zaman aşımı", StringComparison.Ordinal) && !a.Success);
    }

    [Fact]
    public async Task Revizyon96_yaris_surerken_saat_esitleme_reddedilir_riskli_islem_uyarir_turuncu_yalniz_yesil_ve_start_hazir()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (_, reader, key, raceKey) = await SetupLive96(admin, dev);
        long pc = (await Pc(admin, "PC01")).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, await State(admin, "active"));
        await BeatHealth(dev, key, Health96(), Rs(reader, true, true));

        // Yarış öncesi: saat eşitleme komutu (onaylı) açılabilir.
        var chk0 = (await Raw(admin, HttpMethod.Post, "/api/v1/remote/commands/check", Cmd(pc, "reader.sync-clock", reader))).Body;
        Assert.True(chk0.GetProperty("allowed").GetBoolean());
        Assert.Equal("active", chk0.GetProperty("raceState").GetString());

        // Resmi start → yarış sürüyor: saat eşitleme onayla da reddedilir; bağlantı kesme ayrıntılı uyarı ister.
        await ReportStarts(dev, raceKey, Starts(new { distanceUid = $"{RaceUid}/d1", start = "2026-11-01T09:00:00.000" }));
        var chk1 = (await Raw(admin, HttpMethod.Post, "/api/v1/remote/commands/check", Cmd(pc, "reader.sync-clock", reader, confirm: true))).Body;
        Assert.False(chk1.GetProperty("allowed").GetBoolean());
        Assert.Contains("sürüyor", chk1.GetProperty("blocker").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(admin, HttpMethod.Post, "/api/v1/remote/commands", Cmd(pc, "reader.sync-clock", reader, confirm: true))).Res.StatusCode);
        var chk2 = (await Raw(admin, HttpMethod.Post, "/api/v1/remote/commands/check", Cmd(pc, "reader.disconnect", reader))).Body;
        Assert.True(chk2.GetProperty("allowed").GetBoolean());
        Assert.Contains(chk2.GetProperty("warnings").EnumerateArray(), w => w.GetString()!.StartsWith("YARIŞ SÜRÜYOR", StringComparison.Ordinal));
        var made = await admin.Json(await admin.Post("/api/v1/remote/commands", Cmd(pc, "reader.disconnect", reader, confirm: true)));
        Assert.Equal("running", made.GetProperty("raceState").GetString());

        // Turuncu: reader YEŞİL + YBT.exe canlı bildiriminde START hazır (taze). Kırmızı reader turuncu olmaz.
        static string ColorOf(JsonElement pcRow) => pcRow.GetProperty("readers")[0].GetProperty("color").GetString()!;
        Assert.Equal("green", ColorOf((await admin.GetJson($"/api/v1/remote/computers/{pc}")).GetProperty("computer")));
        var snap = new
        {
            revision = 20L, crossingGapSeconds = 5, distances = new[] { new { uid = $"{RaceUid}/d1", name = "42K", minLapSeconds = 0 } },
            athletes = Array.Empty<object>(), startReady = new[] { reader.ToLowerInvariant() },
        };
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}/live", snap, raceKey)).Res.StatusCode);
        var orange = (await admin.GetJson($"/api/v1/remote/computers/{pc}")).GetProperty("computer");
        Assert.Equal("orange", ColorOf(orange));
        Assert.True(orange.GetProperty("readers")[0].GetProperty("startReady").GetBoolean());
        await BeatHealth(dev, key, Health96(), Rs(reader, true, false));
        Assert.Equal("red", ColorOf((await admin.GetJson($"/api/v1/remote/computers/{pc}")).GetProperty("computer")));
        await BeatHealth(dev, key, Health96(reader), Rs(reader, true, true));
        var paused = (await admin.GetJson($"/api/v1/remote/computers/{pc}")).GetProperty("computer").GetProperty("readers")[0];
        Assert.True(paused.GetProperty("paused").GetBoolean());
        // Bildirim eskiyince turuncu gösterilmez.
        _time.Advance(TimeSpan.FromSeconds(95));
        await BeatHealth(dev, key, Health96(), Rs(reader, true, true));
        Assert.Equal("green", ColorOf((await admin.GetJson($"/api/v1/remote/computers/{pc}")).GetProperty("computer")));
    }
}
