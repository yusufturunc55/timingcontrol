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
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Reader Yönetimi tablosunun bir satırı (saniyede bir yerinde güncellenir; kaydırma ve seçim korunur).
/// Revizyon 25: satır bir ölçüm noktası grubudur (<see cref="ReaderGroup"/>): her Finish noktası tek satır (Revizyon 31); dosya kaynakları noktanın satırında
/// toplanır. Bilinmeyen IP / port / bilgisayar "—"; toplam okuma mükerrersiz; son chip okuma gerçek geçiş (reader) zamanı.
/// </summary>
public sealed class ReaderManagerRow(ReaderGroup group) : ObservableObject
{
    private string _name = "", _race = "", _point = "", _pcName = "", _pcIp = "", _readerIp = "", _port = "";
    private string _pcStatus = "", _pcTip = "", _readerStatus = "", _readerTip = "", _lastRead = "", _total = "", _totalTip = "", _nameTip = "";
    private Brush _pcBrush = Brushes.Gray, _readerBrush = Brushes.Gray;

    public ReaderGroup Group { get; set; } = group;
    /// <summary>Bağlantı / ayar için fiziksel reader (yalnızca dosya kaynağıysa null).</summary>
    public ReaderRuntime? Runtime => Group.Primary;
    public string Id => Group.Primary?.Config.Id.ToString(CultureInfo.InvariantCulture) ?? "—";
    public string Name { get => _name; private set => Set(ref _name, value); }
    public string NameTip { get => _nameTip; private set => Set(ref _nameTip, value); }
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
    public string TotalTip { get => _totalTip; private set => Set(ref _totalTip, value); }

    public void Update(EventRuntime rt, MainViewModel vm)
    {
        bool sim = rt.DataClass == DataClass.Sim;
        var g = Group;
        var primary = g.Primary;
        Name = g.Name;
        NameTip = ReaderGroupText.SourcesTip(g, sim);
        int raceId = primary?.Config.RaceId ?? g.Members[0].Config.RaceId;
        // Revizyon 44: kayıtta mesafe yoksa (0) noktanın parkurlarda kullanıldığı mesafeler gösterilir (yalnızca görünüm).
        // Revizyon 55: ortak Start / Finish noktası (motor parkurunda hem Start hem Finish) bütün ilgili mesafeleri ve "Start / Finish" adını gösterir.
        bool startFinish = g.Point is { } sp && rt.IsStartFinishPoint(sp.Id);
        var usedBy = (raceId == 0 || startFinish) && g.Point is { } gp ? rt.RacesUsingPoint(gp.Id) : [];
        Race = usedBy.Count > 0 ? string.Join(", ", usedBy) : OpsStatus.RaceName(rt, raceId);
        Point = g.Point is { } pt ? rt.PointRoleName(pt) : vm.PointName(g.Members[0].Config.PointId);
        if (primary is { } p)
        {
            var c = p.Config;
            bool main = rt.IsMainMachineDevice(c);   // Revizyon 55: noktaya değil, reader'ın gerçek bilgisayarına göre
            PcName = OpsStatus.ComputerLabel(rt, c) is { Length: > 0 } pcLabel ? pcLabel : "—";
            PcIp = !main && c.ComputerIp.Length > 0 ? c.ComputerIp : "—";
            int more = g.Physical.Count - 1;
            ReaderIp = sim ? (Loc.Instance.Language == "en" ? "virtual" : "sanal") : (EventRuntime.KnownHost(c) ?? "—") + (more > 0 ? $" +{more}" : "");
            Port = sim ? "—" : EventRuntime.KnownPort(c)?.ToString(CultureInfo.InvariantCulture) ?? "—";
            (PcStatus, PcBrush, PcTip) = OpsStatus.Computer(c, sim, main);
            var state = g.Physical.OrderBy(x => rt.GetReaderLight(x).Color).ThenBy(x => x.State switch { ConnectionState.Connected => 0, ConnectionState.Connecting or ConnectionState.Reconnecting => 1, _ => 2 }).First();
            (ReaderStatus, ReaderBrush, ReaderTip) = OpsStatus.Reader(state, rt);
        }
        else
        {
            bool main = g.IsFinish && g.Point?.Id == rt.MainFinish?.Id;   // Revizyon 31: yalnızca ana Finish ana makinedir
            PcName = main ? (Loc.Instance.Language == "en" ? "Main PC" : "Ana Makine") : "—";
            PcIp = ReaderIp = Port = "—";
            (PcStatus, PcBrush, PcTip) = main
                ? OpsStatus.Computer(g.Members[0].Config, sim, mainMachine: true)
                : (ReaderGroupText.L("Bilinmiyor", "Unknown"), Theme.Brush("MutedBrush"),
                   ReaderGroupText.L("Veri ham veri dosyasından geldi; bilgisayar adı / IP kaynakta yok (doğrulanmadı).",
                                     "Data came from a raw data file; computer name / IP is not in the source (not verified)."));
            (ReaderStatus, ReaderBrush, ReaderTip) = (ReaderGroupText.L("Dosya kaynağı", "File source"), OpsStatus.LightBrush(ReaderLightColor.Black),
                ReaderGroupText.L("Bu satırın verisi ham veri dosyalarından geldi; bağlanılacak cihaz yok, Online gösterilmez.",
                                  "This row's data came from raw data files; there is no device to connect to, never shown Online."));
        }
        var stats = rt.GetGroupStats(g);
        LastRead = ReaderGroupText.LastRead(stats.LastReaderTime, rt.Now);
        Total = stats.DistinctReads.ToString("N0", CultureInfo.CurrentCulture);
        TotalTip = ReaderGroupText.TotalTip(stats);
    }
}

