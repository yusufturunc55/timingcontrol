using System.Net;
using System.Text.Json;

namespace Server.Tests;

/// <summary>
/// Revizyon 84: Yarışı Sıfırla bildirimi. Mesafenin resmi startı geçmişe alınır ve kaldırılır, deneme numarası artar, diğer mesafeler değişmez;
/// hiçbir mesafede start kalmazsa yarış "etkin (başlamadı)" olur (saha bilgisayarı bekleme durumu); eski denemenin geç gelen start bildirimi yeni
/// denemeye yazılmaz; yeni denemenin startı kaydedilir; saha görevine güncel deneme gider; işlem kaydı yazılır. Bellek içi test sunucusu.
/// </summary>
public sealed partial class WebAdminTests
{
    private static object Resets(params object[] resets) => new { resets };

    [Fact]
    public async Task Revizyon84_yarisi_sifirla_starti_gecmise_alir_deneme_artar_eski_bildirim_yazilmaz()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (pc, _, key) = await PairWithReader(admin, dev);
        string raceKey = await NewKey(admin, true), readKey = await NewKey(admin, false);
        await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody(), raceKey);
        long id = (await CentralRaceOf(admin)).GetProperty("id").GetInt64();
        await admin.Json(await admin.Post($"/api/v1/races/{id}/assignments", new { pointUid = $"{RaceUid}/p1", computerId = pc }));
        Assert.Equal(HttpStatusCode.OK, await State(admin, "active"));
        await ReportStarts(dev, raceKey, Starts(new { distanceUid = $"{RaceUid}/d1", start = "2026-11-01T09:00:00.000" }));
        await ReportStarts(dev, raceKey, Starts(new { distanceUid = $"{RaceUid}/d2", start = "2026-11-01T09:10:00.000" }));
        string path = $"/api/v1/races/{RaceUid}/official-starts/reset";

        // Yetki: okuma anahtarı ve cihaz anahtarı sıfırlayamaz.
        var body = Resets(new { distanceUid = $"{RaceUid}/d1", attempt = 2, resetAt = "2026-11-01T09:03:00.000" });
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Post, path, body, readKey)).Res.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Post, path, body, key)).Res.StatusCode);
        // Geçersiz deneme / zaman.
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(dev, HttpMethod.Post, path, Resets(new { distanceUid = $"{RaceUid}/d1", attempt = 1, resetAt = "2026-11-01T09:03:00.000" }), raceKey)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(dev, HttpMethod.Post, path, Resets(new { distanceUid = $"{RaceUid}/d1", attempt = 2, resetAt = "09:03" }), raceKey)).Res.StatusCode);

        // 42K sıfırlandı: start geçmişe, deneme 2; 15K değişmedi, yarış sürüyor.
        var (res, json) = await Raw(dev, HttpMethod.Post, path, body, raceKey);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(1, json.GetProperty("reset").GetInt32());
        Assert.Equal("running", json.GetProperty("state").GetString());
        var dists = (await CentralRaceOf(admin)).GetProperty("distances").EnumerateArray().ToList();
        var d1 = dists.Single(d => d.GetProperty("name").GetString() == "42K");
        Assert.False(d1.TryGetProperty("officialStart", out var os) && os.ValueKind == JsonValueKind.String);
        Assert.Equal(2, d1.GetProperty("attempt").GetInt32());
        Assert.Equal("2026-11-01T09:00:00.000", d1.GetProperty("startHistory")[0].GetProperty("start").GetString());
        Assert.Equal("2026-11-01T09:10:00.000", dists.Single(d => d.GetProperty("name").GetString() == "15K").GetProperty("officialStart").GetString());

        // Aynı bildirim yinelenebilir (değişiklik yok).
        Assert.Equal(1, (await Raw(dev, HttpMethod.Post, path, body, raceKey)).Body.GetProperty("unchanged").GetInt32());

        // Eski denemenin (1) geç gelen start bildirimi yeni denemeye yazılmaz; yeni denemenin startı kaydedilir.
        var r = await ReportStarts(dev, raceKey, Starts(new { distanceUid = $"{RaceUid}/d1", start = "2026-11-01T09:00:00.000", attempt = 1 }));
        Assert.Equal(0, r.GetProperty("saved").GetInt32());
        Assert.Contains("eski yarış denemesi", Assert.Single(r.GetProperty("conflicts").EnumerateArray()).GetString(), StringComparison.Ordinal);
        r = await ReportStarts(dev, raceKey, Starts(new { distanceUid = $"{RaceUid}/d1", start = "2026-11-01T09:20:00.000", attempt = 2 }));
        Assert.Equal(1, r.GetProperty("saved").GetInt32());

        // Saha görevi: güncel deneme ve yeni start.
        var task = (await Beat(dev, key)).GetProperty("task");
        Assert.Contains(task.GetProperty("attempts").EnumerateArray(), a => a.GetProperty("distance").GetString() == "42K" && a.GetProperty("attempt").GetInt32() == 2);
        Assert.Contains(task.GetProperty("officialStarts").EnumerateArray(), s => s.GetProperty("distance").GetString() == "42K" && s.GetProperty("start").GetString() == "2026-11-01T09:20:00.000");

        // İşlem kaydı.
        var audit = (await admin.GetJson("/api/v1/audit?q=yaris-sifirlama")).EnumerateArray().ToList();
        Assert.Contains(audit, a => (a.GetProperty("detail").GetString() ?? "").Contains("42K: deneme 1 → 2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Revizyon84_butun_mesafeler_sifirlaninca_yaris_baslamamis_saha_bekler()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (pc, _, key) = await PairWithReader(admin, dev);
        string raceKey = await NewKey(admin, true);
        await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody(), raceKey);
        long id = (await CentralRaceOf(admin)).GetProperty("id").GetInt64();
        await admin.Json(await admin.Post($"/api/v1/races/{id}/assignments", new { pointUid = $"{RaceUid}/p1", computerId = pc }));
        Assert.Equal(HttpStatusCode.OK, await State(admin, "active"));
        await ReportStarts(dev, raceKey, Starts(new { distanceUid = $"{RaceUid}/d1", start = "2026-11-01T09:00:00.000" }));
        Assert.Equal("running", (await Beat(dev, key)).GetProperty("raceState").GetString());

        var (_, json) = await Raw(dev, HttpMethod.Post, $"/api/v1/races/{RaceUid}/official-starts/reset",
            Resets(new { distanceUid = $"{RaceUid}/d1", attempt = 2, resetAt = "2026-11-01T09:02:00.000" }), raceKey);
        Assert.Equal("active", json.GetProperty("state").GetString());
        var beat = await Beat(dev, key);
        Assert.Equal("active", beat.GetProperty("raceState").GetString());   // saha bilgisayarı bekleme durumuna döner
        Assert.Empty(beat.GetProperty("task").GetProperty("officialStarts").EnumerateArray());

        // Yeniden yayımlama sıfırlanmış denemenin eski startını geri yazmaz.
        await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody(), raceKey);
        var d1 = (await CentralRaceOf(admin)).GetProperty("distances").EnumerateArray().Single(d => d.GetProperty("name").GetString() == "42K");
        Assert.Equal(2, d1.GetProperty("attempt").GetInt32());
    }
}
