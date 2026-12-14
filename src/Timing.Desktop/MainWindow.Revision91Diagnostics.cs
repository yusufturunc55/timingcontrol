using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r91, --demo OLMADAN, ayrı --data-root zorunlu): Web Servisleri — GERÇEK WPF penceresi ve GERÇEK HTTP (tanılama içi sunucu; YBT.Server
    /// web sonuç uçlarının biçimi: sayısal ID 1001'den, aynı yarış = aynı ID, yayın durumu, herkese açık uç yalnızca yayındaki yarışta 200).
    /// Ana ekran düğmesi → pencere → açık yarışın sonuçlarını gönder → yayın (kesin / kaldır) → bağlantı kopyala / QR / çift tıklama → arama →
    /// yeniden gönderim (aynı ID) → erişilemeyen web adresi → sunucu kapalı.
    /// </summary>
    public async Task<string> RunRevision91DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        await WaitFor(() => IsVisible, 10000);
        Pump();
        await using var server = R91FakeWebServer.Start();
        string url = server.Url;
        var settings = Vm.Settings.Clone();
        settings.CentralServerUrl = url;
        settings.CentralWebBaseUrl = "";
        settings.CentralAutoSync = false;
        Vm.ApplySettings(settings);
        Vm.CentralSync.Secrets.Save(CentralCredentials.ManagementSlot(url), server.Key);   // Revizyon 87 yönetim kimliği (eşleştirilmiş kurulum)
        string? opened = null, copied = null;
        ExternalBrowser.Override = u => { opened = u; return true; };
        WebServicesWindow.ConfirmOverride = _ => true;
        WebServicesWindow.ClipboardOverride = t => copied = t;
        string qrPath = Path.Combine(outDir, "r91-qr.png");
        WebServicesWindow.QrSavePathOverride = qrPath;
        try
        {
            // ---- 1) sentetik gerçek-tür yarış: 10K (Start, 5K, Finish), 4 sporcu; e-posta / telefon / doğum tarihi / chip içerir
            await Vm.NewSetupRaceAsync("R91 Web Yarışı", new DateTime(2027, 4, 11), "");
            var rt = Rt!;
            if (SetupWizard is { } wizard) wizard.Close();
            var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
            int fin = rt.MainFinish!.Id;
            rt.SaveCourse(race.Id, [new(0, "Start", PointKind.Start, 0), new(0, "5K", PointKind.Checkpoint, 5000), new(fin, "Finish", PointKind.Finish, 10000)]);
            var pts = rt.GetCourse(race.Id).Points.Select(p => p.Point).ToList();
            var gun = new DateTime(2027, 4, 11, 9, 0, 0);
            var readers = pts.Select((p, i) => rt.SaveReader(new ReaderConfig(0, p.Name + "-r91", "192.0.2." + (50 + i), 10000 + i, p.Id, false, ComputerName: p.Id == fin ? "" : "R91 PC " + i)).Config.Id).ToArray();
            var lines = pts.Select(_ => new List<string>()).ToArray();
            static string Chip(int bib) => "0580000" + bib.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(5, '0');
            void Add(int bib, params (int Slot, double Min)[] reads)
            {
                rt.SaveAthlete(new Athlete(0, bib.ToString(System.Globalization.CultureInfo.InvariantCulture), Chip(bib), "Ad" + bib, "Soyad", race.Id, "TUR", "", bib % 2 == 0 ? "K" : "E", "30-34", null,
                    "1988-03-03", Email: $"r91-{bib}@example.com", Phone: "0555111222" + bib, SeqNo: (100 + bib).ToString(System.Globalization.CultureInfo.InvariantCulture)));
                foreach (var (slot, min) in reads) lines[slot].Add(IpicoLineBuilder.BuildTagLine(0, Chip(bib), 0, 1, gun.AddMinutes(min)));
            }
            Add(1, (0, 0.1), (1, 20), (2, 40));
            Add(2, (0, 0.2), (1, 22), (2, 44));
            Add(3, (0, 0.3), (1, 25));
            Add(4);
            rt.SetGun(race.Id, gun, "r91");
            for (int i = 0; i < pts.Count; i++)
            {
                string f = Path.Combine(outDir, $"r91-{i}.txt");
                File.WriteAllLines(f, lines[i]);
                rt.ImportPassFile(f, readers[i]);
            }
            rt.RecalculateNow();

            // ---- 2) ana ekran "Web Servisleri" düğmesi pencereyi açar (eski "henüz geliştirilmedi" iletisi yok)
            var button = FindAll<Button>(this).FirstOrDefault(b => b.Content?.ToString() == Loc.T("Menu.WebServices"));
            Ok(button is not null, "Ana ekranda \"Web Servisleri\" düğmesi var.");
            button?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await WaitFor(() => Application.Current.Windows.OfType<WebServicesWindow>().Any(w => w.IsLoaded), 8000);
            var win = Application.Current.Windows.OfType<WebServicesWindow>().FirstOrDefault();
            Ok(win is not null, "Düğme Web Servisleri penceresini açtı.");
            if (win is null) return report.ToString();
            await WaitFor(() => win.ResultText.Contains("listelendi", StringComparison.Ordinal), 10000);
            Pump();
            var headers = FindAll<DataGrid>(win).First().Columns.Select(c => c.Header?.ToString() ?? "").ToList();
            Ok(headers.SequenceEqual(["YARIŞ ID", "YARIŞ ADI", "TARİH", "MESAFELER", "SPORCU", "START ALAN", "FINISH", "YARIŞ DURUMU", "YAYIN DURUMU", "WEB BAĞLANTISI", "SON GÜNCELLEME"]),
                "Tablo sütunları: " + string.Join(" | ", headers));
            Ok(win.Rows.Count == 0, $"Başlangıçta sunucuda yarış yok ({win.Rows.Count} satır).");

            // ---- 3) açık yarışın sonuçlarını gönder → yarış sunucuda yoksa önce tanım ("kayıtlı", görev YOK), sonra sonuçlar; ID 1001
            Tagged<Button>(win, "web:send-open")!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await WaitFor(() => win.Rows.Count == 1 && win.ResultText.Contains("listelendi", StringComparison.Ordinal), 20000);
            await WaitFor(() => win.Rows[0].LinkState != "Denetleniyor…", 8000);
            Pump();
            var row = win.Rows.FirstOrDefault();
            Ok(row is { WebId: 1001, Athletes: "4", Started: "3", Finished: "2" } && row.Name == "R91 Web Yarışı" && row.Date == "2027-04-11" && row.Distances == "10K",
                $"Sonuçlar gönderildi: ID {row?.WebIdText}, {row?.Athletes} sporcu / {row?.Started} start / {row?.Finished} finish, mesafe {row?.Distances}.");
            Ok(server.Calls.Contains("PUT definition") && !server.Calls.Any(c => c.Contains("publish", StringComparison.Ordinal)),
                "Yarış tanımı \"kayıtlı\" olarak aktarıldı; yayımlama / saha görevi çağrılmadı (" + string.Join(", ", server.Calls) + ").");
            string stored = server.LastResultsBody;
            Ok(stored.Length > 0 && !stored.Contains("example.com", StringComparison.Ordinal) && !stored.Contains("0555111222", StringComparison.Ordinal)
               && !stored.Contains("1988-03-03", StringComparison.Ordinal) && !stored.Contains(Chip(1), StringComparison.Ordinal) && stored.Contains("\"seqNo\":\"101\"", StringComparison.Ordinal),
                "Sunucuya giden sonuçlarda e-posta, telefon, doğum tarihi, chip yok; Sıra No ayrı alanda.");
            Ok(row is { Publication: "Yayında değil", LinkState: "Yayında değil", Link: var l } && l == url + "/1001",
                $"Yeni yarış yayında değil; bağlantı {row?.Link} gerçekten denetlendi: \"{row?.LinkState}\".");
            SaveWindowImage(win, Path.Combine(outDir, "r91-01-gonderildi.png"));

            // ---- 4) kesin sonuç olarak yayınla → herkese açık uç erişilebilir
            win.SelectWebId(1001);
            await win.SetPublicationForDiagnosticsAsync("final");
            await WaitFor(() => win.Rows.FirstOrDefault() is { Publication: "Kesin sonuç", LinkState: "Erişilebilir" }, 10000);
            Ok(win.Rows.FirstOrDefault() is { Publication: "Kesin sonuç", LinkState: "Erişilebilir" }, $"Kesin sonuç yayında; bağlantı \"{win.Rows.FirstOrDefault()?.LinkState}\".");

            // ---- 5) Bağlantıyı Kopyala / QR Kod / çift tıklama / Yarış Bilgileri düğmesi
            win.SelectWebId(1001);
            Pump();
            Click(win, "web:copy");
            Ok(copied == url + "/1001", "Bağlantı kopyalandı: " + copied);
            Click(win, "web:qr");
            byte[] qr = File.Exists(qrPath) ? File.ReadAllBytes(qrPath) : [];
            Ok(qr.Length > 100 && qr[1] == (byte)'P' && qr[2] == (byte)'N' && qr[3] == (byte)'G', $"QR kod PNG olarak yazıldı ({qr.Length} bayt).");
            var grid = FindAll<DataGrid>(win).First();
            grid.ScrollIntoView(grid.Items[0]);
            Pump();
            var gridRow = (DataGridRow?)grid.ItemContainerGenerator.ContainerFromIndex(0);
            // MouseDoubleClick doğrudan (direct) olaydır: WPF onu yoldaki her Control'de ayrı yükseltir — tablo, tıklanan satırdaki öğeyle alır.
            var cell = gridRow is null ? null : FindAll<DataGridCell>(gridRow).FirstOrDefault();
            grid.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent, Source = (object?)cell ?? grid });
            Ok(opened == url + "/1001", "Çift tıklama web sayfasını açtı: " + opened);
            Ok(new[] { "web:open", "web:copy", "web:qr", "web:update", "web:publish", "web:hide", "web:provisional", "web:final", "web:info" }.All(t => Tagged<Button>(win, t)?.IsEnabled == true),
                "Satır seçiliyken dokuz işlem düğmesi etkin.");

            // ---- 6) arama: ad / tarih / ID
            win.SetSearch("1001");
            int byId = win.VisibleCount;
            win.SetSearch("11.04.2027");
            int byDate = win.VisibleCount;
            win.SetSearch("web yarışı");
            int byName = win.VisibleCount;
            win.SetSearch("bulunmayan-yaris");
            int none = win.VisibleCount;
            win.SetSearch("");
            Ok((byId, byDate, byName, none) == (1, 1, 1, 0), $"Arama: ID {byId}, tarih {byDate}, ad {byName}, olmayan {none}.");

            // ---- 7) yeniden gönderim (yarış adı değişti): aynı ID, mükerrer kayıt yok, yayın durumu korunur
            rt.SaveRaceInfo("R91 Web Yarışı Yeni Ad", new DateTime(2027, 4, 11), "");
            win.SelectWebId(1001);   // arama süzgeci satırı gizleyince tablo seçimi bırakır
            Pump();
            Click(win, "web:update");
            await WaitFor(() => server.ResultsPuts >= 3 && win.Rows.FirstOrDefault()?.Name == "R91 Web Yarışı Yeni Ad", 20000);
            Pump();
            Ok(win.Rows.Count == 1 && win.Rows[0].WebId == 1001 && win.Rows[0].Publication == "Kesin sonuç" && win.Rows[0].Name == "R91 Web Yarışı Yeni Ad",
                $"Yeniden gönderim: {win.Rows.Count} satır, ID {win.Rows.FirstOrDefault()?.WebIdText}, ad \"{win.Rows.FirstOrDefault()?.Name}\", yayın {win.Rows.FirstOrDefault()?.Publication}.");

            // ---- 8) yayından kaldır: kayıt silinmez, herkese açık uç 404
            win.SelectWebId(1001);
            await win.SetPublicationForDiagnosticsAsync("hidden");
            await WaitFor(() => win.Rows.FirstOrDefault() is { Publication: "Yayında değil", LinkState: "Yayında değil" }, 10000);
            Ok(win.Rows.FirstOrDefault() is { Publication: "Yayında değil", LinkState: "Yayında değil", Athletes: "4" } && server.HasResults(1001),
                "Yayından kaldırıldı: sayfa kapalı, merkezi kayıt duruyor (sporcu 4).");

            // ---- 9) yapılandırılan web adresine ulaşılamıyorsa "Erişilemedi" (çalışıyor gösterilmez)
            var s2 = Vm.Settings.Clone();
            s2.CentralWebBaseUrl = "http://127.0.0.1:" + R91FakeWebServer.FreePort();
            Vm.ApplySettings(s2);
            await win.SetPublicationForDiagnosticsAsync("provisional");
            await WaitFor(() => win.Rows.FirstOrDefault() is { LinkState: not "Denetleniyor…" } r && r.Publication == "Geçici sonuç", 15000);
            Ok(win.Rows.FirstOrDefault() is { LinkState: "Erişilemedi", Publication: "Geçici sonuç" } r9 && r9.Link.StartsWith(s2.CentralWebBaseUrl, StringComparison.Ordinal),
                $"Erişilemeyen web adresi \"{win.Rows.FirstOrDefault()?.LinkState}\" gösteriliyor ({win.Rows.FirstOrDefault()?.Link}).");
            SaveWindowImage(win, Path.Combine(outDir, "r91-02-erisilemedi.png"));
            var s3 = Vm.Settings.Clone();
            s3.CentralWebBaseUrl = "";
            Vm.ApplySettings(s3);

            // ---- 10) sunucu kapalı: liste ve gönderim hata iletisi verir, program çalışmaya devam eder, yerel yarış değişmez
            int athletesBefore = rt.Engine.Athletes.Count;
            server.Stop();
            Click(win, "web:refresh");
            await WaitFor(() => win.ResultText.Contains("ulaşılamadı", StringComparison.Ordinal) || win.ResultText.Contains("zaman aşımı", StringComparison.Ordinal), 20000);
            string downList = win.ResultText;
            Click(win, "web:send-open");
            await WaitFor(() => win.ResultText != downList && !win.ResultText.EndsWith("…", StringComparison.Ordinal), 20000);
            Ok((downList.Contains("ulaşılamadı", StringComparison.Ordinal) || downList.Contains("zaman aşımı", StringComparison.Ordinal))
               && (win.ResultText.Contains("ulaşılamadı", StringComparison.Ordinal) || win.ResultText.Contains("zaman aşımı", StringComparison.Ordinal)) && rt.Engine.Athletes.Count == athletesBefore,
                $"Sunucu kapalı: liste \"{downList}\", gönderim \"{win.ResultText}\"; yerel yarış etkilenmedi.");
            win.Close();
        }
        catch (Exception ex)
        {
            Ok(false, "Tanılama istisnası: " + ex);
        }
        finally
        {
            ExternalBrowser.Override = null;
            WebServicesWindow.ConfirmOverride = null;
            WebServicesWindow.ClipboardOverride = null;
            WebServicesWindow.QrSavePathOverride = null;
        }
        return report.ToString();

        static T? Tagged<T>(Window w, string tag) where T : FrameworkElement => FindAll<T>(w).FirstOrDefault(x => Equals(x.Tag, tag));

        void Click(Window w, string tag)
        {
            Tagged<Button>(w, tag)?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Pump();
        }
    }
}

