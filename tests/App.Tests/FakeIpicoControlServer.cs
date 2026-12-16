using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace App.Tests;

/// <summary>
/// Revizyon 70: milisaniye hassasiyetli reader saati testleri (sahte IPICO sunucusu) başka test sınıflarıyla AYNI ANDA çalıştırılmaz.
/// Gözlem (kesin kök neden kanıtlanmadı): paralel test sınıflarının CPU yarışı sahte sunucunun / istemcinin zamanlamasını onlarca ms geciktiriyordu (tek başına 15/15 geçen
/// testler kalite kapısında aralıklı düşüyordu). Ölçüm algoritması ve beklentiler değişmedi.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ReaderClockTimingCollection
{
    public const string Name = "Reader saati zamanlama (paralel değil)";
}

/// <summary>
/// Revizyon 63: IPICO Elite "9999" kontrol portunun belgelenmiş davranışını taklit eden sahte sunucu (yalnızca 127.0.0.1). Reader saati =
/// bilgisayar UTC + <see cref="Offset"/>; getdate saniyeyi aşağı yuvarlar; setdate saati tam saniyeye (salise 0) ayarlar (+ <see cref="ApplyDelay"/>).
/// Gerçek cihaz DEĞİLDİR — gerçek donanım testi yerine geçmez.
/// </summary>
public sealed class FakeIpicoControlServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;
    private readonly Lock _gate = new();
    private TimeSpan _offset;

    public FakeIpicoControlServer(TimeSpan offset, string zone = "EET", bool helpListsDate = true, IPAddress? address = null, int port = 0)
    {
        _listener = new TcpListener(address ?? IPAddress.Loopback, port);
        _offset = offset;
        Zone = zone;
        HelpListsDate = helpListsDate;
        _listener.Start();
        _loop = Task.Run(AcceptLoop);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public string Zone { get; }
    public bool HelpListsDate { get; }

    /// <summary>setdate'in uygulanmasında reader işlem gecikmesi (yeni saat bu kadar geride kalır).</summary>
    public TimeSpan ApplyDelay { get; init; }

    /// <summary>Reader setdate'i kabul eder ama saati değiştirmez (bozuk cihaz).</summary>
    public bool IgnoreSetDate { get; init; }

    public ConcurrentQueue<string> Commands { get; } = new();

    /// <summary>
    /// Revizyon 100: IPICO Dashboard'un kullandığı IP-X saat çerçevelerini yanıtla (Get-Date <c>ab00000222</c> → <c>ab0009 02 …</c> saniyenin yüzde biri,
    /// Set-Date <c>ab000701…</c> → onay <c>ab00000121</c>). false = metin konsolu gibi "unknown command". Gerçek cihaz DEĞİLDİR.
    /// </summary>
    public bool Ipx { get; init; }

    /// <summary>Revizyon 100: IP-X yanıtındaki saate eklenen hata (tutarsız cihaz taklidi; metin getdate etkilenmez).</summary>
    public TimeSpan IpxError { get; init; }

    /// <summary>Revizyon 100: IP-X Set-Date onayı gönderilmez (onaysız cihaz taklidi).</summary>
    public bool IpxNoAck { get; init; }

    /// <summary>
    /// Revizyon 107: gerçek günlükteki Finish R01 taklidi — IP-X Get-Date (<c>ab00000222</c>) çerçevesine HİÇ yanıt vermez (sessiz). Set-Date
    /// davranışı <see cref="IpxSilentSet"/> ile seçilir. Gerçek cihazın Set-Date tepkisi DOĞRULANMADI; bu yalnızca olası durumların taklididir.
    /// </summary>
    public bool IpxSilentGet { get; init; }

    /// <summary>Revizyon 107: <see cref="IpxSilentGet"/> kipinde Set-Date — Apply: saati ayarlar (onaylı ya da <see cref="IpxNoAck"/>), Ignore: sessizce yok sayar.</summary>
    public IpxSetBehaviour IpxSilentSet { get; init; } = IpxSetBehaviour.Apply;

    /// <summary>Revizyon 107: kabul edilen IP-X Set-Date sayısı (fiziksel reader'daki "iki bip" taklidi: gerçek cihazda ses DOĞRULANMADI).</summary>
    public int IpxSetsApplied => Volatile.Read(ref _ipxSetsApplied);

    private int _ipxSetsApplied;

    /// <summary>Revizyon 100: sahte sunucunun ürettiği IP-X tarih yanıtı (test). Ek bayt "00" (gerçek cihazdaki anlamı belgesiz).</summary>
    public static string IpxDateReply(DateTime readerLocal)
    {
        string body = "0902" + readerLocal.ToString("yyMMdd", CultureInfo.InvariantCulture) + ((int)readerLocal.DayOfWeek).ToString("00", CultureInfo.InvariantCulture) +
                      readerLocal.ToString("HHmmss", CultureInfo.InvariantCulture) + (readerLocal.Millisecond / 10).ToString("x2", CultureInfo.InvariantCulture) + "00";
        body = "00" + body;
        return "ab" + body + Timing.Protocol.Lrc.Compute(body).ToString("x2", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Revizyon 101: gerçek cihazda görülen geçici durum — kalan sayı kadar komuta (help / getdate / IP-X / setdate) saat yerine
    /// "Sorry, perl server down, try again later" yanıtı verilir; komut UYGULANMAZ. Test sırasında artırılabilir.
    /// </summary>
    public int BusyReplies
    {
        get => Volatile.Read(ref _busyReplies);
        set => Volatile.Write(ref _busyReplies, value);
    }

    private int _busyReplies;

    /// <summary>Revizyon 101: verilen geçici "meşgul" yanıtı sayısı.</summary>
    public int BusyRepliesSent => Volatile.Read(ref _busySent);

    private int _busySent;

    /// <summary>Revizyon 65: gerçek cihaz gibi komut işleme süresi (~42 ms ölçüldü); saat bu sürenin SONUNDA okunur / ayarlanır.</summary>
    public TimeSpan ProcessingDelay { get; set; }   // Revizyon 107: test sırasında değiştirilebilir

    /// <summary>Revizyon 65: gerçek cihazda görülen davranış — yanıt kısa süre sonra bir kez daha gelir (başka bağlantının yanıtı gibi, eski saatle).</summary>
    public bool EchoStaleReplies { get; init; }

    /// <summary>
    /// Revizyon 106: gerçek cihaz davranışı (Revizyon 65'te ölçüldü) — getdate yanıtı AÇIK BÜTÜN kontrol bağlantılarına yazılır; başka program
    /// sorgu yapınca YBT'nin bağlantısına istenmeyen yanıt düşer.
    /// </summary>
    public bool BroadcastReplies { get; init; }

    private readonly ConcurrentDictionary<int, Func<string, Task>> _peers = new();
    private int _peerSeq;

    /// <summary>Kabul edilen TCP bağlantısı sayısı.</summary>
    public int Connections => Volatile.Read(ref _connections);

    private int _connections;

    /// <summary>Komutların sunucu saatine göre alınma anları (paralel çalışma denetimi).</summary>
    public ConcurrentQueue<DateTime> CommandTimes { get; } = new();

    public TimeSpan Offset
    {
        get { lock (_gate) return _offset; }
    }

    /// <summary>Reader saatini doğrudan kaydırır (test: saat sapması taklidi; ağ komutu değil).</summary>
    public Task ShiftAsync(TimeSpan by)
    {
        lock (_gate) _offset += by;
        return Task.CompletedTask;
    }

    private DateTime ReaderAt(DateTime utc) => DateTime.SpecifyKind(utc + Offset, DateTimeKind.Unspecified);

    public DateTime ReaderNow() => DateTime.SpecifyKind(DateTime.UtcNow + Offset, DateTimeKind.Unspecified);

    private static string Format(DateTime t, string zone) =>
        "date." + t.ToString("ddd MMM d HH:mm:ss", CultureInfo.InvariantCulture) + (zone.Length > 0 ? " " + zone : "") + " " + t.Year.ToString(CultureInfo.InvariantCulture);

    private async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient c;
            try
            {
                c = await _listener.AcceptTcpClientAsync(_cts.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }
            Interlocked.Increment(ref _connections);
            _ = Task.Run(() => Serve(c));
        }
    }

    private async Task Serve(TcpClient c)
    {
        using (c)
        {
            c.NoDelay = true;
            var s = c.GetStream();
            async Task Send(string text)
            {
                var b = Encoding.ASCII.GetBytes(text + "\r\n");
                await s.WriteAsync(b, _cts.Token);
            }
            var sendLock = new SemaphoreSlim(1, 1);
            async Task SendLocked(string text)
            {
                await sendLock.WaitAsync(_cts.Token);
                try
                {
                    await Send(text);
                }
                finally
                {
                    sendLock.Release();
                }
            }
            int me = Interlocked.Increment(ref _peerSeq);
            _peers[me] = SendLocked;
            try
            {
                await s.WriteAsync(new byte[] { 0xFF, 0xFB, 0x01 }, _cts.Token);   // Telnet seçenek baytları (istemci atmalı)
                var sb = new StringBuilder();
                var buf = new byte[256];
                while (true)
                {
                    int n = await s.ReadAsync(buf, _cts.Token);
                    if (n == 0) return;
                    sb.Append(Encoding.ASCII.GetString(buf, 0, n));
                    string all = sb.ToString();
                    int i;
                    while ((i = all.IndexOf('\n', StringComparison.Ordinal)) >= 0)
                    {
                        string line = all[..i].Trim('\r', ' ');
                        all = all[(i + 1)..];
                        var arrived = DateTime.UtcNow;
                        Commands.Enqueue(line);
                        CommandTimes.Enqueue(arrived);
                        // Saat anı = geliş + işleme süresi (gerçek cihazdaki gibi SABİT). Task.Delay Windows zamanlayıcısında ~15 ms oynar;
                        // saat gecikme bittikten sonra UtcNow ile okunursa her komuta rastgele sapma eklenir (R65 testlerinin aralıklı
                        // başarısızlığının olası nedenlerinden biri). Yanıtın geç gönderilmesi ağ gecikmesi gibidir: ölçüm aralığını bozmaz.
                        var due = arrived + ProcessingDelay;
                        var wait = due - DateTime.UtcNow;
                        if (wait > TimeSpan.Zero) await Task.Delay(wait, _cts.Token);
                        if (Volatile.Read(ref _busyReplies) > 0 && Interlocked.Decrement(ref _busyReplies) >= 0)
                        {
                            Interlocked.Increment(ref _busySent);
                            await SendLocked("Sorry, perl server down, try again later");
                        }
                        else if (line == "help")
                        {
                            await SendLocked(HelpListsDate
                                ? "Function   Command\r\nSet Date   setdate.yymmddHH:MM:SS\r\nGet Date   getdate\r\nInsert Marker  insert_marker.\r\nClear History  clear_history\r\nReplay  replay_usage"
                                : "Function   Command\r\nInsert Marker  insert_marker.\r\nReplay  replay_usage");
                        }
                        else if (line == "getdate")
                        {
                            string reply = Format(ReaderAt(due), Zone);
                            await SendLocked(reply);
                            if (BroadcastReplies)
                            {
                                foreach (var (id, other) in _peers)
                                {
                                    if (id == me) continue;
                                    try
                                    {
                                        await other(reply);
                                    }
                                    catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
                                    {
                                        // diğer bağlantı kapanmış: gerçek reader da yazamaz
                                    }
                                }
                            }
                            if (EchoStaleReplies)
                            {
                                await SendLocked(Format(ReaderNow().AddSeconds(-5), Zone));   // eski saatli fazladan yanıt: istemci bunu yanıt saymamalı
                            }
                        }
                        else if (IpxSilentGet && line == "ab00000222")
                        {
                            // Revizyon 107: sessiz — yanıt yok (gerçek R01 davranışı)
                        }
                        else if (IpxSilentGet && line.StartsWith("ab000701", StringComparison.Ordinal) && line.Length == 24)
                        {
                            if (IpxSilentSet == IpxSetBehaviour.Apply)
                            {
                                var t = DateTime.ParseExact(line.Substring(8, 6) + line.Substring(16, 6), "yyMMddHHmmss", CultureInfo.InvariantCulture);
                                lock (_gate) _offset = t - due - ApplyDelay;
                                Interlocked.Increment(ref _ipxSetsApplied);
                                if (!IpxNoAck) await SendLocked("ab00000121");
                            }
                        }
                        else if (Ipx && line == "ab00000222")
                        {
                            await SendLocked(IpxDateReply(ReaderAt(due) + IpxError));
                        }
                        else if (Ipx && line.StartsWith("ab000701", StringComparison.Ordinal) && line.Length == 24)
                        {
                            var t = DateTime.ParseExact(line.Substring(8, 6) + line.Substring(16, 6), "yyMMddHHmmss", CultureInfo.InvariantCulture);
                            if (!IgnoreSetDate)
                            {
                                lock (_gate) _offset = t - due - ApplyDelay;
                            }
                            if (!IpxNoAck) await SendLocked("ab00000121");
                        }
                        else if (line.StartsWith("setdate.", StringComparison.Ordinal))
                        {
                            var t = DateTime.ParseExact(line[8..], "yyMMddHH:mm:ss", CultureInfo.InvariantCulture);
                            if (!IgnoreSetDate)
                            {
                                lock (_gate) _offset = t - due - ApplyDelay;
                            }
                            await SendLocked(Format(ReaderNow(), Zone));
                        }
                        else await SendLocked("unknown command");
                    }
                    sb.Clear().Append(all);
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // İstemci bağlantıyı kapattı ya da sunucu durduruldu.
            }
            finally
            {
                _peers.TryRemove(me, out _);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener.Stop();
        try
        {
            await _loop;
        }
        catch (OperationCanceledException)
        {
            // Durduruldu.
        }
        _cts.Dispose();
    }
}

public enum IpxSetBehaviour
{
    Apply,
    Ignore,
}
