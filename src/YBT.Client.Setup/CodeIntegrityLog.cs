using System.Diagnostics.Eventing.Reader;
using System.Xml.Linq;
using Ybt.Agent.Core.Security;

namespace Ybt.Client.Setup;

/// <summary>Windows Uygulama Denetimi (Code Integrity) engel kaydı.</summary>
public sealed record CodeIntegrityBlock(int EventId, DateTime TimeUtc, string File, string? LocalFile, string? Process, string? Policy)
{
    public string Describe()
    {
        string sig = LocalFile is not null && System.IO.File.Exists(LocalFile) ? "; dosyanın imzası: " + Authenticode.Describe(LocalFile) : "";
        string what = EventId == 3077 ? "engellendi (olay 3077)" : $"imza düzeyi yetersiz (olay {EventId})";
        return $"{Path.GetFileName(File)} {what}" + (Policy is { Length: > 0 } ? $", politika {Policy}" : "") +
               (Process is { Length: > 0 } ? $", yükleyen {Path.GetFileName(Process)}" : "") + sig;
    }
}

/// <summary>
/// Revizyon 66: Agent başlatılamadığında nedeni göstermek için Windows Code Integrity / Operational günlüğünü YALNIZCA OKUR
/// (olay 3077 = Smart App Control / App Control engeli, 3033 = imza düzeyi yetersiz). Güvenlik ayarı, politika ya da günlük DEĞİŞTİRİLMEZ.
/// </summary>
public static class CodeIntegrityLog
{
    public const string LogName = "Microsoft-Windows-CodeIntegrity/Operational";

    public static IReadOnlyList<CodeIntegrityBlock> BlocksSince(DateTime sinceUtc, string folder)
    {
        var result = new List<CodeIntegrityBlock>();
        try
        {
            long ms = Math.Max(1000, (long)(DateTime.UtcNow - sinceUtc).TotalMilliseconds);
            var query = new EventLogQuery(LogName, PathType.LogName, $"*[System[(EventID=3077 or EventID=3033) and TimeCreated[timediff(@SystemTime) <= {ms}]]]");
            using var reader = new EventLogReader(query);
            for (var e = reader.ReadEvent(); e is not null; e = reader.ReadEvent())
            {
                using (e)
                {
                    var block = Parse(e.Id, e.TimeCreated?.ToUniversalTime() ?? DateTime.UtcNow, e.ToXml(), folder);
                    if (block is not null) result.Add(block);
                }
            }
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Günlük okunamıyorsa (yetki / günlük yok) neden yalnızca bilinmiyor olarak kalır; kurulum yine BAŞARISIZ gösterilir.
            return result;
        }
        return result.GroupBy(b => b.File, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
    }

    /// <summary>Olay XML'inden dosya / süreç / politika adı; dosya verilen klasörde değilse null.</summary>
    public static CodeIntegrityBlock? Parse(int id, DateTime timeUtc, string xml, string folder)
    {
        var doc = XDocument.Parse(xml);
        XNamespace ns = doc.Root!.Name.Namespace;
        var data = doc.Descendants(ns + "Data").Where(d => d.Attribute("Name") is not null)
            .GroupBy(d => (string)d.Attribute("Name")!).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.OrdinalIgnoreCase);
        string? file = data.GetValueOrDefault("File Name") ?? data.GetValueOrDefault("FileName");
        if (string.IsNullOrWhiteSpace(file)) return null;
        string? local = ToLocal(file, folder);
        if (local is null) return null;
        return new CodeIntegrityBlock(id, timeUtc, file, local, data.GetValueOrDefault("Process Name") ?? data.GetValueOrDefault("ProcessName"),
            data.GetValueOrDefault("PolicyName") ?? data.GetValueOrDefault("Policy Name"));
    }

    /// <summary>"\Device\HarddiskVolumeN\Program Files\..." ya da "C:\..." yolunu klasör içindeyse yerel yola çevirir.</summary>
    public static string? ToLocal(string eventPath, string folder)
    {
        string full = Path.GetFullPath(folder).TrimEnd('\\');
        string noDrive = full[Path.GetPathRoot(full)!.TrimEnd('\\').Length..];   // \Program Files\YBT Client
        if (eventPath.StartsWith(full + "\\", StringComparison.OrdinalIgnoreCase)) return eventPath;
        int i = eventPath.IndexOf(noDrive + "\\", StringComparison.OrdinalIgnoreCase);
        if (i < 0) return null;
        return full + eventPath[(i + noDrive.Length)..];
    }
}
