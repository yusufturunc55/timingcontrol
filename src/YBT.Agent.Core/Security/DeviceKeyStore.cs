using System.Security.Cryptography;
using System.Text;

namespace Ybt.Agent.Core.Security;

/// <summary>
/// Revizyon 62 / 70: her cihazın kendi kimlik doğrulama
/// anahtarını saklama altyapısı. Anahtar kaynak koda / EXE'ye / günlüğe / agent.json'a YAZILMAZ; <c>Config\secrets\device-key.bin</c>
/// dosyasında Windows DPAPI (makine kapsamı + YBT'ye özel ek entropi) ile şifreli durur. Servis ile Client farklı kullanıcı bağlamında
/// çalıştığından kullanıcı kapsamı (CurrentUser) KULLANILMAZ; dosyayı yalnızca SYSTEM, Yöneticiler ve Agent servisi okuyabilir
/// (<see cref="FolderAcl"/>). R60'ın inventory:read anahtarı cihaz anahtarı DEĞİLDİR ve burada saklanmaz.
/// </summary>
public sealed class DeviceKeyStore(AgentPaths paths)
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("YBT.Agent.DeviceKey.v1");

    public string File => Path.Combine(paths.Secrets, "device-key.bin");

    public bool Exists => System.IO.File.Exists(File);

    public void Save(string secret)
    {
        if (string.IsNullOrEmpty(secret)) throw new ArgumentException("Anahtar boş olamaz.", nameof(secret));
        var plain = Encoding.UTF8.GetBytes(secret);
        try
        {
            var protectedBytes = MachineDpapi.Protect(plain, Entropy);
            Directory.CreateDirectory(paths.Secrets);
            string temp = File + "." + Guid.NewGuid().ToString("N") + ".tmp";
            System.IO.File.WriteAllBytes(temp, protectedBytes);
            System.IO.File.Move(temp, File, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>Revizyon 70: anahtarı siler (sunucu eşleştirmeyi iptal ettiğinde ya da yeni eşleştirmeden önce).</summary>
    public void Delete()
    {
        if (Exists) System.IO.File.Delete(File);
    }

    /// <summary>Anahtarı çözer; yoksa null. Bozuk / başka makinede şifrelenmiş dosya <see cref="CryptographicException"/>.</summary>
    public string? Load()
    {
        if (!Exists) return null;
        var plain = MachineDpapi.Unprotect(System.IO.File.ReadAllBytes(File), Entropy);
        try
        {
            return Encoding.UTF8.GetString(plain);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }
}
