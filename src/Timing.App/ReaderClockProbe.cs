using System.Globalization;
using System.Net.Sockets;
using System.Net;
using Timing.Reader;

namespace Timing.App;

/// <summary>
/// Revizyon 63: reader saatinin <c>getdate</c> ile DOĞRUDAN ölçümü. Reader yanıtı saniye çözünürlüğündedir; her yanıt şunu kanıtlar: isteğin gönderildiği
/// ile yanıtın alındığı an arasında bir anda reader saati [R, R+1 sn) aralığındaydı. Fark o = reader yerel − bilgisayar UTC için her örnek
/// (R − alım, R + 1 sn − gönderim) aralığını verir; aralıkların kesişimi kesin sınırdır (tahmin yok). Saniye geçişine yakın örnekler aralığı
/// gidiş-dönüş süresine kadar daraltır. Kesişim boşsa ölçüm tutarsızdır ve reddedilir.
/// </summary>
public static class ReaderClockInterval
{
    public static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    /// <summary>Kesişim (alt, üst) — reader yerel − bilgisayar UTC (tick). Örnek yoksa ya da tutarsızsa null.</summary>
    public static (long Lo, long Hi)? Bounds(IEnumerable<IpicoDateSample> samples)
    {
        long lo = long.MinValue, hi = long.MaxValue;
        bool any = false;
        foreach (var s in samples)
        {
            any = true;
            lo = Math.Max(lo, (s.Reader.Local - s.ReceivedUtc).Ticks);
            hi = Math.Min(hi, (s.Reader.Local + Second - s.SentUtc).Ticks);
        }
        return any && lo <= hi ? (lo, hi) : null;
    }
}

/// <param name="ReaderMinusPcUtc">Reader yerel saati − bilgisayar UTC saati (ölçüm aralığının ortası).</param>
/// <param name="HalfWidth">Kesin ölçüm aralığının yarısı (reader'ın kendi belirsizliği; referans belirsizliği ayrı eklenir).</param>
/// <param name="RoundTrip">En küçük getdate gidiş-dönüş süresi (bağlantı gecikmesi).</param>
public sealed record DirectClockMeasurement(int ReaderId, DateTime MeasuredUtc, TimeSpan ReaderMinusPcUtc, TimeSpan HalfWidth, TimeSpan RoundTrip,
    int Queries, string ZoneText, string LastReply, string Endpoint, string LocalInterface)
{
    /// <summary>Reader yerel − bilgisayar yerel (Revizyon 54 hesabının girdisi).</summary>
    public TimeSpan ReaderMinusPcLocal(TimeSpan localUtcOffset) => ReaderMinusPcUtc - localUtcOffset;
}

/// <summary>Revizyon 63: kontrol bağlantısı ve ölçüm sonucu (hata dahil, açık metinle).</summary>
public sealed record ReaderControlReport(bool Ok, string Message, DirectClockMeasurement? Measurement, string HelpText, bool HelpListsDate,
    string Endpoint, string LocalInterface);

/// <summary>Revizyon 63: <c>getdate</c> ile saniye geçişini yakalayarak ölçüm (ağ kullanır; mantık <see cref="ReaderClockInterval"/>'de test edilir).</summary>
public static class ReaderClockProbe
{
    /// <summary>Ölçüm aralığı bu yarı genişliğin altına inince durulur.</summary>
    public static readonly TimeSpan TargetHalfWidth = TimeSpan.FromMilliseconds(5);

    public static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(3);

    /// <summary>İnce ayar turu sınırı (her tur bir saniye geçişi bekler; ölçüm en çok ~1 + 6 sn sürer).</summary>
    public const int MaxRefineRounds = 6;

