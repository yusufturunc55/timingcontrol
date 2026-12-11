using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Timing.App;
using Timing.Clock;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>Revizyon 61: Envanter penceresi — merkezi bilgisayar satırı (salt okunur).</summary>
public sealed class InventoryComputerRow
{
    public int No { get; init; }
    public string Name { get; init; } = "";
    public string Address { get; init; } = "";
    public int ReaderCount { get; init; }
    public string Description { get; init; } = "";
    public bool Enabled { get; init; }
    public string EnabledText { get; init; } = "";
    public Brush EnabledBrush { get; init; } = Brushes.Gray;
    public string StateText { get; init; } = "";
    public Brush StateBrush { get; init; } = Brushes.Gray;
    public string StateTip { get; init; } = "";
    public string Uid { get; init; } = "";

    /// <summary>Revizyon 70: eşleşen cihazın Windows adı / yerel IP'leri / Agent sürümü / son heartbeat (yalnızca gerçek heartbeat'ten).</summary>
    public string Machine { get; init; } = "";
    public string LocalIps { get; init; } = "";
    public string AgentVersion { get; init; } = "";
    public string LastSeen { get; init; } = "";
}

/// <summary>Revizyon 61: Envanter penceresi — merkezi reader satırı (salt okunur).</summary>
public sealed class InventoryReaderRow
{
    public int No { get; init; }
    public string Name { get; init; } = "";
    public string ComputerName { get; init; } = "";
    public string Ip { get; init; } = "";
    public string Port { get; init; } = "";
    public int PortValue { get; init; }
    public string Description { get; init; } = "";
    public bool Enabled { get; init; }
    public string EnabledText { get; init; } = "";
    public Brush EnabledBrush { get; init; } = Brushes.Gray;
    public string StateText { get; init; } = "";
    public Brush StateBrush { get; init; } = Brushes.Gray;
    public string StateTip { get; init; } = "";
    public string Uid { get; init; } = "";
    public string ComputerUid { get; init; } = "";
}

/// <summary>
/// Revizyon 61: Envanter penceresi (üst menü → Envanter). Web Admin'deki merkezi bilgisayar / reader envanterini SALT OKUNUR gösterir; ekleme,
/// düzenleme, silme Web Admin'de kalır ("Web Admin'i Aç"). Veri kaynağı Ayarlar ve kurulum sihirbazıyla AYNI: <see cref="MainViewModel.CentralSync"/>
/// ve kayıtlı sunucu adresinin son sağlam önbelleği. "Envanteri Yenile" sunucuya GERÇEK istek gönderir (aynı anda tek istek; arayüz donmaz);
/// başarı / değişiklik yok (HTTP 304) / hata ayrı bildirilir. Içerik değişince (hangi yoldan olursa) <see cref="MainViewModel.CentralInventoryUpdated"/>
/// ile liste yeniden kurulur. Işık sunucu / envanter güncelliğidir. Revizyon 70: bilgisayar bağlantı durumu YBT Agent heartbeat'inden
/// (<see cref="CentralDeviceStatus"/>, 10 sn'de bir; alınamazsa "Bilinmiyor"); reader rengi aynı durumdan (Revizyon 71: siyah / kırmızı / yeşil)
/// (etkin kayıt çevrimiçi demek değildir). Açık yarış gerekmez; yarış verisine dokunmaz.
/// </summary>
public sealed class InventoryWindow : OpsWindow
{
    private readonly ObservableCollection<InventoryComputerRow> _computers = [];
    private readonly ObservableCollection<InventoryReaderRow> _readers = [];
    private readonly DataGrid _computerGrid = NewGrid();
    private readonly DataGrid _readerGrid = NewGrid();
    private readonly TabControl _tabs = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly TabItem _computerTab = new();
    private readonly TabItem _readerTab = new();
    private readonly TextBox _search = new() { Width = 300, Tag = "inventory:search", VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button _refresh;
    private readonly Button _webAdmin;
    private readonly Button _upload;
    private readonly TextBlock _server = Value();
    private readonly TextBlock _light = Value();
    private readonly Ellipse _lightDot = new() { Width = 10, Height = 10, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _computerCount = Value();
    private readonly TextBlock _readerCount = Value();
    private readonly TextBlock _lastSync = Value();
    private readonly TextBlock _revision = Value();
    private readonly TextBlock _auto = Value();
    private readonly TextBlock _freshness = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Tag = "inventory:freshness" };
    private readonly TextBlock _result = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Tag = "inventory:result" };
    private DateTime? _cacheFetchedUtc;
    private bool _busy;

    // Revizyon 70: canlı cihaz durumu (önbelleğe alınmaz; başarısızsa satırlar "Bilinmiyor").
    public static readonly TimeSpan StatusInterval = TimeSpan.FromSeconds(10);
    private CentralDeviceStatusResult? _status;
    private DateTime _nextStatus = DateTime.MinValue;
    private bool _statusBusy;