/// <summary>Tanılama içi web sonuç sunucusu (YBT.Server Revizyon 91 uçlarının biçimi; yalnızca 127.0.0.1).</summary>
internal sealed class R91FakeWebServer : IAsyncDisposable
{
    private sealed class WebRace
    {
        public long WebId;
        public string Uid = "", Name = "", Date = "", Publication = "hidden", Results = "";
        public List<string> Distances = [];
        public int Athletes, Started, Finished;
        public long Revision;
    }

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (string Name, string Date, List<string> Distances)> _races = [];
    private readonly Dictionary<string, WebRace> _web = [];
    private long _next = 1001;
    private int _resultsPuts;

    public string Key { get; } = "ybt_r91-" + Guid.NewGuid().ToString("N");
    public string Url { get; }
    public List<string> Calls { get; } = [];
    public string LastResultsBody { get; private set; } = "";
    public int ResultsPuts => Volatile.Read(ref _resultsPuts);

    private R91FakeWebServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Url = "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port;
    }

    public static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    public static R91FakeWebServer Start()
    {
        var s = new R91FakeWebServer();
        var ct = s._cts.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await s._listener.AcceptTcpClientAsync(ct); }
                catch (Exception) { return; }   // dinleme durduruldu (tanılamada sunucu kapatma)
                _ = Task.Run(() => s.ServeAsync(client), CancellationToken.None);
            }
        }, CancellationToken.None);
        return s;
    }

    public bool HasResults(long webId)
    {
        lock (_gate) return _web.Values.Any(w => w.WebId == webId && w.Results.Length > 0);
    }

    public void Stop()
    {
        _cts.Cancel();
        _listener.Stop();
    }

    public ValueTask DisposeAsync()
    {
        Stop();
        _cts.Dispose();
        return ValueTask.CompletedTask;
    }

    private (string Status, string Body) Handle(string method, string path, string body, string auth)
    {
        string[] seg = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        lock (_gate)
        {
            if (method == "GET" && seg is ["api", "v1", "public", "races", var pid])
            {
                var w = _web.Values.FirstOrDefault(x => x.WebId.ToString(System.Globalization.CultureInfo.InvariantCulture) == pid);
                return w is null || w.Publication == "hidden" ? ("404 Not Found", "{\"error\":\"Bu yarışın sonuçları yayında değil.\"}") : ("200 OK", w.Results);
            }
            if (auth != "Bearer " + Key) return ("401 Unauthorized", "");
            if (method == "PUT" && seg is ["api", "v1", "races", var uid, "results"])
            {
                Interlocked.Increment(ref _resultsPuts);
                Calls.Add("PUT results");
                if (!_races.TryGetValue(uid, out var def)) return ("404 Not Found", "{\"error\":\"Yarış merkezi sunucuda yok; önce yarış tanımı gönderilmeli.\"}");
                var node = JsonNode.Parse(body)!;
                long rev = node["revision"]!.GetValue<long>();
                if (!_web.TryGetValue(uid, out var w)) _web[uid] = w = new WebRace { WebId = _next++, Uid = uid };
                bool accepted = rev > w.Revision;
                if (accepted)
                {
                    LastResultsBody = body;
                    var athletes = node["athletes"]!.AsArray();
                    (w.Revision, w.Results, w.Athletes) = (rev, body, athletes.Count);
                    w.Finished = athletes.Count(a => a!["status"]!.GetValue<string>() == "finished" && a["gunMs"] is not null);
                    w.Started = athletes.Count(a => a!["status"]!.GetValue<string>() is "running" or "finished" or "dnf" or "dq"
                        && (a["gunMs"] is not null || a["splits"]!.AsArray().Any(sp => sp!["gunMs"] is not null && sp["source"]!.GetValue<string>() != "estimated")));
                }
                if (accepted && node["name"]?.GetValue<string>() is { } newName)
                    _races[uid] = def = (newName, node["date"]?.GetValue<string>() ?? def.Date, def.Distances);   // sunucu: etkin olmayan yarışta başlık güncellenir
                (w.Name, w.Date, w.Distances) = def;
                return ("200 OK", JsonSerializer.Serialize(new { webId = w.WebId, accepted, created = w.Revision == rev, revision = w.Revision, publication = w.Publication }));
            }
            if (method == "PUT" && seg is ["api", "v1", "races", var uid2])
            {
                Calls.Add("PUT definition");
                var node = JsonNode.Parse(body)!;
                _races[uid2] = (node["name"]!.GetValue<string>(), node["date"]!.GetValue<string>(), [.. node["distances"]!.AsArray().Select(d => d!["name"]!.GetValue<string>())]);
                if (_web.TryGetValue(uid2, out var w)) (w.Name, w.Date, w.Distances) = _races[uid2];
                return ("200 OK", "{\"state\":\"stored\"}");
            }
            if (method == "GET" && seg is ["api", "v1", "web", "races"])
            {
                var list = _races.Select(r =>
                {
                    _web.TryGetValue(r.Key, out var w);
                    if (w is not null) (w.Name, w.Date, w.Distances) = r.Value;
                    return new
                    {
                        webId = w?.WebId, raceUid = r.Key, name = r.Value.Name, date = r.Value.Date, organization = "", distances = r.Value.Distances,
                        athletes = w?.Athletes, started = w?.Started, finished = w?.Finished, state = "stored", stateName = "Kayıtlı",
                        publication = w?.Publication ?? "hidden",
                        publicationName = (w?.Publication ?? "hidden") switch { "final" => "Kesin sonuç", "provisional" => "Geçici sonuç", _ => "Yayında değil" },
                        resultsRevision = w?.Revision ?? 0, resultsUtc = w is null ? (DateTime?)null : DateTime.UtcNow, updatedUtc = DateTime.UtcNow,
                    };
                });
                return ("200 OK", JsonSerializer.Serialize(list));
            }
            if (method == "POST" && seg is ["api", "v1", "web", "races", var wid, "publication"])
            {
                Calls.Add("POST publication");
                var w = _web.Values.FirstOrDefault(x => x.WebId.ToString(System.Globalization.CultureInfo.InvariantCulture) == wid);
                if (w is null) return ("404 Not Found", "{\"error\":\"yok\"}");
                w.Publication = JsonNode.Parse(body)!["publication"]!.GetValue<string>();
                return ("200 OK", "{}");
            }
            Calls.Add(method + " " + path);
            return ("404 Not Found", "");
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var buf = new List<byte>();
                var one = new byte[1];
                while (!(buf.Count >= 4 && buf[^4] == '\r' && buf[^3] == '\n' && buf[^2] == '\r' && buf[^1] == '\n'))
                {
                    if (await stream.ReadAsync(one) == 0) return;
                    buf.Add(one[0]);
                }
                var head = Encoding.ASCII.GetString([.. buf]).Split("\r\n");
                var first = head[0].Split(' ');
                var headers = head.Skip(1).Where(h => h.Contains(':')).ToDictionary(h => h[..h.IndexOf(':')].Trim(), h => h[(h.IndexOf(':') + 1)..].Trim(), StringComparer.OrdinalIgnoreCase);
                int len = headers.TryGetValue("Content-Length", out var n) ? int.Parse(n, System.Globalization.CultureInfo.InvariantCulture) : 0;
                var bytes = new byte[len];
                int read = 0;
                while (read < len)
                {
                    int r = await stream.ReadAsync(bytes.AsMemory(read));
                    if (r == 0) break;
                    read += r;
                }
                var (status, body) = Handle(first[0], first[1], Encoding.UTF8.GetString(bytes, 0, read), headers.GetValueOrDefault("Authorization") ?? "");
                byte[] payload = Encoding.UTF8.GetBytes(body);
                byte[] h2 = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(h2);
                await stream.WriteAsync(payload);
            }
            catch (IOException ex)
            {
                System.Diagnostics.Trace.WriteLine("R91 tanılama sunucusu: bağlantı kesildi — " + ex.Message);
            }
        }
    }
}
