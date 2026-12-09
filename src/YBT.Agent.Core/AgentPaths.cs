namespace Ybt.Agent.Core;

/// <summary>
/// Revizyon 62: YBT Agent'ın makine genelindeki veri klasörü (varsayılan <c>C:\ProgramData\YBT\Agent</c>): Config, Data, Logs, Backups.
/// Kurulum / güncelleme / kaldırma bu klasörü SİLMEZ (cihaz kimliği, yapılandırma ve yerel veri korunur). Testler ve yalıtılmış kurulum
/// başka bir kök verir. Program dosyaları (<c>C:\Program Files\YBT Client</c>) ayrıdır.
/// </summary>
public sealed class AgentPaths
{
    public AgentPaths(string root)
    {
        if (string.IsNullOrWhiteSpace(root)) throw new ArgumentException("Agent veri klasörü boş olamaz.", nameof(root));
        Root = Path.GetFullPath(root);
    }

    /// <summary>Varsayılan makine geneli kök: %ProgramData%\YBT\Agent.</summary>
    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "YBT", "Agent");

    public static AgentPaths Default() => new(DefaultRoot);

    public string Root { get; }
    public string Config => Path.Combine(Root, "Config");
    public string Data => Path.Combine(Root, "Data");
    public string Logs => Path.Combine(Root, "Logs");
    public string Backups => Path.Combine(Root, "Backups");

    /// <summary>Yalnızca servis + yöneticiler (cihaz anahtarı; R63).</summary>
    public string Secrets => Path.Combine(Config, "secrets");

    public string IdentityFile => Path.Combine(Config, "agent-id.json");
    public string ConfigFile => Path.Combine(Config, "agent.json");
    public string Database => Path.Combine(Data, "agent.db");

    public IEnumerable<string> AllFolders => [Root, Config, Secrets, Data, Logs, Backups];

    /// <summary>Eksik klasörleri oluşturur; var olanlara ve içeriklerine dokunmaz.</summary>
    public void EnsureFolders()
    {
        foreach (var folder in AllFolders) Directory.CreateDirectory(folder);
    }
}
