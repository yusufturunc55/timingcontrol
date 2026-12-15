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
/// Revizyon 34: Manuel Derece Girişi. Göğüs no + Enter → sporcunun bilgileri ve KENDİ parkurundaki tüm ölçüm noktaları satır satır. Hatalı kayıt
/// sonuçlara işlenmez.
/// <para>Revizyon 95 (kullanıcı isteği): Gun Time referansında START, FINISH ve bütün ara noktalar — gerçek reader ölçümleri dahil — DOĞRUDAN
/// düzenlenir (ayrı "Düzelt…" düğmesi yok). Kutular mevcut dereceyle dolu gelir; değişiklikte "Manuel Derece Ekle" ile AYNI ortak hesap
/// (<see cref="ManualDegreePlanner"/>) çalışır: START / FINISH / elle değiştirilen satırlar sabit referans, aradakiler otomatik yeniden hesaplanır
/// (turuncu), değişmeyen chip milisaniyesi korunur. Kaydet = <see cref="EventRuntime.SaveManualDegree"/> (tek işlem, tek Geri Al; ham okuma değişmez,
/// mevcut ölçüm değişiyorsa yetkili onayı). Mat Time referansında önceki davranış: yalnızca eksik / tahmini satıra giriş.</para>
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

    /// <summary>Revizyon 76: düzenlenebilir satırda ortak derece bileşeni (Saat / Dakika / Saniye). Revizyon 95: fark ve vurgu çerçevesi.</summary>
    private sealed record RowInputs(ManualSheetRow Row, DegreeBoxes? Degree, TextBlock Note, TextBlock Diff, Border Frame, TextBlock Label, TextBlock Sub);

    /// <summary>Revizyon 95: son önizleme planı (Gun Time). Otomatik yeniden hesaplanan satırlar bu plandan kutulara yazılır.</summary>
    private DegreePlan? _plan;
    private bool _applyingPlan;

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
        StatusText.Text = "Göğüs numarasını yazıp Enter'a basın. Gun Time referansında bütün dereceler (START, ara noktalar, FINISH) doğrudan düzenlenir.";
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

    private bool GunMode => DegreeMode == ManualInputMode.GunDegree;

    /// <summary>Revizyon 95: satır bu pencerede düzenlenebilir mi (değilse nedeni).</summary>
    private string? RowLock(ManualSheet sh, ManualSheetRow row)
    {
        if (GunMode)
        {
            if (sh.OfficialStart is null) return "Resmi start bilinmiyor: derece mutlak zamana çevrilemez (sahte saat üretilmez).";
            return ManualDegreePlanner.LockReason(sh, row);
        }
        // Mat Time: önceki davranış — yalnızca eksik / tahmini satır (ölçüm değişikliği ve yeniden hesap Gun Time referansıyla).
        if (row.Role == PointKind.Start) return "Mat Time START matından ölçülür; START satırını Gun Time referansıyla düzenleyin.";
        return row.CanEnter ? null : "Mat Time referansında ölçüm değiştirilemez: derece referansını Gun Time yapın.";
    }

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
        foreach (double w in new[] { 210.0, 190, 150, 150, 130, 100 }) _table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        _table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 120 });
        _inputs.Clear();
        _plan = null;
        // Revizyon 75 / 76: operatör yalnızca DERECE girer — ortak Saat / Dakika / Saniye kutuları (milisaniye yok); geçiş saati salt okunur.
        string degreeHead = DegreeMode == ManualInputMode.MatDegree ? "Derece (Mat Time)" : "Derece (Gun Time)";
        AddRow(0, Head("Kontrol noktası"), Head(degreeHead), Head("Mevcut derece"), Head("Geçiş saati (salt okunur)"), Head("Veri durumu"), Head("Fark"), Head("Bilgi / doğrulama"));
        int rowIndex = 1;
        foreach (var row in sh.Rows)
        {
            // Revizyon 95: mantıksal ad (START / FINISH / ara nokta); fiziksel nokta adı yalnızca farklıysa (ortak halı) ek bilgi.
            string kind = row.Role switch { PointKind.Start => "Start", PointKind.Finish => "Finish", _ => "TP" };
            var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var label = new TextBlock { Text = row.Name, FontWeight = FontWeights.SemiBold, FontSize = 13.5 };
            name.Children.Add(label);
            // Revizyon 95: START her zaman 0 m (MetreInput.Display(0) "—" verir).
            string metres = row.Role == PointKind.Start ? "0 m" : row.Metres > 0 ? MetreInput.Display(row.Metres) : "metre yok";
            var sub = new TextBlock { Text = $"{kind} · {metres}" + (row.PhysicalName is { } ph ? $" · nokta {ph}" : ""), FontSize = 10.5, Foreground = Theme.Brush("MutedBrush") };
            name.Children.Add(sub);
            var brush = SourceBrush(row.Source);
            TimeSpan? degree = DegreeMode == ManualInputMode.MatDegree ? row.MatDegree : row.GunDegree;
            string currentText = degree is { } cd ? (row.Source == PassSource.Estimated ? "~" : "") + RaceDegree.Text(cd) : "—";
            var current = Value(currentText, brush);
            var clockCell = Value(row.Time is null ? "—" : (row.Source == PassSource.Estimated ? "~" : "") + TimeFormat.Clock(row.Time), brush); // özgün reader saati biçimi korunur
            string? lockReason = RowLock(sh, row);
            DegreeBoxes? degreeBox = null;
            var frame = new Border { BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 1, 6, 1) };
            FrameworkElement degreeCell;
            if (lockReason is null)
            {
                degreeBox = InputBox(currentText);
                degreeBox.Tag = "manual:degree:" + row.Index.ToString(CultureInfo.InvariantCulture);
                // Gun Time: mevcut derece kutulara gelir (tam saniye; gerçek değerin milisaniyesi değişmedikçe korunur). Eksik satır boş başlar.
                if (GunMode && degree is { } d0 && row.Source != PassSource.Missing) degreeBox.Reset(RaceDegree.WholeSeconds(d0));
                frame.Child = degreeBox;
                degreeCell = frame;
            }
            else
            {
                degreeCell = Value(degree is { } d ? RaceDegree.Text(d) : "—", brush);
                degreeCell.ToolTip = lockReason;
            }
            var status = Value(row.SourceText, brush);
            status.ToolTip = RowTip(row);
            var diff = Value("", Theme.Brush("AccentBrush"));
            var note = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5, Foreground = Theme.Brush("MutedBrush"), Text = lockReason ?? RowNote(row) };
            AddRow(rowIndex++, name, degreeCell, current, clockCell, status, diff, note);
            _inputs.Add(new RowInputs(row, degreeBox, note, diff, frame, label, sub));
        }

        static TextBlock Head(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush("MutedBrush"), Margin = new Thickness(0, 0, 0, 4) };
    }

    private static TextBlock Value(string text, Brush brush) => new()
    {
        Text = text, Foreground = brush, FontFamily = new FontFamily("Consolas"), FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>
    /// Revizyon 95: kullanıcı bir kutuyu değiştirdi → ortak hesapla önizleme (hiçbir şey yazmaz). Değiştirilen satırlar "Manuel", otomatik yeniden
    /// hesaplananlar kutulara yazılır; ikisi de turuncu çerçeveli. Mat Time referansında önizleme yok (önceki davranış).
    /// </summary>
    private void Recompute()
    {
        if (_applyingPlan || _sheet is not { } sh || Rt is not { } rt || !SheetBelongsTo(rt)) return;
        _acceptWarnings.IsChecked = false;
        if (!GunMode)
        {
            foreach (var i in _inputs) Paint(i, i.Degree?.IsEdited == true, false, null);
            return;
        }
        var (start, finish, edits, errors) = CollectDegreeEdits();
        if (errors.Count > 0)
        {
            ShowMessages(errors, true);
            return;
        }
        _plan = rt.PlanManualDegree(sh, start, finish, edits);
        _applyingPlan = true;
        try
        {
            foreach (var i in _inputs)
            {
                var pr = _plan.Rows[i.Row.Index];
                bool edited = i.Degree?.IsEdited == true;
                bool auto = !edited && pr.Changed && pr.Source == DegreeSource.Estimated;
                if (i.Degree is { } box && !edited && sh.OfficialStart is DateTime official)
                {
                    if (auto && pr.Time is DateTime t) box.Reset(RaceDegree.WholeSeconds(t - official));
                    else if (i.Row.GunDegree is { } g && i.Row.Source != PassSource.Missing) box.Reset(RaceDegree.WholeSeconds(g));
                    else box.Clear();
                }
                Paint(i, edited && pr.Changed, auto, pr);
            }
        }
        finally
        {
            _applyingPlan = false;
        }
        foreach (var issue in _plan.Issues.Where(x => x.SlotIndex >= 0))
        {
            if (_inputs.FirstOrDefault(x => x.Row.Index == issue.SlotIndex) is not { } target) continue;
            target.Note.Text = issue.Message;
            target.Note.Foreground = issue.Level == IssueLevel.Error ? Theme.Brush("RedBrush") : Theme.Brush("AmberBrush");
        }
        var lines = _plan.Issues.Select(x => (x.Level == IssueLevel.Error ? "HATA: " : "UYARI: ") + x.Message).ToList();
        int manual = _plan.NewManual.Count(), autoCount = _plan.NewEstimates.Count();
        if (manual + autoCount > 0) lines.Insert(0, $"Önizleme: {manual} değiştirilen, {autoCount} otomatik yeniden hesaplanan derece (turuncu). Kaydedilmedi.");
        ShowMessages(lines, _plan.HasErrors);
        _acceptWarnings.Visibility = _plan.HasWarnings ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Satırın vurgusu: değiştirilen (Manuel) ve otomatik yeniden hesaplanan dereceler turuncu.</summary>
    private void Paint(RowInputs i, bool edited, bool auto, DegreeRow? pr)
    {
        var accent = Theme.Brush("AccentBrush");
        i.Frame.BorderBrush = edited || auto ? accent : Brushes.Transparent;
        i.Label.Foreground = edited || auto ? accent : Theme.Brush("TextBrush");
        i.Diff.Text = pr?.Difference is { } df && (edited || auto) ? (df < TimeSpan.Zero ? "−" : "+") + RaceDegree.Text(df.Duration()) : "";
        if (edited) i.Note.Text = "Manuel — değiştirildi (sabit referans).";
        else if (auto && pr?.Time is DateTime t && _sheet?.OfficialStart is DateTime o)
        {
            i.Note.Text = $"Otomatik yeniden hesaplandı: {RaceDegree.Text(t - o)}" +
                          (ManualDegreePlanner.HasResultTime(i.Row) ? " (ham ölçüm korunur; sonuç bu dereceyi kullanır)" : " (tahmini ara geçiş — sonuca girmez)");
        }
        else i.Note.Text = RowLock(_sheet!, i.Row) ?? RowNote(i.Row);
        i.Note.Foreground = edited || auto ? accent : Theme.Brush("MutedBrush");
    }

    /// <summary>Revizyon 95: Gun Time kutularında değiştirilen satırlar → START / FINISH / ara nokta mutlak zamanları (resmi start + derece).</summary>
    private (DateTime? Start, DateTime? Finish, Dictionary<int, DateTime> Edits, List<string> Errors) CollectDegreeEdits()
    {
        var edits = new Dictionary<int, DateTime>();
        var errors = new List<string>();
        DateTime? start = null, finish = null;
        if (_sheet is not { OfficialStart: DateTime official } sh) return (null, null, edits, errors);
        int startRow = sh.Rows.FirstOrDefault(x => x.Role == PointKind.Start)?.Index ?? -1;
        int finishRow = sh.Rows.LastOrDefault(x => x.Role == PointKind.Finish)?.Index ?? -1;
        foreach (var i in _inputs)
        {
            if (i.Degree is not { IsEdited: true } box) continue;
            if (!box.TryGetValue(out var value, out string? error))
            {
                errors.Add($"{i.Row.Name}: {error}");
                continue;
            }
            var t = official + value;
            if (i.Row.Index == startRow) start = t;
            else if (i.Row.Index == finishRow) finish = t;
            else edits[i.Row.Index] = t;
        }
        return (start, finish, edits, errors);
    }

    private DegreeBoxes InputBox(string hint)
    {
        var box = new DegreeBoxes
        {
            Margin = new Thickness(0, 3, 10, 3),
            ToolTip = $"Yarış derecesi (başlangıçtan geçen süre): Saat / Dakika / Saniye. Günün saati GİRİLMEZ. Yalnızca yazdığınız satırlar kaydedilir. Şu an: {hint}",
        };
        box.UserChanged += (_, _) => Recompute();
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
        PassSource.Real when row.RealTimes.Count > 1 => $"Reader ölçümü ({row.RealTimes.Count} geçiş kaydı) — değiştirilirse ham kayıt korunur, sonuç yeni dereceyi kullanır.",
        PassSource.Real => "Reader ölçümü — değiştirilirse ham kayıt korunur, sonuç yeni dereceyi kullanır (yetkili onayı).",
        PassSource.Estimated => $"Tahmini (~{TimeFormat.Clock(row.Time)}): gerçek ölçüm değil. Doğrulanmış kaynaktan girilirse tahminin yerini alır.",
        PassSource.Manual => $"Manuel: {row.Manual?.Source}{(row.Manual is { Reason.Length: > 0 } m ? " · " + m.Reason : "")}",
        PassSource.Corrected => $"Yetkili düzeltme ({row.Manual?.ApprovedBy}); ham ölçüm {string.Join(", ", row.RealTimes.Select(t => TimeFormat.Clock(t)))} korunuyor.",
        _ => "",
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
                errors.Add($"{i.Row.Name}: {error}");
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
        if (GunMode)
        {
            // Revizyon 95: Gun Time — ortak hesap (Manuel Derece Ekle ile aynı plan ve doğrulama).
            var (start, finish, edits, errs) = CollectDegreeEdits();
            if (errs.Count > 0)
            {
                ShowMessages(errs, true);
                return false;
            }
            if (start is null && finish is null && edits.Count == 0)
            {
                ShowMessages(["Kaydedilecek değer yok: değiştirmek istediğiniz satırın Saat / Dakika / Saniye kutularına yeni dereceyi yazın."], true);
                return false;
            }
            Recompute();
            if (_plan is null) return false;
            if (!_plan.Changes.Any())
            {
                ShowMessages(["Değişiklik yok: yazılan dereceler mevcut derecelerle aynı (tam saniye)."], true);
                return false;
            }
            return !_plan.HasErrors;
        }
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
        ManualSaveResult result;
        if (GunMode)
        {
            // Revizyon 95: değiştirilen + otomatik yeniden hesaplanan bütün dereceler TEK işlemde (tek Geri Al); ham okumalar değişmez.
            var (start, finish, edits, _) = CollectDegreeEdits();
            result = rt.SaveManualDegree(new ManualDegreeRequest(_sheet.Athlete.Bib, start, finish, edits, _source.Text, _reason.Text,
                _acceptWarnings.IsChecked == true, _approver.Text, "Manuel Derece Girişi"));
        }
        else
        {
            var (inputs, _) = CollectInputs();
            result = rt.SaveManualPasses(new ManualSaveRequest(_sheet.Athlete.Bib, inputs, _source.Text, _reason.Text,
                _acceptWarnings.IsChecked == true, _approver.Text));
        }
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

    // ===================================================================== geri alma

    // Revizyon 95: satır başına "Düzelt…" düğmesi kaldırıldı (kullanıcı isteği) — ölçümler kutularda doğrudan değiştirilir; servis
    // (EventRuntime.CorrectPass) korunur.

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

    /// <summary>Revizyon 95: satır başlıkları (mantıksal ad, alt satır: rol · metre · fiziksel nokta).</summary>
    internal IReadOnlyList<(string Name, string Sub)> LabelsForDiagnostics => [.. _inputs.Select(i => (i.Label.Text, i.Sub.Text))];

    /// <summary>Revizyon 95: satırın kutularındaki derece (yoksa null) ve turuncu vurgu.</summary>
    internal (TimeSpan? Value, bool Edited, bool Orange, string Diff) RowStateForDiagnostics(int index)
    {
        var i = _inputs[index];
        TimeSpan? v = i.Degree is { } d && d.TryGetValue(out var t, out _) ? t : null;
        return (v, i.Degree?.IsEdited == true, !ReferenceEquals(i.Frame.BorderBrush, Brushes.Transparent), i.Diff.Text);
    }

    /// <summary>Revizyon 95: satır numarasıyla derece yazar (ortak halıda START ve FINISH aynı noktadır — nokta kimliği yetmez).</summary>
    internal void TypeRowForDiagnostics(int index, TimeSpan degree)
    {
        var i = _inputs[index];
        if (i.Degree is null) throw new InvalidOperationException("Satır düzenlemeye kapalı.");
        long t = (long)degree.TotalSeconds;
        i.Degree.SetParts((t / 3600).ToString(CultureInfo.InvariantCulture), (t / 60 % 60).ToString(CultureInfo.InvariantCulture), (t % 60).ToString(CultureInfo.InvariantCulture));
    }

    internal void SetDegreeModeForDiagnostics(ManualInputMode mode) => _reference.SelectedIndex = mode == ManualInputMode.MatDegree ? 1 : 0;
    internal string MessagesForDiagnostics => _messages.Text;
    internal IReadOnlyList<string> NotesForDiagnostics => [.. _inputs.Select(i => i.Note.Text)];
}
