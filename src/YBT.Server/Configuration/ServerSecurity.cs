using System.Net;

namespace Ybt.Server.Configuration;

/// <summary>
/// Revizyon 56: ilk aşamanın ağ kuralları. Sunucu YALNIZCA yerel döngü adresinde (127.0.0.1 / ::1 / localhost) dinler; PostgreSQL'e yalnızca aynı
/// makineden (localhost ya da Unix soketi) bağlanılır. Kural dışı yapılandırmada sunucu BAŞLAMAZ (dış ağa açılmaz). Dış erişim, kimlik doğrulama ve
/// HTTPS ileride ayrı bir revizyonla (kullanıcı onayıyla) eklenecek; bu sınıf o zamana kadar gevşetilmez.
/// </summary>
public static class ServerSecurity
{
    /// <summary>Dinleme adresi verilmediğinde kullanılan varsayılan (yalnızca bu makine).</summary>
    public const string DefaultUrl = "http://127.0.0.1:5080";

    /// <summary>Adres yerel döngü mü (localhost, 127.0.0.0/8, ::1). Joker (*, +, 0.0.0.0, ::) ve diğer adresler reddedilir.</summary>
    public static bool IsLoopbackUrl(string url)
    {
        string text = url.Trim();
        // Kestrel jokerleri Uri ile ayrıştırılamaz: "http://*:5080", "http://+:5080".
        if (text.Contains("://*", StringComparison.Ordinal) || text.Contains("://+", StringComparison.Ordinal)) return false;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme is not ("http" or "https")) return false;
        return IsLoopbackHost(uri.Host);
    }

    /// <summary>Ana makine adı yerel mi: "localhost" ya da döngü IP'si.</summary>
    public static bool IsLoopbackHost(string host)
    {
        string h = host.Trim().Trim('[', ']');
        if (h.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(h, out var ip) && IPAddress.IsLoopback(ip);
    }

    // ---- Revizyon 59: Docker container modu ----
    /// <summary>Yapılandırma anahtarı: "Container" değeri container modunu ister (Dockerfile ortam değişkeni Ybt__Deployment__Mode).</summary>
    public const string DeploymentModeKey = "Ybt:Deployment:Mode";
    /// <summary>Container modunda izin verilen PostgreSQL servis adları (Docker iç ağı; ör. "postgres"), ";" ile.</summary>
    public const string DatabaseHostsKey = "Ybt:Deployment:DatabaseHosts";

    /// <summary>
    /// Container modu YALNIZCA iki koşul birlikteyse açılır: yapılandırma açıkça "Container" ister VE süreç gerçekten bir container'dadır
    /// (Microsoft .NET imajlarının koyduğu DOTNET_RUNNING_IN_CONTAINER=true). Windows / Ubuntu systemd kurulumunda kurallar DEĞİŞMEZ.
    /// Container içinde dinleme adresi container'ın kendi ağ arayüzüdür; dışarıya açılma Docker Compose'da denetlenir: YBT.Server ve PostgreSQL
    /// port YAYINLAMAZ, yalnızca iç (internet erişimsiz) Docker ağındadır; dışarıya yalnızca Nginx 127.0.0.1'e yayınlanır.
    /// </summary>
    public static bool IsContainerMode(IConfiguration config, Func<string, string?>? environment = null)
    {
        environment ??= Environment.GetEnvironmentVariable;
        return string.Equals(config[DeploymentModeKey], "Container", StringComparison.OrdinalIgnoreCase)
            && string.Equals(environment("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Container modunda kabul edilen tüm-arayüz dinleme adresi (yalnızca http): http://0.0.0.0:port, http://+:port, http://*:port, http://[::]:port.</summary>
    public static bool IsContainerListenUrl(string url)
    {
        string text = url.Trim();
        foreach (var prefix in new[] { "http://0.0.0.0:", "http://+:", "http://*:", "http://[::]:" })
        {
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return int.TryParse(text[prefix.Length..].TrimEnd('/'), out int port) && port is > 0 and <= 65535;
            }
        }
        return false;
    }

    /// <summary>Dinleme adresine izin var mı: her zaman döngü adresi; container modunda ayrıca container ağ arayüzü.</summary>
    public static bool IsAllowedListenUrl(string url, bool containerMode) => IsLoopbackUrl(url) || (containerMode && IsContainerListenUrl(url));

    /// <summary>Docker Compose servis adı biçimi (tek etiket: harf, rakam, tire; nokta / IP yok).</summary>
    public static bool IsServiceName(string host) =>
        host.Length is > 0 and <= 63 && char.IsAsciiLetterLower(host[0]) && host.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');

    /// <summary>Container modunda izin verilen veritabanı servis adları (yapılandırmadan; yalnızca servis adı biçimindekiler).</summary>
    public static IReadOnlyList<string> AllowedDatabaseServices(IConfiguration config, Func<string, string?>? environment = null) =>
        IsContainerMode(config, environment)
            ? (config[DatabaseHostsKey] ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(IsServiceName).ToList()
            : [];

    /// <summary>
    /// Dinleme adreslerini denetler ("http://a;http://b"). Boşsa varsayılan döner. Yerel olmayan adres varsa hata — sunucu başlatılmaz.
    /// </summary>
    public static string ValidateUrls(string? urls) => ValidateUrls(urls, containerMode: false);

    /// <summary>Revizyon 59: container modunda container ağ arayüzü de kabul edilir (yalnızca http).</summary>
    public static string ValidateUrls(string? urls, bool containerMode)
    {
        if (string.IsNullOrWhiteSpace(urls)) return DefaultUrl;
        var list = urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var bad = list.Where(u => !IsAllowedListenUrl(u, containerMode)).ToList();
        if (bad.Count > 0)
        {
            throw new InvalidOperationException(
                "Güvenlik: YBT.Server bu aşamada yalnızca yerel adreste (127.0.0.1 / ::1 / localhost) dinleyebilir. Reddedilen adres: "
                + string.Join(", ", bad) + ". Dış ağ erişimi henüz açılmadı (Nginx / güvenlik duvarı ayarları değiştirilmez).");
        }
        return string.Join(';', list);
    }

    /// <summary>
    /// PostgreSQL ana makinesi yerel mi: localhost, döngü IP'si ya da Unix soket klasörü ("/var/run/postgresql"). Birden çok ana makine
    /// ("a,b") verilirse hepsi yerel olmalı.
    /// </summary>
    public static bool IsLocalDatabaseHost(string? host) => IsLocalDatabaseHost(host, []);

    /// <summary>Revizyon 59: container modunda ayrıca izin verilen Docker servis adları (ör. "postgres").</summary>
    public static bool IsLocalDatabaseHost(string? host, IReadOnlyCollection<string> allowedServices)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        return host.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .All(h => h.StartsWith('/') || IsLoopbackHost(StripPort(h))
                || allowedServices.Contains(StripPort(h), StringComparer.OrdinalIgnoreCase));
    }

    private static string StripPort(string host)
    {
        // "localhost:5432", "[::1]:5432" → ana makine; çıplak IPv6 ("::1") olduğu gibi.
        if (host.StartsWith('['))
        {
            int end = host.IndexOf(']', StringComparison.Ordinal);
            return end > 0 ? host[1..end] : host;
        }
        int colon = host.LastIndexOf(':');
        return colon > 0 && host.IndexOf(':') == colon ? host[..colon] : host;
    }
}
