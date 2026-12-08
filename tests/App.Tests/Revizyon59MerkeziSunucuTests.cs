using System.Net;
using System.Text;
using Timing.App;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 59: YBT.exe merkezi sunucu adresi — sabit kodlanmaz (varsayılan boş), yalnızca http / https tam adres, kimlik bilgisi içeremez;
/// bağlantı denetimi salt okunur GET /health/ready ve yalnızca "ready" yanıtında hazır; sunucuya ulaşılamaması zamanlamayı etkilemez.
/// </summary>
public sealed class Revizyon59MerkeziSunucuTests
{
    [Fact]
    public void Varsayilan_adres_bos_ve_kodda_sabit_sunucu_adresi_yok()
    {
        Assert.Equal("", new AppSettings().CentralServerUrl);
        Assert.True(CentralServer.TryParse("", out var none, out var problem));
        Assert.Null(none);
        Assert.Null(problem);
    }

    [Theory]
    [InlineData("http://127.0.0.1:8088", "http://127.0.0.1:8088")]
    [InlineData("  http://127.0.0.1:8088/  ", "http://127.0.0.1:8088")]
    [InlineData("https://ybt.ornek.yerel", "https://ybt.ornek.yerel")]
    [InlineData("http://localhost:8089/ybt/", "http://localhost:8089/ybt")]
    public void Gecerli_adres_normallestirilir(string text, string expected)
    {
        Assert.True(CentralServer.TryParse(text, out var address, out _));
        Assert.Equal(expected, CentralServer.Normalize(address));
        Assert.EndsWith("/health/ready", CentralServer.ReadyUrl(address!).AbsolutePath);
    }

    [Theory]
    [InlineData("127.0.0.1:8088")]
    [InlineData("ftp://127.0.0.1")]
    [InlineData("http://kullanici:parola@127.0.0.1:8088")]
    [InlineData("http://127.0.0.1:8088/?anahtar=1")]
    [InlineData("http://127.0.0.1:8088/#x")]
    [InlineData("sunucu")]
    public void Gecersiz_adres_reddedilir(string text)
    {
        Assert.False(CentralServer.TryParse(text, out var address, out var problem));
        Assert.Null(address);
        Assert.False(string.IsNullOrEmpty(problem));
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string body) => new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task Denetim_salt_okunur_ve_yalnizca_ready_yanitinda_hazir()
    {
        CentralServer.TryParse("http://127.0.0.1:8088", out var address, out _);
        var ok = new Handler(_ => Json(HttpStatusCode.OK, "{\"status\":\"ready\",\"database\":{},\"schema\":{}}"));
        var result = await CentralServer.CheckAsync(address!, TimeSpan.FromSeconds(2), ok);
        Assert.True(result.Ready);
        var req = Assert.Single(ok.Requests);
        Assert.Equal(HttpMethod.Get, req.Method);
        Assert.Equal("http://127.0.0.1:8088/health/ready", req.RequestUri!.ToString());
        Assert.Null(req.Headers.Authorization);
        Assert.Null(req.Content);
        Assert.DoesNotContain("çevrimiçi", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("online", result.Message, StringComparison.OrdinalIgnoreCase);

        var notReady = await CentralServer.CheckAsync(address!, TimeSpan.FromSeconds(2), new Handler(_ => Json(HttpStatusCode.ServiceUnavailable, "{\"status\":\"not-ready\"}")));
        Assert.False(notReady.Ready);
        Assert.Contains("veritabanı", notReady.Message);

        var proxy = await CentralServer.CheckAsync(address!, TimeSpan.FromSeconds(2), new Handler(_ => Json(HttpStatusCode.BadGateway, "{\"error\":\"x\"}")));
        Assert.False(proxy.Ready);

        // Başka bir web sunucusunun 200 yanıtı YBT.Server sayılmaz.
        var other = await CentralServer.CheckAsync(address!, TimeSpan.FromSeconds(2), new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html></html>") }));
        Assert.False(other.Ready);

        var down = await CentralServer.CheckAsync(address!, TimeSpan.FromSeconds(2), new Handler(_ => throw new HttpRequestException("bağlantı reddedildi")));
        Assert.False(down.Ready);
        Assert.Contains("ulaşılamadı", down.Message);
    }

    [Fact]
    public void Ayar_json_icinde_saklanir_ve_eski_dosyada_bos()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ybt-r59-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string file = Path.Combine(dir, "ayarlar.json");
            File.WriteAllText(file, "{\"Language\":\"tr\"}");
            var old = AppSettings.Load(file);
            Assert.Equal("", old.CentralServerUrl);
            old.CentralServerUrl = "http://127.0.0.1:8088";
            old.Save(file);
            Assert.Equal("http://127.0.0.1:8088", AppSettings.Load(file).CentralServerUrl);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
