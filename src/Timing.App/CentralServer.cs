using System.Text.Json;

namespace Timing.App;

/// <summary>
/// Revizyon 59: YBT merkezi sunucu (YBT.Server) adresi — Ayarlar → Merkezi Sunucu. Adres SABİT KODLANMAZ: yerel Docker geliştirme ortamı
/// (ör. Nginx'in 127.0.0.1 portu) ya da ileride üretim sunucusu kullanıcı tarafından girilir; boş = sunucu kullanılmaz.
/// Bu sürümde YALNIZCA salt okunur bağlantı denetimi vardır (<c>GET /health/ready</c>): kimlik bilgisi / yarış verisi gönderilmez, okuma aktarımı
/// yoktur. Yarış zamanlaması (reader, ham okuma, Gun / Mat Time, çevrimdışı) sunucudan tamamen bağımsızdır; sunucu kapalıyken de çalışır.
/// Başarılı denetim "çevrimiçi" sayılmaz — yalnızca o anda sunucunun yanıt verdiği bildirilir.
/// </summary>
public static class CentralServer
{
    public const string ReadyPath = "/health/ready";

    /// <summary>Adresi denetler. Boş = sunucu tanımsız (geçerli). Yalnızca http / https, kullanıcı adı / parola, sorgu ve parça içeremez.</summary>
    public static bool TryParse(string? text, out Uri? address, out string? problem)
    {
        address = null;
        problem = null;
        string value = (text ?? "").Trim();
        if (value.Length == 0) return true;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) || uri.Host.Length == 0)
        {
            problem = "Adres http:// ya da https:// ile başlayan tam adres olmalı (ör. http://127.0.0.1:8088).";
            return false;
        }
        if (uri.UserInfo.Length > 0)
        {
            problem = "Adrese kullanıcı adı / parola yazılmaz.";
            return false;
        }
        if (uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            problem = "Adres sorgu (?…) ya da # bölümü içeremez.";
            return false;
        }
        address = new Uri(uri.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
        return true;
    }

    /// <summary>Kaydedilecek biçim (sonda / yok); boş adres boş metin.</summary>
    public static string Normalize(Uri? address) => address is null ? "" : address.ToString().TrimEnd('/');

    public static Uri ReadyUrl(Uri address) => new(address, ReadyPath.TrimStart('/'));

    /// <summary>Denetim sonucu. <see cref="Ready"/> yalnızca sunucu VE veritabanı hazır yanıtı verdiyse true.</summary>
    public sealed record CheckResult(bool Ready, string Message);

    /// <summary>Salt okunur bağlantı denetimi (en çok <paramref name="timeout"/>). Hata fırlatmaz; nedeni metinle döner.</summary>
    public static async Task<CheckResult> CheckAsync(Uri address, TimeSpan timeout, HttpMessageHandler? handler = null, CancellationToken ct = default)
    {
        var url = ReadyUrl(address);
        using var client = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        client.Timeout = timeout;
        try
        {
            using var response = await client.GetAsync(url, ct).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            string? status = null;
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String)
                {
                    status = st.GetString();
                }
            }
            catch (JsonException)
            {
                // YBT.Server JSON döndürür; JSON olmayan yanıt (başka bir web sunucusu) aşağıda "YBT.Server sağlık yanıtı değil" olarak raporlanır.
            }
            int code = (int)response.StatusCode;
            if (response.IsSuccessStatusCode && status == "ready")
            {
                return new CheckResult(true, $"Sunucu yanıt verdi: veritabanı ve şema hazır (HTTP {code}). Bu yalnızca anlık erişim denetimidir; veri aktarımı yapılmaz.");
            }
            if (status == "not-ready")
            {
                return new CheckResult(false, $"Sunucu çalışıyor ama veritabanı / şema hazır değil (HTTP {code}). Sunucu bilgisayarında YBT-Durum.ps1 ile nedeni görün.");
            }
            if (code is 502 or 503 or 504)
            {
                return new CheckResult(false, $"Adres yanıt verdi ama YBT.Server'a ulaşılamıyor (HTTP {code}).");
            }
            return new CheckResult(false, $"Adres yanıt verdi (HTTP {code}) ama YBT.Server sağlık yanıtı değil. Adresi kontrol edin.");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new CheckResult(false, $"Sunucu {timeout.TotalSeconds:0} sn içinde yanıt vermedi ({url.Authority}).");
        }
        catch (HttpRequestException ex)
        {
            return new CheckResult(false, $"Sunucuya ulaşılamadı ({url.Authority}): {ex.Message}");
        }
    }
}
