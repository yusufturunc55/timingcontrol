using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Timing.App;
using Timing.App.Manual;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>Manuel Derece Ekle tablosunun satırı.</summary>
public sealed class DegreeItem : INotifyPropertyChanged
{
    private string _time = "", _clock = "", _source = "", _note = "", _current = "", _diff = "";
    private bool _estimated, _manual, _invalid;
    private TimeSpan _degree;

    public int Index { get; init; }
    public string Point { get; init; } = "";
    public string Metres { get; init; } = "";
    /// <summary>Revizyon 78: yalnızca düzeltme kaydı yazılamayan satır (çok turlu mesafe, ortak Start / Finish halısı) kilitlidir.</summary>
    public bool Locked { get; init; }
    /// <summary>Revizyon 76 / 78: satır Saat / Dakika / Saniye kutularıyla düzenlenebilir (kilitli değil ve resmi start biliniyor).</summary>
    public bool Editable { get; init; }
    /// <summary>Kilitli satır metin olarak gösterilir (gerçek chip okumasının milisaniyesi korunur).</summary>
    public bool ShowText => !Editable;
    /// <summary>Revizyon 76: kutularda gösterilen YENİ derece (tam saniye; hesaplanan değerin kendisi <see cref="Time"/> metninde).</summary>
    public TimeSpan Degree { get => _degree; set => Set(ref _degree, value); }

