using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Timing.App;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 57: "NOKTALAR VE GEÇİŞ SÜRELERİ" sütunu. Yalnızca görünüm: değerler Revizyon 17 / 32'deki gibi sporcunun kendi
/// parkurundan (<see cref="AthleteRow.Passes"/>, <see cref="AthleteRow.Layouts"/>); hesap, resmi süre ve dışa aktarma değişmez.
/// <list type="bullet">
/// <item>Sütun başlığında ana başlık ve altında mesafenin parkur noktaları (Start, TP'ler, Finish) birer açık mavi kutucuk; nokta
/// adları satırlarda tekrar edilmez. Her derece aynı genişlikte, köşeli, ince çerçeveli kutucukta (Excel hücresi gibi hizalı;
/// satır yüksekliği değişmez). Manuel (mavi), tahmini (turuncu "~") ve geçilmemiş (soluk --:--:--) renkleri korunur.</item>
/// <item>Başlıktaki noktalar görünümdeki mesafenin gerçek parkurundan gelir (sabit nokta yok). Görünümde farklı nokta dizili
/// mesafeler varsa (Tüm Sporcular, grup, arama) satırlar mesafeye göre gruplanır; her grup başlığı kendi noktalarını aynı hizada
/// gösterir ve sütun başlığı dikey kaydırmada en üstteki grubun noktalarına geçer.</item>
/// <item>Ortak Start / Finish: motorun parkur yuvaları (<c>GetCourseSlots</c>) zaten iki ayrı yuva verir → iki ayrı kutucuk.</item>
/// </list>
/// </summary>
public partial class MainWindow
{
    /// <summary>Bir geçiş kutucuğunun genişliği (Consolas 12: "~00:00:00" sığar).</summary>
    internal const double PassBoxWidth = 66;

    /// <summary>Hücre içi kaydırma: ExcelCell dolgusu (6) + bu değer = sütun başlığı dolgusu (8) → kutucuklar başlıkla aynı hizada.</summary>
    private const double PassCellInset = 2;

    private const double HeaderLeftPad = 8, HeaderRightPad = 14;

    private PassesHeader? _passesHeader;
    private DataGridColumn? _passesColumn;
    private readonly PassesGeometry _passGeometry = new();
    private Dictionary<int, PassGroup> _passGroups = [];
    private IReadOnlyDictionary<int, IReadOnlyList<PassSlot>>? _passGroupLayouts;
    private PassGroup _noLayoutGroup = new(0, "", [], int.MaxValue);
    private bool _passHooksReady;
    private Dictionary<int, IReadOnlyList<string>> _passNames = [];
    private List<int> _passOrder = [];

    /// <summary>Sütun başlığı (tanılama ve testler için).</summary>
    internal PassesHeader? PassesHeaderForDiagnostics => _passesHeader;

    /// <summary>Satırlar şu anda mesafeye göre gruplanmış mı (tanılama).</summary>
    internal bool PassesGrouped => _view is { GroupDescriptions.Count: > 0 };

    private DataGridColumn BuildPassesColumn()
    {
        _passesHeader = new PassesHeader(Loc.T("Col.Passes"), PassBoxTemplate(header: true));
        _passesColumn = new DataGridTemplateColumn { CellTemplate = PassCellTemplate(), CanUserResize = false };
        return _passesColumn;
    }

