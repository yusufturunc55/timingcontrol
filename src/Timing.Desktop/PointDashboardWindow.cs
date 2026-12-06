using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Timing.App;
using Timing.Protocol;
using Timing.Reader;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>Nokta dashboard'undaki bir alt kaynak satırı (reader kaydı ya da ham veri dosyası kaynağı).</summary>
public sealed class PointSourceRow(ReaderRuntime runtime) : ObservableObject
{
    private string _name = "", _kind = "", _file = "", _ipico = "", _ip = "", _port = "", _pc = "", _state = "", _raw = "", _reads = "", _chips = "", _last = "", _stateTip = "";
    private Brush _stateBrush = Brushes.Gray;

    public ReaderRuntime Runtime { get; } = runtime;
    public string Id => Runtime.Config.Id.ToString(CultureInfo.InvariantCulture);
    public string Name { get => _name; private set => Set(ref _name, value); }
    public string Kind { get => _kind; private set => Set(ref _kind, value); }
    public string File { get => _file; private set => Set(ref _file, value); }
    public string Ipico { get => _ipico; private set => Set(ref _ipico, value); }
    public string Ip { get => _ip; private set => Set(ref _ip, value); }
    public string Port { get => _port; private set => Set(ref _port, value); }
    public string Pc { get => _pc; private set => Set(ref _pc, value); }
    public string State { get => _state; private set => Set(ref _state, value); }
    public Brush StateBrush { get => _stateBrush; private set => Set(ref _stateBrush, value); }
    public string StateTip { get => _stateTip; private set => Set(ref _stateTip, value); }
    public string Raw { get => _raw; private set => Set(ref _raw, value); }
    public string Reads { get => _reads; private set => Set(ref _reads, value); }
    public string Chips { get => _chips; private set => Set(ref _chips, value); }
    public string Last { get => _last; private set => Set(ref _last, value); }

    public void Update(EventRuntime rt)
    {
        bool sim = rt.DataClass == DataClass.Sim;
        var c = Runtime.Config;
        var kind = EventRuntime.SourceKindOf(c);
        bool live = sim || kind == ReaderSourceKind.LiveReader;
        Name = EventRuntime.DisplayName(c);
        Kind = sim ? ReaderGroupText.L("Sanal reader (simülasyon)", "Virtual reader (simulation)") : ReaderGroupText.SourceLabel(kind);
        var (file, ipico) = ReaderGroupText.FileOf(c);
        File = file.Length > 0 ? file : "—";
        Ipico = ipico.Length > 0 ? ipico : "—";
        Ip = sim ? ReaderGroupText.L("sanal", "virtual") : EventRuntime.KnownHost(c) ?? "—";
        Port = sim ? "—" : EventRuntime.KnownPort(c)?.ToString(CultureInfo.InvariantCulture) ?? "—";
        Pc = rt.IsMainMachineReader(c) ? ReaderGroupText.L("Ana Makine", "Main PC") : c.ComputerName.Length > 0 ? c.ComputerName : "—";
        (State, StateBrush, StateTip) = live
            ? OpsStatus.Reader(Runtime, sim)
            : (ReaderGroupText.L("Dosya kaynağı", "File source"), Theme.Brush("MutedBrush"),
               ReaderGroupText.L("Ham veri dosyasından okundu; bağlantı yok, Online gösterilmez. Cihaz kimliği: ", "Read from a raw data file; no connection. Device id: ") + c.DeviceId);
        var s = rt.GetReaderStats(Runtime);
        Raw = s.RawRows.ToString("N0", CultureInfo.CurrentCulture);
        Reads = s.DistinctReads.ToString("N0", CultureInfo.CurrentCulture);
        Chips = s.DistinctChips.ToString("N0", CultureInfo.CurrentCulture);
        Last = ReaderGroupText.LastRead(s.LastReaderTime, rt.Now);
    }
}