    /// <summary>
    /// Saniye geçişini arar: önce kısa aralıklarla sorgular (≥ 1 sn kapsar), sonra beklenen geçiş anının hemen önüne / arkasına zamanlanmış
    /// sorgularla aralığı daraltır. En çok ~<paramref name="maxQueries"/> sorgu.
    /// </summary>
    public static async Task<(long Lo, long Hi, IReadOnlyList<IpicoDateSample> Samples)> MeasureAsync(IpicoControlClient client, CancellationToken ct, int maxQueries = 90)
    {
        var samples = new List<IpicoDateSample>();
        (long Lo, long Hi)? b = null;
        // 1) Kaba arama: ~20 ms aralıklarla, aralık 1 sn'den dar olana (bir saniye geçişi görülene) kadar.
        while (samples.Count < 70)
        {
            samples.Add(await client.GetDateAsync(ReplyTimeout, ct).ConfigureAwait(false));
            b = ReaderClockInterval.Bounds(samples) ?? throw new InvalidDataException("Reader saat yanıtları tutarsız (zaman geri gitti ya da yanıt gecikti); ölçüm reddedildi.");
            if (b.Value.Hi - b.Value.Lo < ReaderClockInterval.Second.Ticks * 9 / 10 && samples.Count >= 4) break;
            await Task.Delay(20, ct).ConfigureAwait(false);
        }
        // 2) İnce ayar: bir sonraki reader saniye geçişinin beklenen anına göre zamanlanmış sorgular.
        var rtt = samples.Min(s => s.RoundTrip);
        int round = 0;
        while (samples.Count < maxQueries && round < MaxRefineRounds && b is { } cur && (cur.Hi - cur.Lo) / 2 > TargetHalfWidth.Ticks)
        {
            long mid = (cur.Lo + cur.Hi) / 2;
            long quarter = Math.Max((cur.Hi - cur.Lo) / 4, TimeSpan.TicksPerMillisecond);
            // Sırayla geçişin biraz önü / arkası: yanıt hangi saniyeyi gösterirse göstersin aralık daralır.
            long shift = (round % 2 == 0 ? -quarter : quarter);
            DateTime now = client.NowUtc();
            DateTime readerNow = now.AddTicks(mid);
            DateTime edge = new DateTime(readerNow.Ticks - readerNow.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Unspecified).AddSeconds(1);
            DateTime sendAt = DateTime.SpecifyKind(edge, DateTimeKind.Utc).AddTicks(-mid + shift - rtt.Ticks / 2);
            while (sendAt - now < TimeSpan.FromMilliseconds(30)) { sendAt = sendAt.AddSeconds(1); }
            await WaitUntilAsync(client, sendAt, ct).ConfigureAwait(false);
            samples.Add(await client.GetDateAsync(ReplyTimeout, ct).ConfigureAwait(false));
            b = ReaderClockInterval.Bounds(samples) ?? throw new InvalidDataException("Reader saat yanıtları tutarsız (zaman geri gitti ya da yanıt gecikti); ölçüm reddedildi.");
            rtt = samples.Min(s => s.RoundTrip);
            round++;
        }
        return (b!.Value.Lo, b.Value.Hi, samples);
    }

    /// <summary>Tekdüze sayaca göre hedef ana kadar bekler (son milisaniyeler döngüyle).</summary>
    public static async Task WaitUntilAsync(IpicoControlClient client, DateTime targetUtc, CancellationToken ct)
    {
        var left = targetUtc - client.NowUtc();
        // Windows zamanlayıcısı ~15,6 ms adımlıdır: son ~35 ms döngüyle beklenir (komut hedef ana milisaniye düzeyinde yakın gider).
        if (left > TimeSpan.FromMilliseconds(40)) await Task.Delay(left - TimeSpan.FromMilliseconds(35), ct).ConfigureAwait(false);
        while (client.NowUtc() < targetUtc) Thread.SpinWait(50);
    }

    public static string F(DateTime t) => t.ToString("dd.MM.yyyy HH:mm:ss.fff", CultureInfo.InvariantCulture);

    public static string Describe(IPAddress? local, IReadOnlyList<LocalAddress> same) =>
        local is null
            ? "reader ile aynı alt ağda yerel adres yok — yönü Windows yönlendirme tablosu seçti"
            : same.FirstOrDefault(s => s.Address.Equals(local)) is { } l ? $"{l.InterfaceName} ({l.Address}{(l.Wireless ? ", kablosuz" : "")})" : local.ToString();
}

