using System.Text.Json;

namespace Ybt.Agent.Core;

/// <summary>
/// Revizyon 62: Agent yapılandırması (<c>Config\agent.json</c>). Yalnızca gizli olmayan değerler: sunucu adresi, geliştirme HTTP izni,
/// kurulum sihirbazının tamamlanma zamanı. Yönetici parolası, inventory:read anahtarı ya da cihaz anahtarı BURAYA YAZILMAZ
/// (cihaz anahtarı R63'te <see cref="DeviceKeyStore"/> ile ayrı ve şifreli).
/// </summary>
public sealed class AgentConfig
{
    public const int CurrentSchema = 1;

    public int Schema { get; set; } = CurrentSchema;

    /// <summary>Merkezi sunucu kök adresi (boş = yapılandırılmadı). Kaynak koda sabitlenmez.</summary>
    public string ServerUrl { get; set; } = "";

    /// <summary>Kullanıcının açıkça işaretlediği "yerel geliştirme ortamı (HTTP)" izni (<see cref="ServerAddressPolicy"/>).</summary>
    public bool AllowDevelopmentHttp { get; set; }

    /// <summary>Sağlık denetimi aralığı (sn, 15–3600).</summary>
    public int HealthIntervalSeconds { get; set; } = 60;

    /// <summary>Client ilk kurulum sihirbazının tamamlandığı an (null = henüz tamamlanmadı → Client sihirbazı açar).</summary>
    public DateTime? SetupCompletedUtc { get; set; }

    public AgentConfig Clone() => (AgentConfig)MemberwiseClone();

    public void Normalize()
    {
        HealthIntervalSeconds = Math.Clamp(HealthIntervalSeconds, 15, 3600);
        ServerUrl = (ServerUrl ?? "").Trim().TrimEnd('/');
    }
}

public sealed record AgentConfigLoad(AgentConfig Config, string? Problem);

public static class AgentConfigStore
{
    /// <summary>Okur. Dosya yoksa varsayılan. Bozuk dosya DEĞİŞTİRİLMEZ, varsayılanla çalışılır ve sorun döner (kaydetme bozuk dosyayı korur).</summary>
    public static AgentConfigLoad Load(AgentPaths paths)
    {
        if (!File.Exists(paths.ConfigFile)) return new(new AgentConfig(), null);
        try
        {
            var config = JsonSerializer.Deserialize<AgentConfig>(File.ReadAllText(paths.ConfigFile)) ?? new AgentConfig();
            config.Normalize();
            return new(config, null);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new(new AgentConfig(), "Agent yapılandırması okunamadı: " + ex.Message);
        }
    }

    /// <summary>Atomik yazar. Önceki dosya bozuksa önce <c>agent.json.bozuk-&lt;zaman&gt;</c> kopyası alınır.</summary>
    public static void Save(AgentPaths paths, AgentConfig config, bool previousCorrupt)
    {
        config.Normalize();
        if (previousCorrupt && File.Exists(paths.ConfigFile))
        {
            File.Copy(paths.ConfigFile, paths.ConfigFile + ".bozuk-" + DateTime.Now.ToString("yyyyMMddHHmmss"), overwrite: false);
        }
        AtomicFile.WriteJson(paths.ConfigFile, config);
    }
}
