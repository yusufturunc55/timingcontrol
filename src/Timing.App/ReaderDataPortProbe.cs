using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Timing.Protocol;
using Timing.Reader;

namespace Timing.App;

/// <summary>Revizyon 104: veri portu denemesinin sonucu.</summary>
public enum DataPortProbeOutcome
{
    /// <summary>Reader geçerli IP-X Get-Date yanıtı verdi (LRC, uzunluk, tarih doğru) — denetleyici komut kanalı veri portudur.</summary>
    IpxDateReply,
    /// <summary>Reader seri protokol hata çerçevesi döndü (<c>ab..00f?</c>, LRC doğru) — kanal veri portu, komut desteklenmiyor.</summary>
    ErrorFrame,
    /// <summary>Komut gönderildi, dinleme süresince yanıt gelmedi, bağlantı açık kaldı.</summary>
    NoReply,
    /// <summary>Komuttan sonra reader bağlantıyı kapattı / sıfırladı.</summary>
    ConnectionClosed,
    /// <summary>Komut GÖNDERİLMEDİ: bağlanılamadı ya da bağlantı komuttan önce koptu.</summary>
    NotSent,
}

/// <summary>Revizyon 104: denemede alınan ham satır (aynen; değiştirilmez).</summary>
public sealed record DataPortProbeLine(DateTime PcLocal, string Phase, string Raw, string Kind);

/// <summary>Revizyon 104: veri portu denemesinin ham sonuçları.</summary>
public sealed class DataPortProbeResult
{
    public required string Host { get; init; }
    public required int Port { get; init; }
    public DataPortProbeOutcome Outcome { get; set; }
    public List<DataPortProbeLine> Lines { get; } = [];
    public int BytesSent { get; set; }
    public DateTime? SentAt { get; set; }
    public string? ErrorCode { get; set; }
    public string? Reply { get; set; }
    public string? CloseReason { get; set; }
    public bool? StreamAfterReconnect { get; set; }
    public string Detail { get; set; } = "";
    public int TagsIn(string phase) => Lines.Count(l => l.Phase == phase && l.Kind == "chip");
}

/// <summary>
/// Revizyon 104: Elite reader'ın denetleyici (seri protokol) komut kanalının VERİ portu olup olmadığını tek bir salt okunur komutla sınar:
/// <c>YBT.exe --ipico-veri-portu-dene &lt;ip&gt; &lt;klasör&gt; [veri portu]</c>.
/// <para>Akış: veri portuna bağlan (ortak <see cref="ReaderLinkPolicy"/>), <see cref="ListenFor"/> yalnızca dinle, IPICO Reader Serial Protocol v1.00
/// §7.2 Get Date çerçevesini (<see cref="IpicoControlProtocol.IpxGetDateFrame"/> + CR LF) TEK KEZ gönder, yine dinle; bağlantı koparsa bir kez yeniden
/// bağlanıp yalnızca dinle. Başka hiçbir bayt gönderilmez (saat ayarı, istatistik, IO, buzzer YOK); yeniden deneme YOK.</para>
/// <para>Revizyon 102 READER BAĞLANTI STANDARDI'nın ("reader'a veri portundan bayt yazılmaz") TEK istisnasıdır; yalnızca kullanıcının elle
/// çalıştırdığı tanılama — YBT.exe canlı bağlantısı ve Agent veri portuna yazmaz (<c>Revizyon104VeriPortuDenemeTests</c> kaynak taraması).
/// Yarış sırasında ya da YBT / Dashboard reader'a bağlıyken çalıştırılmaz.</para>
/// </summary>
public static class ReaderDataPortProbe
{
    public static readonly TimeSpan ListenFor = TimeSpan.FromSeconds(15);

    /// <summary>Gönderilen baytlar (tek komut).</summary>
    public static string CommandLine => IpicoControlProtocol.IpxGetDateFrame + "\r\n";

    /// <summary>Satır sınıfı (saf; test edilir): chip / ipx-tarih / hata-cercevesi / ab-diger / diger.</summary>
    public static string Classify(string line, out string? errorCode)
    {
        errorCode = null;
        string t = line.Trim();
        if (IpicoControlProtocol.TryParseIpxDate(t, out _)) return "ipx-tarih";
        if (IsErrorFrame(t, out errorCode)) return "hata-cercevesi";
        var p = IpicoLineParser.Parse(t);
        if (p.Kind == RecordKind.TagRead) return "chip";
        return t.StartsWith("ab", StringComparison.OrdinalIgnoreCase) ? "ab-diger" : "diger";
    }

