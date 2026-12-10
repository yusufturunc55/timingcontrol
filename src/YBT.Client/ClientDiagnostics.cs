using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Timing.Desktop;
using Ybt.Agent.Core;

namespace Ybt.Client;

/// <summary>
/// Revizyon 62: YBT Client WPF tanılaması (<c>--diag &lt;klasör&gt; --pipe &lt;ad&gt;</c>). Süreç içinde GERÇEK bir Agent (konsol kipi,
/// geçici veri klasörü — ProgramData'ya ve kurulu servise dokunmaz) ve 127.0.0.1 üzerinde gerçek TCP ile yanıt veren küçük bir YBT
/// sağlık sunucusu başlatır; gerçek pencerelerde düğmelere WPF olayıyla tıklar. Sonuç <c>sonuc.txt</c> ([OK] / [HATA]) ve ekran görüntüleri.
/// Windows izin istemi (UAC) açılmaz (<see cref="ClientOptions.NoElevation"/>).
/// </summary>
internal static class ClientDiagnostics
{
    private static readonly List<string> Lines = [];
    private static int _ok, _fail;

    private static void Check(bool ok, string what)
    {
        Lines.Add((ok ? "[OK]   " : "[HATA] ") + what);
        if (ok) _ok++;
        else _fail++;
    }

