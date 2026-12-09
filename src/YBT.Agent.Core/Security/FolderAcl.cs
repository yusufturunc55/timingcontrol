using System.Security.AccessControl;
using System.Security.Principal;

namespace Ybt.Agent.Core.Security;

/// <summary>
/// Revizyon 62: Agent veri klasörü izinleri (kurulum paketi uygular, yönetici yetkisiyle).
/// <list type="bullet">
/// <item>Kalıtım KESİLİR (ProgramData'nın "Users: yazma" izni gelmez).</item>
/// <item>SYSTEM ve Yöneticiler: tam denetim.</item>
/// <item>Agent servisi (yalnızca kendi servis SID'i <c>NT SERVICE\YBTAgent</c>; tüm LocalService hesapları DEĞİL): değiştirme.</item>
/// <item>Kullanıcılar: kök, Config, Data, Logs, Backups için HİÇBİR izin yok — Client bilgileri Agent'tan IPC ile alır.</item>
/// <item><c>Config\secrets</c> (cihaz anahtarı, R63): yalnızca SYSTEM, Yöneticiler ve servis.</item>
/// </list>
/// Var olan dosyalara dokunulmaz (yalnızca izinler; içerik silinmez).
/// </summary>
public static class FolderAcl
{
    public static SecurityIdentifier ServiceSid(string serviceName) =>
        (SecurityIdentifier)new NTAccount("NT SERVICE", serviceName).Translate(typeof(SecurityIdentifier));

    /// <summary>Uygulanacak güvenlik tanımı (test edilebilir; diske yazmaz).</summary>
    public static DirectorySecurity Build(SecurityIdentifier service)
    {
        var sec = new DirectorySecurity();
        sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(service, FileSystemRights.Modify | FileSystemRights.Synchronize, inherit, PropagationFlags.None, AccessControlType.Allow));
        sec.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        return sec;
    }

    /// <summary>Klasörleri oluşturur ve izinleri kökten itibaren uygular (alt klasör / dosyalar kalıtımla). Yönetici yetkisi gerekir.</summary>
    public static void Apply(AgentPaths paths, SecurityIdentifier service)
    {
        paths.EnsureFolders();
        new DirectoryInfo(paths.Root).SetAccessControl(Build(service));
        // Alt öğelerde açık (kalıtım dışı) izin kalmasın: kalıtımı yeniden etkinleştir, açık kuralları temizle.
        foreach (var dir in Directory.EnumerateDirectories(paths.Root, "*", SearchOption.AllDirectories))
        {
            var di = new DirectoryInfo(dir);
            var s = di.GetAccessControl();
            s.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
            foreach (FileSystemAccessRule rule in s.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier)))
            {
                s.RemoveAccessRuleSpecific(rule);
            }
            di.SetAccessControl(s);
        }
        foreach (var file in Directory.EnumerateFiles(paths.Root, "*", SearchOption.AllDirectories))
        {
            var fi = new FileInfo(file);
            var s = fi.GetAccessControl();
            s.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
            foreach (FileSystemAccessRule rule in s.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier)))
            {
                s.RemoveAccessRuleSpecific(rule);
            }
            fi.SetAccessControl(s);
        }
    }

    /// <summary>
    /// Denetim: klasörde Kullanıcılar / Herkes / Kimliği Doğrulanmış Kullanıcılar için yazma izni var mı, kalıtım kesik mi, servis yazabiliyor mu.
    /// Kurulum sonrası ve testte kullanılır.
    /// </summary>
    public static IReadOnlyList<string> Problems(string folder, SecurityIdentifier? service, bool isRoot)
    {
        var problems = new List<string>();
        var sec = new DirectoryInfo(folder).GetAccessControl();
        var broad = new[] { WellKnownSidType.BuiltinUsersSid, WellKnownSidType.WorldSid, WellKnownSidType.AuthenticatedUserSid, WellKnownSidType.InteractiveSid }
            .Select(t => new SecurityIdentifier(t, null)).ToList();
        bool serviceCanWrite = false;
        foreach (FileSystemAccessRule rule in sec.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType != AccessControlType.Allow) continue;
            var sid = (SecurityIdentifier)rule.IdentityReference;
            if (broad.Contains(sid) && (rule.FileSystemRights & (FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership)) != 0)
            {
                problems.Add($"{sid.Translate(typeof(NTAccount))} yazabiliyor ({rule.FileSystemRights}).");
            }
            if (broad.Contains(sid) && (rule.FileSystemRights & FileSystemRights.ReadData) != 0)
            {
                problems.Add($"{sid.Translate(typeof(NTAccount))} okuyabiliyor ({rule.FileSystemRights}).");
            }
            if (service is not null && sid == service && (rule.FileSystemRights & FileSystemRights.WriteData) != 0) serviceCanWrite = true;
        }
        // Kökte kalıtım kesik olmalı (alt klasörler kökten kalıtım alır).
        if (isRoot && !sec.AreAccessRulesProtected) problems.Add("Kök klasörde izin kalıtımı kesilmemiş.");
        if (service is not null && !serviceCanWrite) problems.Add("Agent servisi bu klasöre yazamıyor.");
        return problems;
    }
}
