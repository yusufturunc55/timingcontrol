using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace Ybt.Agent.Core.Ipc;

/// <summary>Bağlanan Client'ın kimliği (boru üzerinden Windows'tan alınır; Client'ın kendi beyanı DEĞİL).</summary>
public sealed record IpcCaller(string User, string Sid, bool IsElevatedAdmin, bool IsAgentOwner);

/// <summary>
/// Revizyon 62: Agent'ın yerel IPC sunucusu (named pipe). Güvenlik:
/// <list type="bullet">
/// <item>Boru ACL'i: SYSTEM, Yöneticiler ve Agent'ın kendi hesabı tam yetkili; oturum açmış kullanıcılar yalnızca okuma / yazma
/// (yeni boru örneği oluşturamaz → başka bir süreç Agent'ın borusunu taklit edemez). Ağdan erişim yok (yalnızca yerel; uzak istemci reddedilir).</item>
/// <item>İlk örnek <see cref="PipeOptions.FirstPipeInstance"/> ile açılır: aynı adla boru zaten varsa (ikinci Agent ya da taklitçi) başlamaz.</item>
/// <item>Yönetim işlemleri (<see cref="AgentOps.IsAdministrative"/>) yalnızca çağıran YÜKSELTİLMİŞ yöneticiyse (UAC) ya da konsol (geliştirme)
/// kipinde Agent'ı başlatan kullanıcının kendisiyse kabul edilir; kimlik Windows'tan (ImpersonateNamedPipeClient, yalnızca tanımlama
/// düzeyi) okunur.</item>
/// <item>İleti en çok 64 KB, okuma zaman aşımı 5 sn.</item>
/// </list>
/// </summary>
public sealed class AgentPipeServer : IAsyncDisposable
{
    private readonly string _pipeName;
    private readonly Func<AgentRequest, IpcCaller, CancellationToken, Task<AgentResponse>> _handler;
    private readonly AgentLog _log;
    private readonly bool _consoleMode;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Task> _listeners = [];
    private readonly SecurityIdentifier _owner;
    private const int Listeners = 4;

    public AgentPipeServer(string pipeName, bool consoleMode, AgentLog log, Func<AgentRequest, IpcCaller, CancellationToken, Task<AgentResponse>> handler)
    {
        _pipeName = pipeName;
        _consoleMode = consoleMode;
        _log = log;
        _handler = handler;
        using var me = WindowsIdentity.GetCurrent();
        _owner = me.User!;
    }

    /// <summary>Boru örneklerini açar. Aynı adla boru zaten varsa <see cref="IOException"/> / <see cref="UnauthorizedAccessException"/>.</summary>
    public void Start()
    {
        var first = Create(first: true);
        _listeners.Add(Task.Run(() => ListenAsync(first, _cts.Token)));
        for (int i = 1; i < Listeners; i++) _listeners.Add(Task.Run(() => ListenAsync(null, _cts.Token)));
    }

    internal PipeSecurity Security()
    {
        var sec = new PipeSecurity();
        sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        sec.AddAccessRule(new PipeAccessRule(_owner, PipeAccessRights.FullControl, AccessControlType.Allow));
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        // Ağ oturumları (SMB üzerinden \\bilgisayar\pipe\...) açıkça reddedilir.
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        return sec;
    }

    private NamedPipeServerStream Create(bool first)
    {
        var options = PipeOptions.Asynchronous | (first ? PipeOptions.FirstPipeInstance : PipeOptions.None);
        return NamedPipeServerStreamAcl.Create(_pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte, options, AgentOps.MaxMessageBytes, AgentOps.MaxMessageBytes, Security());
    }

