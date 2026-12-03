using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;

namespace Timing.Desktop;

/// <summary>Reader Yönetimi tablosunun bir satırı (saniyede bir yerinde güncellenir; kaydırma ve seçim korunur).</summary>
public sealed class ReaderManagerRow(ReaderRuntime runtime) : ObservableObject
{
    private string _name = "", _race = "", _point = "", _pcName = "", _pcIp = "", _readerIp = "", _port = "";
    private string _pcStatus = "", _pcTip = "", _readerStatus = "", _readerTip = "", _lastRead = "", _total = "";
    private Brush _pcBrush = Brushes.Gray, _readerBrush = Brushes.Gray;

    public ReaderRuntime Runtime { get; set; } = runtime;
    public int Id => Runtime.Config.Id;
    public string Name { get => _name; private set => Set(ref _name, value); }
    public string Race { get => _race; private set => Set(ref _race, value); }
    public string Point { get => _point; private set => Set(ref _point, value); }
    public string PcName { get => _pcName; private set => Set(ref _pcName, value); }
    public string PcIp { get => _pcIp; private set => Set(ref _pcIp, value); }
    public string ReaderIp { get => _readerIp; private set => Set(ref _readerIp, value); }
    public string Port { get => _port; private set => Set(ref _port, value); }
    public string PcStatus { get => _pcStatus; private set => Set(ref _pcStatus, value); }
    public Brush PcBrush { get => _pcBrush; private set => Set(ref _pcBrush, value); }
    public string PcTip { get => _pcTip; private set => Set(ref _pcTip, value); }
    public string ReaderStatus { get => _readerStatus; private set => Set(ref _readerStatus, value); }
    public Brush ReaderBrush { get => _readerBrush; private set => Set(ref _readerBrush, value); }
    public string ReaderTip { get => _readerTip; private set => Set(ref _readerTip, value); }
    public string LastRead { get => _lastRead; private set => Set(ref _lastRead, value); }
    public string Total { get => _total; private set => Set(ref _total, value); }

    public void Update(EventRuntime rt, MainViewModel vm)
    {
        bool sim = rt.DataClass == DataClass.Sim;
        var c = Runtime.Config;
        Name = c.Name;
        Race = OpsStatus.RaceName(rt, c.RaceId);
        Point = vm.PointName(c.PointId);
        PcName = c.ComputerName.Length > 0 ? c.ComputerName : "—";
        PcIp = c.ComputerIp.Length > 0 ? c.ComputerIp : "—";
        ReaderIp = sim ? (Loc.Instance.Language == "en" ? "virtual" : "sanal") : c.Host.Length > 0 ? c.Host : "—";
        Port = sim || c.Port <= 0 ? "—" : c.Port.ToString(CultureInfo.InvariantCulture);
        (PcStatus, PcBrush, PcTip) = OpsStatus.Computer(c, sim);
        (ReaderStatus, ReaderBrush, ReaderTip) = OpsStatus.Reader(Runtime, sim);
        LastRead = Runtime.LastTagPcUtc is DateTime t ? TimeFormat.ShowClock(vm.ToDisplayZone(t)) : "—";
        Total = Runtime.TagReads.ToString("N0", CultureInfo.CurrentCulture);
    }
}

