using System.Net;
using System.Net.Sockets;

namespace Ybt.Agent.Core;

/// <summary>Adres denetimi sonucu. <see cref="Address"/> sonda "/" olan kök adres; <see cref="Normalized"/> kaydedilen biçim.</summary>
public sealed record ServerAddressCheck(bool Valid, Uri? Address, string Normalized, string? Problem);

/// <summary>
/// Revizyon 62: merkezi sunucu adresi kuralı. Adres kaynak koda sabitlenmez; kullanıcı girer.
/// Üretim: HTTPS zorunlu. HTTP YALNIZCA kullanıcı "yerel geliştirme ortamı (HTTP)" seçeneğini açıkça işaretlediyse VE adres yerel ağdaysa
/// (döngü adresi, özel IPv4 10/8 · 172.16/12 · 192.168/16, IPv6 ULA / döngü, "localhost" ya da noktasız bilgisayar adı) kabul edilir —
/// internet üzerindeki bir adrese parolasız / şifresiz HTTP ile bağlanılmaz. Kullanıcı adı / parola, sorgu ve # içeren adres reddedilir.
/// </summary>
public static class ServerAddressPolicy
{
    public static ServerAddressCheck Check(string? text, bool allowDevelopmentHttp)
    {
        string value = (text ?? "").Trim();
        if (value.Length == 0) return new(false, null, "", "Sunucu adresi girilmedi.");
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) || uri.Host.Length == 0)
        {
            return new(false, null, "", "Adres http:// ya da https:// ile başlayan tam adres olmalı (ör. https://ybt.ornek.com ya da geliştirmede http://<sunucu>:8088).");
        }
        if (uri.UserInfo.Length > 0) return new(false, null, "", "Adrese kullanıcı adı / parola yazılmaz.");
        if (uri.Query.Length > 0 || uri.Fragment.Length > 0) return new(false, null, "", "Adres sorgu (?…) ya da # bölümü içeremez.");
        if (uri.Scheme == Uri.UriSchemeHttp)
        {
            if (!allowDevelopmentHttp)
            {
                return new(false, null, "", "Üretimde HTTPS zorunlu. HTTP yalnızca \"Yerel geliştirme ortamı (HTTP)\" seçeneği işaretliyse ve sunucu yerel ağdaysa kullanılabilir.");
            }
            if (!IsLocalNetworkHost(uri))
            {
                return new(false, null, "", $"HTTP yalnızca yerel ağdaki geliştirme sunucusu için kullanılabilir; \"{uri.Host}\" yerel ağ adresi değil. HTTPS kullanın.");
            }
        }
        var root = new Uri(uri.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
        return new(true, root, root.ToString().TrimEnd('/'), null);
    }

    /// <summary>Döngü, özel IPv4, IPv6 ULA / döngü, "localhost" ya da noktasız (yerel ağ) bilgisayar adı.</summary>
    public static bool IsLocalNetworkHost(Uri uri)
    {
        string host = uri.IdnHost.Trim('[', ']');
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (IPAddress.TryParse(host, out var ip))
        {
            if (IPAddress.IsLoopback(ip)) return true;
            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                var b = ip.GetAddressBytes();
                return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
            }
            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                var b = ip.GetAddressBytes();
                return (b[0] & 0xFE) == 0xFC; // fc00::/7 (ULA)
            }
            return false;
        }
        return uri.HostNameType == UriHostNameType.Dns && !host.Contains('.', StringComparison.Ordinal);
    }
}
