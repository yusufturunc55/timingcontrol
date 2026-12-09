using System.Text;
using System.Windows.Forms;

namespace Ybt.Client.Setup;

/// <summary>
/// Revizyon 62: YBT-Client-Setup.exe giriş noktası.
/// <list type="bullet">
/// <item>(bağımsız değişkensiz) — kurulum / yükseltme: ilerleme penceresi, soru sormaz (Revizyon 67; yetki = UAC).</item>
/// <item><c>--uninstall</c> — kaldırma (veriler korunur; pencerede bir kez Evet / Hayır).</item>
/// <item><c>--quiet</c> — soru sormaz (otomatik test / toplu kurulum); Client yine açılır, açılmasın isteniyorsa <c>--no-launch</c>.</item>
/// <item>Yalıtılmış test kurulumu: <c>--install-dir</c>, <c>--data-root</c>, <c>--service-name</c>, <c>--pipe</c>, <c>--no-shortcuts</c>, <c>--no-launch</c>.</item>
/// <item><c>--version</c>, <c>--log &lt;dosya&gt;</c>.</item>
/// </list>
/// Çıkış kodu: 0 başarılı, 1 hata, 2 kullanıcı vazgeçti / kullanım, 5 yönetici yetkisi yok.
/// </summary>
public static class Program
{
    [STAThread]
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
        // Revizyon 67: konsol / CMD penceresi yok (WinExe), Evet-Hayır konsol sorusu yok. Yetki onayı Windows yönetici izni (UAC) penceresidir;
        // çift tıklamayla açılan kurulum ilerleme penceresi gösterir. --quiet: pencere yok (otomatik test / toplu kurulum; --log ile kayıt).
        SetupWindow? window = null;
        void Out(string line)
        {
            Console.WriteLine(line);
            if (logFile is not null) File.AppendAllText(logFile, line + Environment.NewLine, new UTF8Encoding(false));
            window?.Append(line);
        }

        if (!o.Quiet)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (uninstall && MessageBox.Show($"YBT Client kaldırılacak ({o.InstallDir}).\n\nVeriler (Agent kimliği, ayarlar, yerel veritabanı) KORUNUR.\n\nDevam edilsin mi?",
                    "YBT Client Kaldırma", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return 2;   // kaldırma gerçek bir değişiklik: Windows'un "Kaldır" seçiminden sonra da bir kez sorulur
            window = new SetupWindow(uninstall ? "YBT Client Kaldırma" : $"YBT Client Kurulum — sürüm {SetupEngine.Version}");
        }

        int Run()
        {
            Out($"YBT Client Kurulum — sürüm {SetupEngine.Version}");
            Out("Kurulum paketinin dijital imzası (Windows doğrulaması): " + Ybt.Agent.Core.Security.Authenticode.Describe(Environment.ProcessPath!));
            if (!SetupEngine.IsElevated)
            {
                Out("Yönetici yetkisi yok. Dosyaya sağ tıklayıp \"Yönetici olarak çalıştır\" seçin.");
                return 5;
            }
            try
            {
                var engine = new SetupEngine(o, Out);
                return uninstall ? engine.Uninstall() : engine.Install();
            }
            catch (Exception ex) when (ex is SetupException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Out("HATA: " + ex.Message);
                Out("Ayrıntılı kayıt: " + Path.Combine(o.DataRoot, "Logs"));
                return 1;
            }
        }

        if (window is null) return Run();
        int code = 1;
        window.Shown += async (_, _) =>
        {
            try { code = await Task.Run(Run); }
            catch (Exception ex)
            {
                Out("HATA (beklenmedik): " + ex.Message);   // pencere hatayı gösterir; kurulum başarısız sayılır
                code = 1;
            }
            window.Finish(code == 0, code == 0
                ? (uninstall ? "YBT Client kaldırıldı. Veriler korundu." : "Kurulum tamamlandı. YBT Client açılıyor.")
                : code == 5 ? "Yönetici yetkisi yok — kurulum yapılmadı." : "KURULUM BAŞARISIZ — nedeni aşağıda.");
        };
        Application.Run(window);
        return code;
    }
}
