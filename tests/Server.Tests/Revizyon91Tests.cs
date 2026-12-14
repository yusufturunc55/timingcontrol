using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;

namespace Server.Tests;

/// <summary>
/// Revizyon 91: sayısal web yarış kimliği, merkezi sonuç veritabanı ve herkese açık salt okunur sonuç sayfası. Bellek içi test sunucusu
/// (gerçek PostgreSQL: <c>tools\docker-testleri.ps1</c> 5h).
/// </summary>
public sealed partial class WebAdminTests
{
    private const string RaceUid2 = "3f2504e0-4f89-41d3-9a0c-0305e82c3302";

    private static object Results91(long revision, string uid = RaceUid, string bibName = "Ada", string gun = "finished", long? gunMs = 9_000_000, string city = "Gizli İl") => new
    {
        revision,
        distances = new object[]
        {
            new
            {
                uid = $"{uid}/d1", name = "42K", meters = 42195.0, officialStart = "2026-11-01T09:00:00.000",
                points = new object[] { new { uid = $"{uid}/p2", name = "10K", role = "checkpoint", meters = 10000.0 }, new { uid = $"{uid}/p1", name = "Finish 1", role = "finish", meters = 42195.0 } },
            },
            new { uid = $"{uid}/d2", name = "15K", meters = 15000.0, officialStart = (string?)null, points = new object[] { new { uid = $"{uid}/p1", name = "Finish 1", role = "finish", meters = 15000.0 } } },
        },
        athletes = new object[]
        {
            new
            {
                key = "1", seqNo = "7", bib = "101", firstName = bibName, middleName = "B", lastName = "C", gender = "F", distanceUid = $"{uid}/d1", club = "Kulüp", category = "K30",
                country = "TUR", city, town = "Gizli İlçe", status = gun, gunMs, matMs = gunMs is null ? (long?)null : gunMs - 5000, finishSource = "chip",
                rankOverall = gunMs is null ? (int?)null : 1, rankGender = gunMs is null ? (int?)null : 1, rankCategory = gunMs is null ? (int?)null : 1, verification = "ok",
                splits = new object[] { new { pointUid = $"{uid}/p2", gunMs = 2_000_000L, source = "estimated" }, new { pointUid = $"{uid}/p1", gunMs, source = "chip" } },
            },
            new
            {
                key = "2", seqNo = "8", bib = "102", firstName = "Ece", middleName = "", lastName = "D", gender = "M", distanceUid = $"{uid}/d1", club = "", category = "E40",
                country = "TUR", city = "", town = "", status = "dns", gunMs = (long?)null, matMs = (long?)null, finishSource = "",
                rankOverall = (int?)null, rankGender = (int?)null, rankCategory = (int?)null, verification = "",
                splits = new object[] { new { pointUid = $"{uid}/p2", gunMs = (long?)null, source = "" }, new { pointUid = $"{uid}/p1", gunMs = (long?)null, source = "" } },
            },
        },
    };

    private static Task<(HttpResponseMessage Res, JsonElement Body)> PutResults(Browser b, string key, object body, string uid = RaceUid) =>
        Raw(b, HttpMethod.Put, $"/api/v1/races/{uid}/results", body, key);

    private static async Task<JsonElement> WebRow(Browser b, string key, string uid = RaceUid) =>
        (await Raw(b, HttpMethod.Get, "/api/v1/web/races", bearer: key)).Body.EnumerateArray().Single(r => r.GetProperty("raceUid").GetString() == uid);

    [Fact]
    public async Task Revizyon91_sayisal_kimlik_bir_kez_verilir_tekrar_gonderimde_degismez_ve_tekrar_kullanilmaz()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        string key = await NewKey(admin, races: true);

