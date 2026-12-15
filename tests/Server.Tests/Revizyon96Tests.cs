using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;

namespace Server.Tests;

/// <summary>
/// Revizyon 96: Web Admin "Canlı Veriler" (bellek içi sunucu; gerçek PostgreSQL: Docker testi). Sayaçlar yalnızca gerçek kayıtlardan, çevrimdışı
/// bilgisayarın sayaçları güncel sayılmaz, okuma bağlantı arızası ile "sporcu geçmedi" ayrılır, ham okuma YBT'nin resmi geçişleriyle etiketlenir.
/// </summary>
public sealed partial class WebAdminTests
{
    private const string ChipA = "058003700001", ChipB = "058003700002", ChipX = "05800370FFFF";

    private object Read96(long id, string reader, string chip, string time, string raw, string point = "p2") => new
    {
        id, raceUid = RaceUid, pointUid = $"{RaceUid}/{point}", readerUid = reader, chip, readerTime = time, rawLine = raw,
        receivedUtc = _time.Now.UtcDateTime.AddSeconds(-2).ToString("O"),
    };

    private static object Athlete96(string key, string bib, string name, string chip, params object[] passes) => new
    {
        key, bib, name, distanceUid = $"{RaceUid}/d1", status = "running", officialStart = "2026-12-20T09:00:00.000", chips = new[] { chip }, passes,
    };

    private static object Pass96(string point, long gunMs, string source = "chip") => new { pointUid = $"{RaceUid}/{point}", gunMs, source };

    private static object Snapshot96(long revision, params object[] athletes) => new
    {
        revision, crossingGapSeconds = 5, distances = new[] { new { uid = $"{RaceUid}/d1", name = "42K", minLapSeconds = 0 } }, athletes,
    };

    private static async Task<JsonElement> Beat96(Browser dev, string key, object? transfer, params object[] readers) =>
        await dev.Json(await dev.Send(HttpMethod.Post, "/api/v1/device/heartbeat",
            new { agentId = AgentA, machineName = "SPOR-COM1", agentVersion = "0", localIps = Array.Empty<string>(), osVersion = "", readers, transfer }, bearer: key));

