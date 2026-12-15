using System.Net;
using System.Text.Json;

namespace Server.Tests;

/// <summary>Revizyon 92: saha chip okumalarının merkeze aktarımı (bellek içi sunucu; gerçek PostgreSQL: Docker testi 5i).</summary>
public sealed partial class WebAdminTests
{
    // Sağlaması doğru IPICO satırları (tests/App.Tests ile aynı biçim; reader zamanı 2026-12-20 09:15:30.25 / 09:16:01.50).
    private static object Read92(long id, string reader, string chip, string time, string raw, string point = "p2", string race = RaceUid) => new
    {
        id, raceUid = race, pointUid = $"{race}/{point}", readerUid = reader, chip, readerTime = time, rawLine = raw, receivedUtc = "2026-12-20T06:15:31Z",
    };

    [Fact]
    public async Task Revizyon92_saha_okumalari_kalici_kaydedilir_tekrar_gonderim_mukerrer_olusturmaz_gecersiz_reddedilir()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (_, reader, device) = await PairWithReader(admin, dev);
        const string raw1 = "aa00058003700001001c261220091530190f", raw2 = "aa00058003700002001c261220091601320a";
        object[] first =
        [
            Read92(1, reader, "058003700001", "2026-12-20 09:15:30.250", raw1),
            Read92(2, reader, "058003700002", "2026-12-20 09:16:01.500", raw2),
            Read92(3, reader, "05800370000!", "2026-12-20 09:16:02.000", "bozuk"),      // geçersiz chip → reddedilir (yeniden gönderilmez)
        ];
        var r = await Raw(dev, HttpMethod.Post, "/api/v1/device/reads", new { reads = first }, device);
        Assert.Equal(HttpStatusCode.OK, r.Res.StatusCode);
        Assert.Equal([1L, 2L], r.Body.GetProperty("accepted").EnumerateArray().Select(x => x.GetInt64()));
        Assert.Equal(2, r.Body.GetProperty("stored").GetInt32());
        Assert.Equal(3, r.Body.GetProperty("rejected")[0].GetProperty("id").GetInt64());

        // Bağlantı kopup aynı paket yeniden gönderildi (ve Agent veritabanı sıfırlanıp farklı yerel numarayla): kabul edilir, kayıt ÇOĞALMAZ.
        var again = await Raw(dev, HttpMethod.Post, "/api/v1/device/reads", new { reads = new[] { Read92(1, reader, "058003700001", "2026-12-20 09:15:30.250", raw1),
            Read92(77, reader, "058003700002", "2026-12-20 09:16:01.500", raw2) } }, device);
        Assert.Equal([1L, 77L], again.Body.GetProperty("accepted").EnumerateArray().Select(x => x.GetInt64()));
        Assert.Equal(0, again.Body.GetProperty("stored").GetInt32());
        Assert.Equal(2, _store.ChipReadsForTest.Count);
        // Aynı chip, FARKLI zaman = farklı gerçek okuma: mükerrer sayılmaz.
        const string raw3 = "aa00058003700001001c261220092000000a";
        var third = await Raw(dev, HttpMethod.Post, "/api/v1/device/reads", new { reads = new[] { Read92(4, reader, "058003700001", "2026-12-20 09:20:00.000", raw3) } }, device);
        Assert.Equal(1, third.Body.GetProperty("stored").GetInt32());
        Assert.Equal(3, _store.ChipReadsForTest.Count);
        long pcId = (await Pc(admin, "PC01")).GetProperty("id").GetInt64();
        Assert.All(_store.ChipReadsForTest, x => Assert.Equal(pcId, x.ComputerId));   // bilgisayar kimliği cihaz anahtarından (istemci bildiremez)

        // Kimliksiz / iptal anahtarla gönderim reddedilir.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Raw(dev, HttpMethod.Post, "/api/v1/device/reads", new { reads = first })).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Raw(dev, HttpMethod.Post, "/api/v1/device/reads", new { reads = first }, "ybtd_uydurma")).Res.StatusCode);
        // Paket sınırı.
        var many = Enumerable.Range(1, 1001).Select(i => Read92(i, reader, "058003700001", "2026-12-20 09:15:30.250", raw1)).ToArray();
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(dev, HttpMethod.Post, "/api/v1/device/reads", new { reads = many }, device)).Res.StatusCode);

        // YBT.exe yarış anahtarıyla OKUR (imleçli); cihaz anahtarı okuyamaz.
        string key = await PublishKey(admin);
        var list = await Raw(dev, HttpMethod.Get, $"/api/v1/races/{RaceUid}/reads?after=0&limit=2", bearer: key);
        Assert.Equal(HttpStatusCode.OK, list.Res.StatusCode);
        var reads = list.Body.GetProperty("reads").EnumerateArray().ToList();
        Assert.Equal(2, reads.Count);
        Assert.True(list.Body.GetProperty("more").GetBoolean());
        Assert.Equal(raw1, reads[0].GetProperty("rawLine").GetString());     // ham satır değişmeden
        Assert.Equal("2026-12-20 09:15:30.250", reads[0].GetProperty("readerTime").GetString());
        Assert.Equal($"{RaceUid}/p2", reads[0].GetProperty("pointUid").GetString());
        Assert.Equal("Reader01", reads[0].GetProperty("readerName").GetString());
        Assert.Equal("PC01", reads[0].GetProperty("computerName").GetString());
        long last = list.Body.GetProperty("last").GetInt64();
        var rest = await Raw(dev, HttpMethod.Get, $"/api/v1/races/{RaceUid}/reads?after={last}", bearer: key);
        Assert.Single(rest.Body.GetProperty("reads").EnumerateArray());
        Assert.False(rest.Body.GetProperty("more").GetBoolean());
        Assert.Empty((await Raw(dev, HttpMethod.Get, $"/api/v1/races/{RaceUid2}/reads", bearer: key)).Body.GetProperty("reads").EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await Raw(dev, HttpMethod.Get, $"/api/v1/races/{RaceUid}/reads", bearer: device)).Res.StatusCode);   // cihaz anahtarının yarış okuma yetkisi yok
        Assert.Equal(HttpStatusCode.Unauthorized, (await Raw(dev, HttpMethod.Get, $"/api/v1/races/{RaceUid}/reads")).Res.StatusCode);
    }

    [Fact]
    public async Task Revizyon92_reader_veri_portu_kontrol_portu_9999_olamaz()
    {
        var (app, admin, _) = await StartPairingAsync();
        await using var _a = app;
        long pc = (await Pc(admin, "PC01")).GetProperty("id").GetInt64();
        var r = (await admin.GetJson("/api/v1/readers")).EnumerateArray().First(x => x.GetProperty("name").GetString() == "Reader01");
        var bad = await Raw(admin, HttpMethod.Put, $"/api/v1/readers/{r.GetProperty("id").GetInt64()}", new
        {
            name = "Reader01", ip = "172.29.7.11", tcpPort = 9999, computerId = pc, connectionMethod = "field_computer", description = "", rowVersion = r.GetProperty("rowVersion").GetInt32(),
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.Res.StatusCode);
        Assert.Contains("kontrol", bad.Body.GetProperty("error").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await PutReader(admin, r, pc, "172.29.7.11")).Res.StatusCode);   // 10000 kabul
    }
}
