using System.ComponentModel;
using System.Runtime.InteropServices;
using static Ybt.Agent.Core.Service.ServiceNative;

namespace Ybt.Agent.Core.Service;

/// <summary>Windows servis durumu (Hizmet Denetim Yöneticisi'nden okunan gerçek değer).</summary>
public enum ServiceRunState
{
    NotInstalled,
    Stopped,
    StartPending,
    StopPending,
    Running,
    ContinuePending,
    PausePending,
    Paused,

    /// <summary>Durum okunamadı (erişim reddi vb.).</summary>
    Unknown,
}

public sealed record ServiceStatusInfo(ServiceRunState State, int ProcessId, int Win32ExitCode, int ServiceExitCode, string? Problem)
{
    /// <summary>Saha personeline gösterilen metin (Çalışıyor / Durduruldu / Başlatılıyor / Hata …).</summary>
    public string Text => State switch
    {
        ServiceRunState.Running => "Çalışıyor",
        ServiceRunState.Stopped when Win32ExitCode != 0 && Win32ExitCode != 1077 => $"Hata (durdu, çıkış kodu {(Win32ExitCode == ERROR_SERVICE_SPECIFIC_ERROR ? ServiceExitCode : Win32ExitCode)})",
        ServiceRunState.Stopped => "Durduruldu",
        ServiceRunState.StartPending => "Başlatılıyor",
        ServiceRunState.StopPending => "Durduruluyor",
        ServiceRunState.NotInstalled => "Kurulu değil",
        ServiceRunState.Unknown => "Hata (durum okunamadı" + (Problem is null ? ")" : ": " + Problem + ")"),
        _ => State.ToString(),
    };
}

/// <summary>Kurulu servisin yapılandırması (doğrulama için).</summary>
public sealed record ServiceConfigInfo(string BinaryPath, bool AutoStart, string Account, string DisplayName);

/// <summary>Servis kurulum parametreleri. Hesap varsayılan olarak en düşük yetkili yerleşik hesap (NT AUTHORITY\LocalService).</summary>
public sealed record ServiceDefinition(string Name, string DisplayName, string Description, string BinaryPath, string Account = ServiceDefinition.LocalService)
{
    public const string LocalService = @"NT AUTHORITY\LocalService";
}

/// <summary>
/// Revizyon 62: Windows servis yönetimi (sorgulama herkes; kurulum / başlatma / durdurma / silme yönetici yetkisi ister — Windows reddeder).
/// Kurulumda: otomatik başlangıç, en düşük yetkili hesap (LocalService), servis SID'i (klasör izinleri yalnızca bu servise verilir),
/// gereken ayrıcalıklar sınırlı (SeChangeNotify, SeImpersonate — IPC'de çağıranın yetkisini denetlemek için),
/// hata sonrası kontrollü yeniden başlatma (5 sn, 30 sn, 60 sn; sayaç 1 günde sıfırlanır; hatalı çıkışta da uygulanır).
/// </summary>
public static class ServiceControl
{
    public const string DefaultName = "YBTAgent";
    public const string DefaultDisplayName = "YBT Agent - Yarış Veri Aktarım Servisi";
    public const string DefaultDescription = "YBT saha bilgisayarı arka plan servisi: merkezi sunucu iletişimi (ileride reader bağlantıları). Kullanıcı oturumu gerektirmez.";

