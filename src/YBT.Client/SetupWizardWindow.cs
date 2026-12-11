using System.Windows;
using System.Windows.Controls;
using Timing.Desktop;
using Ybt.Agent.Core;
using static Ybt.Client.UiKit;

namespace Ybt.Client;

/// <summary>
/// Revizyon 62: YBT Client ilk kurulum sihirbazı — 1 Bilgisayar bilgileri (otomatik; Windows adı DEĞİŞTİRİLMEZ, sabit IP istenmez),
/// 2 Merkezi sunucu (adres + gerçek sağlık denetimi), 3 Güvenli cihaz eşleştirme (Revizyon 70: Web Admin'in tek kullanımlık kodu → Agent
/// sunucudan cihaza özel anahtar alır; ad / IP eşleşmesiyle yetkilendirme yok), 4 Kurulum özeti (gerçek, doğrulanmış durumlar).
/// Ayarlar Agent'a yazılır (yönetici izni); Client kendisi hiçbir dosyaya yazmaz.
/// </summary>
public sealed class SetupWizardWindow : Window
{
    private static readonly string[] StepNames = ["Bilgisayar bilgileri", "Merkezi sunucu", "Cihaz eşleştirme", "Kurulum özeti"];

    private readonly ContentControl _body = new();
    private readonly StackPanel _steps = new() { Margin = new Thickness(0, 0, 16, 0) };
    private readonly Button _back = Button("Geri", "wizard:back");
    private readonly Button _next = Button("İleri", "wizard:next", primary: true);
    private readonly TextBlock _gate = new() { Foreground = B("RedBrush"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Tag = "wizard:gate" };
    private readonly TextBox _url = new() { MinWidth = 420, Tag = "wizard:url" };
    private readonly CheckBox _http = new() { Content = "Yerel geliştirme ortamı (HTTP) — yalnızca yerel ağdaki sunucu", Tag = "wizard:http", Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _testResult = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Tag = "wizard:test-result" };
    private readonly TextBox _pairCode = new() { MinWidth = 220, MaxLength = 12, FontSize = 18, CharacterCasing = CharacterCasing.Upper, Tag = "wizard:pair-code" };
    private readonly TextBlock _pairResult = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Tag = "wizard:pair-result" };
    private ServerHealthResult? _lastTest;
    private int _step;

    public SetupWizardWindow()
    {
        Title = "YBT Client — İlk Kurulum";
        Width = 860;
        Height = 600;
        MinWidth = 760;
        MinHeight = 520;
        Background = B("BgBrush");
        Foreground = B("TextBrush");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var root = new DockPanel { Margin = new Thickness(18) };
        var bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var nav = new StackPanel { Orientation = Orientation.Horizontal };
        nav.Children.Add(_back);
        nav.Children.Add(_next);
        DockPanel.SetDock(nav, Dock.Right);
        bottom.Children.Add(nav);
        bottom.Children.Add(_gate);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        DockPanel.SetDock(_steps, Dock.Left);
        root.Children.Add(_steps);
        root.Children.Add(new Border
        {
            Background = B("PanelBrush"), BorderBrush = B("BorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(18), Child = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
        });
        Content = root;

        if (App.Agent.Status is { } st)
        {
            _url.Text = st.ServerUrl;
            _http.IsChecked = st.AllowDevelopmentHttp;
        }
        _back.Click += (_, _) => Go(_step - 1);
        _next.Click += async (_, _) => await NextAsync();
        Go(0);
        WindowFrame.Apply(this);
    }

    internal int Step => _step;
    internal TextBox UrlBox => _url;
    internal CheckBox HttpBox => _http;
    internal TextBlock TestResult => _testResult;
    internal TextBlock Gate => _gate;
    internal Button NextButton => _next;
    internal Button BackButton => _back;
    internal FrameworkElement Body => _body;
    internal TextBox PairCodeBox => _pairCode;
    internal TextBlock PairResult => _pairResult;

    /// <summary>Son eşleştirme hatası (tanılamada hata penceresi açılmaz).</summary>
    internal string? LastPairError { get; private set; }

    /// <summary>Revizyon 72: "Cihazı Eşleştir" — eşleştirme adımı; sunucu adresi henüz kaydedilmediyse önce sunucu adımı (adres olmadan eşleştirilemez).</summary>
    internal void GoToPairing()
    {
        bool server = App.Agent.Status is { ServerUrl.Length: > 0 };
        Go(server ? 2 : 1);
        if (server) Loaded += (_, _) => _pairCode.Focus();
        else _gate.Text = "Önce merkezi sunucu adresini girip İleri'ye basın.";
    }

    internal void Go(int step)
    {
        _step = Math.Clamp(step, 0, StepNames.Length - 1);
        _gate.Text = "";
        _steps.Children.Clear();
        for (int i = 0; i < StepNames.Length; i++)
        {
            _steps.Children.Add(new TextBlock
            {
                Text = $"{i + 1}. {StepNames[i]}", Margin = new Thickness(0, 4, 0, 4), FontWeight = i == _step ? FontWeights.Bold : FontWeights.Normal,
                Foreground = i == _step ? B("AccentBrush") : B("MutedBrush"),
            });
        }
        _back.IsEnabled = _step > 0;
        _next.Content = _step == StepNames.Length - 1 ? "Kurulumu Tamamla" : "İleri";
        _body.Content = _step switch
        {
            0 => ComputerStep(),
            1 => ServerStep(),
            2 => PairingStep(),
            _ => SummaryStep(),
        };
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontSize = 17, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 12) };

