using System.Net;

namespace Ybt.Server.Configuration;

/// <summary>
/// Revizyon 59: ters vekil (Nginx) ayarı. <c>Ybt:Deployment:TrustedProxyNetwork</c> (CIDR, ör. Docker iç ağı "172.29.59.0/24") verilirse
/// X-Forwarded-For / X-Forwarded-Proto yalnızca bu ağdan gelen isteklerde kabul edilir. Tanımsız ya da geçersizse başlıklar yok sayılır
/// (doğrudan bağlantıda istemci başlığı ile IP / şema sahtelenemez). Joker ağlar (0.0.0.0/0, ::/0) reddedilir.
/// </summary>
public static class ProxySettings
{
    public const string TrustedNetworkKey = "Ybt:Deployment:TrustedProxyNetwork";

    public static System.Net.IPNetwork? TrustedNetwork(IConfiguration config)
    {
        string? text = config[TrustedNetworkKey];
        if (string.IsNullOrWhiteSpace(text) || !System.Net.IPNetwork.TryParse(text.Trim(), out var network)) return null;
        return network.PrefixLength == 0 ? null : network;
    }
}