    public static ServiceStatusInfo Query(string name)
    {
        IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return new(ServiceRunState.Unknown, 0, 0, 0, new Win32Exception(Marshal.GetLastWin32Error()).Message);
        try
        {
            IntPtr svc = OpenServiceW(scm, name, SERVICE_QUERY_STATUS);
            if (svc == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                return err == ERROR_SERVICE_DOES_NOT_EXIST
                    ? new(ServiceRunState.NotInstalled, 0, 0, 0, null)
                    : new(ServiceRunState.Unknown, 0, 0, 0, new Win32Exception(err).Message);
            }
            try
            {
                if (!QueryServiceStatusEx(svc, SC_STATUS_PROCESS_INFO, out var st, Marshal.SizeOf<SERVICE_STATUS_PROCESS>(), out _))
                {
                    return new(ServiceRunState.Unknown, 0, 0, 0, new Win32Exception(Marshal.GetLastWin32Error()).Message);
                }
                return new(StateOf(st.dwCurrentState), (int)st.dwProcessId, (int)st.dwWin32ExitCode, (int)st.dwServiceSpecificExitCode, null);
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    public static ServiceConfigInfo? QueryConfig(string name)
    {
        return WithService(name, SERVICE_QUERY_CONFIG, svc =>
        {
            QueryServiceConfigW(svc, IntPtr.Zero, 0, out int needed);
            IntPtr buffer = Marshal.AllocHGlobal(needed);
            try
            {
                if (!QueryServiceConfigW(svc, buffer, needed, out _)) throw new Win32Exception(Marshal.GetLastWin32Error());
                var cfg = Marshal.PtrToStructure<QUERY_SERVICE_CONFIG>(buffer);
                return new ServiceConfigInfo(Marshal.PtrToStringUni(cfg.lpBinaryPathName) ?? "", cfg.dwStartType == SERVICE_AUTO_START,
                    Marshal.PtrToStringUni(cfg.lpServiceStartName) ?? "", Marshal.PtrToStringUni(cfg.lpDisplayName) ?? "");
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }, missing: null);
    }

    /// <summary>Servisi kurar ya da (varsa) yapılandırmasını günceller. Yönetici yetkisi gerekir. Durdurmaz / başlatmaz.</summary>
    public static bool InstallOrUpdate(ServiceDefinition def)
    {
        IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT | SC_MANAGER_CREATE_SERVICE);
        if (scm == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Hizmet Denetim Yöneticisi açılamadı (yönetici yetkisi gerekir)");
        try
        {
            bool created = false;
            IntPtr svc = OpenServiceW(scm, def.Name, SERVICE_ALL_ACCESS);
            if (svc == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_SERVICE_DOES_NOT_EXIST) throw new Win32Exception(err, "Servis açılamadı");
                svc = CreateServiceW(scm, def.Name, def.DisplayName, SERVICE_ALL_ACCESS, SERVICE_WIN32_OWN_PROCESS, SERVICE_AUTO_START,
                    SERVICE_ERROR_NORMAL, def.BinaryPath, null, IntPtr.Zero, null, def.Account, null);
                if (svc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Servis oluşturulamadı");
                created = true;
            }
            try
            {
                if (!created && !ChangeServiceConfigW(svc, SERVICE_WIN32_OWN_PROCESS, SERVICE_AUTO_START, SERVICE_ERROR_NORMAL, def.BinaryPath,
                        null, IntPtr.Zero, null, def.Account, "", def.DisplayName))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Servis yapılandırması güncellenemedi");
                }
                Configure2(svc, def.Description);
                return created;
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    private static void Configure2(IntPtr svc, string description)
    {
        Set(svc, SERVICE_CONFIG_DESCRIPTION, new SERVICE_DESCRIPTION { lpDescription = description });
        Set(svc, SERVICE_CONFIG_SERVICE_SID_INFO, new SERVICE_SID_INFO { dwServiceSidType = SERVICE_SID_TYPE_UNRESTRICTED });
        Set(svc, SERVICE_CONFIG_DELAYED_AUTO_START_INFO, new SERVICE_DELAYED_AUTO_START_INFO { fDelayedAutostart = 0 });
        Set(svc, SERVICE_CONFIG_FAILURE_ACTIONS_FLAG, new SERVICE_FAILURE_ACTIONS_FLAG { fFailureActionsOnNonCrashFailures = 1 });

        var actions = new[]
        {
            new SC_ACTION { Type = SC_ACTION_RESTART, Delay = 5_000 },
            new SC_ACTION { Type = SC_ACTION_RESTART, Delay = 30_000 },
            new SC_ACTION { Type = SC_ACTION_RESTART, Delay = 60_000 },
        };
        int actionSize = Marshal.SizeOf<SC_ACTION>();
        IntPtr pActions = Marshal.AllocHGlobal(actionSize * actions.Length);
        try
        {
            for (int i = 0; i < actions.Length; i++) Marshal.StructureToPtr(actions[i], pActions + (i * actionSize), false);
            Set(svc, SERVICE_CONFIG_FAILURE_ACTIONS, new SERVICE_FAILURE_ACTIONS
            {
                dwResetPeriod = 86_400, lpRebootMsg = null, lpCommand = null, cActions = (uint)actions.Length, lpsaActions = pActions,
            });
        }
        finally
        {
            Marshal.FreeHGlobal(pActions);
        }

        // Gereken ayrıcalıklar (çok dizgili): SeChangeNotify (her süreç), SeImpersonate (IPC çağıranın kimliğini okumak). Diğerleri belirteçten çıkarılır.
        string multi = "SeChangeNotifyPrivilege\0SeImpersonatePrivilege\0\0";
        IntPtr pPriv = Marshal.StringToHGlobalUni(multi);
        try
        {
            Set(svc, SERVICE_CONFIG_REQUIRED_PRIVILEGES_INFO, new SERVICE_REQUIRED_PRIVILEGES_INFO { pmszRequiredPrivileges = pPriv });
        }
        finally
        {
            Marshal.FreeHGlobal(pPriv);
        }
    }

    private static void Set<T>(IntPtr svc, int level, T info) where T : struct
    {
        IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf<T>());
        try
        {
            Marshal.StructureToPtr(info, p, false);
            if (!ChangeServiceConfig2W(svc, level, p)) throw new Win32Exception(Marshal.GetLastWin32Error(), $"Servis ayarı yazılamadı (düzey {level})");
        }
        finally
        {
            Marshal.DestroyStructure<T>(p);
            Marshal.FreeHGlobal(p);
        }
    }

    /// <summary>Hata sonrası yeniden başlatma eylemleri (doğrulama için): (gecikme ms) listesi ve sıfırlama süresi.</summary>
    public static (IReadOnlyList<uint> RestartDelaysMs, uint ResetSeconds)? QueryFailureActions(string name)
    {
        return WithService<(IReadOnlyList<uint>, uint)?>(name, SERVICE_QUERY_CONFIG, svc =>
        {
            QueryServiceConfig2W(svc, SERVICE_CONFIG_FAILURE_ACTIONS, IntPtr.Zero, 0, out int needed);
            IntPtr buffer = Marshal.AllocHGlobal(Math.Max(needed, 64));
            try
            {
                if (!QueryServiceConfig2W(svc, SERVICE_CONFIG_FAILURE_ACTIONS, buffer, Math.Max(needed, 64), out _)) throw new Win32Exception(Marshal.GetLastWin32Error());
                var fa = Marshal.PtrToStructure<SERVICE_FAILURE_ACTIONS>(buffer);
                var delays = new List<uint>();
                for (int i = 0; i < fa.cActions; i++)
                {
                    var a = Marshal.PtrToStructure<SC_ACTION>(fa.lpsaActions + (i * Marshal.SizeOf<SC_ACTION>()));
                    if (a.Type == SC_ACTION_RESTART) delays.Add(a.Delay);
                }
                return (delays, fa.dwResetPeriod);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }, missing: null);
    }

    public static void Start(string name)
    {
        WithService(name, SERVICE_START, svc =>
        {
            if (!StartServiceW(svc, 0, IntPtr.Zero))
            {
                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_SERVICE_ALREADY_RUNNING) throw new Win32Exception(err, "Servis başlatılamadı");
            }
            return true;
        }, missing: false);
    }

    public static void Stop(string name)
    {
        WithService(name, SERVICE_STOP, svc =>
        {
            if (!ControlService(svc, SERVICE_CONTROL_STOP, out _))
            {
                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_SERVICE_NOT_ACTIVE) throw new Win32Exception(err, "Servis durdurulamadı");
            }
            return true;
        }, missing: false);
    }

    /// <summary>Servisi siler (önce durdurulmalı). Servis yoksa false.</summary>
    public static bool Delete(string name)
    {
        return WithService(name, DELETE, svc =>
        {
            if (!DeleteService(svc))
            {
                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_SERVICE_MARKED_FOR_DELETE) throw new Win32Exception(err, "Servis silinemedi");
            }
            return true;
        }, missing: false);
    }

    /// <summary>İstenen duruma gelene ya da süre dolana kadar bekler.</summary>
    public static ServiceStatusInfo WaitFor(string name, ServiceRunState state, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (true)
        {
            var st = Query(name);
            if (st.State == state || DateTime.UtcNow >= until) return st;
            Thread.Sleep(250);
        }
    }

    private static T WithService<T>(string name, uint access, Func<IntPtr, T> action, T missing)
    {
        IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Hizmet Denetim Yöneticisi açılamadı");
        try
        {
            IntPtr svc = OpenServiceW(scm, name, access);
            if (svc == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                if (err == ERROR_SERVICE_DOES_NOT_EXIST) return missing;
                throw new Win32Exception(err, err == ERROR_ACCESS_DENIED ? "Bu işlem yönetici yetkisi ister" : "Servis açılamadı");
            }
            try
            {
                return action(svc);
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    private static ServiceRunState StateOf(uint state) => state switch
    {
        1 => ServiceRunState.Stopped,
        2 => ServiceRunState.StartPending,
        3 => ServiceRunState.StopPending,
        4 => ServiceRunState.Running,
        5 => ServiceRunState.ContinuePending,
        6 => ServiceRunState.PausePending,
        7 => ServiceRunState.Paused,
        _ => ServiceRunState.Unknown,
    };
}
