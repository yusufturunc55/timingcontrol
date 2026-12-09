using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using Ybt.Agent.Core;
using Ybt.Agent.Core.Service;

namespace Ybt.Client;

/// <summary>
/// Revizyon 62: yönetici yetkisi gereken işlemler. Client kendisini Windows'un yükseltme istemiyle (UAC, "runas") yeniden çalıştırır;
/// yetki verilmezse işlem yapılmaz. Client hiçbir zaman parola sormaz / saklamaz.
/// </summary>
public static class Elevation
{
    public static bool IsElevated
    {
        get
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    /// <summary>Client'ı yönetici olarak verilen bağımsız değişkenlerle başlatır. İptal (UAC "Hayır") → null. Bekle = işlem bitene kadar.</summary>
    public static int? RunElevated(string arguments, bool wait)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, arguments) { UseShellExecute = true, Verb = "runas" });
            if (p is null) return null;
            if (!wait) return 0;
            p.WaitForExit();
            return p.ExitCode;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // Kullanıcı Windows izin penceresinde "Hayır" dedi.
            return null;
        }
    }
}

/// <summary><c>YBT.Client.exe --service start|stop|restart</c> (yönetici olarak açılan yardımcı kip).</summary>
public static class ServiceActions
{
    public static int Run(string action, string serviceName, AgentLog log)
    {
        if (!Elevation.IsElevated)
        {
            log.Warn($"Servis işlemi \"{action}\" yönetici yetkisi olmadan istendi; yapılmadı.");
            return 5;
        }
        try
        {
            switch (action)
            {
                case "start":
                    ServiceControl.Start(serviceName);
                    return ServiceControl.WaitFor(serviceName, ServiceRunState.Running, TimeSpan.FromSeconds(30)).State == ServiceRunState.Running ? 0 : 1;
                case "stop":
                    ServiceControl.Stop(serviceName);
                    return ServiceControl.WaitFor(serviceName, ServiceRunState.Stopped, TimeSpan.FromSeconds(30)).State == ServiceRunState.Stopped ? 0 : 1;
                case "restart":
                    ServiceControl.Stop(serviceName);
                    ServiceControl.WaitFor(serviceName, ServiceRunState.Stopped, TimeSpan.FromSeconds(30));
                    ServiceControl.Start(serviceName);
                    return ServiceControl.WaitFor(serviceName, ServiceRunState.Running, TimeSpan.FromSeconds(30)).State == ServiceRunState.Running ? 0 : 1;
                default:
                    return 2;
            }
        }
        catch (Win32Exception ex)
        {
            log.Error($"Servis işlemi \"{action}\" yapılamadı", ex);
            return 1;
        }
        finally
        {
            log.Info($"Servis işlemi \"{action}\" ({serviceName}) yönetici olarak istendi.");
        }
    }
}
