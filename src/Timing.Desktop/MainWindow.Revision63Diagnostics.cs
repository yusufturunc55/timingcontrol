using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Timing.App;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r63, --demo OLMADAN, ayrı --data-root zorunlu): Zamanı Eşitle penceresi. 127.0.0.1'de IPICO "9999" kontrol portunu taklit eden
    /// sahte sunucu (getdate / setdate / help; gerçek cihaz DEĞİL) ve sahte NTP referansı. Pencere açılınca chip beklemeden getdate ölçümü, alanların
    /// dolması, Eşitle (WPF tıklama olayı) → setdate + yeniden ölçüm, aktif yarışta reddetme, ham okuma sayısının değişmemesi.
    /// </summary>
    public async Task<string> RunRevision63DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        await WaitFor(() => IsVisible, 10000);
        Pump();
        Ok(!string.Equals(Path.GetFullPath(Vm.Paths.RacesRoot).TrimEnd('\\'), DataPaths.DefaultRoot, StringComparison.OrdinalIgnoreCase),
            "Yarış kökü ayrı tanılama klasöründe.");

        await Vm.NewSetupRaceAsync("R63 Yaris", new DateTime(2027, 5, 9), "");
        CloseSetupWizard();
        var rt = Rt!;
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 600));
        var localOffset = TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);
        rt.ReferenceZone = TimeZoneInfo.Local;
        var reference = new ReferenceClock(new DiagTime(), ["tanilama.ntp"]);
        await reference.RefreshAsync();
        Vm.ReferenceOverride = reference;
        rt.ReferenceClock = reference;
        await using var server = new DiagIpicoServer(localOffset + TimeSpan.FromMilliseconds(3200), IPAddress.Loopback, 0);
        rt.IpicoControlPort = server.Port;
        var reader = rt.AddDirectReader("127.0.0.1", 10000, rt.MainFinish!.Id, connect: false).Reader;
        long raw = rt.Db.RawCount;

        // ---- 1) Pencere açılır → doğrudan getdate (chip beklenmez)
        var d = CreateSyncClockDialog(reader.Config.Id)!;
        _skipReaderQuestions = true;
        d.Show();
        TextBlock V(string tag) => FindAll<TextBlock>(d).First(t => (t.Tag as string) == "sync:" + tag);
        await WaitFor(() => V("reader").Text.Contains("reader yanıtı", StringComparison.Ordinal) || V("status").Text.Contains("okunamadı", StringComparison.Ordinal), 20000);
        Pump();
        Ok(V("reader").Text.Contains("reader yanıtı: date.", StringComparison.Ordinal) && server.Commands.Contains("getdate") && raw == rt.Db.RawCount,
            "Pencere açılınca reader'a getdate gönderildi, chip okuması beklenmedi: " + V("reader").Text.Replace('\n', ' '));
        Ok(V("diff").Text.StartsWith("+3.", StringComparison.Ordinal) || V("diff").Text.StartsWith("+3,", StringComparison.Ordinal),
            "Reader saat farkı (sahte reader +3,2 sn): " + V("diff").Text);
        Ok(V("unc").Text.StartsWith("±", StringComparison.Ordinal) && V("rtt").Text.Contains("ms", StringComparison.Ordinal) && V("last").Text.Length > 10
           && V("ntp").Text.Contains("tanilama.ntp", StringComparison.Ordinal) && V("pc").Text.Length > 10,
            $"Belirsizlik / gecikme / son ölçüm / NTP / bilgisayar saati gösteriliyor: {V("unc").Text} · {V("rtt").Text} · {V("ntp").Text}");
        Ok(V("net").Text.Contains($"127.0.0.1:{server.Port}", StringComparison.Ordinal) && V("device").Text.Contains('✓'),
            $"Kontrol bağlantısı ve help doğrulaması: {V("net").Text} · {V("device").Text}");
        Ok(!server.Commands.Any(c => c.StartsWith("setdate", StringComparison.Ordinal)), "Ölçümde saat AYARLANMADI (yalnızca help / getdate).");
        Ok(V("readerlive").Text.Contains("TAHMİN", StringComparison.Ordinal) && V("reader").Text.Contains('±') && V("protocol").Text.Contains("getdate", StringComparison.Ordinal),
            $"Doğrudan ölçülen saat ile ilerletilen tahmini saat ayrı: {V("reader").Text.Replace("\n", " ", StringComparison.Ordinal)} · {V("readerlive").Text} · protokol {V("protocol").Text}");
        SaveWindowImage(d, Path.Combine(outDir, "r63-01-olcum.png"));

        // ---- 2) Eşitle → setdate + yeniden ölçüm
        var button = FindAll<Button>(d).First(b => (b.Tag as string) == "sync:button");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitFor(() => V("result").Text.StartsWith('✓') || V("result").Text.StartsWith("Eşitlenmedi", StringComparison.Ordinal), 40000);
        Pump();
        var residual = server.Offset - localOffset;
        Ok(V("result").Text.StartsWith('✓') && LastClockResult is { Done: true } && residual.Duration() < rt.ClockTolerance && raw == rt.Db.RawCount,
            $"Eşitle: setdate gönderildi, reader yeniden ölçüldü, kalan fark {residual.TotalMilliseconds:0} ms; ham okuma değişmedi. {V("result").Text}");
        Ok(server.Commands.Count(c => c.StartsWith("setdate.", StringComparison.Ordinal)) is >= 1 and <= 2 && server.Commands.All(IpicoControlProtocol.IsAllowed),
            "Yalnızca belgelenmiş komutlar: " + string.Join(", ", server.Commands.Distinct()));
        Ok(rt.GetReaderClock(reader).Verified, "Reader saati doğrudan ölçümle tolerans içinde doğrulandı.");
        Ok(V("result").Text.Contains("Reader saati başarıyla eşitlendi — eşitleme sonrası fark", StringComparison.Ordinal),
            "Ekranda \"Reader saati başarıyla eşitlendi\" ve eşitleme sonrası fark gösterildi.");
        Ok(!V("result").Text.Contains("bip", StringComparison.OrdinalIgnoreCase) && !V("result").Text.Contains("sesli", StringComparison.OrdinalIgnoreCase),
            "Bilgisayardan sesli bildirim YOK (reader buzzer komutu belgelenmemiş; ses verilmedi).");
        Ok(V("before").Text.StartsWith("+3", StringComparison.Ordinal) && V("after").Text.Contains("ms", StringComparison.Ordinal) && V("duration").Text.EndsWith(")", StringComparison.Ordinal)
           && V("queries").Text.Contains("setdate", StringComparison.Ordinal) && V("lastsync").Text.Contains("eşitlendi", StringComparison.Ordinal),
            $"Öncesi / sonrası fark, süre, sorgu sayısı, son eşitleme gösteriliyor: {V("before").Text} · {V("after").Text} · {V("duration").Text} · {V("queries").Text} · {V("lastsync").Text}");
        Ok(server.Commands.Count(c => c == "help") == 1 && rt.OpenControlSessionCount == 1,
            $"Kontrol bağlantısı yeniden kullanıldı, help bir kez soruldu (komutlar: {server.Commands.Count}).");
        SaveWindowImage(d, Path.Combine(outDir, "r63-02-esitlendi.png"));

        // ---- 3) Aktif yarış → reddedilir, komut gönderilmez
        int before = server.Commands.Count(c => c.StartsWith("setdate", StringComparison.Ordinal));
        rt.SaveRace(race with { GunTime = DateTime.Now.AddMinutes(-10) });
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitFor(() => V("result").Text.Contains("Aktif yarış", StringComparison.Ordinal), 10000);
        Pump();
        Ok(V("result").Text.Contains("Aktif yarış", StringComparison.Ordinal) && server.Commands.Count(c => c.StartsWith("setdate", StringComparison.Ordinal)) == before,
            "Resmi start verilmiş yarışta Eşitle reddedildi, setdate gönderilmedi: " + V("result").Text);
        SaveWindowImage(d, Path.Combine(outDir, "r63-03-aktif-yaris.png"));
        d.Close();

        // ---- 4) İkinci reader; zaten hedefteyse saat değiştirilmez; reader ulaşılamazsa başarı yok
        rt.SaveRace(race with { GunTime = null });
        await using var server2 = new DiagIpicoServer(localOffset - TimeSpan.FromMilliseconds(4100), IPAddress.Parse("127.0.0.2"), server.Port);
        var reader2 = rt.AddDirectReader("127.0.0.2", 10000, rt.MainFinish!.Id, connect: false).Reader;
        ShowSyncClock(reader2.Config.Id);
        Ok(LastClockResult is { Done: true, Changed: true }, "İkinci reader eşitlendi: " + LastClockResult?.Message);
        int sets2 = server2.Commands.Count(c => c.StartsWith("setdate", StringComparison.Ordinal));
        ShowSyncClock(reader2.Config.Id);
        Ok(LastClockResult is { Done: true, Changed: false } && server2.Commands.Count(c => c.StartsWith("setdate", StringComparison.Ordinal)) == sets2,
            "Güvenilir ölçümle zaten hedef aralıkta → saat DEĞİŞTİRİLMEDİ (setdate yok): " + LastClockResult?.Message);
        await server2.DisposeAsync();
        ShowSyncClock(reader2.Config.Id);
        Ok(LastClockResult is { Done: false }, "Reader'a ulaşılamayınca eşitleme başarısız gösterildi: " + LastClockResult?.Message);
        _skipReaderQuestions = false;
        Vm.ReferenceOverride = null;

        int okCount = report.ToString().Split('\n').Count(l => l.StartsWith("[OK]", StringComparison.Ordinal));
        int bad = report.ToString().Split('\n').Count(l => l.StartsWith("[HATA]", StringComparison.Ordinal));
        report.AppendLine($"SONUÇ: OK {okCount}  HATA {bad}");
        return report.ToString();
    }

    /// <summary>Sahte NTP (ağ yok): bilgisayar saati referansla aynı.</summary>
    private sealed class DiagTime : IReferenceTimeSource
    {
        public Task<ReferenceSample> QueryAsync(string server, TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult(new ReferenceSample(server, DateTime.UtcNow, TimeSpan.Zero, TimeSpan.FromMilliseconds(10), 1));
    }

    /// <summary>Tanılama için IPICO "9999" kontrol portu taklidi (yalnızca 127.0.0.1; gerçek cihaz değil).</summary>
    private sealed class DiagIpicoServer : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly Lock _gate = new();
        private readonly List<string> _commands = [];
        private TimeSpan _offset;

        public DiagIpicoServer(TimeSpan offset, IPAddress address, int port)
        {
            _listener = new TcpListener(address, port);
            _offset = offset;
            _listener.Start();
            _ = Task.Run(AcceptLoop);
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public TimeSpan Offset
        {
            get { lock (_gate) return _offset; }
        }

        public IReadOnlyList<string> Commands
        {
            get { lock (_gate) return [.. _commands]; }
        }

        private static string Format(DateTime t) =>
            "date." + t.ToString("ddd MMM d HH:mm:ss", CultureInfo.InvariantCulture) + " EET " + t.Year.ToString(CultureInfo.InvariantCulture);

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
                var s = c.GetStream();
                var pending = new StringBuilder();
                var buf = new byte[256];
                try
                {
                    while (true)
                    {
                        int n = await s.ReadAsync(buf, _cts.Token);
                        if (n == 0) return;
                        pending.Append(Encoding.ASCII.GetString(buf, 0, n));
                        string all = pending.ToString();
                        int i;
                        while ((i = all.IndexOf('\n', StringComparison.Ordinal)) >= 0)
                        {
                            string line = all[..i].Trim('\r', ' ');
                            all = all[(i + 1)..];
                            lock (_gate) _commands.Add(line);
                            string reply;
                            if (line == "help") reply = "Set Date  setdate.yymmddHH:MM:SS\r\nGet Date  getdate\r\nReplay  replay_usage";
                            else if (line == "getdate") reply = Format(DateTime.UtcNow + Offset);
                            else if (line.StartsWith("setdate.", StringComparison.Ordinal))
                            {
                                var t = DateTime.ParseExact(line[8..], "yyMMddHH:mm:ss", CultureInfo.InvariantCulture);
                                lock (_gate) _offset = t - DateTime.UtcNow;
                                reply = Format(DateTime.UtcNow + Offset);
                            }
                            else reply = "unknown command";
                            await s.WriteAsync(Encoding.ASCII.GetBytes(reply + "\r\n"), _cts.Token);
                        }
                        pending.Clear().Append(all);
                    }
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
                {
                    // İstemci bağlantıyı kapattı ya da tanılama bitti.
                }
            }
        }

        private int _disposed;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1) return ValueTask.CompletedTask;
            _cts.Cancel();
            _listener.Stop();
            _cts.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
