using System.Net;
using System.Text.Json;
using Ybt.Server.Database;

namespace Server.Tests;

/// <summary>
/// Revizyon 103: saha GEÇEN SPORCU sayacının verisi — yayımlamada chip listesi, görevde mesafe tanımları (Min Lap, ortak halı, resmi start, nokta
/// rolleri), cihaza yalnızca kendi mesafelerinin listesi, Agent'ın yerel sayımının Canlı Veriler'de gösterimi (bellek içi sunucu).
/// </summary>
public sealed partial class WebAdminTests
{
    private static object Publish103(string pc, string reader, object? chipMap, int minLap = 600) => new
    {
        name = "Maraton", date = "2026-12-20", organization = "", officialStart = false, checkOnly = false,
        distances = new object[]
        {
            new { uid = $"{RaceUid}/d1", name = "Maraton", meters = 42195.0, sharedStartFinish = true, minLapSeconds = minLap, points = new object[]
            {
                new { uid = $"{RaceUid}/p1", name = "Start / Finish", role = "start", meters = 0.0 }, new { uid = $"{RaceUid}/p2", name = "5K", role = "checkpoint", meters = 5000.0 },
                new { uid = $"{RaceUid}/p1", name = "Start / Finish", role = "finish", meters = 42195.0 },
            } },
            new { uid = $"{RaceUid}/d2", name = "15K", meters = 15000.0, points = new object[]
            {
                new { uid = $"{RaceUid}/p2", name = "5K", role = "checkpoint", meters = 5000.0 }, new { uid = $"{RaceUid}/p1", name = "Start / Finish", role = "finish", meters = 15000.0 },
            } },
            new { uid = $"{RaceUid}/d3", name = "5K", meters = 5000.0, points = new object[]
            {
                new { uid = $"{RaceUid}/p1", name = "Start / Finish", role = "start", meters = 0.0 }, new { uid = $"{RaceUid}/p1", name = "Start / Finish", role = "finish", meters = 5000.0 },
            } },
        },
        assignments = new object[]
        {
            new { pointUid = $"{RaceUid}/p2", computerUid = pc, computerName = "PC", readers = new[] { new { uid = reader, name = "R" } } },
            new { pointUid = $"{RaceUid}/p1", computerUid = "", computerName = "Ana", readers = Array.Empty<object>() },
        },
        chipMap,
    };

    private static object Chip103(string key, string distance, string? group, params string[] chips) => new { key, distanceUid = $"{RaceUid}/{distance}", group, chips };

    [Fact]
    public async Task Revizyon103_yayimlama_chip_listesini_saklar_cihaz_yalnizca_kendi_mesafelerini_alir_gorevde_mesafe_tanimlari()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (pc, reader, device) = await PairWithReader(admin, dev);
        string pcUid = (await Pc(admin, "PC01")).GetProperty("deviceUid").GetString()!;
        string key = await PublishKey(admin);
        object[] map =
        [
            Chip103("11", "d1", null, "058003700001", "058003700002"),   // iki chip'li sporcu
            Chip103("12", "d2", "Dalga A", "058003700003"),
            Chip103("13", "d3", null, "058003700004"),                   // bu bilgisayarın noktasından geçmeyen mesafe
            Chip103("14", "", null, "058003700005"),                     // mesafesiz → listeye girmez
            Chip103("15", "d1", null, "058003700006"), Chip103("16", "d2", null, "058003700006"),   // aynı chip iki sporcuda → belirsiz, yazılmaz
        ];

        // Eski Agent / eski YBT: chip listesi yokken görevde özet null.
        var r0 = await Send73(dev, key, Publish103(pcUid, reader, null));
        Assert.Equal(HttpStatusCode.OK, r0.Res.StatusCode);
        var t0 = (await Beat(dev, device)).GetProperty("task");
        Assert.Equal(JsonValueKind.Null, t0.GetProperty("chipMapHash").ValueKind);

