using Microsoft.Extensions.Logging.Abstractions;
using Ybt.Server.Database;

namespace Ybt.Server.Admin;

/// <summary>
/// Revizyon 58: sunucu konsolu komutları (web sunucusu BAŞLATILMAZ). İlk yönetici yalnızca buradan oluşturulur — varsayılan / sabit parola yoktur,
/// parola sunucu terminalinde gizli girilir (iki kez), sohbet / dosya / komut satırı ile verilmez. Kullanım (deploy/yonetici-olustur.sh sarar):
/// <code>
/// dotnet YBT.Server.dll --yonetici-olustur &lt;ad&gt; --ortam-dosyasi /etc/ybt-server/ybt-server.env --parola-dosyasi /etc/ybt-server/db-password
/// dotnet YBT.Server.dll --parola-sifirla  &lt;ad&gt; ...
/// </code>
/// Veritabanı bağlantısı servisle aynı yapılandırmadan (ortam dosyası + LoadCredential'daki parola dosyası); parola günlüğe yazılmaz.
/// </summary>
public static class AdminCli
{
    public const string CreateAdmin = "--yonetici-olustur";
    public const string ResetPassword = "--parola-sifirla";
    public const string EnvFile = "--ortam-dosyasi";
    public const string DbPasswordFile = "--parola-dosyasi";
    /// <summary>
    /// Revizyon 59: otomasyon (Docker test ortamı, YBT-AdminOlustur.ps1 boru hattı) için yeni yönetici parolası STANDART GİRDİDEN bir satır olarak
    /// okunur. Parola komut satırına (süreç listesinde görünür) ya da dosyaya yazılmaz; varsayılan / sabit parola yine yoktur.
    /// </summary>
    public const string PasswordFromStdin = "--parola-stdin";

    public static bool IsCommand(string[] args) => args.Contains(CreateAdmin) || args.Contains(ResetPassword);

