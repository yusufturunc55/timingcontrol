using System.Net;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Ybt.Agent.Core;
using Ybt.Agent.Core.Security;

namespace Agent.Tests;

/// <summary>Revizyon 62: kimlik, yapılandırma, adres kuralı, sağlık denetimi, yerel depo, anahtar saklama, klasör izinleri.</summary>
public sealed class AgentCoreTests
{
    // ===================================================================== kimlik

    [Fact]
    public void Kimlik_kalici_ad_ve_IP_den_bagimsiz()
    {
        using var t = new TempRoot();
        var m = new FakeMachine();
        var first = AgentIdentityStore.LoadOrCreate(t.Paths, m);
        Assert.Equal(AgentIdentityState.Created, first.State);
        Guid id = first.Identity!.AgentId;
        Assert.NotEqual(Guid.Empty, id);

        // Bilgisayar adı ve IP değişti (yeniden başlatma / güncelleme sonrası): kimlik aynı.
        m.ComputerName = "SPOR-COM9";
        m.Ip = "10.0.0.77";
        var again = AgentIdentityStore.LoadOrCreate(t.Paths, m);
        Assert.Equal(AgentIdentityState.Loaded, again.State);
        Assert.Equal(id, again.Identity!.AgentId);
        // Dosyada MachineGuid'in kendisi yok (yalnızca özet), ad / IP kimliğe girmez.
        string json = File.ReadAllText(t.Paths.IdentityFile);
        Assert.DoesNotContain(m.MachineGuid!, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("10.0.0.77", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Farkli_kurulumlar_farkli_kimlik_paket_kimlik_tasimaz()
    {
        using var a = new TempRoot();
        using var b = new TempRoot();
        var m = new FakeMachine();
        Assert.NotEqual(AgentIdentityStore.LoadOrCreate(a.Paths, m).Identity!.AgentId, AgentIdentityStore.LoadOrCreate(b.Paths, m).Identity!.AgentId);
    }

    [Fact]
    public void Klonlanmis_bilgisayar_tespit_edilir_kimlik_degistirilmez()
    {
        using var t = new TempRoot();
        var created = AgentIdentityStore.LoadOrCreate(t.Paths, new FakeMachine(guid: "aaaaaaaa-0000-0000-0000-000000000001"));
        string before = File.ReadAllText(t.Paths.IdentityFile);
        var clone = AgentIdentityStore.LoadOrCreate(t.Paths, new FakeMachine(guid: "bbbbbbbb-0000-0000-0000-000000000002"));
        Assert.Equal(AgentIdentityState.CloneSuspected, clone.State);
        Assert.Equal(created.Identity!.AgentId, clone.Identity!.AgentId);
        Assert.Equal(before, File.ReadAllText(t.Paths.IdentityFile));
    }

    [Fact]
    public void Bozuk_kimlik_dosyasinin_uzerine_yazilmaz()
    {
        using var t = new TempRoot();
        Directory.CreateDirectory(t.Paths.Config);
        File.WriteAllText(t.Paths.IdentityFile, "{bozuk");
        var r = AgentIdentityStore.LoadOrCreate(t.Paths, new FakeMachine());
        Assert.Equal(AgentIdentityState.Corrupt, r.State);
        Assert.Null(r.Identity);
        Assert.Equal("{bozuk", File.ReadAllText(t.Paths.IdentityFile));
    }

    // ===================================================================== adres kuralı

    [Theory]
    [InlineData("https://ybt.ornek.com", false, true)]
    [InlineData("https://ybt.ornek.com/", true, true)]
    [InlineData("http://127.0.0.1:8088", false, false)] // HTTP yalnızca açık geliştirme izniyle
    [InlineData("http://127.0.0.1:8088", true, true)]
    [InlineData("http://localhost:8088", true, true)]
    [InlineData("http://192.168.1.50:8088", true, true)]
    [InlineData("http://10.1.2.3:8088", true, true)]
    [InlineData("http://172.20.0.5:8088", true, true)]
    [InlineData("http://172.32.0.5:8088", true, false)] // özel aralık dışı
    [InlineData("http://YBT-SUNUCU:8088", true, true)] // noktasız yerel ad
    [InlineData("http://ybt.ornek.com:8088", true, false)] // internet adı
    [InlineData("http://93.184.216.34:8088", true, false)] // genel IP
    [InlineData("https://kullanici:parola@ybt.ornek.com", false, false)]
    [InlineData("https://ybt.ornek.com/?a=1", false, false)]
    [InlineData("ftp://ybt.ornek.com", false, false)]
    [InlineData("ybt.ornek.com", false, false)]
    [InlineData("", false, false)]
    public void Sunucu_adresi_kurali(string url, bool allowHttp, bool valid)
    {
        var r = ServerAddressPolicy.Check(url, allowHttp);
        Assert.Equal(valid, r.Valid);
        if (valid) Assert.False(r.Normalized.EndsWith('/'));
        else Assert.False(string.IsNullOrWhiteSpace(r.Problem));
    }

    // ===================================================================== yapılandırma

    [Fact]
    public void Yapilandirma_kalici_bozuk_dosya_korunur_gizli_alan_yok()
    {
        using var t = new TempRoot();
        t.Paths.EnsureFolders();
        var c = new AgentConfig { ServerUrl = "https://ybt.ornek.com/", HealthIntervalSeconds = 5 };
        AgentConfigStore.Save(t.Paths, c, previousCorrupt: false);
        var back = AgentConfigStore.Load(t.Paths);
        Assert.Null(back.Problem);
        Assert.Equal("https://ybt.ornek.com", back.Config.ServerUrl);
        Assert.Equal(15, back.Config.HealthIntervalSeconds);

        File.WriteAllText(t.Paths.ConfigFile, "{bozuk");
        var bad = AgentConfigStore.Load(t.Paths);
        Assert.NotNull(bad.Problem);
        AgentConfigStore.Save(t.Paths, bad.Config, previousCorrupt: true);
        Assert.Single(Directory.GetFiles(t.Paths.Config, "agent.json.bozuk-*"));

        // Yapılandırmada parola / anahtar / belirteç alanı YOK.
        Assert.DoesNotContain(typeof(AgentConfig).GetProperties(), p =>
            p.Name.Contains("Password", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("Key", StringComparison.OrdinalIgnoreCase)
            || p.Name.Contains("Secret", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("Token", StringComparison.OrdinalIgnoreCase));
    }

    // ===================================================================== sağlık denetimi

    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode code, object body) =>
        new(code) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    [Fact]
    public async Task Saglik_hazir_hazir_degil_ybt_degil_erisilemez()
    {
        var ready = new Fake(r => r.RequestUri!.AbsolutePath.EndsWith("/health/live", StringComparison.Ordinal)
            ? Json(HttpStatusCode.OK, new { status = "live", version = "0.12.0" })
            : Json(HttpStatusCode.OK, new { status = "ready" }));
        var h = await ServerHealth.CheckAsync("https://ybt.ornek.com", false, TimeSpan.FromSeconds(2), ready);
        Assert.Equal(ServerHealthState.Ready, h.State);
        Assert.Equal("0.12.0", h.ServerVersion);
        Assert.Equal("https://ybt.ornek.com/health/ready", ready.Requests[0].RequestUri!.ToString());
        Assert.Null(ready.Requests[0].Headers.Authorization); // kimlik bilgisi gönderilmez

        var notReady = new Fake(_ => Json(HttpStatusCode.ServiceUnavailable, new { status = "not-ready" }));
        Assert.Equal(ServerHealthState.NotReady, (await ServerHealth.CheckAsync("https://ybt.ornek.com", false, TimeSpan.FromSeconds(2), notReady)).State);

        var html = new Fake(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>router</html>") });
        Assert.Equal(ServerHealthState.NotYbtServer, (await ServerHealth.CheckAsync("https://ybt.ornek.com", false, TimeSpan.FromSeconds(2), html)).State);

        Assert.Equal(ServerHealthState.NotConfigured, (await ServerHealth.CheckAsync("", false, TimeSpan.FromSeconds(2))).State);
        Assert.Equal(ServerHealthState.InvalidAddress, (await ServerHealth.CheckAsync("http://ybt.ornek.com", true, TimeSpan.FromSeconds(2))).State);
        Assert.Equal(ServerHealthState.InvalidAddress, (await ServerHealth.CheckAsync("http://127.0.0.1:8088", false, TimeSpan.FromSeconds(2))).State);
    }

    [Fact]
    public async Task Saglik_kapali_sunucu_gercek_baglanti_erisilemez()
    {
        int port = TestPorts.ClosedPort();
        var h = await ServerHealth.CheckAsync($"http://127.0.0.1:{port}", true, TimeSpan.FromSeconds(3));
        Assert.Equal(ServerHealthState.Unreachable, h.State);
        Assert.False(h.Ready);
    }

    // ===================================================================== yerel depo

    [Fact]
    public void Yerel_depo_olusur_yeniden_acilinca_korunur_kayit_uydurulmaz()
    {
        using var t = new TempRoot();
        var store = new LocalStore(t.Paths);
        var info = store.Initialize();
        Assert.True(info.Ready, info.Message);
        Assert.Equal(LocalStore.SchemaVersion, info.SchemaVersion);
        long size = new FileInfo(t.Paths.Database).Length;
        var again = new LocalStore(t.Paths).Initialize();
        Assert.True(again.Ready);
        Assert.True(new FileInfo(t.Paths.Database).Length >= size);
        using var c = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + t.Paths.Database + ";Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM chip_reads;";
        Assert.Equal(0L, (long)cmd.ExecuteScalar()!);
    }

    // ===================================================================== anahtar ve izinler

    [Fact]
    public void Cihaz_anahtari_sifreli_saklanir()
    {
        using var t = new TempRoot();
        var store = new DeviceKeyStore(t.Paths);
        Assert.Null(store.Load());
        const string secret = "ybt-cihaz-anahtari-deneme-0123456789";
        store.Save(secret);
        Assert.DoesNotContain(secret, Encoding.UTF8.GetString(File.ReadAllBytes(store.File)), StringComparison.Ordinal);
        Assert.Equal(secret, store.Load());
        Assert.False(File.Exists(t.Paths.ConfigFile)); // anahtar yapılandırma dosyasına yazılmaz
    }

    [Fact]
    public void Klasor_izinleri_kalitim_kesik_kullanicilar_yazamaz_servis_yazar()
    {
        var service = WindowsIdentity.GetCurrent().User!; // testte servis SID'i yerine
        var sec = FolderAcl.Build(service);
        Assert.True(sec.AreAccessRulesProtected);
        var rules = sec.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        var broad = new[] { WellKnownSidType.BuiltinUsersSid, WellKnownSidType.WorldSid, WellKnownSidType.AuthenticatedUserSid, WellKnownSidType.InteractiveSid }
            .Select(s => new SecurityIdentifier(s, null));
        Assert.DoesNotContain(rules, r => broad.Contains((SecurityIdentifier)r.IdentityReference));
        Assert.Contains(rules, r => (SecurityIdentifier)r.IdentityReference == new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null) && r.FileSystemRights == FileSystemRights.FullControl);
        Assert.Contains(rules, r => (SecurityIdentifier)r.IdentityReference == new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) && r.FileSystemRights == FileSystemRights.FullControl);
        var svc = Assert.Single(rules, r => (SecurityIdentifier)r.IdentityReference == service);
        Assert.True(svc.FileSystemRights.HasFlag(FileSystemRights.Modify));
        Assert.False(svc.FileSystemRights.HasFlag(FileSystemRights.ChangePermissions));
    }
}
