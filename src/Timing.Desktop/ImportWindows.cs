using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;
using Timing.App;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>Koyu temalı, boyutlandırılabilir kalıcı (modal) araç penceresi için ortak düzen yardımcıları.</summary>
public abstract class ToolWindow : Window
{
    protected ToolWindow(Window owner, string title, double width, double height)
    {
        Owner = owner;
        Title = title + " — Timing Control Center";
        Width = width;
        Height = height;
        MinWidth = 760;
        MinHeight = 480;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Theme.Brush("BgBrush");
        Foreground = Theme.Brush("TextBrush");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12.5;
        UseLayoutRounding = true;
        Icon = owner.Icon;
    }

    protected static bool En => Loc.Instance.Language == "en";
    protected static string L(string tr, string en) => En ? en : tr;

    protected static TextBlock Section(string text) => new()
    {
        Text = text, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 6), Foreground = Theme.Brush("TextBrush"),
    };

    protected static TextBlock Note(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Brush("MutedBrush"), FontSize = 11.5, Margin = new Thickness(0, 4, 0, 4),
    };

    /// <summary>Sayı kutucuğu: küçük etiket + büyük değer.</summary>
    protected static Border Tile(string label, out TextBlock value, double width = 150)
    {
        value = new TextBlock { Text = "—", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0) };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Brush("MutedBrush"), FontSize = 11 });
        stack.Children.Add(value);
        return new Border
        {
            Background = Theme.Brush("PanelBrush"), BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 8, 8), Width = width, Child = stack,
        };
    }

    protected static void SetTile(TextBlock value, int number, bool warnIfPositive = false, bool errorIfPositive = false)
    {
        value.Text = number.ToString("N0", CultureInfo.CurrentCulture);
        value.Foreground = number > 0 && errorIfPositive ? Theme.Brush("RedBrush")
            : number > 0 && warnIfPositive ? Theme.Brush("AmberBrush")
            : Theme.Brush("TextBrush");
    }

    protected static DataGrid NewGrid(bool readOnly = true)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = readOnly, CanUserAddRows = false, CanUserDeleteRows = false, SelectionMode = DataGridSelectionMode.Single,
            HeadersVisibility = DataGridHeadersVisibility.Column, EnableRowVirtualization = true, CanUserSortColumns = true, CanUserReorderColumns = false,
        };
        VirtualizingPanel.SetVirtualizationMode(grid, VirtualizationMode.Recycling);
        return grid;
    }

    protected static DataGridTextColumn Col(string header, string path, double width, bool mono = false, bool editable = false)
    {
        var col = new DataGridTextColumn
        {
            Header = header, SortMemberPath = path, IsReadOnly = !editable,
            Binding = new Binding(path) { Mode = editable ? BindingMode.TwoWay : BindingMode.OneWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
            Width = double.IsNaN(width) ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(width),
        };
        if (mono) col.FontFamily = new FontFamily("Consolas");
        if (editable)
        {
            var cell = new Style(typeof(DataGridCell), Application.Current.TryFindResource(typeof(DataGridCell)) as Style);
            cell.Setters.Add(new Setter(DataGridCell.ForegroundProperty, Theme.Brush("AccentBrush")));
            cell.Setters.Add(new Setter(ToolTipProperty, L("Düzenlemek için çift tıklayın", "Double-click to edit")));
            col.CellStyle = cell;
        }
        return col;
    }

    protected static Button Btn(string text, Action click, bool primary = false)
    {
        var b = new Button { Content = text, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 6, 14, 6), MinWidth = 96 };
        if (primary) b.Style = (Style)Application.Current.Resources["PrimaryButton"];
        b.Click += (_, _) => click();
        return b;
    }

    protected void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            FormDialog.Error(this, ex.Message);
        }
    }

    protected static Grid TwoColumns(UIElement left, UIElement right, double leftStar = 1, double rightStar = 1)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(leftStar, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(rightStar, GridUnitType.Star) });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 2);
        g.Children.Add(left);
        g.Children.Add(right);
        return g;
    }

    /// <summary>Üstte sabit, ortada esnek, altta sabit üç bölmeli düzen.</summary>
    protected static DockPanel Frame(UIElement? top, UIElement body, UIElement? bottom)
    {
        var dock = new DockPanel { LastChildFill = true, Margin = new Thickness(16, 12, 16, 12) };
        if (top is not null)
        {
            DockPanel.SetDock(top, Dock.Top);
            dock.Children.Add(top);
        }
        if (bottom is not null)
        {
            DockPanel.SetDock(bottom, Dock.Bottom);
            dock.Children.Add(bottom);
        }
        dock.Children.Add(body);
        return dock;
    }

    /// <summary>Sütun seçimi açılır listesi: "— seçilmedi —" (-1) + dosyadaki sütunlar.</summary>
    protected static void FillColumnCombo(ComboBox combo, string[] labels, int selected, string noneText)
    {
        combo.DisplayMemberPath = "Key";
        combo.SelectedValuePath = "Value";
        var items = new List<KeyValuePair<string, int>> { new(noneText, -1) };
        items.AddRange(labels.Select((l, i) => new KeyValuePair<string, int>(l, i)));
        combo.ItemsSource = items;
        combo.SelectedValue = selected >= -1 && selected < labels.Length ? selected : -1;
    }

    /// <summary>Sekmeleri temizler; içerikler bağlarından ayrılır ki aynı tablolar yeni sekmelere yerleştirilebilsin.</summary>
    protected static void ClearTabs(TabControl tabs)
    {
        foreach (var item in tabs.Items.OfType<TabItem>()) item.Content = null;
        tabs.Items.Clear();
    }

    protected static int SelectedColumn(ComboBox combo) => combo.SelectedValue is int i ? i : -1;

    public static readonly (string Key, string Text)[] DelimiterOptions =
    [
        ("auto", "Otomatik algıla"), (";", "Noktalı virgül (;)"), (",", "Virgül (,)"), ("tab", "Sekme (Tab)"), ("|", "Dikey çizgi (|)"), ("none", "Yok (tek sütun)"),
    ];

    protected static char? DelimiterOf(ComboBox combo) => (combo.SelectedValue as string) switch
    {
        ";" => ';',
        "," => ',',
        "tab" => '\t',
        "|" => '|',
        "none" => '\0',
        _ => null,
    };

    protected static ComboBox DelimiterCombo()
    {
        var combo = new ComboBox { Width = 170, DisplayMemberPath = "Value", SelectedValuePath = "Key", Margin = new Thickness(6, 0, 16, 0) };
        combo.ItemsSource = DelimiterOptions.Select(o => new KeyValuePair<string, string>(o.Key, o.Text)).ToList();
        combo.SelectedValue = "auto";
        return combo;
    }

    /// <summary>Ham tablo önizlemesi: satır numarası + dosyadaki sütunlar (en fazla 30).</summary>
    /// <param name="showLineNo">false: yalnızca dosyadaki veri sütunları; başlık satırı ve boş satırlar önizlemede gösterilmez.</param>
    protected static void FillRawPreview(DataGrid grid, TabularData data, bool hasHeader, int maxRows = 300, bool showLineNo = true)
    {
        grid.Columns.Clear();
        if (showLineNo) grid.Columns.Add(Col(L("SATIR", "LINE"), nameof(TabularRow.LineNo), 56, mono: true));
        var labels = data.ColumnLabels(hasHeader);
        for (int i = 0; i < Math.Min(labels.Length, 30); i++) grid.Columns.Add(Col(labels[i], $"Cells[{i}]", 130, mono: true));
        grid.ItemsSource = showLineNo ? data.Rows.Take(maxRows).ToList() : data.DataRows(hasHeader).Where(r => !r.IsBlank).Take(maxRows).ToList();
    }
}

// =====================================================================================================================
/// <summary>
/// Tag List veri kontrolü (Revizyon 08). Kullandığımız TagMap.txt biçimi otomatik tanınır: ilk satır başlık,
/// "Num" = göğüs no, "Tag" = Chip ID. Kullanıcıya teknik seçim yaptırılmaz. Dosya yüklenir yüklenmez üç gösterge
/// hesaplanır (toplam chip okuma kaydı, benzersiz chip, tekrar okunan chip). Onay yalnızca liste temizse açılır:
/// tek bir tekrar okunan chip, geçersiz chip, hatalı/çakışan göğüs numarası, okunamayan kayıt ya da boş dosya onayı
/// engeller (aynı kural EventRuntime.ApproveTagList'te de uygulanır). Kayıtlar otomatik silinmez; kullanıcı dosyayı
/// düzeltip yeniden yükler. Özgün dosyanın kopyası yarış dosyasında saklanır, ham satırlar değiştirilmez.
/// </summary>
public sealed class TagListImportWindow : ToolWindow
{
    private readonly EventRuntime _rt;
    private TagListFile _file;
    private TagListDetection? _detection;
    private TagListAnalysis? _analysis;
    private bool _alreadyApproved;

