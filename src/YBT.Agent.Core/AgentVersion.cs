using System.Reflection;

namespace Ybt.Agent.Core;

/// <summary>Revizyon 62: sürüm metni derlemeden okunur (kaynakta sürüm yazılmaz; tek kaynak Timing.Desktop.csproj).</summary>
public static class AgentVersion
{
    public static string Text { get; } = Read(typeof(AgentVersion).Assembly);

    public static string Read(Assembly assembly)
    {
        string? info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(info)) return assembly.GetName().Version?.ToString(3) ?? "?";
        int plus = info.IndexOf('+', StringComparison.Ordinal);
        return plus > 0 ? info[..plus] : info;
    }

    public static string? Revision(Assembly assembly) =>
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "YbtRevision")?.Value;
}
