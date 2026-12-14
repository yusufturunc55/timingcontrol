using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Timing.App;

namespace Timing.Desktop;

/// <summary>Revizyon 91: Web Servisleri tablosunun satırı (sunucudaki bir yarış).</summary>
public sealed class WebRaceGridRow
{
    public required WebRaceRow Race { get; init; }
    public long? WebId => Race.WebId;
    public long WebIdSort => Race.WebId ?? long.MaxValue;
    public string WebIdText => Race.WebId?.ToString(CultureInfo.InvariantCulture) ?? "—";
    public string Name => Race.Name;
    public string Date => Race.Date;
    public string Distances => Race.Distances.Count == 0 ? "—" : string.Join(", ", Race.Distances);
    public string Athletes => Count(Race.Athletes);
    public string Started => Count(Race.Started);
    public string Finished => Count(Race.Finished);
    public string State => Race.StateName.Length > 0 ? Race.StateName : Race.State;
    public string Publication => Race.WebId is null ? "Sonuç gönderilmedi" : Race.PublicationName;
    public Brush PublicationBrush => Theme.Brush(Race.Publication switch { "final" => "GreenBrush", "provisional" => "AmberBrush", _ => "MutedBrush" });
    public string Link { get; init; } = "";
    public string LinkState { get; set; } = "—";
    public Brush LinkBrush { get; set; } = Theme.Brush("MutedBrush");
    public string LinkTip { get; set; } = "";
    public string Updated => Race.ResultsUtc is DateTime r ? r.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.CurrentCulture)
        : Race.UpdatedUtc is DateTime u ? u.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.CurrentCulture) : "—";
    private static string Count(int? n) => n?.ToString(CultureInfo.CurrentCulture) ?? "—";
}

/// <summary>
/// Revizyon 91: Web Servisleri — merkezi sunucudaki BÜTÜN yarışlar, sayısal web ID'leri, sporcu / start / finish sayıları, yarış ve yayın durumu, herkese
/// açık bağlantının GERÇEK erişilebilirliği (denetlenmeyen ya da yapılandırılmamış adres çalışıyor gösterilmez). Yayından kaldırma kayıt SİLMEZ.
/// Sonuç gönderimi saha görevlerini değiştirmez. Kimlik Revizyon 87 yönetim eşleştirmesi (manuel API anahtarı yok).
/// </summary>
public sealed class WebServicesWindow : OpsWindow
{
    private readonly ObservableCollection<WebRaceGridRow> _rows = [];
    private readonly DataGrid _grid = NewGrid();
    private readonly TextBox _search = new() { Width = 300, Tag = "web:search", VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _result = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Tag = "web:result" };
    private readonly List<Button> _rowButtons = [];
    private readonly Button _sendOpen;
    private bool _busy;
    private int _listGeneration;

    /// <summary>Tanılama: verilirse onay penceresi açılmaz, bu yanıtlar.</summary>
    internal static Func<string, bool>? ConfirmOverride { get; set; }

    /// <summary>Tanılama: verilirse panoya yazmaz, bu çağrılır.</summary>
    internal static Action<string>? ClipboardOverride { get; set; }

    /// <summary>Tanılama: verilirse QR kaydetme penceresi açılmaz, bu yola yazılır.</summary>
    internal static string? QrSavePathOverride { get; set; }