    private async Task ListenAsync(NamedPipeServerStream? initial, CancellationToken ct)
    {
        var pipe = initial;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                pipe ??= Create(first: false);
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                await ServeAsync(pipe, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or TimeoutException or InvalidOperationException)
            {
                _log.Warn("IPC bağlantısı işlenemedi: " + ex.Message);
            }
            finally
            {
                pipe?.Dispose();
                pipe = null;
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        var caller = Identify(pipe);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        string? line = await PipeLines.ReadLineAsync(pipe, timeout.Token).ConfigureAwait(false);
        AgentResponse response;
        if (line is null)
        {
            response = AgentResponse.Fail("Boş ya da çok büyük istek.");
        }
        else
        {
            AgentRequest? request = null;
            try
            {
                request = JsonSerializer.Deserialize<AgentRequest>(line, IpcJson.Options);
            }
            catch (JsonException)
            {
                // Bozuk istek aşağıda reddedilir.
            }
            if (request is null || string.IsNullOrWhiteSpace(request.Op))
            {
                response = AgentResponse.Fail("Geçersiz istek.");
            }
            else if (AgentOps.IsAdministrative(request.Op) && !(caller.IsElevatedAdmin || (_consoleMode && caller.IsAgentOwner)))
            {
                _log.Warn($"Yetkisiz yönetim isteği reddedildi: \"{request.Op}\" ({caller.User}, yükseltilmiş yönetici değil).");
                response = AgentResponse.Fail(AgentOps.AdminRequired);
            }
            else
            {
                try
                {
                    response = await _handler(request, caller, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.Error($"IPC isteği \"{request.Op}\" işlenirken hata", ex);
                    response = AgentResponse.Fail("Agent isteği işlerken hata oluştu: " + ex.Message);
                }
            }
        }
        await PipeLines.WriteLineAsync(pipe, JsonSerializer.Serialize(response, IpcJson.Options), ct).ConfigureAwait(false);
        pipe.WaitForPipeDrain();
    }

    private IpcCaller Identify(NamedPipeServerStream pipe)
    {
        var caller = PipeCallerToken.Read(pipe, _owner, out string? problem);
        // Kimlik okunamadı: yetkisiz sayılır (yalnızca okuma işlemleri).
        if (problem is not null) _log.Warn("IPC çağıranının kimliği okunamadı: " + problem);
        return caller;
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try
        {
            await Task.WhenAll(_listeners).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _log.Warn("IPC dinleyicileri 5 sn içinde kapanmadı.");
        }
        _cts.Dispose();
    }
}

/// <summary>Sınırlı uzunlukta satır okuma / yazma (UTF-8, '\n' sonlu).</summary>
internal static class PipeLines
{
    public static async Task<string?> ReadLineAsync(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[4096];
        using var ms = new MemoryStream();
        while (true)
        {
            int n = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (n == 0) return ms.Length == 0 ? null : Encoding.UTF8.GetString(ms.ToArray());
            int nl = Array.IndexOf(buffer, (byte)'\n', 0, n);
            ms.Write(buffer, 0, nl >= 0 ? nl : n);
            if (ms.Length > AgentOps.MaxMessageBytes) return null;
            if (nl >= 0) return Encoding.UTF8.GetString(ms.ToArray());
        }
    }

    public static async Task WriteLineAsync(Stream stream, string text, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(text + "\n");
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }
}

/// <summary>
/// Revizyon 62: borunun karşı ucundaki kullanıcının belirteci. İstemci yalnızca TANIMLAMA düzeyi verir; bu düzeyde
/// <c>WindowsIdentity.GetCurrent</c> / <c>IsInRole</c> ERROR_BAD_IMPERSONATION_LEVEL (0x542) verir (kök neden). Bu yüzden belirteç
/// Win32 ile okunur: ImpersonateNamedPipeClient → OpenThreadToken(TOKEN_QUERY, OpenAsSelf) → RevertToSelf (her durumda) →
/// TokenUser, TokenElevation, TokenGroups (Yöneticiler SID'i ETKİN mi; UAC ile süzülmüş belirteçte "yalnızca reddet").
/// </summary>
internal static class PipeCallerToken
{
    private const uint TokenQuery = 0x0008;
    private const int TokenUserClass = 1, TokenGroupsClass = 2, TokenElevationClass = 20;
    private const uint SeGroupEnabled = 0x4, SeGroupUseForDenyOnly = 0x10;

    [DllImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool ImpersonateNamedPipeClient(Microsoft.Win32.SafeHandles.SafePipeHandle pipe);

    [DllImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool RevertToSelf();

    [DllImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool OpenThreadToken(IntPtr thread, uint access, bool openAsSelf, out IntPtr token);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int returned);

    public static IpcCaller Read(NamedPipeServerStream pipe, SecurityIdentifier owner, out string? problem)
    {
        problem = null;
        IntPtr token = IntPtr.Zero;
        try
        {
            if (!ImpersonateNamedPipeClient(pipe.SafePipeHandle))
            {
                problem = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                return new("?", "", false, false);
            }
            try
            {
                if (!OpenThreadToken(GetCurrentThread(), TokenQuery, openAsSelf: true, out token))
                {
                    problem = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                    return new("?", "", false, false);
                }
            }
            finally
            {
                // Bürünme HER durumda geri alınır; geri alınamazsa iş parçacığı yabancı kimlikle kalmasın diye süreç sonlandırılır.
                if (!RevertToSelf()) Environment.FailFast("YBT Agent: RevertToSelf başarısız.");
            }
            var user = new SecurityIdentifier(Query(token, TokenUserClass));
            bool elevated = Marshal.ReadInt32(Query(token, TokenElevationClass)) != 0;
            bool admin = elevated && HasEnabledGroup(token, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
            string name;
            try
            {
                name = user.Translate(typeof(NTAccount)).Value;
            }
            catch (IdentityNotMappedException)
            {
                name = user.Value;
            }
            return new(name, user.Value, admin, user == owner);
        }
        catch (Exception ex) when (ex is Win32Exception or ArgumentException or OutOfMemoryException or SystemException)
        {
            problem = ex.Message;
            return new("?", "", false, false);
        }
        finally
        {
            if (token != IntPtr.Zero) CloseHandle(token);
            FreeAll();
        }
    }

    [ThreadStatic]
    private static List<IntPtr>? _buffers;

    /// <summary>Belirteç bilgisi (arabellek <see cref="FreeAll"/> ile bırakılır). TOKEN_USER / TOKEN_ELEVATION ilk alanı döner.</summary>
    private static IntPtr Query(IntPtr token, int infoClass)
    {
        GetTokenInformation(token, infoClass, IntPtr.Zero, 0, out int size);
        if (size <= 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        IntPtr buffer = Marshal.AllocHGlobal(size);
        (_buffers ??= []).Add(buffer);
        if (!GetTokenInformation(token, infoClass, buffer, size, out _)) throw new Win32Exception(Marshal.GetLastWin32Error());
        // TOKEN_USER: SID_AND_ATTRIBUTES { PSID Sid; DWORD Attributes } → ilk alan SID işaretçisi.
        return infoClass == TokenUserClass ? Marshal.ReadIntPtr(buffer) : buffer;
    }

    private static bool HasEnabledGroup(IntPtr token, SecurityIdentifier wanted)
    {
        IntPtr groups = Query(token, TokenGroupsClass);
        int count = Marshal.ReadInt32(groups);
        int entry = IntPtr.Size * 2; // SID_AND_ATTRIBUTES (hizalı)
        IntPtr first = groups + IntPtr.Size; // DWORD GroupCount + hizalama
        for (int i = 0; i < count; i++)
        {
            IntPtr item = first + i * entry;
            uint attributes = (uint)Marshal.ReadInt32(item + IntPtr.Size);
            if ((attributes & SeGroupUseForDenyOnly) != 0 || (attributes & SeGroupEnabled) == 0) continue;
            if (new SecurityIdentifier(Marshal.ReadIntPtr(item)) == wanted) return true;
        }
        return false;
    }

    private static void FreeAll()
    {
        if (_buffers is null) return;
        foreach (var b in _buffers) Marshal.FreeHGlobal(b);
        _buffers.Clear();
    }
}