        var r1 = await Send73(dev, key, Publish103(pcUid, reader, map));
        Assert.Equal(HttpStatusCode.OK, r1.Res.StatusCode);
        Assert.False(r1.Body.GetProperty("changed").GetBoolean());   // chip listesi yapılandırma revizyonunu artırmaz (saha görevi yeniden dağıtılmaz)
        var task = (await Beat(dev, device)).GetProperty("task");
        string hash = task.GetProperty("chipMapHash").GetString()!;
        Assert.Equal(64, hash.Length);
        var defs = task.GetProperty("distanceDefs").EnumerateArray().ToList();
        Assert.Equal([$"{RaceUid}/d1", $"{RaceUid}/d2"], defs.Select(d => d.GetProperty("uid").GetString()));   // 5K bu bilgisayardan geçmiyor
        var d1 = defs[0];
        Assert.Equal(600, d1.GetProperty("minLapSeconds").GetInt32());
        Assert.True(d1.GetProperty("sharedStartFinish").GetBoolean());
        Assert.Equal(1, d1.GetProperty("attempt").GetInt32());
        Assert.Equal(JsonValueKind.Null, d1.GetProperty("officialStart").ValueKind);
        var p = Assert.Single(d1.GetProperty("points").EnumerateArray());   // yalnızca bu bilgisayarın noktası
        Assert.Equal(($"{RaceUid}/p2", "checkpoint", "5K"), (p.GetProperty("uid").GetString(), p.GetProperty("role").GetString(), p.GetProperty("name").GetString()));