    public InventoryWindow(MainWindow main) : base(main, L("Envanter", "Inventory"), 1080, 680, TimeSpan.FromSeconds(2))
    {
        MinWidth = 760;
        MinHeight = 420;
        _refresh = ToolbarButton("", L("Envanteri Yenile", "Refresh inventory"), () => { }, primary: true);
        _refresh.Tag = "inventory:refresh";
        _refresh.Click += async (_, _) => await RefreshFromServerAsync();
        _webAdmin = ToolbarButton("", L("Web Admin'i Aç", "Open Web Admin"), OpenWebAdmin);
        _webAdmin.Tag = "inventory:webadmin";
        _upload = ToolbarButton("\uE898", L("Yarışı Merkezi Sunucuya Aktar", "Upload race to central server"), () => { });
        _upload.Tag = "inventory:upload-race";
        _upload.Click += async (_, _) => await UploadRaceAsync();

        // ---- üst bölüm: sunucu, durum, sayılar, son senkronizasyon, revizyon, otomatik senkronizasyon + düğmeler
        var info = new WrapPanel();
        var lightPanel = new StackPanel { Orientation = Orientation.Horizontal };
        lightPanel.Children.Add(_lightDot);
        lightPanel.Children.Add(_light);
        info.Children.Add(Tile(L("MERKEZİ SUNUCU", "CENTRAL SERVER"), _server, 260));
        _light.TextTrimming = TextTrimming.None;
        _light.TextWrapping = TextWrapping.Wrap;
        _light.MaxWidth = 360;
        info.Children.Add(Tile(L("SUNUCU BAĞLANTISI", "SERVER LINK"), lightPanel, 400));
        info.Children.Add(Tile(L("BİLGİSAYAR", "COMPUTERS"), _computerCount, 95));
        info.Children.Add(Tile("READER", _readerCount, 95));
        info.Children.Add(Tile(L("SON BAŞARILI SENKRONİZASYON", "LAST SUCCESSFUL SYNC"), _lastSync, 200));
        info.Children.Add(Tile(L("ENVANTER REVİZYONU", "INVENTORY REVISION"), _revision, 130));
        info.Children.Add(Tile(L("OTOMATİK SENKRONİZASYON", "AUTO SYNC"), _auto, 220));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(_refresh);
        buttons.Children.Add(_webAdmin);
        buttons.Children.Add(_upload);
        var top = new StackPanel();
        top.Children.Add(info);
        top.Children.Add(buttons);
        top.Children.Add(_freshness);
        top.Children.Add(_result);

        // ---- alt bölüm: arama + iki sekme
        BuildComputerGrid();
        BuildReaderGrid();
        _computerTab.Content = _computerGrid;
        _readerTab.Content = _readerGrid;
        _tabs.Items.Add(_computerTab);
        _tabs.Items.Add(_readerTab);
        var searchRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var searchLabel = new TextBlock { Text = L("Ara:", "Search:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Foreground = Theme.Brush("MutedBrush") };
        searchRow.Children.Add(searchLabel);
        searchRow.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { _search, new TextBlock
        {
            Text = L("ad, IP, bilgisayar, açıklama…", "name, IP, computer, description…"), Foreground = Theme.Brush("MutedBrush"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
        } } });
        _search.TextChanged += (_, _) => ApplyFilter();
        var body = new DockPanel();
        DockPanel.SetDock(searchRow, Dock.Top);
        body.Children.Add(searchRow);
        body.Children.Add(_tabs);

        SetLayout("", top, body);
        StatusText.Text = L("Salt okunur — bilgisayar ve reader ekleme / düzenleme / silme Web Admin'de yapılır. Bilgisayar bağlantı durumu YBT Agent heartbeat'inden "
                            + "(10 sn'de bir yenilenir; 30 sn heartbeat yoksa Çevrimdışı). Reader rengi: siyah = bağlı değil, kırmızı = bağlı ama saati eşit değil / doğrulanmadı, yeşil = bağlı ve saati doğru. Yarış zamanlaması merkezi sunucudan bağımsızdır.",
            "Read-only — computers and readers are added / edited / deleted in Web Admin. Computer connection comes from YBT Agent heartbeats "
            + "(refreshed every 10 s; Offline after 30 s without a heartbeat). Reader colour: black = not connected, red = connected but clock not verified, green = connected and clock verified. Race timing is independent of the central server.");
        StatusText.TextWrapping = TextWrapping.Wrap;

        Vm.CentralInventoryUpdated += OnInventoryUpdated;
        Vm.CentralStateChanged += OnStateChanged;
        Closed += (_, _) =>
        {
            Vm.CentralInventoryUpdated -= OnInventoryUpdated;
            Vm.CentralStateChanged -= OnStateChanged;
        };
        ReloadData();
        ShowState(Vm.CentralSync.State);
    }

    /// <summary>Yarıştan bağımsız pencere: başlıkta yarış rozeti yok.</summary>
    protected override bool ShowsEvent => false;

    /// <summary>Revizyon 61: ortak ışık renkleri (Ayarlar → Merkezi Sunucu ile aynı).</summary>
    public static string LightBrushKey(CentralInventoryLight light) => light switch
    {
        CentralInventoryLight.Green => "GreenBrush",
        CentralInventoryLight.Orange => "AmberBrush",
        CentralInventoryLight.Red => "RedBrush",
        _ => "MutedBrush",
    };

    /// <summary>Işığın metni: sunucu / envanter güncelliği (cihazların fiziksel bağlantısı DEĞİL).</summary>
    public static string LightText(CentralSyncState st)
    {
        var status = st.Status == CentralSyncStatus.Running ? st.PreviousStatus : st.Status;
        string text = st.Light switch
        {
            CentralInventoryLight.Green => L("Bağlı — envanter sunucudan doğrulandı", "Connected — inventory verified by the server"),
            CentralInventoryLight.Orange => status switch
            {
                CentralSyncStatus.Unauthorized => L("Anahtar geçersiz — son sağlam önbellek kullanılıyor", "Key invalid — using the last good cache"),
                CentralSyncStatus.InvalidResponse => L("Yanıt doğrulanamadı — son sağlam önbellek kullanılıyor", "Response not verified — using the last good cache"),
                CentralSyncStatus.NotSynced => L("Henüz doğrulanmadı — son sağlam önbellek kullanılıyor", "Not verified yet — using the last good cache"),
                CentralSyncStatus.NotConfigured => L("Anahtar / adres yok — son sağlam önbellek kullanılıyor", "No key / address — using the last good cache"),
                _ => L("Sunucuya erişilemiyor — son sağlam önbellek kullanılıyor", "Server unreachable — using the last good cache"),
            },
            CentralInventoryLight.Red => status == CentralSyncStatus.Unauthorized
                ? L("Anahtar geçersiz — kullanılabilir önbellek yok", "Key invalid — no usable cache")
                : L("Sunucuya erişilemiyor — kullanılabilir önbellek yok", "Server unreachable — no usable cache"),
            _ => L("Yapılandırılmadı (Ayarlar → Merkezi Sunucu)", "Not configured (Settings → Central Server)"),
        };
        return st.Status == CentralSyncStatus.Running ? text + L("  · yenileniyor…", "  · refreshing…") : text;
    }

    // ===================================================================== tablolar

    private void BuildComputerGrid()
    {
        _computerGrid.Columns.Add(TextColumn(L("SIRA", "NO"), nameof(InventoryComputerRow.No), 56));
        _computerGrid.Columns.Add(TextColumn(L("BİLGİSAYAR ADI", "COMPUTER NAME"), nameof(InventoryComputerRow.Name), 190));
        _computerGrid.Columns.Add(TextColumn(L("IP / BAĞLANTI ADRESİ", "IP / ADDRESS"), nameof(InventoryComputerRow.Address), 160, mono: true));
        _computerGrid.Columns.Add(TextColumn(L("BAĞLI READER", "READERS"), nameof(InventoryComputerRow.ReaderCount), 100));
        _computerGrid.Columns.Add(TextColumn(L("AÇIKLAMA", "DESCRIPTION"), nameof(InventoryComputerRow.Description), double.NaN));
        _computerGrid.Columns.Add(StatusColumn(L("KAYIT", "RECORD"), nameof(InventoryComputerRow.EnabledText), nameof(InventoryComputerRow.EnabledBrush), nameof(InventoryComputerRow.EnabledText), 110));
        _computerGrid.Columns.Add(StatusColumn(L("BAĞLANTI DURUMU", "CONNECTION"), nameof(InventoryComputerRow.StateText), nameof(InventoryComputerRow.StateBrush), nameof(InventoryComputerRow.StateTip), 170));
        _computerGrid.Columns.Add(TextColumn(L("EŞLEŞEN CİHAZ", "PAIRED DEVICE"), nameof(InventoryComputerRow.Machine), 140));
        _computerGrid.Columns.Add(TextColumn(L("YEREL IP", "LOCAL IP"), nameof(InventoryComputerRow.LocalIps), 150, mono: true));
        _computerGrid.Columns.Add(TextColumn(L("AGENT SÜRÜMÜ", "AGENT VERSION"), nameof(InventoryComputerRow.AgentVersion), 105));
        _computerGrid.Columns.Add(TextColumn(L("SON BAĞLANTI", "LAST SEEN"), nameof(InventoryComputerRow.LastSeen), 140));
        GridLook.Apply(_computerGrid);
        _computerGrid.ItemsSource = _computers;
        AttachIdMenu(_computerGrid);
    }

    private void BuildReaderGrid()
    {
        _readerGrid.Columns.Add(TextColumn(L("SIRA", "NO"), nameof(InventoryReaderRow.No), 56));
        _readerGrid.Columns.Add(TextColumn(L("READER ADI", "READER NAME"), nameof(InventoryReaderRow.Name), 170));
        _readerGrid.Columns.Add(TextColumn(L("BAĞLI OLDUĞU BİLGİSAYAR", "COMPUTER"), nameof(InventoryReaderRow.ComputerName), 190));
        _readerGrid.Columns.Add(TextColumn(L("IP ADRESİ", "IP ADDRESS"), nameof(InventoryReaderRow.Ip), 130, mono: true));
        var port = TextColumn("PORT", nameof(InventoryReaderRow.Port), 70, mono: true);
        port.SortMemberPath = nameof(InventoryReaderRow.PortValue);
        _readerGrid.Columns.Add(port);
        _readerGrid.Columns.Add(TextColumn(L("AÇIKLAMA", "DESCRIPTION"), nameof(InventoryReaderRow.Description), double.NaN));
        _readerGrid.Columns.Add(StatusColumn(L("KAYIT", "RECORD"), nameof(InventoryReaderRow.EnabledText), nameof(InventoryReaderRow.EnabledBrush), nameof(InventoryReaderRow.EnabledText), 110));
        _readerGrid.Columns.Add(StatusColumn(L("BAĞLANTI DURUMU", "CONNECTION"), nameof(InventoryReaderRow.StateText), nameof(InventoryReaderRow.StateBrush), nameof(InventoryReaderRow.StateTip), 140));
        GridLook.Apply(_readerGrid);
        _readerGrid.ItemsSource = _readers;
        AttachIdMenu(_readerGrid);
    }

    /// <summary>Sağ tık: benzersiz cihaz kimliğini göster / kopyala (ana tabloda yer kaplamaz).</summary>
    private void AttachIdMenu(DataGrid grid)
    {
        var show = new MenuItem { Header = L("Cihaz kimliğini göster…", "Show device ID…"), Tag = "inventory:showid" };
        var copy = new MenuItem { Header = L("Cihaz kimliğini kopyala", "Copy device ID"), Tag = "inventory:copyid" };
        show.Click += (_, _) => Run(() => { if (SelectedIdText(grid) is { } t) FormDialog.Info(this, L("Teknik ayrıntı", "Technical detail"), t); });
        copy.Click += (_, _) => Run(() => CopyId(grid));
        grid.ContextMenu = new ContextMenu { Items = { show, copy } };
        grid.ContextMenuOpening += (_, e) =>
        {
            bool has = grid.SelectedItem is not null;
            show.IsEnabled = copy.IsEnabled = has;
            if (!has) e.Handled = true;
        };
        // Sağ tık satırı da seçer (DataGrid varsayılanında seçmez).
        grid.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (UiTree.FindAncestor<DataGridRow>(e.OriginalSource) is { } row) grid.SelectedItem = row.Item;
        };
    }

