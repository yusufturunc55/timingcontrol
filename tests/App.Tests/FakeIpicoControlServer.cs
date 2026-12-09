using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace App.Tests;

/// <summary>
/// Revizyon 63: IPICO Elite "9999" kontrol portunun belgelenmiş davranışını taklit eden sahte sunucu (yalnızca 127.0.0.1). Reader saati =
/// bilgisayar UTC + <see cref="Offset"/>; getdate saniyeyi aşağı yuvarlar; setdate saati tam saniyeye (salise 0) ayarlar (+ <see cref="ApplyDelay"/>).
/// Gerçek cihaz DEĞİLDİR — gerçek donanım testi yerine geçmez.
/// </summary>
public sealed class FakeIpicoControlServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;
    private readonly Lock _gate = new();
    private TimeSpan _offset;

    public FakeIpicoControlServer(TimeSpan offset, string zone = "EET", bool helpListsDate = true)
    {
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

    public TimeSpan Offset
    {
        get { lock (_gate) return _offset; }
    }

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
                        Commands.Enqueue(line);
                        if (line == "help")
                        {
                            await Send(HelpListsDate
                                ? "Function   Command\r\nSet Date   setdate.yymmddHH:MM:SS\r\nGet Date   getdate\r\nInsert Marker  insert_marker.\r\nClear History  clear_history\r\nReplay  replay_usage"
                                : "Function   Command\r\nInsert Marker  insert_marker.\r\nReplay  replay_usage");
                        }
                        else if (line == "getdate")
                        {
                            await Send(Format(ReaderNow(), Zone));
                        }
                        else if (line.StartsWith("setdate.", StringComparison.Ordinal))
                        {
                            var t = DateTime.ParseExact(line[8..], "yyMMddHH:mm:ss", CultureInfo.InvariantCulture);
                            if (!IgnoreSetDate)
                            {
                                lock (_gate) _offset = t - DateTime.UtcNow - ApplyDelay;
                            }
                            await Send(Format(ReaderNow(), Zone));
                        }
                        else await Send("unknown command");
                    }
                    sb.Clear().Append(all);
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // İstemci bağlantıyı kapattı ya da sunucu durduruldu.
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
