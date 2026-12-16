using System.Net;
using System.Text.Json;
using Ybt.Server.Database;

namespace Server.Tests;

/// <summary>Revizyon 98: reader ÇİFT PORT standardı — ham chip veri portu ve IPICO kontrol (saat) portu ayrı alanlarda (gerçek PostgreSQL: Docker 5i).</summary>
public sealed partial class WebAdminTests
{
    private static JsonElement ReaderNamed(JsonElement list, string name) => list.EnumerateArray().First(x => x.GetProperty("name").GetString() == name);

    [Fact]
    public async Task Revizyon98_yeni_reader_varsayilan_10000_ve_9999_ikisi_degistirilebilir_ayri_saklanir_ve_ayri_gonderilir()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;

        // Yeni reader: kontrol portu verilmezse 9999; veri portu alanı ayrı.
        var created = await Raw(admin, HttpMethod.Post, "/api/v1/readers", new { name = "Yeni98", ip = "10.0.0.98", tcpPort = 10000, connectionMethod = "unset", description = "", rowVersion = 0 });
        Assert.Equal(HttpStatusCode.OK, created.Res.StatusCode);
        var list = await admin.GetJson("/api/v1/readers");
        var yeni = ReaderNamed(list, "Yeni98");
        Assert.Equal(10000, yeni.GetProperty("dataPort").GetInt32());
        Assert.Equal(10000, yeni.GetProperty("tcpPort").GetInt32());
        Assert.Equal(9999, yeni.GetProperty("controlPort").GetInt32());

        // Mevcut (geçiş öncesi) reader'lar: veri portu boş kalır (varsayılan 10000), kontrol portu 9999.
        var eski = ReaderNamed(list, "Reader02");
        Assert.Equal(JsonValueKind.Null, eski.GetProperty("tcpPort").ValueKind);
        Assert.Equal(10000, eski.GetProperty("dataPort").GetInt32());
        Assert.Equal(9999, eski.GetProperty("controlPort").GetInt32());

        // İki port da değiştirilebilir (özel yapılandırma).
        var (pc, readerUid, device) = await PairWithReader(admin, dev);
        var r1 = ReaderNamed(await admin.GetJson("/api/v1/readers"), "Reader01");
        var put = await Raw(admin, HttpMethod.Put, $"/api/v1/readers/{r1.GetProperty("id").GetInt64()}", new
        {
            name = "Reader01", ip = "10.0.0.9", tcpPort = 10200, controlPort = 9998, computerId = pc, connectionMethod = "field_computer", description = "",
            rowVersion = r1.GetProperty("rowVersion").GetInt32(),
        });
        Assert.Equal(HttpStatusCode.OK, put.Res.StatusCode);
        r1 = ReaderNamed(await admin.GetJson("/api/v1/readers"), "Reader01");
        Assert.Equal(10200, r1.GetProperty("dataPort").GetInt32());
        Assert.Equal(9998, r1.GetProperty("controlPort").GetInt32());

        // Alanı bilmeyen eski istemci (controlPort göndermez) mevcut kontrol portunu SİLMEZ.
        var old = await Raw(admin, HttpMethod.Put, $"/api/v1/readers/{r1.GetProperty("id").GetInt64()}", new
        {
            name = "Reader01", ip = "10.0.0.9", tcpPort = 10200, computerId = pc, connectionMethod = "field_computer", description = "eski istemci",
            rowVersion = r1.GetProperty("rowVersion").GetInt32(),
        });
        Assert.Equal(HttpStatusCode.OK, old.Res.StatusCode);
        Assert.Equal(9998, ReaderNamed(await admin.GetJson("/api/v1/readers"), "Reader01").GetProperty("controlPort").GetInt32());

        // Saha Agent'ı iki portu ayrı alır.
        var assigned = await Raw(dev, HttpMethod.Get, "/api/v1/device/readers", bearer: device);
        Assert.Equal(HttpStatusCode.OK, assigned.Res.StatusCode);
        var a = assigned.Body.GetProperty("readers").EnumerateArray().Single(x => x.GetProperty("deviceUid").GetString() == readerUid);
        Assert.Equal(10200, a.GetProperty("tcpPort").GetInt32());
        Assert.Equal(10200, a.GetProperty("dataPort").GetInt32());
        Assert.Equal(9998, a.GetProperty("controlPort").GetInt32());