    /// <summary>Seçili satırın teknik kimlik metni (bilgisayar / reader kimliği ve bağlı bilgisayar kimliği).</summary>
    internal static string? SelectedIdText(DataGrid grid) => grid.SelectedItem switch
    {
        InventoryComputerRow c => $"{c.Name}\n\n{L("Bilgisayar kimliği", "Computer ID")}: {c.Uid}\n{L("YBT yarış kaydındaki anahtar", "Key in YBT races")}: {DeviceInventory.CentralPrefix}{c.Uid}",
        InventoryReaderRow r => $"{r.Name}\n\n{L("Reader kimliği", "Reader ID")}: {r.Uid}\n{L("YBT yarış kaydındaki anahtar", "Key in YBT races")}: {DeviceInventory.CentralPrefix}{r.Uid}"
                                + (r.ComputerUid.Length > 0 ? $"\n{L("Bağlı bilgisayar kimliği", "Computer ID")}: {r.ComputerUid}" : ""),
        _ => null,
    };

    /// <summary>Seçili satırın cihaz kimliğini panoya kopyalar; kopyalanan metni döner (tanılama).</summary>
    internal string? CopyId(DataGrid grid)
    {
        string? uid = grid.SelectedItem switch { InventoryComputerRow c => c.Uid, InventoryReaderRow r => r.Uid, _ => null };
        if (uid is null) return null;
        try
        {
            Clipboard.SetText(uid);
            _result.Text = L("Cihaz kimliği panoya kopyalandı: ", "Device ID copied: ") + uid;
            _result.Foreground = Theme.Brush("MutedBrush");
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            _result.Text = L("Pano kullanılamadı (başka bir program tutuyor olabilir): ", "Clipboard unavailable: ") + ex.Message;
            _result.Foreground = Theme.Brush("RedBrush");
        }
        return uid;
    }