    private readonly TextBlock _fileTitle = Section("");
    private readonly DataGrid _preview = NewGrid();
    private readonly Border _status = new() { CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 10), BorderThickness = new Thickness(1) };
    private readonly TextBlock _statusText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13.5, FontWeight = FontWeights.SemiBold };
    private readonly Border _dupTile;
    private readonly TextBlock _tTotal, _tUnique, _tDup;
    private readonly DockPanel _dupPanel = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _dupTitle = Section("");
    private readonly DataGrid _dupGrid = NewGrid();
    private readonly StackPanel _issuePanel = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock _issueTitle = Section("");
    private readonly DataGrid _issueGrid = NewGrid();
    private readonly TextBlock _footNote = Note("");
    private readonly Button _approve, _reload;

    public TagListApprovalResult? Result { get; private set; }

    public TagListImportWindow(Window owner, EventRuntime rt, TagListFile file)
        : base(owner, "Tag List — Veri Kontrolü", 1240, 800)
    {
        _rt = rt;
        _file = file;
        _alreadyApproved = rt.IsTagListApproved(file.Id);
        _fileTitle.Text = file.FileName;

        // Sol: yalnızca Göğüs No ve Chip ID (başlık satırı ve boş satırlar gösterilmez).
        _preview.Columns.Add(Col("GÖĞÜS NO", nameof(TagMapPreviewRow.Bib), 130, mono: true));
        _preview.Columns.Add(Col("CHIP ID", nameof(TagMapPreviewRow.Chip), double.NaN, mono: true));
        var left = new DockPanel();
        var leftTitle = Section("Dosya önizlemesi");
        DockPanel.SetDock(leftTitle, Dock.Top);
        left.Children.Add(leftTitle);
        left.Children.Add(_preview);

        // Sağ: üç ana gösterge.
        _status.Child = _statusText;
        var tiles = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        tiles.Children.Add(Tile("Toplam chip okuma kaydı", out _tTotal));
        tiles.Children.Add(Tile("Benzersiz chip sayısı", out _tUnique));
        tiles.Children.Add(_dupTile = Tile("Tekrar okunan chip sayısı", out _tDup));
        foreach (var tile in tiles.Children.OfType<Border>()) tile.Width = double.NaN;

        _dupGrid.Columns.Add(Col("CHIP ID", nameof(TagListDuplicate.ChipId), 160, mono: true));
        _dupGrid.Columns.Add(Col("GÖĞÜS NO", nameof(TagListDuplicate.Bibs), 130, mono: true));
        _dupGrid.Columns.Add(Col("KAÇ KEZ OKUTULDU", nameof(TagListDuplicate.Count), double.NaN, mono: true));
        _dupTitle.Foreground = Theme.Brush("RedBrush");
        DockPanel.SetDock(_dupTitle, Dock.Top);
        _dupPanel.Children.Add(_dupTitle);
        _dupPanel.Children.Add(_dupGrid);

        // Arka plan kontrollerinde hata bulunursa (kart yok): kısa başlık + satır listesi.
        _issueGrid.Columns.Add(Col("SATIR", nameof(TagListWarningRow.Where), 80, mono: true));
        _issueGrid.Columns.Add(Col("DEĞER", nameof(TagListWarningRow.Value), 180, mono: true));
        _issueGrid.Columns.Add(Col("AÇIKLAMA", nameof(TagListWarningRow.Reason), double.NaN));
        _issueGrid.MaxHeight = 170;
        _issueTitle.Foreground = Theme.Brush("RedBrush");
        _issuePanel.Children.Add(_issueTitle);
        _issuePanel.Children.Add(_issueGrid);

        var head = new StackPanel();
        head.Children.Add(Section("Veri kontrolü"));
        head.Children.Add(_status);
        head.Children.Add(tiles);
        head.Children.Add(_issuePanel);
        var right = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        right.Children.Add(head);
        right.Children.Add(_dupPanel);

        _reload = Btn("Düzeltilmiş Dosyayı Yükle…", () => _ = ReloadFileAsync());
        _approve = Btn("Onayla ve Koşu Listesini Oluştur", () => _ = ApproveAsync(), primary: true);
        _approve.IsEnabled = false;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(_reload);
        buttons.Children.Add(_approve);
        buttons.Children.Add(Btn("Kapat", Close));
        var bottom = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(_footNote);

        Content = Frame(_fileTitle, TwoColumns(left, right, 0.8, 1.2), bottom);
        AnalysisTask = RunAnalysisAsync();
    }

    internal TagListAnalysis? AnalysisForDiagnostics => _analysis;
    internal TagListDetection? DetectionForDiagnostics => _detection;
    internal bool ApproveEnabledForDiagnostics => _approve.IsEnabled;
    internal string StatusForDiagnostics => _statusText.Text;
    internal int PreviewRowsForDiagnostics => (_preview.ItemsSource as System.Collections.ICollection)?.Count ?? 0;

    /// <summary>Okuma + tanıma + analiz; ekrana yazılınca biter (tanılama bunu bekler).</summary>
    internal Task AnalysisTask { get; private set; }

    private void SetStatus(string text, string brush)
    {
        _statusText.Text = text;
        _statusText.Foreground = Theme.Brush(brush);
        _status.BorderBrush = Theme.Brush(brush == "MutedBrush" ? "BorderBrush" : brush);
        _status.Background = Theme.Brush("PanelBrush");
    }

    private void ResetView()
    {
        _detection = null;
        _analysis = null;
        _approve.IsEnabled = false;
        _preview.ItemsSource = null;
        foreach (var t in new[] { _tTotal, _tUnique, _tDup }) { t.Text = "—"; t.Foreground = Theme.Brush("TextBrush"); }
        _dupTile.BorderBrush = Theme.Brush("BorderBrush");
        _dupPanel.Visibility = Visibility.Collapsed;
        _issuePanel.Visibility = Visibility.Collapsed;
        _reload.Visibility = _alreadyApproved ? Visibility.Collapsed : Visibility.Visible;
        _footNote.Text = _alreadyApproved
            ? "Bu Tag List daha önce onaylandı; koşu listesi oluşturuldu. Kontrolü yeniden görüntüleyebilirsiniz."
            : "Onaylanınca koşu listesi göğüs numaralarından \"Kayıtsız\" satırlar olarak oluşturulur; Chip ID'ler arka planda saklanır. Özgün dosyanın kopyası yarış dosyasında saklanır, değiştirilmez.";
        SetStatus("Tag List kontrol ediliyor…", "MutedBrush");
    }

    private async Task RunAnalysisAsync()
    {
        ResetView();
        int fileId = _file.Id;
        TagListDetection detection;
        TagListAnalysis? analysis;
        List<TagMapPreviewRow> preview;
        try
        {
            // Büyük listelerde (25.000+ satır) arayüz donmasın diye okuma, tanıma ve analiz arka planda yapılır.
            (detection, analysis, preview) = await Task.Run(() =>
            {
                var (data, det) = _rt.ReadTagMap(fileId);
                if (det.Mapping is not { } m) return (det, (TagListAnalysis?)null, new List<TagMapPreviewRow>());
                var rows = data.DataRows(true).Where(r => !r.IsBlank).Select(r => new TagMapPreviewRow(r.Cell(m.BibColumn), r.Cell(m.ChipColumn))).ToList();
                return (det, TagListAnalyzer.Analyze(data, m), rows);
            });
        }
        catch (Exception ex)
        {
            _rt.LogError("Tag List analizi", ex);
            SetStatus("Tag List okunamadı: " + ex.Message + " (ayrıntılar hata kayıtlarında). Dosyayı düzeltip yeniden yükleyin.", "RedBrush");
            return;
        }
        if (fileId != _file.Id) return; // bu arada başka dosya yüklendi
        _detection = detection;
        _analysis = analysis;
        _preview.ItemsSource = preview;
        if (analysis is null)
        {
            _rt.LogError("Tag List dosya biçimi", new InvalidDataException($"{_file.FileName}: {detection.Problem}"));
            SetStatus(detection.Problem, "RedBrush");
            return;
        }
        Show(analysis);
    }

    private void Show(TagListAnalysis a)
    {
        SetTile(_tTotal, a.TotalRecords);
        SetTile(_tUnique, a.UniqueChips);
        SetTile(_tDup, a.MultiReadChips, errorIfPositive: true);
        _dupTile.BorderBrush = Theme.Brush(a.MultiReadChips > 0 ? "RedBrush" : "GreenBrush");
        _dupTile.BorderThickness = new Thickness(2);

        // Tekrar okunan chipler: kimlik, göğüs no, kaç kez okutulduğu.
        _dupGrid.ItemsSource = a.Duplicates;
        _dupTitle.Text = $"Tekrar okunan chipler ({a.Duplicates.Count:N0})";
        _dupPanel.Visibility = a.Duplicates.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // Arka plan kontrolleri: hata yoksa hiçbir şey gösterilmez.
        var issues = a.Problems.Select(p => new TagListWarningRow(p.LineNo.ToString(CultureInfo.InvariantCulture), p.Value, p.Reason))
            .Concat(a.ChipToManyBibs.Concat(a.BibToManyChips).Select(c => new TagListWarningRow(c.Lines, c.Key + " → " + c.Values, c.Kind)))
            .ToList();
        _issueGrid.ItemsSource = issues;
        _issueTitle.Text = $"Hatalı kayıtlar ({issues.Count:N0})";
        _issuePanel.Visibility = issues.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var reasons = a.BlockingReasons;
        if (a.CanApprove)
        {
            SetStatus("✓ Tag List temiz. Tekrarlanan chip bulunamadı.", "GreenBrush");
        }
        else if (a.MultiReadChips > 0)
        {
            var other = reasons.Where(r => !r.Contains("birden fazla okutulmuş", StringComparison.Ordinal)).ToList();
            SetStatus($"✕ Tekrar okunan chip var: {a.MultiReadChips:N0} chip birden fazla okutulmuş. Onay verilemez. " +
                      "Tekrarlanan kayıtlar otomatik silinmez; Tag List dosyasını düzeltip \"Düzeltilmiş Dosyayı Yükle…\" ile yeniden yükleyin." +
                      (other.Count > 0 ? " Diğer hatalar: " + string.Join("; ", other) + "." : ""), "RedBrush");
        }
        else
        {
            SetStatus("✕ Tag List'te hata var: " + string.Join("; ", reasons) + ". Onay verilemez; dosyayı düzeltip \"Düzeltilmiş Dosyayı Yükle…\" ile yeniden yükleyin.", "RedBrush");
        }
        // Onay yalnızca temiz listede: toplam = benzersiz, tekrar okunan chip 0 ve diğer kontroller hatasız.
        _approve.IsEnabled = !_alreadyApproved && !_rt.ReadOnly && a.CanApprove && _detection is { CanBuildRunList: true } && a.BibRows.Count > 0;
    }

    /// <summary>Düzeltilmiş Tag List dosyasını seçtirir, yarışa ekler (önceki dosyanın kopyası silinmez) ve yeniden kontrol eder.</summary>
    private async Task ReloadFileAsync()
    {
        var open = new OpenFileDialog { Title = "Düzeltilmiş Tag List dosyası (TagMap.txt)", Filter = "Tag List (*.txt;*.csv;*.xlsx)|*.txt;*.csv;*.xlsx|Tüm dosyalar (*.*)|*.*" };
        if (open.ShowDialog(this) != true) return;
        await ReloadFromPathAsync(open.FileName);
    }

    /// <summary>Yalnızca tanılama: dosya penceresi açmadan "Düzeltilmiş Dosyayı Yükle…" akışını çalıştırır.</summary>
    internal Task ReloadForDiagnostics(string path) => ReloadFromPathAsync(path);

    private async Task ReloadFromPathAsync(string path)
    {
        try
        {
            _approve.IsEnabled = false;
            var (file, _) = await Task.Run(() => _rt.AttachTagList(path));
            _file = file;
            _alreadyApproved = _rt.IsTagListApproved(file.Id);
            _fileTitle.Text = file.FileName;
            AnalysisTask = RunAnalysisAsync();
            await AnalysisTask;
        }
        catch (Exception ex)
        {
            _rt.LogError("Tag List yeniden yükleme", ex);
            FormDialog.Error(this, "Tag List yüklenemedi: " + ex.Message + "\n\nAyrıntılar hata kayıtlarına yazıldı.");
        }
    }

    private bool _approving;

    /// <summary>Yalnızca tanılama: "Onayla ve Koşu Listesini Oluştur" düğmesi. Düğme kapalıysa hiçbir şey yapmaz.</summary>
    internal Task ApproveForDiagnostics() => ApproveAsync();

    private async Task ApproveAsync()
    {
        // Düğme kapalıysa (tekrar okuma / hata / zaten onaylı) hiçbir yoldan onay verilmez.
        if (_analysis is not { CanApprove: true } || _detection?.Mapping is not { } mapping || _approving || !_approve.IsEnabled) return;
        _approving = true;
        _approve.IsEnabled = false;
        try
        {
            int fileId = _file.Id;
            Result = await OperationProgressWindow.RunAsync(this, "Tag List — Timing Control Center", "Koşu listesi oluşturuluyor…",
                (p, _) => _rt.ApproveTagList(fileId, mapping, p),
                "Kayıt tek bir veritabanı işlemidir; yarıda kesilmez. Lütfen bitmesini bekleyin.");
            var r = Result;
            string notes = r.Notes.Count > 0 ? "\n\nNotlar:\n" + string.Join("\n", r.Notes.Take(10)) + (r.Notes.Count > 10 ? "\n…" : "") : "";
            FormDialog.Info(this, Title, $"Koşu listesi oluşturuldu: {r.Created:N0} göğüs numarası \"Kayıtsız\" satır olarak eklendi ({r.Linked:N0} satıra chip bağlandı)" +
                                         (r.AlreadyRegistered > 0 ? $", {r.AlreadyRegistered:N0} numara zaten listedeydi" : "") + "." + notes +
                                         "\n\nSporcu bilgilerini eklemek için: Veri → İçe Aktar (başlangıç listesi).");
            DialogResult = true;
        }
        catch (OperationCanceledException)
        {
            _approve.IsEnabled = true;
        }
        catch (Exception ex)
        {
            _rt.LogError("Tag List onayı", ex);
            FormDialog.Error(this, "Koşu listesi oluşturulamadı: " + ex.Message + "\n\nAyrıntılar hata kayıtlarına yazıldı. Ham okumalar değiştirilmedi.");
            _approve.IsEnabled = _analysis is { CanApprove: true };
        }
        finally
        {
            _approving = false;
        }
    }
}

