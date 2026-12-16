using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Timing.Clock;

/// <summary>Revizyon 107: reader'ın isteğe bağlı IP-X saat çerçevelerine verdiği, KANITLANMIŞ yanıt.</summary>
public enum IpxCapability
{
    /// <summary>Henüz kanıtlanmadı (denenmedi ya da bağlantı sorunu nedeniyle karar verilmedi).</summary>
    Unknown,

    /// <summary>IP-X Get-Date'e yanıt YOK; aynı bağlantıda metin getdate yanıtlandı (bağlantı sağlamdı) — protokol desteği yok.</summary>
    GetDateSilent,

    /// <summary>IP-X Get-Date'e reader IP-X olmayan bir yanıtla (ör. "unknown command") karşılık verdi — açık ret.</summary>
    GetDateRejected,
}

/// <summary>Revizyon 107: IP-X Set-Date sonucunun kanıtı (getdate yeniden ölçümüyle).</summary>
public enum IpxSetResult
{
    Unknown,

    /// <summary>Çerçeve saati ayarladı (getdate ile doğrulandı).</summary>
    Effective,

    /// <summary>Çerçeve reddedildi ya da saati değiştirmedi / yanlış ayarladı — metin setdate kullanılır.</summary>
    Ineffective,
}

/// <summary>Revizyon 107: tek reader (adres + kontrol portu) için kalıcı yetenek kaydı.</summary>
/// <param name="HelpDigest">Kaydın dayandığı "help" yanıtının özeti — help değişirse (firmware / cihaz değişimi) kayıt GEÇERSİZ.</param>
public sealed record ReaderCapability(string HelpDigest, IpxCapability IpxGetDate, IpxSetResult IpxSetDate, DateTime DecidedUtc, string Evidence);

/// <summary>
/// Revizyon 107: reader başına haberleşme yöntemi bilgisinin KALICI kaydı (YBT.exe: <c>%LOCALAPPDATA%\YBT\reader-yetenekleri.json</c>,
/// Agent: <c>Config\reader-yetenekleri.json</c>). Kök neden: Revizyon 103 sayacı yalnızca bellekteydi; program / yarış her açıldığında desteklenmeyen
/// IP-X Get-Date yeniden gönderiliyordu (gerçek günlük: her açılışta 2 deneme, 10 dk arayla).
/// <list type="bullet">
/// <item>Kayıt yalnızca KANITLA yazılır (aynı bağlantıda metin getdate yanıtlandıysa); bağlantı sorunu protokol uyumsuzluğu sayılmaz.</item>
/// <item>Kayıt "help" yanıtının özetine bağlıdır ve <see cref="RecheckAfter"/> sonra yeniden doğrulanır (firmware güncellemesi).</item>
/// <item>Dosya bozuksa ÜZERİNE YAZILMAZ (yalnızca bellekte çalışılır, günlüğe yazılır). Yazma geçici dosya + değiştirme ile.</item>
/// <item>Gizli bilgi, IP dışında kişisel / yarış verisi içermez.</item>
/// </list>
/// </summary>
public sealed class ReaderCapabilityStore
{
    /// <summary>Kalıcı karar bu süre sonra (bir kez) yeniden doğrulanır.</summary>
    public static readonly TimeSpan RecheckAfter = TimeSpan.FromDays(30);

    public const string FileName = "reader-yetenekleri.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static readonly object FileLock = new();

    private readonly string? _path;
    private readonly Action<string> _warn;
    private readonly Dictionary<string, ReaderCapability> _items = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private bool _corrupt;

    /// <param name="path">null = yalnızca bellek (testler / yazılamayan ortam).</param>
    public ReaderCapabilityStore(string? path, Action<string>? warn = null)
    {
        _path = path;
        _warn = warn ?? (_ => { });
        if (path is null) return;
        try
        {
            if (File.Exists(path))
            {
                var data = JsonSerializer.Deserialize<Dictionary<string, ReaderCapability>>(File.ReadAllText(path), Json);
                if (data is null) throw new JsonException("boş içerik");
                foreach (var kv in data) _items[kv.Key] = kv.Value;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _corrupt = true;
            _warn($"Revizyon 107: reader yetenek kaydı okunamadı ({path}): {ex.Message} — dosyaya YAZILMAYACAK, yalnızca bu oturumda bellekte tutulacak.");
        }
    }

    public string? Path => _path;

    /// <summary>Yalnızca bellek (testler).</summary>
    public static ReaderCapabilityStore InMemory() => new(null);

    public static string Digest(string help)
    {
        string norm = string.Join("\n", help.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(norm)))[..16].ToLowerInvariant();
    }

    /// <summary>Geçerli kayıt (aynı help özeti, <see cref="RecheckAfter"/> dolmamış) ya da null.</summary>
    public ReaderCapability? Get(string endpoint, string help, DateTime nowUtc)
    {
        lock (_gate)
        {
            if (!_items.TryGetValue(endpoint, out var c)) return null;
            if (c.HelpDigest != Digest(help) || nowUtc - c.DecidedUtc > RecheckAfter) return null;
            return c;
        }
    }

    public void Set(string endpoint, string help, Func<ReaderCapability?, ReaderCapability> update, DateTime nowUtc)
    {
        Dictionary<string, ReaderCapability> snapshot;
        lock (_gate)
        {
            _items.TryGetValue(endpoint, out var old);
            if (old is not null && (old.HelpDigest != Digest(help) || nowUtc - old.DecidedUtc > RecheckAfter)) old = null;
            _items[endpoint] = update(old);
            snapshot = new(_items, StringComparer.OrdinalIgnoreCase);
        }
        Save(endpoint, snapshot);
    }

    private void Save(string endpoint, Dictionary<string, ReaderCapability> snapshot)
    {
        if (_path is null || _corrupt) return;
        lock (FileLock)
        {
            try
            {
                // Aynı dosyayı kullanan başka bir süreç (ör. ikinci YBT penceresi) kendi reader'larını yazmış olabilir: diğer kayıtlar korunur.
                if (File.Exists(_path))
                {
                    var disk = JsonSerializer.Deserialize<Dictionary<string, ReaderCapability>>(File.ReadAllText(_path), Json);
                    if (disk is null) throw new JsonException("boş içerik");
                    foreach (var kv in disk)
                        if (!string.Equals(kv.Key, endpoint, StringComparison.OrdinalIgnoreCase)) snapshot[kv.Key] = kv.Value;
                }
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path)!);
                string tmp = _path + ".yaziliyor";
                File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, Json), new UTF8Encoding(false));
                File.Move(tmp, _path, overwrite: true);
            }
            catch (JsonException ex)
            {
                _corrupt = true;
                _warn($"Revizyon 107: reader yetenek kaydı bozuk ({_path}): {ex.Message} — dosyaya YAZILMAYACAK.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _warn($"Revizyon 107: reader yetenek kaydı yazılamadı ({_path}): {ex.Message} — karar yalnızca bu oturumda geçerli.");
            }
        }
    }
}