    private void ApplyFilter()
    {
        string q = _search.Text.Trim();
        bool Match(params string[] fields) => q.Length == 0 || fields.Any(f => f.Contains(q, StringComparison.CurrentCultureIgnoreCase));
        CollectionViewSource.GetDefaultView(_computers).Filter = o => o is InventoryComputerRow c && Match(c.Name, c.Address, c.Description, c.EnabledText);
        CollectionViewSource.GetDefaultView(_readers).Filter = o => o is InventoryReaderRow r && Match(r.Name, r.ComputerName, r.Ip, r.Port, r.Description, r.EnabledText);
        UpdateTabHeaders();
    }

    private void UpdateTabHeaders()
    {
        int pcs = CollectionViewSource.GetDefaultView(_computers).Cast<object>().Count();
        int rds = CollectionViewSource.GetDefaultView(_readers).Cast<object>().Count();
        _computerTab.Header = L("Bilgisayarlar", "Computers") + $" ({(pcs == _computers.Count ? pcs.ToString(CultureInfo.CurrentCulture) : $"{pcs} / {_computers.Count}")})";
        _readerTab.Header = L("Reader'lar", "Readers") + $" ({(rds == _readers.Count ? rds.ToString(CultureInfo.CurrentCulture) : $"{rds} / {_readers.Count}")})";
    }