    /// <summary>Yeni derece metni (resmi starttan geçen süre, SS:dd:ss[.fff]).</summary>
    public string Time { get => _time; set => Set(ref _time, value); }
    /// <summary>Revizyon 78: pencere açılırken mevcut derece (salt okunur; milisaniyesiyle).</summary>
    public string Current { get => _current; set => Set(ref _current, value); }
    /// <summary>Revizyon 78: yeni − mevcut derece farkı.</summary>
    public string Diff { get => _diff; set => Set(ref _diff, value); }
    /// <summary>Yeni geçiş saati (bilgi; ipucunda).</summary>
    public string Clock { get => _clock; set => Set(ref _clock, value); }
    public string Source { get => _source; set => Set(ref _source, value); }
    /// <summary>Satırın açıklaması / bulguları (ipucu).</summary>
    public string Note { get => _note; set => Set(ref _note, value); }
    public bool Estimated { get => _estimated; set => Set(ref _estimated, value); }
    public bool Manual { get => _manual; set => Set(ref _manual, value); }
    public bool Invalid { get => _invalid; set => Set(ref _invalid, value); }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>
/// Revizyon 74: Manuel Derece Ekle — sporcunun mesafesindeki START, bütün ara noktalar ve FINISH (yarış yapılandırmasından; sabit nokta yok).
/// Revizyon 75 / 76: bütün girişler YARIŞ DERECESİ (resmi yarış / grup startından = Gun Time referansı), ortak <see cref="DegreeBoxes"/>
/// (Saat / Dakika / Saniye; salise yok). Resmi start bilinmiyorsa giriş kapalıdır (sahte saat yok).
/// Revizyon 78: BÜTÜN satırlar düzenlenebilir (chip / manuel / düzeltilmiş / tahmini; START ve FINISH dahil). Tablo: Kontrol Noktası, Mesafe,
/// Mevcut Derece (salt okunur), Yeni Derece (kutular, mevcut değerle dolu), Fark, Kaynak. START / FINISH ya da bir ara derece değişince diğer
/// dereceler etap oranları korunarak yeniden hesaplanır (turuncu, "Tahmini (otomatik)"); operatörün değiştirdiği satır "Manuel" ve sabit
/// referanstır. Değişmeyen gerçek derecenin milisaniyesi korunur. Kaydet = tek atomik işlem (tek Geri Al); Vazgeç = hiçbir şey yazılmaz.
/// Kaydet / Vazgeç düğmeleri ayrı alt şeritte: pencere ekrana sığdırılır, düğmeler her çözünürlükte görünür.
/// </summary>
public sealed class ManualDegreeWindow : Window
{
    private readonly EventRuntime _rt;
    private readonly ManualSheet _sheet;
    private readonly DegreeBoxes _start = new() { Tag = "degree:start", Margin = new Thickness(0, 0, 14, 0) };
    private readonly DegreeBoxes _finish = new() { Tag = "degree:finish", Margin = new Thickness(0, 0, 14, 0) };
    private readonly TextBlock _startFixedText = new() { FontFamily = new FontFamily("Consolas"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
    private readonly TextBlock _finishFixedText = new() { FontFamily = new FontFamily("Consolas"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
    private readonly TextBlock _total = new() { FontFamily = new FontFamily("Consolas"), FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Tag = "degree:total" };
    private readonly DataGrid _grid = new() { AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, CanUserSortColumns = false, Tag = "degree:grid" };
    private readonly ComboBox _source = new() { IsEditable = true, Width = 220, Tag = "degree:source" };
    private readonly TextBox _reason = new() { MinWidth = 280, Tag = "degree:reason" };
    private readonly TextBox _approver = new() { Width = 200, Tag = "degree:approver" };
    private readonly CheckBox _accept = new() { Content = "Uyarıları gördüm, yine de kaydet", Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0), Tag = "degree:accept" };
    private readonly TextBlock _messages = new() { TextWrapping = TextWrapping.Wrap, Tag = "degree:messages" };
    private readonly Button _save = new() { Content = "Kaydet", IsDefault = false, MinWidth = 110, Tag = "degree:save" };
    private readonly Button _cancel = new() { Content = "Vazgeç", IsCancel = true, MinWidth = 92, Margin = new Thickness(8, 0, 0, 0), Tag = "degree:cancel" };
    private readonly ObservableCollection<DegreeItem> _items = [];
    /// <summary>Operatörün doğrudan değiştirdiği satırlar (satır no → mutlak zaman; tam saniye). Sabit referanslardır.</summary>
    private readonly Dictionary<int, DateTime> _edits = [];
    private readonly HashSet<int> _badEdits = [];
    private readonly int _startRow, _finishRow;
    private readonly bool _startFixed, _finishFixed;
    private DegreePlan? _plan;
    private bool _refreshing;
    /// <summary>Derece referansı: resmi yarış / grup startı (Gun Time). Null = bilinmiyor → giriş kapalı.</summary>
    private readonly DateTime? _official;

    public ManualDegreeWindow(Window owner, EventRuntime rt, string bib)
    {
        _rt = rt;
        _sheet = rt.GetManualSheet(bib, out string error) ?? throw new InvalidOperationException(error);
        Owner = owner;
        Title = $"Manuel Derece Ekle — #{_sheet.Athlete.Bib} {_sheet.Athlete.DisplayName}";
        // Revizyon 78: pencere çalışma alanına sığar (küçük ekranda Kaydet / Vazgeç ekran dışında kalmasın).
        var work = SystemParameters.WorkArea;
        Width = Math.Min(1020, Math.Max(640, work.Width - 40));
        Height = Math.Min(720, Math.Max(400, work.Height - 40));
        MinWidth = Math.Min(760, Width);
        MinHeight = Math.Min(480, Height);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResize;
        Background = Theme.Brush("PanelBrush");
        Foreground = Theme.Brush("TextBrush");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12.5;
        UseLayoutRounding = true;

        var rows = _sheet.Rows;
        var startRow = rows.FirstOrDefault(r => r.Role == PointKind.Start);
        var finishRow = rows.LastOrDefault(r => r.Role == PointKind.Finish);
        _startRow = startRow?.Index ?? -1;
        _finishRow = finishRow?.Index ?? -1;
        _official = _sheet.OfficialStart;
        _startFixed = startRow is not null && ManualDegreePlanner.LockReason(_sheet, startRow) is not null;
        _finishFixed = finishRow is not null && ManualDegreePlanner.LockReason(_sheet, finishRow) is not null;
        // Mevcut derece kutulara gelir (tam saniye); mevcut değer yoksa 0 : 0 : 0. Kilitli satır metin olarak (milisaniyesiyle).
        _startFixedText.Text = _startFixed ? RaceDegree.Text(RaceDegree.FromAbsolute(_official, startRow!.Time)) + " (mevcut geçiş, kilitli)" : "";
        _finishFixedText.Text = _finishFixed ? RaceDegree.Text(RaceDegree.FromAbsolute(_official, finishRow!.Time)) + " (mevcut geçiş, kilitli)" : "";
        if (startRow?.Time is DateTime st) _start.Reset(Whole(st));
        if (finishRow?.Time is DateTime ft) _finish.Reset(Whole(ft));
        _start.IsEnabled = _official is not null;
        _finish.IsEnabled = _official is not null;
        foreach (string s in new[] { "Kamera kaydı", "Hakem / görevli kaydı", "Yedek reader", "Fotofiniş", "Diğer doğrulanabilir kaynak" }) _source.Items.Add(s);

        foreach (var r in rows)
        {
            bool locked = ManualDegreePlanner.LockReason(_sheet, r) is not null;
            _items.Add(new DegreeItem
            {
                Index = r.Index, Point = PointLabel(r), Locked = locked, Editable = !locked && _official is not null,
                // Revizyon 95: START her zaman 0 m (MetreInput.Display(0) "—" = bilinmiyor demektir; START'ın metresi bilinir).
                Metres = r.Role == PointKind.Start ? "0 m" : MetreInput.Display(r.Metres),
                Current = r.Time is DateTime t ? RaceDegree.Text(RaceDegree.FromAbsolute(_official, t)) : "—",
            });
        }

        var info = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        var race = _sheet.Race;
        info.Inlines.Add(new System.Windows.Documents.Run($"#{_sheet.Athlete.Bib}  {_sheet.Athlete.DisplayName}") { FontSize = 16, FontWeight = FontWeights.SemiBold });
        info.Inlines.Add(new System.Windows.Documents.Run($"     Mesafe: {race.Name} ({MetreInput.Display(race.DistanceM)})     Derece referansı: Gun Time — resmi start {Show(_official)}")
        { Foreground = Theme.Brush("MutedBrush") });

        var times = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        times.Children.Add(Caption("START derecesi"));
        times.Children.Add(_startFixed ? _startFixedText : _start);
        times.Children.Add(Caption("FINISH derecesi"));
        times.Children.Add(_finishFixed ? _finishFixedText : _finish);
        times.Children.Add(Caption("Toplam süre (START → FINISH)"));
        times.Children.Add(_total);
        var hint = new TextBlock
        {
            Text = (_official is null
                       ? "Resmi start (yarış / grup) bilinmiyor: derece mutlak zamana çevrilemez, giriş kapalı. Önce resmi starti girin."
                       : "Bütün dereceler değiştirilebilir (Saat / Dakika / Saniye; resmi starttan geçen süre). START ya da FINISH değişince aradaki bütün " +
                         "dereceler sporcunun etap oranları korunarak yeniden hesaplanır (turuncu). Elle değiştirdiğiniz satır Manuel ve sabit referanstır. " +
                         "Değişmeyen gerçek derecenin milisaniyesi korunur; resmi Gun Start değişmez.") +
                   (startRow is null ? "  Parkurda Start noktası yok: START yalnızca ara hesap dayanağıdır (0 m), kaydedilmez." : ""),
            Style = (Style)Application.Current.Resources["Small"], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
        };

        BuildGrid();
        var meta = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        meta.Children.Add(Caption("Kaynak"));
        meta.Children.Add(_source);
        meta.Children.Add(Caption("Neden *"));
        meta.Children.Add(_reason);
        meta.Children.Add(Caption(_sheet.ResultsFinal ? "Onaylayan yetkili *" : "Onaylayan yetkili (mevcut ölçüm değişirse) *"));
        meta.Children.Add(_approver);
        var legend = new TextBlock
        {
            Text = "Kaynak: Chip = gerçek reader okuması · Manuel = operatörün girdiği derece · Tahmini (otomatik, turuncu) = sistemin yeniden hesapladığı " +
                   "derece (doğrulanmış gerçek geçiş / rekor kanıtı değildir). Mevcut ölçümün yerine geçen değer ayrı düzeltme kaydıdır; ham chip okumaları " +
                   "ve resmi start değişmez.",
            Style = (Style)Application.Current.Resources["Small"], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
        };

        _save.Style = (Style)Application.Current.Resources["PrimaryButton"];
        _save.Click += (_, _) => Save();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(_save);
        buttons.Children.Add(_cancel);

        var top = new StackPanel();
        top.Children.Add(info);
        top.Children.Add(times);
        top.Children.Add(hint);
        var bottom = new StackPanel();
        bottom.Children.Add(meta);
        bottom.Children.Add(legend);
        bottom.Children.Add(_accept);
        // Bulgular uzun olabilir: sınırlı yükseklikte kaydırılır (düğmeleri aşağı itmez).
        bottom.Children.Add(new ScrollViewer
        {
            Content = _messages, MaxHeight = 96, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 0),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        var dock = new DockPanel { Margin = new Thickness(18, 14, 18, 14), LastChildFill = true };
        // Düğmeler ilk yerleştirilir: alan dar olsa da her zaman görünür; tablo kalan alanı kullanır.
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(buttons);
        dock.Children.Add(top);
        dock.Children.Add(bottom);
        dock.Children.Add(_grid);
        Content = dock;

        _start.UserChanged += (_, _) => TopChanged(_startRow, _start);
        _finish.UserChanged += (_, _) => TopChanged(_finishRow, _finish);
        WindowFrame.Apply(this); // Revizyon 47: ortak özel başlık çubuğu
        Recalculate();
    }

    /// <summary>Son hesap (tanılama / test).</summary>
    internal DegreePlan? Plan => _plan;
    internal IReadOnlyList<DegreeItem> Items => _items;
    internal DegreeBoxes StartBox => _start;
    internal DegreeBoxes FinishBox => _finish;
    internal TextBox ReasonBox => _reason;
    internal TextBox ApproverBox => _approver;
    internal TextBlock TotalText => _total;
    internal TextBlock Messages => _messages;
    internal CheckBox AcceptWarnings => _accept;
    internal DataGrid Grid => _grid;
    internal Button SaveButton => _save;
    internal Button CancelButton => _cancel;

    private string PointLabel(ManualSheetRow r)
    {
        // Revizyon 95: mantıksal ad (START / FINISH / ara nokta) önce; fiziksel nokta adı yalnızca farklıysa ek bilgi (ortak halı: "START · nokta Finish").
        return r.PhysicalName is { } physical ? $"{r.Name} · nokta {physical}" : r.Name;
    }

    private void BuildGrid()
    {
        _grid.ItemsSource = _items;
        _grid.Columns.Add(new DataGridTextColumn { Header = "KONTROL NOKTASI", Binding = new Binding(nameof(DegreeItem.Point)), IsReadOnly = true, Width = 190 });
        _grid.Columns.Add(new DataGridTextColumn { Header = "MESAFE", Binding = new Binding(nameof(DegreeItem.Metres)), IsReadOnly = true, Width = 110 });
        _grid.Columns.Add(new DataGridTextColumn { Header = "MEVCUT DERECE", Binding = new Binding(nameof(DegreeItem.Current)), IsReadOnly = true, Width = 130, FontFamily = new FontFamily("Consolas") });
        // Revizyon 76 / 78: yeni derece ortak Saat / Dakika / Saniye kutularında (mevcut değerle dolu); kilitli satır metin (milisaniyesiyle).
        var cell = new FrameworkElementFactory(typeof(Grid));
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(DegreeItem.Time)));
        text.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Consolas"));
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetBinding(VisibilityProperty, new Binding(nameof(DegreeItem.ShowText)) { Converter = new BooleanToVisibilityConverter() });
        var boxes = new FrameworkElementFactory(typeof(CompactDegreeBoxes));
        boxes.SetBinding(DegreeBoxes.ValueProperty, new Binding(nameof(DegreeItem.Degree)) { Mode = BindingMode.OneWay });
        boxes.SetBinding(VisibilityProperty, new Binding(nameof(DegreeItem.Editable)) { Converter = new BooleanToVisibilityConverter() });
        cell.AppendChild(text);
        cell.AppendChild(boxes);
        _grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "YENİ DERECE (SAAT : DAKİKA : SANİYE)", Width = 260, IsReadOnly = true, CellTemplate = new DataTemplate { VisualTree = cell },
        });
        _grid.Columns.Add(new DataGridTextColumn { Header = "FARK", Binding = new Binding(nameof(DegreeItem.Diff)), IsReadOnly = true, Width = 120, FontFamily = new FontFamily("Consolas") });
        _grid.Columns.Add(new DataGridTextColumn { Header = "KAYNAK", Binding = new Binding(nameof(DegreeItem.Source)), IsReadOnly = true, Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 140 });
        GridLook.Apply(_grid);
        _grid.RowHeight = 34;   // Revizyon 76: satırdaki Saat / Dakika / Saniye kutuları kırpılmasın
        var rowStyle = new Style(typeof(DataGridRow), _grid.RowStyle);
        rowStyle.Setters.Add(new Setter(ToolTipProperty, new Binding(nameof(DegreeItem.Note))));
        var est = new DataTrigger { Binding = new Binding(nameof(DegreeItem.Estimated)), Value = true };
        est.Setters.Add(new Setter(ForegroundProperty, Theme.Brush("AccentBrush")));   // Otomatik hesaplanan: turuncu
        rowStyle.Triggers.Add(est);
        var man = new DataTrigger { Binding = new Binding(nameof(DegreeItem.Manual)), Value = true };
        man.Setters.Add(new Setter(FontWeightProperty, FontWeights.SemiBold));
        rowStyle.Triggers.Add(man);
        var bad = new DataTrigger { Binding = new Binding(nameof(DegreeItem.Invalid)), Value = true };
        bad.Setters.Add(new Setter(ForegroundProperty, Theme.Brush("RedBrush")));
        rowStyle.Triggers.Add(bad);
        var empty = new DataTrigger { Binding = new Binding(nameof(DegreeItem.Note)), Value = "" };
        empty.Setters.Add(new Setter(ToolTipProperty, null));
        rowStyle.Triggers.Add(empty);
        _grid.RowStyle = rowStyle;
        _grid.BeginningEdit += (_, e) =>
        {
            if (e.Row.Item is DegreeItem { Locked: true }) e.Cancel = true;
        };
        // Kutulardaki kullanıcı değişikliği satırı "Manuel" yapar (programın yazdığı hesaplanan değer olay üretmez).
        _grid.AddHandler(DegreeBoxes.UserChangedEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is DegreeBoxes { DataContext: DegreeItem item } b && b.TryGetValue(out var value, out string? _)) EditRow(item, value);
        }));
    }

    /// <summary>Üstteki START / FINISH kutusu değişti: tablodaki satırla aynı düzenleme (parkurda Start yoksa yalnızca hesap dayanağı).</summary>
    private void TopChanged(int row, DegreeBoxes box)
    {
        if (_official is not DateTime g || !box.TryGetValue(out var value, out string? _))
        {
            Recalculate();
            return;
        }
        if (row >= 0)
        {
            _badEdits.Remove(row);
            _edits[row] = g + RaceDegree.WholeSeconds(value);
        }
        Recalculate();
    }

    /// <summary>Revizyon 76 / 78: satıra Saat / Dakika / Saniye kutularından yeni derece (tam saniye). Satır "Manuel" ve sabit referans olur.</summary>
    internal void EditRow(DegreeItem item, TimeSpan degree)
    {
        if (item.Locked || _official is not DateTime g) return;
        _badEdits.Remove(item.Index);
        _edits[item.Index] = g + RaceDegree.WholeSeconds(degree);
        Recalculate();
    }

    /// <summary>Satıra metinle yarış derecesi (tanılama; boş = elle değiştirmeyi kaldır, kesirli saniye atılır).</summary>
    internal void EditRow(DegreeItem item, string text)
    {
        if (item.Locked || _official is null) return;
        text = (text ?? "").Trim();
        _badEdits.Remove(item.Index);
        if (text.Length == 0)
        {
            _edits.Remove(item.Index);
        }
        else if (ParseDegree(text) is DateTime t)
        {
            _edits[item.Index] = t;
        }
        else
        {
            _edits.Remove(item.Index);
            _badEdits.Add(item.Index);
        }
        Recalculate();
    }

    /// <summary>Derece → mutlak zaman (resmi start + tam saniye derece). Referans yoksa / geçersizse null — saat uydurulmaz.</summary>
    private DateTime? ParseDegree(string text) =>
        RaceDegree.TryParse(text, out var degree) ? RaceDegree.ToAbsolute(_official, RaceDegree.WholeSeconds(degree)) : null;

    /// <summary>Kutulardaki derece → mutlak zaman; kutu geçersizse null.</summary>
    private DateTime? BoxTime(DegreeBoxes box) => box.TryGetValue(out var v, out string? _) ? RaceDegree.ToAbsolute(_official, v) : null;

    private TimeSpan Whole(DateTime t) => RaceDegree.WholeSeconds(RaceDegree.FromAbsolute(_official, t) ?? TimeSpan.Zero);

    private string DegreeText(DateTime? time) => RaceDegree.Text(RaceDegree.FromAbsolute(_official, time));

    private static string DiffText(TimeSpan? d)
    {
        if (d is not TimeSpan v || v == TimeSpan.Zero) return "";
        return (v < TimeSpan.Zero ? "−" : "+") + RaceDegree.Text(v.Duration());
    }

    /// <summary>Hesaba giden değerler: elle değiştirilen satırlar; START satırının mevcut zamanı yoksa START kutusu (varsayılan 00:00:00);
    /// parkurda Start yoksa START kutusu sanal dayanaktır.</summary>
    private (DateTime? Start, Dictionary<int, DateTime> Edits) Inputs(List<string> problems)
    {
        var edits = new Dictionary<int, DateTime>(_edits);
        DateTime? virtualStart = null;
        bool startMissing = _startRow < 0 || _sheet.Rows[_startRow].Time is null;
        if (!_startFixed && startMissing && !edits.ContainsKey(_startRow))
        {
            var st = BoxTime(_start);
            if (st is null) problems.Add("START derecesi geçersiz: " + (_start.TryGetValue(out TimeSpan _, out string? se) ? "" : se));
            else if (_startRow >= 0) edits[_startRow] = st.Value;
            else virtualStart = st;
        }
        return (virtualStart, edits);
    }

    private void Recalculate()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var problems = new List<string>();
            DateTime? start = null;
            Dictionary<int, DateTime> edits = [];
            if (_official is null) problems.Add("Resmi start (yarış / grup) bilinmiyor: derece girilemez ve mutlak zaman hesaplanmaz.");
            else (start, edits) = Inputs(problems);
            _plan = _rt.PlanManualDegree(_sheet, start, null, edits);
            foreach (var row in _plan.Rows)
            {
                var item = _items[row.Index];
                item.Time = row.Time is null && _badEdits.Contains(row.Index) ? item.Time : DegreeText(row.Time);
                if (RaceDegree.FromAbsolute(_official, row.Time) is TimeSpan dg) item.Degree = RaceDegree.WholeSeconds(dg);
                item.Clock = ManualDegreePlanner.Text(row.Time);
                item.Diff = row.Changed ? (row.Current is null ? "yeni" : DiffText(row.Difference)) : "";
                item.Source = row.Source == DegreeSource.Missing ? (_badEdits.Contains(row.Index) ? "Geçersiz" : "Eksik") : row.SourceText;
                item.Estimated = row.Source == DegreeSource.Estimated && row.Changed;
                item.Manual = row.Source == DegreeSource.Manual && row.Changed;
                item.Invalid = _badEdits.Contains(row.Index) || _plan.Issues.Any(i => i.SlotIndex == row.Index && i.Level == IssueLevel.Error);
                item.Note = string.Join(" ", new[] { row.Note }.Concat(_plan.Issues.Where(i => i.SlotIndex == row.Index).Select(i => i.Message)).Where(s => s.Length > 0));
            }
            // Üstteki START / FINISH kutuları tablodaki satırla aynı değeri gösterir (kullanıcının yazdığı kutuya dokunulmaz).
            SyncTop(_start, _startRow);
            SyncTop(_finish, _finishRow);
            foreach (int bad in _badEdits) problems.Add($"{_items[bad].Point}: geçersiz derece ({RaceDegree.FormatHint}).");
            _total.Text = _plan.Total is TimeSpan tt ? RaceDegree.Text(tt) : "—";
            int changed = _plan.Changes.Count();
            var lines = new List<string>(problems);
            lines.AddRange(_plan.Issues.Select(i => i.Message));
            if (lines.Count == 0 && changed > 0)
            {
                lines.Add($"{changed} derece değişecek: {_plan.NewManual.Count()} manuel, {_plan.NewEstimates.Count()} otomatik yeniden hesaplanan.");
            }
            ShowMessages(lines, _plan.HasErrors || problems.Count > 0 ? "RedBrush" : _plan.HasWarnings ? "AmberBrush" : "MutedBrush");
            _accept.Visibility = _plan.HasWarnings ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void SyncTop(DegreeBoxes box, int row)
    {
        if (row < 0 || box.IsKeyboardFocusWithin || _plan?.Rows[row].Time is not DateTime t) return;
        var whole = Whole(t);
        if (box.Value != whole) box.Value = whole;
    }

    private void ShowMessages(IReadOnlyList<string> lines, string brush)
    {
        _messages.Text = string.Join(Environment.NewLine, lines);
        _messages.Foreground = Theme.Brush(brush);
    }

    /// <summary>Kaydet: hepsi tek işlem; başarılıysa pencere kapanır (DialogResult = true). Tanılama da bunu çağırır.</summary>
    internal ManualSaveResult? Save()
    {
        _grid.CommitEdit(DataGridEditingUnit.Row, true);
        Recalculate();
        if (_badEdits.Count > 0)
        {
            ShowMessages(["Geçersiz dereceleri düzeltin; hiçbir şey kaydedilmedi."], "RedBrush");
            return null;
        }
        if (_official is null)
        {
            ShowMessages(["Resmi start bilinmiyor: derece mutlak zamana çevrilemez, hiçbir şey kaydedilmedi."], "RedBrush");
            return null;
        }
        var problems = new List<string>();
        var (start, edits) = Inputs(problems);
        if (problems.Count > 0)
        {
            ShowMessages([.. problems, "Hiçbir şey kaydedilmedi."], "RedBrush");
            return null;
        }
        try
        {
            var result = _rt.SaveManualDegree(new ManualDegreeRequest(_sheet.Athlete.Bib, start, null, edits,
                _source.Text ?? "", _reason.Text, _accept.IsChecked == true, _approver.Text));
            LastResult = result;
            if (result.Saved)
            {
                if (Modeless) Close();
                else if (IsLoaded) DialogResult = true;
                return result;
            }
            ShowMessages([result.Message, .. result.Issues.Where(i => i.Message != result.Message).Select(i => i.Message)], "RedBrush");
            _accept.Visibility = result.HasWarnings ? Visibility.Visible : _accept.Visibility;
            return result;
        }
        catch (Exception ex)
        {
            _rt.LogError("Manuel Derece Ekle kaydedilemedi", ex);
            ShowMessages(["Kaydedilemedi: " + ex.Message + " (hiçbir şey yazılmadı)."], "RedBrush");
            return null;
        }
    }

    internal ManualSaveResult? LastResult { get; private set; }

    /// <summary>Tanılama: pencere Show() ile açıldı (DialogResult yazılamaz; Kaydet pencereyi kapatır).</summary>
    internal bool Modeless { get; set; }

    private static TextBlock Caption(string text) => new()
    {
        Text = text, Style = (Style)Application.Current.Resources["Small"], VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
        MinWidth = 0, Padding = new Thickness(10, 0, 0, 0),
    };

    private static string Show(DateTime? t) => t is DateTime v ? v.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture) : "—";
}
