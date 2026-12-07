using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Ana pencere: yerleşim, sol navigasyon, sporcu tablosu, sekmeler.
/// İletişim pencereleri MainWindow.Dialogs.cs, tanılama MainWindow.Diagnostics.cs içindedir.
/// Bu sınıf yalnızca gösterim yapar; timing hesabı ve donanım haberleşmesi Timing.App / Timing.Racing / Timing.Reader katmanlarındadır.
/// </summary>
public partial class MainWindow : Window
{
    private ListCollectionView? _view;
    private List<ColumnDef> _columns = [];
    private string? _sortKey;
    private bool _sortDescending;
    private bool _navSuppress;
    private int _lastViewNav;

    public MainWindow()
    {
        InitializeComponent();
        WindowFrame.Apply(this); // Revizyon 47: ortak özel başlık çubuğu
        InitAssistantButton();   // Revizyon 26
        InitReaderBar();         // Revizyon 54: Reader Ekle + reader kartları
        Language = System.Windows.Markup.XmlLanguage.GetLanguage("tr-TR");
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is not MainViewModel vm) return;
            _sortKey = vm.Settings.SortKey;
            _sortDescending = vm.Settings.SortDescending;
            vm.RowsReloaded += RebuildTable;
            vm.RuntimeAttached += OnRuntimeAttached;
            vm.RuntimeClosing += _ =>
            {
                if (Dispatcher.CheckAccess()) CloseSetupWizard();
                else Dispatcher.Invoke(CloseSetupWizard);
            };
            vm.FilterChanged += RefreshFilter;
            vm.SettingsApplied += ApplyWindowSettings;
            RestorePlacement();
            ApplyWindowSettings();
            _navSuppress = true;
            NavList.SelectedIndex = 0;
            _navSuppress = false;
        };
    }

    private MainViewModel Vm => (MainViewModel)DataContext;
    private EventRuntime? Rt => Vm.Runtime;
    private static bool En => Loc.Instance.Language == "en";

    // ================================================================== sporcu tablosu
    private void RebuildTable()
    {
        var sw = Stopwatch.StartNew();
        if (_columns.Count > 0) CaptureColumnPrefs();
        _columns = ColumnDef.Build();
        AthleteGrid.ItemsSource = null;
        AthleteGrid.Columns.Clear();
        AthleteGrid.Columns.Add(BuildRankColumn());   // Revizyon 27: seçim kutusu yerine Sıra

        var s = Vm.Settings;
        var built = new List<(string Key, DataGridColumn Column)>();
        foreach (var def in _columns)
        {
            DataGridColumn column = def.Key == "Status" ? BuildStatusColumn(def) : def.Key == ColumnDef.PassesKey ? BuildPassesColumn() : new DataGridTextColumn
            {
                Binding = new Binding(def.Path) { Mode = BindingMode.OneWay },
                FontFamily = def.Mono ? new FontFamily("Consolas") : SystemFonts.MessageFontFamily,
            };
            if (!def.Mono && column is DataGridTextColumn text) text.ClearValue(DataGridTextColumn.FontFamilyProperty);
            if (def.IsTime && column is DataGridTextColumn time) time.ElementStyle = GridLook.TimeText;
            column.Header = def.Header;
            column.Width = s.ColumnWidths.TryGetValue(def.Key, out double w) && w >= 24 ? w : def.Width;
            column.SortMemberPath = def.Key;
            column.CanUserSort = true;
            column.Visibility = s.HiddenColumns.Contains(def.Key) || (def.Key == "Gender" && !s.DisplayGender) ? Visibility.Collapsed : Visibility.Visible;
            if (def.Key == _sortKey) column.SortDirection = _sortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending;
            AthleteGrid.Columns.Add(column);
            built.Add((def.Key, column));
        }

        // Kayıtlı sütun sırası (Sıra sütunu her zaman ilk sütun). Kayıtlı sırada olmayan ara nokta sütunları
        // (ör. yeni yarışın kontrol noktaları) Gun Time / Mat Time bloğunun hemen arkasına yerleşir (Revizyon 09).
        var order = s.ColumnOrder.ToList();
        // Revizyon 15: F.Lap, kayıtlı sırada yoksa Mat Time'ın (yoksa Gun Time'ın) hemen arkasına yerleşir: Gun, Mat, F.Lap, ara süreler.
        if (order.Count > 0 && !order.Contains(ColumnDef.FirstLapKey))
        {
            int mat = order.IndexOf(ColumnDef.MatKey) is int m && m >= 0 ? m : order.IndexOf("Gun");
            if (mat >= 0) order.Insert(mat + 1, ColumnDef.FirstLapKey);
        }
        // Revizyon 17: Geçiş Süreleri, kayıtlı sırada yoksa F.Lap'ın (yoksa Mat / Gun Time'ın) hemen arkasına yerleşir.
        if (order.Count > 0 && !order.Contains(ColumnDef.PassesKey))
        {
            int anchor = order.FindLastIndex(k => k is "Gun" or ColumnDef.MatKey or ColumnDef.FirstLapKey);
            if (anchor >= 0) order.Insert(anchor + 1, ColumnDef.PassesKey);
        }
        int display = 1;
        foreach (var (_, column) in built
                     .Select((b, i) => (b, i))
                     .OrderBy(x => order.IndexOf(x.b.Key) is int p && p >= 0 ? p : 10000 + x.i)
                     .Select(x => x.b))
        {
            column.DisplayIndex = display++;
        }

        GridLook.Apply(AthleteGrid); // Revizyon 09: Excel benzeri görünüm
        _view = new ListCollectionView(Vm.Rows) { Filter = o => Vm.Matches((AthleteRow)o) };
        // Revizyon 24: yarışın kayıtlı "Sırala" seçimi varsa o, yoksa kayıtlı sütun sıralaması.
        if (!ApplySavedResultSort() && _columns.FirstOrDefault(c => c.Key == _sortKey) is { } sort)
        {
            _view.CustomSort = new RowComparer(sort.Compare, _sortDescending, sort.Empty);
        }
        AttachRankNumbering(_view);   // Revizyon 27
        AthleteGrid.ItemsSource = _view;
        Vm.ReportVisibleCount(_view.Count);
        RefreshAthleteDetail();
        if (Vm.Rows.Count >= 20000) Trace.WriteLine($"Tablo bağlandı: {Vm.Rows.Count} satır, {sw.ElapsedMilliseconds} ms");
    }

    /// <summary>
    /// Revizyon 17: Geçiş Süreleri sütunu — sporcunun kendi mesafesinin parkur sırasıyla tüm süreleri tek hücrede (Start, TP'ler,
    /// Finish). Değerler sabit genişlikli yazıyla hizalıdır; her değerin ipucunda ait olduğu kontrol noktası yazar; geçilmemiş
    /// nokta "--:--:--" (soluk). Sütun genişletilebilir (satır yüksekliği sabit kalır; sığmayan değerler sütun genişletilince görünür).
    /// </summary>
    private static DataGridColumn BuildPassesColumn()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(PassCell.Text)));
        text.SetBinding(TextBlock.ToolTipProperty, new Binding(nameof(PassCell.Tip)));
        text.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(PassCell.Brush)));
        text.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Consolas"));
        text.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        var items = new FrameworkElementFactory(typeof(ItemsControl));
        items.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(AthleteRow.Passes)));
        items.SetValue(ItemsControl.ItemTemplateProperty, new DataTemplate { VisualTree = text });
        items.SetValue(ItemsControl.ItemsPanelProperty, new ItemsPanelTemplate(panel));
        items.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 0, 4, 0));
        items.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        items.SetValue(UIElement.FocusableProperty, false);
        items.SetValue(KeyboardNavigation.IsTabStopProperty, false);
        return new DataGridTemplateColumn { CellTemplate = new DataTemplate { VisualTree = items }, CanUserResize = true };
    }

    private static DataGridColumn BuildStatusColumn(ColumnDef def)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetValue(Border.PaddingProperty, new Thickness(6, 0, 6, 0));
        border.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
        border.SetBinding(Border.BorderBrushProperty, new Binding(nameof(AthleteRow.StatusBrush)));
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(AthleteRow.Status)));
        text.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(AthleteRow.StatusBrush)));
        text.SetValue(TextBlock.FontSizeProperty, 10.5);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        border.AppendChild(text);
        return new DataGridTemplateColumn { CellTemplate = new DataTemplate { VisualTree = border }, Width = def.Width };
    }

    /// <summary>Kullanıcının sütun genişliklerini ve sırasını ayarlara yazar (kapatıp açınca korunur).</summary>
    private void CaptureColumnPrefs()
    {
        var s = Vm.Settings;
        var columns = AthleteGrid.Columns.Where(c => c.SortMemberPath is { Length: > 0 } k && k != RankKey).ToList();
        if (columns.Count == 0) return;
        foreach (var c in columns)
        {
            double width = c.Width.IsAbsolute ? c.Width.Value : c.ActualWidth;
            if (width >= 24) s.ColumnWidths[c.SortMemberPath] = Math.Round(width);
        }
        var current = columns.OrderBy(c => c.DisplayIndex).Select(c => c.SortMemberPath).ToList();
        // Bu yarışta olmayan (ör. başka yarışın ara nokta) sütunların sırası korunur.
        s.ColumnOrder = [.. current, .. s.ColumnOrder.Where(k => !current.Contains(k))];
    }

    private void AthleteGrid_ColumnReordered(object? sender, DataGridColumnEventArgs e)
    {
        if (AthleteGrid.Columns[0].DisplayIndex != 0) AthleteGrid.Columns[0].DisplayIndex = 0;
        CaptureColumnPrefs();
        Vm.SaveSettings();
    }

    private void RefreshFilter()
    {
        if (_view is null) return;
        _view.Refresh();
        Vm.ReportVisibleCount(_view.Count);
    }

    private void AthleteGrid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (_view is null || _columns.FirstOrDefault(c => c.Key == e.Column.SortMemberPath) is not { } def) return;
        // Revizyon 24: açılır kutu sıralaması etkinse ilk tıklama o sütuna göre artan sıralar.
        bool fromCombo = SortCombo.SelectedIndex >= 0;
        _sortDescending = !fromCombo && _sortKey == def.Key && !_sortDescending;
        _sortKey = def.Key;
        ClearResultSortSelection();
        SortBy(def);
        foreach (var c in AthleteGrid.Columns) c.SortDirection = null;
        e.Column.SortDirection = _sortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        Vm.Settings.SortKey = _sortKey;
        Vm.Settings.SortDescending = _sortDescending;
        Vm.SaveSettings();
    }

    private void SortBy(ColumnDef def)
    {
        if (_view is null) return;
        _view.CustomSort = new RowComparer(def.Compare, _sortDescending, def.Empty);
        Vm.ReportVisibleCount(_view.Count);
    }

    private void SortByKey(string key, bool descending)
    {
        if (_columns.FirstOrDefault(c => c.Key == key) is not { } def) return;
        _sortKey = key;
        _sortDescending = descending;
        SortBy(def);
        foreach (var c in AthleteGrid.Columns) c.SortDirection = c.SortMemberPath == key ? (descending ? ListSortDirection.Descending : ListSortDirection.Ascending) : null;
    }

    /// <summary>Ekrandaki görünümün satırları (süzgeç ve sıralamayla).</summary>
    private List<AthleteRow> VisibleRows() => _view is null ? [] : [.. _view.Cast<AthleteRow>()];

    /// <summary>Tabloda seçili satırlar (Ctrl / Shift ile çoklu seçim). Revizyon 27: seçim kutuları kaldırıldı.</summary>
    private List<AthleteRow> TargetRows() => [.. AthleteGrid.SelectedItems.OfType<AthleteRow>()];

    private void Columns_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = ColumnsButton, Placement = PlacementMode.Bottom };
        foreach (var def in _columns)
        {
            var column = AthleteGrid.Columns.First(c => c.SortMemberPath == def.Key);
            var item = new MenuItem { Header = def.Header, IsCheckable = true, IsChecked = column.Visibility == Visibility.Visible, StaysOpenOnClick = true };
            item.Click += (_, _) =>
            {
                column.Visibility = item.IsChecked ? Visibility.Visible : Visibility.Collapsed;
                Vm.Settings.HiddenColumns.Remove(def.Key);
                if (!item.IsChecked) Vm.Settings.HiddenColumns.Add(def.Key);
                Vm.SaveSettings();
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var reset = new MenuItem { Header = En ? "Reset column widths and order" : "Sütun genişliği ve sırasını sıfırla" };
        reset.Click += (_, _) =>
        {
            Vm.Settings.ColumnWidths.Clear();
            Vm.Settings.ColumnOrder.Clear();
            Vm.Settings.HiddenColumns.Clear();
            Vm.SaveSettings();
            _columns = [];
            RebuildTable();
        };
        menu.Items.Add(reset);
        menu.IsOpen = true;
    }

    private void ExportMenu_Click(object sender, RoutedEventArgs e)
    {
        if (!NeedEvent()) return;
        var menu = new ContextMenu { PlacementTarget = ExportButton, Placement = PlacementMode.Bottom };
        void Add(string header, Func<Task> action)
        {
            var item = new MenuItem { Header = header };
            item.Click += async (_, _) => await RunDataAction(action);
            menu.Items.Add(item);
        }
        Add(En ? "Current view → Excel (.xlsx)" : "Ekrandaki görünüm → Excel (.xlsx)", () => ExportRowsAsync(VisibleRows(), "gorunum", excel: true));
        Add(En ? "Current view → CSV" : "Ekrandaki görünüm → CSV", () => ExportRowsAsync(VisibleRows(), "gorunum", excel: false));
        Add(En ? "Selected → Excel (.xlsx)" : "Seçili → Excel (.xlsx)", () => ExportRowsAsync(TargetRows(), "secilenler", excel: true));
        menu.IsOpen = true;
    }

    private void AthleteGrid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Rt is not null && AthleteGrid.SelectedItem is AthleteRow row && e.OriginalSource is DependencyObject source
            && UiTree.ContainerFor(AthleteGrid, source) is DataGridRow && UiTree.FindAncestor<ToggleButton>(source, x => x is DataGridRow) is null)
        {
            Vm.SelectedTab = 2; // Sporcu Detayı
        }
    }

    private void AthleteGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Vm.SelectedTab == 2) RefreshAthleteDetail();
    }

    private void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, MainTabs)) return;
        if (MainTabs.SelectedIndex == 2) RefreshAthleteDetail();
        if (MainTabs.SelectedIndex == 3 && RawGrid.ItemsSource is null) LoadRawRows(null);
    }

    /// <summary>Sağ tık menüsü: satırın üzerinde açılır; işlemler seçili satırlara uygulanır.</summary>
    private void AthleteRow_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (Rt is not { } rt || sender is not DataGridRow { Item: AthleteRow row } gridRow) return;
        if (!gridRow.IsSelected && !AthleteGrid.SelectedItems.Contains(row))
        {
            AthleteGrid.SelectedItem = row;
        }
        var targets = TargetRows();
        string count = targets.Count > 1 ? $" ({targets.Count})" : "";
        var menu = new ContextMenu();
        void Add(string header, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    FormDialog.Error(this, ex.Message);
                }
            };
            menu.Items.Add(item);
        }
        Add(En ? "Athlete detail" : "Sporcu detayı", () => Vm.SelectedTab = 2);
        Add(En ? "Edit…" : "Düzenle…", () => ShowAthleteDialog(row.A));
        Add(En ? "Add manual time…" : "Manuel zaman ekle…", () => ShowManualTime(row.Bib));
        menu.Items.Add(new Separator());
        void Status(string label, AthleteStatus? status) => Add(label + count, () =>
        {
            string what = status?.ToString().ToUpperInvariant() ?? (En ? "automatic" : "otomatik");
            if (targets.Count > 1 && !FormDialog.Confirm(this, En ? $"Set status of {targets.Count} athletes to {what}?" : $"{targets.Count} sporcunun durumu {what} yapılsın mı?")) return;
            foreach (var t in targets) rt.SaveAthlete(t.A with { StatusOverride = status });
        });
        Status(En ? "Mark DNS" : "DNS olarak işaretle", AthleteStatus.Dns);
        Status(En ? "Mark DNF" : "DNF olarak işaretle", AthleteStatus.Dnf);
        Status(En ? "Mark DSQ" : "DSQ olarak işaretle", AthleteStatus.Dsq);
        Status(En ? "Status: automatic" : "Durumu otomatiğe al", null);
        menu.Items.Add(new Separator());
        Add((En ? "Assign distance / group…" : "Mesafe / grup ata…") + count, () => _ = AssignRaceAsync(targets));
        Add(En ? "Copy chip ID" : "Chip ID'yi kopyala", () => Clipboard.SetText(row.ChipId), row.ChipId.Length > 0);
        Add(En ? "Show raw chip data" : "Ham chip verisini göster", () =>
        {
            RawChipBox.Text = row.ChipId;
            Vm.SelectedTab = 3;
            LoadRawRows(row.ChipId);
        }, row.ChipId.Length > 0);
        Add((En ? "Export selected → Excel" : "Seçilileri Excel'e aktar") + count, () => _ = RunDataAction(() => ExportRowsAsync(targets, "secilenler", excel: true)));
        gridRow.ContextMenu = menu;
    }

    // ================================================================== Sporcu Detayı sekmesi
    private void RefreshAthleteDetail()
    {
        if (Rt is not { } rt || AthleteGrid.SelectedItem is not AthleteRow row)
        {
            AthleteDetailHost.Content = new TextBlock { Text = Loc.T("Detail.None"), Style = (Style)FindResource("Small"), FontSize = 13, Margin = new Thickness(0, 20, 0, 0) };
            return;
        }
        var a = row.A;
        var r = rt.Engine.GetResult(a.Id) ?? row.R;
        var panel = new StackPanel();

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var edit = new Button { Content = En ? "Edit…" : "Düzenle…", Style = (Style)FindResource("MiniButton") };
        edit.Click += (_, _) => ShowAthleteDialog(a);
        var manual = new Button { Content = En ? "Manual time…" : "Manuel zaman…", Style = (Style)FindResource("MiniButton"), Margin = new Thickness(0, 0, 6, 0) };
        manual.Click += (_, _) => ShowManualTime(a.Bib);
        DockPanel.SetDock(edit, Dock.Right);
        DockPanel.SetDock(manual, Dock.Right);
        head.Children.Add(edit);
        head.Children.Add(manual);
        var title = new StackPanel();
        title.Children.Add(new TextBlock { Text = $"#{a.Bib}  {a.FullName}", FontSize = 20, FontWeight = FontWeights.SemiBold });
        title.Children.Add(new TextBlock
        {
            Text = $"{row.RaceName}{(row.GroupName.Length > 0 ? " / " + row.GroupName : "")}  ·  {a.Country}  ·  {a.Club}  ·  {a.Gender} {a.AgeCategory}  ·  chip {a.ChipId}",
            Style = (Style)FindResource("Small"), Margin = new Thickness(0, 2, 0, 0),
        });
        head.Children.Add(title);
        panel.Children.Add(head);

        var stats = new UniformGrid { Columns = 6, Margin = new Thickness(0, 0, 0, 14) };
        void Stat(string label, string value, Brush? brush = null)
        {
            var cell = new Border { Background = (Brush)FindResource("Panel2Brush"), BorderBrush = (Brush)FindResource("BorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 6, 0) };
            var s = new StackPanel();
            s.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Small"), FontSize = 10.5 });
            s.Children.Add(new TextBlock { Text = value.Length == 0 ? "—" : value, FontFamily = new FontFamily("Consolas"), FontSize = 15, FontWeight = FontWeights.Bold, Foreground = brush ?? (Brush)FindResource("TextBrush") });
            cell.Child = s;
            stats.Children.Add(cell);
        }
        Stat(Loc.T("Col.Status"), AthleteRow.StatusLabel(r.Status), AthleteRow.StatusColor(r.Status));
        Stat(Loc.T("Col.Gun"), TimeFormat.Gun(r.GunTime), (Brush)FindResource("AccentBrush"));
        Stat(Loc.T("Col.MatTime"), TimeFormat.Mat(r.MatTime));
        Stat(Loc.T("Col.Overall"), r.OverallRank?.ToString(CultureInfo.InvariantCulture) ?? "");
        Stat(Loc.T("Col.Category"), r.CategoryRank?.ToString(CultureInfo.InvariantCulture) ?? "");
        Stat(Loc.T("Col.Finish"), TimeFormat.ShowClock(r.FinishTime));
        panel.Children.Add(stats);
        if (r.ChipStartMissing)
        {
            panel.Children.Add(new TextBlock { Text = En ? "No start mat read: Mat Time is left blank." : "Start matı okuması yok: Mat Time boş bırakıldı.", Style = (Style)FindResource("Small"), Margin = new Thickness(0, -8, 0, 10) });
        }

        // Revizyon 32: ara süreler sporcunun KENDİ mesafesinin parkur noktalarıyla (ana tablodaki Geçiş Süreleri ile aynı düzen ve değer);
        // parkurda olmayan nokta gösterilmez, parkurdaki geçilmemiş nokta "--:--:--".
        var passSlots = !a.IsUnregistered && AthleteRow.Layouts.TryGetValue(a.RaceId, out var ls) ? ls : [];
        if (passSlots.Count > 0)
        {
            panel.Children.Add(new TextBlock { Text = En ? "SPLITS" : "ARA SÜRELER", Style = (Style)FindResource("SectionTitle") });
            var splits = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            var cells = new AthleteRow(a, r, row.RaceName, row.GroupName).Passes;
            for (int i = 0; i < passSlots.Count && i < cells.Count; i++)
            {
                var b = new Border { BorderBrush = (Brush)FindResource("BorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 6), ToolTip = cells[i].Tip };
                b.Child = new TextBlock { Text = $"{passSlots[i].Name}  {cells[i].Text.TrimEnd(',')}", FontFamily = new FontFamily("Consolas"), Foreground = cells[i].Brush };
                splits.Children.Add(b);
            }
            panel.Children.Add(splits);
        }

        panel.Children.Add(new TextBlock { Text = Loc.T("Athlete.Crossings"), Style = (Style)FindResource("SectionTitle") });
        var crossings = rt.Engine.GetCrossings(a.Id).Select(c => new
        {
            Point = Vm.PointName(c.PointId), First = TimeFormat.ShowDateClock(c.First), Last = TimeFormat.ShowDateClock(c.Last), c.Reads,
            Source = Loc.T(c.Manual ? "Athlete.Manual" : "Athlete.Chip"),
        }).ToList();
        var grid = FormDialog.MakeGrid(crossings,
            (Loc.T("Athlete.Point"), "Point", 100, false), (Loc.T("Athlete.FirstSeen"), "First", 190, true), (Loc.T("Athlete.LastSeen"), "Last", 190, true),
            (Loc.T("Athlete.Reads"), "Reads", 70, true), (Loc.T("Athlete.Source"), "Source", double.NaN, false));
        grid.MaxHeight = 260;
        grid.Margin = new Thickness(0, 0, 0, 14);
        panel.Children.Add(grid);

        if (a.ChipId.Length > 0)
        {
            var readers = rt.Readers.ToDictionary(x => x.Config.Id, x => x.Config.Name);
            var raw = rt.Db.ReadsForTag(a.ChipId, 300).Select(x => new
            {
                x.Seq, Reader = readers.GetValueOrDefault(x.ReaderId, x.ReaderId.ToString(CultureInfo.InvariantCulture)),
                Time = TimeFormat.ShowDateClock(x.ReaderTime), Lrc = x.LrcOk ? "OK" : "!", x.RawLine,
            }).ToList();
            panel.Children.Add(new TextBlock { Text = (En ? "RAW CHIP READS" : "HAM CHIP OKUMALARI") + $" ({raw.Count}{(raw.Count == 300 ? "+" : "")})", Style = (Style)FindResource("SectionTitle") });
            var rawGrid = FormDialog.MakeGrid(raw, (Loc.T("Col.Seq"), "Seq", 80, true), (Loc.T("Col.Reader"), "Reader", 120, false),
                (Loc.T("Col.ReaderTime"), "Time", 190, true), (Loc.T("Col.Lrc"), "Lrc", 50, false), (Loc.T("Col.Raw"), "RawLine", double.NaN, true));
            rawGrid.MaxHeight = 260;
            panel.Children.Add(rawGrid);
        }
        AthleteDetailHost.Content = panel;
    }

    // ================================================================== Ham Chip Verileri sekmesi
    private void RawLoad_Click(object sender, RoutedEventArgs e) => LoadRawRows(null);

    private void RawSearch_Click(object sender, RoutedEventArgs e) => LoadRawRows(RawChipBox.Text.Trim());

    private void RawChipBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) LoadRawRows(RawChipBox.Text.Trim());
    }

    /// <summary>Son 2.000 ham kaydı ya da bir chip'in tüm kayıtlarını (en fazla 20.000) gösterir. Veritabanından okur; hiçbir şeyi değiştirmez.</summary>
    private void LoadRawRows(string? chip)
    {
        if (Rt is not { } rt)
        {
            RawGrid.ItemsSource = null;
            RawInfo.Text = "";
            return;
        }
        var readers = rt.Readers.ToDictionary(x => x.Config.Id, x => x.Config.Name);
        List<StoredRead> reads = string.IsNullOrWhiteSpace(chip)
            ? rt.Db.ReadsAfter(Math.Max(0, rt.Db.RawCount - 2000), 2000)
            : rt.Db.ReadsForTag(chip, 20000);
        reads.Reverse();
        RawGrid.ItemsSource = reads.Select(r => new RawRow(
            r.Seq, readers.GetValueOrDefault(r.ReaderId, r.ReaderId.ToString(CultureInfo.InvariantCulture)),
            r.Kind switch { RecordKind.TagRead => "chip", RecordKind.ReaderReport => "rapor", _ => En ? "unknown" : "tanınmadı" },
            r.TagId ?? "", TimeFormat.ShowDateClock(r.ReaderTime), r.SeenFlag ?? "", r.LrcOk ? "OK" : (En ? "BAD" : "HATALI"),
            TimeFormat.ShowClock(Vm.ToDisplayZone(r.PcReceivedUtc)), r.RawLine)).ToList();
        RawInfo.Text = string.IsNullOrWhiteSpace(chip)
            ? Loc.F("Raw.InfoLast", reads.Count, rt.Db.RawCount)
            : Loc.F("Raw.InfoChip", reads.Count, chip);
    }

    // ================================================================== sol navigasyon
    private void NavToggle_Click(object sender, RoutedEventArgs e) => Vm.NavExpanded = !Vm.NavExpanded;

    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_navSuppress || NavList.SelectedItem is not ListBoxItem { Tag: string tag }) return;
        int index = NavList.SelectedIndex;
        bool isView = true;
        switch (tag)
        {
            case "home":
                Vm.SelectedTab = 1;
                Vm.StatusFilter = 0;
                Vm.SelectedRace = Vm.Races.FirstOrDefault();
                if (!Vm.RightPanelVisible) TogglePanel_Click(this, new RoutedEventArgs());
                break;
            default:
                isView = false;
                break;
        }
        if (isView)
        {
            _lastViewNav = index;
            return;
        }

        // Pencere açan öğeler: işlem bitince seçim son görünüme döner (vurgu doğru kalsın).
        Dispatcher.BeginInvoke(() =>
        {
            switch (tag)
            {
                case "readers": OpsWindows.ShowReaderManager(this); break;
                case "live": OpsWindows.ShowLivePasses(this); break;
                case "speaker": OpsWindows.ShowSpeaker(this); break;
                case "data": Data_Click(this, new RoutedEventArgs()); break;
                case "reports": ShowReports(); break;
                case "settings": Settings_Click(this, new RoutedEventArgs()); break;
                case "about": ShowAbout(); break;
            }
            _navSuppress = true;
            NavList.SelectedIndex = _lastViewNav;
            _navSuppress = false;
        });
    }

    // ================================================================== yardımcılar
    internal bool NeedEvent()
    {
        if (Rt is not null) return true;
        FormDialog.Info(this, Title, Loc.T("Msg.NeedEvent"));
        return false;
    }

    /// <summary>
    /// İşlemi hata korumasıyla çalıştırır. Bekleme imleci YALNIZCA ana pencerede gösterilir (Revizyon 04): önceden
    /// uygulama geneli imleç (Mouse.OverrideCursor) kullanılıyordu; işlem kalıcı bir pencere (İçe Aktar, Dışa Aktar…)
    /// açtığında o pencere kapanana kadar her yerde "bekle" imleci görünüyor ve uygulama donmuş gibi görünüyordu.
    /// </summary>
    /// <param name="busy">false: işlem kullanıcıyla etkileşen bir pencere açar; ana pencerede bile bekleme imleci gösterilmez.</param>
    private async Task Guard(Func<Task> action, bool busy = true)
    {
        var previous = Cursor;
        try
        {
            if (busy) Cursor = Cursors.Wait;
            await action();
        }
        catch (Exception ex)
        {
            Rt?.LogError("İşlem tamamlanamadı", ex);
            FormDialog.Error(this, ex.Message);
        }
        finally
        {
            if (busy) Cursor = previous;
        }
    }

    private bool _dataActionRunning;

    /// <summary>Veri menüsü işlemleri: aynı anda tek işlem (çift tıklama / art arda tetikleme yeni bir pencere açmaz).</summary>
    private async Task RunDataAction(Func<Task> action)
    {
        if (_dataActionRunning) return;
        _dataActionRunning = true;
        try
        {
            await Guard(action, busy: false);
        }
        finally
        {
            _dataActionRunning = false;
        }
    }

    private void ApplyPanelVisibility()
    {
        bool visible = Vm.RightPanelVisible;
        RightPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        RightSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        RightColumn.Width = visible ? new GridLength(Vm.Settings.RightPanelWidth) : new GridLength(0);
        RightSplitterColumn.Width = visible ? new GridLength(4) : new GridLength(0);
    }

    private void TogglePanel_Click(object sender, RoutedEventArgs e)
    {
        CaptureLayoutToSettings();
        Vm.RightPanelVisible = !Vm.RightPanelVisible;
        ApplyPanelVisibility();
    }

    private DateTime EventDay => (Rt?.Now ?? DateTime.Now).Date;

    // ================================================================== ayarların pencereye uygulanması
    private bool _fullScreen;
    private WindowState _stateBeforeFullScreen;

    /// <summary>Görüntü ayarlarını (ölçek, satır yüksekliği, panel genişlikleri, tam ekran) pencereye uygular.</summary>
    private void ApplyWindowSettings()
    {
        var s = Vm.Settings;
        UiScale.ScaleX = UiScale.ScaleY = s.UiScalePercent / 100.0;
        AthleteGrid.RowHeight = s.RowHeight;
        LeftColumn.Width = new GridLength(s.LeftPanelWidth);
        ApplyPanelVisibility();
        SetFullScreen(s.FullScreen);
    }

    private void SetFullScreen(bool on)
    {
        if (on == _fullScreen) return;
        _fullScreen = on;
        if (on)
        {
            _stateBeforeFullScreen = WindowState;
            WindowState = WindowState.Normal; // Görev çubuğunu da kaplaması için önce normale al.
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = _stateBeforeFullScreen == WindowState.Minimized ? WindowState.Normal : _stateBeforeFullScreen;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F11)
        {
            Vm.Settings.FullScreen = !_fullScreen;
            SetFullScreen(Vm.Settings.FullScreen);
            Vm.SaveSettings();
            e.Handled = true;
        }
        else if (e.Key == Key.T && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            ShowSimulationTestModule(); // Test modülü: simülasyon yarışı
            e.Handled = true;
        }
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            Vm.SelectedTab = 1;
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    /// <summary>Kayıtlı pencere konumunu geri yükler; kayıtlı ekran artık bağlı değilse varsayılan konumda açılır.</summary>
    private void RestorePlacement()
    {
        var s = Vm.Settings;
        if (!s.RememberWindow || s.WindowWidth is not double w || s.WindowHeight is not double h || s.WindowLeft is not double l || s.WindowTop is not double t) return;
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var wanted = new Rect(l, t, Math.Max(MinWidth, w), Math.Max(MinHeight, h));
        var visible = Rect.Intersect(screen, wanted);
        if (visible.IsEmpty || visible.Width < 200 || visible.Height < 120) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = wanted.Left;
        Top = wanted.Top;
        Width = wanted.Width;
        Height = wanted.Height;
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    /// <summary>Kullanıcının sürükleyerek değiştirdiği panel genişliklerini, tablo tercihlerini ve pencere konumunu ayarlara yazar.</summary>
    private void CaptureLayoutToSettings()
    {
        var s = Vm.Settings;
        if (LeftColumn.ActualWidth > 0) s.LeftPanelWidth = (int)Math.Clamp(LeftColumn.ActualWidth, 170, 600);
        if (Vm.RightPanelVisible && RightColumn.ActualWidth > 0) s.RightPanelWidth = (int)Math.Clamp(RightColumn.ActualWidth, 220, 800);
        CaptureColumnPrefs();
        if (!_fullScreen && WindowState != WindowState.Minimized)
        {
            s.WindowMaximized = WindowState == WindowState.Maximized;
            var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
            if (!bounds.IsEmpty && bounds.Width > 0)
            {
                s.WindowLeft = bounds.Left;
                s.WindowTop = bounds.Top;
                s.WindowWidth = bounds.Width;
                s.WindowHeight = bounds.Height;
            }
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Bağımsız operasyon pencereleri (Reader Yönetimi, Canlı Geçişler, dashboard'lar) ana pencereyle birlikte kapanır.
        OpsWindows.CloseAll();
        if (DataContext is MainViewModel vm)
        {
            CaptureLayoutToSettings();
            vm.SaveSettings();
            vm.Shutdown();
        }
        base.OnClosing(e);
    }
}

