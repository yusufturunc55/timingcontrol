using System.Net;
using System.Text.Json;

namespace Server.Tests;

/// <summary>Revizyon 73: yarışı gönder + saha görevlerini yayımla. Bellek içi test sunucusu (gerçek PostgreSQL: Docker testi).</summary>
public sealed partial class WebAdminTests
{
    private sealed record Plan73(string Point, string Computer, string[] Readers);

    private static object Publish73(Plan73[] plan, string name = "Maraton", string date = "2026-12-20", string uid = RaceUid, bool started = false, bool check = false, double tp = 5000) => new
    {
        name, date, organization = "", officialStart = started, checkOnly = check,
        distances = new object[]
        {
            new { uid = $"{uid}/d1", name = "Maraton", meters = 42195.0, sharedStartFinish = true, officialStart = started ? "2026-12-20T09:00:00.000" : null, points = new object[]
            {
                new { uid = $"{uid}/p1", name = "Start / Finish", role = "start", meters = 0.0 }, new { uid = $"{uid}/p2", name = "5K", role = "checkpoint", meters = tp },
                new { uid = $"{uid}/p1", name = "Start / Finish", role = "finish", meters = 42195.0 },
            } },
            new { uid = $"{uid}/d2", name = "15K", meters = 15000.0, points = new object[]
            {
                new { uid = $"{uid}/p2", name = "5K", role = "checkpoint", meters = tp }, new { uid = $"{uid}/p3", name = "10K", role = "checkpoint", meters = 10000.0 },
                new { uid = $"{uid}/p1", name = "Start / Finish", role = "finish", meters = 15000.0 },
            } },
        },
        assignments = plan.Select(p => new { pointUid = $"{uid}/{p.Point}", computerUid = p.Computer, computerName = "PC", readers = p.Readers.Select(r => new { uid = r, name = "R" }) }),
    };

    private static async Task<string> PublishKey(Browser admin) =>
        (await admin.Json(await admin.Post("/api/v1/api-keys", new { name = "gonder", publishOnly = true }))).GetProperty("secret").GetString()!;

    private static Task<(HttpResponseMessage Res, JsonElement Body)> Send73(Browser b, string? key, object body, string uid = RaceUid) =>
        Raw(b, HttpMethod.Post, $"/api/v1/races/{uid}/publish", body, key);

    private static async Task<JsonElement> Status73(Browser dev, string key, string uid = RaceUid) => (await Raw(dev, HttpMethod.Get, $"/api/v1/races/{uid}/status", bearer: key)).Body;

    private static async Task<JsonElement> Ack73(Browser dev, string key, string race, int revision) =>
        await dev.Json(await dev.Send(HttpMethod.Post, "/api/v1/device/heartbeat",
            new { agentId = AgentA, machineName = "SPOR-COM1", agentVersion = "0", localIps = Array.Empty<string>(), osVersion = "", taskAck = new { raceUid = race, revision } }, bearer: key));

    private static async Task<(string Uid, string Reader)> PcReader(Browser admin, string pc, string reader)
    {
        var p = await Pc(admin, pc);
        var r = (await admin.GetJson("/api/v1/readers")).EnumerateArray().First(x => x.GetProperty("name").GetString() == reader);
        Assert.Equal(HttpStatusCode.OK, (await PutReader(admin, r, p.GetProperty("id").GetInt64(), "10.0.0.8")).Res.StatusCode);
        return (p.GetProperty("deviceUid").GetString()!, r.GetProperty("deviceUid").GetString()!);
    }

    [Fact]
    public async Task Revizyon73_tek_gonderim_gorevi_dagitir_alindi_onayi_ayri_ve_tekrar_mukerrer_uretmez()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (_, reader, device) = await PairWithReader(admin, dev);
        string pc = (await Pc(admin, "PC01")).GetProperty("deviceUid").GetString()!;
        var (pc2, reader2) = await PcReader(admin, "PC02", "Reader02");
        string key = await PublishKey(admin);
        Plan73[] plan = [new("p2", pc, [reader]), new("p3", pc2, [reader2]), new("p1", "", [])];

        // Ön kontrol hiçbir şey yazmaz.
        var check = await Send73(dev, key, Publish73(plan, check: true));
        Assert.Equal(HttpStatusCode.OK, check.Res.StatusCode);
        Assert.Empty(check.Body.GetProperty("problems").EnumerateArray());
        Assert.Empty((await admin.GetJson("/api/v1/races")).EnumerateArray());

        _time.Advance(TimeSpan.FromSeconds(1));   // görev, cihazın son bağlantısından SONRA yayımlanıyor
        var r = await Send73(dev, key, Publish73(plan));
        Assert.Equal(HttpStatusCode.OK, r.Res.StatusCode);
        Assert.Equal(1, r.Body.GetProperty("revision").GetInt32());
        var race = await CentralRaceOf(admin);
        Assert.Equal("active", race.GetProperty("state").GetString());   // yayımlandı ama RESMİ START verilmedi
        Assert.Equal(JsonValueKind.Null, race.GetProperty("startedUtc").ValueKind);