    /// <summary>Seri protokol hata çerçevesi (§1.2.4, Tablo 9): <c>ab</c> + reader ID + uzunluk 00 + f0..f5 + LRC.</summary>
    public static bool IsErrorFrame(string line, out string? code)
    {
        code = null;
        if (line.Length != 10 || !line.StartsWith("ab", StringComparison.OrdinalIgnoreCase)) return false;
        if (!line.AsSpan(2).ToString().All(Uri.IsHexDigit)) return false;
        if (line.Substring(4, 2) != "00" || char.ToLowerInvariant(line[6]) != 'f') return false;
        if (Lrc.Compute(line.AsSpan(2, 6)) != byte.Parse(line.AsSpan(8, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)) return false;
        code = line.Substring(6, 2).ToLowerInvariant();
        return true;
    }

    public static async Task<DataPortProbeResult> RunAsync(string host, int port, TimeSpan listen, CancellationToken ct = default)
    {
        var result = new DataPortProbeResult { Host = host, Port = port };
        IPAddress? local = IPAddress.TryParse(host, out var ip) ? LocalRoute.SameSubnet(LocalRoute.Current(), ip).FirstOrDefault()?.Address : null;

        string phase = "once";
        var first = await OpenAsync(host, port, local, ct).ConfigureAwait(false);
        if (first.Client is null)
        {
            result.Outcome = DataPortProbeOutcome.NotSent;
            result.Detail = "Veri portuna bağlanılamadı — komut GÖNDERİLMEDİ: " + first.Error;
            return result;
        }
        using (var client = first.Client)
        {
            var reading = ReadLoopAsync(client.GetStream(), () => phase, result, ct);
            await Task.WhenAny(reading, Task.Delay(listen, ct)).ConfigureAwait(false);
            if (reading.IsCompleted)
            {
                result.Outcome = DataPortProbeOutcome.NotSent;
                result.CloseReason = await reading.ConfigureAwait(false);
                result.Detail = "Bağlantı komuttan ÖNCE koptu — komut GÖNDERİLMEDİ: " + result.CloseReason;
                return result;
            }
            phase = "sonra";
            byte[] bytes = Encoding.ASCII.GetBytes(CommandLine);
            result.SentAt = DateTime.Now;
            await client.GetStream().WriteAsync(bytes, ct).ConfigureAwait(false);   // TEK yazma; yeniden deneme yok
            result.BytesSent = bytes.Length;
            await Task.WhenAny(reading, Task.Delay(listen, ct)).ConfigureAwait(false);
            if (reading.IsCompleted) result.CloseReason = await reading.ConfigureAwait(false);
            client.Close();
            try
            {
                await reading.ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                // bilinçli kapatma: okuma döngüsü kapatılan akışta sona erer
            }
        }

        if (result.CloseReason is not null)
        {
            phase = "yeniden";
            var again = await OpenAsync(host, port, local, ct).ConfigureAwait(false);
            if (again.Client is not null)
            {
                using var c2 = again.Client;
                var r2 = ReadLoopAsync(c2.GetStream(), () => phase, result, ct);   // yalnızca dinler, YAZMAZ
                await Task.WhenAny(r2, Task.Delay(listen, ct)).ConfigureAwait(false);
                result.StreamAfterReconnect = !r2.IsCompleted;
                c2.Close();
                try
                {
                    await r2.ConfigureAwait(false);
                }
                catch (ObjectDisposedException)
                {
                    // bilinçli kapatma
                }
            }
            else
            {
                result.StreamAfterReconnect = false;
                result.Detail = "Yeniden bağlanılamadı: " + again.Error;
            }
        }

        var after = result.Lines.Where(l => l.Phase == "sonra").ToList();
        if (after.FirstOrDefault(l => l.Kind == "ipx-tarih") is { } reply)
        {
            result.Outcome = DataPortProbeOutcome.IpxDateReply;
            result.Reply = reply.Raw;
        }
        else if (after.FirstOrDefault(l => l.Kind == "hata-cercevesi") is { } err)
        {
            result.Outcome = DataPortProbeOutcome.ErrorFrame;
            result.Reply = err.Raw;
            IsErrorFrame(err.Raw.Trim(), out var code);
            result.ErrorCode = code;
        }
        else result.Outcome = result.CloseReason is not null ? DataPortProbeOutcome.ConnectionClosed : DataPortProbeOutcome.NoReply;
        return result;
    }

    private static async Task<(TcpClient? Client, string Error)> OpenAsync(string host, int port, IPAddress? local, CancellationToken ct)
    {
        var client = local is null ? new TcpClient() : new TcpClient(new IPEndPoint(local, 0));
        try
        {
            ReaderLinkPolicy.Apply(client.Client);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            await client.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
            return (client, "");
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or IOException)
        {
            client.Dispose();
            return (null, ex.Message);
        }
    }

    /// <summary>Kopana kadar okur; dönen metin kopma nedenidir (ortak <see cref="ReaderLinkPolicy.Describe"/>).</summary>
    private static async Task<string> ReadLoopAsync(NetworkStream stream, Func<string> phase, DataPortProbeResult result, CancellationToken ct)
    {
        var splitter = new LineSplitter();
        var buffer = new byte[4096];
        try
        {
            while (true)
            {
                int n = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (n == 0) return ReaderLinkPolicy.Describe(new PeerClosedException());
                foreach (var line in splitter.Push(buffer.AsSpan(0, n)))
                {
                    string kind = Classify(line, out _);
                    lock (result) result.Lines.Add(new DataPortProbeLine(DateTime.Now, phase(), line, kind));
                }
            }
        }
        catch (IOException ex)
        {
            return ReaderLinkPolicy.Describe(ex);
        }
    }

    public static string Summarize(DataPortProbeResult r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"YBT Revizyon 104 — reader veri portu komut kanalı denemesi — {r.Host}:{r.Port}");
        sb.AppendLine($"Gönderilen: {(r.BytesSent > 0 ? $"\"{IpicoControlProtocol.IpxGetDateFrame}\" + CR LF ({r.BytesSent} bayt, TEK kez, {r.SentAt:HH:mm:ss.fff})" : "HİÇBİR ŞEY")}. Başka komut gönderilmedi.");
        sb.AppendLine();
        sb.AppendLine("SONUÇ: " + r.Outcome switch
        {
            DataPortProbeOutcome.IpxDateReply => "Reader geçerli Get Date yanıtı verdi → denetleyici komut kanalı VERİ portudur (doğrulandı). Yanıt: " + r.Reply,
            DataPortProbeOutcome.ErrorFrame => $"Reader hata çerçevesi döndü (kod {r.ErrorCode}) → kanal veri portu, Get Date desteklenmiyor. Yanıt: " + r.Reply,
            DataPortProbeOutcome.NoReply => $"Yanıt yok ({ListenFor.TotalSeconds:0} sn), bağlantı açık kaldı → veri portu bu komutu işlemiyor.",
            DataPortProbeOutcome.ConnectionClosed => "Komuttan sonra bağlantı koptu: " + r.CloseReason,
            _ => r.Detail,
        });
        if (r.Detail.Length > 0 && r.Outcome != DataPortProbeOutcome.NotSent) sb.AppendLine("Not: " + r.Detail);
        sb.AppendLine($"Chip satırı: komuttan önce {r.TagsIn("once")}, sonra {r.TagsIn("sonra")}" +
                      (r.StreamAfterReconnect is { } s ? $", yeniden bağlantıda {r.TagsIn("yeniden")} (bağlantı {(s ? "açık kaldı" : "yine koptu / açılamadı")})" : ""));
        sb.AppendLine();
        sb.AppendLine("ALINAN SATIRLAR (ham, değiştirilmeden):");
        foreach (var l in r.Lines) sb.AppendLine($"  {l.PcLocal:HH:mm:ss.fff} [{l.Phase}] [{l.Kind}] {l.Raw}");
        if (r.Lines.Count == 0) sb.AppendLine("  (yok)");
        return sb.ToString();
    }

    public static async Task<string> RunToFolderAsync(string host, string outDir, int port, CancellationToken ct = default)
    {
        Directory.CreateDirectory(outDir);
        var r = await RunAsync(host, port, ListenFor, ct).ConfigureAwait(false);
        string text = Summarize(r);
        File.WriteAllText(Path.Combine(outDir, "veri-portu-deneme.txt"), text, new UTF8Encoding(true));
        return text;
    }
}
