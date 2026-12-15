using System.Net;
using System.Text.Json;
using Ybt.Server.Admin;

namespace Server.Tests;

/// <summary>
/// Revizyon 71: merkezi yarış yönetimi (aktarım görevi DEĞİŞTİRMEZ, yalnızca etkinleştirme + atama verir; yarış sürerken kilit) ve READER RENK STANDARDI
/// (siyah / kırmızı / yeşil; güncel bildirim yoksa siyah; yalnızca kendi reader'ı). Bellek içi test sunucusu.
/// </summary>
public sealed partial class WebAdminTests
{
    private const string RaceUid = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";

    private static object RaceBody(string name = "İSTANBUL MARATONU", string uid = RaceUid) => new
    {
        name,
        date = "2026-11-01",
        organization = "Deneme",
        distances = new object[]
        {
            new
            {
                uid = $"{uid}/d1", name = "42K", meters = 42195.0,
                points = new object[]
                {
                    new { uid = $"{uid}/p1", name = "Finish 1", role = "finish", meters = 42195.0 },
                    new { uid = $"{uid}/p2", name = "10K KONTROL NOKTASI", role = "checkpoint", meters = 10000.0 },
                },
            },
            new
            {
                uid = $"{uid}/d2", name = "15K", meters = 15000.0,
                points = new object[]
                {
                    new { uid = $"{uid}/p1", name = "Finish 1", role = "finish", meters = 15000.0 },
                    new { uid = $"{uid}/p2", name = "10K KONTROL NOKTASI", role = "checkpoint", meters = 10000.0 },
                },
            },
        },
    };

    private static async Task<string> NewKey(Browser admin, bool races) =>
        (await admin.Json(await admin.Post("/api/v1/api-keys", new { name = races ? "yaris" : "okuma", allowRaces = races }))).GetProperty("secret").GetString()!;

    /// <summary>PC01'i eşleştirir, Reader01'i atar: (bilgisayar Id, reader kimliği, cihaz anahtarı).</summary>
    private static async Task<(long Pc, string ReaderUid, string Key)> PairWithReader(Browser admin, Browser dev)
    {
        long pc = (await Pc(admin, "PC01")).GetProperty("id").GetInt64();
        var r = (await admin.GetJson("/api/v1/readers")).EnumerateArray().First(x => x.GetProperty("name").GetString() == "Reader01");
        Assert.Equal(HttpStatusCode.OK, (await PutReader(admin, r, pc, "10.0.0.9")).Res.StatusCode);
        string code = (await admin.Json(await admin.Post($"/api/v1/computers/{pc}/pairing-code"))).GetProperty("code").GetString()!;
        var paired = await dev.Json(await dev.Post("/api/v1/device/pair", new { code, agentId = AgentA, machineName = "SPOR-COM1", agentVersion = "0", localIps = Array.Empty<string>(), osVersion = "" }));
        return (pc, r.GetProperty("deviceUid").GetString()!, paired.GetProperty("deviceKey").GetString()!);
    }

    private static Task<(HttpResponseMessage Res, JsonElement Body)> PutReader(Browser admin, JsonElement r, long pc, string ip) =>
        Raw(admin, HttpMethod.Put, $"/api/v1/readers/{r.GetProperty("id").GetInt64()}", new
        {
            name = r.GetProperty("name").GetString(), ip, tcpPort = 10000, computerId = pc, connectionMethod = "field_computer", description = "",
            rowVersion = r.GetProperty("rowVersion").GetInt32(),
        });

    private static async Task<JsonElement> Beat(Browser dev, string key, params object[] readers) =>
        await dev.Json(await dev.Send(HttpMethod.Post, "/api/v1/device/heartbeat",
            new { agentId = AgentA, machineName = "SPOR-COM1", agentVersion = "0", localIps = Array.Empty<string>(), osVersion = "", readers }, bearer: key));

