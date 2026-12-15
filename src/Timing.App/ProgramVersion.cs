using System.Globalization;
using System.Reflection;

namespace Timing.App;

/// <summary>
/// Programın sürüm bilgisi (Revizyon 38). Arayüzde sabit metin YOK: değerler derlenen EXE'nin kendi bilgilerinden okunur.
/// <list type="bullet">
/// <item><c>Version</c> — <c>Timing.Desktop.csproj</c> → <c>&lt;Version&gt;</c> (Windows dosya özelliklerindeki "Ürün sürümü" ile aynı;
/// <c>IncludeSourceRevisionInInformationalVersion=false</c> olduğundan "+commit" eki yok).</item>
/// <item><c>FileVersion</c> — aynı değerin dört haneli biçimi (dosya özelliklerindeki "Dosya sürümü").</item>
/// <item><c>Revision</c> — csproj → <c>&lt;YbtRevision&gt;</c> (AssemblyMetadata <c>YbtRevision</c>).</item>
/// <item><c>BuildTime</c> — derleme anı (AssemblyMetadata <c>YbtBuildTime</c>, MSBuild derleme sırasında yazar).</item>
/// </list>
/// Değer okunamazsa "?" / null döner; uydurulmaz.
/// </summary>
public sealed record ProgramVersion(string Version, string? FileVersion, int? Revision, DateTime? BuildTime, string? SourceCommit = null)
{
    public const string RevisionKey = "YbtRevision";

    /// <summary>Revizyon 95: EXE'nin üretildiği git commit'i (kalite kapısı yazar; "-degisiklikli" eki = kaydedilmemiş değişiklikle üretilmiş).</summary>
    public const string SourceCommitKey = "YbtSourceCommit";
    public const string BuildTimeKey = "YbtBuildTime";

    private static ProgramVersion? _current;

    /// <summary>Çalışan programın sürümü. Masaüstü uygulaması açılışta kendi derlemesinden atar; atanmamışsa giriş derlemesinden okunur.</summary>
    public static ProgramVersion Current
    {
        get => _current ??= Read(Assembly.GetEntryAssembly() ?? typeof(ProgramVersion).Assembly);
        set => _current = value;
    }

    /// <summary>"v1.2.3" — ana ekrandaki kısa gösterim.</summary>
    public string Short => "v" + Version;

    /// <summary>Hata kayıtları ve raporlar için tek satır: "YBT v1.2.3 (Revizyon 45, derleme 2027-01-31 09:15)".</summary>
    public string ReportTag
    {
        get
        {
            var parts = new List<string>();
            if (Revision is int r) parts.Add($"Revizyon {r.ToString(CultureInfo.InvariantCulture)}");
            if (BuildTime is DateTime b) parts.Add("derleme " + b.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            if (SourceCommit is { Length: > 0 } c) parts.Add("kaynak " + c);
            return parts.Count == 0 ? $"YBT {Short}" : $"YBT {Short} ({string.Join(", ", parts)})";
        }
    }

    public static ProgramVersion Read(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var metadata = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(a => a.Value is not null)
            .GroupBy(a => a.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last().Value!, StringComparer.Ordinal);
        return FromAttributes(
            assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            assembly.GetName().Version,
            assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version,
            metadata);
    }

    /// <summary>Öznitelik değerlerinden sürüm bilgisi (test edilebilir çekirdek).</summary>
    public static ProgramVersion FromAttributes(string? informational, Version? assemblyVersion, string? fileVersion,
        IReadOnlyDictionary<string, string> metadata)
    {
        string version = CleanInformational(informational)
            ?? (assemblyVersion is null ? null : assemblyVersion.ToString(3))
            ?? "?";
        int? revision = metadata.TryGetValue(RevisionKey, out var rv)
            && int.TryParse(rv, NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) && r > 0 ? r : null;
        DateTime? built = metadata.TryGetValue(BuildTimeKey, out var bt)
            && DateTime.TryParseExact(bt, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var b) ? b : null;
        string? commit = metadata.TryGetValue(SourceCommitKey, out var sc) && !string.IsNullOrWhiteSpace(sc) ? sc.Trim() : null;
        return new ProgramVersion(version, string.IsNullOrWhiteSpace(fileVersion) ? null : fileVersion, revision, built, commit);
    }

    /// <summary>"1.2.3+abc123" → "1.2.3"; boş → null.</summary>
    private static string? CleanInformational(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        int plus = value.IndexOf('+');
        string v = (plus >= 0 ? value[..plus] : value).Trim();
        return v.Length == 0 ? null : v;
    }
}