/// <summary>Revizyon 25: reader / kaynak grubu metinleri (Reader Yönetimi tablosu, sağ panel, nokta dashboard'u ortak kullanır).</summary>
internal static class ReaderGroupText
{
    private static bool En => Loc.Instance.Language == "en";
    public static string L(string tr, string en) => En ? en : tr;

    public static string SourceLabel(ReaderSourceKind kind) => kind switch
    {
        ReaderSourceKind.LiveReader => L("Canlı reader bağlantısı", "Live reader connection"),
        ReaderSourceKind.ReaderDataFile => L("ReaderData dosyası (çevrimdışı aktarım)", "ReaderData file (offline import)"),
        _ => L("Eski program ham veri dosyası", "Legacy program raw data file"),
    };

    /// <summary>Kaynak dosya ve IPICO reader numarası (dosya kaynağında; DeviceId'den), yoksa boş.</summary>
    public static (string File, string Ipico) FileOf(ReaderConfig c)
    {
        if (c.DeviceId is not { } id || !id.StartsWith(EventRuntime.SourceReaderPrefix, StringComparison.Ordinal)) return ("", "");
        string rest = id[EventRuntime.SourceReaderPrefix.Length..];
        int hash = rest.LastIndexOf("#R", StringComparison.Ordinal);
        return (hash > 0 ? rest[..hash] : rest, hash > 0 ? rest[(hash + 1)..] : "");
    }

    public static string SourcesTip(ReaderGroup g, bool sim)
    {
        if (g.Members.Count == 1 && !sim && EventRuntime.SourceKindOf(g.Members[0].Config) == ReaderSourceKind.LiveReader) return EventRuntime.DisplayName(g.Members[0].Config);
        var lines = g.Members.Select(m =>
        {
            var (file, ipico) = FileOf(m.Config);
            string what = sim ? L("sanal reader", "virtual reader") : SourceLabel(EventRuntime.SourceKindOf(m.Config));
            return $"• {EventRuntime.DisplayName(m.Config)} — {what}{(file.Length > 0 ? $" · {System.IO.Path.GetFileName(file)}" : "")}{(ipico.Length > 0 ? $" · IPICO {ipico}" : "")}";
        });
        return L($"{g.Members.Count} kaynak (ayrıntı: Dashboard)", $"{g.Members.Count} sources (details: Dashboard)") + "\n" + string.Join("\n", lines);
    }

    /// <summary>Son gerçek chip geçişi (reader saati); bugün değilse tarihiyle.</summary>
    public static string LastRead(DateTime? readerTime, DateTime now) => readerTime is not DateTime t ? "—"
        : t.Date == now.Date ? TimeFormat.ShowClock(t) : TimeFormat.ShowDateClock(t);

