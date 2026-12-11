using System.Net;
using System.Text;
using System.Text.Json;
using Timing.App;
using Timing.Clock;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace App.Tests;

/// <summary>Revizyon 71: YBT.exe ↔ merkezi sunucu — reader renk standardı, yarış aktarımı. SENTETİK veri, sahte HTTP.</summary>
public sealed class Revizyon71MerkeziYarisTests
{
    private const string Url = "http://127.0.0.1:8089";
    private const string Uid = "aaaaaaaa-0000-0000-0000-000000000001";

    private sealed class Fake(Func<HttpRequestMessage, string, (HttpStatusCode, string)> respond) : HttpMessageHandler
    {
        public List<(string Method, string Path, string Body, bool Header)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Seen.Add((request.Method.Method, request.RequestUri!.AbsolutePath, body, request.Headers.Contains("X-YBT-Istek")));
            var (code, text) = respond(request, body);
            return new HttpResponseMessage(code) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    private static CentralInventorySync Sync(TempDir dir, HttpMessageHandler handler)
    {
        var sync = new CentralInventorySync(dir.Path, null, () => handler);
        sync.Secrets.Save(Url, "ybt_test_anahtar_0123456789abcdef");
        return sync;
    }

    [Theory]
    [InlineData(true, "green", ReaderLightColor.Green)]
    [InlineData(true, "red", ReaderLightColor.Red)]
    [InlineData(true, "bilinmeyen", ReaderLightColor.Black)]
    [InlineData(false, "green", ReaderLightColor.Black)]   // eski bildirim: eski yeşil ASLA gösterilmez
    public async Task Merkezi_reader_rengi_yalnizca_guncel_bildirimden(bool current, string color, ReaderLightColor expected)
    {
        using var dir = new TempDir();
        string body = JsonSerializer.Serialize(new { computers = Array.Empty<object>(), readers = new[] { new { deviceUid = Uid, name = "R1", status = new { color, current, detail = "d" } } } });
        var r = await CentralDeviceStatus.FetchAsync(Sync(dir, new Fake((_, _) => (HttpStatusCode.OK, body))), Url);
        Assert.True(r.Ok, r.Message);
        Assert.Equal(expected, r.Readers[Uid].Light.Color);
        Assert.Equal(current, r.Readers[Uid].Current);
    }

    [Fact]
    public async Task Sunucu_hatasinda_reader_durumu_bos()
    {
        using var dir = new TempDir();
        var r = await CentralDeviceStatus.FetchAsync(Sync(dir, new Fake((_, _) => (HttpStatusCode.InternalServerError, ""))), Url);
        Assert.False(r.Ok);
        Assert.Empty(r.Readers);
    }

    [Fact]
    public async Task Yaris_aktarimi_kalici_kimlik_mesafe_ve_noktalar()
    {
        using var dir = new TempDir();
        string path = Path.Combine(dir.Path, "y", "YBT.db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string uid;
        await using (var rt = TestEvents.CreateNew(path, "Sentetik 71", DataClass.Real, new AppLog(dir.Path), new RuntimeOptions()))
        {
            Assert.NotNull(rt.BuildCentralUpload().Problem);   // mesafesiz yarış aktarılmaz
            rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
            var (u, body, problem) = rt.BuildCentralUpload();
            Assert.Null(problem);
            uid = u!;
            Assert.NotEmpty(body!.Distances);
            Assert.All(body.Distances, d => Assert.StartsWith(uid + "/d", d.Uid, StringComparison.Ordinal));
            Assert.All(body.Distances.SelectMany(d => d.Points), p =>
            {
                Assert.StartsWith(uid + "/p", p.Uid, StringComparison.Ordinal);
                Assert.Contains(p.Role, new[] { "start", "finish", "checkpoint" });
                Assert.True(p.Uid.Length <= 64);
            });
            Assert.All(body.Distances, d => Assert.Equal("finish", d.Points[^1].Role));

            var fake = new Fake((_, _) => (HttpStatusCode.OK, "{\"changed\":true}"));
            var sync = Sync(dir, fake);
            var r = await CentralRaceClient.UploadAsync(sync, Url, uid, body);
            Assert.True(r.Ok, r.Message);
            Assert.Equal(("PUT", "/api/v1/races/" + uid), (fake.Seen[0].Method, fake.Seen[0].Path));
            Assert.True(fake.Seen[0].Header);
            Assert.Contains("\"distances\":", fake.Seen[0].Body, StringComparison.Ordinal);
            Assert.Equal((true, true), await CentralRaceClient.StartedAsync(sync, Url, uid));
        }
        await using (var rt = EventRuntime.Open(path, new AppLog(dir.Path), new RuntimeOptions())) Assert.Equal(uid, rt.BuildCentralUpload().Uid);
    }

    [Fact]
    public async Task Yetkisiz_anahtar_ve_etkin_yaris_acik_hata_verir()
    {
        using var dir = new TempDir();
        var body = new CentralRaceUpload("Y", "2026-12-11", "", []);
        var forbidden = await CentralRaceClient.UploadAsync(Sync(dir, new Fake((_, _) => (HttpStatusCode.Forbidden, ""))), Url, Uid, body);
        Assert.False(forbidden.Ok);
        Assert.Contains("yetkisi yok", forbidden.Message, StringComparison.Ordinal);
        var conflict = await CentralRaceClient.UploadAsync(Sync(dir, new Fake((_, _) => (HttpStatusCode.Conflict, "{\"error\":\"Yarış etkin.\"}"))), Url, Uid, body);
        Assert.Equal("Yarış etkin.", conflict.Message);
    }

    [Fact]
    public async Task Saha_reader_merkez_rengini_ana_makine_reader_kendi_durumunu_gosterir()
    {
        using var dir = new TempDir();
        string path = Path.Combine(dir.Path, "y", "YBT.db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var rt = TestEvents.CreateNew(path, "Sentetik 71", DataClass.Real, new AppLog(dir.Path), new RuntimeOptions());
        var main = rt.SaveReader(new ReaderConfig(0, "Finish", "192.0.2.50", 10000, rt.MainFinish!.Id, false) { DeviceId = "merkezi:" + Uid });
        rt.RemoteReaderStatus = _ => new ReaderLight(ReaderLightColor.Green, "x", "y");
        // Ana makineye bağlı reader merkezden gelen yeşili KULLANMAZ: kendi bağlantısı yoksa siyahtır.
        Assert.Equal(ReaderLightColor.Black, rt.GetReaderLight(rt.Readers.Single(r => r.Config.Id == main.Config.Id)).Color);
        Assert.False(Assert.Single(rt.CentralReaderReports()).Connected);
    }
}
