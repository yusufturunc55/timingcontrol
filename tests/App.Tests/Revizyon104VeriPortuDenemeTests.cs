using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Timing.App;
using Timing.Protocol;
using Timing.Reader;

namespace App.Tests;

/// <summary>
/// Revizyon 104 — reader veri portunda tek salt okunur Get Date denemesi (IPICO Reader Serial Protocol v1.00 §7.2). Sahte reader'larla:
/// dört yanıt türü, TAM OLARAK bir komut, ham satırlar aynen, kopmada yalnızca dinleyerek yeniden bağlanma; kaynakta veri portuna yazan başka kod yok.
/// </summary>
public class Revizyon104VeriPortuDenemeTests
{
    public enum Mode { IpxReply, ErrorFrame, Silent, CloseOnCommand }

    private sealed class FakeElite : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cts = new();
        private readonly Mode _mode;
        private readonly Task _loop;
        public ConcurrentQueue<string> Received { get; } = new();
        public int ReceivedBytes;
        public int Accepted;

        public FakeElite(Mode mode)
        {
            _mode = mode;
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _loop = Task.Run(AcceptLoop);
        }

        public int Port { get; }

        public static string Tag(DateTime t) => IpicoLineBuilder.BuildTagLine(0, "058000000101", 1, 1, t);