    /// <summary>Yarış merkezde + PC01 (Reader01) 10K noktasına atanmış: (yarış Id, reader kimliği, cihaz anahtarı, yarış anahtarı).</summary>
    private async Task<(long Race, string Reader, string Device, string RaceKey)> SetupLive96(Browser admin, Browser dev)
    {
        var (pc, reader, device) = await PairWithReader(admin, dev);
        string raceKey = await NewKey(admin, true);
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody(), raceKey)).Res.StatusCode);
        long id = (await CentralRaceOf(admin)).GetProperty("id").GetInt64();
        await admin.Json(await admin.Post($"/api/v1/races/{id}/assignments", new { pointUid = $"{RaceUid}/p2", computerId = pc }));
        return (id, reader, device, raceKey);
    }

    [Fact]
    public async Task Revizyon96_canli_sayaclar_gercek_kayitlardan_ham_okuma_etiketleri_cevrimdisi_son_bilinen()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (race, reader, device, raceKey) = await SetupLive96(admin, dev);

        // Henüz hiçbir kaynak yok: değer uydurulmaz.
        var s0 = await admin.GetJson($"/api/v1/live/{race}/summary");
        Assert.Equal(0, s0.GetProperty("counters").GetProperty("rawTotal").GetInt64());
        Assert.Equal(JsonValueKind.Null, s0.GetProperty("counters").GetProperty("validPasses").ValueKind);
        Assert.Equal(JsonValueKind.Null, s0.GetProperty("counters").GetProperty("unknownChips").ValueKind);
        Assert.Equal(JsonValueKind.Null, s0.GetProperty("counters").GetProperty("pending").GetProperty("value").ValueKind);
        Assert.Equal(JsonValueKind.Null, s0.GetProperty("snapshot").ValueKind);

        // Agent heartbeat'i: reader bağlı + yerel aktarım sayaçları (bu yarış).
        await Beat96(dev, device, new { raceUid = RaceUid, attempt = "", localTotal = 4, sent = 4, pending = 1, rejected = 0, message = "" }, Rs(reader, true, true));
        object[] reads =
        [
            Read96(1, reader, ChipB, "2026-12-20 08:59:00.000", "raw-b-prestart"),
            Read96(2, reader, ChipA, "2026-12-20 09:15:30.250", "raw-a-1"),
            Read96(3, reader, ChipA, "2026-12-20 09:15:32.000", "raw-a-2"),
            Read96(4, reader, ChipX, "2026-12-20 09:16:00.000", "raw-x"),
        ];
        Assert.Equal(4, (await Raw(dev, HttpMethod.Post, "/api/v1/device/reads", new { reads }, device)).Body.GetProperty("stored").GetInt32());
        // Anlık görüntü yokken: ham okuma "sporcu listesi yok", bilinmeyen chip hesaplanmaz.
        var r0 = await admin.GetJson($"/api/v1/live/{race}/reads?tab=raw");
        Assert.All(r0.GetProperty("rows").EnumerateArray(), x => Assert.Equal("nosnapshot", x.GetProperty("status").GetString()));

        // YBT canlı anlık görüntüsü (yalnızca races:write anahtarı; oturum / cihaz anahtarı gönderemez).
        object snap = Snapshot96(10, Athlete96("1", "101", "Ali Veli", ChipA, Pass96("p2", 930_250)), Athlete96("2", "102", "Ayşe Kaya", ChipB));
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(admin, HttpMethod.Put, $"/api/v1/races/{RaceUid}/live", snap)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}/live", snap, device)).Res.StatusCode);
        var put = await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}/live", snap, raceKey);
        Assert.Equal(HttpStatusCode.OK, put.Res.StatusCode);
        Assert.True(put.Body.GetProperty("accepted").GetBoolean());
        // Eski revizyon yeniyi ezmez.
        Assert.False((await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}/live", Snapshot96(9), raceKey)).Body.GetProperty("accepted").GetBoolean());
        // Başka yarışın noktasına geçiş / tanımsız kaynak reddedilir.
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}/live",
            Snapshot96(11, Athlete96("1", "101", "Ali Veli", ChipA, new { pointUid = "baska/p2", gunMs = 1, source = "chip" })), raceKey)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}/live",
            Snapshot96(11, Athlete96("1", "101", "Ali Veli", ChipA, Pass96("p2", 1, "estimated"))), raceKey)).Res.StatusCode);

        var s1 = await admin.GetJson($"/api/v1/live/{race}/summary");
        var c1 = s1.GetProperty("counters");
        Assert.Equal(4, c1.GetProperty("rawTotal").GetInt64());
        Assert.Equal(1, c1.GetProperty("validPasses").GetInt64());
        Assert.Equal(1, c1.GetProperty("unknownChips").GetInt64());
        Assert.Equal(1, c1.GetProperty("pending").GetProperty("value").GetInt64());
        Assert.Equal(4, c1.GetProperty("lastMinute").GetInt64());
        Assert.Equal(1, c1.GetProperty("computers").GetProperty("online").GetInt32());
        Assert.Equal(1, c1.GetProperty("readers").GetProperty("connected").GetInt32());

        // Ham okumalar: en yeni önce, YBT'nin resmi geçişleriyle etiketli.
        var raw = (await admin.GetJson($"/api/v1/live/{race}/reads?tab=raw")).GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(["unknown", "repeat", "valid", "prestart"], raw.Select(x => x.GetProperty("status").GetString()));
        var valid = raw[2];
        Assert.Equal("101", valid.GetProperty("bib").GetString());
        Assert.Equal("Ali Veli", valid.GetProperty("name").GetString());
        Assert.Equal("0:15:30.250", valid.GetProperty("degree").GetString());
        Assert.Equal("PC01", valid.GetProperty("computer").GetString());
        Assert.Equal("Reader01", valid.GetProperty("reader").GetString());
        Assert.Equal("10K KONTROL NOKTASI", valid.GetProperty("point").GetString());
        Assert.Equal("2026-12-20 09:15:30.250", valid.GetProperty("readerTime").GetString());   // reader zamanı değiştirilmeden
        Assert.Equal("-0:01:00.000", raw[3].GetProperty("degree").GetString());

        // Süzgeçler.
        Assert.Single((await admin.GetJson($"/api/v1/live/{race}/reads?tab=raw&status=valid")).GetProperty("rows").EnumerateArray());
        Assert.Single((await admin.GetJson($"/api/v1/live/{race}/reads?tab=raw&status=unknown")).GetProperty("rows").EnumerateArray());
        Assert.Equal(2, (await admin.GetJson($"/api/v1/live/{race}/reads?tab=raw&status=notcounted")).GetProperty("rows").GetArrayLength());
        Assert.Equal(2, (await admin.GetJson($"/api/v1/live/{race}/reads?tab=raw&bib=101")).GetProperty("rows").GetArrayLength());
        Assert.Equal(2, (await admin.GetJson($"/api/v1/live/{race}/reads?tab=raw&name=ali")).GetProperty("rows").GetArrayLength());
        Assert.Empty((await admin.GetJson($"/api/v1/live/{race}/reads?tab=raw&name=yok")).GetProperty("rows").EnumerateArray());
        Assert.Single((await admin.GetJson($"/api/v1/live/{race}/reads?tab=raw&from=2026-12-20T09:16&to=2026-12-20T09:20")).GetProperty("rows").EnumerateArray());
        Assert.Equal(4, (await admin.GetJson($"/api/v1/live/{race}/reads?tab=raw&reader={reader}")).GetProperty("rows").GetArrayLength());
        var page = await admin.GetJson($"/api/v1/live/{race}/reads?tab=raw&limit=2");
        Assert.Equal(2, page.GetProperty("rows").GetArrayLength());
        long next = page.GetProperty("next").GetInt64();
        Assert.Equal(2, (await admin.GetJson($"/api/v1/live/{race}/reads?tab=raw&limit=2&before={next}")).GetProperty("rows").GetArrayLength());

        // Geçerli geçişler sekmesi: YBT'nin resmi geçişi + eşleşen saha okuması.
        var vrows = (await admin.GetJson($"/api/v1/live/{race}/reads?tab=valid")).GetProperty("rows").EnumerateArray().ToList();
        var v = Assert.Single(vrows);
        Assert.Equal("valid", v.GetProperty("status").GetString());
        Assert.Equal(ChipA, v.GetProperty("chip").GetString());
        Assert.Equal("PC01", v.GetProperty("computer").GetString());
        Assert.Equal("2026-12-20 09:15:30.250", v.GetProperty("readerTime").GetString());

        // Yoğunluk: nokta başına dakikalık sayı.
        var d = await admin.GetJson($"/api/v1/live/{race}/density?minutes=60");
        Assert.Equal(4, d.GetProperty("series").EnumerateArray().Single(x => x.GetProperty("uid").GetString() == $"{RaceUid}/p2").GetProperty("total").GetInt32());

        // Yetki: oturumsuz ve anahtarla okunamaz.
        var anon = new Browser(app.GetTestClient());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Raw(anon, HttpMethod.Get, $"/api/v1/live/{race}/summary")).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Get, $"/api/v1/live/{race}/summary", bearer: raceKey)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Get, $"/api/v1/live/{race}/reads", bearer: device)).Res.StatusCode);

        // Dışa aktarma: CSV (BOM, ";") ve gerçek XLSX; işlem kaydı yazılır (ad / chip yazılmaz).
        var csv = await admin.Send(HttpMethod.Get, $"/api/v1/live/{race}/export?tab=raw&format=csv&tz=-180");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        byte[] csvBytes = await csv.Content.ReadAsByteArrayAsync();
        Assert.Equal(Encoding.UTF8.GetPreamble(), csvBytes[..3]);
        string csvText = Encoding.UTF8.GetString(csvBytes[3..]);
        Assert.StartsWith("Sıra No;Chip No;Göğüs No;Ad Soyad;", csvText, StringComparison.Ordinal);
        Assert.Contains("Ali Veli", csvText, StringComparison.Ordinal);
        Assert.Contains("\"'-0:01:00.000\"", csvText, StringComparison.Ordinal);   // "-" ile başlayan hücre formül olarak yorumlanmaz
        var xlsx = await admin.Send(HttpMethod.Get, $"/api/v1/live/{race}/export?tab=valid&format=xlsx");
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsx.Content.Headers.ContentType?.MediaType);
        using (var zip = new ZipArchive(new MemoryStream(await xlsx.Content.ReadAsByteArrayAsync())))
        {
            using var sheet = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            string xml = sheet.ReadToEnd();
            Assert.Contains("Ali Veli", xml, StringComparison.Ordinal);
            Assert.Contains("Gun Time Geçiş Derecesi", xml, StringComparison.Ordinal);
            Assert.NotNull(zip.GetEntry("xl/workbook.xml"));
        }
        var audit = (await _store.ListAuditAsync(200, null, default)).Where(a => a.Action == "canli-veri-disa-aktarim").ToList();
        Assert.Equal(2, audit.Count);
        Assert.All(audit, a => Assert.DoesNotContain("Ali", a.Detail, StringComparison.Ordinal));

        // Bilgisayar çevrimdışı: son bilinen sayaçlar güncel toplama girmez, ayrıca gösterilir.
        _time.Advance(TimeSpan.FromSeconds(45));
        var s2 = await admin.GetJson($"/api/v1/live/{race}/summary");
        var c2 = s2.GetProperty("counters");
        Assert.Equal(0, c2.GetProperty("computers").GetProperty("online").GetInt32());
        Assert.Equal(JsonValueKind.Null, c2.GetProperty("pending").GetProperty("value").ValueKind);
        Assert.Equal(1, c2.GetProperty("pending").GetProperty("offlineLastKnown").GetInt64());
        Assert.Equal(0, c2.GetProperty("readers").GetProperty("connected").GetInt32());
        var row = s2.GetProperty("computers").EnumerateArray().Single();
        Assert.False(row.GetProperty("current").GetBoolean());
        Assert.Contains("son bilinen", row.GetProperty("note").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Revizyon96_uyari_reader_arizasi_ile_sporcu_gecmemesi_ayrilir()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (race, reader, device, raceKey) = await SetupLive96(admin, dev);
        static JsonElement At(JsonElement alerts, string point) =>
            alerts.GetProperty("alerts").EnumerateArray().First(a => a.GetProperty("pointUid").GetString() == $"{RaceUid}/{point}");

        // Reader bağlı değil (bilgisayar çevrimiçi) → bağlantı arızası.
        await Beat96(dev, device, null, Rs(reader, false, false));
        var a1 = await admin.GetJson($"/api/v1/live/{race}/alerts");
        Assert.Equal("readerdown", At(a1, "p2").GetProperty("kind").GetString());
        Assert.Equal("bad", At(a1, "p2").GetProperty("level").GetString());
        Assert.Equal("unassigned", At(a1, "p1").GetProperty("kind").GetString());

        // Reader bağlı, okuma yok, kanıt yok → "henüz sporcu geçmemiş olabilir" (arıza DEĞİL).
        await Beat96(dev, device, null, Rs(reader, true, true));
        var a2 = await admin.GetJson($"/api/v1/live/{race}/alerts");
        Assert.Equal("quiet", At(a2, "p2").GetProperty("kind").GetString());
        Assert.Equal("info", At(a2, "p2").GetProperty("level").GetString());

        // Üç sporcu sonraki noktadan (Finish) geçti ama 10K'da okuma yok → reader / anten şüphesi.
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}/live", Snapshot96(1,
            Athlete96("1", "101", "A", "c1", Pass96("p1", 3_600_000)), Athlete96("2", "102", "B", "c2", Pass96("p1", 3_700_000)),
            Athlete96("3", "103", "C", "c3", Pass96("p1", 3_800_000))), raceKey)).Res.StatusCode);
        var a3 = await admin.GetJson($"/api/v1/live/{race}/alerts");
        Assert.Equal("noreads", At(a3, "p2").GetProperty("kind").GetString());
        Assert.Equal("bad", At(a3, "p2").GetProperty("level").GetString());
        Assert.Contains("3 sporcu", At(a3, "p2").GetProperty("text").GetString(), StringComparison.Ordinal);

        // Bilgisayar çevrimdışı → ayrı uyarı (reader arızası diye gösterilmez).
        _time.Advance(TimeSpan.FromSeconds(45));
        var a4 = (await admin.GetJson($"/api/v1/live/{race}/alerts")).GetProperty("alerts").EnumerateArray()
            .Where(a => a.GetProperty("pointUid").GetString() == $"{RaceUid}/p2").Select(a => a.GetProperty("kind").GetString()).ToList();
        Assert.Contains("offline", a4);
        Assert.DoesNotContain("readerdown", a4);
    }
}
