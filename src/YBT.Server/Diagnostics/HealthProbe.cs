namespace Ybt.Server.Diagnostics;

/// <summary>
/// Revizyon 59: Docker HEALTHCHECK komutu (<c>dotnet YBT.Server.dll --saglik-denetimi [adres]</c>). Varsayılan adres container içindeki
/// <c>http://127.0.0.1:5080/health/ready</c>: veritabanı bağlı VE şema kullanılabilir değilse sağlıksız (1). Yalnızca okur; sunucu başlatılmaz.
/// Yanıtın ilk satırı çıktıya yazılır (Docker Desktop "Health" sekmesinde neden görünür).
/// </summary>
public static class HealthProbe
{
    public const string Argument = "--saglik-denetimi";
    public const string DefaultUrl = "http://127.0.0.1:5080/health/ready";

    public static async Task<int> RunAsync(string[] args, TextWriter output, HttpMessageHandler? handler = null)
    {
        int i = Array.IndexOf(args, Argument);
        string url = i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[i + 1] : DefaultUrl;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp || !Configuration.ServerSecurity.IsLoopbackHost(uri.Host))
        {
            output.WriteLine("HATA: sağlık denetimi yalnızca yerel http adresine yapılır.");
            return 2;
        }
        using var client = handler is null ? new HttpClient() : new HttpClient(handler);
        client.Timeout = TimeSpan.FromSeconds(4);
        try
        {
            using var response = await client.GetAsync(uri).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            output.WriteLine($"HTTP {(int)response.StatusCode}: {(body.Length > 400 ? body[..400] + "…" : body)}");
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            output.WriteLine($"HATA: {url} yanıt vermedi ({ex.GetType().Name}).");
            return 1;
        }
    }
}