        private async Task AcceptLoop()
        {
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    var c = await _listener.AcceptTcpClientAsync(_cts.Token);
                    Interlocked.Increment(ref Accepted);
                    _ = Task.Run(() => Serve(c));
                }
            }
            catch (OperationCanceledException)
            {
                // test sonu
            }
        }

        private async Task Serve(TcpClient c)
        {
            using (c)
            {
                var s = c.GetStream();
                var buf = new byte[256];
                var line = new StringBuilder();
                try
                {
                    await Send(s, Tag(DateTime.Now) + "\r\n");
                    var pending = s.ReadAsync(buf, _cts.Token).AsTask();
                    while (!_cts.IsCancellationRequested)
                    {
                        var done = await Task.WhenAny(pending, Task.Delay(150, _cts.Token));
                        if (done != pending)
                        {
                            await Send(s, Tag(DateTime.Now) + "\r\n");      // chip akışı sürer
                            continue;
                        }
                        int n = await pending;
                        if (n == 0) return;
                        Interlocked.Add(ref ReceivedBytes, n);
                        foreach (char ch in Encoding.ASCII.GetString(buf, 0, n))
                        {
                            if (ch != '\n') { line.Append(ch); continue; }
                            string cmd = line.ToString().TrimEnd('\r');
                            line.Clear();
                            Received.Enqueue(cmd);
                            switch (_mode)
                            {
                                case Mode.IpxReply: await Send(s, FakeIpicoControlServer.IpxDateReply(DateTime.Now) + "\r\n"); break;
                                case Mode.ErrorFrame: await Send(s, "ab0000f2" + Lrc.Compute("0000f2").ToString("x2") + "\r\n"); break;
                                case Mode.CloseOnCommand: c.Client.LingerState = new LingerOption(true, 0); return;
                            }
                        }
                        pending = s.ReadAsync(buf, _cts.Token).AsTask();
                    }
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
                {
                    // istemci kapattı / test sonu
                }
            }
        }

        private static Task Send(NetworkStream s, string text) => s.WriteAsync(Encoding.ASCII.GetBytes(text)).AsTask();

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            _listener.Stop();
            try { await _loop; } catch (OperationCanceledException) { /* test sonu */ }
            _cts.Dispose();
        }
    }

    [Theory]
    [InlineData(Mode.IpxReply, DataPortProbeOutcome.IpxDateReply)]
    [InlineData(Mode.ErrorFrame, DataPortProbeOutcome.ErrorFrame)]
    [InlineData(Mode.Silent, DataPortProbeOutcome.NoReply)]
    [InlineData(Mode.CloseOnCommand, DataPortProbeOutcome.ConnectionClosed)]
    public async Task Tek_komut_gonderilir_yanit_turu_dogru_siniflanir_ham_satirlar_aynen_kalir(Mode mode, DataPortProbeOutcome expected)
    {
        await using var reader = new FakeElite(mode);
        var r = await ReaderDataPortProbe.RunAsync("127.0.0.1", reader.Port, TimeSpan.FromSeconds(1));

        Assert.Equal(expected, r.Outcome);
        Assert.Equal("ab00000222", Assert.Single(reader.Received));               // TAM OLARAK bir komut
        Assert.Equal(12, reader.ReceivedBytes);                                    // ab00000222 + CR LF, başka bayt yok
        Assert.Equal(12, r.BytesSent);
        Assert.True(r.TagsIn("once") > 0, "komuttan önceki chip akışı kaydedilmeli");
        Assert.All(r.Lines.Where(l => l.Kind == "chip"), l => Assert.Equal(RecordKind.TagRead, IpicoLineParser.Parse(l.Raw).Kind));
        if (expected == DataPortProbeOutcome.ErrorFrame) Assert.Equal("f2", r.ErrorCode);
        if (expected == DataPortProbeOutcome.ConnectionClosed)
        {
            Assert.Equal(2, reader.Accepted);                                      // bir kez yeniden bağlandı
            Assert.True(r.StreamAfterReconnect);
            Assert.True(r.TagsIn("yeniden") > 0);
        }
        else
        {
            Assert.Equal(1, reader.Accepted);
            Assert.True(r.TagsIn("sonra") > 0, "komuttan sonra chip akışı sürmeli");
        }
        string summary = ReaderDataPortProbe.Summarize(r);
        Assert.Contains("TEK kez", summary, StringComparison.Ordinal);
        Assert.Contains("ham, değiştirilmeden", summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Baglanilamazsa_ya_da_baglanti_once_koparsa_komut_gonderilmez()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        var r = await ReaderDataPortProbe.RunAsync("127.0.0.1", port, TimeSpan.FromMilliseconds(300));
        Assert.Equal(DataPortProbeOutcome.NotSent, r.Outcome);
        Assert.Equal(0, r.BytesSent);
        Assert.Contains("GÖNDERİLMEDİ", ReaderDataPortProbe.Summarize(r), StringComparison.Ordinal);
    }

    [Fact]
    public void Hata_cercevesi_belge_ornegiyle_ve_LRC_ile_denetlenir()
    {
        Assert.True(ReaderDataPortProbe.IsErrorFrame("ab0000f157", out var code));   // belge §7.2: hatalı LRC yanıtı
        Assert.Equal("f1", code);
        Assert.False(ReaderDataPortProbe.IsErrorFrame("ab0000f158", out _));          // LRC yanlış
        Assert.False(ReaderDataPortProbe.IsErrorFrame("ab00000121", out _));          // Set Date onayı hata değil
        Assert.Equal("chip", ReaderDataPortProbe.Classify("aa400000000123450a2a01123018455927a7", out _));   // belge §1.1.1 örneği
        Assert.Equal(RecordKind.TagRead, IpicoLineParser.Parse("aa400000000123450a2a01123018455927a7").Kind);
        Assert.True(IpicoLineParser.Parse("aa400000000123450a2a01123018455927a7").LrcOk);
    }

    [Fact]
    public void Kaynak_veri_portuna_yalnizca_bu_arac_tek_komutla_yazar()
    {
        string root = RepoRoot();
        string probe = File.ReadAllText(Path.Combine(root, "src", "Timing.App", "ReaderDataPortProbe.cs"));
        Assert.Equal(1, CountOf(probe, ".WriteAsync("));
        Assert.Contains("ReaderLinkPolicy.Apply(client.Client)", probe, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "ab000701", "IpxSetDateFrame", "setdate", "ab00000a", "0a51" })
            Assert.DoesNotContain(forbidden, probe, StringComparison.OrdinalIgnoreCase);
        // Canlı veri taşıyıcısı ve oturum reader'a yazmaz.
        foreach (var f in new[] { Path.Combine("src", "Timing.Reader", "TcpLineTransport.cs"), Path.Combine("src", "Timing.Reader", "ReaderSession.cs") })
        {
            string t = File.ReadAllText(Path.Combine(root, f));
            Assert.DoesNotContain(".WriteAsync(", t, StringComparison.Ordinal);
            Assert.DoesNotContain(".Write(", t, StringComparison.Ordinal);
        }
    }

    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    private static int CountOf(string s, string part)
    {
        int n = 0;
        for (int i = s.IndexOf(part, StringComparison.Ordinal); i >= 0; i = s.IndexOf(part, i + 1, StringComparison.Ordinal)) n++;
        return n;
    }
}
