using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Timing.Storage;

/// <summary>
/// Revizyon 60: merkezi sunucu envanter API anahtarının (<c>inventory:read</c>) şifreli saklanması. Anahtar Windows veri koruması (DPAPI,
/// <c>CryptProtectData</c>, GEÇERLİ KULLANICI kapsamı + uygulamaya özel ek entropi) ile şifrelenir; dosyada yalnızca şifreli bayt dizisi (Base64)
/// tutulur — açık metin YOK. Dosya uygulama verisi klasöründedir (<c>%LOCALAPPDATA%\YBT</c>); yarış klasörlerine, günlüklere, dışa aktarılan
/// dosyalara ve <c>ayarlar.json</c>'a yazılmaz. Her sunucu adresi için ayrı kayıt (adresin SHA-256 özeti) — farklı sunucuların anahtarları
/// karışmaz. Başka bir Windows kullanıcısı / başka bilgisayar dosyayı çözemez (yeniden girilmesi gerekir). Web Admin yönetici parolası
/// SAKLANMAZ: yalnızca salt okunur envanter anahtarı.
/// </summary>
public sealed class CentralSecretStore(string path)
{
    public const string FileName = "merkezi-anahtar.json";

    public string Path { get; } = path;

    /// <summary>Sunucu adresinin kalıcı özeti (dosya / kayıt anahtarı). Adres küçük harfe çevrilir, sondaki / atılır.</summary>
    public static string ServerHash(string serverUrl)
    {
        string normalized = (serverUrl ?? "").Trim().TrimEnd('/').ToLowerInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..24].ToLowerInvariant();
    }

    /// <summary>Bu sunucu için kayıtlı anahtar var mı (çözülmeden).</summary>
    public bool Has(string serverUrl) => ReadAll().ContainsKey(ServerHash(serverUrl));

    /// <summary>Anahtarı çözer. Yoksa ya da çözülemiyorsa (başka kullanıcı / bilgisayar, bozuk dosya) null ve neden.</summary>
    public string? Read(string serverUrl, out string? problem)
    {
        problem = null;
        if (!ReadAll().TryGetValue(ServerHash(serverUrl), out string? stored)) return null;
        try
        {
            byte[] clear = Unprotect(Convert.FromBase64String(stored), Entropy(serverUrl));
            try
            {
                return Encoding.UTF8.GetString(clear);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(clear);
            }
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or PlatformNotSupportedException)
        {
            problem = "Kayıtlı API anahtarı çözülemedi (başka Windows kullanıcısı / bilgisayarda şifrelenmiş ya da dosya bozuk). Anahtarı yeniden girin.";
            return null;
        }
    }

    /// <summary>Anahtarı şifreleyip kaydeder (önceki kaydın üzerine). Boş anahtar kabul edilmez.</summary>
    public void Save(string serverUrl, string secret)
    {
        string value = (secret ?? "").Trim();
        if (value.Length == 0) throw new ArgumentException("API anahtarı boş.");
        if (value.Any(char.IsControl) || value.Any(char.IsWhiteSpace)) throw new ArgumentException("API anahtarı boşluk / denetim karakteri içeremez.");
        byte[] clear = Encoding.UTF8.GetBytes(value);
        try
        {
            var all = ReadAll();
            all[ServerHash(serverUrl)] = Convert.ToBase64String(Protect(clear, Entropy(serverUrl)));
            WriteAll(all);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
        }
    }

    /// <summary>Bu sunucunun anahtarını siler (başka sunucuların kayıtları kalır).</summary>
    public bool Remove(string serverUrl)
    {
        var all = ReadAll();
        if (!all.Remove(ServerHash(serverUrl))) return false;
        WriteAll(all);
        return true;
    }

    private Dictionary<string, string> ReadAll()
    {
        try
        {
            if (!File.Exists(Path)) return new(StringComparer.Ordinal);
            var file = JsonSerializer.Deserialize<StoreFile>(File.ReadAllText(Path));
            return new Dictionary<string, string>(file?.Keys ?? [], StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            // Bozuk anahtar dosyası: içinde yalnızca şifreli baytlar vardır; anahtar yok sayılır, kullanıcı yeniden girer (Save dosyayı yeniden yazar).
            return new(StringComparer.Ordinal);
        }
    }

    private void WriteAll(Dictionary<string, string> all)
    {
        string? dir = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string temp = Path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new StoreFile { Keys = all }, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, Path, overwrite: true);
    }

    private sealed class StoreFile
    {
        public int Format { get; set; } = 1;
        public string Note { get; set; } = "YBT merkezi sunucu envanter anahtarlari - Windows DPAPI (CurrentUser) ile sifreli. Acik metin degildir.";
        public Dictionary<string, string> Keys { get; set; } = [];
    }

    private static byte[] Entropy(string serverUrl) => Encoding.UTF8.GetBytes("YBT-merkezi-envanter-v1|" + ServerHash(serverUrl));

    // ---- Windows DPAPI (crypt32) — ek paket gerektirmez.

    private const int CryptProtectUiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref DataBlob dataIn, string? description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);

    public static byte[] Protect(byte[] clear, byte[] entropy) => Transform(clear, entropy, protect: true);

    public static byte[] Unprotect(byte[] cipher, byte[] entropy) => Transform(cipher, entropy, protect: false);

    private static byte[] Transform(byte[] input, byte[] entropy, bool protect)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Şifreli anahtar saklama yalnızca Windows'ta (DPAPI) desteklenir.");
        var inHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
        var entHandle = GCHandle.Alloc(entropy, GCHandleType.Pinned);
        try
        {
            var dataIn = new DataBlob { Size = input.Length, Data = inHandle.AddrOfPinnedObject() };
            var ent = new DataBlob { Size = entropy.Length, Data = entHandle.AddrOfPinnedObject() };
            bool ok = protect
                ? CryptProtectData(ref dataIn, "YBT", ref ent, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out var dataOut)
                : CryptUnprotectData(ref dataIn, IntPtr.Zero, ref ent, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out dataOut);
            if (!ok) throw new CryptographicException(Marshal.GetLastPInvokeError());
            try
            {
                byte[] result = new byte[dataOut.Size];
                Marshal.Copy(dataOut.Data, result, 0, dataOut.Size);
                return result;
            }
            finally
            {
                if (dataOut.Data != IntPtr.Zero) LocalFree(dataOut.Data);
            }
        }
        finally
        {
            inHandle.Free();
            entHandle.Free();
        }
    }
}