/// <summary>
/// Revizyon 25: ölçüm noktası dashboard'u (ör. Finish). Reader Yönetimi'nde tek satır olan noktanın alt kaynakları — fiziksel reader'lar,
/// IPICO reader numaraları (R01 / R02), ham veri dosyaları — burada ayrı ayrı görünür. Üstte noktanın birleşik, mükerrersiz okuma özeti.
/// Program cihazlara komut göndermez; yalnızca kayıtları gösterir.
/// </summary>
public sealed class PointDashboardWindow : OpsWindow
{
    private readonly string _key;
    private readonly ObservableCollection<PointSourceRow> _rows = [];
    private readonly DataGrid _grid = NewGrid();
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };

    public PointDashboardWindow(MainWindow main, string groupKey)
        : base(main, L("Nokta Dashboard", "Point Dashboard"), 1300, 520, TimeSpan.FromSeconds(2))
    {
        _key = groupKey;
        _grid.ItemsSource = _rows;
        _grid.RowHeight = 30;
        _grid.Columns.Add(TextColumn("ID", "Id", 44, mono: true));
        _grid.Columns.Add(TextColumn(L("KAYIT", "RECORD"), "Name", 170));
        _grid.Columns.Add(TextColumn(L("VERİ KAYNAĞI", "DATA SOURCE"), "Kind", 210));
        _grid.Columns.Add(TextColumn(L("DOSYA", "FILE"), "File", 170));
        _grid.Columns.Add(TextColumn("IPICO", "Ipico", 54, mono: true));
        _grid.Columns.Add(TextColumn("READER IP", "Ip", 100, mono: true));
        _grid.Columns.Add(TextColumn("PORT", "Port", 54, mono: true));
        _grid.Columns.Add(TextColumn(L("BİLGİSAYAR", "COMPUTER"), "Pc", 100));
        _grid.Columns.Add(StatusColumn(L("DURUM", "STATUS"), "State", "StateBrush", "StateTip", 120));
        _grid.Columns.Add(TextColumn(L("HAM SATIR", "RAW ROWS"), "Raw", 80, mono: true));
        _grid.Columns.Add(TextColumn(L("OKUMA", "READS"), "Reads", 80, mono: true));
        _grid.Columns.Add(TextColumn(L("CHIP", "CHIPS"), "Chips", 64, mono: true));
        _grid.Columns.Add(TextColumn(L("SON CHIP GEÇİŞİ", "LAST CHIP PASS"), "Last", double.NaN, mono: true));
        _grid.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(_grid, d) is DataGridRow { Item: PointSourceRow row }
                && (Sim || EventRuntime.SourceKindOf(row.Runtime.Config) == ReaderSourceKind.LiveReader))
            {
                OpsWindows.ShowReaderDashboard(Main, row.Runtime.Config.Id);
            }
        };
        var body = new DockPanel();
        DockPanel.SetDock(_summary, Dock.Top);
        body.Children.Add(_summary);
        body.Children.Add(_grid);
        SetLayout("", null, body);
    }

    protected override void OnBind(EventRuntime rt) => _rows.Clear();

    protected override void OnUnbind(EventRuntime rt) => _rows.Clear();

    protected override void OnTick()
    {
        if (Rt is not { } rt || rt.GetReaderGroups().FirstOrDefault(g => g.Key == _key) is not { } group)
        {
            _rows.Clear();
            _summary.Text = L("Nokta bulunamadı ya da yarış açık değil.", "Point not found or no event open.");
            return;
        }
        Title = $"{group.Name} — {L("Nokta Dashboard", "Point Dashboard")} — YBT";
        if (_rows.Count != group.Members.Count || _rows.Where((r, i) => !ReferenceEquals(r.Runtime, group.Members[i])).Any())
        {
            _rows.Clear();
            foreach (var m in group.Members) _rows.Add(new PointSourceRow(m));
        }
        foreach (var r in _rows) r.Update(rt);
        var s = rt.GetGroupStats(group);
        int physical = Sim ? group.Members.Count : group.Physical.Count;
        _summary.Text = L(
            $"{group.Name}: {group.Members.Count} kaynak kaydı ({physical} fiziksel reader). Mükerrersiz chip okuması {s.DistinctReads:N0} · ham satır {s.RawRows:N0} · " +
            $"benzersiz chip {s.DistinctChips:N0} (sporcu / finish sayısı değildir) · son gerçek chip geçişi {ReaderGroupText.LastRead(s.LastReaderTime, rt.Now)}.",
            $"{group.Name}: {group.Members.Count} source records ({physical} physical readers). Distinct chip reads {s.DistinctReads:N0} · raw rows {s.RawRows:N0} · " +
            $"distinct chips {s.DistinctChips:N0} (not the athlete / finisher count) · last real chip pass {ReaderGroupText.LastRead(s.LastReaderTime, rt.Now)}.");
        StatusText.Text = L("Ham veri dosyası kaynakları ayrı kayıtlardır, fiziksel reader sayılmaz. IP / port / bilgisayar kaynakta yoksa \"—\". Fiziksel reader'ın ayrıntısı için satıra çift tıklayın.",
            "Raw data file sources are separate records and are not counted as physical readers. Unknown IP / port / computer shows \"—\". Double-click a physical reader for its details.");
    }
}
