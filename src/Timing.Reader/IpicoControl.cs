using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace Timing.Reader;

/// <summary>
/// Revizyon 63: IPICO Sports Elite reader "9999" (Control) portunun BELGELENMİŞ ASCII komutları (Elite Reader User Manual 2.4, 10 Aralık 2009,
/// bölüm 6.3.2.(B), s. 42–44; Developers Guide 2.3.2 aynı). YALNIZCA <c>help</c>, <c>getdate</c> ve <c>setdate.yymmddHH:MM:SS</c> gönderilebilir
/// (<see cref="IsAllowed"/>); <c>clear_history</c>, <c>insert_marker</c>, <c>replay_*</c> ve belgesi yayımlanmamış IP-X Get-Date / Set-Date
/// GÖNDERİLMEZ. Reader yanıtı: <c>date.Wed Nov 12 16:00:00 [saat dilimi] 2008</c> (saniye çözünürlüğü; reader'ın kendi saat diliminde).
/// </summary>
public static partial class IpicoControlProtocol
{
    /// <summary>
    /// Revizyon 65: IPICO belgelerinde (Elite Reader User Manual 2.4, Developers Guide 2.3.2) reader'ın dahili buzzer'ını uzaktan çaldıran komut YOK.
    /// Sesli bildirim verilmez — bilgisayardan da ses çalınmaz (kullanıcı kararı).
    /// </summary>
    public const bool BuzzerCommandDocumented = false;

    public const int DefaultPort = 9999;
    public const string HelpCommand = "help";
    public const string GetDateCommand = "getdate";

    /// <summary><c>setdate.yymmddHH:MM:SS</c> — reader'ın KENDİ saat dilimindeki yerel zaman (saniye; salise gönderilemez).</summary>
    public static string SetDateCommand(DateTime readerLocal) => "setdate." + readerLocal.ToString("yyMMddHH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>Gönderilmesine izin verilen komutlar (başka hiçbir metin reader'a yazılmaz).</summary>
    public static bool IsAllowed(string command) =>
        command is HelpCommand or GetDateCommand || SetDatePattern().IsMatch(command);

    /// <summary><c>help</c> çıktısı bu cihazın <c>getdate</c> ve <c>setdate</c> komutlarını listelediğini gösteriyor mu (firmware uyumluluk denetimi).</summary>
    public static bool HelpListsDateCommands(string helpText) =>
        helpText.Contains("getdate", StringComparison.OrdinalIgnoreCase) && helpText.Contains("setdate", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Reader tarih yanıtını ayrıştırır: <c>date.Www Mmm d HH:MM:SS [saat dilimi …] yyyy</c>. Haftanın günü tarihle tutmazsa ya da biçim farklıysa
    /// reddedilir (tahmin yapılmaz). Saat dilimi metni olduğu gibi saklanır; anlamı varsayılmaz.
    /// </summary>
    public static bool TryParseDate(string text, out IpicoDate date)
    {
        date = default!;
        var m = DatePattern().Match(text);
        if (!m.Success) return false;
        string[] months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
        int month = Array.FindIndex(months, x => x.Equals(m.Groups["mon"].Value, StringComparison.OrdinalIgnoreCase)) + 1;
        if (month == 0) return false;
        int year = int.Parse(m.Groups["year"].Value, CultureInfo.InvariantCulture);
        int day = int.Parse(m.Groups["day"].Value, CultureInfo.InvariantCulture);
        int hh = int.Parse(m.Groups["h"].Value, CultureInfo.InvariantCulture);
        int mm = int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture);
        int ss = int.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture);
        if (day < 1 || day > DateTime.DaysInMonth(year, month) || hh > 23 || mm > 59 || ss > 59) return false;
        var local = new DateTime(year, month, day, hh, mm, ss, DateTimeKind.Unspecified);
        if (!local.DayOfWeek.ToString()[..3].Equals(m.Groups["dow"].Value, StringComparison.OrdinalIgnoreCase)) return false;
        date = new IpicoDate(local, m.Groups["zone"].Value.Trim(), m.Value.Trim());
        return true;
    }

    [GeneratedRegex(@"^setdate\.\d{8}:\d{2}:\d{2}$")]
    private static partial Regex SetDatePattern();

    [GeneratedRegex(@"date\.\s*(?<dow>[A-Za-z]{3})\s+(?<mon>[A-Za-z]{3})\s+(?<day>\d{1,2})\s+(?<h>\d{2}):(?<m>\d{2}):(?<s>\d{2})(?<zone>(?:\s+[^\s\d][^\s]*)*)\s+(?<year>\d{4})\b")]
    private static partial Regex DatePattern();
}