    public static string TotalTip(ReaderReadStats s) => L(
        $"Mükerrersiz chip okuması: {s.DistinctReads:N0} (aynı chip ve aynı reader zamanı bir kez)\nHam chip satırı: {s.RawRows:N0}\nBenzersiz chip: {s.DistinctChips:N0} — sporcu / finish sayısı değildir",
        $"Distinct chip reads: {s.DistinctReads:N0} (same chip and reader time counted once)\nRaw chip rows: {s.RawRows:N0}\nDistinct chips: {s.DistinctChips:N0} — not the athlete / finisher count");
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
        _grid.Columns.Add(WithTip(TextColumn(L("READER ADI", "READER NAME"), "Name", 140), "NameTip"));
        _grid.Columns.Add(TextColumn(L("ATANAN YARIŞ", "ASSIGNED RACE"), "Race", 110));
        _grid.Columns.Add(TextColumn(L("KM / KONTROL N.", "KM / CHECKPOINT"), "Point", 100));
        _grid.Columns.Add(TextColumn(L("BİLGİSAYAR ADI", "COMPUTER NAME"), "PcName", 120));
        _grid.Columns.Add(TextColumn(L("BİLGİSAYAR IP", "COMPUTER IP"), "PcIp", 105, mono: true));
        _grid.Columns.Add(TextColumn("READER IP", "ReaderIp", 105, mono: true));
        _grid.Columns.Add(TextColumn("PORT", "Port", 62, mono: true));
        _grid.Columns.Add(StatusColumn(L("BİLGİSAYAR DURUMU", "COMPUTER STATUS"), "PcStatus", "PcBrush", "PcTip", 150));
        _grid.Columns.Add(StatusColumn(L("READER DURUMU", "READER STATUS"), "ReaderStatus", "ReaderBrush", "ReaderTip", 125));
        _grid.Columns.Add(TextColumn(L("SON CHIP OKUMA", "LAST CHIP READ"), "LastRead", 125, mono: true));
        _grid.Columns.Add(WithTip(TextColumn(L("TOPLAM OKUMA", "TOTAL READS"), "Total", 105, mono: true), "TotalTip"));
        _grid.Columns.Add(IconColumn(L("UZAK", "RDP"), "", "remote",
            L("Uzak masaüstü: henüz geliştirilmedi (Timing Agent / güvenli uzak erişim altyapısı yok). Pasif.",
              "Remote desktop: not developed yet (no Timing Agent / secure remote access). Inactive."), enabled: false));
        _grid.Columns.Add(IconColumn("DASH", "", "dash", L("Reader dashboard'u aç", "Open reader dashboard"), enabled: true));
        _grid.Columns.Add(IconColumn(L("AYAR", "SET"), "", "settings", L("Reader ayarları", "Reader settings"), enabled: true));
        _grid.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnRowButton));
        _grid.MouseDoubleClick += (_, e) =>
        {
            if (UiTree.ContainerFor(_grid, e.OriginalSource) is DataGridRow { Item: ReaderManagerRow row })
            {
                OpenDashboard(row);
            }
        };

        var toolbar = new WrapPanel();
        toolbar.Children.Add(ToolbarButton("", L("Genel Dashboard", "Overall Dashboard"), () => OpsWindows.ShowAllDashboard(Main), primary: true));
        // Revizyon 79: bütün reader'ların ayrıntılı kartları tek pencerede.
        toolbar.Children.Add(ToolbarButton("", L("Tüm Reader Dashboard", "All Reader Dashboard"), () => OpsWindows.ShowReaderWall(Main), primary: true));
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
        toolbar.Children.Add(ToolbarButton("\uE73E", L("Yarış Hazırlığı", "Race Readiness"), () => OpsWindows.ShowReadiness(Main)));   // Revizyon 73
        toolbar.Children.Add(_summary);

        var legend = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (text, brush) in new[]
                 {
                     // Revizyon 71: READER RENK STANDARDI (bütün ekranlarda aynı üç renk).
                     (L("Bağlı · saat doğru", "Connected · clock OK"), "ReaderGreenBrush"), (L("Bağlı · saat eşit değil / doğrulanmadı", "Connected · clock not verified"), "ReaderRedBrush"),
                     (L("Bağlı değil", "Not connected"), "ReaderBlackBrush"),
                 })
        {
            legend.Children.Add(new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = Theme.Brush(brush), Stroke = brush == "ReaderBlackBrush" ? Theme.Brush("ReaderOutlineBrush") : null, Margin = new Thickness(12, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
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
        // Revizyon 25: satır = ölçüm noktası grubu (Finish tek satır; dosya kaynakları noktanın satırında). Sayaçlar yalnızca fiziksel reader'ları sayar.
        var groups = rt.GetReaderGroups();
        if (groups.Count != _rows.Count || groups.Where((g, i) => _rows[i].Group.Key != g.Key).Any())
        {
            _rows.Clear();
            foreach (var g in groups) _rows.Add(new ReaderManagerRow(g));
        }
        else
        {
            for (int i = 0; i < groups.Count; i++) _rows[i].Group = groups[i];
        }
        foreach (var row in _rows) row.Update(rt, Vm);
        var readers = rt.Readers.Where(r => Sim || EventRuntime.SourceKindOf(r.Config) == ReaderSourceKind.LiveReader).ToList();
        int files = rt.Readers.Count - readers.Count;
        int online = readers.Count(r => r.State == ConnectionState.Connected);
        int connecting = readers.Count(r => r.State is ConnectionState.Connecting or ConnectionState.Reconnecting);
        _summary.Text = L($"{groups.Count} satır · {readers.Count} reader · {online} online · {connecting} bağlanıyor · {readers.Count - online - connecting} offline",
                          $"{groups.Count} rows · {readers.Count} readers · {online} online · {connecting} connecting · {readers.Count - online - connecting} offline")
                        + (files > 0 ? L($" · {files} dosya kaynağı", $" · {files} file sources") : "");
        StatusText.Foreground = Theme.Brush("MutedBrush");
        StatusText.Text = Sim
            ? L("Simülasyon: reader'lar ve bilgisayar adları sanaldır; IP adresi yoktur.", "Simulation: readers and computer names are virtual; there are no IP addresses.")
            : L("Program yalnızca dinler, reader'lara komut göndermez. Uzak bilgisayar durumu Timing Agent olmadan doğrulanamaz.",
                "The program only listens and sends no commands to readers. Remote computer status cannot be verified without Timing Agent.");
    }

    /// <summary>Tanılama: tablo içeriğini reader çalışma durumlarıyla karşılaştırır.</summary>
    /// <summary>Revizyon 44 tanılama: tablodaki satırlar.</summary>
    internal IReadOnlyList<ReaderManagerRow> RowsForDiagnostics => [.. _rows];

    internal string SelfCheck()
    {
        var sb = new System.Text.StringBuilder();
        if (Rt is not { } rt) return "Yarış açık değil.";
        rt.InvalidateGroupStats();   // özet önbelleği (en fazla 2 sn) atlanır: veritabanıyla birebir karşılaştırma
        OnTick();
        var groups = rt.GetReaderGroups();
        sb.AppendLine($"Reader satırı: {_rows.Count} (tanımlı reader / kaynak kaydı: {rt.Readers.Count}, nokta grubu: {groups.Count})");
        bool all = _rows.Count == groups.Count && rt.Readers.All(r => groups.Count(g => g.Members.Contains(r)) == 1);
        sb.AppendLine(all ? "[OK] Her reader / kaynak kaydı tabloda tam bir satırda." : "[HATA] Reader satırları tutmuyor.");
        // Revizyon 31: her Finish ölçüm noktası TEK satırdır (aynı noktanın reader / anten / dosya kaynakları ayrı satır oluşturmaz).
        var finishRowPoints = _rows.Where(r => r.Group.IsFinish).Select(r => r.Group.Point?.Id ?? 0).ToList();
        bool finishOk = finishRowPoints.Count == finishRowPoints.Distinct().Count() && finishRowPoints.Count <= rt.FinishPoints.Count;
        sb.AppendLine(finishOk ? $"[OK] Her Finish noktası tek satır ({finishRowPoints.Count} satır, {rt.FinishPoints.Count} Finish noktası)."
                               : $"[HATA] Finish satırları tutmuyor ({finishRowPoints.Count} satır, {rt.FinishPoints.Count} Finish noktası).");
        bool falseOnline = _rows.Any(r => r.ReaderStatus.StartsWith("Online", StringComparison.Ordinal) && r.Group.Physical.All(p => p.State != ConnectionState.Connected));
        sb.AppendLine(!falseOnline ? "[OK] Bağlı olmayan reader Online gösterilmiyor." : "[HATA] Bağlı olmayan reader Online görünüyor!");
        bool pcOnline = _rows.Any(r => r.PcStatus.StartsWith("Online", StringComparison.Ordinal) && (r.Runtime is null || !OpsStatus.IsThisComputer(r.Runtime.Config)));
        sb.AppendLine(!pcOnline ? "[OK] Doğrulanmamış bilgisayar Online gösterilmiyor." : "[HATA] Doğrulanmamış bilgisayar Online görünüyor!");
        bool totals = _rows.All(r => r.Total == rt.Db.ReadStatsForReaders([.. r.Group.Members.Select(m => m.Config.Id)]).DistinctReads.ToString("N0", CultureInfo.CurrentCulture));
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
                OpenDashboard(row);
                break;
            case "settings":
                Run(() =>
                {
                    if (row.Runtime is not { } reader)
                    {
                        FormDialog.Info(this, Title, L("Bu satırın verisi ham veri dosyalarından geldi; ayarlanacak bir cihaz yok. Kaynaklar Dashboard'da görünür.",
                            "This row's data came from raw data files; there is no device to configure. Sources are shown in the Dashboard."));
                        return;
                    }
                    if (reader.State != ConnectionState.Disconnected) throw new InvalidOperationException(Loc.T("Reader.BusyEdit"));
                    Main.EditReader(reader, this);
                    OnTick();
                });
                break;
        }
    }

    /// <summary>Tek kaynaklı fiziksel reader: o reader'ın dashboard'u; birden çok kaynak / dosya kaynağı: nokta dashboard'u (alt kaynaklar ayrı ayrı).</summary>
    private void OpenDashboard(ReaderManagerRow row)
    {
        if (row.Group.Members.Count == 1 && row.Runtime is { } single) OpsWindows.ShowReaderDashboard(Main, single.Config.Id);
        else OpsWindows.ShowPointDashboard(Main, row.Group.Key);
    }

    /// <summary>Hücre ipucu (bağlama yolundan).</summary>
    private static DataGridTextColumn WithTip(DataGridTextColumn column, string tipPath)
    {
        var style = new Style(typeof(TextBlock), column.ElementStyle);
        style.Setters.Add(new Setter(ToolTipProperty, new System.Windows.Data.Binding(tipPath)));
        column.ElementStyle = style;
        return column;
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
                p.Id, Order = (i + 1).ToString(CultureInfo.InvariantCulture), p.Name, Kind = FinishKindText(rt, p),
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
            if (a.Kind == PointKind.Finish || b.Kind == PointKind.Finish)
            {
                throw new InvalidOperationException(L("Finish noktaları her zaman listenin sonunda kalır; taşınamaz. Mesafenin Finish'i Mesafe Düzenle'den seçilir.",
                                                      "Finish points always stay at the end; they cannot be moved. A distance's Finish is chosen in Edit Distance."));
            }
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
            // Revizyon 31: ana Finish ve bir mesafede kullanılan Finish noktası silinemez (çalışma katmanı gerekçeyle reddeder).
            if (p.Kind == PointKind.Finish && p.Id == rt.MainFinish?.Id)
            {
                throw new InvalidOperationException(L("Ana Finish noktası (Ana Makine) silinemez.", "The main Finish (main PC) cannot be deleted."));
            }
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

    /// <summary>Revizyon 31: nokta türü metni; ana Finish "Ana Makine (kilitli)", diğer Finish noktaları onu Finish olarak kullanan mesafelerle.</summary>
    private static string FinishKindText(EventRuntime rt, TimingPoint p)
    {
        if (p.Kind != PointKind.Finish) return KindText(p.Kind);
        if (p.Id == rt.MainFinish?.Id) return L("FINISH · Ana Makine (kilitli)", "FINISH · Main PC (locked)");
        var races = rt.RacesFinishingAt(p.Id);
        return races.Count > 0 ? "FINISH · " + string.Join(", ", races.Select(r => r.Name)) : L("FINISH · kullanılmıyor", "FINISH · unused");
    }

    internal static TimingPoint? EditPoint(EventRuntime rt, TimingPoint? existing, Window owner)
    {
        var d = new FormDialog(existing is null ? L("Kontrol Noktası Ekle", "Add Checkpoint") : L("Kontrol Noktasını Düzenle", "Edit Checkpoint"), owner, 420, Loc.T("Dlg.Save"));
        var name = d.AddText(L("Nokta adı (ör. 5 KM)", "Point name (e.g. 5 KM)"), existing?.Name ?? "");
        // Revizyon 15-B / 31: Finish noktasının türü değişmez; mevcut nokta Finish yapılamaz. Yeni nokta ayrı bir Finish ölçüm noktası
        // olarak tanımlanabilir (farklı mesafelerin farklı Finish alanları; kendi reader'ı / bilgisayarı olabilir).
        bool isFinish = existing?.Kind == PointKind.Finish;
        var kinds = isFinish
            ? new List<(string, object?)> { (FinishKindText(rt, existing!), PointKind.Finish) }
            : new List<(string, object?)> { ("START", PointKind.Start), (L("Kontrol noktası (ara süre)", "Checkpoint (split)"), PointKind.Checkpoint) };
        if (existing is null) kinds.Add((rt.MainFinish is null ? "FINISH" : L("FINISH (ayrı Finish ölçüm noktası)", "FINISH (separate finish point)"), PointKind.Finish));
        var kind = d.AddCombo(L("Tür", "Type"), kinds, existing?.Kind ?? PointKind.Checkpoint);
        kind.IsEnabled = !isFinish;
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