        // YBT.exe envanter anlık görüntüsü iki portu ayrı gönderir.
        string key = await NewKey(admin, false);
        var snap = await Raw(dev, HttpMethod.Get, "/api/v1/inventory/snapshot", bearer: key);
        Assert.Equal(HttpStatusCode.OK, snap.Res.StatusCode);
        var s1 = snap.Body.GetProperty("readers").EnumerateArray().Single(x => x.GetProperty("deviceUid").GetString() == readerUid);
        Assert.Equal(10200, s1.GetProperty("dataPort").GetInt32());
        Assert.Equal(9998, s1.GetProperty("controlPort").GetInt32());
        Assert.Equal(10200, s1.GetProperty("tcpPort").GetInt32());   // eski istemciler için korunur

        // İşlem kaydı iki portu ayrı yazar.
        var audit = (await admin.GetJson("/api/v1/audit?limit=50")).GetRawText();
        Assert.Contains("Kontrol portu", audit, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Revizyon98_veri_portu_kontrol_portuyla_ayni_olamaz_gecersiz_port_reddedilir()
    {
        var (app, admin, _) = await StartPairingAsync();
        await using var _a = app;
        var r = ReaderNamed(await admin.GetJson("/api/v1/readers"), "Reader03");
        async Task<HttpStatusCode> Put(object? data, object? control) => (await Raw(admin, HttpMethod.Put, $"/api/v1/readers/{r.GetProperty("id").GetInt64()}", new
        {
            name = "Reader03", ip = "10.0.0.13", tcpPort = data, controlPort = control, connectionMethod = "unset", description = "", rowVersion = r.GetProperty("rowVersion").GetInt32(),
        })).Res.StatusCode;
        Assert.Equal(HttpStatusCode.BadRequest, await Put(9000, 9000));     // aynı port
        Assert.Equal(HttpStatusCode.BadRequest, await Put(null, 10000));    // boş veri portu = 10000 = kontrol
        Assert.Equal(HttpStatusCode.BadRequest, await Put(10000, 0));       // geçersiz kontrol portu
        Assert.Equal(HttpStatusCode.BadRequest, await Put(10000, 70000));
        Assert.Equal(HttpStatusCode.BadRequest, await Put(9999, 9998));     // Revizyon 92: 9999 IPICO kontrol portu veri portu olamaz (korunur)
        var after = ReaderNamed(await admin.GetJson("/api/v1/readers"), "Reader03");
        Assert.Equal(r.GetProperty("rowVersion").GetInt32(), after.GetProperty("rowVersion").GetInt32());   // reddedilen istek kayıt değiştirmez
        Assert.Equal(9999, after.GetProperty("controlPort").GetInt32());
        Assert.Equal(HttpStatusCode.OK, await Put(10000, 9999));
    }

    [Fact]
    public void Revizyon98_gecis_yalnizca_ekler_mevcut_veri_portunu_degistirmez_ve_web_admin_iki_alan_gosterir()
    {
        var m = Migrations.All.Single(x => x.Version == 11);
        string sql = m.Sql;
        Assert.Contains("CREATE TABLE ybt_reader_ports", sql, StringComparison.Ordinal);   // ayrı tablo; eski ybt_readers tablosuna ALTER yok
        Assert.DoesNotContain("ALTER", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tcp_port", sql.Split('\n').Where(l => !l.TrimStart().StartsWith("--", StringComparison.Ordinal)).Aggregate("", (a, b) => a + b), StringComparison.Ordinal);   // veri portu değerleri korunur
        string store = File.ReadAllText(Path.Combine(ServerDir, "Admin", "PostgresAdminStore.cs"));
        Assert.Contains("FROM ybt_reader_ports p WHERE p.reader_id = ybt_readers.id), 9999)", store, StringComparison.Ordinal);   // satırsız mevcut reader = 9999
        Assert.True(Migrations.Latest >= 11);   // Revizyon 103: sonraki geçişler yalnızca ekler

        string js = File.ReadAllText(Path.Combine(ServerDir, "wwwroot", "app.js"));
        Assert.Contains("'Veri Portu', 'Kontrol Portu'", js, StringComparison.Ordinal);
        Assert.Contains("label: 'Veri portu'", js, StringComparison.Ordinal);
        Assert.Contains("label: 'Kontrol portu'", js, StringComparison.Ordinal);
        Assert.Contains("type: 'pair'", js, StringComparison.Ordinal);
        Assert.Contains("controlPort: Number(controlPort)", js, StringComparison.Ordinal);
    }
}
