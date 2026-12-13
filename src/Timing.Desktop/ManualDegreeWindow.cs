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
    private string _time = "", _clock = "", _source = "", _note = "";
    private bool _estimated, _manual, _invalid;
    private TimeSpan _degree;

    public int Index { get; init; }
    public string Point { get; init; } = "";
    public string Metres { get; init; } = "";
    /// <summary>Gerçek chip / kayıtlı manuel / düzeltilmiş satır ya da START / FINISH satırı (üstteki kutulardan) — tabloda değiştirilmez.</summary>
    public bool Locked { get; init; }
    /// <summary>Revizyon 76: satır Saat / Dakika / Saniye kutularıyla düzenlenebilir (kilitli değil ve resmi start biliniyor).</summary>
    public bool Editable { get; init; }
    /// <summary>Kilitli satır metin olarak gösterilir (gerçek chip okumasının milisaniyesi korunur).</summary>
    public bool ShowText => !Editable;
    /// <summary>Revizyon 76: kutularda gösterilen derece (tam saniye; hesaplanan değerin kendisi <see cref="Time"/> metninde).</summary>
    public TimeSpan Degree { get => _degree; set => Set(ref _degree, value); }

    /// <summary>Revizyon 75: yarış derecesi (resmi starttan geçen süre, SS:dd:ss[.fff]) — düzenlenebilir sütun.</summary>
    public string Time { get => _time; set => Set(ref _time, value); }
    /// <summary>Geçiş saati (salt okunur): gerçek reader okumasında özgün saat, manuel / tahminide dereceden hesaplanan.</summary>
    public string Clock { get => _clock; set => Set(ref _clock, value); }
    public string Source { get => _source; set => Set(ref _source, value); }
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
/// Revizyon 75: bütün girişler YARIŞ DERECESİ (resmi yarış / grup startından = Gun Time referansı, SS:dd:ss[.fff]); START varsayılanı 00:00:00.
/// Mutlak geçiş zamanı arka planda resmi starttan hesaplanır; resmi start bilinmiyorsa giriş kapalıdır (sahte saat yok).
/// START ve FINISH girilince eksik ara noktalar metre oranıyla hesaplanır ("Tahmini", turuncu); gerçek chip geçişleri korunur ve dayanak olur.
/// Hesaplanan ara zaman elle değiştirilebilir ("Manuel"). Kaydet = tek atomik işlem (tek Geri Al); Vazgeç = hiçbir şey yazılmaz.
/// Revizyon 76: START, FINISH ve tablo satırları ortak <see cref="DegreeBoxes"/> (Saat / Dakika / Saniye; salise yok, kesirli saniye 0).
/// Mevcut chip geçişi olan START / FINISH ve kilitli satırlar metin olarak (milisaniyesiyle) gösterilir, değiştirilmez.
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
    private readonly TextBlock _messages = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Tag = "degree:messages" };
    private readonly ObservableCollection<DegreeItem> _items = [];
    private readonly Dictionary<int, DateTime> _edits = [];
    private readonly HashSet<int> _badEdits = [];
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
        Width = 980;
        Height = 700;
        MinWidth = 760;
        MinHeight = 480;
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
        _startFixed = startRow is { CanEnter: false };
        _finishFixed = finishRow is { CanEnter: false };
        _official = _sheet.OfficialStart;
        // Mevcut geçiş (gerçek / manuel) derecesiyle gösterilir ve değiştirilmez; START varsayılanı 00:00:00 (geç start alan sporcu için değiştirilir).
        // Revizyon 76: START / FINISH kutuları 0 : 0 : 0 ile başlar; mevcut geçiş metin olarak (milisaniyesiyle, değiştirilmez).
        _startFixedText.Text = startRow is { CanEnter: false } ? RaceDegree.Text(RaceDegree.FromAbsolute(_official, startRow.Time)) + " (mevcut geçiş)" : "";
        _finishFixedText.Text = finishRow is { CanEnter: false } ? RaceDegree.Text(RaceDegree.FromAbsolute(_official, finishRow.Time)) + " (mevcut geçiş)" : "";
        _start.IsEnabled = _official is not null;
        _finish.IsEnabled = _official is not null;
        foreach (string s in new[] { "Kamera kaydı", "Hakem / görevli kaydı", "Yedek reader", "Fotofiniş", "Diğer doğrulanabilir kaynak" }) _source.Items.Add(s);

        foreach (var r in rows)
        {
            bool locked = r.Source is PassSource.Real or PassSource.Manual or PassSource.Corrected || r.Role == PointKind.Start && ReferenceEquals(r, startRow)
                          || ReferenceEquals(r, finishRow);
            _items.Add(new DegreeItem
            {
                Index = r.Index, Point = PointLabel(r), Locked = locked, Editable = !locked && _official is not null,
                Metres = MetreInput.Display(r.Role == PointKind.Start ? 0 : r.Metres),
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
                       : "Yarış derecesi = resmi starttan geçen süre (Gun Time): Saat / Dakika / Saniye. Günün saati GİRİLMEZ; mutlak geçiş zamanı resmi starttan hesaplanır. FINISH, kutulara yazınca kullanılır.") +
                   (startRow is null ? "  Parkurda Start noktası yok: START yalnızca ara hesap dayanağıdır (0 m), kaydedilmez." : "") +
                   (_startFixed ? "  START'ta mevcut geçiş var (değiştirilmez)." : "") + (_finishFixed ? "  FINISH'te mevcut geçiş var (değiştirilmez)." : ""),
            Style = (Style)Application.Current.Resources["Small"], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
        };

        BuildGrid();
        var meta = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        meta.Children.Add(Caption("Kaynak"));
        meta.Children.Add(_source);
        meta.Children.Add(Caption("Neden *"));
        meta.Children.Add(_reason);
        if (_sheet.ResultsFinal)
        {
            meta.Children.Add(Caption("Onaylayan yetkili *"));
            meta.Children.Add(_approver);
        }
        var legend = new TextBlock
        {
            Text = "Kaynak: Chip = gerçek reader okuması · Manuel = operatörün girdiği zaman · Tahmini (turuncu) = sistemin metre oranıyla hesapladığı ara zaman " +
                   "(Gun / Mat Time ve sıralamaya girmez; sonradan gerçek chip gelince geçmişe alınır). Ham chip okumaları ve resmi start değişmez.",
            Style = (Style)Application.Current.Resources["Small"], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
        };

        var save = new Button { Content = "Kaydet", IsDefault = false, MinWidth = 110, Style = (Style)Application.Current.Resources["PrimaryButton"], Tag = "degree:save" };
        save.Click += (_, _) => Save();
        var cancel = new Button { Content = "Vazgeç", IsCancel = true, MinWidth = 92, Margin = new Thickness(8, 0, 0, 0), Tag = "degree:cancel" };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);

        var top = new StackPanel();
        top.Children.Add(info);
        top.Children.Add(times);
        top.Children.Add(hint);
        var bottom = new StackPanel();
        bottom.Children.Add(meta);
        bottom.Children.Add(legend);
        bottom.Children.Add(_accept);
        bottom.Children.Add(_messages);
        bottom.Children.Add(buttons);
        var dock = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(top);
        dock.Children.Add(bottom);
        dock.Children.Add(_grid);
        Content = dock;

        _start.UserChanged += (_, _) => Recalculate();
        _finish.UserChanged += (_, _) => Recalculate();
        WindowFrame.Apply(this); // Revizyon 47: ortak özel başlık çubuğu
        Recalculate();
    }

    /// <summary>Son hesap (tanılama / test).</summary>
    internal DegreePlan? Plan => _plan;
    internal IReadOnlyList<DegreeItem> Items => _items;
    internal DegreeBoxes StartBox => _start;
    internal DegreeBoxes FinishBox => _finish;
    internal TextBox ReasonBox => _reason;
    internal TextBlock TotalText => _total;
    internal TextBlock Messages => _messages;
    internal CheckBox AcceptWarnings => _accept;
    internal DataGrid Grid => _grid;

    private string PointLabel(ManualSheetRow r)
    {
        string role = r.Role switch { PointKind.Start => "START", PointKind.Finish => "FINISH", _ => "" };
        return role.Length > 0 && !string.Equals(r.Point.Name, role, StringComparison.OrdinalIgnoreCase) ? $"{role} · {r.Point.Name}" : r.Point.Name;
    }

    private void BuildGrid()
    {
        _grid.ItemsSource = _items;
        _grid.Columns.Add(new DataGridTextColumn { Header = "KONTROL NOKTASI", Binding = new Binding(nameof(DegreeItem.Point)), IsReadOnly = true, Width = 190 });
        _grid.Columns.Add(new DataGridTextColumn { Header = "MESAFE", Binding = new Binding(nameof(DegreeItem.Metres)), IsReadOnly = true, Width = 110 });
        // Revizyon 75 / 76: düzenlenen değer yarış derecesi (Gun Time) — düzenlenebilir satırda ortak Saat / Dakika / Saniye kutuları, kilitli satırda
        // metin (milisaniyesiyle). Geçiş saati salt okunur.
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
            Header = "DERECE (GUN TIME) — SAAT : DAKİKA : SANİYE", Width = 300, IsReadOnly = true, CellTemplate = new DataTemplate { VisualTree = cell },
        });
        _grid.Columns.Add(new DataGridTextColumn { Header = "GEÇİŞ SAATİ (SALT OKUNUR)", Binding = new Binding(nameof(DegreeItem.Clock)), IsReadOnly = true, Width = 210, FontFamily = new FontFamily("Consolas") });
        _grid.Columns.Add(new DataGridTextColumn { Header = "KAYNAK", Binding = new Binding(nameof(DegreeItem.Source)), IsReadOnly = true, Width = 120 });
        _grid.Columns.Add(new DataGridTextColumn { Header = "NOT", Binding = new Binding(nameof(DegreeItem.Note)), IsReadOnly = true, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        GridLook.Apply(_grid);
        _grid.RowHeight = 34;   // Revizyon 76: satırdaki Saat / Dakika / Saniye kutuları kırpılmasın
        var rowStyle = new Style(typeof(DataGridRow), _grid.RowStyle);
        var est = new DataTrigger { Binding = new Binding(nameof(DegreeItem.Estimated)), Value = true };
        est.Setters.Add(new Setter(ForegroundProperty, Theme.Brush("AccentBrush")));   // Tahmini: turuncu
        rowStyle.Triggers.Add(est);
        var man = new DataTrigger { Binding = new Binding(nameof(DegreeItem.Manual)), Value = true };
        man.Setters.Add(new Setter(FontWeightProperty, FontWeights.SemiBold));
        rowStyle.Triggers.Add(man);
        var bad = new DataTrigger { Binding = new Binding(nameof(DegreeItem.Invalid)), Value = true };
        bad.Setters.Add(new Setter(ForegroundProperty, Theme.Brush("RedBrush")));
        rowStyle.Triggers.Add(bad);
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

    /// <summary>Revizyon 76: ara satıra Saat / Dakika / Saniye kutularından derece (tam saniye).</summary>
    internal void EditRow(DegreeItem item, TimeSpan degree)
    {
        if (item.Locked || _official is not DateTime g) return;
        _badEdits.Remove(item.Index);
        _edits[item.Index] = g + TimeSpan.FromSeconds(Math.Floor(Math.Max(0, degree.TotalSeconds)));
        Recalculate();
    }

    /// <summary>Ara satıra metinle yarış derecesi (tanılama; boş = hesaplanan değere dön, kesirli saniye atılır).</summary>
    internal void EditRow(DegreeItem item, string text)
    {
        if (item.Locked || _official is null) return;
        text = (text ?? "").Trim();
        string current = _plan?.Rows[item.Index] is { Source: DegreeSource.Estimated } er ? DegreeText(er.Time) : "";
        _badEdits.Remove(item.Index);
        if (text.Length == 0 || (text == current && !_edits.ContainsKey(item.Index)))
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
        RaceDegree.TryParse(text, out var degree) ? RaceDegree.ToAbsolute(_official, TimeSpan.FromSeconds(Math.Floor(degree.TotalSeconds))) : null;

    /// <summary>Kutulardaki derece → mutlak zaman; kutu geçersizse null.</summary>
    private DateTime? BoxTime(DegreeBoxes box) => box.TryGetValue(out var v, out string? _) ? RaceDegree.ToAbsolute(_official, v) : null;

    /// <summary>FINISH yalnızca kullanıcı yazınca (ya da 0'dan büyükse) kullanılır; START her zaman (varsayılan 00:00:00).</summary>
    private bool FinishEntered => _finish.IsEdited || _finish.Value > TimeSpan.Zero;

    private string DegreeText(DateTime? time) => RaceDegree.Text(RaceDegree.FromAbsolute(_official, time));

    private void Recalculate()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var problems = new List<string>();
            DateTime? start = null, finish = null;
            if (_official is null) problems.Add("Resmi start (yarış / grup) bilinmiyor: derece girilemez ve mutlak zaman hesaplanmaz.");
            else
            {
                if (!_startFixed)
                {
                    start = BoxTime(_start);
                    if (start is null) problems.Add("START derecesi geçersiz: " + (_start.TryGetValue(out TimeSpan _, out string? se) ? "" : se));
                }
                if (!_finishFixed && FinishEntered)
                {
                    finish = BoxTime(_finish);
                    if (finish is null) problems.Add("FINISH derecesi geçersiz: " + (_finish.TryGetValue(out TimeSpan _, out string? fe) ? "" : fe));
                }
            }
            _plan = _rt.PlanManualDegree(_sheet, start, finish, _edits);
            foreach (var row in _plan.Rows)
            {
                var item = _items[row.Index];
                item.Time = row.Time is null && _badEdits.Contains(row.Index) ? item.Time : DegreeText(row.Time);
                if (RaceDegree.FromAbsolute(_official, row.Time) is TimeSpan dg) item.Degree = TimeSpan.FromSeconds(Math.Floor(Math.Max(0, dg.TotalSeconds)));
                // Gerçek reader okuması kendi saat biçiminde; manuel / tahmini satırda dereceden hesaplanan saat (salt okunur).
                item.Clock = ManualDegreePlanner.Text(row.Time);
                item.Source = row.Source == DegreeSource.Missing ? (_badEdits.Contains(row.Index) ? "Geçersiz" : "Eksik") : row.SourceText;
                item.Estimated = row.Source == DegreeSource.Estimated;
                item.Manual = row.Source == DegreeSource.Manual;
                item.Invalid = _badEdits.Contains(row.Index) || _plan.Issues.Any(i => i.SlotIndex == row.Index && i.Level == IssueLevel.Error);
                item.Note = string.Join(" ", new[] { row.Note }.Concat(_plan.Issues.Where(i => i.SlotIndex == row.Index).Select(i => i.Message)).Where(s => s.Length > 0));
            }
            foreach (int bad in _badEdits) problems.Add($"{_items[bad].Point}: geçersiz derece ({RaceDegree.FormatHint}).");
            _total.Text = _plan.Total is TimeSpan tt ? RaceDegree.Text(tt) : "—";
            var general = _plan.Issues.Where(i => i.SlotIndex < 0).Select(i => i.Message);
            ShowMessages([.. problems, .. general], _plan.HasErrors || problems.Count > 0 ? "RedBrush" : _plan.HasWarnings ? "AmberBrush" : "MutedBrush");
            _accept.Visibility = _plan.HasWarnings ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _refreshing = false;
        }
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
        DateTime? start = _startFixed ? null : BoxTime(_start);
        DateTime? finish = _finishFixed || !FinishEntered ? null : _plan?.Finish;
        try
        {
            var result = _rt.SaveManualDegree(new ManualDegreeRequest(_sheet.Athlete.Bib, start, finish, new Dictionary<int, DateTime>(_edits),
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