    /// <summary>Tek kutucuk: başlıkta nokta adı (açık mavi), hücrede derece. Genişlik sabit; köşe yuvarlatması yok.</summary>
    internal static DataTemplate PassBoxTemplate(bool header)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        var box = new FrameworkElementFactory(typeof(Border));
        box.SetValue(FrameworkElement.WidthProperty, PassBoxWidth);
        box.SetValue(Border.BorderThicknessProperty, new Thickness(0, 1, 1, 1));
        box.SetValue(Border.PaddingProperty, new Thickness(2, 0, 2, 0));
        box.SetResourceReference(Border.BorderBrushProperty, "GridLineBrush");
        if (header)
        {
            text.SetBinding(TextBlock.TextProperty, new Binding(nameof(PassSlot.Name)));
            text.SetResourceReference(TextBlock.ForegroundProperty, "PassHeadTextBrush");
            text.SetValue(TextBlock.FontSizeProperty, 11.0);
            text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            box.SetResourceReference(Border.BackgroundProperty, "PassHeadBrush");
            box.SetBinding(ToolTipProperty, new Binding(nameof(PassSlot.Tip)));
        }
        else
        {
            text.SetBinding(TextBlock.TextProperty, new Binding(nameof(PassCell.Text)));
            text.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(PassCell.Brush)));
            text.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Consolas"));
            text.SetValue(TextBlock.FontSizeProperty, 12.0);
            box.SetResourceReference(Border.BackgroundProperty, "PassBoxBrush");
            box.SetBinding(ToolTipProperty, new Binding(nameof(PassCell.Tip)));
        }
        box.AppendChild(text);
        return new DataTemplate { VisualTree = box };
    }

    /// <summary>Kutucuk dizisi: sol çizgi dış çerçevede, her kutucuk kendi üst / sağ / alt çizgisini çizer (Excel hücreleri gibi).</summary>
    private static FrameworkElementFactory BoxRow(BindingBase items, DataTemplate itemTemplate)
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        var list = new FrameworkElementFactory(typeof(ItemsControl));
        list.SetBinding(ItemsControl.ItemsSourceProperty, items);
        list.SetValue(ItemsControl.ItemTemplateProperty, itemTemplate);
        list.SetValue(ItemsControl.ItemsPanelProperty, new ItemsPanelTemplate(panel));
        list.SetValue(UIElement.FocusableProperty, false);
        list.SetValue(System.Windows.Input.KeyboardNavigation.IsTabStopProperty, false);
        var frame = new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.BorderThicknessProperty, new Thickness(1, 0, 0, 0));
        frame.SetResourceReference(Border.BorderBrushProperty, "GridLineBrush");
        frame.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        frame.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        frame.AppendChild(list);
        return frame;
    }

    private static DataTemplate PassCellTemplate()
    {
        var row = BoxRow(new Binding(nameof(AthleteRow.Passes)), PassBoxTemplate(header: false));
        row.SetValue(FrameworkElement.MarginProperty, new Thickness(PassCellInset, 0, 0, 0));
        return new DataTemplate { VisualTree = row };
    }

    /// <summary>Grup başlığı: mesafe adı ve sporcu sayısı solda; nokta kutucukları "NOKTALAR VE GEÇİŞ SÜRELERİ" sütunuyla aynı hizada.</summary>
    private DataTemplate PassGroupHeaderTemplate()
    {
        var grid = new FrameworkElementFactory(typeof(Grid));
        grid.SetResourceReference(Panel.BackgroundProperty, "Panel2Brush");
        var title = new FrameworkElementFactory(typeof(TextBlock));
        var text = new MultiBinding { StringFormat = "{0}  ({1:N0})" };
        text.Bindings.Add(new Binding("Name." + nameof(PassGroup.Title)));
        text.Bindings.Add(new Binding(nameof(CollectionViewGroup.ItemCount)));
        title.SetBinding(TextBlock.TextProperty, text);
        title.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        title.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        title.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0));
        title.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        title.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        title.SetBinding(FrameworkElement.MaxWidthProperty, new Binding(nameof(PassesGeometry.TitleWidth)) { Source = _passGeometry });
        var boxes = BoxRow(new Binding("Name." + nameof(PassGroup.Slots)), PassBoxTemplate(header: true));
        boxes.SetBinding(FrameworkElement.MarginProperty, new Binding(nameof(PassesGeometry.BoxMargin)) { Source = _passGeometry });
        grid.AppendChild(boxes);
        grid.AppendChild(title);
        return new DataTemplate { VisualTree = grid };
    }

    /// <summary>
    /// Grup kabı: başlık + satırlar, girintisiz. WPF'in varsayılan GroupItem şablonu satırları 5 px içeri alır; bu, satırları sütun
    /// başlığından kaydırıp kutucuk hizasını bozuyordu. Adlar (PART_Header, ItemsPresenter) gruplu sanallaştırma için korunur.
    /// </summary>
    private static Style FlatGroupItemStyle()
    {
        var stack = new FrameworkElementFactory(typeof(StackPanel));
        var header = new FrameworkElementFactory(typeof(ContentPresenter), "PART_Header");
        var items = new FrameworkElementFactory(typeof(ItemsPresenter), "ItemsPresenter");
        stack.AppendChild(header);
        stack.AppendChild(items);
        var style = new Style(typeof(GroupItem));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(GroupItem)) { VisualTree = stack }));
        return style;
    }

    private void EnsurePassHooks()
    {
        if (_passHooksReady) return;
        _passHooksReady = true;
        // Gruplamada da sanallaştırma sürer (büyük yarışlarda performans korunur).
        VirtualizingPanel.SetIsVirtualizingWhenGrouping(AthleteGrid, true);
        AthleteGrid.GroupStyle.Add(new GroupStyle { HeaderTemplate = PassGroupHeaderTemplate(), ContainerStyle = FlatGroupItemStyle(), HidesIfEmpty = true });
        // Sütun genişliği / sırası / görünürlüğü değişince içerik genişliği değişir → ScrollChanged; dikey kaydırmada sabit başlık.
        AthleteGrid.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            UpdatePassGeometry();
            if (e.VerticalChange != 0 || e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0) UpdateStickyPassHeader();
        }));
    }

    /// <summary>
    /// Görünümdeki mesafelere göre başlık kutucuklarını, sütun genişliğini ve gerekirse mesafe gruplamasını ayarlar. Tablo yeniden
    /// kurulunca ve süzgeç (sol panelde mesafe seçimi, durum, arama …) değişince çağrılır. Yalnızca görünüm.
    /// </summary>
    internal void UpdatePassesLayout()
    {
        if (_view is not { } view || _passesColumn is null || _passesHeader is null) return;
        EnsurePassHooks();
        var layouts = AthleteRow.Layouts;
        if (!ReferenceEquals(layouts, _passGroupLayouts)) RebuildPassGroups(layouts, view);

        var visible = new HashSet<int>();
        foreach (AthleteRow row in view)
        {
            if (!row.A.IsUnregistered) visible.Add(row.A.RaceId);
        }
        // Karar arayüzden bağımsız modülde (birim testli): seçili mesafe → o parkur; farklı nokta dizileri → mesafe grupları.
        var plan = PassColumnLayout.Decide(visible, Vm.SelectedRace is { IsRace: true } card ? card.Id : 0, _passNames, _passOrder);
        if (plan.Grouped != view.GroupDescriptions.Count > 0)
        {
            if (plan.Grouped) view.GroupDescriptions.Add(new PassGroupDescription(GroupOf));
            else view.GroupDescriptions.Clear();
        }
        _passesColumn.Width = PassesColumnWidth(plan.MaxPoints);
        if (plan.Grouped)
        {
            UpdateStickyPassHeader();
        }
        else
        {
            _passesHeader.Show(plan.HeaderRace > 0 ? layouts[plan.HeaderRace] : [], "");
        }
        UpdatePassGeometry();
    }

    private void RebuildPassGroups(IReadOnlyDictionary<int, IReadOnlyList<PassSlot>> layouts, ListCollectionView view)
    {
        _passGroupLayouts = layouts;
        var races = Rt?.Engine.Races ?? [];
        _passNames = layouts.ToDictionary(k => k.Key, k => (IReadOnlyList<string>)[.. k.Value.Select(s => s.Name)]);
        _passOrder = [.. races.Select(r => r.Id)];
        _passGroups = races.Select((r, i) => new PassGroup(r.Id, r.Name, layouts.GetValueOrDefault(r.Id) ?? [], i))
            .ToDictionary(g => g.RaceId);
        _noLayoutGroup = new PassGroup(0, En ? "No distance / course" : "Mesafesiz / parkursuz", [], int.MaxValue);
        if (view.GroupDescriptions.Count > 0)
        {
            view.GroupDescriptions.Clear();
            view.GroupDescriptions.Add(new PassGroupDescription(GroupOf));
        }
    }

    /// <summary>Tanılama: görünümün bölümleri — gruplu görünümde mesafe grupları (sırasıyla), değilse tek bölüm. Sıralama her bölümün
    /// içinde geçerlidir (Revizyon 57: farklı parkurlar ayrı gruplarda).</summary>
    internal List<List<AthleteRow>> ViewSegments() => _view is not { } view ? []
        : view.Groups is { Count: > 0 } groups && view.GroupDescriptions.Count > 0
            ? [.. groups.OfType<CollectionViewGroup>().Select(g => g.Items.OfType<AthleteRow>().ToList())]
            : [[.. view.Cast<AthleteRow>()]];

    /// <summary>Tanılama: beklenen görünüm sırası — gruplu görünümde her mesafe grubu kendi içinde sıralanır, gruplar mesafe sırasıyla.</summary>
    internal IEnumerable<AthleteRow> InGroupOrder(IEnumerable<AthleteRow> rows, Func<IEnumerable<AthleteRow>, IEnumerable<AthleteRow>> sort) =>
        PassesGrouped ? rows.GroupBy(GroupOf).OrderBy(g => g.Key.Order).SelectMany(g => sort(g)) : sort(rows);

    private PassGroup GroupOf(AthleteRow row) =>
        !row.A.IsUnregistered && _passGroups.TryGetValue(row.A.RaceId, out var g) && g.Slots.Count > 0 ? g : _noLayoutGroup;


    /// <summary>Sütun genişliği: başlık dolgusu + kutucuklar; ana başlık her zaman sığar.</summary>
    private double PassesColumnWidth(int boxes)
    {
        double title = _passesHeader?.TitleWidth() ?? 0;
        return Math.Ceiling(Math.Max(HeaderLeftPad + 1 + boxes * PassBoxWidth, title) + HeaderRightPad);
    }

    /// <summary>Gruplu görünümde sütun başlığı, tablonun en üstünde görünen grubun (mesafenin) noktalarını gösterir.</summary>
    private void UpdateStickyPassHeader()
    {
        if (_passesHeader is null || _view is not { GroupDescriptions.Count: > 0 } view) return;
        var group = TopVisibleGroup()
            ?? view.Groups?.OfType<CollectionViewGroup>().Select(g => g.Name).OfType<PassGroup>().FirstOrDefault();
        _passesHeader.Show(group?.Slots ?? [], group?.Title ?? "");
    }

    private PassGroup? TopVisibleGroup()
    {
        if (_passesHeader is null || UiTree.FindAncestor<System.Windows.Controls.Primitives.DataGridColumnHeader>(_passesHeader) is not { ActualHeight: > 0 } head) return null;
        double y = head.TranslatePoint(new Point(0, head.ActualHeight), AthleteGrid).Y + 3;
        if (y <= 0 || y >= AthleteGrid.ActualHeight) return null;
        var hit = AthleteGrid.InputHitTest(new Point(Math.Min(24, Math.Max(1, AthleteGrid.ActualWidth - 1)), y));
        if (UiTree.FindAncestor<DataGridRow>(hit) is { Item: AthleteRow row }) return GroupOf(row);
        return UiTree.FindAncestor<GroupItem>(hit) is { DataContext: CollectionViewGroup { Name: PassGroup g } } ? g : null;
    }

    /// <summary>Grup başlığındaki kutucukların sol konumu = satırlarda "NOKTALAR VE GEÇİŞ SÜRELERİ" hücresinin kutucuk konumu.</summary>
    private void UpdatePassGeometry()
    {
        if (_passesColumn is null) return;
        double x = AthleteGrid.CellsPanelHorizontalOffset;
        foreach (var c in AthleteGrid.Columns)
        {
            if (c.Visibility == Visibility.Visible && c.DisplayIndex < _passesColumn.DisplayIndex) x += c.ActualWidth;
        }
        _passGeometry.Update(x + 6 + PassCellInset, Math.Max(0, x + 6 - 16));
    }
}