/// <summary>Tag List önizleme satırı: yalnızca göğüs no ve Chip ID.</summary>
public sealed record TagMapPreviewRow(string Bib, string Chip);

/// <summary>Tag List kontrol ekranındaki hatalı kayıt satırı (geçersiz chip, hatalı/çakışan göğüs no, okunamayan kayıt).</summary>
public sealed record TagListWarningRow(string Where, string Value, string Reason);

// =====================================================================================================================
/// <summary>Eşleştirme ekranında düzenlenebilen satır (göğüs no ve chip). Diğer alanlar dosyadaki gibi kalır.</summary>
public sealed class MatchEditRow(SheetAthlete source) : ObservableObject
{
    private string _bib = source.Bib;
    private string _chip = source.ChipId;
    private string _issue = "";
    private string _action = "";

    public SheetAthlete Source { get; } = source;
    public int LineNo => Source.LineNo;
    public string Name => Source.FullName.Length > 0 ? Source.FullName : "—";
    public string Distance => Source.Distance;
    public string Group => Source.Group;
    public string Category => Source.AgeCategory;
    public string Bib { get => _bib; set => Set(ref _bib, (value ?? "").Trim()); }
    public string Chip { get => _chip; set => Set(ref _chip, (value ?? "").Trim()); }
    public string Issue { get => _issue; set => Set(ref _issue, value); }
    public string Action { get => _action; set => Set(ref _action, value); }
    public SheetAthlete ToSheet() => Source with { Bib = Bib, ChipId = Chip };
}

/// <summary>
/// Sporcu kayıt listesi (Excel .xlsx / CSV) içe aktarma: sütun eşleştirme → önizleme ve kontrol → Tag List ile eşleştirme
/// → sonuç (düzenlenebilir) → onay ve kayıt. Onaylanmadan hiçbir şey kaydedilmez.
/// </summary>
public sealed class AthleteImportWindow : ToolWindow
{
    private readonly EventRuntime _rt;
    private string _path = "";
    private byte[]? _content;
    private TabularData? _data;
    private AthleteSheetResult? _sheet;
    private List<MatchEditRow> _rows = [];
    private MatchPlan? _plan;
    private bool _loading;