    // ===================================================================== veri

    private void OnInventoryUpdated() => ReloadData();

    private void OnStateChanged(CentralSyncState st) => ShowState(st);

    /// <summary>
    /// Listeyi kayıtlı sunucu adresinin son sağlam önbelleğinden kurar (ağ isteği yok). Koleksiyonlar yerinde güncellenir: sıralama, arama ve
    /// seçim (cihaz kimliğiyle) korunur.
    /// </summary>
    internal void ReloadData()
    {
        string url = Vm.CentralServerUrl;
        string? problem = null;
        var cache = url.Length > 0 ? Vm.CentralSync.LoadCache(url, out problem) : null;
        if (problem is not null) Vm.Log.Warn("Envanter penceresi: merkezi önbellek okunamadı — " + problem);
        _cacheFetchedUtc = cache?.FetchedUtc;
        string? selectedPc = (_computerGrid.SelectedItem as InventoryComputerRow)?.Uid;
        string? selectedRd = (_readerGrid.SelectedItem as InventoryReaderRow)?.Uid;
        string unknown = L("Bilinmiyor", "Unknown");
        var lights = _status is { Ok: true } rs ? rs.Readers : null;
        var links = _status is { Ok: true } st ? st.Links : null;
        string pcUnknownTip = _status is null ? L("Cihaz durumu henüz alınmadı.", "Device status not fetched yet.")
            : L("Cihaz durumu alınamadı: ", "Device status unavailable: ") + _status.Message;
        var muted = Theme.Brush("MutedBrush");
        var green = Theme.Brush("GreenBrush");
        var red = Theme.Brush("RedBrush");
        _computers.Clear();
        _readers.Clear();
        if (cache is not null)
        {
            var names = cache.Computers.Where(c => c.Uid.Length > 0).GroupBy(c => c.Uid, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            int n = 0;
            foreach (var c in cache.Computers)
            {
                var link = links is not null && links.TryGetValue(c.Uid, out var found) ? found : null;
                var (stateText, stateBrush, stateTip) = links is null ? (unknown, muted, pcUnknownTip) : ComputerState(link);
                bool hasDevice = link is not null && link.Connection != CentralDeviceConnection.Unpaired;
                _computers.Add(new InventoryComputerRow
                {
                    No = ++n, Name = c.Name, Address = c.Address.Length > 0 ? c.Address : "—",
                    ReaderCount = cache.Readers.Count(r => string.Equals(r.ComputerUid, c.Uid, StringComparison.OrdinalIgnoreCase)),
                    Description = c.Description, Enabled = c.Enabled,
                    EnabledText = c.Enabled ? L("Etkin", "Enabled") : L("Devre dışı", "Disabled"), EnabledBrush = c.Enabled ? green : red,
                    StateText = stateText, StateBrush = stateBrush, StateTip = stateTip, Uid = c.Uid,
                    Machine = hasDevice ? link!.MachineName ?? "—" : "—",
                    LocalIps = hasDevice ? link!.LocalIps ?? "—" : "—",
                    AgentVersion = hasDevice ? link!.AgentVersion ?? "—" : "—",
                    LastSeen = hasDevice && link!.LastHeartbeatUtc is { } seen ? seen.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture) : "—",
                });
            }
            n = 0;
            foreach (var r in cache.Readers)
            {
                string computer = r.ComputerUid is { Length: > 0 } uid
                    ? names.TryGetValue(uid, out var pc) ? pc.Name + (pc.Enabled ? "" : L(" (devre dışı)", " (disabled)")) : L("? bilinmeyen bilgisayar", "? unknown computer")
                    : string.Equals(r.ConnectionMethod, "direct_ethernet", StringComparison.OrdinalIgnoreCase) ? L("Ana Makine (doğrudan Ethernet)", "Main PC (direct Ethernet)")
                    : L("— bağlı değil", "— not assigned");
                // Revizyon 71: READER RENK STANDARDI — güncel bildirim yoksa SİYAH (eski renk gösterilmez).
                var light = lights is not null && lights.TryGetValue(r.Uid, out var state) ? state.Light
                    : new ReaderLight(ReaderLightColor.Black, ReaderStatusStandard.Name(ReaderLightColor.Black), L("Güncel durum alınamadı.", "Current status unavailable."));
                _readers.Add(new InventoryReaderRow
                {
                    No = ++n, Name = r.Name, ComputerName = computer, Ip = r.Ip.Length > 0 ? r.Ip : "—",
                    Port = r.TcpPort?.ToString(CultureInfo.InvariantCulture) ?? "—", PortValue = r.TcpPort ?? 0,
                    Description = r.Description, Enabled = r.Enabled,
                    EnabledText = r.Enabled ? L("Etkin", "Enabled") : L("Devre dışı", "Disabled"), EnabledBrush = muted,   // kayıt durumu reader rengi değildir
                    StateText = light.Text, StateBrush = OpsStatus.LightBrush(light.Color), StateTip = light.Detail, Uid = r.Uid, ComputerUid = r.ComputerUid ?? "",
                });
            }
        }
        if (selectedPc is not null) _computerGrid.SelectedItem = _computers.FirstOrDefault(x => x.Uid == selectedPc);
        if (selectedRd is not null) _readerGrid.SelectedItem = _readers.FirstOrDefault(x => x.Uid == selectedRd);
        ApplyFilter();
        ShowState(Vm.CentralSync.State);
    }

