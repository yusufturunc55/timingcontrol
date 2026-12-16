using System.Windows;
using Timing.Desktop;
using Ybt.Agent.Core;
using Ybt.Agent.Core.Ipc;
using Ybt.Agent.Core.Service;

namespace Ybt.Client;

/// <summary>Komut satırı seçenekleri.</summary>
public sealed record ClientOptions(string PipeName, string ServiceName, bool Wizard, bool Tray, string? Diagnose, string? ServiceAction,
    string? SetServer = null, bool AllowHttp = false, bool CompleteSetup = false, bool NoElevation = false, bool SetupWizardOnly = false, string? Pair = null,
    string? Restarted = null)
{
    public static ClientOptions Parse(string[] args)
    {
        string? Arg(string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
        return new(Arg("--pipe") ?? AgentOps.DefaultPipeName, Arg("--service-name") ?? ServiceControl.DefaultName,
            args.Contains("--wizard") || args.Contains("--kurulum"), args.Contains("--tray"), Arg("--diag"), Arg("--service"),
            Arg("--set-server"), args.Contains("--allow-http"), args.Contains("--complete-setup"),
            args.Contains("--diag"), args.Contains("--setup-wizard"), Arg("--pair"), Arg("--restarted"));
    }
}

/// <summary>
/// Revizyon 62: YBT Client uygulaması. Kullanıcı başına tek örnek (ikinci açılış var olan pencereyi öne getirir). Ana pencere kapatılınca
/// bildirim alanında kalır; "Çıkış" Client'ı kapatır — Agent servisi ETKİLENMEZ (ayrı süreç, Windows servisi).
/// Özel kipler: <c>--service start|stop|restart</c> (yönetici olarak açılan yardımcı; işlemi yapar ve kapanır), <c>--diag &lt;klasör&gt;</c> (tanılama).
/// </summary>
public partial class App : Application
{
    private Mutex? _single;
    private EventWaitHandle? _showSignal;
    private TrayIcon? _tray;

    internal static ClientOptions Options { get; private set; } = ClientOptions.Parse([]);
    internal static AgentConnection Agent { get; private set; } = null!;
    internal static AgentLog Log { get; private set; } = null!;
    internal ClientMainWindow? MainView { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Options = ClientOptions.Parse(e.Args);
        Log = new AgentLog(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YBT", "Client", "kayitlar"), "client");
        DispatcherUnhandledException += (_, ex) =>
        {
            Log.Error("Client beklenmedik hata", ex.Exception);
            ex.Handled = true;
            MessageBox.Show("Beklenmedik hata: " + ex.Exception.Message, "YBT Client", MessageBoxButton.OK, MessageBoxImage.Error);
        };

        if (Options.ServiceAction is { } action)
        {
            Shutdown(ServiceActions.Run(action, Options.ServiceName, Log));
            return;
        }
        if (Options.SetServer is not null || Options.CompleteSetup || Options.Pair is not null)
        {
            Shutdown(ClientCommands.RunHelper(Options, Log));
            return;
        }

        if (Options.SetupWizardOnly)
        {
            // Kurulum paketinin açtığı sihirbaz (yönetici süreci): yalnızca sihirbaz; kapanınca çıkar. Tek örnek kilidini almaz.
            Theme.Apply(this, "dark");
            AppIcon.ApplyToAllWindows();
            Agent = new AgentConnection(Options.PipeName, Options.ServiceName) { Log = Log };
            _ = RunSetupWizardAsync();
            return;
        }

        string suffix = Options.PipeName;
        _single = new Mutex(initiallyOwned: true, @"Local\YBT.Client." + suffix, out bool first);
        // Revizyon 96 (2. aşama): Web Admin "Client'ı yeniden başlat" — önceki örnek kapanıp kilidi bırakana kadar (en çok 20 sn) beklenir.
        if (!first && Options.Restarted is not null) first = WaitForPrevious(_single);
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\YBT.Client.Show." + suffix);
        if (!first && Options.Diagnose is null)
        {
            _showSignal.Set();
            Shutdown(0);
            return;
        }

        Theme.Apply(this, "dark");
        AppIcon.ApplyToAllWindows();
        Agent = new AgentConnection(Options.PipeName, Options.ServiceName) { Log = Log };
        Log.Info($"YBT Client başladı (v{AgentVersion.Text}, boru {Options.PipeName}, yönetici yetkisi: {(Elevation.IsElevated ? "evet" : "hayır")}).");

        if (Options.Diagnose is { } outDir)
        {
            MainView = new ClientMainWindow();
            _ = ClientDiagnostics.RunAsync(this, outDir);
            return;
        }

        _tray = new TrayIcon(ShowMain, ExitClient);
        MainView = new ClientMainWindow();
        MainView.Closing += (_, args) =>
        {
            if (_exiting) return;
            args.Cancel = true;
            MainView.Hide();
            _tray?.Balloon("YBT Client bildirim alanında çalışmaya devam ediyor. YBT Agent servisi Client'tan bağımsızdır.");
        };
        if (!Options.Tray) MainView.Show();
        ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => Dispatcher.BeginInvoke(ShowMain), null, Timeout.Infinite, executeOnlyOnce: false);
        _ = StartAsync();
        Bridge = new ClientBridge(this, Agent, Options.Restarted);
        Bridge.Start();
        if (Options.Restarted is not null) Log.Info("Client Web Admin isteğiyle yeniden başlatıldı.");
    }

    /// <summary>Revizyon 96 (2. aşama): Agent köprüsü (Web Admin "Client aç / yeniden başlat").</summary>
    internal ClientBridge? Bridge { get; private set; }

    private static bool WaitForPrevious(Mutex single)
    {
        try
        {
            return single.WaitOne(TimeSpan.FromSeconds(20));
        }
        catch (AbandonedMutexException)
        {
            // Önceki örnek kilidi bırakmadan kapandı: kilit bu örneğe geçti.
            return true;
        }
    }

    private bool _exiting;

    private async Task StartAsync()
    {
        try
        {
            await Agent.RefreshAsync();
            await AutoConnectAsync();
            // İlk kurulum: Agent'ta sihirbaz tamamlanmamışsa ve bilgisayar eşleştirilmemişse (ya da --kurulum / --wizard) sihirbaz açılır. Agent'a ulaşılamıyorsa ana ekran hatayı gösterir.
            if (Options.Wizard || (Agent.Status is { SetupCompletedUtc: null, PairingState: not "Paired" } && !Options.Tray))
            {
                ShowMain();
                MainView?.OpenWizard();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Client açılışında hata", ex);
        }
    }

    /// <summary>
    /// Revizyon 67: açılışta kullanıcıya soru sormadan bağlantı. Agent servisi durmuşsa Client'ın KENDİ yetkisiyle bir kez başlatmayı dener
    /// (yönetici izni penceresi AÇMAZ, yetki atlatılmaz; reddedilirse ana ekran "YBT Agent çalışmıyor" gösterir). Agent'a ulaşılınca
    /// kayıtlı merkezi sunucu adresi varsa hemen bir sağlık denetimi istenir (sonuç ana ekranda; başarısız olsa da Client açık kalır).
    /// </summary>
    internal static AutoConnectResult LastAutoConnect { get; private set; } = AutoConnectResult.NotTried;

    private static async Task AutoConnectAsync()
    {
        if (Agent.Status is null && Agent.Service.State == ServiceRunState.Stopped)
        {
            try
            {
                await Task.Run(() =>
                {
                    ServiceControl.Start(Options.ServiceName);
                    ServiceControl.WaitFor(Options.ServiceName, ServiceRunState.Running, TimeSpan.FromSeconds(20));
                });
                LastAutoConnect = AutoConnectResult.ServiceStarted;
                Log.Info($"Agent servisi ({Options.ServiceName}) çalışmıyordu; Client tarafından başlatıldı.");
                for (int i = 0; i < 10 && Agent.Status is null; i++)
                {
                    await Task.Delay(500);
                    await Agent.RefreshAsync();
                }
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                LastAutoConnect = ex.NativeErrorCode == 5 ? AutoConnectResult.StartNeedsAdmin : AutoConnectResult.StartFailed;
                Log.Warn($"Agent servisi çalışmıyor; Client başlatamadı ({ex.NativeErrorCode}: {ex.Message}). Windows Hizmetler penceresinden (yönetici) başlatılabilir.");
                await Agent.RefreshAsync();
                return;
            }
        }
        if (Agent.Status is { ServerUrl.Length: > 0 })
        {
            var r = await Agent.TestServerAsync(null, false);
            if (!r.Ok) Log.Warn("Açılışta merkezi sunucu denetimi yapılamadı: " + r.Error);
            await Agent.RefreshAsync();
        }
        if (LastAutoConnect == AutoConnectResult.NotTried) LastAutoConnect = Agent.Status is null ? AutoConnectResult.AgentUnreachable : AutoConnectResult.Connected;
    }

    private async Task RunSetupWizardAsync()
    {
        try
        {
            await Agent.RefreshAsync();
            var w = new SetupWizardWindow();
            w.Closed += (_, _) => Shutdown(0);
            w.Show();
        }
        catch (Exception ex)
        {
            Log.Error("Kurulum sihirbazı açılamadı", ex);
            Shutdown(1);
        }
    }

    internal void ShowMain()
    {
        if (MainView is null) return;
        MainView.Show();
        if (MainView.WindowState == WindowState.Minimized) MainView.WindowState = WindowState.Normal;
        MainView.Activate();
    }

    internal void ExitClient()
    {
        _exiting = true;
        Log.Info("YBT Client kapatıldı (Agent servisi çalışmaya devam eder).");
        _tray?.Dispose();
        MainView?.Close();
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _showSignal?.Dispose();
        _single?.Dispose();
        base.OnExit(e);
    }
}

/// <summary>Revizyon 67: açılıştaki otomatik bağlantı denemesinin sonucu (tanılama / günlük).</summary>
public enum AutoConnectResult
{
    NotTried,
    Connected,
    ServiceStarted,
    StartNeedsAdmin,
    StartFailed,
    AgentUnreachable,
}