    // sayfa 1
    private readonly Grid _page1 = new();
    private readonly TextBlock _fileText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), FontFamily = new FontFamily("Consolas") };
    private readonly CheckBox _header = new() { Content = "İlk satır başlık satırı", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 0) };
    private readonly ComboBox _delimiter = DelimiterCombo();
    private readonly Dictionary<AthleteField, ComboBox> _map = [];
    private readonly Dictionary<AthleteField, TextBlock> _suggested = [];
    private readonly DataGrid _preview = NewGrid();
    private readonly DataGrid _issues = NewGrid();
    private readonly TextBlock _sheetSummary = Note("");
    private readonly Button _next;

    // sayfa 2
    private readonly Grid _page2 = new() { Visibility = Visibility.Collapsed };
    private readonly TabControl _tabs = new();
    private readonly DataGrid _noChip = NewGrid(readOnly: false);
    private readonly ListBox _freeChips = new() { Margin = new Thickness(0, 4, 0, 4) };
    private readonly DataGrid _chipNoAthlete = NewGrid();
    private readonly DataGrid _dupBibs = NewGrid(readOnly: false);
    private readonly DataGrid _conflicts = NewGrid(readOnly: false);
    private readonly DataGrid _invalid = NewGrid(readOnly: false);
    private readonly DataGrid _notInList = NewGrid(readOnly: false);
    private readonly DataGrid _matched = NewGrid();
    private readonly Button _save;
    private readonly TextBlock _matchNote = Note("");
    private readonly TextBlock _tRunList, _tTotal, _tMatched, _tUnregistered, _tNotInList, _tDup, _tConflict, _tInvalid;

    public (int Added, int Updated, int Merged)? Saved { get; private set; }

    private readonly bool _strict;

    /// <param name="strict">Katı yükleme (Ayarlar): tek bir sorunlu satır varsa hiçbir kayıt alınmaz.</param>
    public AthleteImportWindow(Window owner, EventRuntime rt, bool strict = false)
        : base(owner, "İçe Aktar — Sporcu Kayıt Listesi", 1280, 820)
    {
        _rt = rt;
        _strict = strict;

        // ---------------- sayfa 1: dosya, sütun eşleştirme, önizleme
        var fileBar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var pick = Btn("Excel / CSV Dosyası Seç…", () => _ = Run(PickFileAsync), primary: true);
        pick.Margin = new Thickness(0);
        DockPanel.SetDock(pick, Dock.Left);
        fileBar.Children.Add(pick);
        var opts = new StackPanel { Orientation = Orientation.Horizontal };
        opts.Children.Add(_header);
        opts.Children.Add(new TextBlock { Text = "Ayırıcı (CSV):", VerticalAlignment = VerticalAlignment.Center });
        opts.Children.Add(_delimiter);
        DockPanel.SetDock(opts, Dock.Right);
        fileBar.Children.Add(opts);
        fileBar.Children.Add(_fileText);

        var mapGrid = new Grid();
        mapGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        mapGrid.ColumnDefinitions.Add(new ColumnDefinition());
        int r = 0;
        foreach (var field in Enum.GetValues<AthleteField>())
        {
            mapGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = AthleteSheet.Labels[field] + (field == AthleteField.Bib ? " *" : ""), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 8, 3) };
            if (field == AthleteField.Bib) label.FontWeight = FontWeights.SemiBold;
            var combo = new ComboBox { Margin = new Thickness(0, 3, 0, 0) };
            var hint = new TextBlock { FontSize = 10.5, Foreground = Theme.Brush("AccentBrush"), Margin = new Thickness(0, 0, 0, 2) };
            var cell = new StackPanel();
            cell.Children.Add(combo);
            cell.Children.Add(hint);
            Grid.SetRow(label, r);
            Grid.SetRow(cell, r);
            Grid.SetColumn(cell, 1);
            mapGrid.Children.Add(label);
            mapGrid.Children.Add(cell);
            combo.SelectionChanged += (_, _) => ParseSheet();
            _map[field] = combo;
            _suggested[field] = hint;
            r++;
        }
        var mapPanel = new StackPanel();
        mapPanel.Children.Add(Section("Sütun eşleştirme"));
        mapPanel.Children.Add(Note("Dosyadaki sütunların hangi bilgiye karşılık geldiğini seçin. Başlık adından yapılan öneriler turuncu yazıyla belirtilir; kontrol edip gerekirse değiştirin."));
        mapPanel.Children.Add(mapGrid);
        var mapScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = mapPanel, Padding = new Thickness(0, 0, 8, 0) };

        _preview.Columns.Add(Col("SATIR", nameof(SheetAthlete.LineNo), 52, mono: true));
        _preview.Columns.Add(Col("BIB", nameof(SheetAthlete.Bib), 70, mono: true));
        _preview.Columns.Add(Col("AD", nameof(SheetAthlete.FirstName), 110));
        _preview.Columns.Add(Col("SOYAD", nameof(SheetAthlete.LastName), 110));
        _preview.Columns.Add(Col("CİNS.", nameof(SheetAthlete.Gender), 50));
        _preview.Columns.Add(Col("DOĞUM", nameof(SheetAthlete.Birth), 84, mono: true));
        _preview.Columns.Add(Col("KATEGORİ", nameof(SheetAthlete.AgeCategory), 80));
        _preview.Columns.Add(Col("PARKUR MESAFESİ", nameof(SheetAthlete.Distance), 100));
        _preview.Columns.Add(Col("YARIŞ GRUBU", nameof(SheetAthlete.Group), 90));
        _preview.Columns.Add(Col("ÜLKE", nameof(SheetAthlete.Country), 56));
        _preview.Columns.Add(Col("KULÜP", nameof(SheetAthlete.Club), 120));
        _preview.Columns.Add(Col("CHIP ID", nameof(SheetAthlete.ChipId), double.NaN, mono: true));
        _issues.Columns.Add(Col("SATIR", nameof(SheetIssue.LineNo), 52, mono: true));
        _issues.Columns.Add(Col("BIB", nameof(SheetIssue.Bib), 70, mono: true));
        _issues.Columns.Add(Col("TÜR", nameof(SheetIssue.Severity), 60));
        _issues.Columns.Add(Col("AÇIKLAMA", nameof(SheetIssue.Message), double.NaN));
        _issues.RowStyle = IssueRowStyle();

        var previewPanel = new Grid();
        previewPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        previewPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
        previewPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        previewPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
        var pTitle = Section("Önizleme (ilk 500 kayıt)");
        var iTitle = Section("Eksik / hatalı kayıtlar");
        Grid.SetRow(_preview, 1);
        Grid.SetRow(iTitle, 2);
        Grid.SetRow(_issues, 3);
        previewPanel.Children.Add(pTitle);
        previewPanel.Children.Add(_preview);
        previewPanel.Children.Add(iTitle);
        previewPanel.Children.Add(_issues);

        _next = Btn("Tag List ile Eşleştir  →", () => _ = Run(RunMatchAsync), primary: true);
        _next.IsEnabled = false;
        var bottom1 = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var b1 = new StackPanel { Orientation = Orientation.Horizontal };
        b1.Children.Add(_next);
        b1.Children.Add(Btn("Kapat", Close));
        DockPanel.SetDock(b1, Dock.Right);
        bottom1.Children.Add(b1);
        bottom1.Children.Add(_sheetSummary);
        _page1.Children.Add(Frame(fileBar, TwoColumns(mapScroll, previewPanel, 0.36, 1), bottom1));

        // ---------------- sayfa 2: eşleştirme sonucu
        var tiles = new WrapPanel();
        tiles.Children.Add(Tile("Toplam Tag List kaydı", out _tRunList, 140));
        tiles.Children.Add(Tile("İçe aktarılan sporcu", out _tTotal, 140));
        tiles.Children.Add(Tile("Başarıyla eşleşen sporcu", out _tMatched, 140));
        tiles.Children.Add(Tile("Kayıtsız kalan göğüs no", out _tUnregistered, 140));
        tiles.Children.Add(Tile("Tag List'te bulunamayan", out _tNotInList, 140));
        tiles.Children.Add(Tile("Tekrarlanan göğüs no", out _tDup, 140));
        tiles.Children.Add(Tile("Çakışan chip eşleştirmesi", out _tConflict, 140));
        tiles.Children.Add(Tile("Geçersiz kayıt", out _tInvalid, 140));

        AddEditColumns(_noChip, bibEditable: false);
        AddEditColumns(_dupBibs, bibEditable: true);
        AddEditColumns(_conflicts, bibEditable: true);
        AddEditColumns(_invalid, bibEditable: true);
        AddEditColumns(_notInList, bibEditable: true);
        // Kayıtsız kalan göğüs numaraları (Tag List satırı var, başlangıç listesinde bu numara yok).
        _chipNoAthlete.Columns.Add(Col("GÖĞÜS NO", nameof(Athlete.Bib), 110, mono: true));
        _chipNoAthlete.Columns.Add(Col("AD SOYAD", nameof(Athlete.DisplayName), 120));
        _chipNoAthlete.Columns.Add(Col("DURUM", nameof(Athlete.Club), double.NaN));
        _matched.Columns.Add(Col("SATIR", nameof(MatchEditRow.LineNo), 52, mono: true));
        _matched.Columns.Add(Col("BIB", nameof(MatchEditRow.Bib), 70, mono: true));
        _matched.Columns.Add(Col("AD SOYAD", nameof(MatchEditRow.Name), 200));
        _matched.Columns.Add(Col("MESAFE", nameof(MatchEditRow.Distance), 90));
        _matched.Columns.Add(Col("GRUP", nameof(MatchEditRow.Group), 80));
        _matched.Columns.Add(Col("KATEGORİ", nameof(MatchEditRow.Category), 70));
        _matched.Columns.Add(Col("CHIP ID", nameof(MatchEditRow.Chip), 130, mono: true));
        _matched.Columns.Add(Col("İŞLEM", nameof(MatchEditRow.Action), double.NaN));

        _freeChips.DisplayMemberPath = "Key";
        _freeChips.SelectedValuePath = "Value";
        var assign = Btn("◀  Seçili chipi seçili sporcuya ata", () => _ = Run(AssignChipAsync));
        assign.Margin = new Thickness(0, 4, 0, 0);
        var side = new DockPanel { Width = 270, Margin = new Thickness(12, 0, 0, 0) };
        var sideTop = new StackPanel();
        sideTop.Children.Add(Section("Boştaki chipler (Tag List)"));
        sideTop.Children.Add(Note("Göğüs numarası bilinmeyen chipler tahminle atanmaz. Doğru chipi biliyorsanız sporcuyu ve chipi seçip atayın; ya da CHIP ID hücresine yazın."));
        DockPanel.SetDock(sideTop, Dock.Top);
        DockPanel.SetDock(assign, Dock.Bottom);
        side.Children.Add(sideTop);
        side.Children.Add(assign);
        side.Children.Add(_freeChips);
        var noChipPanel = new DockPanel();
        DockPanel.SetDock(side, Dock.Right);
        noChipPanel.Children.Add(side);
        noChipPanel.Children.Add(_noChip);
        _noChip.Tag = noChipPanel;

        _save = Btn("Onayla ve Kaydet", () => _ = Run(SaveAsync), primary: true);
        var b2 = new StackPanel { Orientation = Orientation.Horizontal };
        b2.Children.Add(Btn("←  Sütun Eşleştirme", () => ShowPage(1)));
        b2.Children.Add(Btn("Ek Eşleştirme Listesi…", () => _ = Run(LoadExtraMapAsync)));
        b2.Children.Add(Btn("Yeniden Kontrol Et", () => _ = Run(() => RecheckAsync(_rows))));
        b2.Children.Add(_save);
        b2.Children.Add(Btn("Kapat", Close));
        var bottom2 = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(b2, Dock.Right);
        bottom2.Children.Add(b2);
        bottom2.Children.Add(_matchNote);
        var top2 = new StackPanel();
        top2.Children.Add(Section("Eşleştirme sonucu"));
        top2.Children.Add(tiles);
        _page2.Children.Add(Frame(top2, _tabs, bottom2));

        var host = new Grid();
        host.Children.Add(_page1);
        host.Children.Add(_page2);
        Content = host;

        _header.Checked += (_, _) => Reload(false);
        _header.Unchecked += (_, _) => Reload(false);
        _delimiter.SelectionChanged += (_, _) => Reload(true);
        _sheetSummary.Text = "Sporcu kayıt listesini (Excel .xlsx ya da CSV) seçin. Göğüs numaraları ve chip ID'ler metin olarak korunur; baştaki sıfırlar silinmez.";
    }

    private static Style IssueRowStyle()
    {
        var style = new Style(typeof(DataGridRow), Application.Current.TryFindResource(typeof(DataGridRow)) as Style);
        var error = new DataTrigger { Binding = new Binding(nameof(SheetIssue.IsError)), Value = true };
        error.Setters.Add(new Setter(ForegroundProperty, Theme.Brush("RedBrush")));
        style.Triggers.Add(error);
        var warn = new DataTrigger { Binding = new Binding(nameof(SheetIssue.IsError)), Value = false };
        warn.Setters.Add(new Setter(ForegroundProperty, Theme.Brush("AmberBrush")));
        style.Triggers.Add(warn);
        return style;
    }

    private static void AddEditColumns(DataGrid grid, bool bibEditable)
    {
        grid.Columns.Add(Col("SATIR", nameof(MatchEditRow.LineNo), 52, mono: true));
        grid.Columns.Add(Col(bibEditable ? "BIB ✎" : "BIB", nameof(MatchEditRow.Bib), 80, mono: true, editable: bibEditable));
        grid.Columns.Add(Col("AD SOYAD", nameof(MatchEditRow.Name), 190));
        grid.Columns.Add(Col("MESAFE", nameof(MatchEditRow.Distance), 90));
        grid.Columns.Add(Col("GRUP", nameof(MatchEditRow.Group), 80));
        grid.Columns.Add(Col("CHIP ID ✎", nameof(MatchEditRow.Chip), 140, mono: true, editable: true));
        grid.Columns.Add(Col("SORUN", nameof(MatchEditRow.Issue), double.NaN));
    }

    private void ShowPage(int page)
    {
        _page1.Visibility = page == 1 ? Visibility.Visible : Visibility.Collapsed;
        _page2.Visibility = page == 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------- ortak: arka plan işleri, hata kaydı, çift tıklama koruması
    private bool _busy;
    private int _parseVersion, _readVersion;

    /// <summary>
    /// Düğme işlemlerini sırayla çalıştırır: bir işlem sürerken ikinci tıklama yok sayılır (çift tıklama önlenir);
    /// hata ya da iptal sonrası düğmeler yeniden kullanılabilir.
    /// </summary>
    private async Task Run(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            // iptal mesajı işlemin kendisi tarafından gösterilir
        }
        catch (Exception ex)
        {
            Fail("İçe aktarma işlemi tamamlanamadı", ex);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Hatanın ayrıntısı yarışın hata kaydına yazılır; kullanıcıya anlaşılır ileti gösterilir. Pencere açık kalır.</summary>
    private void Fail(string context, Exception ex, string? path = null)
    {
        string file = path ?? _path;
        _rt.LogError($"Sporcu listesi içe aktarma: {context}" + (file.Length > 0 ? $" (dosya: {file})" : ""), ex);
        FormDialog.Error(this, $"{context}.\n\n{ex.Message}\n\nAyrıntılar hata kayıtlarına yazıldı. Yarış verileri ve ham okumalar değiştirilmedi.");
    }

    private Task<T> Busy<T>(string title, string message, Func<IProgress<int>, CancellationToken, T> work, string? cancelNote = null) =>
        OperationProgressWindow.RunAsync(this, title + " — Timing Control Center", message, work, cancelNote);

    // ---------------- dosya ve sütunlar
    private async Task PickFileAsync()
    {
        var open = new OpenFileDialog
        {
            Title = "Sporcu kayıt listesi", Filter = "Excel ya da CSV (*.xlsx;*.csv;*.txt)|*.xlsx;*.csv;*.txt|Tüm dosyalar (*.*)|*.*",
        };
        if (open.ShowDialog(this) != true) return; // dosya seçilmeden hiçbir işlem başlamaz
        await LoadFileAsync(open.FileName);
    }

    private sealed record LoadedFile(byte[] Content, TabularData Data, Dictionary<AthleteField, int> Suggestion, AthleteSheetResult? Sheet);

    /// <summary>
    /// Dosyayı ARKA PLANDA okur (yalnızca okuma; özgün dosya değiştirilmez), sütunları önerir ve kayıtları denetler.
    /// İlerleme yüzdesi gösterilir; iptal edilirse pencerenin önceki durumu aynen kalır. Başarılıysa true döner.
    /// </summary>
    public async Task<bool> LoadFileAsync(string path)
    {
        bool header = _header.IsChecked == true;
        LoadedFile loaded;
        try
        {
            loaded = await Busy("Sporcu listesi okunuyor", $"{Path.GetFileName(path)} okunuyor ve denetleniyor…", (p, ct) => LoadCore(path, header, p, ct));
        }
        catch (OperationCanceledException)
        {
            _rt.LogInfo($"Sporcu listesi okuma kullanıcı tarafından iptal edildi: {path}");
            FormDialog.Info(this, Title, "Dosya okuma iptal edildi. Hiçbir kayıt değiştirilmedi.");
            return false;
        }
        catch (Exception ex)
        {
            Fail("Dosya okunamadı", ex, path);
            return false;
        }

        _readVersion++;
        _parseVersion++;
        _content = loaded.Content;
        _path = path;
        _data = loaded.Data;
        _loading = true;
        _delimiter.SelectedValue = "auto";
        _delimiter.IsEnabled = _data.Delimiter is not null;
        _fileText.Text = FileText();
        var labels = _data.ColumnLabels(header);
        foreach (var (field, combo) in _map)
        {
            int col = loaded.Suggestion.GetValueOrDefault(field, -1);
            FillColumnCombo(combo, labels, col, "— yok —");
            _suggested[field].Text = col >= 0 ? "öneri: başlık adına göre — kontrol edin" : "";
        }
        _loading = false;
        if (loaded.Sheet is { } sheet) ShowSheet(sheet);
        else ParseSheet();
        _rt.LogInfo($"Sporcu listesi okundu: {path} · {_data.Format} · {_data.Rows.Count} satır · {loaded.Sheet?.Rows.Count ?? 0} kayıt");
        return true;
    }

    /// <summary>Arka plan işi: okuma %0–5, tablo çözümleme %5–60, kayıt denetimi %60–100.</summary>
    private static LoadedFile LoadCore(string path, bool header, IProgress<int> progress, CancellationToken ct)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("Dosya bulunamadı.", path);
        if (info.Length == 0) throw new InvalidDataException("Seçilen dosya boş (0 bayt).");
        if (info.Length > TabularReader.MaxSizeBytes) throw new InvalidDataException("Dosya çok büyük (en fazla 64 MB).");
        byte[] content;
        using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            content = new byte[s.Length];
            var percent = new PercentReporter(progress, 0, 5);
            int done = 0;
            while (done < content.Length)
            {
                ct.ThrowIfCancellationRequested();
                int n = s.Read(content, done, Math.Min(1 << 20, content.Length - done));
                if (n == 0) throw new EndOfStreamException("Dosya okunurken beklenmedik biçimde sona erdi (dosya başka bir program tarafından değiştiriliyor olabilir).");
                done += n;
                percent.Report(done, content.Length);
            }
        }
        var data = TabularReader.Read(content, null, PercentReporter.Range(progress, 5, 60), ct);
        var suggestion = AthleteSheet.SuggestColumns(data.FirstNonBlank?.Cells ?? []);
        var cols = suggestion.Where(kv => kv.Value >= 0).ToDictionary(kv => kv.Key, kv => kv.Value);
        AthleteSheetResult? sheet = null;
        if (cols.ContainsKey(AthleteField.Bib) && cols.GroupBy(kv => kv.Value).All(g => g.Count() == 1))
        {
            sheet = AthleteSheet.Parse(data, header, cols, PercentReporter.Range(progress, 60, 100), ct);
        }
        progress.Report(100);
        return new LoadedFile(content, data, suggestion, sheet);
    }

    private string FileText() => _data is null ? "" : $"{Path.GetFileName(_path)} · {_data.Format} · {_data.ColumnCount} sütun · {_data.Rows.Count:N0} satır";

    /// <summary>Ayırıcı ya da başlık seçeneği değişince: dosya gerekiyorsa ARKA PLANDA yeniden çözümlenir.</summary>
    private async void Reload(bool reread)
    {
        if (_content is null || _loading) return;
        try
        {
            if (reread || _data is null)
            {
                int version = ++_readVersion;
                _parseVersion++;
                var content = _content;
                char? delimiter = DelimiterOf(_delimiter);
                _next.IsEnabled = false;
                _sheetSummary.Foreground = Theme.Brush("MutedBrush");
                _sheetSummary.Text = "Dosya yeniden çözümleniyor…";
                var data = await Task.Run(() => TabularReader.Read(content, delimiter));
                if (version != _readVersion || !ReferenceEquals(content, _content)) return; // bu arada başka bir dosya / seçim geldi
                _data = data;
            }
            _delimiter.IsEnabled = _data!.Delimiter is not null;
            _fileText.Text = FileText();
            _loading = true;
            var labels = _data.ColumnLabels(_header.IsChecked == true);
            foreach (var combo in _map.Values) FillColumnCombo(combo, labels, SelectedColumn(combo), "— yok —");
            _loading = false;
            ParseSheet();
        }
        catch (Exception ex)
        {
            _loading = false;
            Fail("Dosya yeniden çözümlenemedi", ex);
        }
    }

    private Dictionary<AthleteField, int> Columns() =>
        _map.Where(kv => SelectedColumn(kv.Value) >= 0).ToDictionary(kv => kv.Key, kv => SelectedColumn(kv.Value));

    /// <summary>Sütun seçimi değişince kayıtlar ARKA PLANDA yeniden denetlenir; yalnızca en son seçimin sonucu gösterilir.</summary>
    private async void ParseSheet()
    {
        if (_loading || _data is null) return;
        int version = ++_parseVersion;
        var cols = Columns();
        if (!cols.ContainsKey(AthleteField.Bib))
        {
            _sheet = null;
            _preview.ItemsSource = null;
            _issues.ItemsSource = null;
            _next.IsEnabled = false;
            _sheetSummary.Foreground = Theme.Brush("AmberBrush");
            _sheetSummary.Text = "Göğüs numarası (Bib) sütununu seçin; eşleştirme göğüs numarasıyla yapılır.";
            return;
        }
        var dupCols = cols.GroupBy(kv => kv.Value).Where(g => g.Count() > 1).ToList();
        if (dupCols.Count > 0)
        {
            _next.IsEnabled = false;
            _sheetSummary.Foreground = Theme.Brush("RedBrush");
            _sheetSummary.Text = "Aynı sütun birden fazla alana seçilmiş: " + string.Join(", ", dupCols.SelectMany(g => g.Select(kv => AthleteSheet.Labels[kv.Key])));
            return;
        }
        var data = _data;
        bool header = _header.IsChecked == true;
        _next.IsEnabled = false;
        _sheetSummary.Foreground = Theme.Brush("MutedBrush");
        _sheetSummary.Text = "Kayıtlar denetleniyor…";
        try
        {
            var sheet = await Task.Run(() => AthleteSheet.Parse(data, header, cols));
            if (version != _parseVersion) return; // daha yeni bir seçim var
            ShowSheet(sheet);
        }
        catch (Exception ex)
        {
            if (version == _parseVersion) Fail("Kayıtlar denetlenemedi", ex);
        }
    }

    private void ShowSheet(AthleteSheetResult sheet)
    {
        _sheet = sheet;
        _preview.ItemsSource = _sheet.Rows.Take(500).ToList();
        _issues.ItemsSource = _sheet.Issues;
        bool empty = _sheet.Rows.Count == 0;
        _next.IsEnabled = !empty;
        _sheetSummary.Foreground = empty ? Theme.Brush("RedBrush") : _sheet.ErrorRows > 0 ? Theme.Brush("AmberBrush") : Theme.Brush("MutedBrush");
        _sheetSummary.Text = empty
            ? "Dosyada sporcu kaydı yok (boş dosya ya da yalnızca başlık satırı)."
            : $"{_sheet.Rows.Count:N0} kayıt · {_sheet.ErrorRows:N0} hatalı satır (kaydedilmez, eşleştirme ekranında düzeltilebilir) · {_sheet.WarningRows:N0} uyarılı satır · {_sheet.BlankRows:N0} boş satır atlandı.";
    }

    /// <summary>Yalnızca tanılama: denetim sonucu (arka plan denetimi bittiyse).</summary>
    internal AthleteSheetResult? SheetForDiagnostics => _sheet;

    /// <summary>Yalnızca tanılama: sütun eşleştirme ekranında bir alanın etiketi ve seçili sütun.</summary>
    internal (string Label, string Selected) MappingForDiagnostics(AthleteField field) =>
        (AthleteSheet.Labels[field], _map.TryGetValue(field, out var c) ? c.SelectedItem?.ToString() ?? "" : "");

    /// <summary>Yalnızca tanılama (--r03/--r04): "Tag List ile Eşleştir" düğmesinin yaptığını yapar. Kaydetmez.</summary>
    internal Task<bool> MatchForDiagnostics() => RunMatchCoreAsync();

    /// <summary>Yalnızca tanılama: ekranda gösterilen eşleştirme planı.</summary>
    internal MatchPlan? PlanForDiagnostics => _plan;

    /// <summary>Yalnızca tanılama (--r04): "Excel / CSV Dosyası Seç…" düğmesi (dosya seçme iletişim kutusu dahil).</summary>
    internal Task PickFileForDiagnostics() => Run(PickFileAsync);

    /// <summary>Yalnızca tanılama (--r04): "Onayla ve Kaydet" düğmesi (onay iletişim kutusu dahil).</summary>
    internal Task SaveForDiagnostics() => Run(SaveAsync);

    internal bool BusyForDiagnostics => _busy;

    internal bool NextEnabledForDiagnostics => _next.IsEnabled;

    /// <summary>Yalnızca tanılama: başlığı verilen metinle başlayan eşleştirme raporu sekmesini seçer.</summary>
    internal bool SelectReportTabForDiagnostics(string headerStart)
    {
        var tab = _tabs.Items.OfType<TabItem>().FirstOrDefault(t => t.Header is string h && h.StartsWith(headerStart, StringComparison.Ordinal));
        if (tab is null) return false;
        _tabs.SelectedItem = tab;
        return true;
    }

    // ---------------- eşleştirme
    private Task RunMatchAsync() => RunMatchCoreAsync();

    private async Task<bool> RunMatchCoreAsync()
    {
        if (_sheet is null || _sheet.Rows.Count == 0) return false;
        var rows = await Task.Run(() => _sheet.Rows.Select(s => new MatchEditRow(s)).ToList());
        if (!await RecheckAsync(rows)) return false;
        _rows = rows;
        ShowPage(2); // eşleştirme raporu
        return true;
    }

    private sealed record RowUpdate(int Index, string? Chip, string Action, string Issue);

    /// <summary>
    /// Eşleştirme planını ARKA PLANDA hesaplar (hiçbir şey kaydetmez), sonra tabloları günceller. İptal edilirse ekrandaki
    /// önceki sonuç aynen kalır. Başarılıysa true döner.
    /// </summary>
    private async Task<bool> RecheckAsync(List<MatchEditRow> rows)
    {
        foreach (var grid in new[] { _noChip, _dupBibs, _conflicts, _invalid }) grid.CommitEdit(DataGridEditingUnit.Row, true);
        var sheetRows = rows.Select(r => r.ToSheet()).ToList();
        (MatchPlan Plan, RowUpdate[] Updates) result;
        try
        {
            result = await Busy("Eşleştiriliyor", $"{sheetRows.Count:N0} sporcu Tag List kayıtlarıyla göğüs numarasına göre eşleştiriliyor…",
                (p, ct) => PlanCore(sheetRows, p, ct));
        }
        catch (OperationCanceledException)
        {
            FormDialog.Info(this, Title, "Eşleştirme iptal edildi. Hiçbir kayıt değiştirilmedi.");
            return false;
        }
        catch (Exception ex)
        {
            Fail("Eşleştirme yapılamadı", ex);
            return false;
        }

        var uiWatch = System.Diagnostics.Stopwatch.StartNew();
        var (plan, updates) = result;
        _plan = plan;
        foreach (var u in updates)
        {
            var row = rows[u.Index];
            if (u.Chip is not null) row.Chip = u.Chip;
            row.Action = u.Action;
            row.Issue = u.Issue;
        }
        var byLine = rows.ToDictionary(r => r.LineNo);
        List<MatchEditRow> Rows(IEnumerable<SheetAthlete> src) => [.. src.Select(s => byLine[s.LineNo])];

        var noChip = Rows(plan.WithoutChip.Select(p => p.Source));
        var dup = Rows(plan.DuplicateBibs.Select(i => i.Row));
        var conflicts = Rows(plan.ChipConflicts.Select(i => i.Row));
        var invalid = Rows(plan.Invalid.Select(i => i.Row));
        var notInList = Rows(plan.NotInTagList.Select(i => i.Row));
        var matched = Rows(plan.Planned.Select(p => p.Source));
        _noChip.ItemsSource = noChip;
        _dupBibs.ItemsSource = dup;
        _conflicts.ItemsSource = conflicts;
        _invalid.ItemsSource = invalid;
        _notInList.ItemsSource = notInList;
        _matched.ItemsSource = matched;
        // Görüntü için: DURUM metni Club alanında taşınır (kayıt değiştirilmez; yalnızca bu tablo için kopya).
        _chipNoAthlete.ItemsSource = plan.UnregisteredRemaining
            .Select(a => a with { Club = "Başlangıç listesinde bu göğüs no yok — Kayıtsız kalır" + (a.ChipId.Length == 0 ? " (chip bağlı değil)" : "") }).ToList();
        _freeChips.ItemsSource = plan.ChipsWithoutAthlete
            .Select(a => new KeyValuePair<string, string>(a.ChipId + (a.Bib.Length > 0 ? "   (Tag List bib " + a.Bib + ")" : ""), a.ChipId)).ToList();

        SetTile(_tRunList, plan.RunListCount);
        if (!plan.RestrictedToTagList) _tRunList.Text = "—";
        SetTile(_tTotal, plan.TotalAthletes);
        SetTile(_tMatched, plan.MatchedToRunList);
        SetTile(_tUnregistered, plan.UnregisteredRemaining.Count, warnIfPositive: true);
        SetTile(_tNotInList, notInList.Count, warnIfPositive: true);
        SetTile(_tDup, dup.Count, errorIfPositive: true);
        SetTile(_tConflict, conflicts.Count, errorIfPositive: true);
        SetTile(_tInvalid, invalid.Count, errorIfPositive: true);
        _tMatched.Foreground = Theme.Brush("GreenBrush");

        int keep = Math.Max(0, _tabs.SelectedIndex);
        ClearTabs(_tabs);
        if (plan.RestrictedToTagList) _tabs.Items.Add(new TabItem { Header = $"Tag List'te Bulunamayan ({notInList.Count:N0})", Content = _notInList });
        _tabs.Items.Add(new TabItem { Header = $"Kayıtsız Kalan Göğüs No ({plan.UnregisteredRemaining.Count:N0})", Content = _chipNoAthlete });
        _tabs.Items.Add(new TabItem { Header = $"Chipi Bulunamayan Sporcular ({noChip.Count:N0})", Content = _noChip.Tag });
        _tabs.Items.Add(new TabItem { Header = $"Tekrarlanan Göğüs No ({dup.Count:N0})", Content = _dupBibs });
        _tabs.Items.Add(new TabItem { Header = $"Çakışan Chip Eşleştirmeleri ({conflicts.Count:N0})", Content = _conflicts });
        _tabs.Items.Add(new TabItem { Header = $"Geçersiz Kayıtlar ({invalid.Count:N0})", Content = _invalid });
        _tabs.Items.Add(new TabItem { Header = $"Eşleşen / Kaydedilecek ({plan.Planned.Count:N0})", Content = _matched });
        _tabs.SelectedIndex = Math.Min(keep, _tabs.Items.Count - 1);

        _save.IsEnabled = plan.Planned.Count > 0 && !_rt.ReadOnly;
        _matchNote.Foreground = plan.NotAppliedCount > 0 ? Theme.Brush("AmberBrush") : Theme.Brush("MutedBrush");
        _matchNote.Text = (plan.RestrictedToTagList
                              ? $"{plan.Planned.Count:N0} Kayıtsız satır sporcu bilgisiyle güncellenecek (yeni satır açılmaz). " +
                                (notInList.Count > 0 ? $"Tag List'te bulunamayan {notInList.Count:N0} sporcu listeye EKLENMEYECEK. " : "")
                              : $"{plan.Planned.Count:N0} sporcu kaydedilecek (yarışta onaylı Tag List yok; listede olmayan numaralar yeni kayıt olur). ") +
                          (plan.NotAppliedCount - notInList.Count > 0 ? $"{plan.NotAppliedCount - notInList.Count:N0} sorunlu satır KAYDEDİLMEYECEK; ✎ hücreleri düzeltip \"Yeniden Kontrol Et\"e basın. " : "") +
                          "Eşleştirme göğüs numarasıyla yapılır; satır sırası kullanılmaz.";
        LastUiApplyMs = uiWatch.ElapsedMilliseconds;
        return true;
    }

    /// <summary>Yalnızca tanılama: eşleştirme sonucunun arayüze uygulanma süresi (ms).</summary>
    internal long LastUiApplyMs { get; private set; }

    /// <summary>Arka plan işi: eşleştirme planı ve satır bazında işlem/sorun metinleri (arayüz nesnelerine dokunmaz).</summary>
    private (MatchPlan, RowUpdate[]) PlanCore(List<SheetAthlete> rows, IProgress<int> progress, CancellationToken ct)
    {
        progress.Report(5);
        var plan = _rt.PlanAthleteMatch(rows);
        ct.ThrowIfCancellationRequested();
        progress.Report(60);
        var index = new Dictionary<int, int>(rows.Count);
        for (int i = 0; i < rows.Count; i++) index[rows[i].LineNo] = i;
        var chip = new string?[rows.Count];
        var action = new string[rows.Count];
        var issue = new string[rows.Count];
        Array.Fill(action, "");
        Array.Fill(issue, "");
        var athletes = _rt.Engine.Athletes.ToDictionary(a => a.Id);
        var percent = new PercentReporter(progress, 60, 100);
        int n = 0;
        foreach (var p in plan.Planned)
        {
            if ((++n & 4095) == 0)
            {
                ct.ThrowIfCancellationRequested();
                percent.Report(n, plan.Planned.Count);
            }
            if (!index.TryGetValue(p.Source.LineNo, out int i)) continue;
            chip[i] = p.ChipId;
            action[i] = p.MergedChipOnlyId != 0 ? "Güncellenecek + göğüs numarasız Tag List chipi bağlanacak"
                : p.ExistingId == 0 ? "Yeni kayıt"
                : athletes.TryGetValue(p.ExistingId, out var ex) && ex.IsUnregistered ? "Kayıtsız satır güncellenecek (göğüs no eşleşti)"
                : "Mevcut kayıt güncellenecek";
            if (p.ChipId.Length == 0) issue[i] = p.ExistingId != 0 ? "bu göğüs numarasına bağlı chip yok (Tag List'te yok ya da çakışmalı)" : "chip bulunamadı (Tag List'te bu göğüs no yok)";
        }
        foreach (var m in plan.DuplicateBibs.Concat(plan.ChipConflicts).Concat(plan.Invalid).Concat(plan.NotInTagList))
        {
            if (index.TryGetValue(m.Row.LineNo, out int i)) issue[i] = m.Message;
        }
        ct.ThrowIfCancellationRequested();
        var updates = new RowUpdate[rows.Count];
        for (int i = 0; i < rows.Count; i++) updates[i] = new RowUpdate(i, chip[i], action[i], issue[i]);
        progress.Report(100);
        return (plan, updates);
    }

    private async Task AssignChipAsync()
    {
        if (_noChip.SelectedItem is not MatchEditRow row)
        {
            FormDialog.Error(this, "Önce soldaki listeden bir sporcu seçin.");
            return;
        }
        if (_freeChips.SelectedValue is not string chip)
        {
            FormDialog.Error(this, "Sağdaki listeden bir chip seçin.");
            return;
        }
        if (!FormDialog.Confirm(this, $"Chip {chip}, göğüs no {row.Bib} ({row.Name}) sporcusuna atansın mı?")) return;
        string old = row.Chip;
        row.Chip = chip;
        if (!await RecheckAsync(_rows)) row.Chip = old;
    }

    /// <summary>Ek eşleştirme listesi (chip ↔ göğüs no): yalnızca chip'i boş olan sporculara, göğüs numarasıyla uygulanır.</summary>
    private async Task LoadExtraMapAsync()
    {
        var open = new OpenFileDialog { Title = "Ek eşleştirme listesi (chip ↔ göğüs no)", Filter = "Excel ya da CSV (*.xlsx;*.csv;*.txt)|*.xlsx;*.csv;*.txt|Tüm dosyalar (*.*)|*.*" };
        if (open.ShowDialog(this) != true) return;
        string path = open.FileName;
        TabularData data;
        try
        {
            data = await Busy("Ek liste okunuyor", Path.GetFileName(path) + " okunuyor…", (p, ct) =>
            {
                byte[] bytes = File.ReadAllBytes(path);
                ct.ThrowIfCancellationRequested();
                return TabularReader.Read(bytes, null, p, ct);
            });
        }
        catch (OperationCanceledException)
        {
            FormDialog.Info(this, Title, "Ek liste okuma iptal edildi.");
            return;
        }
        catch (Exception ex)
        {
            Fail("Ek eşleştirme listesi okunamadı", ex, path);
            return;
        }
        var mapping = ChipBibMappingDialog.Ask(this, data, Path.GetFileName(path));
        if (mapping is null) return;
        var analysis = TagListAnalyzer.Analyze(data, mapping);
        var (rows, assigned, skipped) = AthleteMatcher.ApplyChipMap([.. _rows.Select(r => r.ToSheet())], analysis.Entries);
        var byLine = _rows.ToDictionary(r => r.LineNo);
        var previous = _rows.ToDictionary(r => r.LineNo, r => r.Chip);
        foreach (var s in rows) byLine[s.LineNo].Chip = s.ChipId;
        if (!await RecheckAsync(_rows))
        {
            foreach (var r in _rows) r.Chip = previous[r.LineNo]; // iptal: ek liste uygulanmamış sayılır
            return;
        }
        FormDialog.Info(this, Title, $"Ek listeden {assigned:N0} sporcuya chip atandı. {skipped:N0} sporcuda listede farklı chip yazılı olduğu için değiştirilmedi. " +
                                     $"Ek listede çakışmalı {analysis.Entries.Count(e => e.Conflict.Length > 0):N0} kayıt kullanılmadı.");
    }

    private async Task SaveAsync()
    {
        if (_plan is null) return;
        if (!await RecheckAsync(_rows)) return;
        var plan = _plan!;
        if (_strict && (plan.NotAppliedCount > 0 || (_sheet?.WarningRows ?? 0) > 0))
        {
            FormDialog.Error(this, "Katı yükleme modu açık (Ayarlar → Genel): listede sorunlu ya da uyarılı satır olduğu için hiçbir kayıt alınmadı. Sorunları düzeltin ya da katı modu kapatın.");
            return;
        }
        int add = plan.Planned.Count(p => p.ExistingId == 0), upd = plan.Planned.Count - add;
        string message = $"{plan.Planned.Count:N0} sporcu yerel veritabanına kaydedilecek ({add:N0} yeni, {upd:N0} güncelleme).\n" +
                         $"Chip ile eşleşen: {plan.MatchedCount:N0} · chipsiz: {plan.WithoutChip.Count():N0}.\n" +
                         (plan.NotInTagList.Count > 0 ? $"Tag List'te bulunamayan {plan.NotInTagList.Count:N0} sporcu listeye eklenmeyecek.\n" : "") +
                         (plan.NotAppliedCount - plan.NotInTagList.Count > 0 ? $"{plan.NotAppliedCount - plan.NotInTagList.Count:N0} sorunlu satır kaydedilmeyecek.\n" : "") +
                         "Sonuçlar tüm ham okumalardan yeniden hesaplanacak (ham kayıtlar değişmez).\n\nOnaylıyor musunuz?";
        if (!FormDialog.Confirm(this, message)) return;
        try
        {
            Saved = await Busy("Kaydediliyor", $"{plan.Planned.Count:N0} sporcu kaydediliyor; sonuçlar ham okumalardan yeniden hesaplanıyor…",
                (p, _) => _rt.ApplyAthleteMatch(plan, p),
                cancelNote: "Kayıt tek bir veritabanı işlemidir; yarıda kesilmez (ya tamamı yazılır ya hiçbiri). Ham okumalar değiştirilmez.");
        }
        catch (Exception ex)
        {
            Fail("Sporcu listesi kaydedilemedi", ex);
            return;
        }
        LastSummary = ImportSummary(plan);
        FormDialog.Info(this, Title, $"Kaydedildi: {Saved.Value.Added:N0} yeni, {Saved.Value.Updated:N0} güncellendi" +
                                     (Saved.Value.Merged > 0 ? $", {Saved.Value.Merged:N0} göğüs numarasız Tag List chipi sporcuya bağlandı" : "") + ".\n\n" + LastSummary);
        DialogResult = true;
    }

    /// <summary>İçe aktarma sonrası eşleştirme kontrolü (Revizyon 05). Kayıtsız kalan sayısı kayıttan sonraki duruma göre.</summary>
    internal string? LastSummary { get; private set; }

    private string ImportSummary(MatchPlan plan)
    {
        int unregistered = _rt.Engine.Athletes.Count(a => a.Bib.Length > 0 && a.IsUnregistered);
        var sb = new System.Text.StringBuilder("Eşleştirme kontrolü:\n");
        sb.AppendLine(plan.RestrictedToTagList ? $"• Toplam Tag List kaydı (göğüs no): {plan.RunListCount:N0}" : "• Toplam Tag List kaydı: — (yarışta onaylı Tag List yok)");
        sb.AppendLine($"• İçe aktarılan sporcu: {plan.TotalAthletes:N0}");
        sb.AppendLine($"• Başarıyla eşleşen sporcu: {plan.MatchedToRunList:N0}");
        sb.AppendLine($"• Kayıtsız kalan göğüs no: {unregistered:N0}");
        sb.AppendLine($"• Tag List'te bulunamayan sporcu göğüs no: {plan.NotInTagList.Count:N0}" + (plan.NotInTagList.Count > 0 ? " (listeye eklenmedi)" : ""));
        if (plan.NotInTagList.Count > 0)
        {
            sb.AppendLine("    " + string.Join(", ", plan.NotInTagList.Take(30).Select(i => i.Row.Bib)) + (plan.NotInTagList.Count > 30 ? ", …" : ""));
        }
        sb.AppendLine($"• Tekrarlanan / çakışan göğüs no: {plan.DuplicateBibs.Count:N0} / {plan.ChipConflicts.Count:N0}");
        if (plan.Invalid.Count > 0) sb.AppendLine($"• Geçersiz kayıt: {plan.Invalid.Count:N0}");
        return sb.ToString().TrimEnd();
    }
}

