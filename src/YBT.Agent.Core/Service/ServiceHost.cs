using System.ComponentModel;
using System.Runtime.InteropServices;
using static Ybt.Agent.Core.Service.ServiceNative;

namespace Ybt.Agent.Core.Service;

/// <summary>Servis olarak çalışan iş: başlat (hata fırlatırsa servis "hata" ile durur), durdur (düzgün kapanış).</summary>
public interface IServiceWork
{
    void Start();

    void Stop();

    /// <summary>Çalışırken ölümcül hata oluşursa (null = yok). Servis bu kodla durur → Windows hata eylemleri (yeniden başlatma) uygulanır.</summary>
    int? FatalExitCode { get; }

    /// <summary>Ölümcül hata oluşunca tetiklenir.</summary>
    event Action? Faulted;
}

/// <summary>
/// Revizyon 62: Windows Hizmet Denetim Yöneticisi ile konuşan servis kabuğu (StartServiceCtrlDispatcher). Durumlar: Başlatılıyor →
/// Çalışıyor → Durduruluyor → Durduruldu. Başlatma hatası ya da ölümcül hata servis-özel çıkış koduyla durdurur (Windows'un "hata
/// sonrası yeniden başlat" eylemleri bu durumda da uygulanır: <c>FailureActionsOnNonCrashFailures</c>).
/// </summary>
public sealed class ServiceHost
{
    private readonly string _name;
    private readonly IServiceWork _work;
    private readonly ServiceMainProc _main;
    private readonly HandlerEx _handler;
    private IntPtr _status;
    private SERVICE_STATUS _current;
    private readonly ManualResetEventSlim _stopped = new(false);
    private readonly object _gate = new();

    public ServiceHost(string name, IServiceWork work)
    {
        _name = name;
        _work = work;
        _main = ServiceMain;
        _handler = Handler;
    }

    /// <summary>
    /// Denetim yöneticisine bağlanır ve servis bitene kadar bekler. Program konsoldan (servis olmadan) başlatıldıysa false döner
    /// (ERROR_FAILED_SERVICE_CONTROLLER_CONNECT).
    /// </summary>
    public bool Run()
    {
        var table = new[]
        {
            new SERVICE_TABLE_ENTRY { lpServiceName = _name, lpServiceProc = Marshal.GetFunctionPointerForDelegate(_main) },
            new SERVICE_TABLE_ENTRY { lpServiceName = null, lpServiceProc = IntPtr.Zero },
        };
        if (StartServiceCtrlDispatcherW(table)) return true;
        int err = Marshal.GetLastWin32Error();
        if (err == ERROR_FAILED_SERVICE_CONTROLLER_CONNECT) return false;
        throw new Win32Exception(err, "Servis dağıtıcısı başlatılamadı");
    }

    private void ServiceMain(int argc, IntPtr argv)
    {
        _status = RegisterServiceCtrlHandlerExW(_name, _handler, IntPtr.Zero);
        if (_status == IntPtr.Zero) return;
        _current.dwServiceType = SERVICE_WIN32_OWN_PROCESS;
        Report(2, 0, waitHint: 30_000);
        try
        {
            _work.Faulted += OnFaulted;
            _work.Start();
        }
        catch (Exception)
        {
            // Başlatma hatası iş tarafından günlüğe yazıldı; servis "hata" ile durur (Windows yeniden başlatma eylemi uygular).
            Report(1, _work.FatalExitCode ?? 1, waitHint: 0);
            return;
        }
        Report(4, 0, waitHint: 0);
        _stopped.Wait();
    }

    private void OnFaulted()
    {
        Report(3, 0, waitHint: 15_000);
        try
        {
            _work.Stop();
        }
        finally
        {
            Report(1, _work.FatalExitCode ?? 1, waitHint: 0);
            _stopped.Set();
        }
    }

    private int Handler(uint control, uint eventType, IntPtr eventData, IntPtr context)
    {
        switch (control)
        {
            case SERVICE_CONTROL_STOP:
            case SERVICE_CONTROL_SHUTDOWN:
                Report(3, 0, waitHint: 15_000);
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        _work.Stop();
                    }
                    finally
                    {
                        Report(1, 0, waitHint: 0);
                        _stopped.Set();
                    }
                });
                return 0;
            case SERVICE_CONTROL_INTERROGATE:
                return 0;
            default:
                return 120; // ERROR_CALL_NOT_IMPLEMENTED
        }
    }

    private void Report(uint state, int serviceExitCode, uint waitHint)
    {
        lock (_gate)
        {
            _current.dwCurrentState = state;
            _current.dwControlsAccepted = state == 4 ? SERVICE_ACCEPT_STOP | SERVICE_ACCEPT_SHUTDOWN : 0;
            _current.dwWin32ExitCode = serviceExitCode == 0 ? 0u : ERROR_SERVICE_SPECIFIC_ERROR;
            _current.dwServiceSpecificExitCode = (uint)serviceExitCode;
            _current.dwCheckPoint = state is 2 or 3 ? _current.dwCheckPoint + 1 : 0;
            _current.dwWaitHint = waitHint;
            SetServiceStatus(_status, ref _current);
        }
    }
}
