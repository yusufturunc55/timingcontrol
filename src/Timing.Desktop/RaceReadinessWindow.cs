using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Controls;
using System.Windows.Media;
using Timing.App;
using Timing.Clock;
using Timing.Reader;

namespace Timing.Desktop;

public sealed record ReadinessRow(string Distance, string Point, string Computer, string PcText, Brush PcBrush, string PcTip, string TaskText, Brush TaskBrush, string TaskTip,
    string Reader, string ReaderText, Brush ReaderBrush, string ReaderTip, string LastSeen, string Warning);

/// <summary>
/// Revizyon 73: yarış hazırlık kontrolü — mesafe / nokta / bilgisayar / görev / reader tek tabloda (yalnızca okur). Reader sütunu READER RENK
/// STANDARDI'dır (siyah / kırmızı / yeşil); bilgisayar bağlantısı ve görev AYRI renklerle (mavi / turuncu / gri) gösterilir.
/// </summary>
public sealed class RaceReadinessWindow : OpsWindow
{
    private readonly ObservableCollection<ReadinessRow> _rows = [];
    private readonly DataGrid _grid = NewGrid();
    private DateTime _nextUtc;

    public RaceReadinessWindow(MainWindow main)
        : base(main, L("Yarış Hazırlığı", "Race Readiness"), 1440, 560, TimeSpan.FromSeconds(1))
    {
        _grid.ItemsSource = _rows;
        _grid.Columns.Add(TextColumn(L("MESAFE", "DISTANCE"), "Distance", 110));
        _grid.Columns.Add(TextColumn(L("KONTROL NOKTASI", "CHECKPOINT"), "Point", 140));
        _grid.Columns.Add(TextColumn(L("BİLGİSAYAR", "COMPUTER"), "Computer", 110));
        _grid.Columns.Add(StatusColumn(L("BİLGİSAYAR BAĞLANTISI", "COMPUTER LINK"), "PcText", "PcBrush", "PcTip", 155));
        _grid.Columns.Add(StatusColumn(L("YARIŞ GÖREVİ", "RACE TASK"), "TaskText", "TaskBrush", "TaskTip", 150));
        _grid.Columns.Add(TextColumn(L("READER ADI", "READER NAME"), "Reader", 110));
        _grid.Columns.Add(StatusColumn(L("READER DURUMU", "READER STATUS"), "ReaderText", "ReaderBrush", "ReaderTip", 140));
        _grid.Columns.Add(TextColumn(L("SON BAĞLANTI", "LAST SEEN"), "LastSeen", 125, mono: true));
        _grid.Columns.Add(TextColumn(L("DİKKAT", "ATTENTION"), "Warning", double.NaN));
        SetLayout("", null, _grid);
    }

    internal IReadOnlyList<ReadinessRow> Rows => _rows;

    protected override void OnUnbind(EventRuntime rt) => _rows.Clear();

    protected override void OnBind(EventRuntime rt) => _nextUtc = DateTime.MinValue;

    protected override void OnTick()
    {
        if (Rt is not { } rt)
        {
            StatusText.Text = L("Yarış açık değil.", "No event is open.");
            return;
        }
        if (DateTime.UtcNow < _nextUtc) return;
        _nextUtc = DateTime.UtcNow.AddSeconds(2);
        var rows = Build(rt, Vm);
        if (!rows.SequenceEqual(_rows))
        {
            _rows.Clear();
            foreach (var r in rows) _rows.Add(r);
        }
        int bad = rows.Count(r => r.Warning.Length > 0);
        StatusText.Foreground = Theme.Brush(bad > 0 ? "AmberBrush" : "MutedBrush");
        StatusText.Text = bad > 0 ? L($"{bad} satır dikkat istiyor.", $"{bad} rows need attention.") : L("Bütün noktalar hazır.", "All points are ready.");
    }

    private readonly record struct Cell(string Text, Brush Brush, string Tip = "");