    private static TextBlock Note(string text) => new() { Text = text, Foreground = B("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };

    private UIElement ComputerStep()
    {
        var p = new StackPanel();
        p.Children.Add(Heading("Adım 1 — Bilgisayar bilgileri"));
        var rows = Rows();
        var s = App.Agent.Status;
        Set(AddRow(rows, "Windows bilgisayar adı", "wizard:pc"), s?.WindowsComputerName ?? Environment.MachineName);
        Set(AddRow(rows, "Ağ bağdaştırıcıları ve IP", "wizard:ip"),
            s is null ? "Bilinmiyor (Agent'a bağlanılamadı)" : s.Addresses.Count == 0 ? "Etkin ağ bağdaştırıcısı yok" : string.Join(Environment.NewLine, s.Addresses.Select(a => $"{a.Address}   ({a.Adapter})")),
            s is null ? "RedBrush" : "TextBrush");
        Set(AddRow(rows, "Agent ID", "wizard:agentid"), s?.AgentId is { Length: > 0 } id ? id : "Bilinmiyor", s?.AgentId is { Length: > 0 } ? "TextBrush" : "RedBrush");
        p.Children.Add(rows);
        p.Children.Add(Note("Bilgiler otomatik algılandı. YBT bilgisayarın Windows adını DEĞİŞTİRMEZ ve sabit IP istemez (IP adresi değişse de cihaz kimliği değişmez). " +
                            "Bilgisayar adını değiştirmek gerekiyorsa Windows Ayarları'ndan yapın."));
        if (s is null) p.Children.Add(Note("UYARI: " + (App.Agent.Error ?? Ybt.Agent.Core.Ipc.AgentPipeClient.NotRunning)));
        return p;
    }

    private UIElement ServerStep()
    {
        var p = new StackPanel();
        p.Children.Add(Heading("Adım 2 — Merkezi sunucu"));
        p.Children.Add(new TextBlock { Text = "Merkezi sunucu adresi", Foreground = B("MutedBrush"), Margin = new Thickness(0, 0, 0, 4) });
        Detach(_url);
        Detach(_http);
        Detach(_testResult);
        p.Children.Add(_url);
        p.Children.Add(_http);
        var test = Button("Bağlantıyı Sına", "wizard:test", glyph: "");
        test.Margin = new Thickness(0, 10, 0, 0);
        test.HorizontalAlignment = HorizontalAlignment.Left;
        test.Click += async (_, _) => await TestAsync(test);
        p.Children.Add(test);
        p.Children.Add(_testResult);
        p.Children.Add(Note("Örnek geliştirme adresi http://127.0.0.1:8088 YALNIZCA Docker sunucusunun çalıştığı bilgisayarda geçerlidir. Saha bilgisayarında " +
                            "sunucunun yerel ağ adresini girin (ör. http://<sunucu-bilgisayar>:8088; yerel ağ erişimi için docs\\SAHA_BILGISAYARI_KURULUMU.md). " +
                            "Üretimde https:// zorunludur. Sunucu adresi olmadan da devam edebilirsiniz; Agent yerel olarak çalışır."));
        return p;
    }

    internal async Task TestAsync(Button? button)
    {
        if (button is not null) button.IsEnabled = false;
        Set(_testResult, "Sınanıyor…", "MutedBrush");
        try
        {
            var r = await App.Agent.TestServerAsync(_url.Text, _http.IsChecked == true);
            if (!r.Ok)
            {
                _lastTest = null;
                Set(_testResult, r.Error ?? "Sınanamadı.", "RedBrush");
                return;
            }
            _lastTest = r.DataAs<ServerHealthResult>();
            Set(_testResult, _lastTest!.Message, ClientMainWindow.HealthBrush(_lastTest.State));
        }
        catch (Exception ex)
        {
            App.Log.Error("Sihirbaz: Bağlantıyı Sına", ex);
            Set(_testResult, "Sınanamadı: " + ex.Message, "RedBrush");
        }
        finally
        {
            if (button is not null) button.IsEnabled = true;
        }
    }

    private UIElement PairingStep()
    {
        var p = new StackPanel();
        p.Children.Add(Heading("Adım 3 — Güvenli cihaz eşleştirme"));
        var s = App.Agent.Status;
        var (state, brush) = ClientMainWindow.PairingText(s);
        var rows = Rows();
        Set(AddRow(rows, "Eşleştirme durumu", "wizard:pair-state"), state, brush);
        p.Children.Add(rows);
        p.Children.Add(new TextBlock
        {
            Text = "Web Admin → Bilgisayarlar → bu bilgisayarın satırında \"Eşleştir\" ile oluşturulan tek kullanımlık kodu girin (10 dakika geçerli).",
            Foreground = B("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 4),
        });
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        Detach(_pairCode);
        Detach(_pairResult);
        line.Children.Add(_pairCode);
        var pair = Button("Eşleştir", "wizard:pair", primary: true, glyph: "");
        pair.Margin = new Thickness(8, 0, 0, 0);
        pair.Click += async (_, _) => await PairAsync(pair);
        line.Children.Add(pair);
        p.Children.Add(line);
        p.Children.Add(_pairResult);
        if (s is { ServerUrl.Length: 0 }) p.Children.Add(Note("UYARI: Önce Adım 2'de merkezi sunucu adresini kaydedin."));
        p.Children.Add(Note("Kod yalnızca Web Admin'de seçilen bilgisayar kaydı için geçerlidir ve bir kez kullanılabilir. Başarılı eşleştirmede Agent cihaza özel " +
                            "bir anahtar alır ve bu bilgisayarda şifreli saklar (Windows DPAPI); yönetici parolası kullanılmaz / saklanmaz. Eşleştirme bilgisayar " +
                            "yeniden başlatılınca ve Client güncellenince korunur; IP adresi değişse de bozulmaz. Bu adım atlanırsa ana ekranda yalnızca " +
                            "\"Merkezi cihaz ataması bekleniyor\" görünür; bu pencere \"Cihazı Eşleştir\" düğmesiyle yeniden açılır."));
        return p;
    }

    internal async Task PairAsync(Button? button)
    {
        if (button is not null) button.IsEnabled = false;
        Set(_pairResult, "Eşleştiriliyor…", "MutedBrush");
        try
        {
            var o = await ClientCommands.PairAsync(_pairCode.Text);
            if (!o.Ok)
            {
                ShowPairError(o.Message);
                return;
            }
            // Revizyon 72: başarıda pencere kendiliğinden kapanır; ana ekran merkezi görevi gösterir.
            App.Log.Info(o.Message);
            _pairCode.Text = "";
            Close();
        }
        catch (Exception ex)
        {
            App.Log.Error("Sihirbaz: Eşleştir", ex);
            ShowPairError("Eşleştirilemedi: " + ex.Message);
        }
        finally
        {
            if (button is not null) button.IsEnabled = true;
        }
    }

    /// <summary>Revizyon 72: eşleştirme hatası ayrı pencerede (kod yeniden denenebilir).</summary>
    private void ShowPairError(string message)
    {
        App.Log.Warn("Cihaz eşleştirme: " + message);
        Set(_pairResult, "");
        LastPairError = message;
        if (App.Options.Diagnose is not null) return;
        MessageBox.Show(this, message, "Cihaz Eşleştirilemedi", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    /// <summary>Kalıcı denetimi (kod kutusu / sonuç) adım yeniden çizilmeden önce eski panelden ayırır (WPF tek mantıksal üst ister).</summary>
    private static void Detach(FrameworkElement element)
    {
        if (element.Parent is Panel panel) panel.Children.Remove(element);
    }

    private UIElement SummaryStep()
    {
        var p = new StackPanel();
        p.Children.Add(Heading("Adım 4 — Kurulum özeti"));
        var rows = Rows();
        var c = App.Agent;
        var s = c.Status;
        Set(AddRow(rows, "Agent servisi", "wizard:sum-service"), (s?.ConsoleMode == true ? "Konsol kipi (geliştirme / test)" : c.Service.Text) + (c.Error is null ? " · IPC bağlı" : " · " + c.Error),
            c.Error is null ? "GreenBrush" : "RedBrush");
        Set(AddRow(rows, "Merkezi sunucu adresi", "wizard:sum-server"), s is { ServerUrl.Length: > 0 } ? s.ServerUrl : "Girilmedi", s is { ServerUrl.Length: > 0 } ? "TextBrush" : "AmberBrush");
        var h = s?.LastHealth;
        Set(AddRow(rows, "Sunucu erişim testi", "wizard:sum-health"), ClientMainWindow.HealthText(h, s?.ServerUrl ?? ""), h is null ? "MutedBrush" : ClientMainWindow.HealthBrush(h.State));
        Set(AddRow(rows, "Yerel veri klasörü", "wizard:sum-data"), s is null ? "Bilinmiyor" : $"{s.DataFolder}  ({s.Store?.Message})", s?.Store is { Ready: true } ? "TextBrush" : "RedBrush");
        var (pairText, pairBrush) = ClientMainWindow.PairingText(s);
        Set(AddRow(rows, "Cihaz eşleştirme", "wizard:sum-pairing"), pairText, pairBrush);
        Set(AddRow(rows, "Agent ID", "wizard:sum-id"), s?.AgentId is { Length: > 0 } id ? id : "Bilinmiyor", s?.AgentId is { Length: > 0 } ? "TextBrush" : "RedBrush");
        p.Children.Add(rows);
        p.Children.Add(Note("Değerler Agent'tan şimdi okundu (doğrulanmış durum). \"Kurulumu Tamamla\" yalnızca sihirbazın tamamlandığını Agent'a kaydeder."));
        return p;
    }

    private async Task NextAsync()
    {
        _next.IsEnabled = false;
        try
        {
            if (_step == 1)
            {
                string url = _url.Text.Trim();
                bool http = _http.IsChecked == true;
                string saved = App.Agent.Status?.ServerUrl ?? "";
                // Geçersiz adres sessizce geçilmez (Normalized boş olunca kayıtlı boş adresle "aynı" sayılıyordu).
                if (url.Length > 0 && ServerAddressPolicy.Check(url, http) is { Valid: false } bad)
                {
                    _gate.Text = bad.Problem!;
                    return;
                }
                if (url.Length > 0 && !string.Equals(ServerAddressPolicy.Check(url, http).Normalized, saved, StringComparison.Ordinal))
                {
                    var o = await ClientCommands.SetServerAsync(url, http);
                    if (!o.Ok)
                    {
                        _gate.Text = o.Message;
                        return;
                    }
                }
                await App.Agent.RefreshAsync();
                if (url.Length > 0)
                {
                    // Kaydedilen adresle Agent gerçek sağlık denetimi yapar (özet adımı doğrulanmış sonucu gösterir).
                    await App.Agent.TestServerAsync(null, false);
                    await App.Agent.RefreshAsync();
                }
            }
            if (_step == StepNames.Length - 1)
            {
                var o = await ClientCommands.CompleteSetupAsync();
                if (!o.Ok)
                {
                    _gate.Text = o.Message;
                    return;
                }
                await App.Agent.RefreshAsync();
                Close();
                return;
            }
            if (_step == 2) await App.Agent.RefreshAsync();
            Go(_step + 1);
        }
        catch (Exception ex)
        {
            App.Log.Error("Sihirbaz: İleri", ex);
            _gate.Text = "İşlem yapılamadı: " + ex.Message;
        }
        finally
        {
            _next.IsEnabled = true;
        }
    }
}
