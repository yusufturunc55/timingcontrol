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

    /// <summary>
    /// Revizyon 100: IPICO'nun kendi programı (IPICO Sports Dashboard, <c>Dashboard.exe</c>) salt okunur incelendi (çalıştırılmadı, değiştirilmedi):
    /// saat yolunda AYRI bir bip / buzzer komutu YOK. Eşitlemede duyulan kısa bip, büyük olasılıkla reader'ın IP-X Set-Date komutuna kendi tepkisidir
    /// (gerçek donanımda doğrulanmadı). YBT ayrı ses komutu göndermez, bilgisayardan ses çalmaz.
    /// </summary>
    public const bool VendorBuzzerCommandFound = false;

    /// <summary>
    /// Revizyon 100: IP-X Get-Date çerçevesi — IPICO Dashboard'un Elite reader'a 9999 portundan gönderdiği bayt bayt aynı metin
    /// (<c>"ab" + reader 00 + uzunluk 00 + komut 02 + LRC 22</c>). Yanıt <see cref="TryParseIpxDate"/>: saniyenin yüzde biri çözünürlüğünde.
    /// </summary>
    public const string IpxGetDateFrame = "ab00000222";

    /// <summary>
    /// Revizyon 100: IP-X Set-Date çerçevesi — Dashboard'daki <c>Ipico.GetSetDateCmnd</c> ile aynı: <c>"ab" + "000701" + yyMMdd + haftanın günü
    /// (Pazar 00 … Cumartesi 06) + HHmmss + LRC</c> (reader'ın kendi saat dilimindeki yerel zaman; salise gönderilemez). Reader onayı
    /// <see cref="IsIpxSetDateAck"/>.
    /// </summary>
    public static string IpxSetDateFrame(DateTime readerLocal)
    {
        string body = "000701" + readerLocal.ToString("yyMMdd", CultureInfo.InvariantCulture) + ((int)readerLocal.DayOfWeek).ToString("00", CultureInfo.InvariantCulture) +
                      readerLocal.ToString("HHmmss", CultureInfo.InvariantCulture);
        return "ab" + body + Timing.Protocol.Lrc.Compute(body).ToString("x2", CultureInfo.InvariantCulture);
    }

    /// <summary>Revizyon 100: IP-X Set-Date onayı — Dashboard'un beklediği <c>"ab" + reader + "00" + "01" + LRC</c> (ör. <c>ab00000121</c>), LRC doğru.</summary>
    public static bool IsIpxSetDateAck(string line)
    {
        string t = line.Trim();
        return t.Length == 10 && t.StartsWith("ab", StringComparison.Ordinal) && IsHex(t.AsSpan(2)) && t.Substring(4, 4) == "0001" &&
               Timing.Protocol.Lrc.Compute(t.AsSpan(2, 6)) == HexByte(t, 8);
    }

    /// <summary>
    /// Revizyon 100: IP-X tarih yanıtı — <c>"ab" (ya da "aa") + reader + uzunluk n + komut 02 + yyMMdd + gün + HHmmss + yüzde bir (onaltılık 00–63)
    /// + (n − 8) bayt + LRC</c>. Dashboard ile aynı alanlar; YBT ayrıca uzunluk alanı, LRC, tarih ve haftanın günü tutarlılığını DENETLER (Dashboard
    /// denetlemez). Yüzde birden sonraki baytlar belgesizdir, yorumlanmaz. Yüzde birin yuvarlanmış mı kesilmiş mi olduğu bilinmediğinden ölçümde
    /// ±10 ms kabul edilir.
    /// </summary>
    public static bool TryParseIpxDate(string line, out IpxDate date)
    {
        date = default!;
        string t = line.Trim();
        if (t.Length < 26 || !(t.StartsWith("ab", StringComparison.Ordinal) || t.StartsWith("aa", StringComparison.Ordinal)) || !IsHex(t.AsSpan(2))) return false;
        int n = HexByte(t, 4);
        if (n < 8 || t.Substring(6, 2) != "02" || t.Length != 8 + 2 * n + 2) return false;
        if (Timing.Protocol.Lrc.Compute(t.AsSpan(2, t.Length - 4)) != HexByte(t, t.Length - 2)) return false;
        for (int i = 8; i < 22; i++) if (!char.IsAsciiDigit(t[i])) return false;
        int year = 2000 + Dec(t, 8), month = Dec(t, 10), day = Dec(t, 12), dow = Dec(t, 14);
        int hh = Dec(t, 16), mm = Dec(t, 18), ss = Dec(t, 20), cs = HexByte(t, 22);
        if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) || hh > 23 || mm > 59 || ss > 59 || cs > 99) return false;
        var local = new DateTime(year, month, day, hh, mm, ss, DateTimeKind.Unspecified);
        if ((int)local.DayOfWeek != dow) return false;
        date = new IpxDate(local.AddMilliseconds(cs * 10), HexByte(t, 2), t);
        return true;
    }

    /// <summary>Metin içinde (satır sonuyla bitmemiş olabilir) tam IP-X tarih yanıtı arar; bulunursa yanıt ve çerçevenin metindeki sonu.</summary>
    public static bool TryFindIpxDate(string text, out IpxDate date, out int end)
    {
        date = default!;
        end = -1;
        for (int i = text.IndexOf('a'); i >= 0 && i + 26 <= text.Length; i = text.IndexOf('a', i + 1))
        {
            if (!(text[i + 1] is 'b' or 'a') || !IsHex(text.AsSpan(i + 2, 6)) || text.Substring(i + 6, 2) != "02") continue;
            int n = HexByte(text, i + 4);
            int len = 8 + 2 * n + 2;
            if (n < 8 || i + len > text.Length) continue;
            if (i + len < text.Length && char.IsAsciiHexDigit(text[i + len])) continue;   // daha uzun bir dizinin parçası
            if (!TryParseIpxDate(text.Substring(i, len), out date)) continue;
            end = i + len;
            return true;
        }
        return false;
    }

    /// <summary>Metindeki geçerli IP-X tarih yanıtı sayısı (istenmeyen yanıt denetimi).</summary>
    public static int CountIpxDates(string text)
    {
        int count = 0;
        while (TryFindIpxDate(text, out _, out int end))
        {
            count++;
            text = text[end..];
        }
        return count;
    }

    private static bool IsHex(ReadOnlySpan<char> s)
    {
        foreach (char c in s) if (!char.IsAsciiHexDigit(c)) return false;
        return true;
    }

    private static int HexByte(string s, int i) => int.Parse(s.AsSpan(i, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

    private static int Dec(string s, int i) => (s[i] - '0') * 10 + (s[i + 1] - '0');

    public const int DefaultPort = 9999;
    public const string HelpCommand = "help";
    public const string GetDateCommand = "getdate";

    /// <summary><c>setdate.yymmddHH:MM:SS</c> — reader'ın KENDİ saat dilimindeki yerel zaman (saniye; salise gönderilemez).</summary>
    public static string SetDateCommand(DateTime readerLocal) => "setdate." + readerLocal.ToString("yyMMddHH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>
    /// Gönderilmesine izin verilen komutlar (başka hiçbir metin reader'a yazılmaz). Revizyon 100: belgelenmiş ASCII komutlara ek olarak YALNIZCA
    /// IPICO Dashboard'un kullandığı iki IP-X saat çerçevesi — <see cref="IpxGetDateFrame"/> ve geçerli tarihli, LRC'si doğru
    /// <see cref="IpxSetDateFrame"/>. Başka IP-X çerçevesi (ab00ff…, ab0000e0…, firmware / VPN / SSH işlemleri) GÖNDERİLMEZ.
    /// </summary>
    public static bool IsAllowed(string command) =>
        command is HelpCommand or GetDateCommand or IpxGetDateFrame || SetDatePattern().IsMatch(command) || IsValidIpxSetDate(command);

    private static bool IsValidIpxSetDate(string command)
    {
        if (!IpxSetDatePattern().IsMatch(command)) return false;
        if (!DateTime.TryParseExact(command.Substring(8, 6) + command.Substring(16, 6), "yyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return false;
        return command == IpxSetDateFrame(t);
    }

    [GeneratedRegex(@"^ab000701\d{6}0[0-6]\d{6}[0-9a-f]{2}$")]
    private static partial Regex IpxSetDatePattern();

    /// <summary>
    /// Revizyon 101: reader kontrol servisinin GEÇİCİ "meşgul" yanıtı — gerçek cihazda (Finish R01, 2026-12-15 20:38, reader yeniden
    /// başladıktan hemen sonra) her komuta <c>Sorry, perl server down, try again later</c> geldi; ~10 sn sonra aynı komutlar başarılıydı.
    /// Bu yanıt cihaz / firmware yeteneği HAKKINDA BİLGİ DEĞİLDİR: önbelleğe alınmaz, "komut desteklenmiyor" kararı verilmez.
    /// </summary>
    public static bool IsTransientServiceReply(string text) =>
        text.Contains("perl server down", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("try again later", StringComparison.OrdinalIgnoreCase);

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

/// <summary>Revizyon 100: IP-X tarih yanıtı — reader yerel saati (saniyenin yüzde biriyle), reader kimliği ve ham çerçeve.</summary>
public sealed record IpxDate(DateTime Local, int ReaderId, string Raw);

/// <summary>Tek <c>getdate</c> ölçümü: isteğin gönderildiği ve yanıtın alındığı bilgisayar zamanı (UTC, tekdüze sayaçtan) ve reader'ın yanıtı.</summary>
/// <param name="Ipx">Revizyon 100: IP-X yanıtı (saniyenin yüzde biri; ±10 ms kabul) — false = metin getdate (saniye, aşağı yuvarlanmış).</param>
public sealed record IpicoDateSample(DateTime SentUtc, DateTime ReceivedUtc, IpicoDate Reader, bool Ipx = false)
{
    public TimeSpan RoundTrip => ReceivedUtc - SentUtc;

    /// <summary>Revizyon 100: IP-X yüzde birinin yuvarlanmış mı kesilmiş mi olduğu bilinmiyor → reader saati [R − 10 ms, R + 10 ms) kabul edilir.</summary>
    public static readonly TimeSpan IpxResolution = TimeSpan.FromMilliseconds(10);

    /// <summary>Yanıtın kanıtladığı reader saati aralığının alt ucu (gönderim ile alım arasındaki bir anda).</summary>
    public DateTime ReaderLow => Ipx ? Reader.Local - IpxResolution : Reader.Local;

    /// <summary>Aralığın üst ucu (dahil değil).</summary>
    public DateTime ReaderHigh => Ipx ? Reader.Local + IpxResolution : Reader.Local.AddSeconds(1);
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
        NoteStray(_pending.ToString(), own: 0);
        _pending.Clear();
    }

    /// <summary>Revizyon 100: bekleyen veriyi en çok <paramref name="quiet"/> sessizlik olana kadar okur ve atar (geç gelen yanıt sonraki ölçüme karışmasın).</summary>
    public async Task SettleAsync(TimeSpan quiet, CancellationToken ct)
    {
        DrainAvailable();
        await ReadUntilAsync(_ => false, quiet, ct, throwOnTimeout: false).ConfigureAwait(false);
        NoteStray(_pending.ToString(), own: 0);
        _pending.Clear();
    }

    /// <summary>
    /// Revizyon 65: istenmeden gelen saat yanıtı sayısı. Gerçek cihazda ölçüldü: reader bir bağlantıya verdiği getdate yanıtını AÇIK BÜTÜN kontrol
    /// bağlantılarına da yazar. Başka program aynı anda sorgularsa onun yanıtı bizimki sanılabilir → ölçüm bu sayı artarsa reddedilir.
    /// </summary>
    public int UnsolicitedReplies { get; private set; }

    /// <summary>
    /// Revizyon 106: BAŞKA bir bağlantının sorgusuna verilmiş olduğu anlaşılan saat yanıtı sayısı — istenmeyen yanıtlardan bu istemcinin kendi geç
    /// gelen yanıtları (zaman aşımından sonra <see cref="LateReplyWindow"/> içinde düşen) çıkarılır; yalnızca gerçek tarih yanıtı satırları sayılır
    /// (<c>help</c> metnindeki "setdate." gibi parçalar sayılmaz). Ölçüm reddetme kuralı (<see cref="UnsolicitedReplies"/>) DEĞİŞMEDİ.
    /// </summary>
    public int ForeignReplies { get; private set; }

    /// <summary>Revizyon 106: başka bağlantının yanıtı görüldüğünde (sayı ile). Okuma iş parçacığında çağrılır; dinleyici kısa sürmeli.</summary>
    public event Action<int>? ForeignRepliesSeen;

    /// <summary>Revizyon 106: zaman aşımına uğrayan kendi sorgumuzun yanıtının en geç bu süre içinde düşeceği kabul edilir.</summary>
    public static readonly TimeSpan LateReplyWindow = TimeSpan.FromSeconds(5);

    private readonly List<DateTime> _owedReplies = [];

    private void NoteStray(string text, int own)
    {
        UnsolicitedReplies += Math.Max(0, CountDateLines(text) - own);
        int replies = Math.Max(0, CountReplyLines(text) - own);
        if (replies == 0) return;
        var now = NowUtc();
        _owedReplies.RemoveAll(t => now - t > LateReplyWindow);
        int late = Math.Min(replies, _owedReplies.Count);
        if (late > 0)
        {
            // Revizyon 107: kendi sorgumuzun yanıtı geç geldi — gönderimden bu yana geçen süre kanıt olarak tutulur (neden 1 sn'de gelmedi?).
            LastLateReplyDelay = now - _owedReplies[late - 1];
            LateReplies += late;
        }
        _owedReplies.RemoveRange(0, late);
        int foreign = replies - late;
        if (foreign <= 0) return;
        ForeignReplies += foreign;
        ForeignRepliesSeen?.Invoke(foreign);
    }

    /// <summary>Gerçek tarih yanıtı satırları (metin <c>date.…</c> ya da geçerli IP-X tarih çerçevesi).</summary>
    private static int CountReplyLines(string text)
    {
        int n = 0;
        foreach (var line in text.Split('\n')) if (IpicoControlProtocol.TryParseDate(line, out _)) n++;
        return n + IpicoControlProtocol.CountIpxDates(text);
    }

    /// <summary>Revizyon 106: zaman aşımına uğrayan kendi tarih sorgumuz — yanıtı geç düşerse "başka program" sayılmasın.</summary>
    private void OweReply(DateTime sentUtc) => _owedReplies.Add(sentUtc);

    /// <summary>Revizyon 107: zaman aşımından SONRA gelen kendi yanıtımızın gönderimden itibaren gecikmesi (son olay; yoksa null).</summary>
    public TimeSpan? LastLateReplyDelay { get; private set; }

    /// <summary>Revizyon 107: zaman aşımından sonra gelen kendi yanıtlarımızın sayısı.</summary>
    public int LateReplies { get; private set; }

    /// <summary>
    /// Revizyon 107: zaman aşımına uğrayan sorgunun yanıtının geç gelip gelmediğini EN ÇOK <paramref name="wait"/> bekleyerek ölçer (yalnızca okur,
    /// reader'a bayt yazmaz). Geç yanıt geldiyse gönderimden itibaren gecikmesi, gelmediyse null.
    /// </summary>
    public async Task<TimeSpan?> AwaitLateReplyAsync(TimeSpan wait, CancellationToken ct)
    {
        int before = LateReplies;
        var end = Stopwatch.GetTimestamp() + (long)(wait.TotalSeconds * Stopwatch.Frequency);
        while (Stopwatch.GetTimestamp() < end && IsAlive)
        {
            DrainAvailable();
            if (LateReplies > before) return LastLateReplyDelay;
            await Task.Delay(20, ct).ConfigureAwait(false);
        }
        DrainAvailable();
        return LateReplies > before ? LastLateReplyDelay : null;
    }

    private static int CountDateLines(string text)
    {
        int n = 0, i = 0;
        while ((i = text.IndexOf("date.", i, StringComparison.Ordinal)) >= 0)
        {
            n++;
            i += 5;
        }
        // Revizyon 100: IP-X tarih yanıtları da sayılır (ör. aynı anda çalışan IPICO Dashboard 30 sn'de bir ab00000222 sorar).
        return n + IpicoControlProtocol.CountIpxDates(text);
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

    /// <summary>
    /// Revizyon 100: IP-X Get-Date (<see cref="IpicoControlProtocol.IpxGetDateFrame"/>) — gönderim / alım zamanlarıyla. Yanıt saniyenin yüzde biri
    /// çözünürlüğündedir. IP-X olmayan bir yanıt (ör. "unknown command") gelirse ya da süre dolarsa <see cref="NotSupportedException"/> /
    /// <see cref="TimeoutException"/>.
    /// </summary>
    public async Task<IpicoDateSample> GetDateIpxAsync(TimeSpan timeout, CancellationToken ct)
    {
        DateTime sent = NowUtc();
        await WriteAsync(IpicoControlProtocol.IpxGetDateFrame, ct).ConfigureAwait(false);
        IpxDate? parsed = null;
        DateTime received = default;
        string text;
        try
        {
            text = await ReadUntilAsync(t =>
        {
            if (IpicoControlProtocol.TryFindIpxDate(t, out var d, out _))
            {
                parsed = d;
                received = NowUtc();
                return true;
            }
            return t.Contains('\n', StringComparison.Ordinal) && !t.TrimStart().StartsWith("a", StringComparison.Ordinal);   // başka bir yanıt satırı
        }, timeout, ct, throwOnTimeout: true).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            OweReply(sent);
            throw;
        }
        if (parsed is null)
        {
            _pending.Clear();
            throw new NotSupportedException($"{Endpoint}: reader IP-X Get-Date çerçevesine tarih yanıtı vermedi (yanıt: \"{Short(text)}\").");
        }
        NoteStray(_pending.ToString(), own: 1);
        _pending.Clear();
        return new IpicoDateSample(sent, received, new IpicoDate(parsed.Local, "", parsed.Raw), Ipx: true);
    }

    /// <summary>
    /// Revizyon 100: IP-X Set-Date (<see cref="IpicoControlProtocol.IpxSetDateFrame"/>). Reader onayı (<c>ab..0001..</c>) beklenir; onay yoksa
    /// <see cref="TimeoutException"/> (saat değişmiş OLABİLİR — yeniden ölçülmeli). Dönüş: gönderim ve onayın alındığı an.
    /// </summary>
    public async Task<(DateTime SentUtc, DateTime AckUtc, string Ack)> SetDateIpxAsync(DateTime readerLocal, TimeSpan timeout, CancellationToken ct)
    {
        string frame = IpicoControlProtocol.IpxSetDateFrame(readerLocal);
        DateTime sent = NowUtc();
        await WriteAsync(frame, ct).ConfigureAwait(false);
        string? ack = null;
        DateTime received = default;
        await ReadUntilAsync(t =>
        {
            foreach (string line in t.Split('\n'))
            {
                if (!IpicoControlProtocol.IsIpxSetDateAck(line)) continue;
                ack = line.Trim();
                received = NowUtc();
                return true;
            }
            return false;
        }, timeout, ct, throwOnTimeout: true).ConfigureAwait(false);
        NoteStray(_pending.ToString(), own: 0);
        _pending.Clear();
        return (sent, received, ack!);
    }

    /// <summary>
    /// Revizyon 107: IP-X Set-Date — onay (<c>ab..0001..</c>) gelirse onay satırı; reader başka bir metin satırıyla (ör. "unknown command") açıkça
    /// REDDEDERSE <c>Rejected</c> o satır (saat değişmedi kabul edilir); süre dolarsa ikisi de null (saat değişmiş OLABİLİR — yeniden ölçülmeli).
    /// </summary>
    public async Task<(string? Ack, string? Rejected)> TrySetDateIpxAsync(DateTime readerLocal, TimeSpan timeout, CancellationToken ct)
    {
        string frame = IpicoControlProtocol.IpxSetDateFrame(readerLocal);
        await WriteAsync(frame, ct).ConfigureAwait(false);
        string? ack = null, rejected = null;
        try
        {
            await ReadUntilAsync(t =>
            {
                var lines = t.Split('\n');
                for (int i = 0; i < lines.Length - 1; i++)   // yalnızca tamamlanmış satırlar
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0) continue;
                    if (IpicoControlProtocol.IsIpxSetDateAck(line)) { ack = line; return true; }
                    if (!line.StartsWith("a", StringComparison.Ordinal) && !IpicoControlProtocol.TryParseDate(line, out _)) { rejected = line; return true; }
                }
                return false;
            }, timeout, ct, throwOnTimeout: true).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return (null, null);
        }
        NoteStray(_pending.ToString(), own: 0);
        _pending.Clear();
        return (ack, rejected);
    }

    private static string Short(string s)
    {
        s = s.Replace("\r", " ").Replace("\n", " ").Trim();
        return s.Length > 120 ? s[..120] + "…" : s;
    }

    private async Task<IpicoDateSample> ReadDateAsync(DateTime sent, TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            return await ReadDateCoreAsync(sent, timeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            OweReply(sent);
            throw;
        }
    }

    private async Task<IpicoDateSample> ReadDateCoreAsync(DateTime sent, TimeSpan timeout, CancellationToken ct)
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
        NoteStray(_pending.ToString(), own: 1);   // aynı parçada gelen fazladan yanıt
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
                ThrowIfBusy();
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            if (throwOnTimeout) throw new TimeoutException($"{Endpoint}: reader {timeout.TotalSeconds:0.#} sn içinde yanıt vermedi.");
        }
        return _pending.ToString();
    }

    /// <summary>
    /// Revizyon 101: komutun yanıtı yerine reader'ın geçici "meşgul" iletisi geldiyse (<see cref="IpicoControlProtocol.IsTransientServiceReply"/>)
    /// <see cref="ReaderBusyException"/> — çağıran bağlantıyı güvenle yeniden kurar ve kısa beklemeyle yeniden dener. 
    /// </summary>
    private void ThrowIfBusy()
    {
        string text = _pending.ToString();
        if (!IpicoControlProtocol.IsTransientServiceReply(text)) return;   // satır sonu beklenmez: gerçek yanıtın sonunda olup olmadığı doğrulanmadı
        _pending.Clear();
        throw new ReaderBusyException($"{Endpoint}: reader kontrol servisi geçici olarak hazır değil (yanıt: \"{Short(text)}\").");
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

/// <summary>
/// Revizyon 101: reader kontrol servisi geçici olarak hazır değil (ör. <c>Sorry, perl server down, try again later</c>). Kalıcı firmware
/// uyumsuzluğu DEĞİLDİR; komut uygulanmamış sayılır, bağlantı yeniden kurulup kısa beklemeyle yeniden denenir.
/// </summary>
public sealed class ReaderBusyException(string message) : IOException(message);
