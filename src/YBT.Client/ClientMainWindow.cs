using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Timing.Desktop;
using Ybt.Agent.Core;
using Ybt.Agent.Core.Ipc;
using Ybt.Agent.Core.Pairing;
using Ybt.Agent.Core.Readers;
using static Ybt.Client.UiKit;

namespace Ybt.Client;

/// <summary>
/// Revizyon 71: YBT Client'ın TEK, sade saha ekranı (menü yok). Üstte logo + etkin yarış görevi (merkezden, seçim yok), reader kartları, üç büyük sayaç
/// ve son chip okumaları. Bütün değerler YBT Agent'tan (yerel IPC) gelir. Saha personelinin tek işlemi "ZAMANI EŞİTLE"dir. Reader renkleri yalnızca
/// <see cref="ReaderStatusStandard"/> (siyah / kırmızı / yeşil). Eşleştirilmemiş bilgisayarda yalnızca "Merkezi cihaz ataması bekleniyor"
/// ve (Revizyon 72) altında turuncu "Cihazı Eşleştir" düğmesi görünür; eşleştirilince düğme kaybolur.
/// </summary>
public sealed class ClientMainWindow : Window
{
    public const string WaitingText = "Merkezi cihaz ataması bekleniyor";

    private readonly TextBlock _race = new() { FontSize = 38, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Tag = "task:race" };
    private readonly TextBlock _distances = new() { FontSize = 24, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Tag = "task:distances" };
    private readonly TextBlock _points = new() { FontSize = 30, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Tag = "task:points" };
    private readonly TextBlock _computer = new() { FontSize = 22, TextWrapping = TextWrapping.Wrap, Tag = "task:computer" };
    // Revizyon 92: merkezi sunucu durumu reader kartlarından BAĞIMSIZ (yeşil = bağlı, kırmızı = ulaşılamıyor) ve son başarılı aktarım.
    private readonly TextBlock _server = new() { FontSize = 20, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Tag = "client:server" };
    private readonly TextBlock _lastTransfer = new() { FontSize = 16, TextWrapping = TextWrapping.Wrap, Tag = "client:lasttransfer" };
    private readonly TextBlock _notice = new() { FontSize = 16, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Tag = "client:notice", Visibility = Visibility.Collapsed };
    private readonly TextBlock _waiting = new()
    {
        Text = WaitingText, FontSize = 36, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Tag = "client:waiting",
    };
    private readonly Button _pair = UiKit.Button("Cihazı Eşleştir", "client:pair", primary: true);
    private readonly WrapPanel _readers = new() { Margin = new Thickness(0, 14, 0, 0) };
    private readonly Dictionary<string, TextBlock> _boxes = [];
    private readonly Dictionary<string, Border> _counterBorders = [];
    // Revizyon 99: GEÇEN SPORCU açıklaması (güncel değil / bekleniyor) ve üst bölüm ölçeği (pencere boyutuna göre; sabit piksel yok).
    private readonly TextBlock _passedNote = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Tag = "count:passed:note", Visibility = Visibility.Collapsed };
    private readonly ScaleTransform _topScale = new(1, 1);
    private readonly UniformGrid _counters = new() { Columns = 4, Rows = 1, Margin = new Thickness(-4, 2, -4, 8) };
    private readonly DataGrid _table;
    private readonly DataGridTextColumn _readerColumn;
    private readonly Grid _work;
    private readonly List<ReaderView> _views = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private string _chipKey = "";

    public ClientMainWindow()
    {
        Title = "YBT Client";
        // Revizyon 99: pencere çalışma alanına sığar (1366x768 %150 ölçekte 910x480 DIP); içerik pencere boyutuyla ölçeklenir.
        var work = SystemParameters.WorkArea;
        Width = Math.Min(1180, work.Width);
        Height = Math.Min(860, work.Height);
        MinWidth = Math.Min(640, work.Width);
        MinHeight = Math.Min(460, work.Height);
        Background = B("BgBrush");
        Foreground = B("TextBrush");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _race.Foreground = B("TextBrush");
        _distances.Foreground = B("TextBrush");
        _points.Foreground = B("AccentBrush");
        _computer.Foreground = B("MutedBrush");
        _waiting.Foreground = B("AccentBrush");
        _notice.Foreground = B("TextBrush");

        // ---- logo + görev
        var head = new DockPanel();
        var logo = new Image { Source = AppIcon.Frame(256), Width = 104, Height = 104, Margin = new Thickness(0, 0, 22, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(logo, Dock.Left);
        head.Children.Add(logo);
        var task = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var t in new[] { _race, _distances, _points, _computer, _server, _lastTransfer, _notice }) task.Children.Add(t);
        head.Children.Add(task);

        // ---- dört sayaç (Revizyon 99): aynı satırda eşit genişlik; başlık ve sayı kutuya sığacak kadar küçülür (kesilmez, kaydırma çubuğu yok).
        var counters = _counters;
        counters.Children.Add(Counter("OKUNAN CHİP", "count:read", "TextBrush"));
        counters.Children.Add(Counter("AKTARILAN", "count:sent", "TextBrush"));
        counters.Children.Add(Counter("BEKLEYEN", "count:pending", "TextBrush"));
        counters.Children.Add(Counter("GEÇEN SPORCU", "count:passed", "InfoBrush", _passedNote));

        // ---- son chip okumaları
        _table = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, Tag = "chips", HeadersVisibility = DataGridHeadersVisibility.Column, FontSize = 18, RowHeight = 34,
            CanUserSortColumns = false, SelectionMode = DataGridSelectionMode.Single, MinHeight = 150,
        };
        DataGridTextColumn Col(string header, string path, double stars)
        {
            var c = new DataGridTextColumn { Header = header, Binding = new System.Windows.Data.Binding(path), Width = new DataGridLength(stars, DataGridLengthUnitType.Star) };
            _table.Columns.Add(c);
            return c;
        }
        Col("Sıra no", nameof(ChipRowView.No), 0.8);
        Col("Chip no", nameof(ChipRowView.Chip), 1.8);
        Col("Geçiş saati", nameof(ChipRowView.Time), 1.4);
        _readerColumn = Col("Reader", nameof(ChipRowView.Reader), 1.3);
        var transfer = Col("Aktarım durumu", nameof(ChipRowView.Transfer), 1.5);
        // Revizyon 92: yeşil = aktarıldı, turuncu = bekliyor, kırmızı = aktarım hatası.
        var transferStyle = new Style(typeof(TextBlock));
        transferStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(nameof(ChipRowView.TransferBrush))));
        transferStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
        transfer.ElementStyle = transferStyle;
        GridLook.Apply(_table);

        var body = new Grid { Margin = new Thickness(22, 16, 22, 16) };
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 150 });
        void Put(UIElement e, int row)
        {
            Grid.SetRow(e, row);
            body.Children.Add(e);
        }
        Put(head, 0);
        // Çok reader'da kartlar ekranı doldurmasın: kendi içinde kayar, tablo görünür kalır.
        var readersScroll = new ScrollViewer { Content = _readers, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = 430 };
        Put(readersScroll, 1);
        Put(counters, 2);
        Put(_table, 3);
        // Revizyon 99: üst bölüm (görev, reader kartları, sayaçlar) pencere boyutuna göre ölçeklenir; canlı chip tablosu kalan bütün alanı kullanır.
        head.LayoutTransform = _topScale;
        readersScroll.LayoutTransform = _topScale;
        counters.LayoutTransform = _topScale;
        SizeChanged += (_, _) => Rescale();
        _work = body;

        var root = new Grid();
        root.Children.Add(body);
        _pair.FontSize = 24;
        _pair.FontWeight = FontWeights.Bold;
        _pair.Padding = new Thickness(28, 12, 28, 12);
        _pair.Margin = new Thickness(0, 24, 0, 0);
        _pair.HorizontalAlignment = HorizontalAlignment.Center;
        _pair.Click += (_, _) => OpenWizard(pairing: true);
        var center = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        center.Children.Add(_waiting);
        center.Children.Add(_pair);
        root.Children.Add(center);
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
        // Teknik personel: ilk kurulum / eşleştirme penceresi (değişiklikler Windows yönetici izni ister).
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.K || Keyboard.Modifiers != (ModifierKeys.Control | ModifierKeys.Shift)) return;
            e.Handled = true;
            OpenWizard();
        };
        Render();
        WindowFrame.Apply(this);
    }

    internal TextBlock Race => _race;
    internal TextBlock Distances => _distances;
    internal TextBlock Points => _points;
    internal TextBlock Computer => _computer;
    internal TextBlock Notice => _notice;
    internal TextBlock Server => _server;
    internal TextBlock LastTransfer => _lastTransfer;
    internal TextBlock Waiting => _waiting;
    internal Button PairButton => _pair;
    internal bool WorkVisible => _work.Visibility == Visibility.Visible;
    internal IReadOnlyDictionary<string, TextBlock> Boxes => _boxes;
    internal IReadOnlyDictionary<string, Border> CounterBorders => _counterBorders;
    internal TextBlock PassedNote => _passedNote;
    internal double TopScale => _topScale.ScaleX;
    internal IReadOnlyList<ReaderView> Views => _views;
    internal DataGrid Table => _table;

    /// <summary>Son "Zamanı Eşitle" hatası (tanılamada pencere açılmaz).</summary>
    internal string? LastSyncError { get; private set; }

    /// <summary>
    /// Revizyon 99: sayaç kutusu — başlık ve sayı <see cref="Viewbox"/> içinde (yalnızca KÜÇÜLÜR: dar pencerede kesilmez, geniş ekranda büyük kalır).
    /// Genişlik sabit değil: dört kutu <see cref="UniformGrid"/> ile eşit paylaşır.
    /// </summary>
    private Border Counter(string title, string tag, string valueBrush, TextBlock? note = null)
    {
        var value = new TextBlock { Text = "—", FontSize = 58, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Foreground = B(valueBrush), Tag = tag };
        _boxes[tag] = value;
        var p = new StackPanel();
        p.Children.Add(new Viewbox
        {
            StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.Bold, Foreground = B("AccentBrush") },
        });
        p.Children.Add(new Viewbox { StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Center, Child = value });
        if (note is not null)
        {
            note.Foreground = B("MutedBrush");
            p.Children.Add(note);
        }
        var border = new Border
        {
            Background = B("PanelBrush"), BorderBrush = B("BorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(4, 0, 4, 0), Child = p, Tag = "counter:" + tag,
        };
        _counterBorders[tag] = border;
        return border;
    }

    /// <summary>Revizyon 99: üst bölüm ölçeği — pencere yüksekliği ve genişliğiyle (küçük ekranda küçülür, büyük ekranda uzaktan okunur).</summary>
    internal void Rescale()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        double k = Math.Clamp(Math.Min(ActualHeight / 860.0, ActualWidth / 1180.0), 0.55, 1.6);
        _topScale.ScaleX = _topScale.ScaleY = k;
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

    internal void Render()
    {
        var c = App.Agent;
        var s = c.Status;
        bool live = c.Error is null && s is not null;
        bool paired = s?.PairingState == nameof(PairingStateKind.Paired);

        // Eşleştirilmemiş (ya da eşleştirmesi kaldırılmış) bilgisayar: yalnızca bekleme iletisi ve "Cihazı Eşleştir".
        bool noAgent = s is null;
        bool waiting = !noAgent && !paired;
        _waiting.Text = !noAgent ? WaitingText : c.Error is null ? "YBT Agent'a bağlanılıyor…" : "YBT Agent çalışmıyor";
        _waiting.Visibility = waiting || noAgent ? Visibility.Visible : Visibility.Collapsed;
        _pair.Visibility = waiting ? Visibility.Visible : Visibility.Collapsed;
        _work.Visibility = waiting || noAgent ? Visibility.Collapsed : Visibility.Visible;
        if (waiting || s is null) return;

        var task = s.Task;
        _race.Text = task?.RaceName ?? "Etkin yarış bekleniyor";
        _distances.Text = task is null ? "" : string.Join(" / ", task.Distances);
        _points.Text = task is null ? "" : string.Join(Environment.NewLine, task.Points);
        _distances.Visibility = _distances.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _points.Visibility = _points.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _computer.Text = s.CentralComputerName ?? "";
        _computer.Foreground = B("MutedBrush");
        bool serverOnline = live && s.Heartbeat is { Online: true };
        _server.Text = serverOnline ? "Merkezi sunucu: BAĞLI" : "Merkezi sunucuya ulaşılamıyor";
        _server.Foreground = B(serverOnline ? "GreenBrush" : "RedBrush");
        _lastTransfer.Text = "Son başarılı aktarım: " + (s.LastTransferUtc is { } lt ? lt.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture) : "—")
            + (s.TransferMessage is { Length: > 0 } tm && !serverOnline ? "  ·  " + tm : "");
        _lastTransfer.Foreground = B("MutedBrush");

        bool anyReader = s.Readers.Any(r => r.Connected);
        string notice = !live ? "YBT Agent'a ulaşılamıyor — güncel durum alınamıyor."
            : !serverOnline && anyReader ? "Reader bağlı ancak merkezi sunucuya ulaşılamıyor — okumalar bu bilgisayarda kaydediliyor, bağlantı gelince kendiliğinden aktarılacak."
            : !serverOnline ? "Merkezi sunucuya ulaşılamıyor — okumalar bu bilgisayarda kaydedilmeye devam ediyor."
            : "";
        _notice.Text = notice;
        _notice.Visibility = notice.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        // Agent'a ulaşılamıyorsa son bilinen renk GÖSTERİLMEZ: güncel durum yok → siyah.
        var cards = live ? s.Readers : [.. s.Readers.Select(Unknown)];
        if (!_views.Select(v => v.Uid).SequenceEqual(cards.Select(x => x.DeviceUid)))
        {
            _views.Clear();
            _readers.Children.Clear();
            foreach (var card in cards)
            {
                var v = new ReaderView(card.DeviceUid, SyncAsync);
                _views.Add(v);
                _readers.Children.Add(v.Root);
            }
        }
        for (int i = 0; i < cards.Count; i++) _views[i].Update(cards[i]);

        // Revizyon 92: gerçek yerel veritabanı sayımı (etkin yarış + deneme): okunan = aktarılan + bekleyen.
        _boxes["count:read"].Text = s.ChipCount.ToString("N0");
        _boxes["count:sent"].Text = s.TransferImplemented ? s.SentCount.ToString("N0") : "—";
        _boxes["count:pending"].Text = s.TransferImplemented ? s.PendingCount.ToString("N0") : "—";
        _boxes["count:pending"].Foreground = B(s.TransferImplemented && s.RejectedCount > 0 ? "RedBrush" : s.TransferImplemented && s.PendingCount > 0 ? "AmberBrush" : "TextBrush");
        // GEÇEN SPORCU — tekil sporcu (okunan chip değil; Client hesaplamaz). Revizyon 103: Agent'ın yerel sayımı (bu bilgisayarın okumaları + merkezden
        // alınan chip listesi; internet kesilse de sürer); yerel sayım yoksa Revizyon 99'daki merkez değeri (YBT.exe'nin doğrulanmış geçişleri).
        _boxes["count:passed"].Text = s.PassedAthletes is int pa ? pa.ToString("N0") : "—";
        bool local = s.PassedSource == "yerel";
        string passedNote = s.Task is null ? ""
            : local ? s.PassedNote
            : s.PassedAthletes is null ? string.Join(" · ", new[] { s.PassedNote, "Merkezden doğrulanmış sayı bekleniyor" }.Where(x => x.Length > 0))
            : !s.PassedCurrent ? "Güncel değil — son doğrulama " + (s.PassedAsOfUtc is { } pt ? pt.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture) : "—")
            : "";
        _passedNote.Text = passedNote;
        _passedNote.Visibility = passedNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _passedNote.Foreground = B(local ? (s.PassedNoteWarn ? "AmberBrush" : "MutedBrush") : s.PassedAthletes is not null && !s.PassedCurrent ? "AmberBrush" : "MutedBrush");
        _counterBorders["count:passed"].ToolTip = s.PassedItems.Count == 0 ? null
            : string.Join(Environment.NewLine, s.PassedItems.Select(i => $"{i.Distance} · {i.Point} ({RoleText(i.Role)}) · deneme {i.Attempt}: {(i.Count is int c ? c.ToString("N0") : "sayılamadı")}"));

        _readerColumn.Visibility = s.Readers.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        string key = $"{s.Task?.RaceUid}|{s.Attempt}|{s.ChipCount}|{s.SentCount}|{s.RejectedCount}|{s.LastChips.FirstOrDefault()?.Chip}|{string.Join(",", s.Readers.Select(r => r.Name))}";
        if (key != _chipKey)
        {
            _chipKey = key;
            var names = s.Readers.ToDictionary(r => r.DeviceUid, r => r.Name, StringComparer.OrdinalIgnoreCase);
            _table.ItemsSource = s.LastChips.Select(x =>
            {
                var (text, brush) = TransferText(x.Transfer);
                return new ChipRowView(x.No, x.Chip, TimeOf(x.ReaderTime), names.GetValueOrDefault(x.ReaderKey, "—"), text, B(brush));
            }).ToList();
        }
    }

    private static string RoleText(string role) => role switch { "start" => "START", "finish" => "FINISH", _ => "ara nokta" };

    private static ReaderCard Unknown(ReaderCard r) => r with
    {
        Color = ReaderStatusStandard.Code(ReaderLightColor.Black), Connected = false, ClockVerified = false, ConnectionText = "Durum alınamıyor",
        StatusText = "DURUM ALINAMIYOR", ReaderClock = null, NtpClock = null, NeedsSync = false, CanSync = false, Syncing = false, DriftMs = null,
        SyncBlockedReason = null, SyncError = null,
    };

    /// <summary>Reader'ın ürettiği orijinal zamanın saat kısmı (değiştirilmez).</summary>
    private static string TimeOf(string readerTime)
    {
        int space = readerTime.IndexOf(' ', StringComparison.Ordinal);
        return space >= 0 ? readerTime[(space + 1)..] : readerTime;
    }

    private async Task SyncAsync(ReaderView view)
    {
        view.BeginSync();
        LastSyncError = null;
        try
        {
            var r = await App.Agent.SyncReaderAsync(view.Uid);
            if (!r.Ok) ShowSyncError(view, r.Error ?? "Reader saati eşitlenemedi.");
            await App.Agent.RefreshAsync();
        }
        catch (Exception ex)
        {
            App.Log.Error("Zamanı Eşitle", ex);
            ShowSyncError(view, "Reader saati eşitlenemedi (YBT Agent'a ulaşılamadı).");
        }
        finally
        {
            view.EndSync();
            Render();   // eşitleme bitince kart hemen güncel durumu gösterir (yeşilse düğme kalkar)
        }
    }

    /// <summary>Revizyon 99: eşitleme hatası reader KARTINDA gösterilir (standart beyaz Windows penceresi açılmaz); kart kırmızı kalır, yeniden denenebilir.</summary>
    private void ShowSyncError(ReaderView view, string message)
    {
        App.Log.Warn("Zamanı Eşitle: " + message);
        LastSyncError = message;
        view.LocalError = message;
    }

    /// <summary>İlk kurulum / eşleştirme sihirbazı (tek pencere). <paramref name="pairing"/>: doğrudan eşleştirme adımı.</summary>
    internal void OpenWizard(bool pairing = false)
    {
        if (Application.Current.Windows.OfType<SetupWizardWindow>().FirstOrDefault() is { } open)
        {
            if (pairing) open.GoToPairing();
            open.Activate();
            return;
        }
        var w = new SetupWizardWindow();
        if (IsVisible) w.Owner = this;
        if (pairing) w.GoToPairing();
        w.Closed += async (_, _) => await SafeRefreshAsync();
        w.Show();
    }

    // ------------------------------------------------------------------ sihirbazla ortak metinler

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
        if (h is null) return "Henüz denenmedi";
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

    /// <summary>Eşleştirme durumu metni (Agent'ın gerçek durumundan; eşleştirilmemişte HER ZAMAN "Eşleştirilmedi" ile başlar).</summary>
    /// <summary>Revizyon 92: okumanın merkeze aktarım durumu (yerel <c>transfer_state</c>).</summary>
    internal static (string Text, string Brush) TransferText(string state) => state switch
    {
        TransferStates.Sent => ("Aktarıldı", "GreenBrush"),
        TransferStates.Rejected => ("Aktarım hatası", "RedBrush"),
        _ => ("Bekliyor", "AmberBrush"),
    };

    internal static (string Text, string Brush) PairingText(AgentStatus? s)
    {
        if (s is null) return ("Bilinmiyor (Agent'a bağlanılamadı)", "MutedBrush");
        return s.PairingState switch
        {
            "Paired" => ($"Eşleştirildi — merkezi bilgisayar \"{s.CentralComputerName}\" ({s.PairedUtc?.ToLocalTime():dd.MM.yyyy HH:mm})", "GreenBrush"),
            "Revoked" => ("Eşleştirilmedi — eşleştirme merkezi sunucuda kaldırıldı; yeni kodla yeniden eşleştirin", "RedBrush"),
            "ServerChanged" => ("Eşleştirilmedi — " + (s.PairingMessage ?? "eşleştirme başka sunucu adresi için"), "AmberBrush"),
            "KeyMissing" => ("Eşleştirilmedi — " + (s.PairingMessage ?? "cihaz anahtarı okunamıyor"), "RedBrush"),
            _ => ("Eşleştirilmedi" + (s.PairingMessage is { } m ? " — " + m : " — Web Admin'den kod alıp bu pencereden eşleştirin"), "AmberBrush"),
        };
    }
}