    internal static IReadOnlyList<ReadinessRow> Build(EventRuntime rt, MainViewModel vm)
    {
        var list = new List<ReadinessRow>();
        bool sent = rt.CentralRaceSent is not null;
        var tasks = sent && vm.CentralRace is { Ok: true } s ? s.Computers.ToDictionary(c => c.ComputerUid, StringComparer.OrdinalIgnoreCase) : null;
        Brush info = Theme.Brush("InfoBrush"), amber = Theme.Brush("AmberBrush"), muted = Theme.Brush("MutedBrush");
        foreach (var race in rt.GetDeviceTree().Races)
        {
            foreach (var p in race.Points)
            {
                string name = rt.PointRoleName(p.Point);
                void Add(string pc, Cell link, Cell task, ReaderRuntime? r, string last, params string[] extra)
                {
                    var (text, brush, tip) = r is null ? ("—", muted, "") : OpsStatus.Reader(r, rt);
                    var warn = extra.Where(x => x.Length > 0).ToList();
                    if (r is null) warn.Add(L("Reader yok", "No reader"));
                    else if (rt.GetReaderLight(r).Color == ReaderLightColor.Black) warn.Add(L("Reader bağlı değil", "Reader not connected"));
                    else if (rt.GetReaderLight(r).Color == ReaderLightColor.Red) warn.Add(L("Reader saati eşit değil", "Reader clock not verified"));
                    list.Add(new(race.Race.Name, name, pc, link.Text, link.Brush, link.Tip, task.Text, task.Brush, task.Tip, r?.Config.Name ?? "—", text, brush, tip, last, string.Join(" · ", warn)));
                }
                var none = new Cell("—", muted);
                foreach (var pc in p.Computers)
                {
                    List<ReaderRuntime?> readers = [.. pc.Readers];
                    if (readers.Count == 0) readers.Add(null);
                    if (pc.Computer.Role == ComputerRole.Main)
                    {
                        var direct = new Cell(L("Gerekmez (doğrudan)", "Not needed (direct)"), muted, L("Ana makineye doğrudan bağlı; sunucudan bağımsız.", "Directly connected; independent of the server."));
                        foreach (var r in readers) Add(EventRuntime.MainMachineName, new(L("Bu bilgisayar", "This computer"), info), direct, r, Time(r?.LastTagPcUtc));
                        continue;
                    }
                    string? uid = rt.CentralComputerUidOf(pc.Computer.Name);
                    var dev = uid is not null && vm.CentralStatus is { Ok: true } cs ? cs.Links.GetValueOrDefault(uid) : null;
                    var task = uid is not null ? tasks?.GetValueOrDefault(uid) : null;
                    var link = dev?.Connection switch
                    {
                        CentralDeviceConnection.Online => new Cell(L("Bağlı", "Connected"), info),
                        CentralDeviceConnection.Offline => new Cell(L("Bağlı değil", "Not connected"), amber),
                        CentralDeviceConnection.Unpaired => new Cell(L("Eşleştirilmemiş", "Not paired"), amber),
                        _ => uid is null ? new Cell(L("Merkezi değil", "Not central"), muted, L("Bilgisayar merkezi envanterde değil; durumu bilinemez.", "Not in the central inventory."))
                            : new Cell(L("Bilinmiyor", "Unknown"), muted, L("Merkezi sunucudan güncel durum alınamadı.", "No current status from the server.")),
                    };
                    var state = task?.Task switch
                    {
                        "received" => new Cell(L("Alındı", "Received"), info),
                        "sent" when dev?.Connection == CentralDeviceConnection.Online => new Cell(L("Onay bekleniyor", "Waiting for confirmation"), amber),
                        not null => new Cell(L("Bekliyor", "Waiting"), amber, L("Bilgisayar açılınca görevi alacak.", "Will be received when the computer starts.")),
                        _ => sent && tasks is null ? new Cell(L("Bilinmiyor", "Unknown"), muted)
                            : new Cell(L("Gönderilmedi", "Not sent"), amber, L("\"Yarışı Sunucuya Gönder\" ile dağıtılır.", "Use \"Send Race to Server\".")),
                    };
                    foreach (var r in readers)
                    {
                        Add(pc.Computer.Name, link, state, r, Time(dev?.LastHeartbeatUtc ?? task?.LastHeartbeatUtc),
                            dev?.Connection == CentralDeviceConnection.Online ? "" : dev is null ? L("Bilgisayar bağlantısı doğrulanamadı", "Computer link not verified") : L("Bilgisayar bağlı değil", "Computer not connected"), task?.Task == "received" ? "" : L("Görev alınmadı", "Task not received"));
                    }
                }
                string noPc = L("Bilgisayar seçilmedi", "No computer");
                foreach (var r in p.NoComputer) Add("—", none, none, r, "—", noPc);
                if (p.Computers.Count == 0 && p.NoComputer.Count == 0 && p.FileSources == 0)
                {
                    if (p.MainDirect) Add(EventRuntime.MainMachineName, new(L("Bu bilgisayar", "This computer"), info), none, null, "—");
                    else Add("—", none, none, null, "—", noPc);
                }
            }
        }
        return list;
    }

    private static string Time(DateTime? utc) =>
        utc is { } t ? DateTime.SpecifyKind(t, DateTimeKind.Utc).ToLocalTime().ToString("dd.MM HH:mm:ss", CultureInfo.InvariantCulture) : "—";
}