        // Sunucuya ulaştı ≠ saha bilgisayarı aldı.
        var st = await Status73(dev, key);
        Assert.Equal(2, st.GetProperty("computers").GetArrayLength());
        Assert.All(st.GetProperty("computers").EnumerateArray(), c => Assert.Equal("waiting", c.GetProperty("task").GetString()));
        Assert.Equal("unpaired", st.GetProperty("computers").EnumerateArray().Single(c => c.GetProperty("computerUid").GetString() == pc2).GetProperty("connection").GetString());

        var task = (await Beat(dev, device)).GetProperty("task");
        Assert.Equal(["5K"], task.GetProperty("points").EnumerateArray().Select(x => x.GetString()!));   // yalnızca KENDİ görevi
        Assert.Equal(["Maraton", "15K"], task.GetProperty("distances").EnumerateArray().Select(x => x.GetString()!));
        Assert.Equal(1, task.GetProperty("revision").GetInt32());
        Assert.Equal(reader, task.GetProperty("readerPoints")[0].GetProperty("readerUid").GetString());
        string TaskOf(JsonElement s, string uid) => s.GetProperty("computers").EnumerateArray().Single(c => c.GetProperty("computerUid").GetString() == uid).GetProperty("task").GetString()!;
        Assert.Equal("sent", TaskOf(await Status73(dev, key), pc));
        await Ack73(dev, device, RaceUid, 1);
        Assert.Equal("received", TaskOf(await Status73(dev, key), pc));
        Assert.Equal("waiting", TaskOf(await Status73(dev, key), pc2));

        // Aynı içerik: revizyon artmaz, kayıt çoğalmaz, alındı durumu korunur.
        for (int i = 0; i < 3; i++)
        {
            var again = await Send73(dev, key, Publish73(plan));
            Assert.False(again.Body.GetProperty("changed").GetBoolean());
            Assert.Equal(1, again.Body.GetProperty("revision").GetInt32());
        }
        Assert.Single((await admin.GetJson("/api/v1/races")).EnumerateArray());
        Assert.Equal("received", TaskOf(await Status73(dev, key), pc));

        // Değişiklik: aynı kayıt, yeni revizyon; eski onay yeni revizyonu "alındı" göstermez.
        _time.Advance(TimeSpan.FromSeconds(2));
        var upd = await Send73(dev, key, Publish73(plan, name: "Maraton 2", tp: 5100));
        Assert.Equal(2, upd.Body.GetProperty("revision").GetInt32());
        Assert.Single((await admin.GetJson("/api/v1/races")).EnumerateArray());
        Assert.NotEqual("received", TaskOf(await Status73(dev, key), pc));
        Assert.Equal(2, (await Beat(dev, device)).GetProperty("task").GetProperty("revision").GetInt32());
        await Ack73(dev, device, RaceUid, 1);   // gecikmiş eski onay
        Assert.Equal("sent", TaskOf(await Status73(dev, key), pc));
        await Ack73(dev, device, RaceUid, 99);  // uydurma revizyon
        Assert.Equal("sent", TaskOf(await Status73(dev, key), pc));
        await Ack73(dev, device, RaceUid, 2);
        Assert.Equal("received", TaskOf(await Status73(dev, key), pc));