/// <summary>Son chip okumaları satırı. Revizyon 92: aktarım durumu rengiyle.</summary>
internal sealed record ChipRowView(long No, string Chip, string Time, string Reader, string Transfer, Brush? TransferBrush = null);

/// <summary>
/// Tek reader kartı (yeniden kurulmadan güncellenir; düğme odağı kaybolmaz). Revizyon 99: iki saat AYNI andan ve onda bir saniyeyle, aralarındaki
/// gerçek fark (ölçüm belirsizliğiyle) ayrı satırda; "ZAMANI EŞİTLE" yalnızca zaman eşit değil / doğrulanamadıysa görünür, engel varsa PASİF ve nedeni
/// yazılı, eşitleme sürerken "ZAMAN EŞİTLENİYOR…", hata kartın üzerinde.
/// </summary>
internal sealed class ReaderView
{
    private readonly Ellipse _light = new() { Width = 26, Height = 26, StrokeThickness = 1.5, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _name = new() { FontSize = 24, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _ip = new() { FontSize = 17 };
    private readonly TextBlock _connection = new() { FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _clock = new() { FontSize = 28, FontWeight = FontWeights.Bold, FontFamily = new FontFamily("Consolas") };
    private readonly TextBlock _ntp = new() { FontSize = 28, FontWeight = FontWeights.Bold, FontFamily = new FontFamily("Consolas") };
    private readonly TextBlock _diff = new() { FontSize = 15, Margin = new Thickness(0, 4, 0, 0), Tag = "clock:diff" };
    private readonly TextBlock _status = new() { FontSize = 18, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _syncNote = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Tag = "sync:note", Visibility = Visibility.Collapsed };
    // Revizyon 106: kontrol portunda başka program görüldü (Agent'ın ortak saat servisinden); renk standardına KARIŞMAZ, ayrı turuncu satır.
    private readonly TextBlock _foreign = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Tag = "reader:foreign", Visibility = Visibility.Collapsed };
    private readonly Button _sync;
    private bool _localSyncing;

    public ReaderView(string uid, Func<ReaderView, Task> sync)
    {
        Uid = uid;
        _sync = UiKit.Button(SyncText, "sync:" + uid, primary: true);
        _sync.FontSize = 24;
        _sync.FontWeight = FontWeights.Bold;
        _sync.Padding = new Thickness(18, 10, 18, 10);
        _sync.Margin = new Thickness(0, 10, 0, 0);
        _sync.HorizontalAlignment = HorizontalAlignment.Stretch;
        _sync.Click += async (_, _) => await sync(this);

        var top = new StackPanel { Orientation = Orientation.Horizontal };
        top.Children.Add(_light);
        top.Children.Add(_name);
        var clocks = new UniformGrid { Columns = 2, Margin = new Thickness(0, 10, 0, 0) };
        clocks.Children.Add(Clock("READER SAATİ", _clock));
        clocks.Children.Add(Clock("NTP SAATİ (UTC+03)", _ntp));
        var p = new StackPanel();
        p.Children.Add(top);
        p.Children.Add(_ip);
        p.Children.Add(_connection);
        p.Children.Add(clocks);
        p.Children.Add(_diff);
        p.Children.Add(_status);
        p.Children.Add(_sync);
        p.Children.Add(_syncNote);
        p.Children.Add(_foreign);
        Root = new Border
        {
            Background = B("PanelBrush"), BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(10), Padding = new Thickness(18, 14, 18, 14),
            Margin = new Thickness(0, 0, 14, 12), Width = 430, Child = p, Tag = "reader:" + uid,
        };
    }

    public const string SyncText = "ZAMANI EŞİTLE";
    public const string SyncingText = "ZAMAN EŞİTLENİYOR…";

    public string Uid { get; }
    public Border Root { get; }
    internal Ellipse Light => _light;
    internal TextBlock ClockText => _clock;
    internal TextBlock NtpText => _ntp;
    internal TextBlock Diff => _diff;
    internal TextBlock Status => _status;
    internal TextBlock SyncNote => _syncNote;
    internal TextBlock ForeignNote => _foreign;
    internal TextBlock Connection => _connection;
    internal TextBlock Name => _name;
    internal Button Sync => _sync;

    /// <summary>Agent'a ulaşılamadığı için Agent'ın kaydedemediği eşitleme hatası (kart yeşile dönünce silinir).</summary>
    internal string? LocalError { get; set; }

    internal void BeginSync()
    {
        _localSyncing = true;
        LocalError = null;
        _sync.IsEnabled = false;
        _sync.Content = SyncingText;
    }

    internal void EndSync() => _localSyncing = false;

    private static StackPanel Clock(string label, TextBlock value)
    {
        var p = new StackPanel();
        p.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = B("MutedBrush") });
        p.Children.Add(value);
        return p;
    }