    private static object Rs(string uid, bool connected, bool verified) =>
        new { deviceUid = uid, connected, clockVerified = verified, offsetMs = 1.0, driftMs = 2.0, uncertaintyMs = 8.0, detail = "deneme" };

    private static async Task<JsonElement> CentralRaceOf(Browser admin, string uid = RaceUid) =>
        (await admin.GetJson("/api/v1/races")).EnumerateArray().Single(r => r.GetProperty("raceUid").GetString() == uid);

    private static async Task<HttpStatusCode> State(Browser admin, string state, string uid = RaceUid)
    {
        var r = await CentralRaceOf(admin, uid);
        return (await Raw(admin, HttpMethod.Post, $"/api/v1/races/{r.GetProperty("id").GetInt64()}/state", new { state, rowVersion = r.GetProperty("rowVersion").GetInt32() })).Res.StatusCode;
    }

    private static async Task<JsonElement> ReaderRow(Browser admin, string name) =>
        (await admin.GetJson("/api/v1/readers")).EnumerateArray().First(x => x.GetProperty("name").GetString() == name);

    private static async Task<string?> Color(Browser admin, string reader = "Reader01") => (await ReaderRow(admin, reader)).GetProperty("status").GetProperty("color").GetString();

    [Fact]
    public async Task Revizyon71_aktarilan_yaris_gorevi_degistirmez_yalnizca_etkin_ve_atanan()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (pc, _, key) = await PairWithReader(admin, dev);
        string raceKey = await NewKey(admin, true), readKey = await NewKey(admin, false);

