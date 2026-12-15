using System.Net.Sockets;

namespace Timing.Reader;

/// <summary>Revizyon 102: reader veri bağlantısının neden koptuğu (yalnızca görünüm / günlük; bağlantı kararı işletim sisteminindir).</summary>
public enum ReaderLinkDrop
{
    /// <summary>Reader bağlantıyı düzgün kapattı (FIN).</summary>
    PeerClosed,

    /// <summary>Reader bağlantıyı sıfırladı (RST) — ör. reader yeniden başladı.</summary>
    PeerReset,

    /// <summary>Ağ düzeyinde hiçbir yanıt yok: TCP canlılık yoklamalarının hepsi yanıtsız kaldı (kablo / ağ kesintisi, reader kapalı).</summary>
    NetworkSilent,

    /// <summary>Bağlantı bu bilgisayarda kesildi (Windows yeniden iletim / canlılık kararı ya da ağ arayüzü değişikliği).</summary>
    LocalAborted,

    Other,
}

/// <summary>
/// Revizyon 102 — EVRENSEL READER VERİ BAĞLANTISI STANDARDI. Bütün reader veri bağlantıları (YBT.exe doğrudan reader'lar ve Agent saha reader'ları;
/// Start / ara nokta / Finish / ortak Start-Finish; bugünkü ve sonradan eklenen bütün reader'lar) <see cref="TcpLineTransport"/> üzerinden bu
/// politikayı kullanır. IP, reader ya da bilgisayar adına göre AYRIM YOKTUR.
/// <list type="bullet">
/// <item>Chip gelmemesi bağlantı kesintisi DEĞİLDİR: uygulama düzeyinde okuma zaman aşımı, "veri yoksa yeniden bağlan" kuralı YOKTUR
/// (<c>ReceiveTimeout</c> / <c>ReadTimeout</c> kullanılmaz). Reader'a hiçbir bayt yazılmaz.</item>
/// <item>Gerçek kopma yalnızca reader'ın kapatması / sıfırlaması ya da ağ düzeyinde <see cref="DeadAfter"/> boyunca HİÇBİR TCP yanıtı
/// gelmemesiyle anlaşılır (işletim sistemi canlılık yoklaması: reader'ın TCP yığını yanıtlar, chip verisi gerekmez).</item>
/// <item>Kök neden (2026-12-15, gerçek reader 0.16.0 günlüğü): önceki ayar 10 sn boşta + 5 sn arayla yalnızca 3 yoklamaydı — reader kontrol
/// portundan saat yanıtı verirken veri bağlantısı ~25 sn'lik yanıtsız pencerelerde "Unable to read data from the transport connection"
/// (WSAETIMEDOUT) ile kesiliyor, 1 sn sonra yeniden bağlanıyordu (26 sn – 12 dk aralıklarla). IPICO Dashboard işletim sistemi canlılık
/// yoklaması kullanmaz; reader'ı ancak 40 sn boyunca ne chip ne saat yanıtı gelmezse kopuk sayar.</item>
/// </list>
/// </summary>
public static class ReaderLinkPolicy
{
    /// <summary>Son TCP etkinliğinden sonra ilk canlılık yoklamasına kadar geçen süre.</summary>
    public static readonly TimeSpan KeepAliveIdle = TimeSpan.FromSeconds(20);

    /// <summary>Yanıtsız yoklamalar arasındaki süre.</summary>
    public static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(4);

    /// <summary>Bağlantı kopuk sayılmadan önce yanıtsız kalması gereken yoklama sayısı (tek tük kaybolan yoklama bağlantıyı KESMEZ).</summary>
    public const int KeepAliveProbes = 10;

    /// <summary>Ağ düzeyinde tam sessizlikte gerçek kopmanın anlaşıldığı en geç süre (~60 sn). Herhangi bir TCP yanıtı sayacı sıfırlar.</summary>
    public static TimeSpan DeadAfter => KeepAliveIdle + KeepAliveInterval * KeepAliveProbes;

    /// <summary>Politikayı bağlanmış sokete uygular. Ayrıntılı ayarı desteklemeyen sistemde yalnızca canlılık yoklaması açılır (bağlantı kullanılabilir kalır).</summary>
    public static bool Apply(Socket socket)
    {
        socket.NoDelay = true;
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, (int)KeepAliveIdle.TotalSeconds);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, (int)KeepAliveInterval.TotalSeconds);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, KeepAliveProbes);
            return true;
        }
        catch (SocketException)
        {
            // Ayrıntılı canlılık ayarı desteklenmiyor: işletim sisteminin varsayılanı (daha uzun) geçerli; bağlantı yine de kullanılabilir.
            return false;
        }
    }

    /// <summary>Okuma / bağlantı hatasının türü (yalnızca açıklama).</summary>
    public static ReaderLinkDrop Classify(Exception ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            if (e is SocketException se)
            {
                return se.SocketErrorCode switch
                {
                    SocketError.TimedOut => ReaderLinkDrop.NetworkSilent,
                    SocketError.ConnectionReset => ReaderLinkDrop.PeerReset,
                    SocketError.ConnectionAborted => ReaderLinkDrop.LocalAborted,
                    SocketError.Shutdown or SocketError.Disconnecting => ReaderLinkDrop.PeerClosed,
                    _ => ReaderLinkDrop.Other,
                };
            }
            if (e is PeerClosedException) return ReaderLinkDrop.PeerClosed;
        }
        return ReaderLinkDrop.Other;
    }

    /// <summary>Günlük / ekran için açıklama: kopmanın türü + özgün hata metni.</summary>
    public static string Describe(Exception ex)
    {
        string kind = Classify(ex) switch
        {
            ReaderLinkDrop.PeerClosed => "reader veri bağlantısını kapattı",
            ReaderLinkDrop.PeerReset => "reader veri bağlantısını sıfırladı (reader yeniden başlamış olabilir)",
            ReaderLinkDrop.NetworkSilent => $"ağ düzeyinde {DeadAfter.TotalSeconds:0} sn boyunca hiçbir TCP yanıtı alınamadı (kablo / ağ kesintisi ya da reader kapalı; chip gelmemesi bağlantıyı kesmez)",
            ReaderLinkDrop.LocalAborted => "bağlantı bu bilgisayarda kesildi (Windows ağ kararı ya da ağ arayüzü değişikliği)",
            _ => "veri bağlantısı hatası",
        };
        return $"{kind}: {ex.Message}";
    }
}

/// <summary>Revizyon 102: reader veri bağlantısını düzgün kapattı (okuma 0 bayt döndürdü).</summary>
public sealed class PeerClosedException() : IOException("Karşı taraf bağlantıyı kapattı.");
