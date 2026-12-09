using System.Runtime.CompilerServices;
using System.Security.Cryptography.X509Certificates;
using Ybt.Agent.Core.Security;

namespace Agent.Tests;

/// <summary>
/// Revizyon 67: kurum içi (kendinden imzalı) kod imzalama sertifikası. Depoda YALNIZCA genel anahtar (sertifika\YBT-CodeSigning.cer);
/// özel anahtar / PFX / parola depoya, kurulum paketine ve teslim klasörüne girmez. İmza kalite kapısında zorunlu ve doğrulanır;
/// "geçerli imza" ile "güvenilir yayıncı" ayrı raporlanır; Windows güvenlik ayarlarına / güven depolarına dokunulmaz.
/// </summary>
public sealed class Revizyon67KurumIciImzaTests
{
    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public void Depodaki_sertifika_yalnizca_genel_anahtar_RSA3072_SHA256_kod_imzalama_ve_CA_degil()
    {
        string path = Path.Combine(RepoRoot(), "sertifika", "YBT-CodeSigning.cer");
        Assert.True(File.Exists(path), "sertifika\\YBT-CodeSigning.cer yok");
        using var c = X509CertificateLoader.LoadCertificateFromFile(path);
        Assert.False(c.HasPrivateKey);
        Assert.Equal(c.Subject, c.Issuer);   // kendinden imzalı (kurum içi) — ticari gibi gösterilmez
        Assert.Contains("YBT", c.Subject);
        using (var rsa = c.GetRSAPublicKey()) Assert.True(rsa!.KeySize >= 3072, $"anahtar {rsa.KeySize} bit");
        Assert.Equal("1.2.840.113549.1.1.11", c.SignatureAlgorithm.Value);   // sha256RSA
        var eku = c.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single();
        Assert.Equal(["1.3.6.1.5.5.7.3.3"], eku.EnhancedKeyUsages.Cast<System.Security.Cryptography.Oid>().Select(o => o.Value!).ToArray());
        var bc = c.Extensions.OfType<X509BasicConstraintsExtension>().Single();
        Assert.False(bc.CertificateAuthority);
        Assert.True(c.NotAfter > DateTime.Now, "kurum içi sertifikanın süresi dolmuş — tools\\sertifika-olustur.ps1 -Yenile");
    }

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public void Depoda_ozel_anahtar_dosyasi_yok_ve_gitignore_engeller()
    {
        string root = RepoRoot();
        string[] banned = [".pfx", ".p12", ".pvk", ".key", ".snk"];
        var found = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}dist{Path.DirectorySeparatorChar}"))
            .Where(f => banned.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
        Assert.Empty(found);
        string ignore = File.ReadAllText(Path.Combine(root, ".gitignore"));
        foreach (var ext in new[] { "*.pfx", "*.p12", "*.pvk", "*.key" }) Assert.Contains(ext, ignore);
    }

    [Fact]
    public void Imza_betigi_kurum_ici_kipte_zorunlu_SHA256_ve_gecerli_imza_ile_guven_ayri()
    {
        string root = RepoRoot();
        string imza = File.ReadAllText(Path.Combine(root, "tools", "imza.ps1"));
        Assert.Contains("sertifika\\YBT-CodeSigning.cer", imza);
        Assert.Contains("$c.Mode = 'KurumIci'", imza);
        Assert.Contains("$c.Required = $true", imza);
        Assert.Contains("HashAlgorithm = 'SHA256'", imza);
        Assert.Contains("HashMismatch", imza);
        Assert.Contains("TrustedHere", imza);
        Assert.Contains("GUVENMIYOR", imza);
        Assert.Contains("'2.16.840.1.101.3.4.2.1'", imza);   // özet imzadan (PKCS#7) okunur
        // Ticari kipte kendinden imzalı sertifika hâlâ reddedilir.
        Assert.Contains("ticari kipte kendinden imzali sertifika kabul edilmez", imza);

        string olustur = File.ReadAllText(Path.Combine(root, "tools", "sertifika-olustur.ps1"));
        Assert.Contains("-KeyExportPolicy NonExportable", olustur);
        Assert.Contains("-KeyLength 3072", olustur);
        Assert.Contains("-HashAlgorithm SHA256", olustur);
        Assert.Contains("ca=false", olustur);
        Assert.Contains("yeniden uretilmez", olustur);

        string derle = File.ReadAllText(Path.Combine(root, "derle.ps1"));
        Assert.Contains("tools\\client-teslim.ps1", derle);
        Assert.Contains("C:\\YBT-Client-Deploy", derle);
        Assert.DoesNotContain("sertifika-olustur.ps1", derle);   // kalite kapısı sertifika ÜRETMEZ (her sürüm aynı sertifika)

        string teslim = File.ReadAllText(Path.Combine(root, "tools", "client-teslim.ps1"));
        Assert.Contains("'.pfx', '.p12', '.pvk', '.key'", teslim);
        Assert.Contains("$cer.HasPrivateKey", teslim);
        Assert.Contains("SHA256SUMS.txt", teslim);
        Assert.Contains("imza-dogrulama-raporu.txt", teslim);

        string denetim = File.ReadAllText(Path.Combine(root, "tools", "guvenlik-denetimi.ps1"));
        Assert.Contains("beklenmeyen imzalayan", denetim);
    }

