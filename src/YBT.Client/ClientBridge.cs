using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Ybt.Agent.Core;
using Ybt.Agent.Core.Ipc;

namespace Ybt.Client;

/// <summary>
/// Revizyon 96 (2. aşama): Client ↔ Agent köprüsü. Client (kullanıcı oturumunda) 2 sn'de bir Agent'a "çalışıyorum" bildirir ve Web Admin'den gelen
/// "Client'ı aç / yeniden başlat" isteğini alır. Agent Windows servisidir; kullanıcı oturumunda program BAŞLATMAZ — yeniden başlatmayı Client kendisi,
/// kendi kullanıcı yetkisiyle yapar (yeni örnek açılıp eskisi kapanır). Client kapalıyken Agent chip okumayı ve aktarımı sürdürür.
/// </summary>
internal sealed class ClientBridge(App app, AgentConnection agent, string? restartedFrom)
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private readonly DateTime _startedUtc = DateTime.UtcNow;
    private bool _restarting;

    /// <summary>Son işlenen istek (tanılama).</summary>
    public string? LastRequest { get; private set; }

    public void Start() => _ = Task.Run(LoopAsync);

    private async Task LoopAsync()
    {
        while (!_restarting)
        {
            try
            {
                await PollOnceAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Agent'a ulaşılamadı / kapanıyor: sessizce yeniden denenir (ana ekran Agent durumunu ayrıca gösterir).
                App.Log.Warn("Client köprüsü: " + ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            }
            await Task.Delay(Interval).ConfigureAwait(false);
        }
    }

    private async Task PollOnceAsync()
    {
        bool visible = await app.Dispatcher.InvokeAsync(() => app.MainView?.IsVisible == true);
        var r = await agent.Pipe.SendAsync(AgentOps.ClientPoll, new
        {
            version = AgentVersion.Text,
            user = Environment.UserName,
            visible,
            restartedFrom = DateTime.UtcNow - _startedUtc < TimeSpan.FromSeconds(90) ? restartedFrom : null,
        }).ConfigureAwait(false);
        if (!r.Ok || r.Data?["request"] is not { } req) return;
        string uid = req["uid"]?.GetValue<string>() ?? "";
        string action = req["action"]?.GetValue<string>() ?? "";
        if (uid.Length == 0 || uid == LastRequest) return;
        LastRequest = uid;
        switch (action)
        {
            case "open":
                await app.Dispatcher.InvokeAsync(app.ShowMain);
                App.Log.Info("Web Admin isteğiyle Client penceresi açıldı.");
                await AckAsync(uid, true, "Client penceresi açıldı ve öne getirildi.").ConfigureAwait(false);
                break;
            case "restart":
                await RestartAsync(uid, visible).ConfigureAwait(false);
                break;
            default:
                await AckAsync(uid, false, "Client bu isteği tanımıyor.").ConfigureAwait(false);
                break;
        }
    }

    private Task<AgentResponse> AckAsync(string uid, bool ok, string message) =>
        agent.Pipe.SendAsync(AgentOps.ClientAck, new { uid, ok, message });

    private async Task RestartAsync(string uid, bool visible)
    {
        string? exe = Environment.ProcessPath;
        if (exe is null)
        {
            await AckAsync(uid, false, "Client programının yolu bulunamadı; yeniden başlatılmadı.").ConfigureAwait(false);
            return;
        }
        var args = new List<string> { "--restarted", uid, "--pipe", App.Options.PipeName, "--service-name", App.Options.ServiceName };
        if (!visible) args.Add("--tray");
        _restarting = true;
        App.Log.Info("Web Admin isteğiyle Client yeniden başlatılıyor (Agent servisi etkilenmez).");
        try
        {
            // Yeni örnek bu örneğin tek örnek kilidini bırakmasını bekler (--restarted), sonra Agent'a bu istek kimliğiyle bildirir.
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
            foreach (var a in args) psi.ArgumentList.Add(a);
            Process.Start(psi);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _restarting = false;
            App.Log.Error("Client yeniden başlatılamadı", ex);
            await AckAsync(uid, false, "Client yeni örneği başlatamadı: " + ex.Message + " Mevcut Client açık kaldı.").ConfigureAwait(false);
            return;
        }
        await AckAsync(uid, true, "Client kapanıp yeniden açılıyor.").ConfigureAwait(false);
        await app.Dispatcher.InvokeAsync(app.ExitClient, DispatcherPriority.Normal);
    }
}
