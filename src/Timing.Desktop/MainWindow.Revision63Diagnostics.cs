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

        // ---- 1) Pencere açılır → doğrudan getdate (chip beklenmez); Revizyon 68: yalnızca iki büyük kutu
        var logged = new List<string>();
        void Collect(LogEntry e) { lock (logged) logged.Add(e.Message); }
        Vm.Log.EntryAdded += Collect;
        var d = CreateSyncClockDialog(reader.Config.Id)!;
        _skipReaderQuestions = true;
        d.Show();
        TextBlock V(string tag) => FindAll<TextBlock>(d).First(t => (t.Tag as string) == "sync:" + tag);
        await WaitFor(() => rt.DirectClockOf(reader.Config.Id) is not null || LastClockError is not null, 20000);
        await Task.Delay(400);
        Pump();
        var measured = rt.DirectClockOf(reader.Config.Id);
        Ok(measured is not null && server.Commands.Contains("getdate") && raw == rt.Db.RawCount,
            "Pencere açılınca reader'a getdate gönderildi, chip okuması beklenmedi.");
        Ok(measured is { } mm && rt.ReportFor(mm).Drift is TimeSpan dr0 && Math.Abs(dr0.TotalMilliseconds - 3200) < 1100,
            $"Reader saat farkı arka planda ölçüldü (sahte reader +3,2 sn): {(measured is { } m0 && rt.ReportFor(m0).Drift is TimeSpan x ? ReferenceClock.Ms(x) : "—")}");
        bool Clock(string s) => s.Length == 8 && s[2] == ':' && s[5] == ':' && s.Replace(":", "", StringComparison.Ordinal).All(char.IsDigit);
        Ok(Clock(V("reader").Text) && V("reader").FontSize >= 40 && V("reader-date").Text.Length == 10,
            $"Reader Saati kutusu büyük puntoyla saat ve tarih: {V("reader").Text} {V("reader-date").Text} ({V("reader").FontSize} pt)");
        Ok(Clock(V("ntp").Text) && V("ntp").FontSize >= 40 && V("ntp-date").Text.Length == 10 && V("title-ntp").Text.StartsWith("NTP Saati (UTC", StringComparison.Ordinal),
            $"{V("title-ntp").Text} kutusu: {V("ntp").Text} {V("ntp-date").Text}");
        var removed = new[] { "readerlive", "pc", "diff", "before", "after", "unc", "rtt", "duration", "queries", "protocol", "lastsync", "last", "net", "device", "status" };
        var tags = FindAll<FrameworkElement>(d).Select(e => e.Tag as string).Where(t => t is not null).ToHashSet();
        Ok(removed.All(r => !tags.Contains("sync:" + r)) && !FindAll<CheckBox>(d).Any(),
            "Teknik ayrıntılar (tahmini saat, bilgisayar saati, farklar, belirsizlik, gecikme, süre, sorgu, protokol, son eşitleme / ölçüm, bağlantı, help, açıklama, NTP kutusu) ekranda YOK.");
        var texts = string.Join(" ", FindAll<TextBlock>(d).Select(t => t.Text));
        Ok(!texts.Contains("getdate", StringComparison.Ordinal) && !texts.Contains(" ms", StringComparison.Ordinal) && !texts.Contains("±", StringComparison.Ordinal),
            "Pencerede teknik metin (getdate, ms, ±) görünmüyor.");
        var buttons = FindAll<Button>(d).Where(b => b.Content is string { Length: > 1 }).Select(b => (string)b.Content).ToList();
        Ok(buttons.Count == 2 && buttons.Contains("Eşitle") && buttons.Contains(Loc.T("Dlg.Close")),
            "Altta yalnızca Eşitle ve Kapat düğmeleri: " + string.Join(", ", buttons));
        Ok(!server.Commands.Any(c => c.StartsWith("setdate", StringComparison.Ordinal)), "Ölçümde saat AYARLANMADI (yalnızca help / getdate).");
        SaveWindowImage(d, Path.Combine(outDir, "r63-01-olcum.png"));

        // ---- 2) Eşitle → ek onay YOK, setdate + yeniden ölçüm
        _skipReaderQuestions = false;   // Revizyon 68: onay sorusu olsaydı burada modal açılır ve tanılama takılırdı
        var button = FindAll<Button>(d).First(b => (b.Tag as string) == "sync:button");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitFor(() => LastClockResult is not null || LastClockError is not null, 40000);
        _skipReaderQuestions = true;
        Pump();
        var residual = server.Offset - localOffset;
        Ok(V("result").Text == "Reader saati başarıyla eşitlendi." && LastClockResult is { Done: true } && residual.Duration() < rt.ClockTolerance && raw == rt.Db.RawCount,
            $"Eşitle (onay sorulmadan): setdate gönderildi, reader yeniden ölçüldü, kalan fark {residual.TotalMilliseconds:0} ms; ham okuma değişmedi. Ekranda: \"{V("result").Text}\"");
        Ok(server.Commands.Count(c => c.StartsWith("setdate.", StringComparison.Ordinal)) is >= 1 and <= 2 && server.Commands.All(IpicoControlProtocol.IsAllowed),
            "Yalnızca belgelenmiş komutlar: " + string.Join(", ", server.Commands.Distinct()));
        Ok(rt.GetReaderClock(reader).Verified, "Reader saati doğrudan ölçümle tolerans içinde doğrulandı.");
        Ok(!V("result").Text.Contains("bip", StringComparison.OrdinalIgnoreCase) && !V("result").Text.Contains("sesli", StringComparison.OrdinalIgnoreCase),
            "Bilgisayardan sesli bildirim YOK (reader buzzer komutu belgelenmemiş; ses verilmedi).");
        string logText;
        lock (logged) logText = string.Join(" | ", logged);
        Ok(logText.Contains("Zamanı Eşitle sonucu", StringComparison.Ordinal) && logText.Contains("Zamanı Eşitle ölçümü", StringComparison.Ordinal),
            "Teknik ayrıntılar (fark, belirsizlik, gecikme, sorgu, protokol) günlüğe yazıldı.");
        Ok(server.Commands.Count(c => c == "help") == 1 && rt.OpenControlSessionCount == 1,
            $"Kontrol bağlantısı yeniden kullanıldı, help bir kez soruldu (komutlar: {server.Commands.Count}).");
        SaveWindowImage(d, Path.Combine(outDir, "r63-02-esitlendi.png"));

        // ---- 3) Aktif yarış → reddedilir, komut gönderilmez, hata ayrı pencerede (tanılamada pencere açılmaz, metin saklanır)
        int before = server.Commands.Count(c => c.StartsWith("setdate", StringComparison.Ordinal));
        rt.SaveRace(race with { GunTime = DateTime.Now.AddMinutes(-10) });
        LastClockError = null;
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitFor(() => LastClockError is not null, 10000);
        Pump();
        Ok(LastClockError?.Contains("Aktif yarış", StringComparison.Ordinal) == true && server.Commands.Count(c => c.StartsWith("setdate", StringComparison.Ordinal)) == before
           && V("result").Text.Length == 0,
            "Resmi start verilmiş yarışta Eşitle reddedildi, setdate gönderilmedi, hata ana ekrana değil ayrı pencereye: " + LastClockError);
        SaveWindowImage(d, Path.Combine(outDir, "r63-03-aktif-yaris.png"));
        d.Close();
        Vm.Log.EntryAdded -= Collect;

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
        Ok(ClockErrorText(LastClockResult!.Message) is var shortText && shortText.Length < 160 && !shortText.Contains("Ayrıntı", StringComparison.Ordinal)
           && !shortText.Contains("yönlendirme", StringComparison.Ordinal) && shortText.Contains("bağlanılamadı", StringComparison.Ordinal),
            "Hata penceresi kısa ve anlaşılır (teknik ayrıntı günlükte): " + ClockErrorText(LastClockResult!.Message));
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