        // Bilgisayar görevden çıkarıldı → görevi kalkar.
        await Send73(dev, key, Publish73([new("p3", pc2, [reader2])]));
        Assert.Equal("none", (await Beat(dev, device)).GetProperty("raceState").GetString());
    }

    [Fact]
    public async Task Revizyon73_yetki_ayri_ve_en_az()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (_, reader, device) = await PairWithReader(admin, dev);
        string pc = (await Pc(admin, "PC01")).GetProperty("deviceUid").GetString()!;
        Plan73[] plan = [new("p2", pc, [reader])];
        string read = await NewKey(admin, false), upload = await NewKey(admin, true), publish = await PublishKey(admin);

        foreach (string? k in new[] { read, upload, device }) Assert.Equal(HttpStatusCode.Forbidden, (await Send73(dev, k, Publish73(plan))).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send73(admin, null, Publish73(plan))).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send73(dev, "ybt_yanlis", Publish73(plan))).Res.StatusCode);
        Assert.Empty((await admin.GetJson("/api/v1/races")).EnumerateArray());

        // Gönderme anahtarı: envanter okuyamaz, yarış durumunu yönetemez, atama yapamaz, Web Admin'e giremez.
        Assert.Equal(HttpStatusCode.OK, (await Send73(dev, publish, Publish73(plan))).Res.StatusCode);
        long id = (await CentralRaceOf(admin)).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Get, "/api/v1/inventory/snapshot", bearer: publish)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Get, "/api/v1/computers", bearer: publish)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Post, $"/api/v1/races/{id}/state", new { state = "stored", rowVersion = 1 }, publish)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Post, $"/api/v1/races/{id}/assignments", new { pointUid = $"{RaceUid}/p1", computerId = 1 }, publish)).Res.StatusCode);
        // Cihaz anahtarı başka bilgisayarın görevini / dağıtım durumunu göremez; yalnız okuma anahtarı da yarış durumunu göremez.
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Get, $"/api/v1/races/{RaceUid}/status", bearer: device)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Get, $"/api/v1/races/{RaceUid}/status", bearer: read)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Get, "/api/v1/races", bearer: device)).Res.StatusCode);
    }

    [Fact]
    public async Task Revizyon73_on_kontrol_hangi_nokta_ve_cihaz_oldugunu_bildirir()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (pc1, r1) = await PcReader(admin, "PC01", "Reader01");
        var (pc2, _) = await PcReader(admin, "PC02", "Reader02");
        string key = await PublishKey(admin);
        async Task<string> Problem(params Plan73[] plan)
        {
            var r = await Send73(dev, key, Publish73(plan));
            Assert.Equal(HttpStatusCode.Conflict, r.Res.StatusCode);
            var p = r.Body.GetProperty("problems").EnumerateArray().First();
            return p.GetProperty("where").GetString() + " | " + p.GetProperty("text").GetString();
        }
        string text = await Problem(new Plan73("p2", Guid.NewGuid().ToString(), []));
        Assert.Contains("Maraton, 15K / 5K", text, StringComparison.Ordinal);
        Assert.Contains("merkezi envanterde yok", text, StringComparison.Ordinal);
        Assert.Contains("\"PC01\" bilgisayarına bağlı", await Problem(new Plan73("p2", pc2, [r1])), StringComparison.Ordinal);
        Assert.Contains("reader seçilmemiş", await Problem(new Plan73("p2", pc1, [])), StringComparison.Ordinal);
        Assert.Contains("merkezi envanterde yok", await Problem(new Plan73("p2", pc1, [Guid.NewGuid().ToString()])), StringComparison.Ordinal);
        Assert.Contains("birden çok kontrol noktasına", await Problem(new Plan73("p2", pc1, [r1]), new Plan73("p3", pc1, [r1])), StringComparison.Ordinal);
        Assert.Empty((await admin.GetJson("/api/v1/races")).EnumerateArray());   // sorunlu gönderim hiçbir şey yazmaz

        var x = await Pc(admin, "PC01");
        Assert.Equal(HttpStatusCode.OK, (await Raw(admin, HttpMethod.Post, $"/api/v1/computers/{x.GetProperty("id").GetInt64()}/enabled", new { enabled = false, rowVersion = x.GetProperty("rowVersion").GetInt32() })).Res.StatusCode);
        Assert.Contains("devre dışı", await Problem(new Plan73("p2", pc1, [r1])), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Revizyon73_baska_etkin_yaris_ve_suren_yarista_gorev_degisikligi_engellenir()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (pc1, r1) = await PcReader(admin, "PC01", "Reader01");
        var (pc2, r2) = await PcReader(admin, "PC02", "Reader02");
        string key = await PublishKey(admin);
        Plan73[] plan = [new("p2", pc1, [r1])];
        Assert.Equal(HttpStatusCode.OK, (await Send73(dev, key, Publish73(plan))).Res.StatusCode);

        // Aynı adlı, başka tarihli ikinci yarış: karışmaz, etkin yarış değişmez.
        const string other = "9b2504e0-4f89-41d3-9a0c-0305e82c3302";
        var conflict = await Send73(dev, key, Publish73([new("p2", pc2, [r2])], date: "2027-12-20", uid: other), other);
        Assert.Equal(HttpStatusCode.Conflict, conflict.Res.StatusCode);
        Assert.Contains("çakışma", conflict.Body.GetProperty("error").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("active", (await CentralRaceOf(admin)).GetProperty("state").GetString());
        Assert.Single((await admin.GetJson("/api/v1/races")).EnumerateArray());

        // Resmi start bildirimi → sürüyor; yapılandırma revizyonu ARTMAZ.
        var started = await Send73(dev, key, Publish73(plan, started: true));
        Assert.Equal(1, started.Body.GetProperty("revision").GetInt32());
        Assert.Equal("running", (await CentralRaceOf(admin)).GetProperty("state").GetString());
        // Sürerken: görev / reader değişikliği reddedilir; ad gibi güvenli bilgi güncellenir.
        Assert.Equal(HttpStatusCode.Conflict, (await Send73(dev, key, Publish73([new("p3", pc1, [r1])], started: true))).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send73(dev, key, Publish73([new("p2", pc1, [r1]), new("p3", pc2, [r2])], started: true))).Res.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send73(dev, key, Publish73(plan, name: "Yeni Ad", started: false))).Res.StatusCode);
        Assert.Equal("running", (await CentralRaceOf(admin)).GetProperty("state").GetString());   // start bildirimi geri alınmaz

        Assert.Equal(HttpStatusCode.OK, await State(admin, "finished"));
        Assert.Equal(HttpStatusCode.Conflict, (await Send73(dev, key, Publish73(plan))).Res.StatusCode);
        Assert.False((await Status73(dev, key)).GetProperty("published").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await Send73(dev, key, Publish73([new("p2", pc2, [r2])], date: "2027-12-20", uid: other), other)).Res.StatusCode);
        Assert.Equal(2, (await admin.GetJson("/api/v1/races")).GetArrayLength());
    }
}