    public WebServicesWindow(MainWindow main) : base(main, L("Web Servisleri", "Web Services"), 1240, 680, TimeSpan.FromSeconds(5))
    {
        MinWidth = 820;
        MinHeight = 420;
        var refresh = ToolbarButton("", L("Listeyi Yenile", "Refresh"), () => _ = RefreshAsync());
        refresh.Tag = "web:refresh";
        _sendOpen = ToolbarButton("", L("Açık Yarışın Sonuçlarını Gönder", "Send open race results"), () => _ = SendOpenAsync(), primary: true);
        _sendOpen.Tag = "web:send-open";

        var row1 = new WrapPanel();
        row1.Children.Add(refresh);
        row1.Children.Add(_sendOpen);
        var row2 = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        row2.Children.Add(RowButton("", L("Web Sayfasını Aç", "Open web page"), "web:open", OpenSelected));
        row2.Children.Add(RowButton("", L("Bağlantıyı Kopyala", "Copy link"), "web:copy", () => CopySelected()));
        row2.Children.Add(RowButton("", L("QR Kod Oluştur", "Create QR code"), "web:qr", () => QrSelected()));
        row2.Children.Add(RowButton("", L("Sonuçları Güncelle", "Update results"), "web:update", () => _ = UpdateSelectedAsync()));
        row2.Children.Add(RowButton("", L("Yayına Al", "Publish"), "web:publish", () => _ = SetPublicationAsync("provisional")));
        row2.Children.Add(RowButton("", L("Yayından Kaldır", "Unpublish"), "web:hide", () => _ = SetPublicationAsync("hidden")));
        row2.Children.Add(RowButton("", L("Geçici Sonuç Olarak Yayınla", "Publish as provisional"), "web:provisional", () => _ = SetPublicationAsync("provisional")));
        row2.Children.Add(RowButton("", L("Kesin Sonuç Olarak Yayınla", "Publish as final"), "web:final", () => _ = SetPublicationAsync("final")));
        row2.Children.Add(RowButton("", L("Yarış Bilgilerini Görüntüle", "Race details"), "web:info", ShowInfoSelected));
        var top = new StackPanel();
        top.Children.Add(row1);
        top.Children.Add(row2);
        top.Children.Add(_result);

        _grid.Columns.Add(Sorted(TextColumn(L("YARIŞ ID", "RACE ID"), nameof(WebRaceGridRow.WebIdText), 80, mono: true), nameof(WebRaceGridRow.WebIdSort)));
        _grid.Columns.Add(TextColumn(L("YARIŞ ADI", "RACE NAME"), nameof(WebRaceGridRow.Name), 210));
        _grid.Columns.Add(TextColumn(L("TARİH", "DATE"), nameof(WebRaceGridRow.Date), 90));
        _grid.Columns.Add(TextColumn(L("MESAFELER", "DISTANCES"), nameof(WebRaceGridRow.Distances), 140));
        _grid.Columns.Add(TextColumn(L("SPORCU", "ATHLETES"), nameof(WebRaceGridRow.Athletes), 70));
        _grid.Columns.Add(TextColumn(L("START ALAN", "STARTED"), nameof(WebRaceGridRow.Started), 96));
        _grid.Columns.Add(TextColumn(L("FINISH", "FINISHED"), nameof(WebRaceGridRow.Finished), 70));
        _grid.Columns.Add(TextColumn(L("YARIŞ DURUMU", "RACE STATE"), nameof(WebRaceGridRow.State), 110));
        _grid.Columns.Add(StatusColumn(L("YAYIN DURUMU", "PUBLICATION"), nameof(WebRaceGridRow.Publication), nameof(WebRaceGridRow.PublicationBrush), nameof(WebRaceGridRow.Publication), 130));
        _grid.Columns.Add(StatusColumn(L("WEB BAĞLANTISI", "WEB LINK"), nameof(WebRaceGridRow.LinkState), nameof(WebRaceGridRow.LinkBrush), nameof(WebRaceGridRow.LinkTip), 150));
        _grid.Columns.Add(TextColumn(L("SON GÜNCELLEME", "LAST UPDATE"), nameof(WebRaceGridRow.Updated), double.NaN));
        GridLook.Apply(_grid);
        _grid.ItemsSource = _rows;
        _grid.SelectionChanged += (_, _) => UpdateButtons();
        _grid.MouseDoubleClick += (_, e) =>
        {
            if (UiTree.FindAncestor<DataGridRow>(e.OriginalSource) is not null) OpenSelected();
        };

        var searchRow = new DockPanel { Margin = new Thickness(0, 4, 0, 6) };
        searchRow.Children.Add(new TextBlock { Text = L("Ara:", "Search:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Foreground = Theme.Brush("MutedBrush") });
        searchRow.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { _search, new TextBlock
        {
            Text = L("yarış adı, tarih ya da ID…", "race name, date or ID…"), Foreground = Theme.Brush("MutedBrush"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
        } } });
        _search.TextChanged += (_, _) => ApplyFilter();
        var body = new DockPanel();
        DockPanel.SetDock(searchRow, Dock.Top);
        body.Children.Add(searchRow);
        body.Children.Add(_grid);
        SetLayout("", top, body);
        StatusText.Text = L("Herkese açık sayfa yalnızca yayındaki yarışın sonuçlarını gösterir; telefon, e-posta, doğum tarihi, chip ve il / ilçe yayınlanmaz. "
                            + "Yayından kaldırmak kayıt silmez. Sonuç göndermek saha görevlerini değiştirmez.",
            "The public page shows only published races; phone, e-mail, birth date, chip and city / district are never published. Unpublishing deletes nothing. "
            + "Sending results does not change field tasks.");
        StatusText.TextWrapping = TextWrapping.Wrap;
        UpdateButtons();
        Loaded += async (_, _) => await RefreshAsync();
    }

    protected override bool ShowsEvent => false;

    protected override void OnTick() => _sendOpen.IsEnabled = !_busy && Vm.Runtime is { DataClass: Timing.Protocol.DataClass.Real };

    private static DataGridTextColumn Sorted(DataGridTextColumn c, string path)
    {
        c.SortMemberPath = path;
        return c;
    }

    private Button RowButton(string glyph, string text, string tag, Action click)
    {
        var b = ToolbarButton(glyph, text, click);
        b.Tag = tag;
        _rowButtons.Add(b);
        return b;
    }

    private WebRaceGridRow? Selected => _grid.SelectedItem as WebRaceGridRow;

    private void UpdateButtons()
    {
        var s = Selected;
        foreach (var b in _rowButtons)
        {
            string tag = (string)b.Tag;
            b.IsEnabled = !_busy && s is not null && tag switch
            {
                "web:open" or "web:copy" or "web:qr" => s.Link.Length > 0,
                "web:publish" or "web:provisional" or "web:final" or "web:hide" => s.WebId is not null,
                _ => true,
            };
        }
    }

    private void ApplyFilter()
    {
        string q = _search.Text.Trim();
        CollectionViewSource.GetDefaultView(_rows).Filter = o => o is WebRaceGridRow r && (q.Length == 0
            || r.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || r.Date.Contains(q, StringComparison.OrdinalIgnoreCase)
            || r.WebIdText.Contains(q, StringComparison.Ordinal) || DateText(r.Date).Contains(q, StringComparison.Ordinal));
    }

    /// <summary>"2026-04-12" → "12.04.2026" (aramada iki yazım da bulunur).</summary>
    private static string DateText(string iso) =>
        DateTime.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : iso;

    private void Show(string text, string brush)
    {
        _result.Text = $"{DateTime.Now:HH:mm:ss} — {text}";
        _result.Foreground = Theme.Brush(brush);
    }

    private async Task<bool> EnsureAuthAsync()
    {
        if (Vm.CentralServerUrl.Length == 0)
        {
            Show(L("Merkezi sunucu adresi tanımlı değil (Ayarlar → Merkezi Sunucu).", "Central server address not set (Settings → Central Server)."), "AmberBrush");
            return false;
        }
        if (CentralRaceClient.HasSendKey(Vm.CentralSync, Vm.CentralServerUrl)) return true;
        return await CentralPairDialog.EnsureAsync(this, Vm, forPublish: true);
    }

    /// <summary>Sunucudaki yarışları getirir ve bağlantıları denetler (aynı anda tek istek).</summary>
    internal async Task RefreshAsync()
    {
        if (_busy) return;
        try
        {
            if (!await EnsureAuthAsync()) return;
            SetBusy(true);
            Show(L("Liste alınıyor…", "Loading…"), "MutedBrush");
            var r = await Vm.WebRacesAsync();
            if (!r.Ok)
            {
                Show(r.Problem, "RedBrush");
                return;
            }
            long? keep = Selected?.WebId;
            string? keepUid = Selected?.Race.RaceUid;
            _rows.Clear();
            foreach (var race in r.Races.OrderByDescending(x => x.WebId ?? 0).ThenBy(x => x.Name, StringComparer.CurrentCulture))
            {
                var row = new WebRaceGridRow { Race = race, Link = Vm.WebLink(race.WebId) ?? "" };
                (row.LinkState, row.LinkBrush, row.LinkTip) = race.WebId is null
                    ? ("—", Theme.Brush("MutedBrush"), L("Bu yarışın sonuçları henüz gönderilmedi.", "Results not sent yet."))
                    : row.Link.Length == 0
                        ? (L("Yapılandırılmadı", "Not configured"), Theme.Brush("MutedBrush"), L("Web sonuç adresi tanımlı değil.", "No public address."))
                        : (L("Denetleniyor…", "Checking…"), Theme.Brush("MutedBrush"), row.Link);
                _rows.Add(row);
            }
            ApplyFilter();
            _grid.SelectedItem = _rows.FirstOrDefault(x => (keep is not null && x.WebId == keep) || x.Race.RaceUid == keepUid);
            Show(L($"{r.Races.Count} yarış listelendi.", $"{r.Races.Count} races listed."), "MutedBrush");
            _ = CheckLinksAsync(++_listGeneration);
        }
        catch (Exception ex)
        {
            Vm.Log.Error("Web Servisleri listesi alınamadı", ex);
            Show(L("Liste alınamadı: ", "Could not load: ") + ex.Message, "RedBrush");
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>Her bağlantıyı kimlik bilgisi göndermeden GERÇEKTEN dener; yanıt alınamayan "Erişilemedi" olur.</summary>
    private async Task CheckLinksAsync(int generation)
    {
        try
        {
            foreach (var row in _rows.Where(x => x.Link.Length > 0).ToList())
            {
                var state = await CentralRaceClient.CheckPublicAsync(row.Link);
                if (generation != _listGeneration) return;
                (row.LinkState, row.LinkBrush, row.LinkTip) = state switch
                {
                    WebLinkState.Reachable => (L("Erişilebilir", "Reachable"), Theme.Brush("GreenBrush"), row.Link),
                    WebLinkState.NotPublished => (L("Yayında değil", "Not published"), Theme.Brush("MutedBrush"), row.Link + L(" — sayfa yayında değil.", " — not published.")),
                    WebLinkState.NotConfigured => (L("Yapılandırılmadı", "Not configured"), Theme.Brush("MutedBrush"), L("Web sonuç adresi geçersiz.", "Invalid public address.")),
                    _ => (L("Erişilemedi", "Unreachable"), Theme.Brush("RedBrush"), row.Link + L(" — adrese ulaşılamadı.", " — address unreachable.")),
                };
            }
            CollectionViewSource.GetDefaultView(_rows).Refresh();
        }
        catch (Exception ex)
        {
            Vm.Log.Error("Web bağlantı denetimi", ex);
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        UpdateButtons();
        OnTick();
    }

    internal async Task SendOpenAsync()
    {
        if (_busy) return;
        try
        {
            if (Vm.Runtime is null)
            {
                Show(L("Açık yarış yok. Geçmiş bir yarışı göndermek için önce YBT'de açın.", "No race open. Open a past race in YBT first."), "AmberBrush");
                return;
            }
            if (!await EnsureAuthAsync()) return;
            SetBusy(true);
            Show(L("Sonuçlar gönderiliyor…", "Sending results…"), "MutedBrush");
            var r = await Vm.SendWebResultsAsync();
            if (!r.Ok)
            {
                Show(r.Problem, "RedBrush");
                return;
            }
            Show(r.Accepted
                ? L($"Sonuçlar gönderildi — yarış ID {r.WebId}, {r.Athletes} sporcu.", $"Results sent — race ID {r.WebId}, {r.Athletes} athletes.")
                : L($"Sunucudaki kayıt bu gönderimden daha yeni; değiştirilmedi (yarış ID {r.WebId}).", $"Server copy is newer; not changed (race ID {r.WebId})."),
                r.Accepted ? "GreenBrush" : "AmberBrush");
            SetBusy(false);
            await RefreshAsync();
            _grid.SelectedItem = _rows.FirstOrDefault(x => x.WebId == r.WebId);
        }
        catch (Exception ex)
        {
            Vm.Log.Error("Web sonuçları gönderilemedi", ex);
            Show(ex.Message, "RedBrush");
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>Seçili yarışın sonuçlarını günceller: yalnızca o yarış YBT'de açıksa (veri yerel yarış dosyasından okunur).</summary>
    private async Task UpdateSelectedAsync()
    {
        if (Selected is not { } s) return;
        if (Vm.Runtime?.CentralRaceUid is not { } uid || !string.Equals(uid, s.Race.RaceUid, StringComparison.OrdinalIgnoreCase))
        {
            Show(L($"\"{s.Name}\" sonuçlarını güncellemek için yarışı YBT'de açın (sonuçlar yerel yarış dosyasından gönderilir).",
                   $"Open \"{s.Name}\" in YBT to update its results."), "AmberBrush");
            return;
        }
        await SendOpenAsync();
    }

    private async Task SetPublicationAsync(string publication)
    {
        if (_busy || Selected is not { WebId: long id } s) return;
        try
        {
            if (publication == "hidden" && !Ask(L($"\"{s.Name}\" (ID {id}) yayından kaldırılsın mı?\n\nHerkese açık sayfa kapanır; merkezi veritabanındaki kayıtlar SİLİNMEZ ve yeniden yayına alınabilir.",
                    $"Unpublish \"{s.Name}\" (ID {id})?\n\nThe public page closes; nothing is deleted.")))
                return;
            if (publication == "final" && !Ask(L($"\"{s.Name}\" (ID {id}) KESİN SONUÇ olarak yayınlansın mı?", $"Publish \"{s.Name}\" (ID {id}) as FINAL results?")))
                return;
            if (!await EnsureAuthAsync()) return;
            SetBusy(true);
            var r = await Vm.SetWebPublicationAsync(id, publication);
            if (!r.Ok)
            {
                Show(r.Message, "RedBrush");
                return;
            }
            Vm.Runtime?.LogInfo($"Web yayın durumu değişti: ID {id} → {publication}.");
            Show(publication switch
            {
                "hidden" => L($"ID {id} yayından kaldırıldı (kayıtlar korunuyor).", $"ID {id} unpublished (records kept)."),
                "final" => L($"ID {id} kesin sonuç olarak yayında.", $"ID {id} published as final."),
                _ => L($"ID {id} geçici sonuç olarak yayında.", $"ID {id} published as provisional."),
            }, "GreenBrush");
            SetBusy(false);
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Vm.Log.Error("Web yayın durumu değiştirilemedi", ex);
            Show(ex.Message, "RedBrush");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private bool Ask(string message) => ConfirmOverride is { } o ? o(message) : FormDialog.Confirm(this, message);

    private void OpenSelected()
    {
        if (Selected is not { } s) return;
        if (s.Link.Length == 0)
        {
            Show(L("Bu yarışın web bağlantısı yok (sonuç gönderilmedi ya da adres tanımlı değil).", "No web link for this race."), "AmberBrush");
            return;
        }
        if (s.LinkState == L("Erişilemedi", "Unreachable")) Show(L("Uyarı: bu adrese son denetimde ulaşılamadı.", "Warning: the address was unreachable at the last check."), "AmberBrush");
        if (!ExternalBrowser.Open(s.Link)) Show(L("Tarayıcı açılamadı.", "Could not open the browser."), "RedBrush");
    }

    internal string? CopySelected()
    {
        if (Selected is not { Link.Length: > 0 } s) return null;
        try
        {
            if (ClipboardOverride is { } o) o(s.Link);
            else Clipboard.SetText(s.Link);
            Show(L("Bağlantı panoya kopyalandı: ", "Link copied: ") + s.Link, "MutedBrush");
            return s.Link;
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            Show(L("Pano kullanılamadı: ", "Clipboard unavailable: ") + ex.Message, "RedBrush");
            return null;
        }
    }

    /// <summary>Bağlantının QR kodu (PNG). Tanılamada pencere açmadan dosyaya yazar; yazılan yolu döner.</summary>
    internal string? QrSelected()
    {
        if (Selected is not { Link.Length: > 0 } s) return null;
        byte[] png = WebQr.Png(s.Link);
        if (QrSavePathOverride is { } path)
        {
            File.WriteAllBytes(path, png);
            return path;
        }
        new WebQrWindow(this, s.Name, s.Link, png, s.WebId).ShowDialog();
        return null;
    }

    private void ShowInfoSelected()
    {
        if (Selected is not { } s) return;
        var r = s.Race;
        string text = string.Join("\n", [
            $"{L("Yarış ID", "Race ID")}: {s.WebIdText}",
            $"{L("Yarış adı", "Name")}: {r.Name}",
            $"{L("Tarih", "Date")}: {DateText(r.Date)}",
            $"{L("Organizasyon", "Organization")}: {(r.Organization.Length > 0 ? r.Organization : "—")}",
            $"{L("Mesafeler", "Distances")}: {s.Distances}",
            $"{L("Toplam sporcu", "Athletes")}: {s.Athletes}   {L("Start alan", "Started")}: {s.Started}   {L("Finish", "Finished")}: {s.Finished}",
            $"{L("Yarış durumu", "Race state")}: {s.State}",
            $"{L("Yayın durumu", "Publication")}: {s.Publication}",
            $"{L("Web bağlantısı", "Web link")}: {(s.Link.Length > 0 ? s.Link + " (" + s.LinkState + ")" : "—")}",
            $"{L("Sonuç revizyonu", "Results revision")}: {(r.ResultsRevision > 0 ? r.ResultsRevision.ToString(CultureInfo.InvariantCulture) : "—")}",
            $"{L("Son güncelleme", "Last update")}: {s.Updated}",
            $"{L("Merkezi kimlik", "Central ID")}: {r.RaceUid}",
        ]);
        ThemedMessage.Show(this, L("Yarış Bilgileri", "Race Details"), text);
    }

    // ---- tanılama erişimi
    internal IReadOnlyList<WebRaceGridRow> Rows => _rows;

    internal void SelectWebId(long webId) => _grid.SelectedItem = _rows.FirstOrDefault(x => x.WebId == webId);

    internal Task SetPublicationForDiagnosticsAsync(string publication) => SetPublicationAsync(publication);

    internal string ResultText => _result.Text;

    internal int VisibleCount => CollectionViewSource.GetDefaultView(_rows).Cast<object>().Count();

    internal void SetSearch(string text) => _search.Text = text;
}

/// <summary>Revizyon 91: QR kod üretimi (QRCoder, yerel; ağ yok).</summary>
public static class WebQr
{
    public static byte[] Png(string text)
    {
        using var gen = new QRCoder.QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
        return new QRCoder.PngByteQRCode(data).GetGraphic(12);
    }
}

/// <summary>Revizyon 91: QR kod penceresi (koyu tema) — kaydet / kapat.</summary>
public sealed class WebQrWindow : Window
{
    public WebQrWindow(Window owner, string raceName, string link, byte[] png, long? webId)
    {
        static string L(string tr, string en) => Loc.Instance.Language == "en" ? en : tr;
        Owner = owner;
        Title = L("QR Kod", "QR Code");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Theme.Brush("BgBrush");
        Foreground = Theme.Brush("TextBrush");
        FontFamily = new FontFamily("Segoe UI");
        var image = new BitmapImage();
        using (var ms = new MemoryStream(png))
        {
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = ms;
            image.EndInit();
        }
        image.Freeze();
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock { Text = raceName, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4), MaxWidth = 340, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = link, Foreground = Theme.Brush("MutedBrush"), Margin = new Thickness(0, 0, 0, 10), MaxWidth = 340, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new Border { Background = Brushes.White, Padding = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Center, Child = new Image { Source = image, Width = 300, Height = 300 } });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var save = new Button { Content = L("PNG Olarak Kaydet", "Save as PNG"), Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0), Style = (Style)FindResource("PrimaryButton") };
        save.Click += (_, _) =>
        {
            var dlg = new SaveFileDialog { Filter = "PNG (*.png)|*.png", FileName = $"YBT-{webId?.ToString(CultureInfo.InvariantCulture) ?? "yaris"}-QR.png" };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                File.WriteAllBytes(dlg.FileName, png);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ThemedMessage.Show(this, L("QR Kod", "QR Code"), L("Dosya yazılamadı: ", "Could not write: ") + ex.Message, error: true);
            }
        };
        var close = new Button { Content = L("Kapat", "Close"), Padding = new Thickness(14, 5, 14, 5), IsCancel = true };
        close.Click += (_, _) => Close();
        buttons.Children.Add(save);
        buttons.Children.Add(close);
        panel.Children.Add(buttons);
        Content = panel;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
        WindowFrame.Apply(this);
    }
}
