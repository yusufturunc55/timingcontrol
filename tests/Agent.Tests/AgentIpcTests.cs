using System.Diagnostics;
using System.Security.Principal;
using System.Text.Json;
using Ybt.Agent.Core;
using Ybt.Agent.Core.Ipc;

namespace Agent.Tests;

/// <summary>
/// Revizyon 62: gerçek named pipe üzerinden Client ↔ Agent IPC; yönetim işlemlerinde yetki; tek örnek; gerçek YBT.Agent.exe süreci
/// (ikinci örnek engeli, çökme sonrası aynı kimlik, Client'tan bağımsız çalışma, düzgün kapanış).
/// </summary>
public sealed class AgentIpcTests
{
    private static string Pipe() => "YBT.Agent.test." + Guid.NewGuid().ToString("N");

    private static bool RunnerElevated
    {
        get
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    private static AgentRuntime Start(TempRoot t, string pipe, bool console) => StartWith(new AgentOptions
    {
        Root = t.Path, PipeName = pipe, ConsoleMode = console, Machine = new FakeMachine(), HealthTimeout = TimeSpan.FromSeconds(2),
    });

    private static AgentRuntime StartWith(AgentOptions o)
    {
        var rt = new AgentRuntime(o);
        rt.Start();
        return rt;
    }

    [Fact]
    public async Task Durum_IPC_ile_alinir_gelistirilmeyenler_isaretli()
    {
        using var t = new TempRoot();
        string pipe = Pipe();
        await using var rt = Start(t, pipe, console: false);
        var client = new AgentPipeClient(pipe);
        var (status, error) = await client.StatusAsync();
        Assert.Null(error);
        Assert.NotNull(status);
        Assert.Equal(rt.Identity!.Identity!.AgentId.ToString("D"), status!.AgentId);
        Assert.Equal("SPOR-COM1", status.WindowsComputerName);
        Assert.Null(status.CentralComputerName);
        Assert.Equal("NotPaired", status.PairingState);
        Assert.True(status.ReadersImplemented);
        Assert.True(status.TransferImplemented);   // Revizyon 92: merkeze aktarım gerçekleştirildi
        Assert.True(status.Store!.Ready);
        Assert.Equal("", status.ServerUrl);
        Assert.Null(status.LastHealth);
        Assert.False((await client.SendAsync("bilinmeyen")).Ok);
        var logs = await client.SendAsync(AgentOps.Logs, new { max = 50 });
        Assert.True(logs.Ok);
        Assert.Contains(logs.DataAs<List<string>>()!, l => l.Contains("YBT Agent başladı", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Yonetim_islemi_yukseltilmemis_kullanicidan_reddedilir()
    {
        if (RunnerElevated) return; // Test yönetici olarak çalışıyorsa bu senaryo sınanamaz (kalite kapısı normal kullanıcıyla çalışır).
        using var t = new TempRoot();
        string pipe = Pipe();
        await using var rt = Start(t, pipe, console: false);
        var client = new AgentPipeClient(pipe);
        var r = await client.SendAsync(AgentOps.SetServer, new ServerArgs("http://127.0.0.1:8088", true));
        Assert.False(r.Ok);
        Assert.Contains("yönetici", r.Error, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(rt.Paths.ConfigFile));
        Assert.False((await client.SendAsync(AgentOps.CompleteSetup)).Ok);
        // Salt okuma işlemleri izinli: kaydedilmemiş adres sınanır, yapılandırma değişmez.
        int port = TestPorts.ClosedPort();
        var test = await client.SendAsync(AgentOps.TestServer, new ServerArgs($"http://127.0.0.1:{port}", true));
        Assert.True(test.Ok);
        Assert.Equal(ServerHealthState.Unreachable, test.DataAs<ServerHealthResult>()!.State);
        Assert.False(File.Exists(rt.Paths.ConfigFile));
    }

    [Fact]
    public async Task Konsol_kipinde_Agent_sahibi_ayar_yazar_ve_kalici()
    {
        using var t = new TempRoot();
        string pipe = Pipe();
        int port = TestPorts.ClosedPort();
        string agentId;
        await using (var rt = Start(t, pipe, console: true))
        {
            var client = new AgentPipeClient(pipe);
            Assert.False((await client.SendAsync(AgentOps.SetServer, new ServerArgs("http://ybt.ornek.com:8088", true))).Ok); // kural Agent'ta da uygulanır
            var r = await client.SendAsync(AgentOps.SetServer, new ServerArgs($"http://127.0.0.1:{port}/", true));
            Assert.True(r.Ok, r.Error);
            Assert.True((await client.SendAsync(AgentOps.CompleteSetup)).Ok);
            var health = await client.SendAsync(AgentOps.TestServer);
            Assert.Equal(ServerHealthState.Unreachable, health.DataAs<ServerHealthResult>()!.State); // sunucu kapalı: Agent çalışmayı sürdürür
            var (status, _) = await client.StatusAsync();
            Assert.Equal($"http://127.0.0.1:{port}", status!.ServerUrl);
            Assert.NotNull(status.SetupCompletedUtc);
            Assert.Equal(ServerHealthState.Unreachable, status.LastHealth!.State);
            agentId = status.AgentId;
            Assert.Contains("AYAR DEĞİŞTİ", string.Join("\n", rt.Log.Tail(50)), StringComparison.Ordinal);
        }
        // Yeniden başlatma: kimlik ve yapılandırma korunur.
        await using var again = Start(t, pipe, console: true);
        var (s2, _) = await new AgentPipeClient(pipe).StatusAsync();
        Assert.Equal(agentId, s2!.AgentId);
        Assert.Equal($"http://127.0.0.1:{port}", s2.ServerUrl);
        Assert.NotNull(s2.SetupCompletedUtc);
    }

    [Fact]
    public async Task Ikinci_ornek_ayni_klasor_ya_da_ayni_boru_engellenir()
    {
        using var t = new TempRoot();
        using var t2 = new TempRoot();
        string pipe = Pipe();
        await using var rt = Start(t, pipe, console: true);
        Assert.Throws<AgentAlreadyRunningException>(() => Start(t, Pipe(), console: true));   // aynı veri klasörü
        Assert.Throws<AgentAlreadyRunningException>(() => Start(t2, pipe, console: true));    // aynı boru adı
        Assert.True((await new AgentPipeClient(pipe).SendAsync(AgentOps.Ping)).Ok);            // ilk örnek etkilenmedi
    }

    [Fact]
    public async Task Agent_calismiyorsa_Client_sahte_durum_almaz()
    {
        var client = new AgentPipeClient(Pipe()) { ConnectTimeout = TimeSpan.FromMilliseconds(300) };
        var (status, error) = await client.StatusAsync();
        Assert.Null(status);
        Assert.Contains("bağlanılamadı", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bozuk_ve_buyuk_istek_reddedilir()
    {
        using var t = new TempRoot();
        string pipe = Pipe();
        await using var rt = Start(t, pipe, console: true);
        foreach (string payload in new[] { "{bozuk json", new string('x', AgentOps.MaxMessageBytes + 10) })
        {
            using var p = new System.IO.Pipes.NamedPipeClientStream(".", pipe, System.IO.Pipes.PipeDirection.InOut);
            await p.ConnectAsync(2000);
            var bytes = System.Text.Encoding.UTF8.GetBytes(payload + "\n");
            await p.WriteAsync(bytes);
            await p.FlushAsync();
            using var reader = new StreamReader(p);
            var resp = JsonSerializer.Deserialize<AgentResponse>(await reader.ReadLineAsync() ?? "", IpcJson.Options);
            Assert.False(resp!.Ok);
        }
        Assert.True((await new AgentPipeClient(pipe).SendAsync(AgentOps.Ping)).Ok);
    }

    // ===================================================================== gerçek YBT.Agent.exe süreci

    private static async Task<AgentStatus?> WaitStatusAsync(string pipe, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        var client = new AgentPipeClient(pipe) { ConnectTimeout = TimeSpan.FromMilliseconds(500) };
        while (DateTime.UtcNow < until)
        {
            var (s, _) = await client.StatusAsync();
            if (s is not null) return s;
            await Task.Delay(200);
        }
        return null;
    }

    [Fact]
    public async Task Gercek_Agent_sureci_ikinci_ornek_cokme_sonrasi_ayni_kimlik_duzgun_kapanis()
    {
        using var t = new TempRoot();
        string pipe = Pipe();
        using var first = AgentExe.StartConsole(t.Path, pipe);
        try
        {
            var s1 = await WaitStatusAsync(pipe, TimeSpan.FromSeconds(20));
            Assert.NotNull(s1);
            Assert.True(s1!.ConsoleMode);
            Assert.Equal(Environment.MachineName, s1.WindowsComputerName);

            // İkinci örnek: aynı klasör + boru → çıkış kodu 3, ilk örnek çalışmayı sürdürür.
            using var second = AgentExe.StartConsole(t.Path, pipe);
            Assert.True(second.WaitForExit(20_000));
            Assert.Equal(AgentRuntime.ExitAlreadyRunning, second.ExitCode);
            Assert.Equal(s1.AgentId, (await WaitStatusAsync(pipe, TimeSpan.FromSeconds(5)))!.AgentId);

            // Çökme (süreç zorla sonlandırıldı) → yeniden başlatılan Agent aynı kimliği kullanır, bayat kilit engel olmaz.
            first.Kill(entireProcessTree: true);
            first.WaitForExit(10_000);
            using var restarted = AgentExe.StartConsole(t.Path, pipe);
            var s2 = await WaitStatusAsync(pipe, TimeSpan.FromSeconds(20));
            Assert.Equal(s1.AgentId, s2!.AgentId);

            // Düzgün kapanış.
            await restarted.StandardInput.WriteLineAsync("stop");
            await restarted.StandardInput.FlushAsync();
            Assert.True(restarted.WaitForExit(20_000));
            Assert.Equal(0, restarted.ExitCode);
            Assert.Contains("YBT Agent durdu", string.Join("\n", new AgentLog(t.Paths.Logs).Tail(20)), StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Combine(t.Path, "agent.lock")));
        }
        finally
        {
            if (!first.HasExited) first.Kill(entireProcessTree: true);
        }
    }

    [Fact]
    public async Task Client_kapaninca_Agent_calismaya_devam_eder()
    {
        using var t = new TempRoot();
        string pipe = Pipe();
        using var agent = AgentExe.StartConsole(t.Path, pipe);
        try
        {
            Assert.NotNull(await WaitStatusAsync(pipe, TimeSpan.FromSeconds(20)));
            // "Client" = ayrı kısa ömürlü IPC bağlantıları; bağlantı kesilince Agent etkilenmez.
            for (int i = 0; i < 5; i++)
            {
                var c = new AgentPipeClient(pipe);
                Assert.True((await c.SendAsync(AgentOps.Ping)).Ok);
            }
            await Task.Delay(500);
            Assert.False(agent.HasExited);
            Assert.NotNull(await WaitStatusAsync(pipe, TimeSpan.FromSeconds(5)));
        }
        finally
        {
            if (!agent.HasExited) agent.Kill(entireProcessTree: true);
        }
    }

    [Fact]
    public void Agent_servis_disinda_service_bayragiyla_kullanim_hatasi_verir()
    {
        var psi = new ProcessStartInfo(AgentExe.Path, "--service") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        Assert.True(p.WaitForExit(20_000));
        Assert.Equal(2, p.ExitCode);
    }
}