/// <summary>
/// Revizyon 63: gerçek donanım için SALT OKUNUR cihaz denemesi (yarış gerekmez): ağ arayüzleri, kontrol portu bağlantısı, karşılama metni,
/// <c>help</c> çıktısı ve <c>getdate</c> ölçümü. setdate GÖNDERİLMEZ. Rapor metni olduğu gibi (ham yanıtlarla) yazılır.
/// </summary>
public static class ReaderDeviceProbe
{
    public static async Task<string> RunAsync(string host, int port, CancellationToken ct = default)
    {
        var sb = new System.Text.StringBuilder();
        void L(string s) => sb.AppendLine(s);
        L($"IPICO kontrol portu salt okunur denemesi — {DateTime.Now:dd.MM.yyyy HH:mm:ss} (bilgisayar saati, UTC{(TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow) < TimeSpan.Zero ? "-" : "+")}{TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow).ToString(@"hh\:mm", CultureInfo.InvariantCulture)})");
        L($"Hedef: {host}:{port}. Gönderilecek komutlar YALNIZCA: help, getdate (setdate GÖNDERİLMEZ).");
        if (!IPAddress.TryParse(host, out var ip))
        {
            L("[HATA] Geçerli bir IP adresi değil.");
            return sb.ToString();
        }
        var locals = LocalRoute.Current();
        L("Yerel IPv4 adresleri (çalışan arayüzler):");
        foreach (var l in locals) L($"  - {l.InterfaceName} ({l.Description}){(l.Wireless ? " [kablosuz]" : "")}: {l.Address}/{l.Mask}");
        var same = LocalRoute.SameSubnet(locals, ip);
        var local = same.FirstOrDefault()?.Address;
        L("Reader'a giden arayüz: " + ReaderClockProbe.Describe(local, same));
        IpicoControlClient client;
        try
        {
            client = await IpicoControlClient.ConnectAsync(ip.ToString(), port, local, TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SocketException or TimeoutException or IOException)
        {
            L($"[HATA] Kontrol portuna bağlanılamadı: {ex.Message}");
            return sb.ToString();
        }
        await using (client.ConfigureAwait(false))
        {
            L($"[OK] Bağlandı: yerel uç {client.LocalEndPoint} → {client.Endpoint}");
            await client.DrainAsync(TimeSpan.FromMilliseconds(800), ct).ConfigureAwait(false);
            string greeting = client.Transcript.ToString();
            L("Karşılama metni: " + (greeting.Trim().Length > 0 ? greeting.Trim() : "(yok)"));
            int mark = client.Transcript.Length;
            string help = await client.HelpAsync(TimeSpan.FromSeconds(3), ct).ConfigureAwait(false);
            L("> help");
            L(client.Transcript.ToString()[mark..].TrimEnd());
            L(IpicoControlProtocol.HelpListsDateCommands(help) ? "[OK] help getdate ve setdate komutlarını listeliyor." : "[UYARI] help getdate / setdate komutlarını LİSTELEMİYOR.");
            try
            {
                mark = client.Transcript.Length;
                var first = await client.GetDateAsync(ReaderClockProbe.ReplyTimeout, ct).ConfigureAwait(false);
                L("> getdate");
                L(client.Transcript.ToString()[mark..].TrimEnd());
                L($"[OK] Ayrıştırıldı: reader yerel {first.Reader.Local:dd.MM.yyyy HH:mm:ss}, saat dilimi metni \"{first.Reader.Zone}\", gidiş-dönüş {first.RoundTrip.TotalMilliseconds:0.0} ms");
                var (lo, hi, samples) = await ReaderClockProbe.MeasureAsync(client, ct).ConfigureAwait(false);
                var o = TimeSpan.FromTicks((lo + hi) / 2);
                var half = TimeSpan.FromTicks((hi - lo) / 2);
                var pcLocal = TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);
                L($"[OK] Saniye geçişi ölçümü: {samples.Count} getdate, en küçük gidiş-dönüş {samples.Min(s => s.RoundTrip).TotalMilliseconds:0.0} ms");
                L($"     reader yerel − bilgisayar UTC = {ReferenceClock.Ms(o)} ±{half.TotalMilliseconds:0} ms");
                L($"     reader yerel − bilgisayar yerel = {ReferenceClock.Ms(o - pcLocal)} ±{half.TotalMilliseconds:0} ms (NTP referansı bu denemede KULLANILMADI)");
                L("Son yanıt: " + samples[^1].Reader.Raw);
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or InvalidDataException)
            {
                L($"[HATA] getdate: {ex.Message}");
                L("Gelen metin: " + client.Transcript.ToString()[mark..].Trim());
            }
        }
        return sb.ToString();
    }
}