        // Okuma anahtarı ve oturum yarış aktaramaz; etkinleştirme anahtarla yapılamaz.
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody(), readKey)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(admin, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody())).Res.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody(), raceKey)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Get, "/api/v1/inventory/snapshot", bearer: raceKey)).Res.StatusCode);   // okuma yetkisi de var

        var race = await CentralRaceOf(admin);
        long id = race.GetProperty("id").GetInt64();
        Assert.Equal("stored", race.GetProperty("state").GetString());
        Assert.Equal(2, race.GetProperty("points").GetArrayLength());   // ortak noktalar tek kayıt
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Post, $"/api/v1/races/{id}/state", new { state = "active", rowVersion = 1 }, raceKey)).Res.StatusCode);

        await admin.Json(await admin.Post($"/api/v1/races/{id}/assignments", new { pointUid = $"{RaceUid}/p2", computerId = pc }));
        // Atama var ama yarış etkin değil → görev yok.
        var hb = await Beat(dev, key);
        Assert.Equal("none", hb.GetProperty("raceState").GetString());
        Assert.Equal(JsonValueKind.Null, hb.GetProperty("task").ValueKind);
        Assert.Equal(30, hb.GetProperty("clockCheckSeconds").GetInt32());

        Assert.Equal(HttpStatusCode.OK, await State(admin, "active"));
        hb = await Beat(dev, key);
        Assert.Equal("active", hb.GetProperty("raceState").GetString());
        var task = hb.GetProperty("task");
        Assert.Equal("İSTANBUL MARATONU", task.GetProperty("raceName").GetString());
        Assert.Equal(["42K", "15K"], task.GetProperty("distances").EnumerateArray().Select(x => x.GetString()!));
        Assert.Equal(["10K KONTROL NOKTASI"], task.GetProperty("points").EnumerateArray().Select(x => x.GetString()!));

        // Başka yarış aktarmak görevi değiştirmez; etkin yarışın yeniden aktarımı reddedilir.
        const string other = "9b2504e0-4f89-41d3-9a0c-0305e82c3302";
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{other}", RaceBody("BAŞKA YARIŞ", other), raceKey)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody("DEĞİŞTİ"), raceKey)).Res.StatusCode);
        Assert.Equal("İSTANBUL MARATONU", (await Beat(dev, key)).GetProperty("task").GetProperty("raceName").GetString());

        // Aynı bilgisayar ikinci etkin yarışta olamaz; görevli bilgisayar silinemez.
        long id2 = (await CentralRaceOf(admin, other)).GetProperty("id").GetInt64();
        await admin.Json(await admin.Post($"/api/v1/races/{id2}/assignments", new { pointUid = $"{other}/p1", computerId = pc }));
        Assert.Equal(HttpStatusCode.BadRequest, await State(admin, "active", other));
        Assert.Equal(HttpStatusCode.BadRequest, await State(admin, "running", other));   // etkin değilken başlatılamaz
        Assert.Equal("İSTANBUL MARATONU", (await Beat(dev, key)).GetProperty("task").GetProperty("raceName").GetString());
    }

    [Fact]
    public async Task Revizyon71_yaris_surerken_gorev_reader_ve_aktarim_kilitli()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (pc, _, key) = await PairWithReader(admin, dev);
        string raceKey = await NewKey(admin, true);
        await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody(), raceKey);
        long id = (await CentralRaceOf(admin)).GetProperty("id").GetInt64();
        var assignment = await admin.Json(await admin.Post($"/api/v1/races/{id}/assignments", new { pointUid = $"{RaceUid}/p1", computerId = pc }));

        // Etkin olmayan yarışta start bildirimi etkisizdir.
        Assert.False((await Raw(dev, HttpMethod.Post, $"/api/v1/races/{RaceUid}/started", new { }, raceKey)).Body.GetProperty("changed").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, await State(admin, "active"));
        Assert.True((await Raw(dev, HttpMethod.Post, $"/api/v1/races/{RaceUid}/started", new { }, raceKey)).Body.GetProperty("changed").GetBoolean());
        Assert.Equal("running", (await Beat(dev, key)).GetProperty("raceState").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(admin, HttpMethod.Delete, $"/api/v1/races/{id}/assignments/{assignment.GetProperty("id").GetInt64()}")).Res.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(admin, HttpMethod.Post, $"/api/v1/races/{id}/assignments", new { pointUid = $"{RaceUid}/p2", computerId = pc })).Res.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, await State(admin, "stored"));
        Assert.Equal(HttpStatusCode.Conflict, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody(), raceKey)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutReader(admin, await ReaderRow(admin, "Reader01"), pc, "10.0.0.10")).Res.StatusCode);

        Assert.Equal(HttpStatusCode.OK, await State(admin, "finished"));
        Assert.Equal("none", (await Beat(dev, key)).GetProperty("raceState").GetString());
    }

    [Fact]
    public async Task Revizyon71_reader_rengi_siyah_kirmizi_yesil_ve_eski_bilgi_siyah()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (_, uid, key) = await PairWithReader(admin, dev);
        Assert.Equal("black", await Color(admin));
        await Beat(dev, key, Rs(uid, false, true));          // bağlı değilken "saat doğru" iddiası renk vermez
        Assert.Equal("black", await Color(admin));
        await Beat(dev, key, Rs(uid, true, false));
        Assert.Equal("red", await Color(admin));
        await Beat(dev, key, Rs(uid, true, true));
        Assert.Equal("green", await Color(admin));

        // Aynı renk bütün görünümlerde (Reader'lar, Bilgisayarlar, Dashboard, YBT.exe durum ucu).
        var dashboard = await admin.GetJson("/api/v1/dashboard");
        Assert.Equal(1, dashboard.GetProperty("connectedReaders").GetInt32());
        string? pcView = (await Pc(admin, "PC01")).GetProperty("readers").EnumerateArray().Single().GetProperty("status").GetProperty("color").GetString();
        string? dash = dashboard.GetProperty("readerStatus").EnumerateArray().Single().GetProperty("status").GetProperty("color").GetString();
        string? ybt = (await Raw(dev, HttpMethod.Get, "/api/v1/inventory/status", bearer: await NewKey(admin, false))).Body.GetProperty("readers").EnumerateArray()
            .First(x => x.GetProperty("deviceUid").GetString() == uid).GetProperty("status").GetProperty("color").GetString();
        Assert.Equal(("green", "green", "green"), (pcView, dash, ybt));

        // Heartbeat kesildi: eski yeşil GÖSTERİLMEZ.
        _time.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal("black", await Color(admin));
        await Beat(dev, key, Rs(uid, true, true));
        Assert.Equal("green", await Color(admin));
        await Beat(dev, key, Rs(uid, true, false));          // saat kaydı
        Assert.Equal("red", await Color(admin));
        await Beat(dev, key, Rs(uid, false, false));         // bağlantı koptu
        Assert.Equal("black", await Color(admin));
    }

    [Fact]
    public async Task Revizyon71_bilgisayar_yalnizca_kendi_readerini_bildirir_ana_makine_agent_bildirimini_ezmez()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (_, uid, key) = await PairWithReader(admin, dev);
        string r2 = (await ReaderRow(admin, "Reader02")).GetProperty("deviceUid").GetString()!;
        await Beat(dev, key, Rs(r2, true, true));
        Assert.Equal("black", await Color(admin, "Reader02"));       // başkasının reader'ı yok sayılır

        await Beat(dev, key, Rs(uid, true, false));
        string raceKey = await NewKey(admin, true), readKey = await NewKey(admin, false);
        var saved = await Raw(dev, HttpMethod.Post, "/api/v1/readers/status", new { readers = new[] { Rs(uid, true, true), Rs(r2, true, true) } }, raceKey);
        Assert.Equal(1, saved.Body.GetProperty("saved").GetInt32());
        Assert.Equal("red", await Color(admin));                     // Agent'ın güncel bildirimi korunur
        Assert.Equal("green", await Color(admin, "Reader02"));       // ana makineye doğrudan bağlı reader
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Post, "/api/v1/readers/status", new { readers = Array.Empty<object>() }, readKey)).Res.StatusCode);
        // Saha cihazının anahtarı yönetim işlemi yapamaz.
        Assert.NotEqual(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Put, "/api/v1/settings/clock", new { checkSeconds = 30, toleranceMs = 500 }, key)).Res.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Get, "/api/v1/races", bearer: key)).Res.StatusCode);
    }

    [Fact]
    public async Task Revizyon71_gecersiz_yaris_ve_saat_ayari_reddedilir()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        string raceKey = await NewKey(admin, true);
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(dev, HttpMethod.Put, "/api/v1/races/kimlik-degil", RaceBody(), raceKey)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody(uid: "baska"), raceKey)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(admin, HttpMethod.Put, "/api/v1/settings/clock", new { checkSeconds = 1, toleranceMs = 500 })).Res.StatusCode);
        await admin.Json(await admin.Send(HttpMethod.Put, "/api/v1/settings/clock", new { checkSeconds = 45, toleranceMs = 300 }));
        Assert.Equal(45, (await admin.GetJson("/api/v1/settings/clock")).GetProperty("checkSeconds").GetInt32());
    }

    [Fact]
    public void Revizyon71_web_admin_reader_renkleri_yalnizca_uc()
    {
        string js = File.ReadAllText(Path.Combine(ServerDir, "wwwroot", "app.js")), css = File.ReadAllText(Path.Combine(ServerDir, "wwwroot", "app.css"));
        Assert.Contains("readerLight", js);
        Assert.DoesNotContain("stateBadge", js);
        Assert.DoesNotContain("clockSync", js);   // reader durumu başka rozetle gösterilmez
        var classes = System.Text.RegularExpressions.Regex.Matches(css, @"\.reader-light\.(\w+)").Select(m => m.Groups[1].Value).Distinct().Order();
        // Revizyon 97 (kullanıcı kuralı, Revizyon 96 talebi): turuncu = START vermeye hazır (yalnızca yeşil reader'da).
        Assert.Equal(["green", "orange", "red"], classes);
    }
}