    public static async Task RunAsync(Application app, string outDir)
    {
        Directory.CreateDirectory(outDir);
        string root = Path.Combine(outDir, "agent-veri");
        int code = 1;
        AgentRuntime? agent = null;
        FakeHealthServer? server = null;
        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            agent = new AgentRuntime(new AgentOptions { Root = root, PipeName = App.Options.PipeName, ConsoleMode = true, HealthTimeout = TimeSpan.FromSeconds(3) });
            agent.Start();
            server = new FakeHealthServer();
            var main = ((App)app).MainView!;
            main.Show();
            await App.Agent.RefreshAsync();
            await Settle();

            // ---- Ana ekran: gerçek Agent değerleri, geliştirilmemiş alanlar işaretli
            var v = main.Values;
            var st = App.Agent.Status;
            Check(st is not null && App.Agent.Error is null, "Agent durumu IPC ile alındı");
            Check(v["pc:agentid"].Text == st?.AgentId && Guid.TryParse(st?.AgentId, out _), "Agent ID ana ekranda gerçek değer: " + v["pc:agentid"].Text);
            Check(v["pc:windows"].Text == Environment.MachineName, "Windows bilgisayar adı: " + v["pc:windows"].Text);
            Check(v["pc:central"].Text.StartsWith("Eşleştirilmedi", StringComparison.Ordinal), "merkezi ad uydurulmadı: " + v["pc:central"].Text);
            Check(v["pc:pairing"].Text.StartsWith("Eşleştirilmedi", StringComparison.Ordinal), "eşleştirme durumu: " + v["pc:pairing"].Text);
            Check(v["pc:health"].Text.StartsWith("Sunucu adresi girilmedi", StringComparison.Ordinal), "sunucu yokken erişim: " + v["pc:health"].Text);
            Check(v["pc:service"].Text.Contains("Konsol kipinde", StringComparison.Ordinal) && v["pc:service"].Text.Contains("IPC bağlı", StringComparison.Ordinal), "servis durumu: " + v["pc:service"].Text);
            Check(v["pc:ip"].Text.Length > 0, "yerel IP: " + v["pc:ip"].Text.Replace(Environment.NewLine, " | ", StringComparison.Ordinal));
            Check(v["pc:version"].Text.Contains(AgentVersion.Text, StringComparison.Ordinal), "sürüm: " + v["pc:version"].Text);
            Check(v["pc:timesync"].Text.Contains("henüz denetlenmiyor", StringComparison.Ordinal), "zaman senkronu doğrulanmış gösterilmez: " + v["pc:timesync"].Text);
            foreach (var key in new[] { "tr:total", "tr:acked", "tr:pending", "tr:last" })
                Check(v[key].Text == UiKit.NotDeveloped, $"{key} = \"{UiKit.NotDeveloped}\" (sahte sayı yok)");
            Check(v["tr:store"].Text.Contains("hazır", StringComparison.Ordinal), "yerel depolama gerçek: " + v["tr:store"].Text.Split(Environment.NewLine)[0]);
            var notes = Find<TextBlock>(main).Where(t => t.Tag is "home:readers:note" or "home:chips:note").ToList();
            Check(notes.Count == 2 && notes.All(t => t.Text.StartsWith(UiKit.NotDeveloped, StringComparison.Ordinal)), "READER'LAR / SON CHIP OKUMALARI boş, \"Henüz geliştirilmedi\" notlu");
            Check(Find<DataGrid>(main).All(g => g.Items.Count == 0), "tablolarda sahte satır yok");
            Check(!AllText(main).Any(t => t.Contains("Online", StringComparison.OrdinalIgnoreCase) || t.Contains("çevrimiçi", StringComparison.OrdinalIgnoreCase)), "\"Online / çevrimiçi\" gösterilmez");
            Check(main.NavButtons.Keys.SequenceEqual(["home", "readers", "passes", "logs", "settings"]), "üst menü: Ana Ekran, Reader'lar, Geçişler, Log Kayıtları, Ayarlar");
            Snap(main, Path.Combine(outDir, "ana-ekran.png"));

            // ---- Ayarlar: geçersiz adres, kaydet, sına
            Click(main.NavButtons["settings"]);
            await Settle();
            var url = Find<TextBox>(main).Single(t => Equals(t.Tag, "settings:url"));
            var http = Find<CheckBox>(main).Single(c => Equals(c.Tag, "settings:http"));
            var result = Find<TextBlock>(main).Single(t => Equals(t.Tag, "settings:result"));
            url.Text = "http://ybt.ornek.com:8088";
            http.IsChecked = true;
            Click(ButtonByTag(main, "settings:save"));
            await WaitFor(() => result.Text.Length > 0 && result.Text != "Sınanıyor…");
            Check(result.Text.Contains("yerel ağ", StringComparison.OrdinalIgnoreCase) && App.Agent.Status?.ServerUrl == "", "internet adresinde HTTP reddedildi, ayar değişmedi: " + result.Text);
            url.Text = server.Url;
            http.IsChecked = false;
            Click(ButtonByTag(main, "settings:save"));
            await WaitFor(() => result.Text.Contains("HTTPS", StringComparison.Ordinal) || result.Text.Contains("https", StringComparison.Ordinal));
            Check(App.Agent.Status?.ServerUrl == "", "geliştirme izni olmadan HTTP reddedildi: " + result.Text);
            http.IsChecked = true;
            result.Text = "";
            Click(ButtonByTag(main, "settings:save"));
            await WaitFor(() => result.Text.Length > 0);
            await App.Agent.RefreshAsync();
            Check(App.Agent.Status?.ServerUrl == server.Url, "sunucu adresi Agent'a kaydedildi (UAC'siz, konsol kipi sahibi): " + result.Text);
            Check(File.ReadAllText(Path.Combine(root, "Config", "agent.json")).Contains(server.Url, StringComparison.Ordinal), "Agent yapılandırma dosyasına yazıldı");
            result.Text = "";
            Click(ButtonByTag(main, "settings:test"));
            await WaitFor(() => result.Text.StartsWith("Sunucu hazır", StringComparison.Ordinal) || result.Text.Contains("Erişil", StringComparison.Ordinal), 15);
            Check(result.Text.StartsWith("Sunucu hazır", StringComparison.Ordinal) && result.Text.Contains("YBT.Server 9.9.9", StringComparison.Ordinal), "Bağlantıyı Sına (gerçek HTTP): " + result.Text);
            Snap(main, Path.Combine(outDir, "ayarlar.png"));

            // ---- Ana ekran Bağlantıyı Sına + Durumu Yenile
            Click(main.NavButtons["home"]);
            await Settle();
            Click(ButtonByTag(main, "client:test"));
            await WaitFor(() => main.HomeResult!.Text.StartsWith("Sunucu hazır", StringComparison.Ordinal), 15);
            await App.Agent.RefreshAsync();
            await Settle();
            Check(main.Values["pc:health"].Text.StartsWith("Erişilebilir", StringComparison.Ordinal), "ana ekran sunucu erişimi: " + main.Values["pc:health"].Text);
            Click(ButtonByTag(main, "client:refresh"));
            await WaitFor(() => main.HomeResult!.Text.StartsWith("Durum Agent'tan alındı", StringComparison.Ordinal));
            Check(main.HomeResult!.Text.StartsWith("Durum Agent'tan alındı", StringComparison.Ordinal), "Durumu Yenile: " + main.HomeResult.Text);

            // ---- Sunucu kapalı → erişilemez (Agent çalışmayı sürdürür)
            server.Dispose();
            server = null;
            Click(ButtonByTag(main, "client:test"));
            await WaitFor(() => main.HomeResult!.Text.StartsWith("Sunucuya ulaşılamadı", StringComparison.Ordinal), 15);
            await App.Agent.RefreshAsync();
            await Settle();
            Check(main.Values["pc:health"].Text.StartsWith("Erişilemiyor", StringComparison.Ordinal) && App.Agent.Error is null, "sunucu kapalı → \"Erişilemiyor\", Agent bağlı: " + main.Values["pc:health"].Text);

            // ---- Log Kayıtları
            Click(main.NavButtons["logs"]);
            await Settle();
            var logBox = Find<TextBox>(main).Single(t => Equals(t.Tag, "logs:text"));
            await WaitFor(() => logBox.Text.Length > 0);
            Check(logBox.Text.Contains("YBT Agent başladı", StringComparison.Ordinal) && logBox.Text.Contains("AYAR DEĞİŞTİ", StringComparison.Ordinal), "Agent günlüğü IPC ile gösterildi");
            Check(!logBox.Text.Contains("parola", StringComparison.OrdinalIgnoreCase), "günlükte parola yok");

            // ---- Reader'lar / Geçişler: geliştirilmedi
            foreach (var page in new[] { "readers", "passes" })
            {
                Click(main.NavButtons[page]);
                await Settle();
                Check(AllText(main).Any(t => t.Contains(UiKit.NotDeveloped, StringComparison.Ordinal)) && Find<DataGrid>(main).All(g => g.Items.Count == 0), $"{page} sayfası \"Henüz geliştirilmedi\", sahte kayıt yok");
            }

            // ---- İlk kurulum sihirbazı (4 adım)
            Click(main.NavButtons["home"]);
            server = new FakeHealthServer();
            main.OpenWizard();
            await Settle();
            var wiz = app.Windows.OfType<SetupWizardWindow>().Single();
            Check(AllText(wiz).Any(t => t == Environment.MachineName) && AllText(wiz).Any(t => t.Contains("DEĞİŞTİRMEZ", StringComparison.Ordinal)), "Adım 1: bilgisayar adı otomatik, ad değiştirilmez");
            Snap(wiz, Path.Combine(outDir, "sihirbaz-1.png"));
            Click(wiz.NextButton);
            await WaitFor(() => wiz.Step == 1);
            wiz.UrlBox.Text = server.Url;
            wiz.HttpBox.IsChecked = true;
            Click(ButtonByTag(wiz, "wizard:test"));
            await WaitFor(() => wiz.TestResult.Text.StartsWith("Sunucu hazır", StringComparison.Ordinal), 15);
            Check(wiz.TestResult.Text.StartsWith("Sunucu hazır", StringComparison.Ordinal), "Adım 2: gerçek sağlık denetimi: " + wiz.TestResult.Text);
            Click(wiz.NextButton);
            await WaitFor(() => wiz.Step == 2 || wiz.Gate.Text.Length > 0, 15);
            Check(wiz.Step == 2 && App.Agent.Status?.ServerUrl == server.Url, "Adım 2 → 3: adres Agent'a kaydedildi " + wiz.Gate.Text);
            Check(wiz.PairCodeBox.IsEnabled && AllText(wiz).Any(t => t.StartsWith("Eşleştirilmedi", StringComparison.Ordinal)), "Adım 3: kod kutusu etkin, eşleştirilmemiş gösterilir");
            // Revizyon 70: geçersiz kod → eşleştirilmez; geçerli tek kullanımlık kod → eşleştirilir.
            wiz.PairCodeBox.Text = "ZZZZ-ZZZZ";
            Click(ButtonByTag(wiz, "wizard:pair"));
            await WaitFor(() => wiz.PairResult.Text.Contains("geçersiz", StringComparison.Ordinal), 15);
            Check(wiz.PairResult.Text.Contains("geçersiz", StringComparison.Ordinal) && App.Agent.Status?.PairingState == "NotPaired", "Adım 3: geçersiz kod reddedildi: " + wiz.PairResult.Text);
            wiz.PairCodeBox.Text = FakeHealthServer.PairCode;
            Click(ButtonByTag(wiz, "wizard:pair"));
            await WaitFor(() => wiz.PairResult.Text.StartsWith("Eşleştirildi", StringComparison.Ordinal), 15);
            Check(wiz.PairResult.Text.StartsWith("Eşleştirildi", StringComparison.Ordinal) && App.Agent.Status?.PairingState == "Paired"
                  && App.Agent.Status.CentralComputerName == FakeHealthServer.ComputerName, "Adım 3: geçerli kodla eşleştirildi: " + wiz.PairResult.Text);
            Check(server.SawDeviceKey && !server.SawCodeOnHeartbeat, "Eşleştirme sonrası heartbeat cihaz anahtarıyla (Bearer) gönderildi");
            Snap(wiz, Path.Combine(outDir, "sihirbaz-3.png"));
            // Geri → İleri: kalıcı denetimler (adres / kod kutusu) yeniden yerleşir, hata vermez.
            Click(wiz.BackButton);
            await WaitFor(() => wiz.Step == 1);
            Check(wiz.Step == 1 && wiz.UrlBox.Text == server.Url, "Geri: sunucu adımı yeniden açıldı (adres korunur)");
            wiz.Go(2);
            await Settle();
            Check(wiz.Step == 2 && Find<TextBox>(wiz).Any(t => ReferenceEquals(t, wiz.PairCodeBox)), "İleri: eşleştirme adımı yeniden açıldı");
            Click(wiz.NextButton);
            await WaitFor(() => wiz.Step == 3, 15);
            var sum = AllText(wiz).ToList();
            Check(sum.Any(t => t.StartsWith("Erişilebilir", StringComparison.Ordinal)) && sum.Any(t => t.StartsWith("Eşleştirildi", StringComparison.Ordinal)) && sum.Contains(App.Agent.Status!.AgentId),
                "Adım 4: özet gerçek durumlar (erişilebilir, eşleştirildi, Agent ID)");
            Snap(wiz, Path.Combine(outDir, "sihirbaz-4.png"));
            Click(wiz.NextButton);
            await WaitFor(() => !wiz.IsVisible, 15);
            await App.Agent.RefreshAsync();
            Check(App.Agent.Status?.SetupCompletedUtc is not null && !wiz.IsVisible, "Kurulumu Tamamla: Agent'a kaydedildi, sihirbaz kapandı");
            await WaitFor(() => App.Agent.Status?.Heartbeat?.Online == true && App.Agent.Status.AssignedReaders is { Count: 1 }, 15);
            main.Render();
            Check(main.Values["pc:pairing"].Text.StartsWith("Eşleştirildi", StringComparison.Ordinal) && main.Values["pc:heartbeat"].Text.StartsWith("Çevrimiçi", StringComparison.Ordinal),
                "Ana ekran: eşleştirildi + heartbeat çevrimiçi: " + main.Values["pc:heartbeat"].Text);
            Check(AllText(main).Any(t => t.Contains("Bağlantı doğrulanmadı", StringComparison.Ordinal)) && !AllText(main).Any(t => t.Contains("Reader 01", StringComparison.Ordinal) && t.Contains("Bağlı", StringComparison.Ordinal)),
                "Ana ekran: merkezden atanan reader listelendi, bağlı gösterilmedi");

            // ---- Agent kapandı → Client sahte durum göstermez
            string idBefore = App.Agent.Status!.AgentId;
            await agent.DisposeAsync();
            agent = null;
            await App.Agent.RefreshAsync();
            await Settle();
            Check(App.Agent.Error is not null && main.Values["pc:service"].Text.Contains("IPC bağlantısı yok", StringComparison.Ordinal), "Agent durunca: " + main.Values["pc:service"].Text);
            Check(AllText(main).Any(t => t.Contains("SON ALINAN durumdur", StringComparison.Ordinal)), "eski durum açıkça \"güncel değil\" işaretli");
            Snap(main, Path.Combine(outDir, "agent-yok.png"));

            // ---- Agent yeniden başlatıldı → aynı kimlik, ayar korunur
            agent = new AgentRuntime(new AgentOptions { Root = root, PipeName = App.Options.PipeName, ConsoleMode = true });
            agent.Start();
            await App.Agent.RefreshAsync();
            Check(App.Agent.Status?.AgentId == idBefore && App.Agent.Status.ServerUrl == server.Url && App.Agent.Status.SetupCompletedUtc is not null,
                "Agent yeniden başladı: aynı Agent ID, ayarlar korundu");
            code = _fail == 0 ? 0 : 1;
        }
        catch (Exception ex)
        {
            Check(false, "Tanılama hatası: " + ex);
        }
        finally
        {
            server?.Dispose();
            if (agent is not null) await agent.DisposeAsync();
            Lines.Add($"SONUC: OK {_ok}  HATA {_fail}");
            File.WriteAllLines(Path.Combine(outDir, "sonuc.txt"), Lines, new UTF8Encoding(false));
            app.Shutdown(_fail == 0 ? code : 1);
        }
    }

    // ------------------------------------------------------------------ yardımcılar

    private static async Task Settle()
    {
        await Task.Delay(150);
        await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private static async Task WaitFor(Func<bool> condition, int seconds = 10)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition() && DateTime.UtcNow < until) await Task.Delay(100);
        await Settle();
    }

    private static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, b));

    private static Button ButtonByTag(DependencyObject root, string tag) => Find<Button>(root).Single(b => Equals(b.Tag, tag) || b.Uid == tag);

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject d) continue;
            if (d is T t) yield return t;
            foreach (var x in Find<T>(d)) yield return x;
        }
    }

    private static IEnumerable<string> Texts(DependencyObject root) => Find<TextBlock>(root).Select(t => t.Text);

    private static IEnumerable<string> AllText(DependencyObject root) => Texts(root).Concat(Find<TextBox>(root).Select(t => t.Text));

    private static void Snap(Window w, string file)
    {
        w.UpdateLayout();
        var visual = (FrameworkElement)w.Content;
        int width = Math.Max(1, (int)visual.ActualWidth), height = Math.Max(1, (int)visual.ActualHeight);
        var bmp = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Theme.Brush("BgBrush"), null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new VisualBrush(visual), null, new Rect(0, 0, width, height));
        }
        bmp.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(file);
        enc.Save(fs);
    }

    /// <summary>127.0.0.1 üzerinde gerçek TCP ile /health/ready ve /health/live yanıtlayan küçük sunucu (yalnızca tanılama).</summary>
    private sealed class FakeHealthServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cts = new();

        public FakeHealthServer()
        {
            _listener.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";
            _ = Task.Run(LoopAsync);
        }

        public string Url { get; }

        /// <summary>Revizyon 70: tanılamanın geçerli tek kullanımlık kodu ve sahte cihaz anahtarı (yalnızca bu süreçte).</summary>
        public const string PairCode = "TANI-2345";
        public const string ComputerName = "Tanılama Finish PC";
        private const string Key = "ybtd_tanilamaanahtari0000000000000000000000";
        private bool _used;
        public bool SawDeviceKey { get; private set; }
        public bool SawCodeOnHeartbeat { get; private set; }

        private static async Task<string> ReadRequestAsync(NetworkStream s)
        {
            var data = new List<byte>();
            var buf = new byte[4096];
            while (true)
            {
                int n = await s.ReadAsync(buf);
                if (n == 0) break;
                data.AddRange(buf.AsSpan(0, n).ToArray());
                string text = Encoding.UTF8.GetString([.. data]);
                int end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (end < 0) continue;
                var m = System.Text.RegularExpressions.Regex.Match(text[..end], @"Content-Length:\s*(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                int length = m.Success ? int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
                if (Encoding.UTF8.GetByteCount(text) - Encoding.UTF8.GetByteCount(text[..(end + 4)]) >= length) return text;
            }
            return Encoding.UTF8.GetString([.. data]);
        }

        private (string Status, string Body) Respond(string req)
        {
            string line = req.Split("\r\n")[0];
            if (line.Contains("/health/live", StringComparison.Ordinal)) return ("200 OK", "{\"status\":\"live\",\"version\":\"9.9.9\"}");
            if (line.Contains("/health/", StringComparison.Ordinal)) return ("200 OK", "{\"status\":\"ready\"}");
            bool csrf = req.Contains("X-YBT-Istek: 1", StringComparison.OrdinalIgnoreCase);
            if (line.Contains("/api/v1/device/pair", StringComparison.Ordinal))
            {
                var o = System.Text.Json.Nodes.JsonNode.Parse(req[(req.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..])!;
                if (!csrf || _used || o["code"]?.GetValue<string>() != PairCode) return ("400 Bad Request", "{\"error\":\"Eşleştirme kodu geçersiz, kullanılmış ya da süresi dolmuş.\"}");
                _used = true;
                return ("200 OK", System.Text.Json.JsonSerializer.Serialize(new { computerUid = "d1a90000-0000-4000-8000-000000000070", computerName = ComputerName, agentId = o["agentId"]!.GetValue<string>(), deviceKey = Key, heartbeatSeconds = 10 }));
            }
            if (!req.Contains("Authorization: Bearer " + Key, StringComparison.Ordinal)) return ("401 Unauthorized", "{\"error\":\"Cihaz eşleştirmesi geçersiz.\",\"code\":\"device-revoked\"}");
            SawDeviceKey = true;
            if (req.Contains(PairCode, StringComparison.Ordinal)) SawCodeOnHeartbeat = true;
            if (line.Contains("/api/v1/device/heartbeat", StringComparison.Ordinal))
                return ("200 OK", System.Text.Json.JsonSerializer.Serialize(new { computerUid = "d1a90000-0000-4000-8000-000000000070", computerName = ComputerName, computerEnabled = true, heartbeatSeconds = 10, inventoryRevision = 3, serverUtc = DateTime.UtcNow }));
            if (line.Contains("/api/v1/device/readers", StringComparison.Ordinal))
                return ("200 OK", System.Text.Json.JsonSerializer.Serialize(new { computerUid = "d1a90000-0000-4000-8000-000000000070", computerName = ComputerName, inventoryRevision = 3,
                    readers = new[] { new { deviceUid = "r-70", name = "Reader 01", ip = "192.0.2.70", tcpPort = 10000, connectionMethod = "TCP", description = "", connectionStateName = "Bağlantı doğrulanmadı" } } }));
            return ("404 Not Found", "{\"error\":\"yok\"}");
        }

        private async Task LoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                TcpClient c;
                try
                {
                    c = await _listener.AcceptTcpClientAsync(_cts.Token);
                }
                catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
                {
                    return;
                }
                _ = Task.Run(async () =>
                {
                    using (c)
                    {
                        try
                        {
                            var s = c.GetStream();
                            string req = await ReadRequestAsync(s);
                            var (status, body) = Respond(req);
                            string resp = $"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";
                            await s.WriteAsync(Encoding.UTF8.GetBytes(resp));
                        }
                        catch (IOException)
                        {
                            // İstemci bağlantıyı kapattı; tanılama sonucu Client tarafında denetlenir.
                        }
                    }
                });
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            _listener.Stop();
        }
    }
}
