using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Timing.Desktop;
using Ybt.Agent.Core;
using Ybt.Agent.Core.Ipc;
using Ybt.Agent.Core.Service;
using static Ybt.Client.UiKit;

namespace Ybt.Client;

/// <summary>
/// Revizyon 62: YBT Client ana penceresi (koyu antrasit, turuncu simgeler, özel başlık). Üst menü: Ana Ekran, Reader'lar, Geçişler,
/// Log Kayıtları, Ayarlar. Bütün değerler Agent'tan (IPC) ve Windows'tan okunur; geliştirilmemiş alanlar "Henüz geliştirilmedi".
/// Pencere kapatılınca Client bildirim alanında kalır (App).
/// </summary>
public sealed class ClientMainWindow : Window
{
    private readonly ContentControl _page = new();
    private readonly TextBlock _footer = new() { Foreground = B("MutedBrush"), Margin = new Thickness(12, 6, 12, 6), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Dictionary<string, TextBlock> _v = [];
    private readonly Dictionary<string, Button> _nav = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private TextBlock? _homeResult;
    private StackPanel? _assigned;
    private Border? _agentBanner;
    private string _current = "home";

    public ClientMainWindow()
    {
        Title = "YBT Client";
        Width = 1120;
        Height = 780;
        MinWidth = 920;
        MinHeight = 600;
        Background = B("BgBrush");
        Foreground = B("TextBrush");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var toolbar = new DockPanel { Background = B("PanelBrush"), LastChildFill = false };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 4, 8, 4) };
        void Nav(string key, string text, string glyph)
        {
            var b = ToolButton(text, glyph, "nav:" + key);
            b.Click += (_, _) => Show(key);
            _nav[key] = b;
            buttons.Children.Add(b);
        }
        Nav("home", "Ana Ekran", "");
        Nav("readers", "Reader'lar", "");
        Nav("passes", "Geçişler", "");
        Nav("logs", "Log Kayıtları", "");
        Nav("settings", "Ayarlar", "");
        toolbar.Children.Add(buttons);
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        brand.Children.Add(new Image { Source = AppIcon.Frame(32), Width = 26, Height = 26, Margin = new Thickness(0, 0, 8, 0) });
        brand.Children.Add(new TextBlock { Text = "YBT Client", FontSize = 16, FontWeight = FontWeights.Bold, Foreground = B("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(brand, Dock.Right);
        toolbar.Children.Add(brand);

        var root = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);
        var foot = new Border { Background = B("PanelBrush"), BorderBrush = B("BorderBrush"), BorderThickness = new Thickness(0, 1, 0, 0), Child = _footer };
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(foot);
        root.Children.Add(_page);
        Content = root;

        App.Agent.Changed += Render;
        _timer.Tick += async (_, _) => await SafeRefreshAsync();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) _timer.Start();
            else _timer.Stop();
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            App.Agent.Changed -= Render;
        };
        Show("home");
        WindowFrame.Apply(this);
    }

    internal string CurrentPage => _current;
    internal IReadOnlyDictionary<string, TextBlock> Values => _v;
    internal IReadOnlyDictionary<string, Button> NavButtons => _nav;
    internal TextBlock? HomeResult => _homeResult;

    internal void Show(string key)
    {
        _current = key;
        _v.Clear();
        foreach (var (k, b) in _nav) b.Foreground = k == key ? B("AccentBrush") : B("TextBrush");
        _page.Content = key switch
        {
            "readers" => ReadersPage(),
            "passes" => PassesPage(),
            "logs" => LogsPage(),
            "settings" => SettingsPage(),
            _ => HomePage(),
        };
        Render();
    }

    private async Task SafeRefreshAsync()
    {
        try
        {
            await App.Agent.RefreshAsync();
        }
        catch (Exception ex)
        {
            App.Log.Error("Durum yenilenemedi", ex);
        }
    }

    // ------------------------------------------------------------------ Ana Ekran

    private UIElement HomePage()
    {
        var page = new StackPanel { Margin = new Thickness(16, 14, 4, 8) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        var test = Button("Bağlantıyı Sına", "client:test", primary: true, glyph: "");
        var refresh = Button("Durumu Yenile", "client:refresh", glyph: "");
        test.Click += async (_, _) => await TestConnectionAsync(test);
        refresh.Click += async (_, _) =>
        {
            refresh.IsEnabled = false;
            try
            {
                await App.Agent.RefreshAsync();
                Set(_homeResult!, App.Agent.Error is null ? $"Durum Agent'tan alındı ({DateTime.Now:HH:mm:ss})." : App.Agent.Error, App.Agent.Error is null ? "GreenBrush" : "RedBrush");
            }
            catch (Exception ex)
            {
                App.Log.Error("Durumu Yenile", ex);
                Set(_homeResult!, "Durum yenilenemedi: " + ex.Message, "RedBrush");
            }
            finally
            {
                refresh.IsEnabled = true;
            }
        };
        var pair = Button("Cihazı Eşleştir", "client:pair", glyph: "");
        pair.Click += (_, _) => ShowPairDialog();
        actions.Children.Add(test);
        actions.Children.Add(refresh);
        actions.Children.Add(pair);
        _homeResult = new TextBlock { Foreground = B("MutedBrush"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 640, Tag = "client:result" };
        actions.Children.Add(_homeResult);
        page.Children.Add(actions);

        _agentBanner = Banner("", "RedBrush", "client:agent-banner");
        _agentBanner.Visibility = Visibility.Collapsed;
        page.Children.Add(_agentBanner);

        var top = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
        var pc = Rows();
        _v["pc:windows"] = AddRow(pc, "Windows bilgisayar adı", "pc:windows");
        _v["pc:central"] = AddRow(pc, "Merkezi bilgisayar adı", "pc:central");
        _v["pc:agentid"] = AddRow(pc, "Agent ID", "pc:agentid");
        _v["pc:ip"] = AddRow(pc, "Yerel IP adresleri", "pc:ip");
        _v["pc:server"] = AddRow(pc, "Merkezi sunucu adresi", "pc:server");
        _v["pc:health"] = AddRow(pc, "Sunucu erişim durumu", "pc:health");
        _v["pc:pairing"] = AddRow(pc, "Cihaz eşleştirme durumu", "pc:pairing");
        _v["pc:heartbeat"] = AddRow(pc, "Merkezi bağlantı (heartbeat)", "pc:heartbeat");
        _v["pc:service"] = AddRow(pc, "Agent servis durumu", "pc:service");
        _v["pc:version"] = AddRow(pc, "Uygulama sürümü", "pc:version");
        _v["pc:uptime"] = AddRow(pc, "Bilgisayarın çalışma süresi", "pc:uptime");
        _v["pc:clock"] = AddRow(pc, "Bilgisayar saati", "pc:clock");
        _v["pc:timesync"] = AddRow(pc, "Zaman senkronizasyonu", "pc:timesync");
        var pcPanel = Panel("BİLGİSAYAR DURUMU", pc, "");
        top.Children.Add(pcPanel);

        var tr = Rows();
        _v["tr:total"] = AddRow(tr, "Toplam ham chip okuması", "tr:total");
        _v["tr:acked"] = AddRow(tr, "Sunucu tarafından onaylanan", "tr:acked");
        _v["tr:pending"] = AddRow(tr, "Bekleyen veri", "tr:pending");
        _v["tr:last"] = AddRow(tr, "Son başarılı aktarım", "tr:last");
        _v["tr:store"] = AddRow(tr, "Yerel depolama durumu", "tr:store");
        var trPanel = Panel("VERİ AKTARIMI", tr, "");
        Grid.SetColumn(trPanel, 1);
        top.Children.Add(trPanel);
        page.Children.Add(top);

        _assigned = new StackPanel { Tag = "home:assigned" };
        page.Children.Add(Panel("MERKEZDEN ATANAN READER'LAR", _assigned, ""));
        page.Children.Add(Panel("READER'LAR", ReaderTable("home:readers"), ""));
        page.Children.Add(Panel("SON CHIP OKUMALARI", NotDevelopedTable("home:chips", "ham chip toplama sonraki revizyonda; sahte kayıt gösterilmez.",
            "SIRA", "CHIP NUMARASI", "OKUMA TARİHİ VE SAATİ", "READER", "AKTARIM DURUMU"), ""));
        return new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static Grid ReaderTable(string tag) => NotDevelopedTable(tag, "reader TCP bağlantıları sonraki revizyonda; sahte bağlantı / sayı gösterilmez.",
        "READER ADI", "IP ADRESİ", "PORT", "BAĞLANTI DURUMU", "READER SAATİ", "ATANMIŞ YARIŞ NOKTASI", "HAM OKUMA", "SON OKUMA");

    private async Task TestConnectionAsync(Button button)
    {
        button.IsEnabled = false;
        Set(_homeResult!, "Merkezi sunucu sınanıyor…", "MutedBrush");
        try
        {
            var r = await App.Agent.TestServerAsync(null, false);
            if (!r.Ok)
            {
                Set(_homeResult!, r.Error ?? "Sınanamadı.", "RedBrush");
                return;
            }
            var h = r.DataAs<ServerHealthResult>()!;
            Set(_homeResult!, h.Message, HealthBrush(h.State));
            await App.Agent.RefreshAsync();
        }
        catch (Exception ex)
        {
            App.Log.Error("Bağlantıyı Sına", ex);
            Set(_homeResult!, "Sınanamadı: " + ex.Message, "RedBrush");
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    // ------------------------------------------------------------------ Revizyon 70: eşleştirme / heartbeat / atanmış reader'lar

    /// <summary>Eşleştirme durumu metni (Agent'ın gerçek durumundan; eşleştirilmemişte HER ZAMAN "Eşleştirilmedi" ile başlar).</summary>
    internal static (string Text, string Brush) PairingText(AgentStatus? s)
    {
        if (s is null) return ("Bilinmiyor (Agent'a bağlanılamadı)", "MutedBrush");
        return s.PairingState switch
        {
            "Paired" => ($"Eşleştirildi — merkezi bilgisayar \"{s.CentralComputerName}\" ({s.PairedUtc?.ToLocalTime():dd.MM.yyyy HH:mm})", "GreenBrush"),
            "Revoked" => ("Eşleştirilmedi — eşleştirme merkezi sunucuda kaldırıldı; yeni kodla yeniden eşleştirin", "RedBrush"),
            "ServerChanged" => ("Eşleştirilmedi — " + (s.PairingMessage ?? "eşleştirme başka sunucu adresi için"), "AmberBrush"),
            "KeyMissing" => ("Eşleştirilmedi — " + (s.PairingMessage ?? "cihaz anahtarı okunamıyor"), "RedBrush"),
            _ => ("Eşleştirilmedi" + (s.PairingMessage is { } m ? " — " + m : " — Web Admin'den kod alıp \"Cihazı Eşleştir\""), "AmberBrush"),
        };
    }

    /// <summary>Heartbeat durumu: yeşil yalnızca son başarılı heartbeat 30 sn içindeyse (sunucuyla aynı kural).</summary>
    internal static (string Text, string Brush) HeartbeatText(AgentStatus? s)
    {
        if (s is null || s.PairingState != "Paired") return ("—  (eşleştirilmeden heartbeat gönderilmez)", "MutedBrush");
        var h = s.Heartbeat;
        if (h is null || h.LastAttemptUtc is null) return ("Henüz gönderilmedi", "MutedBrush");
        string last = h.LastOkUtc is { } ok ? $"son başarılı {ok.ToLocalTime():HH:mm:ss}" : "hiç başarılı olmadı";
        return h.Online
            ? ($"Çevrimiçi — {last} · her {h.IntervalSeconds} sn", "GreenBrush")
            : ($"Çevrimdışı — {last} · {h.Message}", "RedBrush");
    }

    private void RenderAssigned(AgentStatus? s)
    {
        if (_assigned is null) return;
        _assigned.Children.Clear();
        if (s is null || s.PairingState != "Paired")
        {
            _assigned.Children.Add(new TextBlock { Text = "Bilgisayar eşleştirilmediği için merkezden reader listesi alınmadı.", Foreground = B("MutedBrush"), Tag = "home:assigned:note" });
            return;
        }
        if (s.AssignedReaders is null)
        {
            _assigned.Children.Add(new TextBlock { Text = "Liste henüz merkezi sunucudan alınmadı.", Foreground = B("MutedBrush"), Tag = "home:assigned:note" });
            return;
        }
        if (s.AssignedReaders.Count == 0)
        {
            _assigned.Children.Add(new TextBlock { Text = "Bu bilgisayara Web Admin'de atanmış reader yok.", Foreground = B("MutedBrush"), Tag = "home:assigned:note" });
            return;
        }
        var grid = Rows();
        foreach (var r in s.AssignedReaders)
        {
            string address = r.Ip.Length == 0 ? "IP girilmedi" : r.TcpPort is { } port ? $"{r.Ip}:{port}" : r.Ip;
            Set(AddRow(grid, r.Name, "home:assigned:" + r.DeviceUid), $"{address} · {r.ConnectionMethod} · {r.ConnectionStateName}", "AmberBrush");
        }
        _assigned.Children.Add(grid);
        _assigned.Children.Add(new TextBlock
        {
            Text = $"Reader ekleme / atama Web Admin'de yapılır. Fiziksel bağlantı henüz doğrulanmıyor; reader'lar bağlı GÖSTERİLMEZ. Liste: {s.AssignedReadersUtc?.ToLocalTime():HH:mm:ss}.",
            Foreground = B("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Tag = "home:assigned:note",
        });
    }

    private void ShowPairDialog()
    {
        var box = new TextBox { MinWidth = 220, MaxLength = 12, FontSize = 18, CharacterCasing = CharacterCasing.Upper, Tag = "pair:code" };
        var result = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), MaxWidth = 460, Tag = "pair:result" };
        var ok = Button("Eşleştir", "pair:ok", primary: true, glyph: "");
        var close = Button("Kapat", "pair:close");
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock
        {
            Text = "Web Admin → Bilgisayarlar → bu bilgisayarın satırında \"Eşleştir\" ile oluşturulan tek kullanımlık kodu girin (10 dakika geçerli). " +
                   "Önceki eşleştirme varsa yerini alır.",
            TextWrapping = TextWrapping.Wrap, MaxWidth = 460, Margin = new Thickness(0, 0, 0, 10),
        });
        panel.Children.Add(box);
        panel.Children.Add(result);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(close);
        panel.Children.Add(buttons);
        var dialog = new PairDialog { Owner = this, Content = panel };
        close.Click += (_, _) => dialog.Close();
        ok.Click += async (_, _) =>
        {
            ok.IsEnabled = false;
            Set(result, "Eşleştiriliyor…", "MutedBrush");
            try
            {
                var o = await ClientCommands.PairAsync(box.Text);
                Set(result, o.Message, o.Ok ? "GreenBrush" : "RedBrush");
                if (o.Ok) box.Text = "";
            }
            catch (Exception ex)
            {
                App.Log.Error("Cihazı Eşleştir", ex);
                Set(result, "Eşleştirilemedi: " + ex.Message, "RedBrush");
            }
            finally
            {
                ok.IsEnabled = true;
            }
        };
        box.Focus();
        dialog.ShowDialog();
    }

    internal static string HealthBrush(ServerHealthState s) => s switch
    {
        ServerHealthState.Ready => "GreenBrush",
        ServerHealthState.NotReady => "AmberBrush",
        ServerHealthState.NotConfigured => "MutedBrush",
        _ => "RedBrush",
    };

    internal static string HealthText(ServerHealthResult? h, string serverUrl)
    {
        if (serverUrl.Length == 0) return "Sunucu adresi girilmedi";
        if (h is null) return "Henüz denenmedi (Bağlantıyı Sına)";
        string when = h.CheckedUtc.ToLocalTime().ToString("HH:mm:ss");
        return h.State switch
        {
            ServerHealthState.Ready => $"Erişilebilir — sunucu hazır ({when})",
            ServerHealthState.NotReady => $"Yanıt veriyor ama hazır değil ({when}): {h.Message}",
            ServerHealthState.Unreachable => $"Erişilemiyor ({when}): {h.Message}",
            ServerHealthState.InvalidAddress => "Geçersiz adres: " + h.Message,
            ServerHealthState.NotYbtServer => $"YBT sunucusu değil ({when}): {h.Message}",
            _ => h.Message,
        };
    }

    internal void Render()
    {
        var c = App.Agent;
        var s = c.Status;
        bool live = c.Error is null && s is not null;
        string svc = c.Service.Text;
        _footer.Text = (live ? $"Agent bağlı · son yenileme {c.LastRefreshUtc?.ToLocalTime():HH:mm:ss}" : "Agent'a bağlanılamadı") +
                       $" · Windows servisi ({c.ServiceName}): {svc} · Client v{AgentVersion.Text}";
        if (_agentBanner is not null)
        {
            _agentBanner.Visibility = live ? Visibility.Collapsed : Visibility.Visible;
            if (!live)
            {
                ((TextBlock)_agentBanner.Child).Text = (c.Error ?? "Agent durumu henüz alınmadı.") +
                    (s is null ? " Bilgiler gösterilemiyor." : $" Aşağıdaki bilgiler {c.Status?.MachineTimeUtc.ToLocalTime():HH:mm:ss} tarihli SON ALINAN durumdur, güncel değildir.");
            }
        }
        if (_v.Count == 0 || !_v.ContainsKey("pc:windows")) return;

        if (s is null)
        {
            foreach (var key in _v.Keys.Where(k => k.StartsWith("pc:", StringComparison.Ordinal))) Set(_v[key], "Bilinmiyor (Agent'a bağlanılamadı)", "MutedBrush");
            Set(_v["pc:windows"], Environment.MachineName + "  (Client'ın okuduğu ad)");
            Set(_v["pc:service"], svc, ServiceBrush(c.Service.State));
            Set(_v["pc:version"], $"Client v{AgentVersion.Text} · Agent: bilinmiyor");
        }
        else
        {
            Set(_v["pc:windows"], s.WindowsComputerName);
            Set(_v["pc:central"], s.CentralComputerName ?? "Eşleştirilmedi (Web Admin kodu ile \"Cihazı Eşleştir\")", s.CentralComputerName is null ? "AmberBrush" : "TextBrush");
            string idText = s.AgentId.Length == 0 ? "YOK — " + s.IdentityMessage : s.AgentId;
            Set(_v["pc:agentid"], s.IdentityState == "CloneSuspected" ? idText + "  ⚠ " + s.IdentityMessage : idText,
                s.AgentId.Length == 0 || s.IdentityState == "CloneSuspected" ? "RedBrush" : "TextBrush");
            Set(_v["pc:ip"], s.Addresses.Count == 0 ? "Etkin ağ bağdaştırıcısı yok" : string.Join(Environment.NewLine, s.Addresses.Select(a => $"{a.Address}   ({a.Adapter})")));
            Set(_v["pc:server"], s.ServerUrl.Length == 0 ? "Girilmedi (Ayarlar → Merkezi sunucu)" : s.ServerUrl + (s.AllowDevelopmentHttp ? "   (yerel geliştirme, HTTP)" : ""),
                s.ServerUrl.Length == 0 ? "AmberBrush" : "TextBrush");
            Set(_v["pc:health"], HealthText(s.LastHealth, s.ServerUrl), s.LastHealth is null ? "MutedBrush" : HealthBrush(s.LastHealth.State));
            var (pairText, pairBrush) = PairingText(s);
            Set(_v["pc:pairing"], pairText, pairBrush);
            var (hbText, hbBrush) = HeartbeatText(s);
            Set(_v["pc:heartbeat"], hbText, hbBrush);
            Set(_v["pc:service"], (s.ConsoleMode ? "Konsol kipinde çalışıyor (geliştirme / test)" : svc) + (live ? " · IPC bağlı" : " · IPC bağlantısı yok"),
                live ? "GreenBrush" : "RedBrush");
            Set(_v["pc:version"], $"Client v{AgentVersion.Text} · Agent v{s.AgentVersion}" + (s.AgentVersion != AgentVersion.Text ? "  (sürümler farklı)" : ""),
                s.AgentVersion != AgentVersion.Text ? "AmberBrush" : "TextBrush");
            Set(_v["pc:uptime"], Duration(TimeSpan.FromSeconds(s.MachineUptimeSeconds)) + $" · Agent {Duration(DateTime.UtcNow - s.AgentStartedUtc)} önce başladı");
            Set(_v["pc:clock"], $"{s.MachineTimeUtc.ToLocalTime():dd.MM.yyyy HH:mm:ss}  ({s.TimeZone})");
            Set(_v["pc:timesync"], $"Windows Saat servisi: {s.TimeServiceState} · saat doğruluğu henüz denetlenmiyor", "AmberBrush");
        }

        RenderAssigned(s);

        Set(_v["tr:total"], NotDeveloped, "AmberBrush");
        Set(_v["tr:acked"], NotDeveloped, "AmberBrush");
        Set(_v["tr:pending"], NotDeveloped, "AmberBrush");
        Set(_v["tr:last"], NotDeveloped, "AmberBrush");
        var st = s?.Store;
        Set(_v["tr:store"], st is null ? "Bilinmiyor" :
            $"{st.Message}{Environment.NewLine}{st.Path} · {Bytes(st.FileBytes)}" + (st.FreeDiskBytes is { } free ? $" · boş disk {Bytes(free)}" : ""),
            st is { Ready: true } ? "TextBrush" : "RedBrush");
    }

    private static string ServiceBrush(ServiceRunState s) => s switch
    {
        ServiceRunState.Running => "GreenBrush",
        ServiceRunState.StartPending or ServiceRunState.StopPending => "AmberBrush",
        _ => "RedBrush",
    };

    // ------------------------------------------------------------------ diğer sayfalar

    private UIElement ReadersPage()
    {
        var page = new StackPanel { Margin = new Thickness(16, 14, 4, 8) };
        page.Children.Add(Banner("Reader'lar: " + NotDeveloped + ". IPICO reader TCP bağlantıları, reader saati ve ham okuma sayaçları sonraki revizyonlarda Agent tarafından yönetilecek. " +
                                 "Bu ekranda sahte reader, bağlantı ya da sayı gösterilmez.", "AmberBrush", "readers:banner"));
        page.Children.Add(Panel("READER'LAR", ReaderTable("readers:table"), ""));
        return new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private UIElement PassesPage()
    {
        var page = new StackPanel { Margin = new Thickness(16, 14, 4, 8) };
        page.Children.Add(Banner("Geçişler: " + NotDeveloped + ". Ham chip toplama ve merkezi sunucuya aktarım sonraki revizyonlarda. Sahte chip kaydı gösterilmez.", "AmberBrush", "passes:banner"));
        page.Children.Add(Panel("SON CHIP OKUMALARI", NotDevelopedTable("passes:table", "ham chip toplama sonraki revizyonda.",
            "SIRA", "CHIP NUMARASI", "OKUMA TARİHİ VE SAATİ", "READER", "AKTARIM DURUMU"), ""));
        return new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private UIElement LogsPage()
    {
        var page = new DockPanel { Margin = new Thickness(16, 14, 16, 8) };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var reload = Button("Yenile", "logs:reload", glyph: "");
        var info = new TextBlock { Foreground = B("MutedBrush"), VerticalAlignment = VerticalAlignment.Center, Text = "YBT Agent günlüğü (son 300 satır, Agent'tan IPC ile). Client günlüğü: " + App.Log.Folder };
        bar.Children.Add(reload);
        bar.Children.Add(info);
        DockPanel.SetDock(bar, Dock.Top);
        page.Children.Add(bar);
        var box = new TextBox
        {
            IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 12, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.NoWrap, Tag = "logs:text",
        };
        page.Children.Add(box);
        async Task LoadAsync()
        {
            try
            {
                var lines = await App.Agent.LogsAsync(300);
                box.Text = lines is null ? "Agent günlüğü alınamadı: " + (App.Agent.Error ?? Ybt.Agent.Core.Ipc.AgentPipeClient.NotRunning) : string.Join(Environment.NewLine, lines);
                box.ScrollToEnd();
            }
            catch (Exception ex)
            {
                App.Log.Error("Günlük okunamadı", ex);
                box.Text = "Günlük okunamadı: " + ex.Message;
            }
        }
        reload.Click += async (_, _) => await LoadAsync();
        _ = LoadAsync();
        return page;
    }

    private UIElement SettingsPage() => new ClientSettingsView(this);

    internal void OpenWizard()
    {
        var w = new SetupWizardWindow { Owner = IsVisible ? this : null };
        w.Closed += (_, _) => _ = SafeRefreshAsync();
        w.Show();
    }
}

/// <summary>Revizyon 70: "Cihazı Eşleştir" penceresi.</summary>
internal sealed class PairDialog : Window
{
    public PairDialog()
    {
        Title = "YBT Client — Cihazı Eşleştir";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = UiKit.B("BgBrush");
        Foreground = UiKit.B("TextBrush");
        WindowFrame.Apply(this);
    }
}
