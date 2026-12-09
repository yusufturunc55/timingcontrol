using System.Runtime.CompilerServices;
using Ybt.Client.Setup;

namespace Agent.Tests;

/// <summary>
/// Revizyon 66: Smart App Control (SPOR-COM1, CodeIntegrity 3077 / 3089, YBT.Agent.exe). Yerel DLL'ler geçici klasöre çıkarılmaz, yük yalnızca
/// program klasörüne yazar, Agent başlamazsa kurulum başarılı gösterilmez ve Code Integrity engeli okunup gösterilir (yalnızca okur).
/// </summary>
public sealed class Revizyon66SmartAppControlTests
{
    [Theory]
    [InlineData("YBT.Client.exe", true)]
    [InlineData("Agent/YBT.Agent.exe", true)]
    [InlineData("e_sqlite3.dll", true)]
    [InlineData("Agent/e_sqlite3.dll", true)]
    [InlineData("wpfgfx_cor3.dll", true)]
    [InlineData("../evil.dll", false)]
    [InlineData("Agent/../../evil.dll", false)]
    [InlineData("Agent/sub/x.dll", false)]
    [InlineData("Baska/x.dll", false)]
    [InlineData("C:/Windows/x.dll", false)]
    [InlineData("readme.txt", false)]
    [InlineData("kurulum.ps1", false)]
    [InlineData("", false)]
    [InlineData("Agent/", false)]
    public void Yuk_yalnizca_program_klasorune_exe_dll_yazar(string rel, bool allowed) =>
        Assert.Equal(allowed, SetupEngine.IsAllowedPayloadPath(rel));

    [Fact]
    public void Code_Integrity_3077_olayi_ayristirilir_ve_klasor_disi_olay_alinmaz()
    {
        string folder = @"C:\Program Files\YBT Client";
        string xml = Event(3077, @"\Device\HarddiskVolume3\Program Files\YBT Client\Agent\YBT.Agent.exe", @"\Device\HarddiskVolume3\Windows\System32\services.exe",
            "VerifiedAndReputableDesktop");
        var b = CodeIntegrityLog.Parse(3077, DateTime.UtcNow, xml, folder);
        Assert.NotNull(b);
        Assert.Equal(@"C:\Program Files\YBT Client\Agent\YBT.Agent.exe", b!.LocalFile);
        Assert.Equal("VerifiedAndReputableDesktop", b.Policy);
        string text = b.Describe();
        Assert.Contains("YBT.Agent.exe engellendi (olay 3077)", text);
        Assert.Contains("VerifiedAndReputableDesktop", text);
        Assert.Contains("services.exe", text);

        // Başka programın engeli bu kurulumun nedeni olarak gösterilmez.
        Assert.Null(CodeIntegrityLog.Parse(3077, DateTime.UtcNow, Event(3077, @"\Device\HarddiskVolume3\Program Files\Baska\a.exe", null, "X"), folder));
        // "YBT Client 2" gibi adı benzer klasör de alınmaz.
        Assert.Null(CodeIntegrityLog.ToLocal(@"\Device\HarddiskVolume3\Program Files\YBT Client 2\a.dll", folder));
        Assert.Equal(@"C:\Program Files\YBT Client\e_sqlite3.dll", CodeIntegrityLog.ToLocal(@"C:\Program Files\YBT Client\e_sqlite3.dll", folder));
    }

    [Fact]
    public void Code_Integrity_gunlugu_okunabilir_ya_da_sessizce_bos_doner()
    {
        // Gerçek günlük yalnızca OKUNUR; bu klasör için olay yoktur (engel uydurulmaz).
        var blocks = CodeIntegrityLog.BlocksSince(DateTime.UtcNow.AddMinutes(-5), Path.Combine(Path.GetTempPath(), "ybt-r66-" + Guid.NewGuid().ToString("N")));
        Assert.Empty(blocks);
    }

    [Fact]
    public void Paketleme_yerel_DLL_leri_gecici_klasore_cikarmaz_ve_butun_yuku_imzalar()
    {
        string root = RepoRoot();
        string pack = File.ReadAllText(Path.Combine(root, "tools", "client-paketle.ps1"));
        Assert.Contains("IncludeNativeLibrariesForSelfExtract=false", pack);
        Assert.DoesNotContain("IncludeNativeLibrariesForSelfExtract=true", pack);
        Assert.Contains("onceden imzali, korundu", pack);          // geçerli Microsoft / üçüncü taraf imzası yeniden imzalanmaz
        Assert.Contains("Get-AuthenticodeSignature", pack);
        Assert.Contains("imza-raporu.txt", pack);
        // Setup tek dosya dağıtılır ve SQLite kullanmaz (e_sqlite3.dll Setup ile dağıtılmaz → yüklenmemeli).
        foreach (var f in Directory.GetFiles(Path.Combine(root, "src", "YBT.Client.Setup"), "*.cs"))
        {
            string src = File.ReadAllText(f);
            Assert.DoesNotContain("LocalStore", src);
            Assert.DoesNotContain("Sqlite", src, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Agent_baslamazsa_kurulum_basarili_gosterilmez_ve_geri_alinir()
    {
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "YBT.Client.Setup", "SetupEngine.cs"));
        int start = src.IndexOf("ServiceControl.Start(_o.ServiceName);", StringComparison.Ordinal);
        int fail = src.IndexOf("throw new SetupException($\"KURULUM BAŞARISIZ", StringComparison.Ordinal);
        int done = src.IndexOf("Say(\"Kurulum tamamlandı.\");", StringComparison.Ordinal);
        int launch = src.IndexOf("if (_o.Launch) LaunchClient();", StringComparison.Ordinal);
        Assert.True(start > 0 && fail > start && done > fail && launch > done, "başlatma → başarısızlıkta istisna → ancak sonra 'tamamlandı' ve Client açılışı");
        Assert.Contains("RollBack(backups, createdFiles, fresh, wasRunning);", src);
        // Revizyon 69: Code Integrity okuması başlatma tanılamasına taşındı (SetupEngine → StartFailureDiagnosis.Collect).
        Assert.Contains("StartFailureDiagnosis.Collect(", src);
        Assert.Contains("CodeIntegrityLog.BlocksSince(", File.ReadAllText(Path.Combine(RepoRoot(), "src", "YBT.Client.Setup", "StartFailureDiagnosis.cs")));
        // Windows güvenlik ayarlarına dokunan komut / API yok.
        foreach (var banned in new[] { "Set-MpPreference", "Add-MpPreference", "VerifiedAndReputablePolicyState", "citool", "Zone.Identifier", "manage-bde" })
            Assert.DoesNotContain(banned, src, StringComparison.OrdinalIgnoreCase);
    }

    private static string Event(int id, string file, string? process, string policy) =>
        $"""
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
          <System><EventID>{id}</EventID></System>
          <EventData>
            <Data Name="File Name">{file}</Data>
            <Data Name="Process Name">{process}</Data>
            <Data Name="PolicyName">{policy}</Data>
          </EventData>
        </Event>
        """;

    private static string RepoRoot([CallerFilePath] string source = "")
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(source)!); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "TimingControlCenter.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("Depo kökü bulunamadı: " + source);
    }
}