/// <summary>Revizyon 57: sütun başlığı — ana başlık ve altında nokta kutucukları. <see cref="ToString"/> ana başlığı verir.</summary>
internal sealed class PassesHeader : StackPanel
{
    private readonly TextBlock _title;
    private readonly TextBlock _race;

    public PassesHeader(string title, DataTemplate boxTemplate)
    {
        Orientation = Orientation.Vertical;
        _title = new TextBlock { Text = title, FontWeight = FontWeights.Bold };
        _race = new TextBlock { Margin = new Thickness(6, 0, 0, 0), FontWeight = FontWeights.Normal };
        _race.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 3) };
        line.Children.Add(_title);
        line.Children.Add(_race);
        Children.Add(line);
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(OrientationProperty, Orientation.Horizontal);
        Boxes = new ItemsControl
        {
            ItemTemplate = boxTemplate,
            ItemsPanel = new ItemsPanelTemplate(panel),
            Focusable = false,
        };
        var frame = new Border { BorderThickness = new Thickness(1, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Child = Boxes };
        frame.SetResourceReference(Border.BorderBrushProperty, "GridLineBrush");
        Children.Add(frame);
    }

    /// <summary>Nokta kutucukları (ItemsSource = <see cref="PassSlot"/> listesi).</summary>
    internal ItemsControl Boxes { get; }

    internal string Title => _title.Text;

    /// <summary>Gruplu görünümde başlığın ait olduğu mesafe ("" = tek düzen).</summary>
    internal string RaceName { get; private set; } = "";

    internal IReadOnlyList<PassSlot> Slots { get; private set; } = [];

    internal void Show(IReadOnlyList<PassSlot> slots, string raceName)
    {
        if (!ReferenceEquals(slots, Slots)) Boxes.ItemsSource = slots;
        Slots = slots;
        RaceName = raceName;
        _race.Text = raceName.Length > 0 ? "· " + raceName : "";
    }

    internal double TitleWidth()
    {
        _title.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = _title.DesiredSize.Width;
        return w > 0 ? w + 8 : Title.Length * 7.5 + 8;
    }

    public override string ToString() => Title;
}

