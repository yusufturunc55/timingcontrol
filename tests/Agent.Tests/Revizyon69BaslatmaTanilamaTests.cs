using System.Runtime.CompilerServices;
using Ybt.Agent.Core.Service;
using Ybt.Client.Setup;

namespace Agent.Tests;

/// <summary>
/// Revizyon 69: 0.12.6 kurulumunda Agent başlatılamayınca gerçek neden kanıtla ayrılır. Sertifika güveni (0x800B0109) servis başlangıç
/// hatasından AYRI: tek başına sınıflandırmaya katılmaz. Uygulama Denetimi (4551 / 577 / CI 3077 / 3033 / 3004), Agent'ın kendi hatası,
/// zaman aşımı, IPC ayrı sınıflar. Tanılama yalnızca okur.
/// </summary>
public class Revizyon69BaslatmaTanilamaTests
{
    private static ServiceStatusInfo Status(ServiceRunState s, int win32 = 0, int specific = 0) => new(s, 0, win32, specific, null);
    private static readonly DirectLaunchResult DirectOk = new(true, 0, null, "0.12.6", null);
    private static CodeIntegrityBlock Ci(int id) => new(id, DateTime.UtcNow, @"\Device\HarddiskVolume3\Program Files\YBT Client\Agent\YBT.Agent.exe", null, null, "VerifiedAndReputableDesktop");

    [Fact]
    public void Uygulama_denetimi_engeli_once_gelir()
    {
        Assert.Equal(StartFailureKind.ApplicationControl, StartFailureDiagnosis.Classify(DirectOk, Status(ServiceRunState.Stopped, 1066, 4), [Ci(3077)], false, false));
        Assert.Equal(StartFailureKind.ApplicationControl, StartFailureDiagnosis.Classify(DirectOk, Status(ServiceRunState.Stopped), [Ci(3033)], false, false));
        Assert.Equal(StartFailureKind.ApplicationControl,
            StartFailureDiagnosis.Classify(new DirectLaunchResult(false, null, StartFailureDiagnosis.ErrorIntegrityPolicyViolation, "", "engellendi"), null, [], false, false));
        Assert.Equal(StartFailureKind.ApplicationControl, StartFailureDiagnosis.Classify(null, Status(ServiceRunState.Stopped, 577), [], false, false));
    }

    [Fact]
    public void Program_calisiyor_servis_kendi_hatasini_verdi()
    {
        Assert.Equal(StartFailureKind.AgentError, StartFailureDiagnosis.Classify(DirectOk, Status(ServiceRunState.Stopped, 1066, 4), [], false, false));
        Assert.Equal(StartFailureKind.AgentError, StartFailureDiagnosis.Classify(DirectOk, Status(ServiceRunState.Stopped, 1067), [], false, false));
    }

    [Fact]
    public void Zaman_asimi_ve_IPC_ayri()
    {
        Assert.Equal(StartFailureKind.Timeout, StartFailureDiagnosis.Classify(DirectOk, Status(ServiceRunState.StartPending), [], true, false));
        Assert.Equal(StartFailureKind.Timeout, StartFailureDiagnosis.Classify(DirectOk, Status(ServiceRunState.Stopped, 1053), [], false, false));
        Assert.Equal(StartFailureKind.Ipc, StartFailureDiagnosis.Classify(DirectOk, Status(ServiceRunState.Running), [], false, true));
    }

    [Fact]
    public void Kanit_yoksa_neden_uydurulmaz()
    {
        Assert.Equal(StartFailureKind.Unknown, StartFailureDiagnosis.Classify(DirectOk, Status(ServiceRunState.Stopped), [], false, false));
        Assert.Equal(StartFailureKind.Unknown, StartFailureDiagnosis.Classify(null, null, [], false, false));
    }

    [Fact]
    public void Sertifika_guveni_tek_basina_baslatma_hatasi_sayilmaz()
    {
        // 0x800B0109 (güvenilmeyen kök) yalnızca imza bilgisidir; sınıflandırıcıya girdi değildir ve metinlerde "güvenilir" iddiası yoktur.
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "YBT.Client.Setup", "StartFailureDiagnosis.cs"));
        Assert.DoesNotContain("CertEUntrustedRoot", src, StringComparison.Ordinal);
        Assert.Contains("tek başına başlatma hatası DEĞİLDİR", src, StringComparison.Ordinal);
        Assert.Contains("SAC için YETMEZ", StartFailureDiagnosis.KindText(StartFailureKind.ApplicationControl), StringComparison.Ordinal);
        Assert.Contains("4551", StartFailureDiagnosis.Win32Text(4551), StringComparison.Ordinal);
    }

    [Fact]
    public void Kurulum_hata_kanitini_geri_almadan_once_toplar_ve_guvenlik_ayari_degistirmez()
    {
        string root = RepoRoot();
        string engine = File.ReadAllText(Path.Combine(root, "src", "YBT.Client.Setup", "SetupEngine.cs"));
        int collect = engine.IndexOf("StartFailureDiagnosis.Collect(", StringComparison.Ordinal);
        int rollback = engine.IndexOf("RollBack(backups, createdFiles, fresh, wasRunning);", collect, StringComparison.Ordinal);
        Assert.True(collect > 0 && rollback > collect, "tanılama geri almadan önce toplanmalı");
        Assert.Contains("TimeSpan.FromSeconds(90)", engine, StringComparison.Ordinal);
        string diag = File.ReadAllText(Path.Combine(root, "src", "YBT.Client.Setup", "StartFailureDiagnosis.cs"));
        foreach (string banned in new[] { "Registry.SetValue", "CreateSubKey", "X509Store", "wevtutil", "Set-MpPreference", "citool", "ClearLog" })
            Assert.DoesNotContain(banned, diag, StringComparison.Ordinal);
        Assert.Contains("\"--version\"", diag, StringComparison.Ordinal);
        string test = File.ReadAllText(Path.Combine(root, "tools", "client-yukseltme-testi.ps1"));
        Assert.All(test, c => Assert.True(c < 128, "yukseltme testi ASCII olmali"));
        Assert.Contains("YBTAgentTest", test, StringComparison.Ordinal);
    }

    private static string RepoRoot([CallerFilePath] string source = "")
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(source)!); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "TimingControlCenter.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("Depo kökü bulunamadı: " + source);
    }
}
