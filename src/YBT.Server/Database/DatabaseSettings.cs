using Microsoft.Extensions.Configuration.Json;
using Npgsql;
using Ybt.Server.Configuration;

namespace Ybt.Server.Database;

/// <summary>
/// Revizyon 56: PostgreSQL bağlantı ayarları. Parola KAYNAK KODDA ve paketteki appsettings.json'da BULUNMAZ; sunucuda güvenli yapılandırmadan gelir:
/// <list type="number">
/// <item>Önerilen: parola dosyası — systemd <c>LoadCredential=ybt-db-password:/etc/ybt-server/db-password</c> (yalnızca root okur; servis
/// <c>$CREDENTIALS_DIRECTORY/ybt-db-password</c> üzerinden görür) ya da <c>Ybt__Database__PasswordFile</c>.</item>
/// <item>Bağlantı metni (<c>ConnectionStrings__Ybt</c>) ortam dosyasında, parolasız: Host / Port / Database / Username.</item>
/// <item>Parola bağlantı metnindeyse yalnızca ortam değişkeninden kabul edilir (uyarıyla); bir JSON ayar dosyasından gelirse sunucu bağlanmaz.</item>
/// </list>
/// Ana makine yalnızca yerel (localhost / döngü IP'si / Unix soketi). Parola hiçbir günlüğe, yanıta ya da hata metnine yazılmaz (<see cref="Description"/> maskelidir).
/// </summary>
public sealed class DatabaseSettings
{
    public const string ConnectionStringName = "Ybt";
    public const string ConnectionStringKey = "ConnectionStrings:" + ConnectionStringName;
    public const string PasswordFileKey = "Ybt:Database:PasswordFile";
    /// <summary>systemd LoadCredential= ile verilen kimlik bilgisinin adı.</summary>
    public const string CredentialName = "ybt-db-password";

    private DatabaseSettings(string? connectionString, string description, string? problem, string? warning)
    {
        ConnectionString = connectionString;
        Description = description;
        Problem = problem;
        Warning = warning;
    }

    /// <summary>Parolayı da içeren tam bağlantı metni (yalnızca bellekte; ASLA günlüğe yazılmaz). Sorun varsa null.</summary>
    internal string? ConnectionString { get; }

    /// <summary>Günlük / yanıt için maskeli açıklama (parola yok).</summary>
    public string Description { get; }

    /// <summary>Bağlantı kurulamayacak yapılandırma sorunu (yoksa null).</summary>
    public string? Problem { get; }

    /// <summary>Çalışmayı engellemeyen güvenlik uyarısı.</summary>
    public string? Warning { get; }

    public bool IsConfigured => ConnectionString is not null;

    public static DatabaseSettings Load(IConfiguration config, Func<string, string?>? environment = null)
    {
        environment ??= Environment.GetEnvironmentVariable;
        string? raw = config.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new DatabaseSettings(null, "yapılandırılmadı", "Veritabanı bağlantısı yapılandırılmadı (ConnectionStrings__Ybt tanımlı değil).", null);
        }
        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(raw);
        }
        catch (ArgumentException)
        {
            // Hata metni bağlantı metnini (parolayı) içerebilir: yalnızca genel neden yazılır.
            return new DatabaseSettings(null, "geçersiz", "Veritabanı bağlantı metni okunamadı (biçim hatası). Değer günlüğe yazılmadı.", null);
        }

        string description = Describe(builder, "yok");
        // Revizyon 59: container modunda yalnızca yapılandırılmış Docker servis adı (iç ağdaki PostgreSQL container'ı) da yerel sayılır.
        var services = ServerSecurity.AllowedDatabaseServices(config, environment);
        if (!ServerSecurity.IsLocalDatabaseHost(builder.Host, services))
        {
            return new DatabaseSettings(null, description,
                $"Güvenlik: PostgreSQL ana makinesi yerel olmalı (localhost / 127.0.0.1 / ::1 / Unix soketi"
                + (services.Count > 0 ? " / Docker servisi " + string.Join(", ", services) : "") + $"). Verilen: \"{builder.Host}\".", null);
        }

        string? warning = null;
        string source;
        bool inline = !string.IsNullOrEmpty(builder.Password);
        if (inline)
        {
            if (FromJsonFile(config, ConnectionStringKey))
            {
                return new DatabaseSettings(null, Describe(builder, "ayar dosyasında (reddedildi)"),
                    "Güvenlik: parola bir JSON ayar dosyasında bulundu; kullanılmadı. Parolayı parola dosyasına (LoadCredential) taşıyın.", null);
            }
            source = "ortam değişkeninde";
            warning = "Parola bağlantı metninde (ortam değişkeni). Önerilen: parola dosyası (systemd LoadCredential).";
        }
        else if (PasswordFile(config, environment) is { } file)
        {
            string password;
            try
            {
                password = File.ReadAllText(file).TrimEnd('\r', '\n');
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new DatabaseSettings(null, Describe(builder, "dosyadan (okunamadı)"),
                    $"Parola dosyası okunamadı ({ex.GetType().Name}). Dosya izinlerini denetleyin.", null);
            }
            if (password.Length == 0)
            {
                return new DatabaseSettings(null, Describe(builder, "dosyadan (boş)"), "Parola dosyası boş.", null);
            }
            builder.Password = password;
            source = "dosyadan";
        }
        else
        {
            // Parolasız: PostgreSQL peer / pgpass ile kimlik doğrulaması olabilir — bağlantı denemesi sonucu gösterir.
            source = "tanımsız (pgpass / peer)";
        }

        builder.ApplicationName ??= "YBT.Server";
        if (builder.Timeout is 0 or > 15) builder.Timeout = 5;
        if (builder.CommandTimeout is 0 or > 30) builder.CommandTimeout = 5;
        return new DatabaseSettings(builder.ConnectionString, Describe(builder, source), null, warning);
    }

    private static string? PasswordFile(IConfiguration config, Func<string, string?> environment)
    {
        if (config[PasswordFileKey] is { Length: > 0 } configured) return configured;
        if (environment("CREDENTIALS_DIRECTORY") is { Length: > 0 } dir)
        {
            string path = Path.Combine(dir, CredentialName);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    /// <summary>Değer bir JSON dosyası sağlayıcısından mı geliyor (son kazanan sağlayıcı).</summary>
    private static bool FromJsonFile(IConfiguration config, string key)
    {
        if (config is not IConfigurationRoot root) return false;
        foreach (var provider in root.Providers.Reverse())
        {
            if (provider.TryGet(key, out _)) return provider is JsonConfigurationProvider;
        }
        return false;
    }

    private static string Describe(NpgsqlConnectionStringBuilder b, string passwordSource) =>
        $"Host={b.Host}; Port={b.Port}; Database={b.Database}; Username={b.Username}; Parola: {passwordSource}";
}
