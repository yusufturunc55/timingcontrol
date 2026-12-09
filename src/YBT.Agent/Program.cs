using Ybt.Agent.Core;
using Ybt.Agent.Core.Ipc;
using Ybt.Agent.Core.Service;

namespace Ybt.Agent;

/// <summary>
/// Revizyon 62: YBT.Agent.exe giriş noktası.
/// <list type="bullet">
/// <item><c>--service [--root &lt;klasör&gt;] [--pipe &lt;ad&gt;] [--service-name &lt;ad&gt;]</c> — Windows Hizmet Denetim Yöneticisi başlatır
/// (kurulum paketi servisi bu bağımsız değişkenlerle kaydeder).</item>
/// <item><c>--console [--root …] [--pipe …]</c> — geliştirme / test: servis olmadan, bu kullanıcıyla çalışır; Ctrl+C ile düzgün kapanır.</item>
/// <item><c>--version</c> — sürüm.</item>
/// </list>
/// Çıkış kodları: 0 normal, 2 kullanım, 3 ikinci örnek engellendi, 4 başlatılamadı.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Contains("--version"))
        {
            Console.WriteLine(AgentVersion.Text);
            return 0;
        }
        var options = new AgentOptions
        {
            Root = Arg(args, "--root") ?? AgentPaths.DefaultRoot,
            PipeName = Arg(args, "--pipe") ?? AgentOps.DefaultPipeName,
            ServiceName = Arg(args, "--service-name") ?? ServiceControl.DefaultName,
            ConsoleMode = args.Contains("--console"),
        };
        if (options.ConsoleMode) return RunConsole(options);
        if (args.Contains("--service")) return RunService(options);
        Console.WriteLine("YBT Agent bir Windows servisidir ve YBT-Client-Setup.exe ile kurulur.");
        Console.WriteLine("Geliştirme / test: YBT.Agent.exe --console [--root <klasör>] [--pipe <ad>]");
        return 2;
    }

    private static int RunService(AgentOptions options)
    {
        var runtime = new AgentRuntime(options);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            runtime.Log.Error("Agent beklenmedik hatayla sonlanıyor (Windows servisi yeniden başlatacak)", e.ExceptionObject as Exception);
        var host = new ServiceHost(options.ServiceName, runtime);
        if (!host.Run())
        {
            Console.Error.WriteLine("Servis denetim yöneticisine bağlanılamadı: --service yalnızca Windows servisi olarak kullanılır (geliştirme için --console).");
            return 2;
        }
        return runtime.FatalExitCode ?? 0;
    }

    private static int RunConsole(AgentOptions options)
    {
        var runtime = new AgentRuntime(options);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            runtime.Log.Error("Agent (konsol) beklenmedik hatayla sonlanıyor", e.ExceptionObject as Exception);
        try
        {
            runtime.Start();
        }
        catch (AgentAlreadyRunningException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return AgentRuntime.ExitAlreadyRunning;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Agent başlatılamadı: " + ex.Message);
            return AgentRuntime.ExitStartFailed;
        }
        Console.WriteLine($"YBT Agent konsol kipinde çalışıyor (boru {options.PipeName}, veri {options.Root}). Çıkmak için Ctrl+C ya da standart girdiyi kapatın.");
        using var stop = new ManualResetEventSlim(false);
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Set();
        };
        runtime.Faulted += stop.Set;
        // Test betikleri standart girdiye "stop" yazarak düzgün kapanış ister.
        _ = Task.Run(() =>
        {
            string? line;
            while ((line = Console.In.ReadLine()) is not null)
            {
                if (line.Trim().Equals("stop", StringComparison.OrdinalIgnoreCase)) break;
            }
            if (line is not null) stop.Set();
        });
        stop.Wait();
        runtime.Stop();
        return runtime.FatalExitCode ?? 0;
    }

    private static string? Arg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
