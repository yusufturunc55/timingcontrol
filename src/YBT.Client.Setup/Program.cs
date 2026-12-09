using System.Text;

namespace Ybt.Client.Setup;

/// <summary>
/// Revizyon 62: YBT-Client-Setup.exe giriş noktası.
/// <list type="bullet">
/// <item>(bağımsız değişkensiz) — kurulum / yükseltme (onay sorar).</item>
/// <item><c>--uninstall</c> — kaldırma (veriler korunur).</item>
/// <item><c>--quiet</c> — soru sormaz (otomatik test / toplu kurulum); Client yine açılır, açılmasın isteniyorsa <c>--no-launch</c>.</item>
/// <item>Yalıtılmış test kurulumu: <c>--install-dir</c>, <c>--data-root</c>, <c>--service-name</c>, <c>--pipe</c>, <c>--no-shortcuts</c>, <c>--no-launch</c>.</item>
/// <item><c>--version</c>, <c>--log &lt;dosya&gt;</c>.</item>
/// </list>
/// Çıkış kodu: 0 başarılı, 1 hata, 2 kullanıcı vazgeçti / kullanım, 5 yönetici yetkisi yok.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Contains("--version"))
        {
            Console.WriteLine(SetupEngine.Version);
            return 0;
        }
        string? Arg(string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
        var o = new SetupOptions();
        o = o with
        {
            InstallDir = Arg("--install-dir") ?? o.InstallDir,
            DataRoot = Arg("--data-root") ?? o.DataRoot,
            ServiceName = Arg("--service-name") ?? o.ServiceName,
            PipeName = Arg("--pipe") ?? o.PipeName,
            Shortcuts = !args.Contains("--no-shortcuts"),
            Launch = !args.Contains("--no-launch"),
            Quiet = args.Contains("--quiet"),
        };
        if (!o.IsDefaultService && o.PipeName == Ybt.Agent.Core.Ipc.AgentOps.DefaultPipeName)
        {
            Console.Error.WriteLine("Test kurulumunda (--service-name) ayrı bir --pipe adı verilmelidir (saha kurulumunun borusu kullanılmaz).");
            return 2;
        }
        bool uninstall = args.Contains("--uninstall");
        string? logFile = Arg("--log");
        void Out(string line)
        {
            Console.WriteLine(line);
            if (logFile is not null) File.AppendAllText(logFile, line + Environment.NewLine, new UTF8Encoding(false));
        }

        Out($"YBT Client Kurulum — sürüm {SetupEngine.Version}");
        Out("UYARI: Bu kurulum paketi dijital olarak İMZALANMAMIŞTIR. Windows SmartScreen \"bilinmeyen yayımcı\" uyarısı verebilir;");
        Out("       dosyayı yalnızca YBT ekibinden aldıysanız ve SHA-256 özeti teslim notuyla aynıysa çalıştırın.");
        Out("");
        if (!SetupEngine.IsElevated)
        {
            Out("Yönetici yetkisi yok. Dosyaya sağ tıklayıp \"Yönetici olarak çalıştır\" seçin.");
            Pause(o);
            return 5;
        }
        if (!o.Quiet)
        {
            var state = SetupEngine.ReadState(o.InstallDir);
            Out(uninstall
                ? $"YBT Client kaldırılacak ({o.InstallDir}). Veriler (Agent ID, ayarlar, yerel veritabanı) KORUNUR. Devam edilsin mi? (E/H)"
                : state is null
                    ? $"YBT Client ve YBT Agent servisi kurulacak ({o.InstallDir}). Devam edilsin mi? (E/H)"
                    : $"Kurulu sürüm {state.Version} → {SetupEngine.Version} yükseltilecek. Veriler korunur. Devam edilsin mi? (E/H)");
            string? answer = Console.ReadLine();
            if (answer is null || !answer.Trim().StartsWith("e", StringComparison.OrdinalIgnoreCase))
            {
                Out("Vazgeçildi; hiçbir şey değiştirilmedi.");
                return 2;
            }
        }
        try
        {
            var engine = new SetupEngine(o, Out);
            int code = uninstall ? engine.Uninstall() : engine.Install();
            Pause(o);
            return code;
        }
        catch (Exception ex) when (ex is SetupException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Out("HATA: " + ex.Message);
            Out("Ayrıntılı kayıt: " + Path.Combine(o.DataRoot, "Logs"));
            Pause(o);
            return 1;
        }
    }

    private static void Pause(SetupOptions o)
    {
        if (o.Quiet || Console.IsInputRedirected) return;
        Console.WriteLine();
        Console.WriteLine("Kapatmak için Enter'a basın.");
        Console.ReadLine();
    }
}
