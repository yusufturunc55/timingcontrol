using System.Runtime.CompilerServices;

namespace Agent.Tests;

/// <summary>
/// Revizyon 99: yeni Client kurulduğunda eski Agent'ın yanlışlıkla çalışmaya devam etmemesi. Kurulum servis durduktan sonra BU klasörden
/// çalışan Agent süreci kalırsa bekler / sonlandırır / kapanmazsa durur; başlangıçtan sonra IPC ile sürüm doğrulaması (Revizyon 62) sürer.
/// Gerçek kurulum (yönetici) bu testte YAPILMAZ — kaynak taraması.
/// </summary>
public class Revizyon99KurulumTests
{
    private static string RepoRoot([CallerFilePath] string source = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", ".."));

    [Fact]
    public void Kurulum_eski_Agent_surecini_durdurur_yalnizca_kendi_klasorundekine_dokunur_ve_surumu_dogrular()
    {
        string engine = File.ReadAllText(Path.Combine(RepoRoot(), "src", "YBT.Client.Setup", "SetupEngine.cs"));
        int stop = engine.IndexOf("StopService();\n            CloseClients();\n            EnsureOldAgentStopped();", StringComparison.Ordinal);
        int files = engine.IndexOf("// 3) Program dosyaları", StringComparison.Ordinal);
        Assert.True(stop > 0 && stop < files, "eski Agent denetimi dosyalar değiştirilmeden ÖNCE yapılmalı");
        Assert.Contains("GetProcessesByName(\"YBT.Agent\")", engine, StringComparison.Ordinal);
        Assert.Contains("path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)", engine, StringComparison.Ordinal);
        Assert.Contains("Eski YBT Agent süreci kapanmadı", engine, StringComparison.Ordinal);
        Assert.Contains("agentReply != Version", engine, StringComparison.Ordinal);   // başlayan Agent yeni sürüm değilse kurulum başarısız
    }
}
