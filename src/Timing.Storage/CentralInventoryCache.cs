using System.Text.Json;
using System.Text.Json.Serialization;

namespace Timing.Storage;

/// <summary>Revizyon 60: merkezi envanterdeki bilgisayar (Web Admin). Kimlik = <paramref name="Uid"/> (GUID; ad / adres değişse de aynı kalır).</summary>
public sealed record CentralComputer(string Uid, string Name, string Address, bool Enabled, string Description);

/// <summary>
/// Revizyon 60: merkezi envanterdeki reader. <paramref name="ComputerUid"/>: bağlı olduğu bilgisayarın kimliği (yoksa null). IP yerel ağ adresidir,
/// kimlik değildir — farklı bilgisayarların arkasındaki reader'lar aynı IP'yi kullanabilir.
/// </summary>
/// <param name="TcpPort">Ham chip VERİ portu (boş = IPICO varsayılanı).</param>
/// <param name="ControlPort">Revizyon 98: IPICO kontrol (saat) portu; boş = alanı göndermeyen eski sunucu (varsayılan 9999 kullanılır).</param>
public sealed record CentralReader(string Uid, string Name, string Ip, int? TcpPort, string? ComputerUid, string ConnectionMethod, bool Enabled, string Description,
    int? ControlPort = null);

/// <summary>
/// Revizyon 60: merkezi sunucudan alınan son SAĞLAM envanterin yerel önbelleği. Her sunucu adresi ayrı dosyada
/// (<c>&lt;uygulama verisi&gt;\merkezi-envanter\&lt;adres özeti&gt;.json</c>) — farklı sunucuların envanterleri karışmaz; dosyadaki adres de denetlenir.
/// Yalnızca TAM ve DOĞRULANMIŞ anlık görüntü yazılır (geçici dosya + değiştirme); başarısız / yarım kalan senkronizasyon önbelleğe dokunmaz.
/// Bozuk önbellek dosyası silinmez (yeni sağlam görüntü yazılmadan önce yanına kopyalanır). API anahtarı bu dosyaya yazılmaz.
/// Yarış veritabanlarına yazılmaz: yarışlar seçildikleri andaki cihaz bilgisini kendi kayıtlarında tutar.
/// </summary>
public sealed class CentralInventoryCache
{
    public const string FolderName = "merkezi-envanter";

    public int Format { get; set; } = 1;
    public string ServerUrl { get; set; } = "";
    /// <summary>İçeriğin sunucudan alındığı an (UTC).</summary>
    public DateTime FetchedUtc { get; set; }
    /// <summary>Son başarılı senkronizasyon (değişiklik olmasa da — HTTP 304) (UTC).</summary>
    public DateTime LastSuccessUtc { get; set; }
    public long Revision { get; set; }
    public string ContentSha256 { get; set; } = "";
    public string? ETag { get; set; }
    public List<CentralComputer> Computers { get; set; } = [];
    public List<CentralReader> Readers { get; set; } = [];

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    public static string FileFor(string appRoot, string serverUrl) =>
        Path.Combine(appRoot, FolderName, CentralSecretStore.ServerHash(serverUrl) + ".json");

    /// <summary>
    /// Önbelleği okur. Yoksa null (<paramref name="problem"/> null). Bozuk / başka sunucuya ait / doğrulanamayan dosyada null ve neden — dosyaya
    /// dokunulmaz.
    /// </summary>
    public static CentralInventoryCache? Load(string path, string serverUrl, out string? problem)
    {
        problem = null;
        if (!File.Exists(path)) return null;
        try
        {
            var cache = JsonSerializer.Deserialize<CentralInventoryCache>(File.ReadAllText(path), JsonOptions) ?? throw new JsonException("boş dosya");
            cache.Computers = [.. cache.Computers.Where(c => c is not null)];
            cache.Readers = [.. cache.Readers.Where(r => r is not null)];
            if (!SameServer(cache.ServerUrl, serverUrl))
            {
                problem = $"Önbellek başka bir sunucuya ait ({cache.ServerUrl}); kullanılmadı.";
                return null;
            }
            var issues = Validate(cache);
            if (issues.Count > 0)
            {
                problem = "Önbellek doğrulanamadı: " + string.Join("; ", issues.Take(5));
                return null;
            }
            return cache;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            problem = "Önbellek okunamadı: " + ex.Message;
            return null;
        }
    }

    public static bool SameServer(string a, string b) =>
        string.Equals((a ?? "").Trim().TrimEnd('/'), (b ?? "").Trim().TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Anlık görüntünün iç tutarlılığı: kimlikler GUID ve tekil, adlar dolu, reader'ın bilgisayarı listede, port aralığı.</summary>
    public static IReadOnlyList<string> Validate(CentralInventoryCache cache)
    {
        var problems = new List<string>();
        var pcIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in cache.Computers)
        {
            if (!Guid.TryParse(c.Uid, out _)) problems.Add($"bilgisayar kimliği geçersiz: {c.Uid}");
            else if (!pcIds.Add(c.Uid)) problems.Add($"tekrar eden bilgisayar kimliği: {c.Uid}");
            if (string.IsNullOrWhiteSpace(c.Name)) problems.Add($"adsız bilgisayar: {c.Uid}");
        }
        var readerIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in cache.Readers)
        {
            if (!Guid.TryParse(r.Uid, out _)) problems.Add($"reader kimliği geçersiz: {r.Uid}");
            else if (!readerIds.Add(r.Uid)) problems.Add($"tekrar eden reader kimliği: {r.Uid}");
            if (string.IsNullOrWhiteSpace(r.Name)) problems.Add($"adsız reader: {r.Uid}");
            if (r.TcpPort is < 1 or > 65535) problems.Add($"{r.Name}: geçersiz port {r.TcpPort}");
            if (r.ControlPort is < 1 or > 65535) problems.Add($"{r.Name}: geçersiz kontrol portu {r.ControlPort}");
            if (r.ComputerUid is { Length: > 0 } pc && !pcIds.Contains(pc)) problems.Add($"{r.Name}: bilinmeyen bilgisayar kimliği {pc}");
        }
        if (string.IsNullOrWhiteSpace(cache.ServerUrl)) problems.Add("sunucu adresi yok");
        return problems;
    }

    /// <summary>
    /// Önbelleği atomik yazar (geçici dosya → değiştirme). Var olan dosya okunamıyorsa önce yanına <c>.bozuk-&lt;zaman&gt;</c> kopyası alınır (silinmez).
    /// Doğrulanmamış içerik yazılmaz.
    /// </summary>
    public void Save(string path, DateTime nowUtc)
    {
        var issues = Validate(this);
        if (issues.Count > 0) throw new InvalidDataException("Merkezi envanter doğrulanamadı, önbelleğe yazılmadı: " + string.Join("; ", issues.Take(5)));
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        if (File.Exists(path) && Load(path, ServerUrl, out string? problem) is null && problem is not null)
        {
            File.Copy(path, path + ".bozuk-" + nowUtc.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture), overwrite: true);
        }
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }
}