/// <summary>Ek eşleştirme listesi için chip ve göğüs no sütunlarını kullanıcıya seçtirir (tahmin yok).</summary>
public static class ChipBibMappingDialog
{
    public static TagListMapping? Ask(Window owner, TabularData data, string fileName)
    {
        var d = new FormDialog("Ek eşleştirme listesi — sütunlar", owner, 560, "Uygula");
        d.AddNote($"{fileName} · {data.Format} · {data.ColumnCount} sütun · {data.Rows.Count:N0} satır");
        var header = d.AddCheck("İlk satır başlık satırı", true);
        var chip = new ComboBox();
        var bib = new ComboBox();
        void Fill()
        {
            var labels = data.ColumnLabels(header.IsChecked == true);
            int c = chip.SelectedValue is int ci ? ci : -1, b = bib.SelectedValue is int bi ? bi : -1;
            foreach (var (combo, sel) in new[] { (chip, c), (bib, b) })
            {
                combo.DisplayMemberPath = "Key";
                combo.SelectedValuePath = "Value";
                var items = new List<KeyValuePair<string, int>> { new("— seçilmedi —", -1) };
                items.AddRange(labels.Select((l, i) => new KeyValuePair<string, int>(l, i)));
                combo.ItemsSource = items;
                combo.SelectedValue = sel;
            }
        }
        Fill();
        header.Checked += (_, _) => Fill();
        header.Unchecked += (_, _) => Fill();
        d.AddRow(("Chip ID sütunu", chip), ("Göğüs no sütunu", bib));
        var sample = string.Join("\n", data.Rows.Where(r => !r.IsBlank).Take(4).Select(r => string.Join("  |  ", r.Cells.Take(8))));
        d.AddNote("İlk satırlar:\n" + sample);
        d.Validate = () =>
        {
            int c = chip.SelectedValue is int ci ? ci : -1, b = bib.SelectedValue is int bi ? bi : -1;
            if (c < 0 || b < 0) return "Chip ve göğüs no sütunlarının ikisi de seçilmeli.";
            return c == b ? "Chip ve göğüs no için farklı sütunlar seçin." : null;
        };
        if (d.ShowDialog() != true) return null;
        return new TagListMapping(header.IsChecked == true, (int)chip.SelectedValue!, (int)bib.SelectedValue!, data.Delimiter);
    }
}
