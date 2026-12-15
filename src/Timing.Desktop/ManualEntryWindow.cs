using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Timing.App;
using Timing.App.Manual;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 34: Manuel Derece Girişi. Göğüs no + Enter → sporcunun bilgileri ve KENDİ parkurundaki tüm ölçüm noktaları satır satır
/// (Kontrol noktası · Geçiş saati · Geçiş derecesi · Veri durumu). Eksik satıra mutlak geçiş saati YA DA seçilen referansa (Gun / Mat)
/// göre geçiş derecesi girilir (ikisi aynı satırda birlikte girilemez); birden çok satır tek kayıtta. Gerçek ölçümler düzenlemeye
/// kapalıdır; düzeltme yalnızca "Düzelt…" ile, işlem nedeni ve yetkili onayıyla. Hatalı kayıt sonuçlara işlenmez.
/// </summary>
public sealed class ManualEntryWindow : OpsWindow
{
    private readonly TextBox _bib = new() { Width = 110, FontSize = 15, FontFamily = new FontFamily("Consolas"), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ComboBox _reference = new() { Width = 230 };
    private readonly WrapPanel _info = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly Grid _table = new();
    private readonly ComboBox _source = new() { IsEditable = true, Width = 220 };
    private readonly TextBox _reason = new() { MinWidth = 260 };
    private readonly TextBox _approver = new() { Width = 200 };
    private readonly CheckBox _acceptWarnings = new() { Content = "Uyarıları gördüm, yine de kaydet", Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _messages = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly List<RowInputs> _inputs = [];
    private ManualSheet? _sheet;
    private EventRuntime? _sheetRt; // Revizyon 49: sayfanın yüklendiği yarış — başka yarışa ASLA yazılmaz
    private bool _dirty;

    /// <summary>Revizyon 76: düzenlenebilir satırda ortak derece bileşeni (Saat / Dakika / Saniye).</summary>
    private sealed record RowInputs(ManualSheetRow Row, DegreeBoxes? Degree, TextBlock Note);

    public ManualEntryWindow(MainWindow main) : base(main, "Manuel Derece Girişi", 1040, 760, TimeSpan.FromSeconds(2))
    {
        MinWidth = 760;
        MinHeight = 480;
        // Revizyon 75: derece = yarış başlangıcından geçen süre; varsayılan referans Gun Time. Mat ayrı seçilir, ikisi karıştırılmaz.
        _reference.Items.Add(new ComboBoxItem { Content = "Gun Time (resmi yarış / grup startından)", Tag = ManualInputMode.GunDegree });
        _reference.Items.Add(new ComboBoxItem { Content = "Mat Time (sporcunun start matı geçişinden)", Tag = ManualInputMode.MatDegree });
        _reference.SelectedIndex = 0;
        _reference.SelectionChanged += (_, _) => Render();
        foreach (string s in new[] { "Kamera kaydı", "Yedek reader", "Hakem / görevli kaydı", "Fotofiniş", "Diğer doğrulanabilir kaynak" }) _source.Items.Add(s);
        _bib.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Run(() => LoadBib(_bib.Text));
            }
        };

        var bar = new WrapPanel();
        bar.Children.Add(Label("Göğüs No"));
        bar.Children.Add(_bib);
        bar.Children.Add(ToolbarButton("", "Getir (Enter)", () => LoadBib(_bib.Text)));
        bar.Children.Add(Label("Derece referansı"));
        bar.Children.Add(_reference);

        var scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _table };
        var form = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        form.Children.Add(Label("Veri kaynağı"));
        form.Children.Add(_source);
        form.Children.Add(Label("İşlem nedeni (zorunlu)"));
        form.Children.Add(_reason);
        form.Children.Add(Label("Onaylayan yetkili"));
        form.Children.Add(_approver);
        form.Children.Add(_acceptWarnings);
        var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(ToolbarButton("", "Kontrol Et", () => Check()));
        buttons.Children.Add(ToolbarButton("", "Kaydet", SaveClicked, primary: true));
        buttons.Children.Add(ToolbarButton("", "Bu sporcunun son işlemini geri al", UndoClicked));
        buttons.Children.Add(ToolbarButton("", "Girişleri temizle", () => Render()));

        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition());
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.Children.Add(_info);
        Grid.SetRow(scroller, 1);
        body.Children.Add(scroller);
        var bottom = new StackPanel();
        bottom.Children.Add(form);
        bottom.Children.Add(buttons);
        bottom.Children.Add(_messages);
        Grid.SetRow(bottom, 2);
        body.Children.Add(bottom);
        SetLayout("", bar, body);
        StatusText.Text = "Göğüs numarasını yazıp Enter'a basın. Gerçek reader ölçümleri düzenlemeye kapalıdır.";
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text, Margin = new Thickness(0, 0, 8, 4), VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Brush("MutedBrush"),
    };

    private ManualInputMode DegreeMode => (ManualInputMode)((ComboBoxItem)_reference.SelectedItem).Tag;

    // ===================================================================== yükleme / çizim

    /// <summary>Göğüs numarasıyla sporcuyu yükler (Enter). Önceki girişler temizlenir.</summary>
    public void LoadBib(string bib)
    {
        if (Rt is not { } rt) return;
        _bib.Text = (bib ?? "").Trim();
        _sheet = rt.GetManualSheet(_bib.Text, out string error);
        _sheetRt = _sheet is null ? null : rt;
        _messages.Text = "";
        _acceptWarnings.IsChecked = false;
        _acceptWarnings.Visibility = Visibility.Collapsed;
        if (_sheet is null)
        {
            ClearSheet();
            SetStatus(error, true);
            return;
        }
        _approver.IsEnabled = true;
        Render();
        SetStatus($"{_sheet.Athlete.Bib} {_sheet.Athlete.DisplayName}: {_sheet.Rows.Count} ölçüm noktası ({_sheet.Race.Name} parkuru)." +
                  (_sheet.ResultsFinal ? " Sonuçlar KESİNLEŞTİRİLMİŞ: kayıt için onaylayan yetkili zorunlu." : ""), false);
    }

    /// <summary>Sayfayı ve yazılmış girişleri temizler.</summary>
    private void ClearSheet()
    {
        _sheet = null;
        _sheetRt = null;
        _dirty = false;
        _info.Children.Clear();
        _table.Children.Clear();
        _table.RowDefinitions.Clear();
        _inputs.Clear();
        _messages.Text = "";
        _acceptWarnings.IsChecked = false;
        _acceptWarnings.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// Revizyon 49 (denetim bulgusu): yarış değişince önceki yarışın sayfası ve yazılmış girişleri temizlenir. Önceden sayfa kalıyordu ve Kaydet
    /// yeni yarışta aynı göğüs numaralı BAŞKA bir sporcuya manuel geçiş yazabiliyordu.
    /// </summary>
    protected override void OnUnbind(EventRuntime rt)
    {
        bool had = _sheet is not null;
        ClearSheet();
        _bib.Text = "";
        _reason.Text = "";
        _approver.Text = "";
        if (had) SetStatus("Yarış değişti: önceki yarışın sporcu sayfası ve yazılmış girişler temizlendi (hiçbir şey kaydedilmedi).", true);
    }

    /// <summary>Sayfa şu anki yarışa mı ait (kayıt / doğrulama yalnızca bu durumda).</summary>
    private bool SheetBelongsTo(EventRuntime rt) => _sheet is not null && ReferenceEquals(_sheetRt, rt);

    protected override void OnTick()
    {
        // Açık sayfa sonuç değişince yenilenir (yazılmış girişler korunur: yalnızca giriş yokken).
        if (_sheet is null || Rt is not { } rt || !SheetBelongsTo(rt) || _inputs.Any(i => i.Degree?.IsEdited == true)) return;
        var fresh = rt.GetManualSheet(_sheet.Athlete.Bib, out _);
        if (fresh is null) return;
        if (_dirty || !SameRows(fresh, _sheet))
        {
            _dirty = false;
            _sheet = fresh;
            Render();
        }
    }

    private static bool SameRows(ManualSheet a, ManualSheet b) =>
        a.Rows.Count == b.Rows.Count && a.Result.GunTime == b.Result.GunTime && a.Result.OverallRank == b.Result.OverallRank &&
        a.Rows.Zip(b.Rows).All(x => x.First.Time == x.Second.Time && x.First.Source == x.Second.Source);

    private void Render()
    {
        if (_sheet is not { } sh) return;
        var a = sh.Athlete;
        var r = sh.Result;
        _info.Children.Clear();
        void Info(string label, string value, Brush? brush = null, double size = 13)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 22, 6) };
            sp.Children.Add(new TextBlock { Text = label, FontSize = 10.5, Foreground = Theme.Brush("MutedBrush") });
            sp.Children.Add(new TextBlock { Text = value.Length == 0 ? "—" : value, FontSize = size, FontWeight = FontWeights.SemiBold, Foreground = brush ?? Theme.Brush("TextBrush") });
            _info.Children.Add(sp);
        }
        Info("Göğüs No", a.Bib, Theme.Brush("AccentBrush"), 17);
        Info("Ad Soyad", a.DisplayName, null, 17);
        Info("Mesafe", sh.Race.Name);
        Info("Ülke", a.Country);
        Info("Cinsiyet", a.Gender);
        Info("Yaş kategorisi", a.AgeCategory);
        Info("Gun Time", TimeFormat.Duration(r.GunTime), Theme.Brush("GreenBrush"), 15);
        Info("Mat Time", TimeFormat.Duration(r.MatTime), Theme.Brush("GreenBrush"), 15);
        Info("Genel sıra", r.OverallRank?.ToString(CultureInfo.InvariantCulture) ?? "");
        Info("Cinsiyet sırası", sh.GenderRank?.ToString(CultureInfo.InvariantCulture) ?? "");
        Info("Kategori sırası", r.CategoryRank?.ToString(CultureInfo.InvariantCulture) ?? "");
        Info("Durum", r.Status.ToString());

        _table.Children.Clear();
        _table.RowDefinitions.Clear();
        _table.ColumnDefinitions.Clear();
        foreach (double w in new[] { 230.0, 190, 170, 170, 110 }) _table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        _table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 120 });
        _inputs.Clear();
        // Revizyon 75 / 76: operatör yalnızca DERECE girer — ortak Saat / Dakika / Saniye kutuları (milisaniye yok); geçiş saati salt okunur.
        string degreeHead = DegreeMode == ManualInputMode.MatDegree ? "Derece (Mat Time)" : "Derece (Gun Time)";
        AddRow(0, Head("Kontrol noktası"), Head(degreeHead), Head("Geçiş saati (salt okunur)"), Head("Veri durumu"), Head(""), Head("Bilgi / doğrulama"));
        int rowIndex = 1;
        foreach (var row in sh.Rows)
        {
            string kind = row.Role switch { PointKind.Start => "Start", PointKind.Finish => "Finish", _ => "TP" };
            var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            name.Children.Add(new TextBlock { Text = row.Point.Name, FontWeight = FontWeights.SemiBold, FontSize = 13.5 });
            name.Children.Add(new TextBlock { Text = $"{kind} · {(row.Metres > 0 || row.Role == PointKind.Start ? MetreInput.Display(row.Metres) : "metre yok")}", FontSize = 10.5, Foreground = Theme.Brush("MutedBrush") });
            var brush = SourceBrush(row.Source);
            TimeSpan? degree = DegreeMode == ManualInputMode.MatDegree ? row.MatDegree : row.GunDegree;
            FrameworkElement clockCell, degreeCell;
            DegreeBoxes? degreeBox = null;
            if (row.CanEnter)
            {
                degreeBox = InputBox(row.Source == PassSource.Estimated && degree is { } d ? "~" + RaceDegree.Text(d) : "girilmedi");
                degreeBox.Tag = "manual:degree:" + row.Index.ToString(CultureInfo.InvariantCulture);
                degreeCell = degreeBox;
                clockCell = Value(row.Source == PassSource.Estimated ? "~" + TimeFormat.Clock(row.Time) : "—", brush);
            }
            else
            {
                clockCell = Value(TimeFormat.Clock(row.Time), brush);   // gerçek reader okuması: özgün saat biçimi korunur
                degreeCell = Value(degree is { } d ? RaceDegree.Text(d) : "—", brush);
            }
            var status = Value(row.SourceText, brush);
            status.ToolTip = RowTip(row);
            FrameworkElement action = new Border();
            if (!row.CanEnter)
            {
                var fix = new Button { Content = "Düzelt…", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 2, 6, 2), ToolTip = "Gerçek ölçümün düzeltilmesi: işlem nedeni ve yetkili onayı gerekir. Ham reader kaydı değişmez." };
                fix.Click += (_, _) => Run(() => CorrectClicked(row));
                action = fix;
            }
            var note = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5, Foreground = Theme.Brush("MutedBrush"), Text = RowNote(row) };
            AddRow(rowIndex++, name, degreeCell, clockCell, status, action, note);
            _inputs.Add(new RowInputs(row, degreeBox, note));
        }

        static TextBlock Head(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush("MutedBrush"), Margin = new Thickness(0, 0, 0, 4) };
        static TextBlock Value(string text, Brush brush) => new()
        {
            Text = text, Foreground = brush, FontFamily = new FontFamily("Consolas"), FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center,
        };
    }

    private DegreeBoxes InputBox(string hint)
    {
        var box = new DegreeBoxes
        {
            Margin = new Thickness(0, 3, 10, 3),
            ToolTip = $"Yarış derecesi (başlangıçtan geçen süre): Saat / Dakika / Saniye. Günün saati GİRİLMEZ. Yalnızca yazdığınız satırlar kaydedilir. Şu an: {hint}",
        };
        box.UserChanged += (_, _) => _acceptWarnings.IsChecked = false;
        return box;
    }

    private void AddRow(int index, params FrameworkElement[] cells)
    {
        _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var line = new Border
        {
            BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(0, 0, 0, 1),
            Background = index == 0 ? Theme.Brush("PanelBrush") : index % 2 == 0 ? Theme.Brush("RowAltBrush") : Brushes.Transparent,
        };
        Grid.SetRow(line, index);
        Grid.SetColumnSpan(line, cells.Length);
        _table.Children.Add(line);
        for (int c = 0; c < cells.Length; c++)
        {
            cells[c].Margin = new Thickness(6, 5, 6, 5);
            Grid.SetRow(cells[c], index);
            Grid.SetColumn(cells[c], c);
            _table.Children.Add(cells[c]);
        }
    }

    private static Brush SourceBrush(PassSource s) => s switch
    {
        PassSource.Real => Theme.Brush("TextBrush"),
        PassSource.Manual or PassSource.Corrected => Theme.Brush("InfoBrush"),
        PassSource.Estimated => Theme.Brush("AccentBrush"),
        _ => Theme.Brush("MutedBrush"),
    };

    private static string RowNote(ManualSheetRow row) => row.Source switch
    {
        PassSource.Missing => "Eksik — Saat / Dakika / Saniye kutularına derece girin.",
        PassSource.Estimated => $"Tahmini (~{TimeFormat.Clock(row.Time)}): gerçek ölçüm değil. Doğrulanmış kaynaktan girilirse tahminin yerini alır.",
        PassSource.Manual => $"Manuel: {row.Manual?.Source}{(row.Manual is { Reason.Length: > 0 } m ? " · " + m.Reason : "")}",
        PassSource.Corrected => $"Yetkili düzeltme ({row.Manual?.ApprovedBy}); ham ölçüm {string.Join(", ", row.RealTimes.Select(t => TimeFormat.Clock(t)))} korunuyor.",
        _ => row.RealTimes.Count > 1 ? $"Reader ölçümü ({row.RealTimes.Count} geçiş kaydı)" : "Reader ölçümü — düzenlemeye kapalı.",
    };

    private static string RowTip(ManualSheetRow row)
    {
        if (row.Manual is { } m)
        {
            return $"Kaynak: {(m.Source.Length > 0 ? m.Source : "—")}\nNeden: {m.Reason}\nTarih: {m.CreatedUtc.ToLocalTime():dd.MM.yyyy HH:mm:ss}\n" +
                   $"Kaydeden: {m.CreatedBy}" + (m.ApprovedBy.Length > 0 ? $"\nOnaylayan: {m.ApprovedBy}" : "") + (m.OperationId > 0 ? $"\nİşlem #{m.OperationId}" : "");
        }
        if (row.Estimate is { } e)
        {
            return $"TAHMİNİ GEÇİŞ (resmi değil)\nYöntem: {e.Method}\nNeden: {e.Reason}\nTarih: {e.CreatedUtc.ToLocalTime():dd.MM.yyyy HH:mm:ss}\nOnaylayan: {e.CreatedBy} (işlem #{e.OperationId})";
        }
        return row.Source == PassSource.Real ? "Reader (ham chip) ölçümü" : "Geçiş yok";
    }

    // ===================================================================== kontrol / kaydet

    /// <summary>Yazılan dereceler (boş satırlar hariç). Revizyon 75: yalnızca derece (seçili referans); mutlak saat girişi yok.</summary>
    private (List<ManualInput> Inputs, List<string> Errors) CollectInputs()
    {
        var list = new List<ManualInput>();
        var errors = new List<string>();
        foreach (var i in _inputs)
        {
            if (i.Degree is not { IsEdited: true } box) continue;
            if (!box.TryGetValue(out var value, out string? error))
            {
                errors.Add($"{i.Row.Point.Name}: {error}");
                continue;
            }
            list.Add(new ManualInput(i.Row.Point.Id, DegreeMode, RaceDegree.Text(value), i.Row.Index));
        }
        return (list, errors);
    }

    /// <summary>Girişleri doğrular ve satırlarda sonucu gösterir (hiçbir şey yazmaz). Kayıt yapılabilirse true.</summary>
    public bool Check()
    {
        if (_sheet is null || Rt is not { } rt || !SheetBelongsTo(rt)) return false;
        var (inputs, errors) = CollectInputs();
        if (inputs.Count == 0 && errors.Count == 0)
        {
            ShowMessages(["Kaydedilecek değer yok: eksik satırın Saat / Dakika / Saniye kutularına yarış derecesi yazın."], true);
            return false;
        }
        var (entries, issues, _) = rt.CheckManualInputs(_sheet, inputs);
        foreach (var i in _inputs) i.Note.Text = RowNote(i.Row);
        foreach (var e in entries)
        {
            var target = _inputs.First(x => x.Row.Index == e.SlotIndex);
            var gun = _sheet.OfficialStart is DateTime g ? " · Gun " + RaceDegree.Text(e.Time - g) : "";
            var mat = _sheet.ChipStart is DateTime c && target.Row.Role != PointKind.Start ? " · Mat " + RaceDegree.Text(e.Time - c) : "";
            target.Note.Text = $"→ {TimeFormat.Clock(e.Time)}{gun}{mat}";
            target.Note.Foreground = Theme.Brush("GreenBrush");
        }
        foreach (var issue in issues.Where(x => x.SlotIndex >= 0))
        {
            if (_inputs.FirstOrDefault(x => x.Row.Index == issue.SlotIndex) is not { } target) continue;
            target.Note.Text = issue.Message;
            target.Note.Foreground = issue.Level == IssueLevel.Error ? Theme.Brush("RedBrush") : Theme.Brush("AmberBrush");
        }
        var all = errors.Concat(issues.Select(i => (i.Level == IssueLevel.Error ? "HATA: " : "UYARI: ") + i.Message)).ToList();
        bool hasError = errors.Count > 0 || issues.Any(i => i.Level == IssueLevel.Error);
        bool hasWarning = issues.Any(i => i.Level == IssueLevel.Warning);
        _acceptWarnings.Visibility = hasWarning ? Visibility.Visible : Visibility.Collapsed;
        if (all.Count == 0) all.Add($"{entries.Count} giriş geçerli. Kaydetmek için işlem nedenini yazıp \"Kaydet\".");
        ShowMessages(all, hasError);
        return !hasError;
    }

    private void SaveClicked()
    {
        var result = Save();
        if (result is null) return;
        if (result.Saved) FormDialog.Info(this, "Manuel Derece Girişi", result.Message);
    }

    /// <summary>Kaydeder (tanılama da kullanır). Doğrulama hatası varsa hiçbir şey yazılmaz.</summary>
    public ManualSaveResult? Save()
    {
        if (_sheet is null || Rt is not { } rt || !SheetBelongsTo(rt)) return null;
        if (!Check()) return null;
        var (inputs, _) = CollectInputs();
        var result = rt.SaveManualPasses(new ManualSaveRequest(_sheet.Athlete.Bib, inputs, _source.Text, _reason.Text,
            _acceptWarnings.IsChecked == true, _approver.Text));
        if (!result.Saved)
        {
            ShowMessages([.. result.Issues.Select(i => (i.Level == IssueLevel.Error ? "HATA: " : "UYARI: ") + i.Message).Prepend(result.Message).Distinct()], true);
            _acceptWarnings.Visibility = result.HasWarnings ? Visibility.Visible : _acceptWarnings.Visibility;
            return result;
        }
        string bib = _sheet.Athlete.Bib;
        LoadBib(bib);
        ShowMessages([result.Message], false);
        Vm.SetStatus(result.Message);
        return result;
    }

    private void ShowMessages(IReadOnlyList<string> lines, bool error)
    {
        _messages.Text = string.Join("\n", lines);
        _messages.Foreground = error ? Theme.Brush("RedBrush") : Theme.Brush("GreenBrush");
    }

    private void SetStatus(string text, bool error)
    {
        StatusText.Text = text;
        StatusText.Foreground = error ? Theme.Brush("RedBrush") : Theme.Brush("MutedBrush");
    }

    // ===================================================================== düzeltme / geri alma

    private void CorrectClicked(ManualSheetRow row)
    {
        if (_sheet is not { } sh || Rt is not { } rt || !SheetBelongsTo(rt)) return;
        var d = new FormDialog($"Ölçüm düzeltme — {sh.Athlete.Bib} {row.Point.Name}", this, 520, "Düzelt");
        string current = row.GunDegree is { } gd ? $"Gun {RaceDegree.Text(gd)}" : "Gun derecesi yok";
        d.AddNote($"Mevcut değer: {current} (reader saati {TimeFormat.Clock(row.Time)}, {row.SourceText}). Ham reader kaydı SİLİNMEZ ve değişmez; sonuç hesabı düzeltilmiş zamanı kullanır. " +
                  "Düzeltme geri alınınca ham ölçüm yeniden geçerli olur.");
        // Revizyon 75: düzeltme de yarış derecesiyle (mutlak saat seçeneği yok); varsayılan Gun Time.
        var options = new List<(string, object?)> { ("Gun Time derecesi (resmi yarış / grup startından)", ManualInputMode.GunDegree) };
        if (row.Role != PointKind.Start) options.Add(("Mat Time derecesi (sporcunun start matından)", ManualInputMode.MatDegree));
        var mode = d.AddCombo("Derece referansı", options, ManualInputMode.GunDegree);
        // Revizyon 76: ortak Saat / Dakika / Saniye kutuları; mevcut derece (tam saniye) önceden dolu.
        var value = new DegreeBoxes { Margin = new Thickness(0, 4, 0, 8), Tag = "correct:degree" };
        value.Reset(row.GunDegree ?? TimeSpan.Zero);
        d.AddElement(new TextBlock { Text = "Yeni derece (yarış başlangıcından geçen süre)", Foreground = Theme.Brush("MutedBrush"), Margin = new Thickness(0, 6, 0, 0) });
        d.AddElement(value);
        mode.SelectionChanged += (_, _) => value.Reset(((ManualInputMode?)mode.SelectedValue == ManualInputMode.MatDegree ? row.MatDegree : row.GunDegree) ?? TimeSpan.Zero);
        string DegreeInput() => value.TryGetValue(out var v, out string? _) ? RaceDegree.Text(v) : value.RawText;
        var source = d.AddText("Veri kaynağı", _source.Text);
        var reason = d.AddText("İşlem nedeni (zorunlu)", "");
        var approver = d.AddText("Onaylayan yetkili (zorunlu)", _approver.Text);
        var sure = d.AddCheck("Bu düzeltmenin resmi sonucu değiştireceğini onaylıyorum", false);
        bool acceptWarnings = false;
        d.Validate = () =>
        {
            if (sure.IsChecked != true) return "Düzeltme için onay kutusunu işaretleyin.";
            var res = rt.CorrectPass(new ManualCorrectionRequest(sh.Athlete.Bib, new ManualInput(row.Point.Id, (ManualInputMode)mode.SelectedValue!, DegreeInput(), row.Index),
                source.Text, reason.Text, approver.Text, acceptWarnings));
            if (!res.Saved && res.HasWarnings && !res.HasErrors && !acceptWarnings)
            {
                if (!FormDialog.Confirm(d, string.Join("\n", res.Issues.Select(i => i.Message)) + "\n\nUyarıya rağmen düzeltilsin mi?")) return "Vazgeçildi.";
                acceptWarnings = true;
                res = rt.CorrectPass(new ManualCorrectionRequest(sh.Athlete.Bib, new ManualInput(row.Point.Id, (ManualInputMode)mode.SelectedValue!, DegreeInput(), row.Index),
                    source.Text, reason.Text, approver.Text, true));
            }
            if (!res.Saved) return string.Join("\n", res.Issues.Select(i => i.Message).Prepend(res.Message).Distinct());
            Vm.SetStatus(res.Message);
            return null;
        };
        if (d.ShowDialog() == true) LoadBib(sh.Athlete.Bib);
    }

    private void UndoClicked()
    {
        if (_sheet is not { } sh || Rt is not { } rt || !SheetBelongsTo(rt)) return;
        var last = rt.Db.GetManualEntries().Where(m => !m.Cancelled && m.Bib == sh.Athlete.Bib && m.OperationId > 0).Select(m => m.OperationId).DefaultIfEmpty().Max();
        if (last == 0)
        {
            UndoConfirm.Info(this, "Bu sporcuda geri alınabilecek manuel derece işlemi yok.");
            return;
        }
        // Revizyon 80: ortak onay penceresi (etkilenen derece, şu anki / önceki değer); pencere açıkken kayıt değiştiyse yeniden sorulur.
        var res = UndoConfirm.Run(this, rt, () => rt.PreviewPassUndo(last), "Bu sporcuda geri alınabilecek manuel derece işlemi yok.");
        if (!res.Done) return;
        LoadBib(sh.Athlete.Bib);
        ShowMessages([res.Message], false);
        Vm.SetStatus(res.Message);
    }

    /// <summary>Tanılama: Geri Al düğmesi.</summary>
    internal void UndoForDiagnostics() => UndoClicked();

    // ===================================================================== tanılama

    internal ManualSheet? SheetForDiagnostics => _sheet;
    internal int RowCountForDiagnostics => _inputs.Count;
    internal int EditableRowsForDiagnostics => _inputs.Count(i => i.Degree is not null);
    internal string DegreeHeaderForDiagnostics => _table.Children.OfType<TextBlock>().FirstOrDefault(t => Grid.GetRow(t) == 0 && Grid.GetColumn(t) == 1)?.Text ?? "";
    internal int InputBoxCountForDiagnostics(int pointId) => _table.Children.OfType<FrameworkElement>()
        .Count(b => b is TextBox or DegreeBoxes && Grid.GetRow(b) == _inputs.FindIndex(x => x.Row.Point.Id == pointId) + 1);
    internal DegreeBoxes? DegreeBoxesForDiagnostics(int pointId) => _inputs.First(x => x.Row.Point.Id == pointId).Degree;

    /// <summary>Revizyon 76: dereceyi Saat / Dakika / Saniye kutularına yazar ("S:dd:ss"; kesirli saniye atılır — kutularda salise yok).</summary>
    internal void TypeForDiagnostics(int pointId, string? degree)
    {
        var i = _inputs.First(x => x.Row.Point.Id == pointId);
        if (i.Degree is null) throw new InvalidOperationException("Satır düzenlemeye kapalı.");
        if (!RaceDegree.TryParse(degree, out var d)) throw new ArgumentException("Geçersiz tanılama derecesi: " + degree);
        long t = (long)d.TotalSeconds;
        i.Degree.SetParts((t / 3600).ToString(CultureInfo.InvariantCulture), (t / 60 % 60).ToString(CultureInfo.InvariantCulture), (t % 60).ToString(CultureInfo.InvariantCulture));
    }

    internal void SetFormForDiagnostics(string source, string reason, bool acceptWarnings, string approver = "")
    {
        _source.Text = source;
        _reason.Text = reason;
        _acceptWarnings.IsChecked = acceptWarnings;
        _approver.Text = approver;
    }

    internal void SetDegreeModeForDiagnostics(ManualInputMode mode) => _reference.SelectedIndex = mode == ManualInputMode.MatDegree ? 1 : 0;
    internal string MessagesForDiagnostics => _messages.Text;
    internal IReadOnlyList<string> NotesForDiagnostics => [.. _inputs.Select(i => i.Note.Text)];
}