    /// <summary>Komutu çalıştırır; çıkış kodu (0 başarı). <paramref name="readSecret"/> gizli giriş okur (testte sahte).</summary>
    public static async Task<int> RunAsync(string[] args, Func<IConfiguration, IAdminStore> storeFactory, Func<string, string?> readSecret, TextWriter output,
        PasswordHasher? hasher = null, TextReader? stdin = null)
    {
        string? command = args.Contains(CreateAdmin) ? CreateAdmin : args.Contains(ResetPassword) ? ResetPassword : null;
        string? userName = command is null ? null : Value(args, command);
        if (command is null || string.IsNullOrWhiteSpace(userName))
        {
            output.WriteLine($"Kullanım: YBT.Server {CreateAdmin} <kullanıcı-adı> | {ResetPassword} <kullanıcı-adı> [{EnvFile} <dosya>] [{DbPasswordFile} <dosya>] [{PasswordFromStdin}]");
            return 2;
        }
        if (command == CreateAdmin && AuthService.UserNameProblem(userName) is { } np)
        {
            output.WriteLine("HATA: " + np);
            return 2;
        }

        var values = new Dictionary<string, string?>();
        if (Value(args, EnvFile) is { } envFile)
        {
            if (!File.Exists(envFile))
            {
                output.WriteLine($"HATA: ortam dosyası yok: {envFile}");
                return 1;
            }
            foreach (var (key, value) in ReadEnvironmentFile(File.ReadAllLines(envFile))) values[key.Replace("__", ":", StringComparison.Ordinal)] = value;
        }
        if (Value(args, DbPasswordFile) is { } pwFile) values[DatabaseSettings.PasswordFileKey] = pwFile;
        var config = new ConfigurationBuilder().AddEnvironmentVariables().AddInMemoryCollection(values).Build();

        IAdminStore store = storeFactory(config);
        try
        {
            var schema = await store.EnsureSchemaAsync(CancellationToken.None).ConfigureAwait(false);
            if (!schema.Usable)
            {
                output.WriteLine("HATA: veritabanı kullanılamıyor: " + schema.Message);
                return 1;
            }
            if (args.Contains(PasswordFromStdin))
            {
                // Tek satır okunur ve iki giriş olarak kullanılır (borudan gelen parola yeniden yazılamaz).
                string? piped = stdin is null ? null : await stdin.ReadLineAsync().ConfigureAwait(false);
                // PowerShell 5.1 boru hattı UTF-8 BOM ekler (Revizyon 59 kök nedeni): yalnızca baştaki BOM kodlama artığıdır ve atılır; kalan
                // görünmez karakterler parola kuralıyla (PasswordHasher.Problem) reddedilir.
                piped = piped?.TrimEnd('\r').TrimStart('﻿');
                readSecret = _ => piped;
            }
            string? first = readSecret($"\"{userName}\" için yeni parola (en az 12 karakter, ekranda görünmez): ");
            if (first is null)
            {
                output.WriteLine("HATA: parola okunamadı (bu komut etkileşimli terminal ister).");
                return 1;
            }
            if (PasswordHasher.Problem(first, userName) is { } pp)
            {
                output.WriteLine("HATA: " + pp);
                return 1;
            }
            string? second = readSecret("Parolayı yeniden girin: ");
            if (second != first)
            {
                output.WriteLine("HATA: parolalar aynı değil. Hiçbir değişiklik yapılmadı.");
                return 1;
            }
            var auth = new AuthService(store, hasher ?? new PasswordHasher(), TimeProvider.System, new AuthOptions(), NullLogger<AuthService>.Instance);
            if (command == CreateAdmin)
            {
                var user = await auth.CreateAdminFromConsoleAsync(userName, first, CancellationToken.None).ConfigureAwait(false);
                output.WriteLine($"Tamam: \"{user.UserName}\" yönetici olarak oluşturuldu. Web Admin'e bu kullanıcıyla giriş yapabilirsiniz.");
            }
            else
            {
                await auth.ResetPasswordFromConsoleAsync(userName, first, CancellationToken.None).ConfigureAwait(false);
                output.WriteLine($"Tamam: \"{userName}\" parolası sıfırlandı; hesap etkin, kilit kaldırıldı, açık oturumlar kapatıldı.");
            }
            return 0;
        }
        catch (AdminValidationException ex)
        {
            output.WriteLine("HATA: " + ex.Message);
            return 1;
        }
        catch (StoreUnavailableException ex)
        {
            output.WriteLine("HATA: " + ex.Message);
            return 1;
        }
        finally
        {
            if (store is IAsyncDisposable d) await d.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static string? Value(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[i + 1] : null;
    }

    /// <summary>systemd EnvironmentFile biçimi: <c>ANAHTAR=değer</c>; boş ve # ile başlayan satırlar atlanır, değerin çevresindeki tırnaklar atılır.</summary>
    public static IEnumerable<(string Key, string Value)> ReadEnvironmentFile(IEnumerable<string> lines)
    {
        foreach (var raw in lines)
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            int eq = line.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0) continue;
            string key = line[..eq].Trim();
            string value = line[(eq + 1)..].Trim();
            if (value.Length >= 2 && ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\''))) value = value[1..^1];
            yield return (key, value);
        }
    }

    /// <summary>Terminalden gizli satır okur (karakterler gösterilmez). Girdi yönlendirilmişse null (parola dosyadan / borudan alınmaz).</summary>
    public static string? ReadHiddenLine(string prompt)
    {
        if (System.Console.IsInputRedirected) return null;
        System.Console.Write(prompt);
        var buffer = new System.Text.StringBuilder();
        while (true)
        {
            var key = System.Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace)
            {
                if (buffer.Length > 0) buffer.Length--;
                continue;
            }
            if (!char.IsControl(key.KeyChar)) buffer.Append(key.KeyChar);
        }
        System.Console.WriteLine();
        return buffer.ToString();
    }
}
