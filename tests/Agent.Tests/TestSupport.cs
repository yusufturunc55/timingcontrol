using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Ybt.Agent.Core;

namespace Agent.Tests;

/// <summary>Geçici klasör (test sonunda silinir).</summary>
public sealed class TempRoot : IDisposable
{
    public TempRoot() => Directory.CreateDirectory(Path);

    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ybt-agent-test-" + Guid.NewGuid().ToString("N"));

    public AgentPaths Paths => new(Path);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // Kapanmamış bir dosya varsa test klasörü TEMP'te kalır; test sonucu etkilenmez.
        }
    }
}

/// <summary>Sahte bilgisayar bilgisi (ad / IP / MachineGuid testte değiştirilir).</summary>
public sealed class FakeMachine(string name = "SPOR-COM1", string? guid = "11111111-2222-3333-4444-555555555555", string ip = "192.168.1.21") : IMachineInfo
{
    public string ComputerName { get; set; } = name;
    public string? MachineGuid { get; set; } = guid;
    public string Ip { get; set; } = ip;
    public TimeSpan Uptime => TimeSpan.FromHours(5);
    public IReadOnlyList<NetworkAddress> Addresses() => [new("Ethernet", Ip, false)];
}

public static class TestPorts
{
    /// <summary>Dinlemeyen (kapalı) yerel port.</summary>
    public static int ClosedPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}

/// <summary>Derlenmiş YBT.Agent.exe (gerçek süreç testleri).</summary>
public static class AgentExe
{
    public static string Path
    {
        get
        {
            string bin = AppContext.BaseDirectory;
            // UseArtifactsOutput: <artifacts>\bin\Agent.Tests\<yapılandırma>\ → <artifacts>\bin\YBT.Agent\<yapılandırma>_win-x64\YBT.Agent.exe
            var config = new DirectoryInfo(bin.TrimEnd('\\')).Name;
            string candidate = System.IO.Path.GetFullPath(System.IO.Path.Combine(bin, "..", "..", "YBT.Agent", config + "_win-x64", "YBT.Agent.exe"));
            if (File.Exists(candidate)) return candidate;
            throw new FileNotFoundException("YBT.Agent.exe bulunamadı (önce derleyin): " + candidate);
        }
    }

    public static Process StartConsole(string root, string pipe)
    {
        var psi = new ProcessStartInfo(Path)
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
        };
        foreach (var a in new[] { "--console", "--root", root, "--pipe", pipe }) psi.ArgumentList.Add(a);
        return Process.Start(psi)!;
    }
}
