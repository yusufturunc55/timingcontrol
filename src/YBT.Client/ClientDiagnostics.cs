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
using Ybt.Agent.Core.Service;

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
        using var data = new FakeDataPort();
        using var control = new FakeControlPort();
        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            agent = new AgentRuntime(new AgentOptions { Root = root, PipeName = App.Options.PipeName, ConsoleMode = true, HealthTimeout = TimeSpan.FromSeconds(3), HeartbeatInterval = TimeSpan.FromSeconds(1), Readers = ReaderOptions(control.Port) });
            agent.Start();
            server = new FakeHealthServer { DataPort = data.Port };
            var main = ((App)app).MainView!;
            main.Show();
            await App.Agent.RefreshAsync();
            await Settle();

            // ---- Eşleştirilmemiş bilgisayar: YALNIZCA bekleme iletisi + turuncu "Cihazı Eşleştir" (Revizyon 72)
            var st = App.Agent.Status;
            Check(st is not null && App.Agent.Error is null, "Agent durumu IPC ile alındı");
            Check(main.Waiting.IsVisible && main.Waiting.Text == ClientMainWindow.WaitingText && !main.WorkVisible, "eşleştirilmemiş: yalnızca \"" + main.Waiting.Text + "\"");
            Check(Visible<Button>(main).ToList() is [var only] && ReferenceEquals(only, main.PairButton) && only.Content as string == "Cihazı Eşleştir" && Equals(only.Background, Theme.Brush("AccentBrush")),
                "eşleştirilmemiş ekranda tek düğme: turuncu Cihazı Eşleştir");
            Check(main.PairButton.TranslatePoint(new Point(), main).Y > main.Waiting.TranslatePoint(new Point(0, main.Waiting.ActualHeight), main).Y, "düğme bekleme yazısının altında");
            foreach (var gone in new[] { "Bağlantıyı Sına", "Durumu Yenile", "Ayarlar", "Log Kayıtları", "Geçişler", "Ana Ekran" })
                Check(!ButtonTexts(main).Any(t => t.Contains(gone, StringComparison.OrdinalIgnoreCase)), $"\"{gone}\" düğmesi kaldırıldı");
            Snap(main, Path.Combine(outDir, "eslestirilmemis.png"));

            // ---- Cihazı Eşleştir: sunucu adresi yokken önce sunucu adımı; ikinci tıklama ikinci pencere açmaz
            Click(main.PairButton);
            await Settle();
            Click(main.PairButton);
            await Settle();
            var wiz = app.Windows.OfType<SetupWizardWindow>().Single();
            Check(wiz.Step == 1 && wiz.Gate.Text.Contains("sunucu adresini", StringComparison.Ordinal), "Cihazı Eşleştir (adres yok): tek pencere, sunucu adımı — " + wiz.Gate.Text);
            wiz.Go(0);
            await Settle();
            Check(AllText(wiz).Any(t => t == Environment.MachineName) && AllText(wiz).Any(t => t.Contains("DEĞİŞTİRMEZ", StringComparison.Ordinal)), "Adım 1: bilgisayar adı otomatik, ad değiştirilmez");
            Snap(wiz, Path.Combine(outDir, "sihirbaz-1.png"));
            Click(wiz.NextButton);
            await WaitFor(() => wiz.Step == 1);
            wiz.UrlBox.Text = "http://ybt.ornek.com:8088";
            wiz.HttpBox.IsChecked = true;
            Click(wiz.NextButton);
            await WaitFor(() => wiz.Gate.Text.Length > 0);
            Check(wiz.Step == 1 && wiz.Gate.Text.Contains("yerel ağ", StringComparison.OrdinalIgnoreCase) && App.Agent.Status?.ServerUrl == "", "internet adresinde HTTP reddedildi: " + wiz.Gate.Text);
            wiz.UrlBox.Text = server.Url;
            wiz.HttpBox.IsChecked = false;
            wiz.Gate.Text = "";
            Click(wiz.NextButton);
            await WaitFor(() => wiz.Gate.Text.Length > 0);
            Check(wiz.Step == 1 && App.Agent.Status?.ServerUrl == "", "geliştirme izni olmadan HTTP reddedildi: " + wiz.Gate.Text);
            wiz.HttpBox.IsChecked = true;
            Click(ButtonByTag(wiz, "wizard:test"));
            await WaitFor(() => wiz.TestResult.Text.StartsWith("Sunucu hazır", StringComparison.Ordinal), 15);
            Check(wiz.TestResult.Text.StartsWith("Sunucu hazır", StringComparison.Ordinal), "Adım 2: gerçek sağlık denetimi: " + wiz.TestResult.Text);
            wiz.Gate.Text = "";   // önceki reddin metni kalırsa aşağıdaki bekleme geçişi beklemeden biterdi (tanılama zamanlaması)
            Click(wiz.NextButton);
            // Adım 3'e geçiş ile Agent durumunun (IPC) yenilenmesi ayrı zamanlarda gelir: ikisi birlikte beklenir (yalnızca tanılama zamanlaması).
            await WaitFor(() => (wiz.Step == 2 && App.Agent.Status?.ServerUrl == server.Url) || wiz.Gate.Text.Length > 0, 15);
            Check(wiz.Step == 2 && App.Agent.Status?.ServerUrl == server.Url, "Adım 2 → 3: adres Agent'a kaydedildi " + wiz.Gate.Text);
            Check(wiz.PairCodeBox.IsEnabled && AllText(wiz).Any(t => t.StartsWith("Eşleştirilmedi", StringComparison.Ordinal)), "Adım 3: kod kutusu etkin, eşleştirilmemiş gösterilir");
            // Revizyon 70: geçersiz kod → eşleştirilmez; geçerli tek kullanımlık kod → eşleştirilir.
            wiz.PairCodeBox.Text = "ZZZZ-ZZZZ";
            Click(ButtonByTag(wiz, "wizard:pair"));
            await WaitFor(() => wiz.LastPairError is not null, 15);
            Check(wiz.LastPairError?.Contains("geçersiz", StringComparison.Ordinal) == true && wiz.IsVisible && App.Agent.Status?.PairingState == "NotPaired" && main.PairButton.IsVisible, "geçersiz kod reddedildi (ayrı hata penceresi), düğme duruyor: " + wiz.LastPairError);
            // Kapatılıp düğmeyle yeniden açılınca doğrudan kod adımı.
            wiz.Close();
            await Settle();
            Click(main.PairButton);
            await Settle();
            wiz = app.Windows.OfType<SetupWizardWindow>().Single();
            Check(wiz.Step == 2 && wiz.PairCodeBox.IsVisible, "Cihazı Eşleştir (adres kayıtlı): doğrudan kod adımı");
            Snap(wiz, Path.Combine(outDir, "cihazi-eslestir.png"));
            wiz.PairCodeBox.Text = FakeHealthServer.PairCode;
            Click(ButtonByTag(wiz, "wizard:pair"));
            await WaitFor(() => !wiz.IsVisible && App.Agent.Status?.PairingState == "Paired", 15);
            Check(!wiz.IsVisible && App.Agent.Status?.PairingState == "Paired" && App.Agent.Status.CentralComputerName == FakeHealthServer.ComputerName, "geçerli kodla eşleştirildi, pencere kendiliğinden kapandı");
            Check(!main.PairButton.IsVisible && !main.Waiting.IsVisible && main.WorkVisible, "eşleştirilince Cihazı Eşleştir düğmesi ve bekleme yazısı kayboldu");
            main.OpenWizard();
            await Settle();
            wiz = app.Windows.OfType<SetupWizardWindow>().Single();
            wiz.Go(2);
            await Settle();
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
            await WaitFor(() => App.Agent.Status is { Task: not null, Readers.Count: 2 }, 20);
            main.Render();

            // ---- Saha ekranı: görev merkezden, seçim yok
            Check(main.WorkVisible && !main.Waiting.IsVisible, "eşleştirilince saha ekranı açıldı");
            Check(main.Race.Text == FakeHealthServer.RaceName && main.Distances.Text == "42K / 15K" && main.Points.Text == "10K KONTROL NOKTASI" && main.Computer.Text == FakeHealthServer.ComputerName,
                $"yarış görevi: {main.Race.Text} · {main.Distances.Text} · {main.Points.Text} · {main.Computer.Text}");
            Check(main.Race.FontSize >= 30 && main.Points.FontSize >= 24, "yarış adı ve kontrol noktası büyük yazı");
            Check(!Visible<ComboBox>(main).Any() && !Visible<TextBox>(main).Any(), "Client'ta seçim / giriş kutusu yok");
            Check(main.Boxes["count:sent"].Text == "0" && main.Boxes["count:pending"].Text == "0" && main.Boxes["count:read"].Text == "0", "sayaçlar gerçek: okunan 0, aktarılan 0, bekleyen 0");
            Check(!AllText(main).Any(t => t.Contains("henüz geliştirilmedi", StringComparison.Ordinal)), "\"Merkeze aktarım henüz geliştirilmedi\" yazısı yok (Revizyon 92)");
            await WaitFor(() => main.Server.Text == "Merkezi sunucu: BAĞLI", 15);
            Check(main.Server.Text == "Merkezi sunucu: BAĞLI" && Equals(main.Server.Foreground, Theme.Brush("GreenBrush")), "merkezi sunucu durumu ayrı: " + main.Server.Text);
            var other = main.Views.Single(v => v.Name.Text == "Reader 02");
            Check(IsBrush(other, "ReaderBlackBrush") && !other.Sync.IsVisible, "bağlanamayan reader SİYAH, düğme yok");

            // ---- Bağlı, saat farklı → KIRMIZI + düğme
            var view = main.Views.Single(v => v.Name.Text == "Reader 01");
            await WaitFor(() => view.Sync.IsVisible, 20);
            Check(IsBrush(view, "ReaderRedBrush") && view.Sync.IsVisible && view.Sync.IsEnabled && view.Status.Text.StartsWith("ZAMAN EŞİT DEĞİL", StringComparison.Ordinal),
                "bağlı + saat farklı → KIRMIZI, \"" + view.Status.Text + "\" + etkin ZAMANI EŞİTLE");
            Check(Equals(view.ClockText.Foreground, Theme.Brush("ReaderRedBrush")) && view.ClockText.Text != "--:--:--" && view.NtpText.Text != "--:--:--", $"reader saati kırmızı {view.ClockText.Text}, NTP {view.NtpText.Text}");
            // Revizyon 99: iki saat aynı andan, onda bir saniyeyle; gerçek fark (≈ +7 sn) ayrı satırda.
            Check(view.ClockText.Text.Length == 10 && view.NtpText.Text.Length == 10 && view.Diff.Text.StartsWith("Fark (reader − NTP): +", StringComparison.Ordinal)
                  && view.Diff.Text.Contains(" sn", StringComparison.Ordinal),
                $"Revizyon 99: saatler {view.ClockText.Text} / {view.NtpText.Text}, {view.Diff.Text}");
            data.Send(Timing.Protocol.IpicoLineBuilder.BuildTagLine(0, "058003700001", 1, 1, new DateTime(2026, 11, 1, 9, 15, 30, 250)));
            await WaitFor(() => main.Boxes["count:read"].Text == "1", 10);
            Check(main.Boxes["count:read"].Text == "1" && main.Table.Items.Count == 1 && main.Table.Items[0] is ChipRowView { Chip: "058003700001", Time: "09:15:30.250", No: 1 }, "chip okuması kendiliğinden tabloya geldi (orijinal reader zamanı)");
            await WaitFor(() => main.Boxes["count:sent"].Text == "1", 20);
            Check(main.Boxes["count:sent"].Text == "1" && main.Boxes["count:pending"].Text == "0" && server.ReadsReceived == 1, $"Revizyon 92: okuma merkeze kendiliğinden aktarıldı (aktarılan {main.Boxes["count:sent"].Text}, sunucu {server.ReadsReceived})");
            Check(main.Table.Items[0] is ChipRowView { Transfer: "Aktarıldı" } row && Equals(row.TransferBrush, Theme.Brush("GreenBrush")), "tabloda aktarım durumu yeşil \"Aktarıldı\"");
            Check(main.LastTransfer.Text.StartsWith("Son başarılı aktarım: ", StringComparison.Ordinal) && !main.LastTransfer.Text.EndsWith("—", StringComparison.Ordinal), main.LastTransfer.Text);
            Snap(main, Path.Combine(outDir, "ana-ekran-kirmizi.png"));

            // ---- Revizyon 99: GEÇEN SPORCU merkezden (okunan chip sayısından bağımsız; Client hesaplamaz)
            Check(main.Boxes["count:passed"].Text == "—" && main.PassedNote.Text.Contains("bekleniyor", StringComparison.Ordinal), "GEÇEN SPORCU: merkez bildirmeden sayı yok (" + main.PassedNote.Text + ")");
            Check(Equals(main.Boxes["count:passed"].Foreground, Theme.Brush("InfoBrush")) && main.Boxes["count:passed"].FontSize >= main.Boxes["count:read"].FontSize, "GEÇEN SPORCU sayısı mavi ve büyük");
            server.Passed = 1;
            await WaitFor(() => main.Boxes["count:passed"].Text == "1", 20);
            Check(main.Boxes["count:passed"].Text == "1" && main.Boxes["count:read"].Text == "1" && !main.PassedNote.IsVisible, "28 okuma ≠ sporcu: okunan 1, GEÇEN SPORCU 1 (merkezden, güncel)");
            server.Passed = 2;
            await WaitFor(() => main.Boxes["count:passed"].Text == "2", 20);
            Check(main.Boxes["count:passed"].Text == "2", "ikinci sporcu geçince GEÇEN SPORCU 2");

            // ---- Revizyon 99: dört kutucuk farklı ekran boyutlarına sığar (Windows ölçeği %100 / %125 / %150 → DIP)
            await CheckLayoutsAsync(main);

            // ---- Yarış sürerken eşitleme kapalı: uyarı sürer, düğme GÖRÜNÜR ama PASİF ve nedeni yazılı (Revizyon 99)
            server.RaceState = "running";
            await WaitFor(() => !view.Sync.IsEnabled, 15);
            Check(view.Sync.IsVisible && !view.Sync.IsEnabled && IsBrush(view, "ReaderRedBrush") && view.SyncNote.Text.Contains("Yarış sürüyor", StringComparison.Ordinal),
                "yarış sürerken ZAMANI EŞİTLE pasif, neden: " + view.SyncNote.Text);
            server.RaceState = "active";
            await WaitFor(() => view.Sync.IsEnabled, 15);

            // ---- ZAMANI EŞİTLE → YEŞİL, uyarı ve düğme kalkar
            Click(view.Sync);
            await WaitFor(() => IsBrush(view, "ReaderGreenBrush"), 30);
            Check(IsBrush(view, "ReaderGreenBrush") && !view.Sync.IsVisible && view.Status.Text == "ZAMAN EŞİT" && main.LastSyncError is null, "ZAMANI EŞİTLE: YEŞİL, düğme kalktı (" + view.Status.Text + ") " + main.LastSyncError);
            Check(view.Diff.Text.Length > 0 && view.SyncNote.Text.Length == 0, "yeşilde fark satırı var, hata / neden satırı yok: " + view.Diff.Text);
            Check(!view.ForeignNote.IsVisible, "başka program görülmedi: uyarı satırı gizli");
            // Revizyon 106: Agent kartında "başka program bağlı" bilgisi turuncu ayrı satır; ışık rengi DEĞİŞMEZ (yalnızca bağlantı + saat kararı).
            var probe = new ReaderView("diag-r106", _ => Task.CompletedTask);
            var green = new Ybt.Agent.Core.Readers.ReaderCard("diag-r106", "Reader D", "127.0.0.1", "green", true, true, "Chip veri bağlantısı var", "ZAMAN EŞİT",
                DateTime.Now, DateTime.Now, 10, 40, DateTime.UtcNow, false, false, false, "", "Equal", ForeignControl: "BAŞKA PROGRAM BAĞLI OLABİLİR — test");
            probe.Update(green);
            Check(probe.ForeignNote.Visibility == System.Windows.Visibility.Visible && probe.ForeignNote.Text.StartsWith("BAŞKA PROGRAM", StringComparison.Ordinal) && IsBrush(probe, "ReaderGreenBrush")
                  && Equals(probe.ForeignNote.Foreground, Theme.Brush("AmberBrush")), "başka program uyarısı turuncu satırda, ışık YEŞİL kaldı");
            probe.Update(green with { ForeignControl = null });
            Check(probe.ForeignNote.Visibility != System.Windows.Visibility.Visible, "başka program uyarısı kalkınca satır gizlenir");
            Snap(main, Path.Combine(outDir, "ana-ekran-yesil.png"));
            control.Shift(TimeSpan.FromSeconds(4));
            await WaitFor(() => IsBrush(view, "ReaderRedBrush") && view.Sync.IsVisible, 20);
            Check(IsBrush(view, "ReaderRedBrush") && view.Sync.IsVisible, "saat yeniden bozulunca KIRMIZI + düğme");

            // ---- Merkez kapalı: reader bağlı kalır, kısa bilgi
            server.Dispose();
            server = null;
            await WaitFor(() => main.Notice.IsVisible, 60);
            Check(main.Notice.IsVisible && IsBrush(view, "ReaderRedBrush") && main.Race.Text == FakeHealthServer.RaceName, "merkez kesildi: reader bağlantısı ve görev korunuyor — " + main.Notice.Text);
            Check(main.Boxes["count:passed"].Text == "2" && main.PassedNote.IsVisible && main.PassedNote.Text.StartsWith("Güncel değil", StringComparison.Ordinal),
                "merkez kesildi: GEÇEN SPORCU son doğrulanmış değer (2) korunur, \"" + main.PassedNote.Text + "\"");

            // ---- Reader koptu → SİYAH
            data.Dispose();
            await WaitFor(() => IsBrush(view, "ReaderBlackBrush"), 15);
            Check(IsBrush(view, "ReaderBlackBrush") && !view.Sync.IsVisible && view.ClockText.Text == "--:--:--" && Equals(view.Status.Foreground, Theme.Brush("TextBrush")), "reader koptu → SİYAH, düğme yok, yazı okunur");
            Snap(main, Path.Combine(outDir, "ana-ekran-siyah.png"));

            // ---- Agent kapandı → Client eski rengi göstermez
            string idBefore = App.Agent.Status!.AgentId, urlBefore = App.Agent.Status.ServerUrl;
            await agent.DisposeAsync();
            agent = null;
            await App.Agent.RefreshAsync();
            await Settle();
            Check(App.Agent.Error is not null && main.Views.All(v => IsBrush(v, "ReaderBlackBrush")) && main.Notice.Text.Contains("ulaşılamıyor", StringComparison.Ordinal), "Agent durunca bütün reader'lar SİYAH: " + main.Notice.Text);
            Snap(main, Path.Combine(outDir, "agent-yok.png"));

            // ---- Agent yeniden başlatıldı → aynı kimlik, ayar korunur
            agent = new AgentRuntime(new AgentOptions { Root = root, PipeName = App.Options.PipeName, ConsoleMode = true, Readers = ReaderOptions(control.Port) });
            agent.Start();
            await App.Agent.RefreshAsync();
            Check(App.Agent.Status?.AgentId == idBefore && App.Agent.Status.ServerUrl == urlBefore && App.Agent.Status.SetupCompletedUtc is not null,
                "Agent yeniden başladı: aynı Agent ID, ayarlar korundu");
            var again = new ClientMainWindow();
            again.Show();
            await Settle();
            Check(App.Agent.Status?.PairingState == "Paired" && !again.PairButton.IsVisible && again.WorkVisible, "program yeniden açıldı: eşleştirme korundu, Cihazı Eşleştir yok");
            Check(again.Boxes["count:passed"].Text == "2" && again.PassedNote.Text.StartsWith("Güncel değil", StringComparison.Ordinal),
                "Agent ve Client yeniden açıldı: GEÇEN SPORCU son doğrulanmış değerle (güncel değil işaretli) korundu");
            again.Close();

            // ---- Revizyon 105: askıda kalan hizmet sorgusu / Agent isteği yenilemeyi kilitlemez, eski durum "bağlı" gösterilmez
            var never = new TaskCompletionSource<(Ybt.Agent.Core.Ipc.AgentStatus?, string?)>();
            using var hung = new ManualResetEventSlim();
            var stuck = new AgentConnection("YBT.Agent.diag.yok." + Guid.NewGuid().ToString("N"), "YBTAgentYok")
            {
                ServiceQueryTimeout = TimeSpan.FromSeconds(1),
                StatusTimeout = TimeSpan.FromSeconds(1),
                QueryOverride = () =>
                {
                    hung.Wait();   // askıda kalan Windows hizmet sorgusu (denetimden sonra bırakılır)
                    return new ServiceStatusInfo(ServiceRunState.Unknown, 0, 0, 0, null);
                },
                StatusOverride = () => never.Task,
            };
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await stuck.RefreshAsync();
            var first = stuck.LastRefreshUtc;
            Check(sw.Elapsed < TimeSpan.FromSeconds(5) && stuck.Error is { Length: > 0 } && stuck.Service.State == ServiceRunState.Unknown,
                $"askıda kalan hizmet sorgusu + Agent isteği: yenileme {sw.Elapsed.TotalSeconds:0.0} sn'de bitti, durum bilinmiyor ({stuck.Error})");
            await Task.Delay(50);
            await stuck.RefreshAsync();
            Check(stuck.LastRefreshUtc > first, "askıda kalan adımdan sonra sonraki yenileme ATLANMAZ (kilit bırakıldı)");
            hung.Set();
            never.TrySetResult((null, "tanılama sonu"));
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

    /// <summary>
    /// Revizyon 99: 1366x768, 1920x1080, 2560x1440 ve 3840x2160 ekranlarda Windows ölçeği %100 / %125 / %150 ile ekranı kaplayan pencere
    /// (görev çubuğu 48 piksel düşülür; boyut DIP). Dört kutu aynı satırda, eşit genişlikte, pencere içinde; başlık kesilmez; tablo görünür.
    /// </summary>
    private static async Task CheckLayoutsAsync(ClientMainWindow main)
    {
        var (w0, h0, state) = (main.Width, main.Height, main.WindowState);
        main.WindowState = WindowState.Normal;
        main.MinWidth = 0;
        main.MinHeight = 0;
        foreach (var (pw, ph) in new[] { (1366, 768), (1920, 1080), (2560, 1440), (3840, 2160) })
        foreach (var scale in new[] { 1.0, 1.25, 1.5 })
        {
            main.Width = pw / scale;
            main.Height = (ph - 48) / scale;
            main.UpdateLayout();
            main.Rescale();
            main.UpdateLayout();
            await Settle();
            var content = (FrameworkElement)main.Content;
            var boxes = new[] { "count:read", "count:sent", "count:pending", "count:passed" }.Select(t => main.CounterBorders[t]).ToList();
            var rects = boxes.Select(b => b.TransformToAncestor(content).TransformBounds(new Rect(0, 0, b.ActualWidth, b.ActualHeight))).ToList();
            bool oneRow = rects.All(x => Math.Abs(x.Top - rects[0].Top) < 1);
            bool inside = rects.All(x => x.Left >= -0.5 && x.Right <= content.ActualWidth + 0.5 && x.Bottom <= content.ActualHeight + 0.5);
            bool equal = rects.Max(x => x.Width) - rects.Min(x => x.Width) < 1;
            bool titles = boxes.All(b => Find<Viewbox>(b).All(v => v.ActualWidth <= b.ActualWidth && v.Child is FrameworkElement c && c.ActualWidth > 0));
            bool table = main.Table.ActualHeight >= 80;
            double numberHeight = main.Boxes["count:passed"].TransformToAncestor(content).TransformBounds(new Rect(0, 0, 1, main.Boxes["count:passed"].ActualHeight)).Height;
            Check(oneRow && inside && equal && titles && table && numberHeight >= 30,
                $"Revizyon 99: {pw}x{ph} %{scale * 100:0} ({main.Width:0}x{main.Height:0} DIP): dört kutu tek satır {oneRow}, pencere içinde {inside}, eşit {equal}, " +
                $"başlıklar sığıyor {titles}, tablo {main.Table.ActualHeight:0} DIP, sayı yüksekliği {numberHeight:0} DIP, ölçek {main.TopScale:0.00}");
        }
        (main.Width, main.Height) = (w0, h0);
        main.WindowState = state;
        main.UpdateLayout();
        await Settle();
    }

    private static Ybt.Agent.Core.Readers.AgentReaderOptions ReaderOptions(int controlPort) => new()
    {
        ControlPort = controlPort, TimeSource = new FakeNtp(), LocalAddresses = () => [], ClockCheckInterval = TimeSpan.FromSeconds(1), ReconnectBackoff = [TimeSpan.FromMilliseconds(300)],
    };

    private static bool IsBrush(ReaderView v, string key) => Equals(v.Light.Fill, Theme.Brush(key));

    private static IEnumerable<T> Visible<T>(DependencyObject root) where T : UIElement => Find<T>(root).Where(x => x.IsVisible);

    private static IEnumerable<string> ButtonTexts(DependencyObject root) =>
        Find<Button>(root).SelectMany(b => Texts(b).Append(b.Content as string ?? ""));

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
            dc.DrawRectangle(new VisualBrush(visual) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, width, height) }, null, new Rect(0, 0, width, height));
        }
        bmp.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(file);
        enc.Save(fs);
    }

    private sealed class FakeNtp : IReferenceTimeSource
    {
        public Task<ReferenceSample> QueryAsync(string server, TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult(new ReferenceSample(server, DateTime.UtcNow, TimeSpan.Zero, TimeSpan.FromMilliseconds(10), 1));
    }

    /// <summary>Sahte reader ham veri portu (127.0.0.1).</summary>
    private sealed class FakeDataPort : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly List<TcpClient> _clients = [];

        public FakeDataPort()
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        var c = await _listener.AcceptTcpClientAsync();
                        lock (_clients) _clients.Add(c);
                    }
                }
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
                {
                    // Kapatıldı.
                }
            });
        }

        public int Port { get; }

        public void Send(string line)
        {
            lock (_clients) foreach (var c in _clients) c.GetStream().Write(Encoding.ASCII.GetBytes(line + "\r\n"));
        }

        public void Dispose()
        {
            _listener.Stop();
            lock (_clients) foreach (var c in _clients) c.Dispose();
        }
    }

    /// <summary>Sahte IPICO 9999 kontrol portu (help / getdate / setdate; Türkiye saati + sapma). Gerçek cihaz değildir.</summary>
    private sealed class FakeControlPort : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly Lock _gate = new();
        private TimeSpan _offset = TimeSpan.FromHours(3) + TimeSpan.FromSeconds(7);

        public FakeControlPort()
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        var c = await _listener.AcceptTcpClientAsync();
                        _ = Task.Run(() => ServeAsync(c));
                    }
                }
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
                {
                    // Kapatıldı.
                }
            });
        }

        public int Port { get; }

        public void Shift(TimeSpan by)
        {
            lock (_gate) _offset += by;
        }

        private string Date()
        {
            DateTime t;
            lock (_gate) t = DateTime.UtcNow + _offset;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return "date." + t.ToString("ddd MMM d HH:mm:ss", inv) + " EET " + t.Year.ToString(inv);
        }

        private async Task ServeAsync(TcpClient c)
        {
            using (c)
            {
                try
                {
                    c.NoDelay = true;
                    using var reader = new StreamReader(c.GetStream(), Encoding.ASCII);
                    while (await reader.ReadLineAsync() is { } line)
                    {
                        line = line.Trim();
                        if (line.StartsWith("setdate.", StringComparison.Ordinal))
                        {
                            var t = DateTime.ParseExact(line[8..], "yyMMddHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
                            lock (_gate) _offset = t - DateTime.UtcNow;
                        }
                        string reply = line == "help" ? "Function   Command\r\nSet Date   setdate.yymmddHH:MM:SS\r\nGet Date   getdate" : Date();
                        await c.GetStream().WriteAsync(Encoding.ASCII.GetBytes(reply + "\r\n"));
                    }
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException)
                {
                    // İstemci bağlantıyı kapattı.
                }
            }
        }

        public void Dispose() => _listener.Stop();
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
        public const string ComputerName = "SPOR-COM1 (tanılama)";
        public const string RaceName = "TANILAMA MARATONU";
        public int DataPort { get; init; }
        public volatile string RaceState = "active";
        /// <summary>Revizyon 99: merkezin GEÇEN SPORCU sayımı (null = anlık görüntü yok, alan gönderilmez).</summary>
        public volatile object? Passed;
        private const string Key = "ybtd_tanilamaanahtari0000000000000000000000";
        private bool _used;
        public bool SawDeviceKey { get; private set; }
        public bool SawCodeOnHeartbeat { get; private set; }
        private int _reads;
        public int ReadsReceived => Volatile.Read(ref _reads);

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
                return ("200 OK", System.Text.Json.JsonSerializer.Serialize(new { computerUid = "d1a90000-0000-4000-8000-000000000070", computerName = ComputerName, computerEnabled = true, heartbeatSeconds = 10, inventoryRevision = 3, serverUtc = DateTime.UtcNow,
                    raceState = RaceState, task = new { raceUid = "tanilama-yarisi", raceName = RaceName, raceDate = "2026-11-01", distances = new[] { "42K", "15K" }, points = new[] { "10K KONTROL NOKTASI" } }, clockCheckSeconds = 30, clockToleranceMs = 500,
                    passedAthletes = Passed is int pn ? new { total = pn, items = new[] { new { distance = "42K", point = "10K KONTROL NOKTASI", role = "checkpoint", attempt = 1, count = pn } }, snapshotUtc = DateTime.UtcNow, revision = pn } : null }));
            if (line.Contains("/api/v1/device/reads", StringComparison.Ordinal))
            {
                // Revizyon 92: kalıcı kayıt onayı (tanılama — gerçek sunucu değil).
                var reads = System.Text.Json.Nodes.JsonNode.Parse(req[(req.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..])!["reads"]!.AsArray();
                var ids = reads.Select(r => r!["id"]!.GetValue<long>()).ToList();
                Interlocked.Add(ref _reads, ids.Count);
                return ("200 OK", System.Text.Json.JsonSerializer.Serialize(new { accepted = ids, stored = ids.Count, rejected = Array.Empty<object>() }));
            }
            if (line.Contains("/api/v1/device/readers", StringComparison.Ordinal))
                return ("200 OK", System.Text.Json.JsonSerializer.Serialize(new { computerUid = "d1a90000-0000-4000-8000-000000000070", computerName = ComputerName, inventoryRevision = 3,
                    readers = new[]
                    {
                        new { deviceUid = "r-70", name = "Reader 01", ip = "127.0.0.1", tcpPort = DataPort, connectionMethod = "TCP", description = "", connectionStateName = "" },
                        new { deviceUid = "r-71", name = "Reader 02", ip = "", tcpPort = 10000, connectionMethod = "TCP", description = "", connectionStateName = "" },
                    } }));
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
