using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Timing.App;
using Timing.App.Manual;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 34 / 35: Toplu Derece Hesaplama. Mesafe ve kontrol noktası seçildiği anda (ve göğüs no / arıza aralığı / koruma değişince)
/// analiz arka planda KENDİLİĞİNDEN çalışır (yalnızca okur): mesafedeki sporcular, geçişi mevcut / tahmini mevcut / eksik / henüz
/// değerlendirilemeyen; eksikler hesaplanabilir / ödül adayı / hesaplanamayan (nedeniyle). Ödül kuralı tanımsız ya da neden boş olsa da
/// analiz yapılır; bunlar yalnızca "Onayla ve Uygula"yı engeller ve açıkça yazılır. Boş liste her zaman nedeniyle gösterilir.
/// Onaylanmadan hiçbir şey yazılmaz; onayda gerçek okumalar ve ödül koruması yeniden kontrol edilir.
/// </summary>
public sealed class BatchEstimateWindow : OpsWindow
{
    private readonly ComboBox _race = new() { Width = 170 };
    private readonly ComboBox _point = new() { Width = 170 };
    private readonly TextBox _bibFrom = new() { Width = 70, ToolTip = "Boş = mesafedeki tüm sporcular" };
    private readonly TextBox _bibTo = new() { Width = 70, ToolTip = "Boş = mesafedeki tüm sporcular" };
    // Revizyon 75 / 76: arıza aralığı YARIŞ DERECESİ (mesafenin resmi startından geçen süre) — ortak Saat / Dakika / Saniye kutuları; günün saati değil.
    // Her uç isteğe bağlı: onay kutusu işaretli değilse o uçta sınır yok (önceki "boş = sınır yok" davranışı).
    private readonly DegreeBoxes _faultFrom = new() { Tag = "batch:fault-from", IsEnabled = false, ToolTip = "Arıza başlangıcı — resmi starttan geçen süre" };
    private readonly DegreeBoxes _faultTo = new() { Tag = "batch:fault-to", IsEnabled = false, ToolTip = "Arıza bitişi — resmi starttan geçen süre" };
    private readonly CheckBox _faultFromOn = new() { Content = "Arıza başlangıcı", VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 6, 4) };
    private readonly CheckBox _faultToOn = new() { Content = "Arıza bitişi", VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 6, 4) };
    private readonly TextBox _reason = new() { MinWidth = 280 };
    private readonly CheckBox _protection = new() { Content = "Ödül koruması (önerilir)", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 4) };
    private readonly WrapPanel _counters = new() { Margin = new Thickness(0, 4, 0, 6) };
    private readonly TextBlock _blocker = new() { TextWrapping = TextWrapping.Wrap, Foreground = Theme.Brush("AmberBrush"), Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBlock _rulesText = new() { Foreground = Theme.Brush("MutedBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 4) };
    private readonly Border _rulesBanner = new();
    private readonly TextBlock _rulesBannerText = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 760 };
    private readonly StackPanel _progress = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 6), Visibility = Visibility.Collapsed };
    private readonly DataGrid _computable = NewGrid();
    private readonly DataGrid _protected = NewGrid();
    private readonly DataGrid _insufficient = NewGrid();
    private readonly TextBlock _computableEmpty = EmptyText();
    private readonly TextBlock _protectedEmpty = EmptyText();
    private readonly TextBlock _insufficientEmpty = EmptyText();
    private readonly TabControl _tabs = new();
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private Button? _apply;
    private string _protectionOffBy = "";
    private BatchPreview? _preview;
    private int _analysisSeq;
    private Task? _analysis;
    private bool _filling;

    public sealed record ComputableItem(string Bib, string Name, string PrevPoint, string PrevTime, string Estimate, string Gun, string Mat, string NextPoint, string NextTime);
    public sealed record ProtectedItem(string Bib, string Name, string Distance, string Gun, string Mat, string Overall, string GenderRank, string CategoryRank,
        string Missing, string Reason);
    public sealed record InsufficientItem(string Bib, string Name, string Missing, string Reason);

    public BatchEstimateWindow(MainWindow main) : base(main, "Toplu Derece Hesaplama", 1240, 800, TimeSpan.FromSeconds(3))
    {
        MinWidth = 860;
        _race.SelectionChanged += (_, _) => FillPoints();
        _point.SelectionChanged += (_, _) => { if (!_filling) ScheduleAnalysis(); };
        foreach (var box in new[] { _bibFrom, _bibTo }) box.TextChanged += (_, _) => ScheduleAnalysis();
        foreach (var box in new[] { _faultFrom, _faultTo }) box.UserChanged += (_, _) => ScheduleAnalysis();
        foreach (var (on, box) in new[] { (_faultFromOn, _faultFrom), (_faultToOn, _faultTo) })
        {
            on.Checked += (_, _) => { box.IsEnabled = true; ScheduleAnalysis(); };
            on.Unchecked += (_, _) => { box.IsEnabled = false; ScheduleAnalysis(); };
        }
        _reason.TextChanged += (_, _) => UpdateApplyState();
        _protection.Click += (_, _) => Run(ProtectionToggled);
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            StartAnalysis();
        };

        var bar = new StackPanel();
        var row1 = new WrapPanel();
        row1.Children.Add(Label("Mesafe"));
        row1.Children.Add(_race);
        row1.Children.Add(Label("Kontrol noktası"));
        row1.Children.Add(_point);
        row1.Children.Add(Label("Göğüs no aralığı (boş = tümü)"));
        row1.Children.Add(_bibFrom);
        row1.Children.Add(Label("–"));
        row1.Children.Add(_bibTo);
        row1.Children.Add(Label("Arıza aralığı — yarış derecesi, resmi starttan (isteğe bağlı)"));
        row1.Children.Add(_faultFromOn);
        row1.Children.Add(_faultFrom);
        row1.Children.Add(_faultToOn);
        row1.Children.Add(_faultTo);
        row1.Children.Add(ToolbarButton("", "Yeniden analiz et", StartAnalysis));
        var row2 = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        row2.Children.Add(Label("Hesaplama nedeni (uygulamada zorunlu)"));
        row2.Children.Add(_reason);
        row2.Children.Add(_protection);
        row2.Children.Add(_rulesText);
        row2.Children.Add(ToolbarButton("", "Ödül Kuralları…", ShowAwardRules));
        var row3 = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        _apply = ToolbarButton("", "Onayla ve Uygula", ApplyClicked, primary: true);
        _apply.IsEnabled = false;
        row3.Children.Add(_apply);
        row3.Children.Add(ToolbarButton("", "Son toplu işlemi geri al", UndoClicked));
        bar.Children.Add(row1);
        bar.Children.Add(row2);
        bar.Children.Add(row3);

        // Ödül kuralı tanımsız uyarısı (Ödül Kuralları penceresine yönlendirir).
        var bannerRow = new DockPanel();
        var bannerButton = ToolbarButton("", "Ödül Kurallarını tanımla…", ShowAwardRules, primary: true);
        DockPanel.SetDock(bannerButton, Dock.Right);
        bannerRow.Children.Add(bannerButton);
        _rulesBannerText.Foreground = Theme.Brush("AmberBrush");
        bannerRow.Children.Add(_rulesBannerText);
        _rulesBanner.Child = bannerRow;
        _rulesBanner.BorderBrush = Theme.Brush("AmberBrush");
        _rulesBanner.BorderThickness = new Thickness(1);
        _rulesBanner.CornerRadius = new CornerRadius(4);
        _rulesBanner.Padding = new Thickness(10, 6, 10, 6);
        _rulesBanner.Margin = new Thickness(0, 0, 0, 6);
        _rulesBanner.Visibility = Visibility.Collapsed;

        _progress.Children.Add(new ProgressBar { IsIndeterminate = true, Width = 160, Height = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        _progress.Children.Add(new TextBlock { Text = "Analiz ediliyor… (yalnızca okuma; hiçbir şey kaydedilmez)", Foreground = Theme.Brush("MutedBrush") });

        _computable.Columns.Add(TextColumn("Göğüs No", nameof(ComputableItem.Bib), 75, true));
        _computable.Columns.Add(TextColumn("Ad Soyad", nameof(ComputableItem.Name), 190));
        _computable.Columns.Add(TextColumn("Önceki nokta", nameof(ComputableItem.PrevPoint), 95));
        _computable.Columns.Add(TextColumn("Önceki gerçek geçiş", nameof(ComputableItem.PrevTime), 135, true));
        _computable.Columns.Add(TextColumn("Tahmini geçiş", nameof(ComputableItem.Estimate), 115, true));
        _computable.Columns.Add(TextColumn("Tahmini Gun", nameof(ComputableItem.Gun), 100, true));
        _computable.Columns.Add(TextColumn("Tahmini Mat", nameof(ComputableItem.Mat), 100, true));
        _computable.Columns.Add(TextColumn("Sonraki nokta", nameof(ComputableItem.NextPoint), 95));
        _computable.Columns.Add(TextColumn("Sonraki gerçek geçiş", nameof(ComputableItem.NextTime), double.NaN, true));
        _protected.Columns.Add(TextColumn("Göğüs No", nameof(ProtectedItem.Bib), 75, true));
        _protected.Columns.Add(TextColumn("Ad Soyad", nameof(ProtectedItem.Name), 180));
        _protected.Columns.Add(TextColumn("Mesafe", nameof(ProtectedItem.Distance), 70));
        _protected.Columns.Add(TextColumn("Gun Time", nameof(ProtectedItem.Gun), 95, true));
        _protected.Columns.Add(TextColumn("Mat Time", nameof(ProtectedItem.Mat), 95, true));
        _protected.Columns.Add(TextColumn("Genel", nameof(ProtectedItem.Overall), 55, true));
        _protected.Columns.Add(TextColumn("Cinsiyet", nameof(ProtectedItem.GenderRank), 65, true));
        _protected.Columns.Add(TextColumn("Kategori", nameof(ProtectedItem.CategoryRank), 65, true));
        _protected.Columns.Add(TextColumn("Eksik kontrol noktaları", nameof(ProtectedItem.Missing), 150));
        _protected.Columns.Add(TextColumn("Koruma nedeni", nameof(ProtectedItem.Reason), double.NaN));
        _protected.MouseDoubleClick += (_, _) => Run(ReviewSelected);
        _insufficient.Columns.Add(TextColumn("Göğüs No", nameof(InsufficientItem.Bib), 80, true));
        _insufficient.Columns.Add(TextColumn("Ad Soyad", nameof(InsufficientItem.Name), 200));
        _insufficient.Columns.Add(TextColumn("Eksik kontrol noktaları", nameof(InsufficientItem.Missing), 160));
        _insufficient.Columns.Add(TextColumn("Neden (derece üretilmedi)", nameof(InsufficientItem.Reason), double.NaN));
        foreach (var g in new[] { _computable, _protected, _insufficient }) GridLook.Apply(g);

        var protectedPanel = new DockPanel();
        var review = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        review.Children.Add(ToolbarButton("", "Seçili sporcuyu Manuel Derece Girişi'nde incele", ReviewSelected));
        review.Children.Add(new TextBlock
        {
            Text = "Bu sporcular yalnızca toplu tahminden hariç tutuldu: DNS / DNF / DSQ yapılmadı, sıralamadan çıkarılmadı. Kamera, yedek reader ya da diğer doğrulanabilir kaynaktan tek tek girin.",
            TextWrapping = TextWrapping.Wrap, Foreground = Theme.Brush("MutedBrush"), VerticalAlignment = VerticalAlignment.Center, MaxWidth = 640,
        });
        DockPanel.SetDock(review, Dock.Top);
        protectedPanel.Children.Add(review);
        protectedPanel.Children.Add(WithEmpty(_protected, _protectedEmpty));
        _tabs.Items.Add(new TabItem { Header = "Hesaplanacak", Content = WithEmpty(_computable, _computableEmpty) });
        _tabs.Items.Add(new TabItem { Header = "Ödül adayları — manuel inceleme", Content = protectedPanel });
        _tabs.Items.Add(new TabItem { Header = "Hesaplanamayan", Content = WithEmpty(_insufficient, _insufficientEmpty) });

        var body = new DockPanel();
        foreach (var top in new FrameworkElement[] { _rulesBanner, _progress, _counters, _blocker })
        {
            DockPanel.SetDock(top, Dock.Top);
            body.Children.Add(top);
        }
        body.Children.Add(_tabs);
        SetLayout("", bar, body);
        StatusText.Text = "Analiz yalnızca okur ve hiçbir şey kaydetmez. Tahminler gerçek ölçüm değildir; Gun / Mat Time, sıralama ve sayaçlara girmez.";
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text, Margin = new Thickness(0, 0, 6, 4), VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Brush("MutedBrush"),
    };

    private static TextBlock EmptyText() => new()
    {
        TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center, MaxWidth = 640, FontSize = 14, Foreground = Theme.Brush("MutedBrush"), Visibility = Visibility.Collapsed,
    };

    private static Grid WithEmpty(DataGrid grid, TextBlock empty)
    {
        var g = new Grid();
        g.Children.Add(grid);
        g.Children.Add(empty);
        return g;
    }

    protected override void OnBind(EventRuntime rt)
    {
        // Revizyon 49: yarışa ait durum (yetkili onayı, neden, önizleme) yeni yarışa TAŞINMAZ — ödül koruması yeniden açık başlar.
        ++_analysisSeq;
        _protectionOffBy = "";
        _protection.IsChecked = true;
        _reason.Text = "";
        _preview = null;
        _race.Items.Clear();
        foreach (var r in rt.Engine.Races) _race.Items.Add(new ComboBoxItem { Content = r.Name, Tag = r.Id });
        if (_race.Items.Count > 0) _race.SelectedIndex = 0;
        ShowRules();
    }

    protected override void OnTick()
    {
    }

    private int RaceId => _race.SelectedItem is ComboBoxItem { Tag: int id } ? id : 0;
    private int PointId => _point.SelectedItem is ComboBoxItem { Tag: int id } ? id : 0;

    private void FillPoints()
    {
        _filling = true;
        try
        {
            _point.Items.Clear();
            if (Rt is { } rt && RaceId != 0)
            {
                // Yalnızca bu mesafenin parkurundaki ara kontrol noktaları (başka mesafenin Finish'i burada TP olabilir; Start / Finish yok).
                foreach (var s in rt.Engine.GetCourseSlots(RaceId).Where(s => s.Role == PointKind.Checkpoint))
                {
                    _point.Items.Add(new ComboBoxItem { Content = s.Point.Name, Tag = s.Point.Id });
                }
                if (_point.Items.Count > 0) _point.SelectedIndex = 0;
            }
        }
        finally
        {
            _filling = false;
        }
        ShowRules();
        ScheduleAnalysis();
    }

    private void ShowRules()
    {
        if (Rt is not { } rt || RaceId == 0)
        {
            _rulesText.Text = "";
            _rulesBanner.Visibility = Visibility.Collapsed;
            return;
        }
        var r = rt.GetAwardRules(RaceId);
        _rulesText.Text = r is null
            ? "Ödül kuralları TANIMLANMAMIŞ"
            : $"Ödül: genel {r.Overall}, erkek {r.Male}, kadın {r.Female}, yaş kat. {r.AgeCategory}, grup {r.Group}, yedek {r.Reserve}";
        _rulesText.Foreground = r is null ? Theme.Brush("AmberBrush") : Theme.Brush("MutedBrush");
        string race = (_race.SelectedItem as ComboBoxItem)?.Content as string ?? "";
        _rulesBannerText.Text = $"{race} için ödül kuralları tanımlanmamış. Eksik geçiş analizi yapılır ve aşağıda gösterilir; ancak ödül alabilecek sporcular " +
                                "belirlenemediği için tahminler KAYDEDİLEMEZ. Ödül kurallarını tanımlayın (ödül verilmeyen klasman için 0).";
        _rulesBanner.Visibility = r is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ProtectionToggled()
    {
        if (_protection.IsChecked == true)
        {
            _protectionOffBy = "";
            ScheduleAnalysis();
            return;
        }
        var d = new FormDialog("Ödül korumasını kapat", this, 480, "Kapat");
        d.AddNote("Ödül koruması kapatılırsa ödül alabilecek sporcular da otomatik tahminle değerlendirilir. Bu işlem yetkili onayı gerektirir ve işlem kaydına yazılır. " +
                  "Ödül kuralları tanımlanmamışsa koruma kapatılsa bile tahmin kaydedilmez.");
        var who = d.AddText("Onaylayan yetkili", "");
        d.Validate = () => who.Text.Trim().Length == 0 ? "Onaylayan yetkilinin adı zorunludur." : null;
        if (d.ShowDialog() == true) _protectionOffBy = who.Text.Trim();
        else _protection.IsChecked = true;
        ScheduleAnalysis();
    }

    /// <summary>Revizyon 75 / 76: arıza aralığı derecesi → mutlak zaman (resmi start + derece). Resmi start yoksa hata — saat uydurulmaz.</summary>
    private static bool TryTime(CheckBox on, DegreeBoxes box, DateTime? gun, out DateTime? value, out string error)
    {
        value = null;
        error = "";
        if (on.IsChecked != true) return true;
        if (!box.TryGetValue(out var degree, out string? boxError))
        {
            error = "Arıza aralığı: " + boxError;
            return false;
        }
        if (gun is not DateTime g)
        {
            error = "Mesafenin resmi startı bilinmiyor: arıza aralığı (yarış derecesi) mutlak zamana çevrilemez.";
            return false;
        }
        value = g + degree;
        return true;
    }

    /// <summary>Ekrandaki seçimlerden istek; geçersizse null ve hata.</summary>
    public BatchRequest? BuildRequest(out string error)
    {
        error = "";
        if (Rt is not { } rt) return null;
        if (RaceId == 0)
        {
            error = "Mesafe seçin.";
            return null;
        }
        if (PointId == 0)
        {
            error = "Seçili mesafenin parkurunda ara kontrol noktası yok: toplu derece hesaplama yalnızca ara kontrol noktalarında yapılır (Start / Finish tahmin edilmez).";
            return null;
        }
        var race = rt.Engine.Races.First(r => r.Id == RaceId);
        if (!TryTime(_faultFromOn, _faultFrom, race.GunTime, out var from, out error) || !TryTime(_faultToOn, _faultTo, race.GunTime, out var to, out error)) return null;
        return new BatchRequest(RaceId, PointId, _bibFrom.Text, _bibTo.Text, from, to, _reason.Text, _protection.IsChecked == true, _protectionOffBy);
    }

    private void ScheduleAnalysis()
    {
        _debounce.Stop();
        _debounce.Start();
    }

    /// <summary>Arka planda analiz başlatır (seçim değişince kendiliğinden). Eski bir analizin sonucu yenisinin üzerine yazılmaz.</summary>
    private void StartAnalysis()
    {
        _debounce.Stop();
        if (Rt is not { } rt) return;
        ShowRules();
        var req = BuildRequest(out string error);
        int seq = ++_analysisSeq;
        if (req is null)
        {
            ShowEmpty(error);
            return;
        }
        _progress.Visibility = Visibility.Visible;
        if (_apply is not null) _apply.IsEnabled = false;
        _analysis = Task.Run(() => rt.Batch.Analyze(req)).ContinueWith(t => Dispatcher.Invoke(() =>
        {
            if (seq != _analysisSeq || !ReferenceEquals(rt, Rt)) return;   // daha yeni bir seçim var ya da yarış değişti
            _progress.Visibility = Visibility.Collapsed;
            if (t.IsFaulted)
            {
                rt.LogError("Toplu derece analizi başarısız", t.Exception!.GetBaseException());
                ShowEmpty("Analiz sırasında teknik hata oluştu: " + t.Exception!.GetBaseException().Message + " (ayrıntı günlükte).");
                return;
            }
            _preview = t.Result;
            Show(_preview);
        }));
    }

    /// <summary>Analizi hemen ve eşzamanlı çalıştırır (tanılama / uygulama sonrası yenileme).</summary>
    public BatchPreview? RunPreview()
    {
        if (Rt is not { } rt) return null;
        _debounce.Stop();
        ++_analysisSeq;
        _progress.Visibility = Visibility.Collapsed;
        ShowRules();
        var req = BuildRequest(out string error);
        if (req is null)
        {
            ShowEmpty(error);
            return null;
        }
        _preview = rt.Batch.Analyze(req);
        Show(_preview);
        return _preview;
    }

    private void ShowEmpty(string reason)
    {
        _preview = null;
        _counters.Children.Clear();
        _blocker.Text = reason;
        _computable.ItemsSource = null;
        _protected.ItemsSource = null;
        _insufficient.ItemsSource = null;
        foreach (var e in new[] { _computableEmpty, _protectedEmpty, _insufficientEmpty })
        {
            e.Text = reason;
            e.Visibility = reason.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        UpdateApplyState();
        StatusText.Text = reason;
    }

    private void Show(BatchPreview p)
    {
        _counters.Children.Clear();
        if (p.AnalysisError is null)
        {
            Counter("Mesafedeki sporcu", p.Total, Theme.Brush("TextBrush"));
            Counter("Geçişi mevcut", p.Passed, Theme.Brush("TextBrush"), p.PassedManual > 0 ? $"{p.PassedManual:N0} manuel / düzeltilmiş dahil" : null);
            if (p.AlreadyEstimated > 0) Counter("Tahmini geçişi mevcut", p.AlreadyEstimated, Theme.Brush("AccentBrush"));
            Counter("Geçişi eksik", p.MissingTotal, Theme.Brush("TextBrush"));
            Counter("Hesaplanabilir", p.Computable, Theme.Brush("GreenBrush"));
            Counter("Ödül koruması nedeniyle hariç", p.Protected, Theme.Brush("AccentBrush"), p.RulesMissing ? "kurallar tanımsız: belirlenemedi" : null);
            Counter("Hesaplanamayan", p.Insufficient, Theme.Brush("RedBrush"));
            Counter("Henüz değerlendirilemeyen", p.Pending, Theme.Brush("MutedBrush"), "noktaya ve sonrasına geçişi yok");
        }
        var engine = Rt!.Engine;
        string Clock(CourseSlot? s) => s is { Real: { } t } ? TimeFormat.Clock(t) : "—";
        _computable.ItemsSource = p.Rows.Where(r => r.State == BatchRowState.Computable).Select(r =>
        {
            var gun = engine.GetOfficialStart(r.Athlete.Id);
            var chip = engine.GetChipStart(r.Athlete.Id);
            return new ComputableItem(r.Athlete.Bib, r.Athlete.DisplayName, r.Prev?.Name ?? "—", Clock(r.Prev), "~" + TimeFormat.Clock(r.Estimate),
                gun is DateTime g ? "~" + TimeFormat.Duration(r.Estimate - g) : "—", chip is DateTime c ? "~" + TimeFormat.Duration(r.Estimate - c) : "—",
                r.Next?.Name ?? "—", Clock(r.Next));
        }).ToList();
        _protected.ItemsSource = p.Rows.Where(r => r.State == BatchRowState.AwardProtected).Select(r => new ProtectedItem(r.Athlete.Bib, r.Athlete.DisplayName,
            p.RaceName, TimeFormat.Duration(r.Result.GunTime), TimeFormat.Duration(r.Result.MatTime), Rank(r.Result.OverallRank), Rank(r.GenderRank),
            Rank(r.Result.CategoryRank), string.Join(", ", r.MissingPoints), r.Note)).ToList();
        _insufficient.ItemsSource = p.Rows.Where(r => r.State == BatchRowState.Insufficient).Select(r => new InsufficientItem(r.Athlete.Bib, r.Athlete.DisplayName,
            string.Join(", ", r.MissingPoints), r.Note)).ToList();
        ((TabItem)_tabs.Items[0]).Header = $"Hesaplanacak ({p.Computable:N0})";
        ((TabItem)_tabs.Items[1]).Header = $"Ödül adayları — manuel inceleme ({p.Protected:N0})";
        ((TabItem)_tabs.Items[2]).Header = $"Hesaplanamayan ({p.Insufficient:N0})";

        SetEmpty(_computableEmpty, p.Computable == 0 ? p.EmptyReason ?? "Hesaplanabilir eksik geçiş yok." : null);
        SetEmpty(_protectedEmpty, p.AnalysisError ?? (p.Protected > 0 ? null
            : p.RulesMissing ? "Ödül kuralları henüz tanımlanmamış: ödül alabilecek sporcular belirlenemedi. \"Ödül Kurallarını tanımla…\" ile tanımlayın."
            : !p.Request.AwardProtection ? "Ödül koruması yetkili onayıyla kapatıldı."
            : p.MissingTotal == 0 ? "Eksik geçişi olan sporcu yok." : "Eksik geçişi olan sporcular arasında ödül adayı yok."));
        SetEmpty(_insufficientEmpty, p.AnalysisError ?? (p.Insufficient > 0 ? null : p.MissingTotal == 0 ? "Eksik geçişi olan sporcu yok." : "Hesaplanamayan eksik geçiş yok."));
        UpdateApplyState();
        StatusText.Text = p.Summary;

        void Counter(string label, int value, Brush brush, string? hint = null)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 24, 0) };
            sp.Children.Add(new TextBlock { Text = value.ToString("N0", CultureInfo.CurrentCulture), FontSize = 22, FontWeight = FontWeights.Bold, Foreground = brush });
            sp.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = Theme.Brush("MutedBrush") });
            if (hint is not null) sp.Children.Add(new TextBlock { Text = hint, FontSize = 10, Foreground = Theme.Brush("MutedBrush") });
            _counters.Children.Add(sp);
        }
        static string Rank(int? r) => r?.ToString(CultureInfo.InvariantCulture) ?? "";
        static void SetEmpty(TextBlock t, string? text)
        {
            t.Text = text ?? "";
            t.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>"Onayla ve Uygula" yalnızca analiz başarılı, uygulama engeli yok, hesaplanabilir kayıt var ve neden yazılmışsa açık; değilse nedeni yazılır.</summary>
    private void UpdateApplyState()
    {
        var p = _preview;
        string? why = p is null ? (_blocker.Text.Length > 0 ? _blocker.Text : "Analiz bekleniyor.")
            : p.AnalysisError ?? p.ApplyBlocker
              ?? (p.Computable == 0 ? (p.EmptyReason ?? "Hesaplanabilir eksik geçiş yok.")
              : _reason.Text.Trim().Length == 0 ? $"{p.Computable:N0} tahmin uygulanmaya hazır. Uygulamak için hesaplama nedenini yazın." : null);
        if (_apply is not null) _apply.IsEnabled = p is not null && why is null;
        _blocker.Text = why ?? $"{p!.Computable:N0} tahmini geçiş uygulanmaya hazır (önizleme; henüz kaydedilmedi).";
        _blocker.Foreground = why is null ? Theme.Brush("GreenBrush") : Theme.Brush("AmberBrush");
    }

    private void ApplyClicked()
    {
        if (_preview is not { } shown) return;
        if (!FormDialog.Confirm(this, $"{shown.Summary}\n\nOnaylanınca güncel gerçek okumalar ve ödül adayları yeniden kontrol edilir; hesaplanabilir sporculara tahmini geçiş " +
                                      "eklenir (turuncu \"~\"). Tahminler gerçek ölçüm değildir, resmi süreleri değiştirmez ve tek işlem olarak geri alınabilir. Uygulansın mı?")) return;
        var result = Apply(shown);
        if (result is not null) FormDialog.Info(this, "Toplu Derece Hesaplama", result.Message);
    }

    /// <summary>Uygular (tanılama da kullanır): ekrandaki güncel neden ile, güncel duruma göre (onay anında yeniden analiz).</summary>
    public BatchApplyResult? Apply(BatchPreview shown)
    {
        if (Rt is not { } rt) return null;
        if (!ReferenceEquals(shown, _preview)) return null; // Revizyon 49: önizleme bu yarışın güncel önizlemesi değil (yarış değişti)
        var req = BuildRequest(out _) ?? shown.Request;
        var result = rt.Batch.Apply(req, shown);
        Vm.SetStatus(result.Message);
        RunPreview();
        StatusText.Text = result.Message;
        return result;
    }

    private void UndoClicked()
    {
        if (Rt is not { } rt) return;
        var op = rt.Db.GetAssistantOperations().LastOrDefault(o => !o.Undone && o.Kind == "estimate");
        if (op is null)
        {
            UndoConfirm.Info(this, "Geri alınacak toplu derece işlemi yok.");
            return;
        }
        // Revizyon 80: ortak onay penceresi (etkilenen sporcu / tahmin sayısı, şu anki / önceki değer).
        var res = UndoConfirm.Run(this, rt, () => rt.PreviewPassUndo(op.Id), "Geri alınacak toplu derece işlemi yok.");
        if (!res.Done) return;
        Vm.SetStatus(res.Message);
        RunPreview();
        StatusText.Text = res.Message;
    }

    /// <summary>Tanılama: Geri Al düğmesi.</summary>
    internal void UndoForDiagnostics() => UndoClicked();

    private void ReviewSelected()
    {
        if (_protected.SelectedItem is not ProtectedItem item)
        {
            FormDialog.Info(this, "Manuel inceleme", "Ödül adayları listesinden bir sporcu seçin.");
            return;
        }
        OpsWindows.ShowManualEntry(Main, item.Bib);
    }

    private void ShowAwardRules()
    {
        if (Rt is not { } rt) return;
        AwardRulesDialog.Show(this, rt);
        ShowRules();
        StartAnalysis();
    }

    // ===================================================================== tanılama

    internal void SelectForDiagnostics(int raceId, int pointId)
    {
        _race.SelectedItem = _race.Items.Cast<ComboBoxItem>().First(i => (int)i.Tag == raceId);
        _point.SelectedItem = _point.Items.Cast<ComboBoxItem>().First(i => (int)i.Tag == pointId);
    }

    internal void SetFormForDiagnostics(string reason, string bibFrom = "", string bibTo = "", string faultFrom = "", string faultTo = "")
    {
        _reason.Text = reason;
        _bibFrom.Text = bibFrom;
        _bibTo.Text = bibTo;
        SetFault(_faultFromOn, _faultFrom, faultFrom);
        SetFault(_faultToOn, _faultTo, faultTo);
    }

    /// <summary>Tanılama: "" = uç kapalı; aksi halde "S:dd:ss" kutulara (kesirli saniye atılır).</summary>
    private static void SetFault(CheckBox on, DegreeBoxes box, string degree)
    {
        on.IsChecked = degree.Length > 0;
        if (degree.Length == 0) return;
        if (!RaceDegree.TryParse(degree, out var d)) throw new ArgumentException("Geçersiz tanılama derecesi: " + degree);
        long t = (long)d.TotalSeconds;
        box.SetParts((t / 3600).ToString(System.Globalization.CultureInfo.InvariantCulture), (t / 60 % 60).ToString(System.Globalization.CultureInfo.InvariantCulture),
            (t % 60).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Kendiliğinden başlayan analizin bitmesini bekler (gecikme + arka plan işi); son analizi döndürür.</summary>
    internal async Task<BatchPreview?> WaitAnalysisForDiagnostics(int timeoutMs = 30000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        await Task.Delay(50);
        while (DateTime.UtcNow < until && (_debounce.IsEnabled || _progress.Visibility == Visibility.Visible)) await Task.Delay(50);
        return _preview;
    }

    internal BatchPreview? CurrentForDiagnostics => _preview;
    internal (bool Checked, string OffBy, string Reason) ProtectionForDiagnostics => (_protection.IsChecked == true, _protectionOffBy, _reason.Text);
    internal void SetProtectionOffForDiagnostics(string who) { _protection.IsChecked = false; _protectionOffBy = who; }
    /// <summary>"Yeniden analiz et" düğmesinin yaptığı (ör. ödül kuralları pencere dışından değiştiğinde).</summary>
    internal void ReanalyzeForDiagnostics() => StartAnalysis();
    internal int SelectedPointForDiagnostics => _point.SelectedItem is ComboBoxItem i ? (int)i.Tag : 0;
    internal void SelectPointForDiagnostics(int pointId) => _point.SelectedItem = _point.Items.Cast<ComboBoxItem>().First(i => (int)i.Tag == pointId);
    internal IReadOnlyList<string> PointNamesForDiagnostics => [.. _point.Items.Cast<ComboBoxItem>().Select(i => (string)i.Content)];
    internal bool ApplyEnabledForDiagnostics => _apply?.IsEnabled == true;
    internal bool RulesBannerVisibleForDiagnostics => _rulesBanner.Visibility == Visibility.Visible;
    internal int ProtectedRowsForDiagnostics => (_protected.ItemsSource as System.Collections.ICollection)?.Count ?? 0;
    internal int ComputableRowsForDiagnostics => (_computable.ItemsSource as System.Collections.ICollection)?.Count ?? 0;
    internal int InsufficientRowsForDiagnostics => (_insufficient.ItemsSource as System.Collections.ICollection)?.Count ?? 0;
    internal string ComputableEmptyForDiagnostics => _computableEmpty.Visibility == Visibility.Visible ? _computableEmpty.Text : "";
    internal IReadOnlyList<ComputableItem> ComputableItemsForDiagnostics => (_computable.ItemsSource as IReadOnlyList<ComputableItem>) ?? [];
    internal int CounterCountForDiagnostics => _counters.Children.Count;
    internal string BlockerForDiagnostics => _blocker.Text;
}

/// <summary>Revizyon 34: mesafe başına ödül kuralları (ödül verilen sporcu sayıları; sabit değer yok, kullanıcı girer).</summary>
public static class AwardRulesDialog
{
    public static bool Show(Window owner, EventRuntime rt)
    {
        var d = new FormDialog("Ödül Kuralları", owner, 760, "Kaydet");
        d.AddNote("Her mesafe için ödül verilen sporcu sayısını girin (0 = bu klasmanda ödül yok). \"Yedek\": sıralama kesin değilken her klasmanda ödül sırasının " +
                  "ardından ayrıca korunacak sıra sayısı. Boş bırakılan mesafenin kuralı TANIMSIZ kalır: o mesafede eksik geçiş analizi yapılır ama tahmin kaydedilmez.");
        var boxes = new List<(Race Race, TextBox[] Values)>();
        foreach (var race in rt.Engine.Races)
        {
            var current = rt.GetAwardRules(race.Id);
            string V(Func<AwardRules, int> f) => current is null ? "" : f(current).ToString(CultureInfo.InvariantCulture);
            var values = new[]
            {
                new TextBox { Text = V(r => r.Overall), Width = 60 }, new TextBox { Text = V(r => r.Male), Width = 60 }, new TextBox { Text = V(r => r.Female), Width = 60 },
                new TextBox { Text = V(r => r.AgeCategory), Width = 60 }, new TextBox { Text = V(r => r.Group), Width = 60 }, new TextBox { Text = V(r => r.Reserve), Width = 60 },
            };
            d.AddRow(($"{race.Name} — Genel", values[0]), ("Erkek", values[1]), ("Kadın", values[2]), ("Yaş kat.", values[3]), ("Yarış grubu", values[4]), ("Yedek", values[5]));
            boxes.Add((race, values));
        }
        d.Validate = () =>
        {
            var save = new List<AwardRules>();
            var remove = new List<int>();
            foreach (var (race, values) in boxes)
            {
                if (values.All(v => v.Text.Trim().Length == 0))
                {
                    remove.Add(race.Id);   // boşaltılan satır: kural tanımsız olur
                    continue;
                }
                var n = new int[values.Length];
                for (int i = 0; i < values.Length; i++)
                {
                    string t = values[i].Text.Trim();
                    if (t.Length == 0) t = "0";
                    if (!int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out n[i])) return $"{race.Name}: sayılar 0 ya da pozitif tam sayı olmalı.";
                }
                save.Add(new AwardRules(race.Id, n[0], n[1], n[2], n[3], n[4], n[5]));
            }
            foreach (var r in save) rt.SaveAwardRules(r);
            foreach (int id in remove) rt.RemoveAwardRules(id);
            return null;
        };
        return d.ShowDialog() == true;
    }
}
