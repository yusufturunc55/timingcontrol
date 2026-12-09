using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Ybt.Agent.Core;

/// <summary>Kalıcı Agent kimliği dosyası (<c>Config\agent-id.json</c>).</summary>
public sealed record AgentIdentityRecord(int Schema, Guid AgentId, DateTime CreatedUtc, string MachineFingerprint, string CreatedOnComputer);

public enum AgentIdentityState
{
    /// <summary>Bu açılışta ilk kez oluşturuldu.</summary>
    Created,

    /// <summary>Var olan kimlik okundu, makine parmak izi aynı.</summary>
    Loaded,

    /// <summary>
    /// Kimlik başka bir Windows kurulumunda oluşturulmuş görünüyor (makine parmak izi farklı): veri klasörü kopyalanmış ya da bilgisayar
    /// klonlanmış olabilir. Kimlik DEĞİŞTİRİLMEZ (sessizce yeni kimlik üretmek merkezde iki kayıt yaratır); durum raporlanır, çözüm
    /// eşleştirme (R63) sırasında merkezde yapılır.
    /// </summary>
    CloneSuspected,

    /// <summary>Kimlik dosyası okunamadı / bozuk. Dosyanın ÜZERİNE YAZILMAZ; Agent kimliksiz çalışır ve hata gösterir.</summary>
    Corrupt,
}

public sealed record AgentIdentityResult(AgentIdentityState State, AgentIdentityRecord? Identity, string Message);

/// <summary>
/// Revizyon 62: benzersiz, kalıcı Agent kimliği. Rastgele GUID; IP, bilgisayar adı ve MAC adresinden BAĞIMSIZ (onlar değişse de kimlik
/// değişmez). Makine genelindeki veri klasöründe saklanır: Windows yeniden başlatma, uygulama güncellemesi, yeniden kurulum, Client'ın
/// açılıp kapanması kimliği değiştirmez. Kurulum paketi kimlik İÇERMEZ — kimlik her bilgisayarda Agent ilk çalıştığında oluşur, bu yüzden
/// paketi başka bilgisayara kopyalamak aynı kimliği taşımaz. Klon tespiti için kimlikle birlikte makine parmak izi (Windows MachineGuid'in
/// SHA-256 özeti; MachineGuid'in kendisi saklanmaz) yazılır.
/// </summary>
public static class AgentIdentityStore
{
    public const int Schema = 1;

    public static AgentIdentityResult LoadOrCreate(AgentPaths paths, IMachineInfo machine, AgentLog? log = null)
    {
        string file = paths.IdentityFile;
        string fingerprint = Fingerprint(machine.MachineGuid);
        if (File.Exists(file))
        {
            AgentIdentityRecord? record;
            try
            {
                record = JsonSerializer.Deserialize<AgentIdentityRecord>(File.ReadAllText(file));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                log?.Error("Agent kimlik dosyası okunamadı; dosyanın üzerine YAZILMADI", ex);
                return new(AgentIdentityState.Corrupt, null, "Agent kimlik dosyası okunamadı: " + ex.Message);
            }
            if (record is null || record.AgentId == Guid.Empty || record.Schema != Schema)
            {
                log?.Warn("Agent kimlik dosyası geçersiz (boş kimlik / bilinmeyen şema); dosyanın üzerine YAZILMADI.");
                return new(AgentIdentityState.Corrupt, null, "Agent kimlik dosyası geçersiz.");
            }
            if (fingerprint.Length > 0 && record.MachineFingerprint.Length > 0
                && !string.Equals(record.MachineFingerprint, fingerprint, StringComparison.Ordinal))
            {
                log?.Warn($"Agent kimliği {record.AgentId} başka bir Windows kurulumunda oluşturulmuş görünüyor (klon / kopyalanmış veri klasörü olabilir). Kimlik değiştirilmedi.");
                return new(AgentIdentityState.CloneSuspected, record,
                    "Bu kimlik başka bir Windows kurulumunda oluşturulmuş görünüyor (bilgisayar klonlanmış ya da veri klasörü kopyalanmış olabilir).");
            }
            return new(AgentIdentityState.Loaded, record, "Kimlik okundu.");
        }

        var created = new AgentIdentityRecord(Schema, Guid.NewGuid(), DateTime.UtcNow, fingerprint, machine.ComputerName);
        Directory.CreateDirectory(paths.Config);
        // Yarış koşulu (iki süreç aynı anda): CreateNew ile yalnızca biri yazar; diğeri yazılanı okur.
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(created, AtomicFile.Json), new UTF8Encoding(false));
        try
        {
            File.Move(temp, file, overwrite: false);
        }
        catch (IOException) when (File.Exists(file))
        {
            File.Delete(temp);
            return LoadOrCreate(paths, machine, log);
        }
        log?.Info($"Yeni Agent kimliği oluşturuldu: {created.AgentId}.");
        return new(AgentIdentityState.Created, created, "Yeni kimlik oluşturuldu.");
    }

    /// <summary>MachineGuid'in SHA-256 özeti (küçük harf onaltılık). MachineGuid okunamazsa boş (klon denetimi yapılamaz).</summary>
    public static string Fingerprint(string? machineGuid)
    {
        if (string.IsNullOrWhiteSpace(machineGuid)) return "";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("ybt-agent-machine:" + machineGuid.Trim().ToLowerInvariant()));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
