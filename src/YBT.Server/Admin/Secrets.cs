using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Ybt.Server.Admin;

/// <summary>
/// Revizyon 58: parola özeti — PBKDF2-HMAC-SHA256, kullanıcı başına 16 bayt rastgele tuz, varsayılan 600.000 tekrar (OWASP önerisi), 32 bayt özet.
/// Saklama biçimi: <c>pbkdf2-sha256$&lt;tekrar&gt;$&lt;tuz base64&gt;$&lt;özet base64&gt;</c>. Karşılaştırma sabit zamanlı. Açık parola hiçbir yere yazılmaz.
/// </summary>
public sealed class PasswordHasher(int iterations = PasswordHasher.DefaultIterations)
{
    public const int DefaultIterations = 600_000;
    private const string Scheme = "pbkdf2-sha256";
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    public int Iterations { get; } = iterations >= 1000 ? iterations : throw new ArgumentOutOfRangeException(nameof(iterations));

    public string Hash(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, HashBytes);
        return string.Create(CultureInfo.InvariantCulture, $"{Scheme}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}");
    }

    /// <summary>Parola özetle eşleşiyor mu. Bozuk / tanınmayan özet her zaman false (istisna yok).</summary>
    public static bool Verify(string password, string stored)
    {
        string[] parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != Scheme) return false;
        if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int iterations) || iterations < 1000 || iterations > 10_000_000) return false;
        byte[] salt, expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }
        if (salt.Length < 8 || expected.Length < 16) return false;
        byte[] actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>Kullanıcı yokken de aynı süre harcanması için kullanılan sahte özet (kullanıcı adı tahminini zorlaştırır).</summary>
    public string DummyHash { get; } = string.Create(CultureInfo.InvariantCulture,
        $"{Scheme}${iterations}${Convert.ToBase64String(new byte[SaltBytes])}${Convert.ToBase64String(new byte[HashBytes])}");

    /// <summary>
    /// Parola kuralı: en az 12, en çok 256 karakter; kullanıcı adını içermez; tek karakterin tekrarı değildir. Uygunsa null, değilse Türkçe neden.
    /// </summary>
    public static string? Problem(string? password, string userName)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 12) return "Parola en az 12 karakter olmalı.";
        if (password.Length > 256) return "Parola en çok 256 karakter olabilir.";
        // Revizyon 59: görünmeyen karakterler (BOM, sıfır genişlikli boşluk, denetim karakteri) kopyala-yapıştır ya da PowerShell boru hattıyla
        // farkında olmadan parolaya girebilir; kaydedilen parola tarayıcıda yazılanla eşleşmez ("parola hatalı"). Bu yüzden reddedilir.
        if (password.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Format
                or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator))
        {
            return "Parola görünmeyen ya da denetim karakteri içeremez (ör. kopyalanan metindeki BOM / sıfır genişlikli boşluk). Parolayı elle yazın.";
        }
        if (char.IsWhiteSpace(password[0]) || char.IsWhiteSpace(password[^1])) return "Parola boşlukla başlayamaz ya da bitemez.";
        if (userName.Trim().Length >= 3 && password.Contains(userName.Trim(), StringComparison.OrdinalIgnoreCase)) return "Parola kullanıcı adını içeremez.";
        if (password.Distinct().Count() < 4) return "Parola en az 4 farklı karakter içermeli.";
        return null;
    }
}

/// <summary>Revizyon 58: rastgele belirteçler (oturum çerezi, entegrasyon anahtarı) ve özetleri. Veritabanında yalnızca SHA-256 özeti saklanır.</summary>
public static class Tokens
{
    /// <summary>256 bit rastgele, URL güvenli base64.</summary>
    public static string New(int bytes = 32) =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Sha256(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