        // Yarış tanımı yokken sonuç gönderilemez (mükerrer / sahipsiz kayıt yok).
        Assert.Equal(HttpStatusCode.NotFound, (await PutResults(dev, key, Results91(1))).Res.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody(), key)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid2}", RaceBody("İKİNCİ", RaceUid2), key)).Res.StatusCode);

        var first = await PutResults(dev, key, Results91(10));
        Assert.Equal(HttpStatusCode.OK, first.Res.StatusCode);
        Assert.Equal(1001, first.Body.GetProperty("webId").GetInt64());
        Assert.True(first.Body.GetProperty("created").GetBoolean());
        var second = await PutResults(dev, key, Results91(10, RaceUid2), RaceUid2);
        Assert.Equal(1002, second.Body.GetProperty("webId").GetInt64());

        // Aynı yarış yeniden gönderilir ve adı değişir: kimlik aynı, kayıt çoğalmaz.
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody("YENİ AD"), key)).Res.StatusCode);
        var again = await PutResults(dev, key, Results91(11));
        Assert.Equal(1001, again.Body.GetProperty("webId").GetInt64());
        Assert.False(again.Body.GetProperty("created").GetBoolean());
        var list = (await Raw(dev, HttpMethod.Get, "/api/v1/web/races", bearer: key)).Body;
        Assert.Equal(2, list.GetArrayLength());
        var row = await WebRow(dev, key);
        Assert.Equal("YENİ AD", row.GetProperty("name").GetString());
        Assert.Equal(2, row.GetProperty("athletes").GetInt32());
        Assert.Equal(1, row.GetProperty("finished").GetInt32());
        Assert.Equal(1, row.GetProperty("started").GetInt32());   // DNS start almamış sayılır
        Assert.Equal("hidden", row.GetProperty("publication").GetString());

        // Silinen web kaydının numarası başka yarışa verilmez (dizi geri sarılmaz).
        _store.RemoveWebRaceForTest(1002);
        var re = await PutResults(dev, key, Results91(12, RaceUid2), RaceUid2);
        Assert.Equal(1003, re.Body.GetProperty("webId").GetInt64());
    }

    [Fact]
    public async Task Revizyon91_sonuc_gonderimi_etkin_olmayan_yarisin_adini_gunceller_etkin_yarisa_ve_duruma_dokunmaz()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        string key = await NewKey(admin, races: true);
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody(), key)).Res.StatusCode);
        var body = JsonSerializer.SerializeToNode(Results91(5))!.AsObject();
        body["name"] = "YENİ WEB ADI";
        body["date"] = "2026-11-02";
        body["organization"] = "Org";
        var r = await PutResults(dev, key, body);
        Assert.Equal(1001, r.Body.GetProperty("webId").GetInt64());
        var row = await WebRow(dev, key);
        Assert.Equal(("YENİ WEB ADI", "2026-11-02", "stored"), (row.GetProperty("name").GetString(), row.GetProperty("date").GetString(), row.GetProperty("state").GetString()));

        // Etkin (sahaya dağıtılmış) yarışın başlığı sonuç gönderimiyle DEĞİŞMEZ.
        var race = (await _store.FindRaceAsync(RaceUid, CancellationToken.None))!;
        await _store.SaveRaceAsync(race with { State = Ybt.Server.Admin.RaceState.Active }, new Ybt.Server.Admin.AuditEntry(0, DateTime.UtcNow, "test", "test", race.Name, "", "127.0.0.1", true), CancellationToken.None);
        body["revision"] = 6;
        body["name"] = "ETKİNKEN AD";
        Assert.True((await PutResults(dev, key, body)).Body.GetProperty("accepted").GetBoolean());
        row = await WebRow(dev, key);
        Assert.Equal(("YENİ WEB ADI", "active", 1001L), (row.GetProperty("name").GetString(), row.GetProperty("state").GetString(), row.GetProperty("webId").GetInt64()));
    }

    [Fact]
    public async Task Revizyon91_eski_revizyon_yeni_duzeltmenin_uzerine_yazilmaz_ve_yetki_gerekir()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        string write = await NewKey(admin, races: true);
        string read = await NewKey(admin, races: false);
        string publish = await PublishKey(admin);
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody(), write)).Res.StatusCode);

        // Yetkisiz / yanlış kapsam: sonuç yazılamaz, liste okunamaz.
        Assert.Equal(HttpStatusCode.Unauthorized, (await PutResults(dev, "ybt_yanlis", Results91(5))).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PutResults(dev, read, Results91(5))).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PutResults(dev, publish, Results91(5))).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Get, "/api/v1/web/races", bearer: read)).Res.StatusCode);

        Assert.True((await PutResults(dev, write, Results91(20, bibName: "Yeni"))).Body.GetProperty("accepted").GetBoolean());
        // Gecikmiş eski gönderim: kabul edilmez, veri değişmez.
        var stale = await PutResults(dev, write, Results91(19, bibName: "Eski"));
        Assert.Equal(HttpStatusCode.OK, stale.Res.StatusCode);
        Assert.False(stale.Body.GetProperty("accepted").GetBoolean());
        Assert.Equal(20, stale.Body.GetProperty("revision").GetInt64());
        Assert.False((await PutResults(dev, write, Results91(20, bibName: "Eski"))).Body.GetProperty("accepted").GetBoolean());

        // Yayın durumu yalnızca races:publish ile; geçersiz değer reddedilir.
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Post, "/api/v1/web/races/1001/publication", new { publication = "final" }, write)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(dev, HttpMethod.Post, "/api/v1/web/races/1001/publication", new { publication = "her-yer" }, publish)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Post, "/api/v1/web/races/1001/publication", new { publication = "provisional" }, publish)).Res.StatusCode);
        var pub = await dev.GetJson("/api/v1/public/races/1001");
        Assert.Equal("Yeni", pub.GetProperty("athletes")[0].GetProperty("firstName").GetString());

        // Sonuç gönderimi yarışın durumunu / saha görevini değiştirmez.
        Assert.Equal("stored", (await CentralRaceOf(admin)).GetProperty("state").GetString());
    }

    [Fact]
    public async Task Revizyon91_herkese_acik_sayfa_salt_okunur_yalnizca_yayindaki_yaris_ve_ozel_bilgi_yok()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        string write = await NewKey(admin, races: true);
        string publish = await PublishKey(admin);
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody(), write)).Res.StatusCode);
        // Sonucu olmayan yarış yayına alınamaz.
        Assert.Equal(HttpStatusCode.NotFound, (await Raw(dev, HttpMethod.Post, "/api/v1/web/races/1001/publication", new { publication = "final" }, publish)).Res.StatusCode);
        await PutResults(dev, write, Results91(1));

        var anon = new Browser(app.GetTestClient());   // oturumsuz, anahtarsız
        Assert.Equal(HttpStatusCode.NotFound, (await anon.Send(HttpMethod.Get, "/api/v1/public/races/1001")).StatusCode);   // yayında değil
        Assert.Equal(HttpStatusCode.NotFound, (await anon.Send(HttpMethod.Get, "/api/v1/public/races/999999")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Post, "/api/v1/web/races/1001/publication", new { publication = "final" }, publish)).Res.StatusCode);
        var res = await anon.Send(HttpMethod.Get, "/api/v1/public/races/1001");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        string json = await res.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json).RootElement;
        Assert.Equal("final", doc.GetProperty("publication").GetString());
        Assert.Equal(1001, doc.GetProperty("webId").GetInt64());
        Assert.Equal(2, doc.GetProperty("distances").GetArrayLength());
        var a = doc.GetProperty("athletes")[0];
        Assert.Equal("estimated", a.GetProperty("splits")[0].GetProperty("source").GetString());   // tahmin kaynağıyla
        Assert.Equal(9_000_000, a.GetProperty("gunMs").GetInt64());
        // İl / ilçe, sporcu anahtarı, sıra no herkese açık yanıtta YOK.
        Assert.DoesNotContain("Gizli", json, StringComparison.Ordinal);
        Assert.DoesNotContain(RaceUid, json, StringComparison.OrdinalIgnoreCase);   // iç yarış kimliği yayınlanmaz
        Assert.False(a.TryGetProperty("city", out var _1));
        Assert.False(a.TryGetProperty("key", out var _2));

        // Sayfa: /1001 herkese açık HTML, satır içi betik yok.
        var page = await anon.Send(HttpMethod.Get, "/1001");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
        string html = await page.Content.ReadAsStringAsync();
        Assert.Contains("/sonuc.js", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", html, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await anon.Send(HttpMethod.Get, "/sonuc.js")).StatusCode);

        // Herkese açık uçtan yazma yok.
        Assert.NotEqual(HttpStatusCode.OK, (await anon.Send(HttpMethod.Post, "/api/v1/public/races/1001", new { })).StatusCode);

        // Yayından kaldırma kayıtları silmez: yeniden yayına alınınca aynı sonuçlar.
        await Raw(dev, HttpMethod.Post, "/api/v1/web/races/1001/publication", new { publication = "hidden" }, publish);
        Assert.Equal(HttpStatusCode.NotFound, (await anon.Send(HttpMethod.Get, "/api/v1/public/races/1001")).StatusCode);
        Assert.Equal(2, (await WebRow(dev, write)).GetProperty("athletes").GetInt32());
        await Raw(dev, HttpMethod.Post, "/api/v1/web/races/1001/publication", new { publication = "provisional" }, publish);
        Assert.Equal(2, (await anon.GetJson("/api/v1/public/races/1001")).GetProperty("athletes").GetArrayLength());
    }

    [Fact]
    public async Task Revizyon91_gecersiz_sonuc_reddedilir_baska_yarisin_kimligi_kullanilamaz()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        string write = await NewKey(admin, races: true);
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}", RaceBody(), write)).Res.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutResults(dev, write, Results91(0))).Res.StatusCode);              // revizyon yok
        Assert.Equal(HttpStatusCode.BadRequest, (await PutResults(dev, write, Results91(3, gun: "kazandi"))).Res.StatusCode); // bilinmeyen durum
        Assert.Equal(HttpStatusCode.BadRequest, (await PutResults(dev, write, Results91(3, RaceUid2))).Res.StatusCode);     // başka yarışın alt kimlikleri
        Assert.DoesNotContain((await Raw(dev, HttpMethod.Get, "/api/v1/web/races", bearer: write)).Body.EnumerateArray(), r => r.GetProperty("webId").ValueKind != JsonValueKind.Null);
    }
}