        // Cihaz: yalnızca kendi mesafelerinin sporcuları; ad / göğüs no / iletişim alanı YOK.
        var (res, chipMap) = await Raw(dev, HttpMethod.Get, "/api/v1/device/chip-map", bearer: device);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(hash, chipMap.GetProperty("hash").GetString());
        Assert.Equal(RaceUid, chipMap.GetProperty("raceUid").GetString());
        var athletes = chipMap.GetProperty("athletes").EnumerateArray().ToList();
        Assert.Equal(["11", "12"], athletes.Select(a => a.GetProperty("key").GetString()));
        Assert.Equal(["058003700001", "058003700002"], athletes[0].GetProperty("chips").EnumerateArray().Select(c => c.GetString()));
        Assert.Equal("Dalga A", athletes[1].GetProperty("group").GetString());
        string raw = chipMap.GetRawText();
        foreach (string forbidden in new[] { "058003700004", "058003700006", "name", "bib", "phone", "email", "birth" })
            Assert.DoesNotContain(forbidden, raw, StringComparison.OrdinalIgnoreCase);
        // Oturum / yayın anahtarı cihaz uç noktasını kullanamaz.
        Assert.NotEqual(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Get, "/api/v1/device/chip-map", bearer: key)).Res.StatusCode);

        // Aynı içerik: yeniden yazılmaz (işlem kaydı çoğalmaz); değişen chip: özet değişir.
        int audits = (await admin.GetJson("/api/v1/audit?q=yaris-chip-listesi")).GetArrayLength();
        Assert.Equal(1, audits);
        await Send73(dev, key, Publish103(pcUid, reader, map));
        Assert.Equal(1, (await admin.GetJson("/api/v1/audit?q=yaris-chip-listesi")).GetArrayLength());
        await Send73(dev, key, Publish103(pcUid, reader, map.Append(Chip103("17", "d1", null, "058003700007")).ToArray()));
        Assert.NotEqual(hash, (await Beat(dev, device)).GetProperty("task").GetProperty("chipMapHash").GetString());
        // Eski YBT.exe (liste göndermez) kayıtlı listeyi SİLMEZ.
        await Send73(dev, key, Publish103(pcUid, reader, null));
        Assert.Equal(3, (await Raw(dev, HttpMethod.Get, "/api/v1/device/chip-map", bearer: device)).Body.GetProperty("athletes").GetArrayLength());

        // Geçersiz chip / Min Lap: istek reddedilir, kayıtlı liste değişmez.
        Assert.Equal(HttpStatusCode.BadRequest, (await Send73(dev, key, Publish103(pcUid, reader, new[] { Chip103("18", "d1", null, "05800370 0001") }))).Res.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send73(dev, key, Publish103(pcUid, reader, map, minLap: -5))).Res.StatusCode);
        Assert.Equal(3, (await Raw(dev, HttpMethod.Get, "/api/v1/device/chip-map", bearer: device)).Body.GetProperty("athletes").GetArrayLength());

        // Resmi start bildirimi göreve mesafe tanımında gelir (Agent başlamamış mesafeyi start gelince sayar).
        string raceKey = await NewKey(admin, true);
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Post, $"/api/v1/races/{RaceUid}/official-starts",
            new { starts = new object[] { new { distanceUid = $"{RaceUid}/d2", group = "Dalga A", start = "2026-12-20T09:20:00.000" } } }, raceKey)).Res.StatusCode);
        var d2 = (await Beat(dev, device)).GetProperty("task").GetProperty("distanceDefs")[1];
        Assert.Equal("Dalga A", d2.GetProperty("groupStarts")[0].GetProperty("name").GetString());
        Assert.Equal("2026-12-20T09:20:00.000", d2.GetProperty("groupStarts")[0].GetProperty("start").GetString());
        Assert.True(pc > 0);
    }

    [Fact]
    public async Task Revizyon103_agent_yerel_sayimi_canli_verilerde_gosterilir_baska_yaris_bildirimi_alinmaz()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (_, reader, device) = await PairWithReader(admin, dev);
        string pcUid = (await Pc(admin, "PC01")).GetProperty("deviceUid").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await Send73(dev, await PublishKey(admin), Publish103(pcUid, reader, Array.Empty<object>()))).Res.StatusCode);
        long race = (await CentralRaceOf(admin)).GetProperty("id").GetInt64();

        async Task Report(string raceUid, int? total) => await dev.Json(await dev.Send(HttpMethod.Post, "/api/v1/device/heartbeat", new
        {
            agentId = AgentA, machineName = "SPOR-COM1", agentVersion = "0", localIps = Array.Empty<string>(), osVersion = "",
            passed = new { raceUid, attempt = "Maraton:1", total, computedUtc = DateTime.UtcNow,
                items = new[] { new { distanceUid = $"{RaceUid}/d1", pointUid = $"{RaceUid}/p2", role = "checkpoint", count = total, started = true } } },
        }, bearer: device));

        JsonElement Row(JsonElement s) => s.GetProperty("computers").EnumerateArray().Single(c => c.GetProperty("name").GetString() == "PC01");
        Assert.Equal(JsonValueKind.Null, Row(await admin.GetJson($"/api/v1/live/{race}/summary")).GetProperty("passedLocal").ValueKind);
        await Report(RaceUid, 7);
        var local = Row(await admin.GetJson($"/api/v1/live/{race}/summary")).GetProperty("passedLocal");
        Assert.Equal(7, local.GetProperty("total").GetInt32());
        Assert.True(local.GetProperty("current").GetBoolean());
        // Başka yarışın bildirimi kaydedilmez (önceki değer korunur).
        await Report("11111111-2222-4333-8444-555555555555", 99);
        Assert.Equal(7, Row(await admin.GetJson($"/api/v1/live/{race}/summary")).GetProperty("passedLocal").GetProperty("total").GetInt32());
        // Sayılamayan (null) bildirim "sayılamadı" olarak gösterilir.
        await Report(RaceUid, null);
        Assert.Equal(JsonValueKind.Null, Row(await admin.GetJson($"/api/v1/live/{race}/summary")).GetProperty("passedLocal").GetProperty("total").ValueKind);
    }

    [Fact]
    public void Revizyon103_gecis_12_yalnizca_ekler_kisisel_veri_sutunu_yok()
    {
        var m = Migrations.All.Single(x => x.Version == 12);
        Assert.Contains("CREATE TABLE ybt_race_chip_maps", m.Sql, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE ybt_device_passed", m.Sql, StringComparison.Ordinal);
        string code = string.Join('\n', m.Sql.Split('\n').Where(l => !l.TrimStart().StartsWith("--", StringComparison.Ordinal)));
        foreach (string forbidden in new[] { "ALTER", "name", "phone", "email", "birth", "bib" })
            Assert.DoesNotContain(forbidden, code, StringComparison.OrdinalIgnoreCase);
        string js = File.ReadAllText(Path.Combine(RepoRoot(), "src", "YBT.Server", "wwwroot", "app.js"));
        Assert.Contains("'Geçen sporcu (yerel)'", js, StringComparison.Ordinal);
    }
}