/// <param name="Local">Reader'ın bildirdiği yerel tarih / saat (saniye; reader'ın kendi saat diliminde).</param>
/// <param name="Zone">Yanıttaki saat dilimi metni (ör. "EET", "+03"; yoksa boş). Yorumlanmaz.</param>
public sealed record IpicoDate(DateTime Local, string Zone, string Raw);

/// <summary>Tek <c>getdate</c> ölçümü: isteğin gönderildiği ve yanıtın alındığı bilgisayar zamanı (UTC, tekdüze sayaçtan) ve reader'ın yanıtı.</summary>
public sealed record IpicoDateSample(DateTime SentUtc, DateTime ReceivedUtc, IpicoDate Reader)
{
    public TimeSpan RoundTrip => ReceivedUtc - SentUtc;
}

/// <summary>Bir yerel ağ adresi (seçim için; test edilebilir).</summary>
public sealed record LocalAddress(string InterfaceName, string Description, IPAddress Address, IPAddress Mask, bool Wireless);

/// <summary>
/// Revizyon 63: reader'a giden yerel arayüz. Windows Ethernet'teki reader'a yanlışlıkla Wi-Fi üzerinden gitmesin diye kontrol bağlantısı reader ile AYNI
/// ALT AĞDAKİ yerel adrese bağlanır. Windows ağ ayarı DEĞİŞTİRİLMEZ (yalnızca okunur).
/// </summary>
public static class LocalRoute
{
    /// <summary>Çalışan (Up) arayüzlerin IPv4 adresleri.</summary>
    public static IReadOnlyList<LocalAddress> Current()
    {
        var list = new List<LocalAddress>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var u in nic.GetIPProperties().UnicastAddresses)
            {
                if (u.Address.AddressFamily != AddressFamily.InterNetwork || u.IPv4Mask is null) continue;
                list.Add(new LocalAddress(nic.Name, nic.Description, u.Address, u.IPv4Mask, nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211));
            }
        }
        return list;
    }

    /// <summary>Hedefle aynı alt ağdaki yerel adresler (kablolu olan önce). Hedef döngü adresiyse boş (işletim sistemi seçer).</summary>
    public static IReadOnlyList<LocalAddress> SameSubnet(IReadOnlyList<LocalAddress> locals, IPAddress target)
    {
        if (target.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(target)) return [];
        uint t = ToUInt(target);
        return [.. locals.Where(l => (ToUInt(l.Address) & ToUInt(l.Mask)) == (t & ToUInt(l.Mask)) && ToUInt(l.Mask) != 0)
            .OrderBy(l => l.Wireless ? 1 : 0).ThenByDescending(l => ToUInt(l.Mask))];
    }

    private static uint ToUInt(IPAddress a)
    {
        var b = a.GetAddressBytes();
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }
}