/// <summary>Revizyon 57: grup başlığı kutucuklarının konumu (bağlama kaynağı).</summary>
internal sealed class PassesGeometry : ObservableObject
{
    private Thickness _boxMargin;
    private double _titleWidth = 120;

    public Thickness BoxMargin { get => _boxMargin; private set => Set(ref _boxMargin, value); }

    public double TitleWidth { get => _titleWidth; private set => Set(ref _titleWidth, value); }

    public void Update(double boxLeft, double titleWidth)
    {
        BoxMargin = new Thickness(Math.Round(boxLeft), 0, 0, 0);
        TitleWidth = Math.Max(40, Math.Round(titleWidth));
    }
}

/// <summary>Revizyon 57: mesafe grubu (grup anahtarı; mesafe başına tek örnek → başvuru eşitliğiyle eşleşir).</summary>
public sealed class PassGroup(int raceId, string title, IReadOnlyList<PassSlot> slots, int order)
{
    public int RaceId { get; } = raceId;
    public string Title { get; } = title;
    public IReadOnlyList<PassSlot> Slots { get; } = slots;
    public int Order { get; } = order;
    public override string ToString() => Title;
}

/// <summary>Revizyon 57: satırları mesafeye göre gruplar (yansımasız; gruplar mesafe sırasıyla).</summary>
internal sealed class PassGroupDescription : GroupDescription
{
    private readonly Func<AthleteRow, PassGroup> _key;

    public PassGroupDescription(Func<AthleteRow, PassGroup> key)
    {
        _key = key;
        CustomSort = Comparer<object>.Create((a, b) => OrderOf(a).CompareTo(OrderOf(b)));
    }

    private static int OrderOf(object o) => o is CollectionViewGroup { Name: PassGroup g } ? g.Order : int.MaxValue;

    public override object GroupNameFromItem(object item, int level, CultureInfo culture) => _key((AthleteRow)item);
}
