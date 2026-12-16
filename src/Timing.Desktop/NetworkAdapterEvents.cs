using System.Diagnostics.Eventing.Reader;
using System.Globalization;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 103: bu bilgisayarın ağ bağdaştırıcısı bağlantı olayları (Windows Sistem günlüğü; YALNIZCA okunur — ağ ayarı değiştirilmez). Sürücü adı
/// sabit kodlanmaz: iletisi bağlantının düştüğünü / kurulduğunu bildiren olaylar alınır (ör. Intel "Network link is disconnected").
/// </summary>
public static class NetworkAdapterEvents
{
    public static IReadOnlyList<string> Read(DateTime fromLocal, DateTime toLocal)
    {
        string from = fromLocal.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        string to = toLocal.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        var query = new EventLogQuery("System", PathType.LogName, $"*[System[TimeCreated[@SystemTime>='{from}' and @SystemTime<='{to}']]]");
        var list = new List<string>();
        using var reader = new EventLogReader(query);
        for (var e = reader.ReadEvent(); e is not null; e = reader.ReadEvent())
        {
            using (e)
            {
                string message;
                try
                {
                    message = (e.FormatDescription() ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                }
                catch (EventLogException)
                {
                    continue; // iletisi biçimlenemeyen (sağlayıcısı kaldırılmış) olay bağlantı olayı olarak tanınamaz
                }
                bool link = message.Contains("link is disconnected", StringComparison.OrdinalIgnoreCase)
                            || message.Contains("link has been established", StringComparison.OrdinalIgnoreCase)
                            || message.Contains("bağlantısı kesildi", StringComparison.OrdinalIgnoreCase);
                if (!link) continue;
                list.Add($"{e.TimeCreated:HH:mm:ss} {e.ProviderName} #{e.Id}: {(message.Length > 160 ? message[..160] : message)}");
            }
        }
        return list;
    }
}