    /// <summary>Üst bölüm: sunucu, ışık, sayılar, son senkronizasyon, revizyon, otomatik senkronizasyon ve güncellik uyarısı.</summary>
    private void ShowState(CentralSyncState st)
    {
        string url = Vm.CentralServerUrl;
        // Durum başka bir adrese aitse (ör. Ayarlar'da henüz kaydedilmemiş adres) kayıtlı adresin önbelleğinden yeniden kurulur.
        if (url.Length > 0 && !CentralInventoryCache.SameServer(st.ServerUrl, url)) st = Vm.CentralSync.Refresh(url);
        _server.Text = url.Length > 0 ? url : L("tanımlı değil", "not set");
        _server.ToolTip = url.Length > 0 ? url : L("Ayarlar → Merkezi Sunucu", "Settings → Central Server");
        _light.Text = url.Length == 0 ? L("Yapılandırılmadı (Ayarlar → Merkezi Sunucu)", "Not configured (Settings → Central Server)") : LightText(st);
        var brush = Theme.Brush(url.Length == 0 ? "MutedBrush" : LightBrushKey(st.Light));
        _light.Foreground = brush;
        _lightDot.Fill = brush;
        _light.ToolTip = st.Message;
        _computerCount.Text = st.HasCache ? st.Computers.ToString(CultureInfo.CurrentCulture) : "—";
        _readerCount.Text = st.HasCache ? st.Readers.ToString(CultureInfo.CurrentCulture) : "—";
        _lastSync.Text = st.LastSuccessUtc is { } ok ? ok.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture) : "—";
        _revision.Text = st.Revision?.ToString(CultureInfo.InvariantCulture) ?? "—";
        var s = Vm.Settings;
        _auto.Text = !s.CentralAutoSync ? L("Kapalı", "Off")
            : url.Length == 0 || !st.HasKey ? L("Açık — adres / anahtar yok", "On — no address / key")
            : L($"Açık — her {s.CentralSyncIntervalSeconds} sn", $"On — every {s.CentralSyncIntervalSeconds} s");
        (_freshness.Text, _freshness.Foreground) = st.Light switch
        {
            _ when url.Length == 0 => (L("Merkezi sunucu tanımlı değil. Ayarlar → Merkezi Sunucu'da adres ve salt okunur (inventory:read) API anahtarı girin. Yerel envanter ve yarış zamanlaması etkilenmez.",
                "No central server set. Enter the address and a read-only (inventory:read) API key in Settings → Central Server. The local inventory and race timing are not affected."), Theme.Brush("MutedBrush")),
            CentralInventoryLight.Green => (L("Liste merkezi sunucudan doğrulandı", "List verified by the central server")
                + (st.LastSuccessUtc is { } t ? $" ({t.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)})." : "."), Theme.Brush("GreenBrush")),
            CentralInventoryLight.Orange => (L("GÜNCEL SUNUCU VERİSİ DEĞİL: liste ", "NOT CURRENT SERVER DATA: the list comes from the last good cache ")
                + (_cacheFetchedUtc is { } f ? f.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture) : "?")
                + L(" tarihli son sağlam önbellekten gösteriliyor. Sunucu açılınca envanter kendiliğinden güncellenir.", ". It updates automatically when the server is back."), Theme.Brush("AmberBrush")),
            CentralInventoryLight.Red => (L("Merkezi envanter gösterilemiyor: sunucuya erişilemiyor ve kullanılabilir önbellek yok.", "Central inventory unavailable: server unreachable and no usable cache."), Theme.Brush("RedBrush")),
            _ => (L("Envanter API anahtarı girilmedi (Ayarlar → Merkezi Sunucu).", "No inventory API key (Settings → Central Server)."), Theme.Brush("MutedBrush")),
        };
        _refresh.IsEnabled = !_busy && st.Status != CentralSyncStatus.Running;
        _webAdmin.IsEnabled = url.Length > 0;
    }

    /// <summary>
    /// "Envanteri Yenile": merkezi sunucuya GERÇEK istek (aynı anda tek istek — süren senkronizasyon varsa onun sonucu beklenir). Sonuç:
    /// güncellendi / değişiklik yok (HTTP 304) / hata. Liste değiştiyse <see cref="MainViewModel.CentralInventoryUpdated"/> bütün ekranları yeniler.
    /// </summary>
    internal async Task<CentralSyncResult?> RefreshFromServerAsync()
    {
        try
        {
            if (Vm.CentralServerUrl.Length == 0)
            {
                ShowResult(L("Önce Ayarlar → Merkezi Sunucu'da sunucu adresini ve API anahtarını girin.", "First enter the server address and API key in Settings → Central Server."), error: true);
                return null;
            }
            _busy = true;
            _refresh.IsEnabled = false;
            ShowResult(L("Merkezi sunucuya istek gönderiliyor…", "Requesting the central server…"), error: false);
            var r = await Vm.SyncCentralAsync("Envanter penceresi");
            ReloadData();
            string text = r.Status switch
            {
                CentralSyncStatus.Ok when r.Changed => L("Envanter güncellendi: ", "Inventory updated: ") + r.Message,
                CentralSyncStatus.Ok when r.Message.Contains("304", StringComparison.Ordinal) => L("Sunucuda değişiklik yok (HTTP 304) — liste zaten güncel.", "No changes on the server (HTTP 304) — the list is up to date."),
                CentralSyncStatus.Ok => L("Sunucudan alındı; içerik değişmedi. ", "Received from the server; content unchanged. ") + r.Message,
                _ => L("Yenilenemedi: ", "Refresh failed: ") + r.Message,
            };
            ShowResult(text, error: r.Status != CentralSyncStatus.Ok);
            return r;
        }
        catch (Exception ex)
        {
            Vm.Log.Error("Envanter penceresi: yenileme yapılamadı", ex);
            ShowResult(L("Yenilenemedi: ", "Refresh failed: ") + ex.Message, error: true);
            return null;
        }
        finally
        {
            _busy = false;
            _refresh.IsEnabled = !Vm.CentralSync.IsRunning;
        }
    }

    /// <summary>Revizyon 71: açık yarışı merkezi sunucuya aktarır (etkinleştirmez; saha görevleri değişmez).</summary>
    internal async Task UploadRaceAsync()
    {
        try
        {
            _upload.IsEnabled = false;
            ShowResult(L("Yarış merkezi sunucuya aktarılıyor…", "Uploading the race…"), error: false);
            var r = await Vm.UploadRaceToCentralAsync();
            ShowResult(r.Message, error: !r.Ok);
        }
        catch (Exception ex)
        {
            Vm.Log.Error("Yarış merkezi sunucuya aktarılamadı", ex);
            ShowResult(L("Yarış aktarılamadı: ", "Upload failed: ") + ex.Message, error: true);
        }
        finally
        {
            _upload.IsEnabled = true;
        }
    }

    private void ShowResult(string text, bool error)
    {
        _result.Text = text;
        _result.Foreground = Theme.Brush(error ? "RedBrush" : "MutedBrush");
    }

    /// <summary>Web Admin'i varsayılan tarayıcıda açar (yalnızca kayıtlı, doğrulanmış http / https adresi).</summary>
    private void OpenWebAdmin()
    {
        string url = Vm.CentralServerUrl;
        if (!CentralServer.TryParse(url, out var address, out string? problem) || address is null)
        {
            ShowResult(problem ?? L("Merkezi sunucu adresi tanımlı değil.", "No central server address."), error: true);
            return;
        }
        string target = CentralServer.Normalize(address) + "/";
        if (ExternalBrowser.Open(target)) ShowResult(L("Web Admin varsayılan tarayıcıda açıldı: ", "Web Admin opened in the default browser: ") + target, error: false);
        else ShowResult(L("Tarayıcı açılamadı; adresi elle açın: ", "Could not open the browser; open manually: ") + target, error: true);
    }

    protected override void OnTick()
    {
        // Durum olayları zaten gelir; burada yalnızca otomatik senkronizasyon ayarı değişmişse metin güncellenir.
        if (!_busy) ShowState(Vm.CentralSync.State);
        if (DateTime.UtcNow >= _nextStatus) _ = RefreshDeviceStatusAsync();
    }

    /// <summary>Revizyon 70: yeşil / kırmızı / gri — sunucunun heartbeat kuralıyla (30 sn) hesapladığı durum.</summary>
    private static (string Text, Brush Brush, string Tip) ComputerState(CentralDeviceLink? link) => link?.Connection switch
    {
        CentralDeviceConnection.Online => (L("Çevrimiçi", "Online"), Theme.Brush("GreenBrush"),
            L("YBT Agent son 30 sn içinde kimliği doğrulanmış heartbeat gönderdi.", "YBT Agent sent an authenticated heartbeat within 30 s.")),
        CentralDeviceConnection.Offline => (L("Çevrimdışı", "Offline"), Theme.Brush("RedBrush"),
            L("Eşleştirilmiş ama son 30 sn içinde heartbeat yok.", "Paired but no heartbeat in the last 30 s.")),
        _ => (L("Henüz eşleştirilmemiş", "Not paired yet"), Theme.Brush("MutedBrush"),
            L("Web Admin → Bilgisayarlar → Eşleştir ile kod alıp YBT Client'ta girin.", "Create a code in Web Admin → Computers → Pair and enter it in YBT Client.")),
    };

    /// <summary>Revizyon 70: canlı cihaz durumunu sunucudan alır (pencere açıkken 10 sn'de bir; aynı anda tek istek; arayüz donmaz).</summary>
    internal async Task RefreshDeviceStatusAsync()
    {
        if (_statusBusy) return;
        _statusBusy = true;
        _nextStatus = DateTime.UtcNow + StatusInterval;
        try
        {
            string url = Vm.CentralServerUrl;
            if (url.Length == 0)
            {
                _status = null;
                return;
            }
            var previous = _status;
            _status = await Vm.RefreshCentralStatusAsync();
            if (_status is { Ok: false } && previous?.Ok != false) Vm.Log.Warn("Envanter: cihaz durumu alınamadı — " + _status.Message);
            if (IsLoaded) ReloadData();
        }
        catch (Exception ex)
        {
            Vm.Log.Error("Envanter: cihaz durumu", ex);
        }
        finally
        {
            _statusBusy = false;
        }
    }

    // ===================================================================== yardımcılar

    private static TextBlock Value() => new() { FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };

    private static Border Tile(string label, FrameworkElement value, double width)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = label, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush("MutedBrush"), Margin = new Thickness(0, 0, 0, 3) });
        panel.Children.Add(value);
        return new Border
        {
            Child = panel, Width = width, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(10, 7, 10, 7),
            Background = Theme.Brush("PanelBrush"), BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
        };
    }

    // ---- tanılama erişimi
    internal IReadOnlyList<InventoryComputerRow> ComputerRows => _computers;
    internal IReadOnlyList<InventoryReaderRow> ReaderRows => _readers;
    internal DataGrid ComputerGrid => _computerGrid;
    internal DataGrid ReaderGrid => _readerGrid;
    internal TabControl Tabs => _tabs;
    internal TextBox SearchBox => _search;
    internal Button RefreshButton => _refresh;
    internal Button WebAdminButton => _webAdmin;
    internal string LightLabel => _light.Text;
    internal Brush LightBrush => _light.Foreground;
    internal string FreshnessText => _freshness.Text;
    internal string ResultText => _result.Text;
    internal string CountsText => $"{_computerCount.Text}/{_readerCount.Text}";
    internal string RevisionText => _revision.Text;
    internal string LastSyncText => _lastSync.Text;
    internal string AutoText => _auto.Text;
    internal string ServerText => _server.Text;

    /// <summary>Penceredeki bütün görünür metinler (tanılama: gizli bilgi taraması).</summary>
    internal string AllTextForDiagnostics()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var t in UiTreeTexts(this)) sb.AppendLine(t);
        foreach (var c in _computers) sb.AppendLine(string.Join(" ", c.Name, c.Address, c.Description, c.EnabledText, c.StateText));
        foreach (var r in _readers) sb.AppendLine(string.Join(" ", r.Name, r.ComputerName, r.Ip, r.Port, r.Description, r.EnabledText, r.StateText));
        return sb.ToString();
    }

    private static IEnumerable<string> UiTreeTexts(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock tb && tb.Text.Length > 0) yield return tb.Text;
            if (child is TextBox box && box.Text.Length > 0) yield return box.Text;
            foreach (var t in UiTreeTexts(child)) yield return t;
        }
    }
}

/// <summary>Revizyon 61: varsayılan tarayıcıda adres açma (tanılamada gerçek tarayıcı açılmasın diye değiştirilebilir).</summary>
public static class ExternalBrowser
{
    /// <summary>Yalnızca tanılama: verilirse gerçek tarayıcı açılmaz, bu çağrılır.</summary>
    internal static Func<string, bool>? Override { get; set; }

    public static bool Open(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) return false;
        if (Override is { } o) return o(uri.ToString());
        try
        {
            using var p = Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or System.IO.FileNotFoundException)
        {
            Trace.WriteLine("Tarayıcı açılamadı: " + ex.Message);
            return false;
        }
    }
}
