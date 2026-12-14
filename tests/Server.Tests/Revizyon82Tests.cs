using System.Net;
using System.Text.Json;

namespace Server.Tests;

/// <summary>
/// Revizyon 82: YBT.exe'nin bildirdiği mesafe / grup resmi startları merkezi yarış tanımına yazılır ve saha bilgisayarının heartbeat görevine
/// eklenir. Verilmiş start DEĞİŞMEZ (farklı değer çakışma olarak döner), aynı bildirim yinelenebilir, etkin yarış "sürüyor" olur, işlem kaydı yazılır,
/// yeniden yayımlama kayıtlı startları silmez. Bellek içi test sunucusu.
/// </summary>
public sealed partial class WebAdminTests
{
    private static object Starts(params object[] starts) => new { starts };

    private static async Task<JsonElement> ReportStarts(Browser dev, string key, object body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var (res, json) = await Raw(dev, HttpMethod.Post, $"/api/v1/races/{RaceUid}/official-starts", body, key);
        Assert.Equal(expected, res.StatusCode);
        return json;
    }

    [Fact]
    public async Task Revizyon82_resmi_startlar_kaydedilir_degismez_saha_gorevine_gider()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (pc, _, key) = await PairWithReader(admin, dev);
        string raceKey = await NewKey(admin, true), readKey = await NewKey(admin, false);
        await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody(), raceKey);
        long id = (await CentralRaceOf(admin)).GetProperty("id").GetInt64();
        await admin.Json(await admin.Post($"/api/v1/races/{id}/assignments", new { pointUid = $"{RaceUid}/p1", computerId = pc }));
        Assert.Equal(HttpStatusCode.OK, await State(admin, "active"));
        Assert.Empty((await Beat(dev, key)).GetProperty("task").GetProperty("officialStarts").EnumerateArray());

        // Yetki: yalnızca yarış anahtarı; okuma anahtarı ve cihaz anahtarı bildiremez.
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Post, $"/api/v1/races/{RaceUid}/official-starts",
            Starts(new { distanceUid = $"{RaceUid}/d1", start = "2026-11-01T09:00:00.000" }), readKey)).Res.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Post, $"/api/v1/races/{RaceUid}/official-starts",
            Starts(new { distanceUid = $"{RaceUid}/d1", start = "2026-11-01T09:00:00.000" }), key)).Res.StatusCode);

        // 42K başladı → kaydedildi, yarış "sürüyor".
        var r = await ReportStarts(dev, raceKey, Starts(new { distanceUid = $"{RaceUid}/d1", start = "2026-11-01T09:00:00.000" }));
        Assert.Equal(1, r.GetProperty("saved").GetInt32());
        Assert.Equal("running", r.GetProperty("state").GetString());
        var task = (await Beat(dev, key)).GetProperty("task");
        var only = Assert.Single(task.GetProperty("officialStarts").EnumerateArray());
        Assert.Equal("42K", only.GetProperty("distance").GetString());
        Assert.Equal("2026-11-01T09:00:00.000", only.GetProperty("start").GetString());

        // Aynı bildirim yinelenebilir; farklı zaman verilmiş startı DEĞİŞTİRMEZ.
        Assert.Equal(1, (await ReportStarts(dev, raceKey, Starts(new { distanceUid = $"{RaceUid}/d1", start = "2026-11-01T09:00:00.000" }))).GetProperty("unchanged").GetInt32());
        r = await ReportStarts(dev, raceKey, Starts(new { distanceUid = $"{RaceUid}/d1", start = "2026-11-01T09:05:00.000" }));
        Assert.Equal(0, r.GetProperty("saved").GetInt32());
        Assert.Contains("zaten", Assert.Single(r.GetProperty("conflicts").EnumerateArray()).GetString(), StringComparison.Ordinal);

        // 15K farklı zamanda, grup bazında; 42K değişmez.
        r = await ReportStarts(dev, raceKey, Starts(new { distanceUid = $"{RaceUid}/d2", group = "Dalga A", start = "2026-11-01T09:20:00.000" }));
        Assert.Equal(1, r.GetProperty("saved").GetInt32());
        var starts = (await Beat(dev, key)).GetProperty("task").GetProperty("officialStarts").EnumerateArray().ToList();
        Assert.Equal(2, starts.Count);
        Assert.Contains(starts, s => s.GetProperty("distance").GetString() == "42K" && s.GetProperty("start").GetString() == "2026-11-01T09:00:00.000");
        Assert.Contains(starts, s => s.GetProperty("distance").GetString() == "15K" && s.GetProperty("group").GetString() == "Dalga A"
                                     && s.GetProperty("start").GetString() == "2026-11-01T09:20:00.000");

        // Geçersiz zaman / mesafe.
        await ReportStarts(dev, raceKey, Starts(new { distanceUid = $"{RaceUid}/d1", start = "09:00" }), HttpStatusCode.BadRequest);
        r = await ReportStarts(dev, raceKey, Starts(new { distanceUid = $"{RaceUid}/d9", start = "2026-11-01T09:00:00.000" }));
        Assert.Contains("yok", Assert.Single(r.GetProperty("conflicts").EnumerateArray()).GetString(), StringComparison.Ordinal);

        // İşlem kaydı.
        var audit = (await admin.GetJson("/api/v1/audit?q=yaris-resmi-start")).EnumerateArray().ToList();
        Assert.Contains(audit, a => (a.GetProperty("detail").GetString() ?? "").Contains("42K 2026-11-01T09:00:00.000", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Revizyon82_yeniden_yayimlama_kayitli_resmi_startlari_silmez()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        string raceKey = await NewKey(admin, true);
        await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody(), raceKey);
        await ReportStarts(dev, raceKey, Starts(new { distanceUid = $"{RaceUid}/d2", start = "2026-11-01T09:30:00.000" }));
        // Etkin olmayan yarış yeniden aktarılır (YBT.exe resmi start göndermez): kayıtlı start korunur.
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody(), raceKey)).Res.StatusCode);
        var d2 = (await CentralRaceOf(admin)).GetProperty("distances").EnumerateArray().Single(d => d.GetProperty("name").GetString() == "15K");
        Assert.Equal("2026-11-01T09:30:00.000", d2.GetProperty("officialStart").GetString());
    }
}
