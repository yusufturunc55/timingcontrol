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

    /// <summary>
    /// Dinleme adreslerini denetler ("http://a;http://b"). Boşsa varsayılan döner. Yerel olmayan adres varsa hata — sunucu başlatılmaz.
    /// </summary>
    public static string ValidateUrls(string? urls)
    {
        if (string.IsNullOrWhiteSpace(urls)) return DefaultUrl;
        var list = urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var bad = list.Where(u => !IsLoopbackUrl(u)).ToList();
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
    public static bool IsLocalDatabaseHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        return host.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .All(h => h.StartsWith('/') || IsLoopbackHost(StripPort(h)));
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