/// <summary>
/// Reader Yönetimi — bağımsız pencere. 20 reader tek tabloda; bilgisayar ve reader durumları ayrı ayrı izlenir.
/// Program cihazlara komut göndermez; yalnızca dinler.
/// </summary>
public sealed class ReaderManagerWindow : OpsWindow
{
    private readonly ObservableCollection<ReaderManagerRow> _rows = [];
    private readonly DataGrid _grid = NewGrid();
    private readonly TextBlock _summary = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 4), Foreground = Theme.Brush("MutedBrush") };

    public ReaderManagerWindow(MainWindow main)
        : base(main, L("Reader Yönetimi", "Reader Management"), 1500, 760, TimeSpan.FromSeconds(1))
    {
        _grid.ItemsSource = _rows;
        _grid.RowHeight = 32;
        _grid.Columns.Add(TextColumn("ID", "Id", 44, mono: true));
        _grid.Columns.Add(TextColumn(L("READER ADI", "READER NAME"), "Name", 140));
        _grid.Columns.Add(TextColumn(L("ATANAN YARIŞ", "ASSIGNED RACE"), "Race", 110));
        _grid.Columns.Add(TextColumn(L("KM / KONTROL N.", "KM / CHECKPOINT"), "Point", 100));
        _grid.Columns.Add(TextColumn(L("BİLGİSAYAR ADI", "COMPUTER NAME"), "PcName", 120));
        _grid.Columns.Add(TextColumn(L("BİLGİSAYAR IP", "COMPUTER IP"), "PcIp", 105, mono: true));
        _grid.Columns.Add(TextColumn("READER IP", "ReaderIp", 105, mono: true));
        _grid.Columns.Add(TextColumn("PORT", "Port", 62, mono: true));
        _grid.Columns.Add(StatusColumn(L("BİLGİSAYAR DURUMU", "COMPUTER STATUS"), "PcStatus", "PcBrush", "PcTip", 150));
        _grid.Columns.Add(StatusColumn(L("READER DURUMU", "READER STATUS"), "ReaderStatus", "ReaderBrush", "ReaderTip", 125));
        _grid.Columns.Add(TextColumn(L("SON CHIP OKUMA", "LAST CHIP READ"), "LastRead", 125, mono: true));
        _grid.Columns.Add(TextColumn(L("TOPLAM OKUMA", "TOTAL READS"), "Total", 105, mono: true));
        _grid.Columns.Add(IconColumn(L("UZAK", "RDP"), "", "remote",
            L("Uzak masaüstü: henüz geliştirilmedi (Timing Agent / güvenli uzak erişim altyapısı yok). Pasif.",
              "Remote desktop: not developed yet (no Timing Agent / secure remote access). Inactive."), enabled: false));
        _grid.Columns.Add(IconColumn("DASH", "", "dash", L("Reader dashboard'u aç", "Open reader dashboard"), enabled: true));
        _grid.Columns.Add(IconColumn(L("AYAR", "SET"), "", "settings", L("Reader ayarları", "Reader settings"), enabled: true));
        _grid.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnRowButton));
        _grid.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(_grid, d) is DataGridRow { Item: ReaderManagerRow row })
            {
                OpsWindows.ShowReaderDashboard(Main, row.Id);
            }
        };

        var toolbar = new WrapPanel();
        toolbar.Children.Add(ToolbarButton("", L("Genel Dashboard", "Overall Dashboard"), () => OpsWindows.ShowAllDashboard(Main), primary: true));
        toolbar.Children.Add(ToolbarButton("", L("Reader Ekle", "Add Reader"), () =>
        {
            if (Rt is not null) Main.EditReader(null, this);
            OnTick();
        }));
        toolbar.Children.Add(ToolbarButton("", L("Kontrol Noktaları", "Checkpoints"), ShowCheckpointEditor));
        toolbar.Children.Add(ToolbarButton("", L("Tümünü Bağla", "Connect All"), () => Rt?.ConnectAll()));
        toolbar.Children.Add(ToolbarButton("", L("Tümünü Kes", "Disconnect All"), () =>
        {
            if (Rt is { HasActiveReaders: true } rt && FormDialog.Confirm(this, Loc.T("Reader.DisconnectAllConfirm"))) _ = rt.DisconnectAllAsync();
        }));
        toolbar.Children.Add(_summary);

        var legend = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (text, brush) in new[]
                 {
                     ("Online", "GreenBrush"), ("Offline", "RedBrush"), (L("Bağlanıyor", "Connecting"), "AmberBrush"),
                     (L("Henüz yapılandırılmadı / doğrulanamıyor", "Not configured / not verified"), "MutedBrush"),
                 })
        {
            legend.Children.Add(new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = Theme.Brush(brush), Margin = new Thickness(12, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
            legend.Children.Add(new TextBlock { Text = text, Foreground = Theme.Brush("MutedBrush"), VerticalAlignment = VerticalAlignment.Center });
        }
        SetLayout("", toolbar, _grid, legend);
    }

    protected override void OnBind(EventRuntime rt) => _rows.Clear();

    protected override void OnUnbind(EventRuntime rt) => _rows.Clear();

    protected override void OnTick()
    {
        if (Rt is not { } rt)
        {
            _rows.Clear();
            _summary.Text = "";
            StatusText.Text = L("Yarış açık değil.", "No event is open.");
            return;
        }
        var readers = rt.Readers;
        if (readers.Count != _rows.Count || readers.Where((r, i) => !ReferenceEquals(_rows[i].Runtime, r)).Any())
        {
            _rows.Clear();
            foreach (var r in readers) _rows.Add(new ReaderManagerRow(r));
        }
        foreach (var row in _rows) row.Update(rt, Vm);
        int online = readers.Count(r => r.State == ConnectionState.Connected);
        int connecting = readers.Count(r => r.State is ConnectionState.Connecting or ConnectionState.Reconnecting);
        _summary.Text = L($"{readers.Count} reader · {online} online · {connecting} bağlanıyor · {readers.Count - online - connecting} offline",
                          $"{readers.Count} readers · {online} online · {connecting} connecting · {readers.Count - online - connecting} offline");
        StatusText.Foreground = Theme.Brush("MutedBrush");
        StatusText.Text = Sim
            ? L("Simülasyon: reader'lar ve bilgisayar adları sanaldır; IP adresi yoktur.", "Simulation: readers and computer names are virtual; there are no IP addresses.")
            : L("Program yalnızca dinler, reader'lara komut göndermez. Uzak bilgisayar durumu Timing Agent olmadan doğrulanamaz.",
                "The program only listens and sends no commands to readers. Remote computer status cannot be verified without Timing Agent.");
    }

    /// <summary>Tanılama: tablo içeriğini reader çalışma durumlarıyla karşılaştırır.</summary>
    internal string SelfCheck()
    {
        var sb = new System.Text.StringBuilder();
        if (Rt is not { } rt) return "Yarış açık değil.";
        OnTick();
        sb.AppendLine($"Reader satırı: {_rows.Count} (tanımlı: {rt.Readers.Count})");
        sb.AppendLine(_rows.Count == rt.Readers.Count ? "[OK] Tüm reader'lar tabloda." : "[HATA] Reader sayısı tutmuyor.");
        bool falseOnline = _rows.Any(r => r.ReaderStatus.StartsWith("Online", StringComparison.Ordinal) && r.Runtime.State != ConnectionState.Connected);
        sb.AppendLine(!falseOnline ? "[OK] Bağlı olmayan reader Online gösterilmiyor." : "[HATA] Bağlı olmayan reader Online görünüyor!");
        bool pcOnline = _rows.Any(r => r.PcStatus.StartsWith("Online", StringComparison.Ordinal) && !OpsStatus.IsThisComputer(r.Runtime.Config));
        sb.AppendLine(!pcOnline ? "[OK] Doğrulanmamış bilgisayar Online gösterilmiyor." : "[HATA] Doğrulanmamış bilgisayar Online görünüyor!");
        bool totals = _rows.All(r => r.Total == r.Runtime.TagReads.ToString("N0", CultureInfo.CurrentCulture));
        sb.AppendLine(totals ? "[OK] Toplam okuma sayıları güncel." : "[HATA] Toplam okuma sayısı tutmuyor.");
        long db = rt.Readers.Sum(r => rt.Db.CountTagReadsForReader(r.Config.Id));
        long mem = rt.Readers.Sum(r => r.TagReads);
        sb.AppendLine(db == mem ? $"[OK] Reader sayaçları ham kayıtlarla aynı ({mem:N0})." : $"[HATA] Sayaç {mem:N0}, ham kayıt {db:N0}.");
        return sb.ToString();
    }

    private void OnRowButton(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { Tag: string tag, DataContext: ReaderManagerRow row }) return;
        e.Handled = true;
        switch (tag)
        {
            case "dash":
                OpsWindows.ShowReaderDashboard(Main, row.Id);
                break;
            case "settings":
                Run(() =>
                {
                    if (row.Runtime.State != ConnectionState.Disconnected) throw new InvalidOperationException(Loc.T("Reader.BusyEdit"));
                    Main.EditReader(row.Runtime, this);
                    OnTick();
                });
                break;
        }
    }

    // ================================================================== kontrol noktaları
    /// <summary>Kontrol noktaları kullanıcı tarafından tanımlanır (ör. START, 5 KM … 40 KM, FINISH). Sabit liste yoktur.</summary>
    private void ShowCheckpointEditor()
    {
        if (Rt is not { } rt) return;
        var d = new FormDialog(L("Kontrol Noktaları", "Checkpoints"), this, 640, Loc.T("Dlg.Close"), showCancel: false);
        var grid = d.AddElement(new DataGrid
        {
            MaxHeight = 380, MinHeight = 200, SelectionMode = DataGridSelectionMode.Single, AutoGenerateColumns = false, IsReadOnly = true,
            CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
        });
        grid.Columns.Add(TextColumn(L("SIRA", "ORDER"), "Order", 60, mono: true));
        grid.Columns.Add(TextColumn(L("NOKTA ADI", "NAME"), "Name", 160));
        grid.Columns.Add(TextColumn(L("TÜR", "TYPE"), "Kind", 120));
        grid.Columns.Add(TextColumn(L("MESAFE (m)", "DISTANCE (m)"), "Distance", 100, mono: true));
        grid.Columns.Add(TextColumn(L("BAĞLI READER", "READERS"), "Readers", double.NaN));

        List<TimingPoint> Ordered() => [.. rt.Engine.Points.OrderBy(p => p.SortOrder).ThenBy(p => p.Id)];
        void Refresh(int? selectId = null)
        {
            var readers = rt.Readers;
            var list = Ordered().Select((p, i) => new
            {
                p.Id, Order = (i + 1).ToString(CultureInfo.InvariantCulture), p.Name, Kind = KindText(p.Kind),
                Distance = p.DistanceM > 0 ? p.DistanceM.ToString("N0", CultureInfo.CurrentCulture) : "—",
                Readers = string.Join(", ", readers.Where(r => r.Config.PointId == p.Id).Select(r => r.Config.Name)),
            }).ToList();
            grid.ItemsSource = list;
            if (selectId is int id) grid.SelectedItem = list.FirstOrDefault(x => x.Id == id);
        }
        TimingPoint? Selected() =>
            grid.SelectedItem?.GetType().GetProperty("Id")?.GetValue(grid.SelectedItem) is int id ? rt.Engine.Points.FirstOrDefault(p => p.Id == id) : null;

        // Sıra numaralarını 1..n olarak yeniden yazar (eşit sıra değerleri varsa taşıma doğru çalışsın).
        void Normalize(List<TimingPoint> ordered)
        {
            for (int i = 0; i < ordered.Count; i++)
            {
                if (ordered[i].SortOrder != i + 1) rt.SavePoint(ordered[i] with { SortOrder = i + 1 });
            }
        }
        void Move(int delta)
        {
            if (Selected() is not { } p) return;
            Normalize(Ordered());
            var ordered = Ordered();
            int i = ordered.FindIndex(x => x.Id == p.Id);
            int j = i + delta;
            if (i < 0 || j < 0 || j >= ordered.Count) return;
            var a = ordered[i];
            var b = ordered[j];
            rt.SavePoint(a with { SortOrder = b.SortOrder });
            rt.SavePoint(b with { SortOrder = a.SortOrder });
            Refresh(p.Id);
        }

        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        void Add(string text, Action click)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 0) };
            b.Click += (_, _) =>
            {
                try
                {
                    click();
                }
                catch (Exception ex)
                {
                    FormDialog.Error(d, ex.Message);
                }
            };
            buttons.Children.Add(b);
        }
        Add(L("Ekle…", "Add…"), () =>
        {
            if (EditPoint(rt, null, d) is { } saved) Refresh(saved.Id);
        });
        Add(L("Düzenle…", "Edit…"), () =>
        {
            if (Selected() is { } p && EditPoint(rt, p, d) is { } saved) Refresh(saved.Id);
        });
        Add(L("Sil", "Delete"), () =>
        {
            if (Selected() is not { } p) return;
            if (!FormDialog.Confirm(d, L($"\"{p.Name}\" kontrol noktası silinsin mi? Ham okumalar silinmez.", $"Delete checkpoint \"{p.Name}\"? Raw reads are not deleted."))) return;
            if (!rt.DeletePoint(p.Id))
            {
                throw new InvalidOperationException(L("Bu noktaya bağlı reader var. Önce reader'ı başka bir noktaya atayın.", "Readers are assigned to this point. Reassign them first."));
            }
            Refresh();
        });
        Add(L("▲ Yukarı", "▲ Up"), () => Move(-1));
        Add(L("▼ Aşağı", "▼ Down"), () => Move(1));
        d.AddElement(buttons);
        d.AddNote(L("Noktaları yarışınıza göre siz tanımlarsınız (ör. START, 5 KM, 10 KM … FINISH). Tür, sonuç hesabını belirler: START = chip start, FINISH = bitiş, " +
                    "KONTROL NOKTASI = ara süre. Nokta değiştirildiğinde sonuçlar ham okumalardan yeniden hesaplanır; ham okumalar değişmez.",
                    "You define the points for your race (e.g. START, 5 KM, 10 KM … FINISH). The type drives the calculation: START = chip start, FINISH = finish, " +
                    "CHECKPOINT = split. When points change, results are recalculated from raw reads; raw reads never change."));
        Refresh();
        grid.MouseDoubleClick += (_, _) =>
        {
            if (Selected() is { } p && EditPoint(rt, p, d) is { } saved) Refresh(saved.Id);
        };
        d.ShowDialog();
        OnTick();
    }

    private static string KindText(PointKind kind) => kind switch
    {
        PointKind.Start => "START",
        PointKind.Finish => "FINISH",
        _ => L("Kontrol noktası", "Checkpoint"),
    };

    private static TimingPoint? EditPoint(EventRuntime rt, TimingPoint? existing, Window owner)
    {
        var d = new FormDialog(existing is null ? L("Kontrol Noktası Ekle", "Add Checkpoint") : L("Kontrol Noktasını Düzenle", "Edit Checkpoint"), owner, 420, Loc.T("Dlg.Save"));
        var name = d.AddText(L("Nokta adı (ör. 5 KM)", "Point name (e.g. 5 KM)"), existing?.Name ?? "");
        var kind = d.AddCombo(L("Tür", "Type"),
            [("START", (object?)PointKind.Start), (L("Kontrol noktası (ara süre)", "Checkpoint (split)"), PointKind.Checkpoint), ("FINISH", PointKind.Finish)],
            existing?.Kind ?? PointKind.Checkpoint);
        var distance = d.AddText(L("Mesafe (metre, isteğe bağlı)", "Distance (metres, optional)"), (existing?.DistanceM ?? 0).ToString(CultureInfo.InvariantCulture));
        TimingPoint? saved = null;
        d.Validate = () =>
        {
            if (name.Text.Trim().Length == 0) return L("Nokta adı boş olamaz.", "Name cannot be empty.");
            if (!int.TryParse(distance.Text.Trim(), out int m) || m < 0) return L("Mesafe 0 ya da pozitif bir tam sayı olmalı.", "Distance must be 0 or a positive integer.");
            var k = kind.SelectedValue is PointKind pk ? pk : PointKind.Checkpoint;
            if (rt.Engine.Points.Any(p => p.Id != (existing?.Id ?? 0) && string.Equals(p.Name, name.Text.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                return L("Bu adda bir nokta zaten var.", "A point with this name already exists.");
            }
            if (existing is not null)
            {
                saved = rt.SavePoint(existing with { Name = name.Text.Trim(), Kind = k, DistanceM = m });
                return null;
            }
            // Yeni nokta: FINISH ise en sona, değilse ilk FINISH noktasının önüne yerleşir.
            var ordered = rt.Engine.Points.OrderBy(p => p.SortOrder).ThenBy(p => p.Id).ToList();
            int sort;
            var firstFinish = ordered.FindIndex(p => p.Kind == PointKind.Finish);
            if (k == PointKind.Finish || firstFinish < 0)
            {
                sort = ordered.Count + 1;
            }
            else
            {
                sort = firstFinish + 1;
                for (int i = 0; i < ordered.Count; i++)
                {
                    int wanted = i < firstFinish ? i + 1 : i + 2;
                    if (ordered[i].SortOrder != wanted) rt.SavePoint(ordered[i] with { SortOrder = wanted });
                }
            }
            saved = rt.SavePoint(new TimingPoint(0, name.Text.Trim(), k, sort, m));
            return null;
        };
        d.ShowDialog();
        return saved;
    }
}