/// <summary>
/// Revizyon 63: IPICO "9999" kontrol portu istemcisi — ham chip veri bağlantısından AYRI, kısa ömürlü TCP bağlantısı. Yalnızca
/// <see cref="IpicoControlProtocol.IsAllowed"/> komutlarını yazar (her komut CR LF ile, Telnet'te Enter gibi). Telnet seçenek baytları atılır,
/// yanıt verilmez. Zaman ölçümü saat ayarından etkilenmeyen tekdüze sayaçla yapılır.
/// </summary>
public sealed class IpicoControlClient : IAsyncDisposable
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly DateTime _baseUtc;
    private readonly long _baseTicks;
    private readonly StringBuilder _pending = new();
    private readonly byte[] _buffer = new byte[4096];
    private int _telnetSkip;

    public string Endpoint { get; }
    public IPEndPoint? LocalEndPoint => _client.Client.LocalEndPoint as IPEndPoint;

    /// <summary>Bu bağlantıda reader'dan gelen bütün metin (tanılama / rapor; en çok 16 KB).</summary>
    public StringBuilder Transcript { get; } = new();

    private IpicoControlClient(TcpClient client, string endpoint)
    {
        _client = client;
        _stream = client.GetStream();
        Endpoint = endpoint;
        (_baseUtc, _baseTicks) = CaptureAnchor();
    }

    /// <summary>
    /// Revizyon 70: bilgisayar UTC'si ile Stopwatch değerini AYNI ANA bağlar. Önceden iki ayrı satırda okunuyordu; iş parçacığı aradaki
    /// anda kesilirse (yüklü makine) zaman çizgisi kesinti süresi kadar kayabilir (olası etki; R65 test hatalarının nedeni olduğu kanıtlanmadı). UTC iki Stopwatch okuması arasına
    /// alınır, aralık 0,5 ms'den kısa olana kadar (en çok 20 kez) yinelenir, en kısa aralığın ortası kullanılır.
    /// </summary>
    public static (DateTime Utc, long Timestamp) CaptureAnchor()
    {
        DateTime bestUtc = default;
        long bestTicks = 0, bestGap = long.MaxValue, limit = Stopwatch.Frequency / 2000;
        for (int i = 0; i < 20 && bestGap > limit; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            DateTime utc = DateTime.UtcNow;
            long t1 = Stopwatch.GetTimestamp();
            if (t1 - t0 < bestGap)
            {
                bestGap = t1 - t0;
                bestUtc = utc;
                bestTicks = t0 + (t1 - t0) / 2;
            }
        }
        return (bestUtc, bestTicks);
    }

    /// <summary>Tekdüze sayaçla UTC (bağlantı açılırken alınan bilgisayar saatine göre; ölçüm sırasında saat ayarı olsa da kaymaz).</summary>
    public DateTime NowUtc() => _baseUtc + Stopwatch.GetElapsedTime(_baseTicks);

    /// <summary>Revizyon 65: bu bağlantının zaman çizgisinin dayanağı (bilgisayar UTC'si ve aynı andaki Stopwatch değeri).</summary>
    public DateTime BaseUtc => _baseUtc;

    /// <summary>Revizyon 65: <see cref="BaseUtc"/> anındaki <see cref="Stopwatch.GetTimestamp"/> değeri.</summary>
    public long BaseTimestamp => _baseTicks;

    /// <summary>Revizyon 65: TCP bağlantı kurulum süresi (SYN / SYN-ACK — yalnızca ağ gidiş-dönüşü; reader komut işlemesi içermez).</summary>
    public TimeSpan ConnectDuration { get; private init; }

    /// <summary>Revizyon 65: bağlantı açık mı (karşı taraf kapattıysa false). Veri beklemez.</summary>
    public bool IsAlive
    {
        get
        {
            try
            {
                var sock = _client.Client;
                return sock.Connected && !(sock.Poll(0, SelectMode.SelectRead) && sock.Available == 0);
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                return false;   // soket kapanmış: yeniden bağlanılır
            }
        }
    }

    /// <summary>Revizyon 65: o an bekleyen veriyi beklemeden okur ve atar (karşılama metni / eski yanıt kalıntısı). Komut göndermez.</summary>
    public void DrainAvailable()
    {
        while (_client.Client.Available > 0)
        {
            int n = _stream.Read(_buffer, 0, Math.Min(_buffer.Length, _client.Client.Available));
            if (n <= 0) break;
            Append(_buffer.AsSpan(0, n));
        }
        UnsolicitedReplies += CountDateLines(_pending.ToString());
        _pending.Clear();
    }

    /// <summary>
    /// Revizyon 65: istenmeden gelen saat yanıtı sayısı. Gerçek cihazda ölçüldü: reader bir bağlantıya verdiği getdate yanıtını AÇIK BÜTÜN kontrol
    /// bağlantılarına da yazar. Başka program aynı anda sorgularsa onun yanıtı bizimki sanılabilir → ölçüm bu sayı artarsa reddedilir.
    /// </summary>
    public int UnsolicitedReplies { get; private set; }

    private static int CountDateLines(string text)
    {
        int n = 0, i = 0;
        while ((i = text.IndexOf("date.", i, StringComparison.Ordinal)) >= 0)
        {
            n++;
            i += 5;
        }
        return n;
    }

    public static async Task<IpicoControlClient> ConnectAsync(string host, int port, IPAddress? localAddress, TimeSpan timeout, CancellationToken ct)
    {
        var client = localAddress is null ? new TcpClient(AddressFamily.InterNetwork) : new TcpClient(new IPEndPoint(localAddress, 0));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        long started = Stopwatch.GetTimestamp();
        try
        {
            await client.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            client.Dispose();
            throw new TimeoutException($"{host}:{port} kontrol portuna {timeout.TotalSeconds:0.#} sn içinde bağlanılamadı.");
        }
        catch
        {
            client.Dispose();
            throw;
        }
        client.NoDelay = true;
        return new IpicoControlClient(client, $"{host}:{port}") { ConnectDuration = Stopwatch.GetElapsedTime(started) };
    }

    /// <summary>Bağlantı açılışında reader'ın kendiliğinden yazdığı karşılama metnini kısa süre okur (komut göndermez).</summary>
    public async Task DrainAsync(TimeSpan wait, CancellationToken ct)
    {
        _ = await ReadUntilAsync(_ => false, wait, ct, throwOnTimeout: false).ConfigureAwait(false);
        _pending.Clear();
    }

    /// <summary><c>help</c> gönderir; gelen bütün metni (en çok <paramref name="wait"/> süre) döndürür.</summary>
    public async Task<string> HelpAsync(TimeSpan wait, CancellationToken ct)
    {
        await WriteAsync(IpicoControlProtocol.HelpCommand, ct).ConfigureAwait(false);
        var deadline = Stopwatch.GetTimestamp() + (long)(wait.TotalSeconds * Stopwatch.Frequency);
        var text = await ReadUntilAsync(t => IpicoControlProtocol.HelpListsDateCommands(t) && t.Contains("replay", StringComparison.OrdinalIgnoreCase),
            wait, ct, throwOnTimeout: false).ConfigureAwait(false);
        // Revizyon 65: yanıtın kalanı (örnek yanıt metinleri) sonraki getdate yanıtına karışmasın — 120 ms sessizlik olana kadar okunur.
        while (Stopwatch.GetTimestamp() < deadline)
        {
            int len = text.Length;
            text = await ReadUntilAsync(t => t.Length > len, TimeSpan.FromMilliseconds(120), ct, throwOnTimeout: false).ConfigureAwait(false);
            if (text.Length == len) break;
        }
        _pending.Clear();
        return text;
    }

    /// <summary><c>getdate</c> — gönderim / alım zamanlarıyla.</summary>
    public async Task<IpicoDateSample> GetDateAsync(TimeSpan timeout, CancellationToken ct)
    {
        DateTime sent = NowUtc();
        await WriteAsync(IpicoControlProtocol.GetDateCommand, ct).ConfigureAwait(false);
        return await ReadDateAsync(sent, timeout, ct).ConfigureAwait(false);
    }

    /// <summary><c>setdate.yymmddHH:MM:SS</c> — reader'ın yanıtladığı yeni tarih ile.</summary>
    public async Task<IpicoDateSample> SetDateAsync(DateTime readerLocal, TimeSpan timeout, CancellationToken ct)
    {
        DateTime sent = NowUtc();
        await WriteAsync(IpicoControlProtocol.SetDateCommand(readerLocal), ct).ConfigureAwait(false);
        return await ReadDateAsync(sent, timeout, ct).ConfigureAwait(false);
    }

    private async Task<IpicoDateSample> ReadDateAsync(DateTime sent, TimeSpan timeout, CancellationToken ct)
    {
        IpicoDate? parsed = null;
        DateTime received = default;
        await ReadUntilAsync(t =>
        {
            if (!IpicoControlProtocol.TryParseDate(t, out var d)) return false;
            parsed = d;
            received = NowUtc();
            return true;
        }, timeout, ct, throwOnTimeout: true).ConfigureAwait(false);
        UnsolicitedReplies += Math.Max(0, CountDateLines(_pending.ToString()) - 1);   // aynı parçada gelen fazladan yanıt
        _pending.Clear();
        return new IpicoDateSample(sent, received, parsed!);
    }

    private async Task WriteAsync(string command, CancellationToken ct)
    {
        if (!IpicoControlProtocol.IsAllowed(command)) throw new InvalidOperationException("Belgelenmemiş komut reader'a gönderilmez: " + command);
        // Revizyon 65: gerçek cihazda ölçüldü — reader bir bağlantıya verdiği getdate yanıtını AÇIK BÜTÜN kontrol bağlantılarına da yazıyor.
        // Bekleyen (başka istemcinin ya da eski) yanıt bu komutun yanıtı sanılmasın: göndermeden önce atılır.
        DrainAvailable();
        byte[] bytes = Encoding.ASCII.GetBytes(command + "\r\n");
        await _stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await _stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Okur; birikmiş metin <paramref name="done"/> koşulunu sağlayınca döner. Süre dolarsa (isteğe göre) hata.</summary>
    private async Task<string> ReadUntilAsync(Func<string, bool> done, TimeSpan timeout, CancellationToken ct, bool throwOnTimeout)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            while (!done(_pending.ToString()))
            {
                int n = await _stream.ReadAsync(_buffer, cts.Token).ConfigureAwait(false);
                if (n == 0) throw new IOException($"{Endpoint}: reader kontrol bağlantısını kapattı.");
                Append(_buffer.AsSpan(0, n));
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            if (throwOnTimeout) throw new TimeoutException($"{Endpoint}: reader {timeout.TotalSeconds:0.#} sn içinde yanıt vermedi.");
        }
        return _pending.ToString();
    }

    private void Append(ReadOnlySpan<byte> data)
    {
        foreach (byte b in data)
        {
            if (_telnetSkip > 0)
            {
                _telnetSkip--;
                continue;
            }
            if (b == 0xFF)
            {
                _telnetSkip = 2;   // Telnet IAC + komut + seçenek; yanıt verilmez
                continue;
            }
            if (b == 0) continue;
            char c = (char)b;
            _pending.Append(c);
            if (Transcript.Length < 16_384) Transcript.Append(c);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _stream.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            _client.Dispose();
        }
    }
}