    /// <summary>Saat gösterimi: onda bir saniye KESİLEREK (yuvarlanmaz) — iki saat aynı andan hesaplandığından fark satırıyla tutarlıdır.</summary>
    internal static string ClockShown(DateTime? t) => t is DateTime v
        ? v.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "." + (v.Millisecond / 100).ToString(CultureInfo.InvariantCulture)
        : "--:--:--.-";

    /// <summary>Gerçek fark metni (reader − NTP, ölçüm belirsizliğiyle).</summary>
    internal static string DiffShown(double? driftMs, double? uncertaintyMs) => driftMs is double d
        ? "Fark (reader − NTP): " + (d >= 0 ? "+" : "−") + Math.Abs(d / 1000.0).ToString("0.000", CultureInfo.GetCultureInfo("tr-TR")) + " sn"
          + (uncertaintyMs is double u ? " (±" + (u / 1000.0).ToString("0.000", CultureInfo.GetCultureInfo("tr-TR")) + " sn)" : "")
        : "";

    public void Update(ReaderCard r)
    {
        var color = ReaderStatusStandard.Parse(r.Color);
        Brush fill = B(color switch { ReaderLightColor.Green => "ReaderGreenBrush", ReaderLightColor.Red => "ReaderRedBrush", _ => "ReaderBlackBrush" });
        Brush edge = color == ReaderLightColor.Black ? B("ReaderOutlineBrush") : fill;
        // Siyah yazı koyu zeminde okunmaz: siyah durumda yazılar açık renkte, gösterge siyah + açık çerçeve.
        Brush text = color == ReaderLightColor.Black ? B("TextBrush") : fill;
        _light.Fill = fill;
        _light.Stroke = B("ReaderOutlineBrush");
        Root.BorderBrush = edge;
        _name.Text = r.Name;
        _name.Foreground = B("TextBrush");
        _ip.Text = r.Ip.Length > 0 ? r.Ip : "IP adresi yok";
        _ip.Foreground = B("MutedBrush");
        _connection.Text = r.ConnectionText;
        _connection.Foreground = text;
        _clock.Text = r.ReaderClock is null ? "--:--:--" : ClockShown(r.ReaderClock);
        _clock.Foreground = text;
        _ntp.Text = r.NtpClock is null ? "--:--:--" : ClockShown(r.NtpClock);
        _ntp.Foreground = B("TextBrush");
        _diff.Text = r.Connected ? DiffShown(r.DriftMs, r.UncertaintyMs) : "";
        _diff.Foreground = B("MutedBrush");
        _diff.Visibility = _diff.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _status.Text = r.StatusText;
        _status.Foreground = text;
        if (r.ClockVerified) LocalError = null;
        bool syncing = r.Syncing || _localSyncing;
        _sync.Visibility = r.NeedsSync || syncing ? Visibility.Visible : Visibility.Collapsed;
        _sync.IsEnabled = r.CanSync && !syncing;
        _sync.Content = syncing ? SyncingText : SyncText;
        string note = syncing ? "" : r.SyncBlockedReason ?? r.SyncError ?? LocalError ?? "";
        _syncNote.Text = r.NeedsSync || note.Length > 0 && !r.ClockVerified ? note : "";
        _syncNote.Visibility = _syncNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _syncNote.Foreground = B(r.SyncBlockedReason is not null ? "AmberBrush" : "RedBrush");
        _foreign.Text = r.ForeignControl ?? "";
        _foreign.Visibility = _foreign.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _foreign.Foreground = B("AmberBrush");
    }
}