    [Fact]
    public void Imza_betikleri_ozel_anahtar_disa_aktarmaz_guven_deposuna_ve_guvenlik_ayarina_dokunmaz()
    {
        string root = RepoRoot();
        foreach (var name in new[] { "imza.ps1", "sertifika-olustur.ps1", "client-teslim.ps1", "client-paketle.ps1", "guvenlik-denetimi.ps1" })
        {
            string src = File.ReadAllText(Path.Combine(root, "tools", name));
            foreach (var banned in new[] { "Export-PfxCertificate", "Export('Pfx')", "Import-Certificate", "Import-PfxCertificate", "certutil", "LocalMachine\\Root",
                         "LocalMachine\\TrustedPublisher", "Set-MpPreference", "Add-MpPreference", "VerifiedAndReputablePolicyState", "citool", "Zone.Identifier", "-Password" })
                Assert.False(src.Contains(banned, StringComparison.OrdinalIgnoreCase), $"{name}: '{banned}'");
        }
    }

    [Fact]
    public void Guvenilmeyen_kok_kodu_ayri_aciklanir()
    {
        Assert.Equal(0x800B0109u, Authenticode.CertEUntrustedRoot);
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "YBT.Agent.Core", "Security", "Authenticode.cs"));
        Assert.Contains("code == CertEUntrustedRoot", src);
        Assert.Contains("GÜVENMİYOR", src);
    }

    [Fact]
    public void Kurulum_kilavuzu_SAC_sinirini_ve_yetkilendirmeyi_acikca_yazar()
    {
        string doc = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "CLIENT_KURULUM.md"));
        Assert.Contains("Geçerli imza ≠ güvenilir yayıncı", doc);
        Assert.Contains("SPOR-COM1", doc);
        Assert.Contains("Kurumsal yetkilendirme", doc);
        Assert.Contains("ayrı bir kanaldan", doc);
        Assert.Contains("Büyük olasılıkla ENGELLENİR", doc);
    }

    [Fact]
    public void Kurulum_konsol_penceresi_ve_EH_sorusu_acmaz_UAC_atlatilmaz()
    {
        string root = RepoRoot();
        string prog = File.ReadAllText(Path.Combine(root, "src", "YBT.Client.Setup", "Program.cs"));
        Assert.DoesNotContain("(E/H)", prog);
        Assert.DoesNotContain("Console.ReadLine", prog);
        Assert.DoesNotContain("İMZALANMAMIŞTIR", prog);   // imza durumu artık Windows doğrulamasından yazılır
        Assert.Contains("Authenticode.Describe(Environment.ProcessPath!)", prog);
        Assert.Contains("new SetupWindow(", prog);
        string csproj = File.ReadAllText(Path.Combine(root, "src", "YBT.Client.Setup", "YBT.Client.Setup.csproj"));
        Assert.Contains("<OutputType>WinExe</OutputType>", csproj);
        // Yönetici yetkisi Windows izin penceresiyle (UAC) istenir; manifest değişmedi.
        Assert.Contains("requireAdministrator", File.ReadAllText(Path.Combine(root, "src", "YBT.Client.Setup", "app.manifest")));
    }

    [Fact]
    public void Client_acilista_soru_sormadan_baglanir_yonetici_izni_acmaz()
    {
        string app = File.ReadAllText(Path.Combine(RepoRoot(), "src", "YBT.Client", "App.xaml.cs"));
        int start = app.IndexOf("private static async Task AutoConnectAsync()", StringComparison.Ordinal);
        Assert.True(start > 0);
        int end = app.IndexOf("private async Task RunSetupWizardAsync()", start, StringComparison.Ordinal);
        string body = app[start..end];
        Assert.Contains("ServiceControl.Start(Options.ServiceName)", body);   // Client'ın kendi yetkisiyle
        Assert.DoesNotContain("RunElevated", body);                           // UAC kendiliğinden açılmaz
        Assert.DoesNotContain("MessageBox", body);                            // soru yok
        Assert.Contains("TestServerAsync(null, false)", body);                // kayıtlı sunucuya hemen denetim
        Assert.Contains("await AutoConnectAsync();", app);
        Assert.Contains("<OutputType>WinExe</OutputType>", File.ReadAllText(Path.Combine(RepoRoot(), "src", "YBT.Client", "YBT.Client.csproj")));
    }

    private static string RepoRoot([CallerFilePath] string source = "")
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(source)!);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "TimingControlCenter.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("depo kökü bulunamadı");
    }
}
