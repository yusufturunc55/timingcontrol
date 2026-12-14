using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 41 — ADIM ADIM YARIŞ KURULUM SİHİRBAZI. Solda adım listesi (durumlarıyla), sağda adımın içeriği, altta Geri / İleri /
/// Geri / İleri / Kurulumu Tamamla (Revizyon 43-C: zorunlu adım tamamlanmadan ileri geçilmez; kayıt arka planda). Sihirbaz AYRI bir yapılandırma tutmaz: her adım mevcut servisleri ve pencereleri kullanır
/// (Tag List veri kontrolü, StartList içe aktarma, Mesafe Düzenle, reader düzenleme, Start Geçiş Penceresi, ödül kuralları) ve her işlem anında
/// yarışın YBT.db dosyasına yazılır. Adım durumları her seferinde yarışın gerçek verisinden hesaplanır (<see cref="EventRuntime.GetSetupSummary"/>).
/// Kurulumu tamamlamak resmi start VERMEZ, saati başlatmaz, reader'a bağlanmaz.
/// </summary>
public sealed class SetupWizardWindow : ToolWindow
{
    private readonly MainWindow _main;
    private readonly EventRuntime _rt;
    private readonly ListBox _stepList = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly TextBlock _title = new() { FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2) };
    private readonly TextBlock _desc = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 10) };
    private readonly ContentControl _page = new();
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Button _back, _next, _complete;

    /// <summary>Revizyon 43-C: İleri pasifken nedeni (kırmızı, düğmelerin yanında).</summary>
    private readonly TextBlock _gate = new() { FontSize = 12 };
    private readonly Dictionary<string, SetupCheck> _computerChecks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SetupCheck> _readerChecks = new(StringComparer.OrdinalIgnoreCase);
    private SetupSummary? _summary;
    private bool _filling;

    /// <summary>Kullanıcının bulunduğu adım.</summary>
    public SetupStep Step { get; private set; }

    /// <summary>Kurulum bu pencereden tamamlandı.</summary>
    public bool Completed { get; private set; }

    private MainViewModel Vm => (MainViewModel)_main.DataContext;

    /// <summary>Revizyon 43: sihirbazın bağlı olduğu yarış. Açık yarış değişince pencere yeniden kullanılmaz.</summary>
    internal EventRuntime Runtime => _rt;

    private bool _closingForRaceChange;

    /// <summary>Revizyon 43: yarış kapanırken / değişirken çağrılır. Kaldığı adım kaydedilir (yarış henüz açık), pencere kapanır.</summary>
    internal void CloseForRaceChange()
    {
        _closingForRaceChange = true;
        Close();
    }

    /// <summary>Tanılama: pencere yarış değişikliği yüzünden kapandı.</summary>
    internal bool ClosedForRaceChange => _closingForRaceChange;

    public SetupWizardWindow(MainWindow main, EventRuntime rt, SetupStep? start = null)
        : base(main, "Yarış Kurulum Sihirbazı — " + rt.Name, 1100, 740)
    {
        _main = main;
        _rt = rt;
        ShowInTaskbar = true;   // bağımsız pencere: ana pencerenin arkasında kaybolmasın
        _desc.Foreground = Theme.Brush("MutedBrush");

        _back = Btn("◀ Geri", () => Go((SetupStep)Math.Max(0, (int)Step - 1)));
        _next = Btn("İleri ▶", () => Go((SetupStep)Math.Min((int)SetupStep.Summary, (int)Step + 1)), primary: true);
        // Revizyon 43-C: "Kaydet ve Çık" yok. Her işlem yarışa hemen kaydedilir; pencere kapanırsa (ya da program beklenmedik kapanırsa)
        // kurulum kaldığı adımdan devam eder (SaveProgress her adım değişiminde ve kapanışta).
        _complete = Btn("Kurulumu Tamamla ve Yarışı Aç", Complete);
        _complete.Style = (Style)Application.Current.Resources["PrimaryButton"];

        var left = new DockPanel { Margin = new Thickness(0, 0, 14, 0), Width = 250 };
        var leftTitle = new TextBlock { Text = "KURULUM ADIMLARI", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush("MutedBrush"), Margin = new Thickness(4, 0, 0, 8) };
        DockPanel.SetDock(leftTitle, Dock.Top);
        left.Children.Add(leftTitle);
        left.Children.Add(_stepList);
        _stepList.SelectionChanged += (_, _) =>
        {
            if (_filling || _stepList.SelectedIndex < 0 || _stepList.SelectedIndex == (int)Step) return;
            Go((SetupStep)_stepList.SelectedIndex);   // tamamlanmamış adımın ötesine geçiş Go içinde engellenir
        };

        var right = new DockPanel();
        var head = new StackPanel();
        head.Children.Add(_title);
        head.Children.Add(_desc);
        DockPanel.SetDock(head, Dock.Top);
        right.Children.Add(head);
        DockPanel.SetDock(_message, Dock.Bottom);
        right.Children.Add(_message);
        right.Children.Add(new ScrollViewer { Content = _page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 6, 0) });

        var buttons = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        var leftButtons = new StackPanel { Orientation = Orientation.Horizontal };
        _back.Margin = new Thickness(0);
        leftButtons.Children.Add(_back);
        leftButtons.Children.Add(_next);
        // Revizyon 43-C: son adımda İleri yerine "Kurulumu Tamamla ve Yarışı Aç" aynı yerde.
        leftButtons.Children.Add(_complete);
        DockPanel.SetDock(leftButtons, Dock.Left);
        buttons.Children.Add(leftButtons);
        _gate.Margin = new Thickness(12, 0, 0, 0);
        _gate.VerticalAlignment = VerticalAlignment.Center;
        _gate.TextWrapping = TextWrapping.Wrap;
        _gate.Foreground = Theme.Brush("RedBrush");
        buttons.LastChildFill = true;
        buttons.Children.Add(_gate);

        var body = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        body.Children.Add(buttons);
        DockPanel.SetDock(left, Dock.Left);
        body.Children.Add(new Border { Child = left, BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(0, 0, 1, 0), Margin = new Thickness(0, 0, 14, 0) });
        body.Children.Add(right);
        Content = body;

        var state = rt.GetSetupState();
        // Tamamlanmış kurulum ya da kurulum kaydı olmayan (sihirbaz öncesi / eski) yarış: menüden açılınca Kurulum Özeti gösterilir.
        Step = start ?? (state is { Finished: false } ? (SetupStep)state.CurrentStep : SetupStep.Summary);
        Closing += (_, _) =>
        {
            // Revizyon 43-C: kapanışta yarış bilgileri formu da (geçerliyse) kaydedilir; hiçbir girilen bilgi kaybolmaz.
            if (Step == SetupStep.RaceInfo && _raceInfoSave is { } save) save();
            SaveProgress();
        };
        // Revizyon 61: merkezi envanter değişince (elle / otomatik / Ayarlar / Envanter penceresi) açık Reader adımı veriden yeniden kurulur;
        // önceki sürümde liste yalnızca adıma yeniden girilince yenileniyordu. Yarıştaki atanmış cihaz kayıtları değişmez.
        Vm.CentralInventoryUpdated += OnCentralInventoryUpdated;
        Closed += (_, _) =>
        {
            Vm.CentralInventoryUpdated -= OnCentralInventoryUpdated;
            _inventoryRetry?.Stop();
        };
        Activated += (_, _) =>
        {
            RefreshSteps();
            // Revizyon 43-B: StartList ana ekrandan güncellenmiş olabilir; mesafe tablosu ve sporcu sayıları veriden yeniden kurulur.
            if (Step == SetupStep.Distances && !_reloading) { _reloading = true; try { Reload(); } finally { _reloading = false; } }
        };
        Show(Step);
    }

    // ===================================================================== gezinme

    /// <summary>Adıma geçer. 1. adımdan çıkarken yarış bilgileri kaydedilir; Tag List onaylanmadan ileri geçilirse sorulur.</summary>
    public void Go(SetupStep target)
    {
        if (target == Step)
        {
            Show(Step);
            return;
        }
        if (Step == SetupStep.RaceInfo && _raceInfoSave is { } save && save() is { } error)
        {
            SetMessage(error, error: true);
            RefreshSteps();
            return;
        }
        // Revizyon 43-C: ileriye yalnızca önceki bütün zorunlu adımlar tamamsa gidilir (sol listeden atlama da dahil). Geri her zaman serbest.
        if (target > Step)
        {
            RefreshSteps();
            if (BlockerBefore(target) is { } blocker)
            {
                SetMessage($"Önce \"{blocker.Title}\" adımını tamamlayın: {blocker.Detail}", error: true);
                RefreshSteps();
                return;
            }
        }
        Show(target);
    }

    /// <summary>Tanılama / test uyumluluğu (Revizyon 43-C'den beri soru penceresi yok; tamamlanmamış adım ileri geçişi engeller).</summary>
    internal bool _skipQuestions;

    /// <summary>Revizyon 43-C: <paramref name="target"/>'tan önceki ilk tamamlanmamış zorunlu adım; yoksa null.</summary>
    internal SetupItem? BlockerBefore(SetupStep target) =>
        _summary?.Blocking.Where(b => b.Step < target).OrderBy(b => b.Step).FirstOrDefault();

    /// <summary>Revizyon 43-C: gidilebilecek en ileri adım (ilk tamamlanmamış zorunlu adım; hepsi tamamsa Özet).</summary>
    internal SetupStep FurthestAllowed => _summary?.Blocking.OrderBy(b => b.Step).FirstOrDefault()?.Step ?? SetupStep.Summary;

    private void Show(SetupStep step)
    {
        Step = step;
        SaveProgress();
        _title.Text = EventRuntime.SetupStepTitles[(int)step];
        _desc.Text = Description(step);
        _raceInfoSave = null;
        SetMessage("");
        try
        {
            _page.Content = step switch
            {
                SetupStep.RaceInfo => RaceInfoPage(),
                SetupStep.TagList => TagListPage(),
                SetupStep.StartList => StartListPage(),
                SetupStep.Distances => DistancesPage(),
                SetupStep.Readers => ReadersPage(),
                SetupStep.Timing => TimingPage(),
                SetupStep.Awards => AwardsPage(),
                _ => SummaryPage(),
            };
        }
        catch (Exception ex)
        {
            _rt.LogError("Kurulum sihirbazı adımı gösterilemedi: " + step, ex);
            _page.Content = Note("Bu adım gösterilemedi: " + ex.Message + " (ayrıntılar hata kayıtlarında; yarış verisi değişmedi).");
        }
        _back.IsEnabled = step > SetupStep.RaceInfo;
        _next.Visibility = step < SetupStep.Summary ? Visibility.Visible : Visibility.Collapsed;
        // Revizyon 43: "Kurulumu Tamamla ve Yarışı Aç" yalnızca son adımda (Kurulum Özeti), İleri'nin yerinde.
        _complete.Visibility = step == SetupStep.Summary ? Visibility.Visible : Visibility.Collapsed;
        RefreshSteps();
    }

    /// <summary>Revizyon 43-C: İleri / Tamamla düğmelerinin etkinliği ve pasifse kırmızı nedeni.</summary>
    private void UpdateGate()
    {
        if (_summary is null) return;
        string reason = "";
        if (Step == SetupStep.Summary)
        {
            _complete.IsEnabled = !_rt.ReadOnly && _summary.CanComplete;
            if (!_summary.CanComplete) reason = $"Kurulum tamamlanamaz: {_summary.Blocking.Count} zorunlu eksik (kırmızı adımlar).";
        }
        else if (Step == SetupStep.RaceInfo)
        {
            _next.IsEnabled = true;   // form İleri'de kaydedilip denetlenir
        }
        else
        {
            var blocker = BlockerBefore(Step + 1);
            _next.IsEnabled = blocker is null;
            if (blocker is not null) reason = blocker.Step == Step ? "İleri için: " + blocker.Detail : $"Önceki adım eksik — {blocker.Title}: {blocker.Detail}";
        }
        _gate.Text = reason;
        _gate.Visibility = reason.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Sayfayı (ve adım durumlarını) yeniden kurar — bir işlem yarış verisini değiştirdikten sonra.</summary>
    private void Reload() => Show(Step);

    private void RefreshSteps()
    {
        try
        {
            _summary = _rt.GetSetupSummary();
        }
        catch (Exception ex)
        {
            _rt.LogError("Kurulum özeti hesaplanamadı", ex);
            return;
        }
        _filling = true;
        _stepList.Items.Clear();
        var furthest = FurthestAllowed;
        for (int i = 0; i < EventRuntime.SetupStepTitles.Count; i++)
        {
            var step = (SetupStep)i;
            // Revizyon 43-C: tamamlanmamış zorunlu adımın ötesindeki adımlar seçilemez (geri dönüş serbest).
            bool reachable = step <= furthest || step <= Step;
            var row = new StackPanel { Margin = new Thickness(4, 5, 4, 5), Opacity = reachable ? 1 : 0.45 };
            var title = new TextBlock { Text = EventRuntime.SetupStepTitles[i], FontWeight = step == Step ? FontWeights.SemiBold : FontWeights.Normal };
            row.Children.Add(title);
            if (step != SetupStep.Summary)
            {
                var item = _summary.Of(step);
                row.Children.Add(new TextBlock
                {
                    Text = "● " + EventRuntime.StatusText(item.Status) + (item.Critical ? "" : " · isteğe bağlı"),
                    FontSize = 11, Foreground = StatusBrush(item.Status, item.Critical),
                });
            }
            else
            {
                row.Children.Add(new TextBlock
                {
                    Text = _summary.CanComplete ? "● Tamamlanabilir" : $"● {_summary.Blocking.Count} zorunlu eksik",
                    FontSize = 11, Foreground = Theme.Brush(_summary.CanComplete ? "GreenBrush" : "RedBrush"),
                });
            }
            _stepList.Items.Add(new ListBoxItem
            {
                Content = row, Padding = new Thickness(2), IsEnabled = reachable,
                ToolTip = reachable ? null : "Önceki zorunlu adımlar tamamlanmadan bu adıma geçilemez.",
            });
        }
        _stepList.SelectedIndex = (int)Step;
        _filling = false;
        bool finished = _rt.GetSetupState() is { Finished: true };
        _complete.Content = finished ? "Kurulumu Tamamla (yeniden denetle)" : "Kurulumu Tamamla ve Yarışı Aç";
        UpdateGate();
    }

    private static Brush StatusBrush(SetupStatus s, bool critical) => s switch
    {
        SetupStatus.Done => Theme.Brush("GreenBrush"),
        SetupStatus.Warning => Theme.Brush("AmberBrush"),
        SetupStatus.Missing => Theme.Brush(critical ? "RedBrush" : "AmberBrush"),
        _ => Theme.Brush(critical ? "RedBrush" : "MutedBrush"),
    };

    private void SaveProgress()
    {
        if (_rt.ReadOnly) return;
        try
        {
            _rt.SaveSetupProgress(Step);
        }
        catch (Exception ex)
        {
            _rt.LogError("Kurulum adımı kaydedilemedi (yarış verisi değişmedi)", ex);
        }
    }

    private void Complete()
    {
        if (Step == SetupStep.RaceInfo && _raceInfoSave is { } save && save() is { } error)
        {
            SetMessage(error, error: true);
            return;
        }
        try
        {
            var summary = _rt.CompleteSetup();
            Completed = true;
            Vm.SetStatus($"Kurulum tamamlandı: {summary.Athletes:N0} sporcu, {summary.Races} mesafe, {summary.Readers} reader. Resmi start verilmedi, saat başlatılmadı" +
                         (summary.Offline ? "; reader bağlantısı yok (çevrimdışı kurulum)." : "."));
            Close();
        }
        catch (InvalidOperationException ex)
        {
            Show(SetupStep.Summary);
            SetMessage(ex.Message, error: true);
        }
    }

    private void SetMessage(string text, bool error = false, bool ok = false)
    {
        _message.Text = text;
        _message.Foreground = Theme.Brush(error ? "RedBrush" : ok ? "GreenBrush" : "MutedBrush");
        _message.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>İşlemi çalıştırır; hata ayrıntısı kayda yazılır ve kullanıcıya gösterilir, ardından sayfa yenilenir.</summary>
    private void Act(string what, Action action, bool reload = true)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            if (ex is not (ArgumentException or InvalidOperationException)) _rt.LogError($"Kurulum sihirbazı: {what} başarısız", ex);
            FormDialog.Error(this, ex.Message);
        }
        if (reload) Reload();
    }

    private static string Description(SetupStep step) => step switch
    {
        SetupStep.RaceInfo => "Yarışın adı ve tarihi (zorunlu), organizasyonu (isteğe bağlı). Yarış klasörü ilk kayıtta oluşturuldu; ad değişse de klasör taşınmaz, mevcut yarışın üzerine yazılmaz.",
        SetupStep.TagList => "Chip listesi (Tag List) yüklenir ve mevcut veri kontrolüyle doğrulanır. Doğrulanıp onaylanmadan bu adım tamamlanmış sayılmaz; onaylanan liste yarışa kendiliğinden kaydedilir.",
        SetupStep.StartList => "Sporcu kayıt listesi (Excel / CSV) göğüs numarasıyla Tag List'e eşleştirilir. Mesafe, kategori, grup Excel'den alınır. Zorunlu: her kayıtlı sporcunun geçerli mesafesi ve chip eşleşmesi olmalı.",
        SetupStep.Distances => "Mesafeler StartList'teki mesafe bilgisinden kendiliğinden oluşur. Her mesafe yalnızca Finish ile başlar; parkur uzunluğu (m), tur, en kısa geçerli derece, Start ve kontrol noktaları (m) Düzenle'den girilir. Tüm mesafeler metre olarak girilir (ör. 5000, 21097,5, 42195).",
        SetupStep.Readers => "Her noktada önce bilgisayarı, sonra reader'ları seçin; reader listesi seçilen bilgisayara göre süzülür. Zorunlu: her noktada bir bilgisayar ve en az bir reader.",
        SetupStep.Timing => "Mesafe başına Cumulative / Lap Time, Gun / Mat, Start Geçiş Penceresi ve gelişmiş ayarlar (Min / Max Lap, tur uzunluğu (m)). Değerler mesafe uzunluğundan otomatik üretilmez.",
        SetupStep.Awards => "Mesafe başına ödül kuralları. Toplu Derece ödül koruması bu kuralları kullanır; her mesafe için açık seçim zorunlu: ödül sayılarını girin ya da \"Ödül yok\" işaretleyin.",
        _ => "Kurulumun durumu. Zorunlu eksikler giderilmeden kurulum tamamlanamaz; uyarılar (turuncu) kurulumu engellemez. Bir satırı çift tıklayarak o adıma dönebilirsiniz.",
    };

    // ===================================================================== 1) yarış bilgileri

    private Func<string?>? _raceInfoSave;

    private UIElement RaceInfoPage()
    {
        var panel = new StackPanel { MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
        var name = AddField(panel, "Yarış adı", _rt.Name);
        var date = AddField(panel, "Yarış tarihi (gg.aa.yyyy)", (_rt.EventDate ?? DateTime.Today).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture));
        var org = AddField(panel, "Organizasyon (isteğe bağlı)", _rt.Organization);
        panel.Children.Add(Note("Yarış klasörü: " + (_rt.RaceFolderPath ?? _rt.Db.Path)));
        panel.Children.Add(Note($"Veri sınıfı: {EventRuntime.ClassLabel(_rt.DataClass)}. Yarış klasörü C:\\YBT içinde standart alt klasörler (Export, Import, ReaderData, Backup) ve YBT.db ile oluşturuldu."));
        name.IsEnabled = date.IsEnabled = org.IsEnabled = !_rt.ReadOnly;
        _raceInfoSave = () =>
        {
            if (_rt.ReadOnly) return null;
            if (!DateTime.TryParseExact(date.Text.Trim(), ["dd.MM.yyyy", "d.M.yyyy", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            {
                return "Yarış tarihi gg.aa.yyyy biçiminde olmalı (ör. 26.04.2027).";
            }
            if (name.Text.Trim() == _rt.Name && _rt.EventDate == d && org.Text.Trim() == _rt.Organization) return null;
            try
            {
                _rt.SaveRaceInfo(name.Text, d, org.Text);
                Title = "Yarış Kurulum Sihirbazı — " + _rt.Name + " — YBT";
                return null;
            }
            catch (ArgumentException ex)
            {
                return ex.Message;
            }
        };
        var save = Btn("Kaydet", () =>
        {
            if (_raceInfoSave?.Invoke() is { } e) SetMessage(e, error: true);
            else
            {
                RefreshSteps();
                SetMessage("Yarış bilgileri kaydedildi.", ok: true);
            }
        });
        save.Margin = new Thickness(0, 12, 0, 0);
        save.HorizontalAlignment = HorizontalAlignment.Left;
        save.IsEnabled = !_rt.ReadOnly;
        panel.Children.Add(save);
        return panel;
    }

    private static TextBox AddField(Panel panel, string label, string value)
    {
        panel.Children.Add(new TextBlock { Text = label, Foreground = Theme.Brush("MutedBrush"), FontSize = 11.5, Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 10, 0, 4) });
        var box = new TextBox { Text = value };
        panel.Children.Add(box);
        return box;
    }

    // ===================================================================== 2) Tag List

    private UIElement TagListPage()
    {
        var panel = new StackPanel();
        var item = _rt.GetSetupSummary().Of(SetupStep.TagList);
        panel.Children.Add(StatusLine(item));
        var approvals = _rt.Db.GetTagListApprovals();
        if (approvals.Count > 0)
        {
            var map = ParseSummary(approvals[^1].Summary);
            var tiles = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            void T(string label, string key, bool warn = false, bool err = false)
            {
                tiles.Children.Add(Tile(label, out var v));
                if (int.TryParse(map.GetValueOrDefault(key, "-"), out int n)) SetTile(v, n, warn, err);
                else v.Text = map.GetValueOrDefault(key, "—");
            }
            T("Toplam kayıt", "kayıt");
            T("Benzersiz chip", "benzersiz");
            T("Tekrar eden chip", "tekrar_eden_chip", warn: true);
            T("Fazladan okuma", "fazladan_okuma", warn: true);
            T("Geçersiz satır", "geçersiz", err: true);
            T("Boş satır", "boş");
            T("Chip → birden çok göğüs no", "chip→çok_bib", err: true);
            T("Göğüs no → birden çok chip", "bib→çok_chip", err: true);
            panel.Children.Add(tiles);
            panel.Children.Add(Note($"Onay: {approvals[^1].ApprovedUtc.ToLocalTime():dd.MM.yyyy HH:mm}. Onaylanan liste yarışın YBT.db dosyasında; yeniden yüklemek gerekmez. " +
                                    "Göğüs no denetimi ve satır ayrıntıları Tag List veri kontrolü penceresindedir."));
        }
        var files = _rt.Db.GetTagListFiles();
        var pending = files.LastOrDefault(f => !_rt.IsTagListApproved(f.Id));
        var row = Buttons(panel);
        row.Children.Add(Btn(approvals.Count > 0 ? "Yeni Tag List Yükle ve Kontrol Et…" : "Tag List Dosyası Seç ve Kontrol Et…", () =>
        {
            var open = new OpenFileDialog { Title = "Tag List", Filter = "Tag List (*.txt;*.csv;*.xlsx)|*.txt;*.csv;*.xlsx|Tüm dosyalar (*.*)|*.*" };
            if (open.ShowDialog(this) != true) return;
            Act("Tag List yükleme", () =>
            {
                var (file, _) = _rt.AttachTagList(open.FileName);
                OpenTagList(file);
            });
        }, primary: approvals.Count == 0));
        if (pending is not null)
        {
            row.Children.Add(Btn($"Yüklenen Dosyayı Kontrol Et / Onayla ({pending.FileName})…", () => Act("Tag List kontrolü", () => OpenTagList(pending)), primary: true));
        }
        foreach (Button b in row.Children) b.IsEnabled = !_rt.ReadOnly;
        panel.Children.Add(Note("Veri kontrolü: toplam kayıt, benzersiz chip, tekrar eden chip, göğüs no denetimleri ve geçersiz satırlar gösterilir; engelleyen sorun varsa onay verilmez (mevcut kural)."));
        return panel;
    }

    private void OpenTagList(TagListFile file)
    {
        var w = new TagListImportWindow(this, _rt, file);
        if (w.ShowDialog() == true && w.Result is { } r) Vm.SetStatus($"Tag List onaylandı: {r.Created:N0} göğüs numarası koşu listesine eklendi.");
    }

    private static Dictionary<string, string> ParseSummary(string summary) =>
        summary.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0].Trim()).ToDictionary(g => g.Key, g => g.Last()[1].Trim(), StringComparer.Ordinal);

    // ===================================================================== 3) StartList

    private UIElement StartListPage()
    {
        var panel = new StackPanel();
        panel.Children.Add(StatusLine(_rt.GetSetupSummary().Of(SetupStep.StartList)));
        var athletes = _rt.Engine.Athletes;
        var tiles = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        tiles.Children.Add(Tile("Kayıtlı sporcu", out var a));
        SetTile(a, athletes.Count(x => !x.IsUnregistered));
        tiles.Children.Add(Tile("Kayıtsız göğüs no", out var u));
        SetTile(u, athletes.Count(x => x.IsUnregistered), warnIfPositive: true);
        tiles.Children.Add(Tile("Mesafesi olmayan", out var nr));
        SetTile(nr, athletes.Count(x => !x.IsUnregistered && x.RaceId == Race.Unassigned), warnIfPositive: true);
        tiles.Children.Add(Tile("Mesafe", out var r));
        SetTile(r, _rt.Engine.Races.Count);
        tiles.Children.Add(Tile("Yarış grubu", out var g));
        SetTile(g, _rt.Groups.Count);
        tiles.Children.Add(Tile("Yaş kategorisi", out var c));
        SetTile(c, athletes.Select(x => x.AgeCategory).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        panel.Children.Add(tiles);
        var row = Buttons(panel);
        row.Children.Add(Btn("StartList (Excel / CSV) Yükle…", () => Act("StartList içe aktarma", () =>
        {
            var w = new AthleteImportWindow(this, _rt, Vm.Settings.LoadStrict);
            if (w.ShowDialog() == true && w.Saved is { } s) SetMessage($"StartList kaydedildi: {s.Added:N0} yeni, {s.Updated:N0} güncellendi.", ok: true);
        }, reload: true), primary: true));
        foreach (Button b in row.Children) b.IsEnabled = !_rt.ReadOnly;
        panel.Children.Add(Note("Eşleşmeyen ve geçersiz satırlar içe aktarma penceresinde gösterilir. Ad, mesafe, cinsiyet, ülke, yaş kategorisi, yarış grubu ve kulüp Excel'den alınır; " +
                                "Excel'deki mesafe / grup yarışta yoksa mevcut kuralla oluşturulur. StartList yüklenmesi geçiş sayılmaz."));
        return panel;
    }

    // ===================================================================== 4) mesafeler ve parkurlar

    /// <summary>Revizyon 43: Mesafeler tablosunun satırı (Mesafe, Uzunluk, Sporcu, Parkur; düzenle simgesi).</summary>
    internal sealed record RaceRow(int Id, string Name, string Length, string Athletes, string Course, string Status = "", bool Ok = true, bool Shared = false);

    private DataGrid? _distanceGrid;
    private bool _reloading;

    /// <summary>
    /// Revizyon 43 / 43-B — Mesafeler ve Parkurlar adımı: mesafeler YALNIZCA yüklenen StartList'in mesafe bilgisinden kendiliğinden oluşur
    /// (aynı mesafedeki sporcular tek mesafe altında; önceki yarışlardan mesafe gelmez). Bu adımda elle mesafe ekleme ve silme yok; satırda yalnızca
    /// düzenle (kalem / çift tık): uzunluk, tur, en kısa geçerli derece, Start / TP / Finish. Addan kesin uzunluk çıkarılamayan mesafe "doğrulanmalı"
    /// görünür ve kurulum tamamlanmaz. StartList'teki boş / hatalı mesafe değerleri bildirilir. Elle mesafe yönetimi (Mesafe Yönetimi) ana ekranda kalır.
    /// </summary>
    private UIElement DistancesPage()
    {
        var panel = new StackPanel();
        var item = _rt.GetSetupSummary().Of(SetupStep.Distances);
        panel.Children.Add(StatusLine(item));
        var athletes = _rt.Engine.Athletes;
        bool startList = athletes.Any(a => !a.IsUnregistered);
        if (!startList)
        {
            panel.Children.Add(Note("StartList yüklenmedi. Mesafeler StartList'teki mesafe sütunundan kendiliğinden oluşturulur; önce \"3. StartList\" adımında listeyi yükleyin."));
        }
        var issues = _rt.GetStartListDistanceIssues();
        if (issues.Any)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "StartList mesafe bilgisinde sorun var (bu satırlar için mesafe oluşturulmadı): " + issues.Text() + ". StartList'i düzeltip yeniden yükleyin.",
                TextWrapping = TextWrapping.Wrap, Foreground = StatusBrush(SetupStatus.Warning, false), Margin = new Thickness(0, 4, 0, 4),
            });
        }
        var rows = DistanceRows();

        var grid = NewGrid();
        grid.Margin = new Thickness(0, 8, 0, 0);
        grid.Columns.Add(Col("MESAFE", nameof(RaceRow.Name), 120));
        grid.Columns.Add(Col("UZUNLUK", nameof(RaceRow.Length), 120));
        grid.Columns.Add(Col("SPORCU", nameof(RaceRow.Athletes), 75));
        var courseCol = Col("PARKUR", nameof(RaceRow.Course), double.NaN);
        courseCol.ElementStyle = new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap) } };
        courseCol.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
        courseCol.MinWidth = 180;   // Revizyon 50: yeni sütunla daralıp harf harf sarılmasın
        grid.Columns.Add(courseCol);
        // Revizyon 50: mesafe başına bağımsız onay kutusu — Start ve Finish aynı fiziksel ölçüm noktası (ortak halı).
        var sharedBox = new FrameworkElementFactory(typeof(CheckBox));
        sharedBox.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
            new System.Windows.Data.Binding(nameof(RaceRow.Shared)) { Mode = System.Windows.Data.BindingMode.OneWay });
        sharedBox.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        sharedBox.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        sharedBox.SetValue(TagProperty, "shared");
        sharedBox.SetValue(IsEnabledProperty, !_rt.ReadOnly);
        sharedBox.SetValue(ToolTipProperty, "İşaretli: bu mesafenin Start ve Finish'i aynı ölçüm noktası (ortak halı). Cihazlar Reader adımında bir kez seçilir.");
        var sharedHead = new FrameworkElementFactory(typeof(TextBlock));
        sharedHead.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
        sharedHead.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        sharedHead.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = SharedColumnHeader, HeaderTemplate = new DataTemplate { VisualTree = sharedHead }, CellTemplate = new DataTemplate { VisualTree = sharedBox }, Width = 96,
        });
        // Revizyon 43-C: hatalı / eksik parkur kırmızı, kısa açıklamayla.
        var statusCol = Col("DURUM", nameof(RaceRow.Status), 180);
        var statusStyle = new Style(typeof(TextBlock));
        statusStyle.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
        statusStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, Theme.Brush("GreenBrush")));
        var bad = new DataTrigger { Binding = new System.Windows.Data.Binding(nameof(RaceRow.Ok)), Value = false };
        bad.Setters.Add(new Setter(TextBlock.ForegroundProperty, Theme.Brush("RedBrush")));
        statusStyle.Triggers.Add(bad);
        statusCol.ElementStyle = statusStyle;
        grid.Columns.Add(statusCol);
        var editCol = OpsWindow.IconColumn("DÜZENLE", "", "edit", "Uzunluk, tur, en kısa geçerli derece ve parkur (Start, TP, Finish)", enabled: true);
        editCol.Width = 78;   // başlık kırpılmasın
        grid.Columns.Add(editCol);
        GridLook.Apply(grid);
        grid.ItemsSource = rows;
        grid.RowHeight = double.NaN;   // uzun parkur metni sarılır
        grid.MinRowHeight = 28;
        grid.MinHeight = 90;
        grid.MaxHeight = 360;
        grid.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is CheckBox { Tag: "shared", DataContext: RaceRow sharedRow } box)
            {
                e.Handled = true;
                SetShared(sharedRow.Id, box.IsChecked == true);
                return;
            }
            if (e.OriginalSource is not Button { Tag: "edit", DataContext: RaceRow row }) return;
            e.Handled = true;
            EditCourse(row.Id);
        }));
        grid.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject src && FindParent<Button>(src) is not null) return;
            if (grid.SelectedItem is RaceRow r) EditCourse(r.Id);
        };
        _distanceGrid = grid;
        panel.Children.Add(grid);
        if (rows.Count == 0 && startList) panel.Children.Add(Note("StartList'te geçerli mesafe bilgisi bulunamadı; mesafe sütununu kontrol edip listeyi yeniden yükleyin."));
        panel.Children.Add(new TextBlock
        {
            Text = $"Toplam: {rows.Count} mesafe · {athletes.Count(a => a.RaceId != Race.Unassigned):N0} sporcu",
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0),
        });
        panel.Children.Add(Note("Kaleme basın ya da satırı çift tıklayın: uzunluk, tur, en kısa geçerli derece ve parkur (Start Ekle, TP Ekle, Finish). " +
                                "StartList yeniden yüklenince mesafeler ve sporcu sayıları kendiliğinden güncellenir; parkur düzenlemeleri ve geçiş kayıtları korunur."));
        return panel;
    }

    private List<RaceRow> DistanceRows()
    {
        var athletes = _rt.Engine.Athletes;
        return [.. _rt.Engine.Races.Select(r =>
        {
            var course = _rt.GetCourseRows(r.Id); // Revizyon 53: ortak halıda Start satırı motorun Start yuvasından (mükerrer Start yazılmaz)
            string? problem = _rt.DistanceSetupProblem(r.Id);
            return new RaceRow(r.Id, r.Name, r.DistanceM > 0 ? MetreInput.Display(r.DistanceM) : "— doğrulanmalı",
                athletes.Count(a => a.RaceId == r.Id).ToString("N0", CultureInfo.CurrentCulture),
                string.Join(" → ", course.Select(e => e.SharedMat ? "Start (Finish ile aynı yer, 0 m)" : e.Point.Name + (e.DistanceM > 0 || e.Role == PointKind.Start ? $" ({MetreInput.Display(e.DistanceM).Replace("—", "0 m")})" : " (metre yok)"))),
                problem ?? "Tamam", problem is null, r.Layout == StartFinishLayout.Shared);
        })];
    }

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject => UiTree.FindAncestor<T>(child, d => d is DataGridRow); // Revizyon 49: ortak güvenli yürüyüş

    internal const string SharedColumnHeader = "START / FINISH AYNI YER";

    /// <summary>Revizyon 50: "Start / Finish Aynı Yer" seçimi kaydedilir; reddedilirse (ör. ayrı Start'ta geçiş var) neden gösterilir, tablo yenilenir.</summary>
    internal void SetShared(int raceId, bool shared) => Act("Start / Finish aynı yer seçimi", () => _rt.SetSharedStartFinish(raceId, shared));

    /// <summary>Kurulum düzeninde Mesafe Düzenle: uzunluk, tur ve en kısa geçerli derece üstte; parkur sağda.</summary>
    private void EditCourse(int raceId) => Act("parkur düzenleme", () =>
    {
        _main.ShowDistanceEditor(raceId, modal: true, owner: this, setup: true);
        if (Step == SetupStep.Distances) Reload();
    });

    // ===================================================================== 5) bilgisayarlar ve reader'lar (Revizyon 44: Mesafe → Nokta → Bilgisayar → Reader)

    private const string GlyphEdit = "", GlyphDelete = "", GlyphPc = "", GlyphRemove = "";

    /// <summary>Mesafe kutucuklarının açık / kapalı durumu (pencere açık kaldıkça korunur).</summary>
    private readonly Dictionary<int, bool> _raceExpanded = [];

    private UIElement ReadersPage()
    {
        var panel = new StackPanel();
        _inventory = Vm.LoadInventory();
        _rt.Inventory = _inventory;
        _pointCards.Clear();
        SharedRefLines.Clear();
        MainDirectCardIds.Clear();
        panel.Children.Add(StatusLine(_rt.GetSetupSummary().Of(SetupStep.Readers)));
        bool sim = _rt.DataClass == DataClass.Sim;
        var top = Buttons(panel);
        Button? test = null;
        test = Btn("Bağlantıları Test Et", async () =>
        {
            test!.IsEnabled = false;
            SetMessage("Bağlantılar deneniyor… (reader'a yalnızca TCP bağlantısı açılır, komut gönderilmez)");
            try
            {
                var results = await _rt.TestSetupConnectionsAsync(TimeSpan.FromSeconds(Math.Clamp(Vm.Settings.ConnectTimeoutSeconds, 1, 10)));
                _computerChecks.Clear();
                _readerChecks.Clear();
                foreach (var r in results)
                {
                    if (r.Kind == "Bilgisayar") _computerChecks[r.Name] = r;
                    else _readerChecks[r.Name] = r;
                }
                Reload();
                SetMessage($"Bağlantı testi bitti: {results.Count(r => r.Kind == "Bilgisayar")} bilgisayar, {results.Count(r => r.Kind == "Reader")} reader; doğrulanan {results.Count(r => r.Verified)}.", ok: true);
            }
            catch (Exception ex)
            {
                _rt.LogError("Kurulum bağlantı testi yapılamadı", ex);
                SetMessage("Bağlantı testi yapılamadı: " + ex.Message, error: true);
            }
            finally
            {
                test.IsEnabled = true;
            }
        });
        top.Children.Add(test);
        top.Children.Add(Btn("Reader Yönetimi…", () => Act("Reader Yönetimi", () => OpsWindows.ShowReaderManager(_main), reload: false)));

        var tree = _rt.GetDeviceTree();
        _deviceTree = tree;
        if (tree.Races.Count == 0)
        {
            panel.Children.Add(Note("Önce 4. adımda mesafeleri ve parkurları tanımlayın; noktalar buraya kendiliğinden gelir."));
            return panel;
        }
        panel.Children.Add(Note("Ortak noktalar her mesafede aynı cihazları gösterir. Çevrimdışı kurulumda bağlantı gerekmez."));
        // Revizyon 50: "Start / Finish Aynı Yer" mesafeleri fiziksel nokta başına TEK alanda; cihazlar bir kez seçilir, bütün mesafelere uygulanır.
        _sharedGroups = _rt.GetSharedStartFinishGroups();
        foreach (var g in _sharedGroups)
        {
            var pd = tree.Races.SelectMany(r => r.Points).FirstOrDefault(p => p.Point.Id == g.Point.Id);
            var race = tree.Races.FirstOrDefault(r => r.Points.Any(p => p.Point.Id == g.Point.Id))?.Race;
            if (pd is not null && race is not null) panel.Children.Add(PointBox(race, pd, sim, g));
        }
        foreach (var race in tree.Races) panel.Children.Add(RaceDevicesBox(race, sim, tree.Races.Count));
        if (tree.Outside.Count > 0)
        {
            var box = Card();
            var inner = new StackPanel();
            inner.Children.Add(new TextBlock { Text = "Hiçbir parkurda olmayan noktalardaki reader'lar (uyarı; silinmez)", FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush("AmberBrush") });
            foreach (var r in tree.Outside) inner.Children.Add(ReaderLine(r, sim, 0));
            box.Child = inner;
            panel.Children.Add(box);
        }
        foreach (var p in tree.Problems) panel.Children.Add(ProblemText(p));
        return panel;
    }

    private DeviceTree? _deviceTree;

    private Expander RaceDevicesBox(RaceDevices race, bool sim, int raceCount)
    {
        // Revizyon 52: ortak Start / Finish noktası yukarıdaki tek alanda seçilir ve orada sayılır; mesafe kutusunun sayaçları yalnızca
        // mesafenin kendi (bağımsız) noktalarından — aynı eksik / reader her mesafede tekrar sayılmaz.
        var sharedHere = race.Points.Where(p => _sharedGroups.Any(g => g.Point.Id == p.Point.Id)).ToList();
        var own = race.Points.Where(p => !sharedHere.Contains(p)).ToList();
        bool usesShared = _sharedGroups.Any(g => g.Races.Any(r => r.Id == race.Race.Id));
        int problems = own.Sum(p => p.Problems.Count);
        bool expanded = _raceExpanded.TryGetValue(race.Race.Id, out bool e) ? e : raceCount <= 2 || problems > 0;
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new TextBlock { Text = race.Race.Name, FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = Theme.Brush("TextBrush") });
        header.Children.Add(new TextBlock
        {
            Text = $"  ·  {MetreInput.Display(race.Race.DistanceM)}" + (usesShared ? "  ·  Ortak Start / Finish" : "") +
                   (own.Count > 0 || !usesShared ? $"  ·  {own.Count} nokta  ·  {own.Sum(p => p.Computers.Sum(c => c.Readers.Count) + p.NoComputer.Count)} reader" : ""),
            Foreground = Theme.Brush("MutedBrush"), VerticalAlignment = VerticalAlignment.Center,
        });
        header.Children.Add(new TextBlock
        {
            Text = problems == 0 ? "   ● Tamam" : $"   ● {problems} eksik", VerticalAlignment = VerticalAlignment.Center,
            Foreground = Theme.Brush(problems == 0 ? "GreenBrush" : "RedBrush"),
        });
        var content = new StackPanel { Margin = new Thickness(8, 2, 0, 4) };
        foreach (var p in race.Points)
        {
            // Revizyon 50 / 52: ortak noktada burada seçim alanı YOK — yalnızca kısa bilgi.
            if (sharedHere.Contains(p))
            {
                bool sf = usesShared && _sharedGroups.Any(g => g.Point.Id == p.Point.Id && g.Races.Any(r => r.Id == race.Race.Id));
                SharedRefLines.Add($"{race.Race.Name}: {(sf ? "Ortak Start / Finish kullanılıyor." : "Finish ortak noktada.")}");
                content.Children.Add(new TextBlock
                {
                    Text = sf ? "Ortak Start / Finish kullanılıyor." : $"Finish · {p.Point.Name}: Ortak Start / Finish noktası kullanılıyor.",
                    Foreground = Theme.Brush("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
                    Tag = "sharedref:" + p.Point.Id,
                });
                continue;
            }
            content.Children.Add(PointBox(race.Race, p, sim));
        }
        var box = new Expander { Header = header, Content = content, IsExpanded = expanded, Margin = new Thickness(0, 10, 0, 0), Tag = "race:" + race.Race.Id };
        box.Expanded += (_, _) => _raceExpanded[race.Race.Id] = true;
        box.Collapsed += (_, _) => _raceExpanded[race.Race.Id] = false;
        return box;
    }

    // ---- Revizyon 46: nokta kartı — Bilgisayar (açılır liste) → Reader (seçilen bilgisayara göre süzülmüş, çoklu seçim) → özet

    private const string NoComputerKey = "";
    private DeviceInventory? _inventory;
    private System.Windows.Threading.DispatcherTimer? _inventoryRetry;

    /// <summary>Revizyon 61: envanter yenilemesi sayısı (tanılama).</summary>
    internal int InventoryReloads { get; private set; }

    /// <summary>
    /// Revizyon 61: merkezi envanter değişti. Reader adımı açıksa sayfa güncel envanterle yeniden kurulur. Kullanıcı o anda bir açılır listede
    /// seçim yapıyorsa (liste / reader seçimi açık) seçimi bölmemek için yenileme kısa süre sonra yeniden denenir.
    /// </summary>
    private void OnCentralInventoryUpdated()
    {
        if (!IsLoaded || Step != SetupStep.Readers) return;
        if (_pointCards.Values.Any(c => c.ReaderButton.IsChecked == true || c.Computer.IsDropDownOpen))
        {
            _inventoryRetry ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromSeconds(1), System.Windows.Threading.DispatcherPriority.Background, (_, _) =>
            {
                _inventoryRetry!.Stop();
                OnCentralInventoryUpdated();
            }, Dispatcher);
            _inventoryRetry.Start();
            return;
        }
        try
        {
            Reload();
            InventoryReloads++;
            SetMessage("Merkezi envanter güncellendi; bilgisayar ve reader listeleri yenilendi. Bu yarışta atanmış cihazlar değişmedi.", ok: true);
        }
        catch (Exception ex)
        {
            _rt.LogError("Kurulum sihirbazı merkezi envanter değişikliğiyle yenilenemedi", ex);
        }
    }

    /// <summary>Tanılama için her fiziksel noktanın ilk kartı (aynı nokta birden çok mesafede ise kartlar aynı kayıtları gösterir).</summary>
    private readonly Dictionary<int, PointCard> _pointCards = [];

    private sealed class PointCard
    {
        public required TimingPoint Point { get; init; }
        public required ComboBox Computer { get; init; }
        public required ToggleButton ReaderButton { get; init; }
        public required List<(InventoryReader Reader, CheckBox Check)> Readers { get; init; }
        public required TextBlock Summary { get; init; }
        public required TextBlock Status { get; init; }
        public required Action ApplyReaders { get; init; }
    }

    private bool Ask(string question) => _skipQuestions || FormDialog.Confirm(this, question);

    /// <summary>Reader açılır düğmesi: Bilgisayar açılır listesiyle aynı görünüm (tema renkleri, sağda ok).</summary>
    private static readonly Lazy<ControlTemplate> DropButtonTemplate = new(() => (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
        "<ControlTemplate TargetType=\"ToggleButton\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">" +
        "<Border Name=\"Bd\" Background=\"{DynamicResource InputBrush}\" BorderBrush=\"{DynamicResource BorderBrush}\" BorderThickness=\"1\" CornerRadius=\"4\" Padding=\"8,6,8,6\">" +
        "<DockPanel><TextBlock DockPanel.Dock=\"Right\" Text=\"&#xE70D;\" FontFamily=\"{DynamicResource IconFont}\" FontSize=\"10\" Foreground=\"{DynamicResource MutedBrush}\" VerticalAlignment=\"Center\" Margin=\"8,0,0,0\"/>" +
        "<ContentPresenter VerticalAlignment=\"Center\" TextBlock.Foreground=\"{TemplateBinding Foreground}\"/></DockPanel></Border>" +
        "<ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"Bd\" Property=\"BorderBrush\" Value=\"{DynamicResource AccentBrush}\"/></Trigger>" +
        "<Trigger Property=\"IsEnabled\" Value=\"False\"><Setter TargetName=\"Bd\" Property=\"Opacity\" Value=\"0.6\"/></Trigger></ControlTemplate.Triggers></ControlTemplate>"));

    /// <summary>Noktada seçili bilgisayarın listedeki anahtarı: "" seçilmedi, ANA ana makine, envanter kimliği ya da "elle:Ad" (envanter dışı).</summary>
    private string CurrentComputerKey(PointDevices p)
    {
        if (p.Computers.Count == 0) return NoComputerKey;
        var c = p.Computers[0].Computer;
        if (c.Role == ComputerRole.Main) return DeviceInventory.MainOwnerKey;
        // Revizyon 60: merkezi envanterden seçilmiş bilgisayar kimliğiyle (GUID) bulunur — Web Admin'de ad değişse de seçim kaybolmaz.
        if (_rt.CentralComputerKeyOf(c.Name) is { } central && _inventory!.Computer(central) is not null) return central;
        return _inventory!.Computers.FirstOrDefault(x => string.Equals(x.Name.Trim(), c.Name.Trim(), StringComparison.OrdinalIgnoreCase))?.Key ?? "elle:" + c.Name;
    }

    private IReadOnlyList<SharedStartFinishGroup> _sharedGroups = [];

    /// <summary>Revizyon 50: tanılama — ortak Start / Finish alanları (nokta no → kullanan mesafeler).</summary>
    internal IReadOnlyList<SharedStartFinishGroup> SharedGroups => _sharedGroups;

    /// <summary>Revizyon 52: tanılama — seçim kartı olan noktalar ve mesafe kutularındaki "Ortak Start / Finish kullanılıyor" satırları.</summary>
    internal IReadOnlyCollection<int> PointCardIds => _pointCards.Keys;

    internal List<string> SharedRefLines { get; } = [];

    /// <summary>Revizyon 54: tanılama — seçim istemeyen "Ana Makine" ortak Start / Finish kartları (nokta no).</summary>
    internal HashSet<int> MainDirectCardIds { get; } = [];

    private Border PointBox(Race race, PointDevices p, bool sim, SharedStartFinishGroup? group = null)
    {
        _inventory ??= Vm.LoadInventory();
        _rt.Inventory = _inventory;
        var card = Card();
        card.Margin = new Thickness(0, 6, 0, 0);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // ---- sol: nokta adı, metre, özet, durum
        var left = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        string metres = p.Point.Kind == PointKind.Start ? "0 m" : MetreInput.Display(p.Metres);
        if (group is not null)
        {
            // Revizyon 50: tek ortak alan — başlık, kullanan mesafeler (metre her mesafede ayrı olduğundan burada yazılmaz).
            card.Tag = "sharedsf:" + p.Point.Id;
            card.BorderBrush = Theme.Brush("AccentBrush");
            title.Children.Add(new TextBlock { Text = $"Ortak Start / Finish · {p.Point.Name}", FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = Theme.Brush("TextBrush") });
            left.Children.Add(title);
            left.Children.Add(new TextBlock
            {
                Text = "Kullanan mesafeler: " + string.Join(", ", group.Races.Select(r => r.Name)) +
                       (group.FinishOnly.Count > 0 ? "  ·  yalnızca Finish olarak: " + string.Join(", ", group.FinishOnly.Select(r => r.Name)) : ""),
                Foreground = Theme.Brush("AccentBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Tag = "sharedraces:" + p.Point.Id,
            });
        }
        else title.Children.Add(new TextBlock { Text = $"{EventRuntime.KindLabel(p.Point.Kind)} · {p.Point.Name} — {metres}", FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush("TextBrush") });
        if (group is null && p.OtherRaces.Count > 0)
        {
            title.Children.Add(new TextBlock
            {
                Text = "  · ortak: " + string.Join(", ", p.OtherRaces), Foreground = Theme.Brush("AccentBrush"),
                ToolTip = "Bu nokta ve cihazları bu mesafelerde de kullanılıyor (aynı kayıtlar). Metre her mesafede ayrıdır.",
            });
        }
        if (group is null) left.Children.Add(title);
        var summary = new TextBlock { Text = DeviceSummary(p, sim), Foreground = Theme.Brush("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), FontSize = 12 };
        left.Children.Add(summary);
        var status = new TextBlock
        {
            Text = p.Problems.Count == 0 ? "● Tamam" : "● " + string.Join("; ", p.Problems), TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 0),
            Foreground = Theme.Brush(p.Problems.Count == 0 ? "GreenBrush" : "AmberBrush"),
        };
        left.Children.Add(status);
        grid.Children.Add(left);

        // Revizyon 54: ortak Start / Finish ana makinede (Ethernet ile doğrudan reader) — bilgisayar / reader seçimi İSTENMEZ; reader ana ekrandaki
        // "Reader Ekle" ile IP adresiyle bağlanır. Reader'ın henüz bağlanmamış olması kurulumu engellemez (hazırlık kontrolünde görünür).
        if (group is { IsMainFinish: true } && p.MainDirect)
        {
            var readersHere = _rt.Readers.Where(r => r.Config.PointId == p.Point.Id && !EventRuntime.IsFileReader(r.Config) && !_rt.IsRemovedReader(r.Config.Id)).ToList();
            summary.Text = "Ana Makine (Ethernet ile doğrudan reader)" + (readersHere.Count > 0
                ? " · " + string.Join(", ", readersHere.Select(r => r.Config.Name + ReaderState(r, sim)))
                : " · reader henüz eklenmedi");
            // Revizyon 71: READER RENK STANDARDI (siyah / kırmızı / yeşil).
            var worst = readersHere.Select(r => _rt.GetReaderLight(r)).OrderBy(l => l.Color).FirstOrDefault();
            bool connectedHere = worst is { Color: not ReaderLightColor.Black };
            status.Text = connectedHere ? "● " + worst!.Text : "● Kurulum için gerekmez — reader'ı ana ekrandaki \"Reader Ekle\" ile bağlayın.";
            status.Foreground = connectedHere ? OpsStatus.LightBrush(worst!.Color) : Theme.Brush("MutedBrush");
            var info = new TextBlock
            {
                Text = "Bilgisayar: Ana Makine\nReader: ana ekrandan bağlanır", Foreground = Theme.Brush("MutedBrush"), TextWrapping = TextWrapping.Wrap,
                Width = 250, VerticalAlignment = VerticalAlignment.Top, Tag = "maindirect:" + p.Point.Id,
            };
            Grid.SetColumn(info, 1);
            grid.Children.Add(info);
            card.Child = grid;
            MainDirectCardIds.Add(p.Point.Id);
            return card;
        }

        // ---- sağ: Bilgisayar ▼ ve Reader ▼
        var right = new Grid { VerticalAlignment = VerticalAlignment.Top };
        Grid.SetColumn(right, 1);
        right.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        right.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        right.RowDefinitions.Add(new RowDefinition());
        right.RowDefinitions.Add(new RowDefinition());
        right.RowDefinitions.Add(new RowDefinition());
        void Label(string text, int row)
        {
            var t = new TextBlock { Text = text, Foreground = Theme.Brush("MutedBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, row == 0 ? 0 : 6, 8, 0) };
            Grid.SetRow(t, row);
            right.Children.Add(t);
        }
        Label("Bilgisayar", 0);
        Label("Reader", 1);

        string current = CurrentComputerKey(p);
        bool multi = p.Computers.Count > 1;
        var items = new List<(string Text, object? Value)> { ("— seçilmedi —", NoComputerKey) };
        var main = _rt.GetComputers().FirstOrDefault(c => c.Role == ComputerRole.Main && c.Stored);
        items.Add((main is null || main.Name == EventRuntime.MainMachineName ? EventRuntime.MainMachineName : $"{EventRuntime.MainMachineName} ({main.Name})", DeviceInventory.MainOwnerKey));
        // Revizyon 60: kaynak açıkça yazılır (yerel / merkezi); Web Admin'de devre dışı bilgisayar yalnızca bu noktada zaten seçiliyse görünür.
        items.AddRange(_inventory.Computers.Where(c => _inventory.IsEnabled(c.Key) || string.Equals(c.Key, current, StringComparison.OrdinalIgnoreCase))
            .Select(c => (ComputerItemText(c), (object?)c.Key)));
        if (current.StartsWith("elle:", StringComparison.Ordinal)) items.Add((current[5..] + " (elle)", current));
        var combo = FormDialog.NewCombo(items, current);
        combo.Tag = "pc:" + p.Point.Id;
        combo.IsEnabled = !_rt.ReadOnly && !multi;
        Grid.SetColumn(combo, 1);
        right.Children.Add(combo);

        // Reader açılır listesi (çoklu seçim): yalnızca seçilen bilgisayarın envanter reader'ları + bağı tanımlanmamış reader'lar.
        var uses = _rt.InventoryReaderUses();
        string pcName = p.Computers.Count > 0 ? p.Computers[0].Computer.Name : "";
        var checks = new List<(InventoryReader Reader, CheckBox Check)>();
        var list = new StackPanel { Margin = new Thickness(8) };
        bool readerChoice = current.Length > 0 && !current.StartsWith("elle:", StringComparison.Ordinal) && !multi;
        if (readerChoice)
        {
            foreach (var inv in _inventory.ReadersFor(current))
            {
                bool here = uses.TryGetValue(inv.Key, out var use) && use.PointId == p.Point.Id && string.Equals(use.ComputerName.Trim(), pcName.Trim(), StringComparison.OrdinalIgnoreCase);
                bool elsewhere = use is not null && !here;
                bool direct = inv.Link != DeviceLink.ViaComputer;
                // Revizyon 60: Web Admin'de devre dışı reader yeni seçimde kullanılamaz; bu noktada zaten seçiliyse işaretli kalır (kaldırılabilir).
                bool off = !_inventory.IsEnabled(inv.Key);
                string ip = inv.Ip.Trim();
                string extra = elsewhere ? " — " + use!.Text : direct ? " — doğrudan ağ (henüz desteklenmiyor)" : off ? " — devre dışı (Web Admin)"
                    : ip.Length > 0 ? "   " + ip + (inv.Port > 0 ? ":" + inv.Port : "") : "";
                var check = new CheckBox
                {
                    Content = inv.Name + extra, IsChecked = here, IsEnabled = !elsewhere && !direct && (!off || here) && !_rt.ReadOnly, Margin = new Thickness(0, 2, 0, 2),
                    Foreground = Theme.Brush(elsewhere || direct || off ? "MutedBrush" : "TextBrush"), Tag = "reader:" + inv.Key,
                    ToolTip = DeviceInventory.IsCentralKey(inv.Key) ? "Kaynak: merkezi envanter (Web Admin) — salt okunur" : "Kaynak: yerel envanter (bu bilgisayar)",
                };
                checks.Add((inv, check));
                list.Children.Add(check);
            }
            if (checks.Count == 0) list.Children.Add(new TextBlock { Text = "Bu bilgisayara bağlı reader yok (envanter).", Foreground = Theme.Brush("MutedBrush") });
        }
        string Selected() => checks.Where(x => x.Check.IsChecked == true).Select(x => x.Reader.Name) is var names && names.Any() ? string.Join(", ", names) : "— seçilmedi —";
        var button = new ToggleButton
        {
            Content = readerChoice ? Selected() : multi ? "birden çok bilgisayar" : current.Length == 0 ? "önce bilgisayar seçin" : "Reader Yönetimi'nden",
            HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0),
            IsEnabled = readerChoice && !_rt.ReadOnly, Tag = "readers:" + p.Point.Id, Template = DropButtonTemplate.Value,
            Foreground = Theme.Brush(readerChoice ? "TextBrush" : "MutedBrush"),
        };
        var popup = new Popup
        {
            PlacementTarget = button, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true,
            Child = new Border
            {
                Background = Theme.Brush("PanelBrush"), BorderBrush = Theme.Brush("AccentBrush"), BorderThickness = new Thickness(1), MinWidth = 250,
                Child = new ScrollViewer { Content = list, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            },
        };
        button.Checked += (_, _) => popup.IsOpen = true;
        var before = checks.Where(x => x.Check.IsChecked == true).Select(x => x.Reader.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        void ApplyReaders()
        {
            button.IsChecked = false;
            var now = checks.Where(x => x.Check.IsChecked == true).Select(x => x.Reader).ToList();
            if (now.Select(r => r.Key).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(before)) return;
            var pc = current == DeviceInventory.MainOwnerKey ? null : _inventory.Computer(current);
            Act("reader seçimi", () => _rt.AssignInventoryDevices(p.Point.Id, pc, now));
        }
        popup.Closed += (_, _) => ApplyReaders();
        foreach (var (_, check) in checks)
        {
            check.Checked += (_, _) => button.Content = Selected();
            check.Unchecked += (_, _) => button.Content = Selected();
        }
        var readerCell = new Grid();
        readerCell.Children.Add(button);
        readerCell.Children.Add(popup);
        Grid.SetRow(readerCell, 1);
        Grid.SetColumn(readerCell, 1);
        right.Children.Add(readerCell);

        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedValue is not string key || key == current) return;
            ChangePointComputer(p, current, key);
        };

        var shared = _rt.SharedDeviceCandidates(race.Id, p.Point.Id);
        if (shared.Count > 0)
        {
            var link = Tagged(Small("Başka mesafenin cihazlarını kullan…", () => UseShared(race, p.Point, shared)), "shared:" + p.Point.Id);
            link.Margin = new Thickness(0, 6, 0, 0);
            link.IsEnabled = !_rt.ReadOnly;
            Grid.SetRow(link, 2);
            Grid.SetColumn(link, 1);
            right.Children.Add(link);
        }
        grid.Children.Add(right);
        card.Child = grid;
        _pointCards.TryAdd(p.Point.Id, new PointCard
        {
            Point = p.Point, Computer = combo, ReaderButton = button, Readers = checks, Summary = summary, Status = status, ApplyReaders = ApplyReaders,
        });
        return card;
    }

    /// <summary>Revizyon 60: bilgisayar açılır listesindeki metin — ad, kaynak ("merkezi" / yerel), Web Admin'de devre dışıysa işaret.</summary>
    private string ComputerItemText(InventoryComputer c) =>
        c.Name + (DeviceInventory.IsCentralKey(c.Key) ? "  · merkezi" : "") + (_inventory!.IsEnabled(c.Key) ? "" : " (devre dışı)");

    /// <summary>Noktanın bilgisayar seçimi değişti: eski bilgisayarın bu noktadaki envanter reader'ları kaldırılır (sorulur), yeni bilgisayar noktaya bağlanır.</summary>
    private void ChangePointComputer(PointDevices p, string oldKey, string newKey)
    {
        var old = p.Computers.Count > 0 ? p.Computers[0] : null;
        if (old is not null && old.Readers.Count > 0
            && !Ask($"\"{p.Point.Name}\" noktasında \"{old.Computer.Name}\" bilgisayarının {old.Readers.Count} reader'ı bu noktadan kaldırılacak. Devam edilsin mi?"))
        {
            Reload();
            return;
        }
        Act("bilgisayar seçimi", () =>
        {
            if (old is not null) _rt.ClearPointComputer(p.Point.Id, old.Computer.Name);
            if (newKey.Length == 0) return;
            var pc = newKey == DeviceInventory.MainOwnerKey ? null : _inventory!.Computer(newKey);
            _rt.AssignInventoryDevices(p.Point.Id, pc, []);
        });
        _ = oldKey;
    }

    /// <summary>Seçilen cihaz özeti: bilgisayar · reader'lar (IP ya da "IP yok"), elle eklenmiş / dosya kaynakları, test sonucu.</summary>
    private string DeviceSummary(PointDevices p, bool sim)
    {
        var parts = new List<string>();
        foreach (var pc in p.Computers)
        {
            string readers = pc.Readers.Count == 0 ? "reader yok" : string.Join(", ", pc.Readers.Select(r => r.Config.Name + ReaderState(r, sim)));
            string check = _computerChecks.TryGetValue(pc.Computer.Name, out var c) ? $" ({c.Message})" : "";
            // Adres: IP ya da bağlantı kimliği (ör. AnyDesk; DeviceId). Envanter kimliği ("envanter:PC04") gösterilmez.
            string id = pc.Computer.DeviceId.Trim();
            string shown = pc.Computer.Ip.Trim().Length > 0 ? pc.Computer.Ip.Trim()
                : id.Length > 0 && !id.StartsWith(EventRuntime.InventoryReaderPrefix, StringComparison.OrdinalIgnoreCase) ? id : "";
            string address = shown.Length > 0 ? $" [{shown}]" : "";
            parts.Add($"{pc.Computer.Name}{address}{check}: {readers}");
        }
        if (p.NoComputer.Count > 0) parts.Add("bilgisayarı belirtilmemiş: " + string.Join(", ", p.NoComputer.Select(r => r.Config.Name)));
        if (p.FileSources > 0) parts.Add($"dosya kaynağı {p.FileSources}");
        return parts.Count == 0 ? "Cihaz seçilmedi." : string.Join("  ·  ", parts);
    }

    private string ReaderState(ReaderRuntime r, bool sim)
    {
        var cfg = r.Config;
        string addr = sim ? "" : EventRuntime.HasNoAddress(cfg) ? " (IP yok)" : $" ({cfg.Host}:{cfg.Port})";
        string state = r.State == ConnectionState.Connected ? (sim ? " · bağlı (simülasyon)" : " · bağlı") : "";
        string test = _readerChecks.TryGetValue(cfg.Name, out var check) ? " · test: " + check.Message : "";
        return addr + state + test;
    }

    // ---- tanılama erişimi (Revizyon 46)

    internal IReadOnlyList<string> PointComputerOptions(int pointId) =>
        [.. _pointCards[pointId].Computer.Items.OfType<KeyValuePair<string, object?>>().Select(x => x.Key)];

    internal string PointComputerText(int pointId) =>
        _pointCards[pointId].Computer.SelectedItem is KeyValuePair<string, object?> kv ? kv.Key : "";

    internal void SelectPointComputer(int pointId, string key) => _pointCards[pointId].Computer.SelectedValue = key;

    internal IReadOnlyList<(string Key, string Text, bool Enabled, bool Checked)> PointReaderOptions(int pointId) =>
        [.. _pointCards[pointId].Readers.Select(x => (x.Reader.Key, x.Check.Content?.ToString() ?? "", x.Check.IsEnabled, x.Check.IsChecked == true))];

    internal string PointReaderText(int pointId) => _pointCards[pointId].ReaderButton.Content?.ToString() ?? "";

    internal bool PointReaderEnabled(int pointId) => _pointCards[pointId].ReaderButton.IsEnabled;

    internal string PointSummary(int pointId) => _pointCards[pointId].Summary.Text + " | " + _pointCards[pointId].Status.Text;

    /// <summary>Tanılama: reader açılır listesinde işaretleri ayarlar ve liste kapanmış gibi uygular.</summary>
    internal bool SetPointReaders(int pointId, params string[] keys)
    {
        var card = _pointCards[pointId];
        foreach (var (reader, check) in card.Readers)
        {
            bool want = keys.Contains(reader.Key, StringComparer.OrdinalIgnoreCase);
            if (want && !check.IsEnabled) return false;
            if (check.IsEnabled) check.IsChecked = want;
        }
        card.ApplyReaders();
        return true;
    }

    private UIElement ReaderLine(ReaderRuntime r, bool sim, double indent)
    {
        var line = new DockPanel { Margin = new Thickness(indent, 3, 0, 0) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(Tagged(IconButton(GlyphDelete, "Reader kaydını sil (ham okuması olan reader silinmez)", () => DeleteReaderAsk(r)), "reader-delete:" + r.Config.Id));
        foreach (Button b in actions.Children) b.IsEnabled = !_rt.ReadOnly;
        DockPanel.SetDock(actions, Dock.Right);
        line.Children.Add(actions);
        var cfg = r.Config;
        var light = _rt.GetReaderLight(r);
        string state = light.Text;
        string test = _readerChecks.TryGetValue(cfg.Name, out var check) ? " · Test: " + check.Message : "";
        line.Children.Add(new TextBlock
        {
            Text = $"• {cfg.Name} — {(sim ? "simülatör" : EventRuntime.HasNoAddress(cfg) ? "IP tanımlanmadı" : $"{cfg.Host}:{cfg.Port}")}{(cfg.Enabled ? "" : " · devre dışı")} · {state}{test}",
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
            Foreground = OpsStatus.TextBrush(OpsStatus.LightBrush(light.Color)),
        });
        return line;
    }

    private static TextBlock ProblemText(string text) => new()
    {
        Text = "● " + text, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Brush("RedBrush"), Margin = new Thickness(14, 4, 0, 0), FontSize = 12,
    };

    private Button IconButton(string glyph, string tip, Action click)
    {
        var b = Small(glyph, click);
        b.FontFamily = new FontFamily("Segoe MDL2 Assets");
        b.ToolTip = tip;
        b.Padding = new Thickness(7, 3, 7, 3);
        return b;
    }

    private static Button Tagged(Button b, string tag)
    {
        b.Tag = tag;
        return b;
    }

    private Button Small(string text, Action click, bool primary = false)
    {
        var b = Btn(text, click, primary);
        b.Padding = new Thickness(10, 3, 10, 3);
        b.MinWidth = 0;
        b.Margin = new Thickness(6, 0, 0, 0);
        return b;
    }

    private Border Card() => new()
    {
        Background = Theme.Brush("PanelBrush"), BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
        Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 10, 0, 0),
    };

    private void DeleteReaderAsk(ReaderRuntime r)
    {
        var races = _rt.RacesUsingPoint(r.Config.PointId);
        string shared = races.Count > 1 ? $"\n\nBu reader ortak noktada: {string.Join(", ", races)} mesafelerinin hepsinden kalkar." : "";
        if (!FormDialog.Confirm(this, $"\"{r.Config.Name}\" reader kaydı silinsin mi? (Ham okuması olan reader silinmez.){shared}")) return;
        Act("reader silme", () =>
        {
            if (!_rt.DeleteReader(r.Config.Id)) throw new InvalidOperationException($"\"{r.Config.Name}\" silinmedi: bu reader'ın kayıtlı ham okumaları var (ham okumalar silinmez).");
        });
    }

    /// <summary>Başka mesafede kurulmuş cihazları bu noktada kullan (aynı fiziksel nokta olur; yeni kayıt açılmaz).</summary>
    private void UseShared(Race race, TimingPoint point, IReadOnlyList<SharedDeviceCandidate> candidates)
    {
        var d = new FormDialog($"{race.Name} — {point.Name}: Ortak Cihaz Kullan", this, 520, "Kaydet");
        var combo = d.AddCombo("Hangi noktanın bilgisayar ve reader'ları kullanılsın?", candidates.Select((c, i) => (c.Text, (object?)i)), 0);
        d.AddNote($"\"{point.Name}\" yerine seçilen fiziksel nokta kullanılır; bu mesafedeki metre aynen kalır. Yeni bilgisayar / reader kaydı açılmaz.");
        d.Validate = () =>
        {
            if (combo.SelectedValue is not int i) return "Bir seçim yapın.";
            try
            {
                _rt.UseSharedDevices(race.Id, point.Id, candidates[i].SourcePointId);
                return null;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return ex.Message;
            }
        };
        if (d.ShowDialog() == true)
        {
            Vm.RefreshAllCourses();
            Reload();
        }
    }

    // ===================================================================== 6) zamanlama

    private sealed class TimingRow
    {
        public required Race Race;
        public required ComboBox LapType, SplitBase;
        public required TextBox Window, MaxLap, LapDistance;
        public required DurationBoxes MinLap;   // Revizyon 42: En Kısa Geçerli Derece
    }

    private readonly List<TimingRow> _timingRows = [];

    private UIElement TimingPage()
    {
        var panel = new StackPanel();
        panel.Children.Add(StatusLine(_rt.GetSetupSummary().Of(SetupStep.Timing)));
        _timingRows.Clear();
        var general = new DockPanel { Margin = new Thickness(0, 8, 0, 6), LastChildFill = false };
        general.Children.Add(new TextBlock { Text = "Yarışın genel Start Geçiş Penceresi (dd:ss):", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        var generalBox = new TextBox { Text = EventRuntime.StartWindowText(_rt.StartWindowSeconds), Width = 80, FontFamily = new FontFamily("Consolas") };
        general.Children.Add(generalBox);
        general.Children.Add(Small("Genel Pencereyi Kaydet", () =>
        {
            if (!EventRuntime.TryParseStartWindow(generalBox.Text, out int s))
            {
                FormDialog.Error(this, "Start Geçiş Penceresi dakika:saniye olmalı (ör. 15:00); 00:01 ile 360:00 arası.");
                return;
            }
            bool approve = false;
            if (_rt.ResultsFinal && s != _rt.StartWindowSeconds)
            {
                if (!FormDialog.Confirm(this, "Sonuçlar KESİNLEŞTİRİLMİŞ. Start Geçiş Penceresi değişirse Mat Time ve geçiş süreleri değişebilir. Onaylıyor musunuz?")) return;
                approve = true;
            }
            Act("Start Geçiş Penceresi", () => _rt.SetStartWindow(s, approve));
        }));
        panel.Children.Add(general);

        var races = _rt.Engine.Races.ToList();
        if (races.Count == 0)
        {
            panel.Children.Add(Note("Önce 4. adımda mesafe tanımlayın."));
            return panel;
        }
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        string[] heads = ["MESAFE", "ARA SÜRE GÖSTERİMİ", "BAŞLANGIÇ", "START PENCERESİ (boş = genel)"];
        double[] widths = [150, 190, 200, 190];
        for (int i = 0; i < heads.Length; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths[i]) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < heads.Length; i++) Place(grid, new TextBlock { Text = heads[i], FontSize = 11, Foreground = Theme.Brush("MutedBrush"), Margin = new Thickness(0, 0, 8, 4) }, 0, i);
        var advanced = new StackPanel();
        foreach (var r in races)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var lt = FormDialog.NewCombo([("Cumulative (birikimli)", (object?)LapType.Cumulative), ("Lap Time (etap)", LapType.LapTime)], r.LapType);
            // Revizyon 85: kontrol noktası dereceleri her zaman resmi starttan (Gun); seçenek bilgi amaçlı.
            var sb = FormDialog.NewCombo([("Gun (resmi start)", (object?)SplitBase.Gun)], SplitBase.Gun);
            sb.IsEnabled = false;
            sb.ToolTip = "START, ara noktalar ve FINISH resmi yarış başlangıcından hesaplanır. Mat Time ayrıca hesaplanır.";
            ToolTipService.SetShowOnDisabled(sb, true);
            var win = new TextBox { Text = r.StartWindowSeconds > 0 ? EventRuntime.StartWindowText(r.StartWindowSeconds) : "", FontFamily = new FontFamily("Consolas") };
            Place(grid, new TextBlock { Text = r.Name, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold }, row, 0);
            Place(grid, lt, row, 1);
            Place(grid, sb, row, 2);
            Place(grid, win, row, 3);
            var min = new DurationBoxes(r.MinLapSeconds, boxWidth: 44);
            var max = new TextBox { Text = DistanceEditorWindow.DurationText(r.MaxLapSeconds), Width = 90, FontFamily = new FontFamily("Consolas") };
            var lapD = new TextBox { Text = r.LapDistanceM > 0 ? MetreInput.Text(r.LapDistanceM) : "0", Width = 90, FontFamily = new FontFamily("Consolas"), ToolTip = "Tur uzunluğu, metre (ör. 400 ya da 1500,5); 0 = kullanılmıyor" };
            var adv = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            adv.Children.Add(new TextBlock { Text = r.Name, Width = 150, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            adv.Children.Add(Labeled("En Kısa Geçerli Derece", min));
            adv.Children.Add(Labeled("Max Lap (ss:dd:sn)", max));
            adv.Children.Add(Labeled("Tur uzunluğu (m)", lapD));
            advanced.Children.Add(adv);
            _timingRows.Add(new TimingRow { Race = r, LapType = lt, SplitBase = sb, Window = win, MinLap = min, MaxLap = max, LapDistance = lapD });
        }
        panel.Children.Add(grid);
        var expander = new Expander
        {
            Header = "Gelişmiş ayarlar (En Kısa Geçerli Derece, Max Lap Time, Tur uzunluğu)", Content = advanced, Margin = new Thickness(0, 10, 0, 0), IsExpanded = false,
            Foreground = Theme.Brush("TextBrush"),
        };
        panel.Children.Add(expander);
        var save = Btn("Zamanlama Ayarlarını Kaydet", SaveTiming, primary: true);
        save.HorizontalAlignment = HorizontalAlignment.Left;
        save.Margin = new Thickness(0, 12, 0, 0);
        save.IsEnabled = !_rt.ReadOnly;
        panel.Children.Add(save);
        panel.Children.Add(Note("• Start Geçiş Penceresi varsayılanı yeni yarışta 15:00'dir ve mesafe başına ayrı değer verilebilir (boş = genel değer).\n" +
                                "• Değerler mesafe uzunluğundan otomatik üretilmez. En Kısa Geçerli Derece (Min Lap Time) Saat / Dakika / Saniye olarak girilir; 00:00:00 = kontrol kapalı. Ortak Start/Finish halısında zorunludur (mevcut kural).\n" +
                                "• Grup bazında ayrı zamanlama ayarı sonuç motorunda desteklenmiyor; ayarlar mesafe başınadır."));
        return panel;
    }

    private static FrameworkElement Labeled(string label, FrameworkElement control)
    {
        var s = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
        s.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = Theme.Brush("MutedBrush"), Margin = new Thickness(0, 0, 0, 2) });
        s.Children.Add(control);
        return s;
    }

    private static void Place(Grid grid, UIElement e, int row, int col)
    {
        if (e is FrameworkElement fe) fe.Margin = new Thickness(0, 2, 8, 2);
        Grid.SetRow(e, row);
        Grid.SetColumn(e, col);
        grid.Children.Add(e);
    }

    private void SaveTiming()
    {
        var updates = new List<Race>();
        foreach (var row in _timingRows)
        {
            var r = row.Race;
            int window = 0;
            if (row.Window.Text.Trim().Length > 0 && !EventRuntime.TryParseStartWindow(row.Window.Text, out window))
            {
                SetMessage($"{r.Name}: Start Geçiş Penceresi dakika:saniye olmalı (ör. 30:00) ya da boş (genel değer).", error: true);
                return;
            }
            if (!row.MinLap.TryGetSeconds(out int min, out string? minError))
            {
                SetMessage($"{r.Name}: En Kısa Geçerli Derece — {minError}", error: true);
                return;
            }
            if (!DistanceEditorWindow.TryParseDuration(row.MaxLap.Text, out int max))
            {
                SetMessage($"{r.Name}: Max Lap Time ss:dd:sn biçiminde olmalı (ör. 01:30:00).", error: true);
                return;
            }
            if (min > 0 && max > 0 && max <= min)
            {
                SetMessage($"{r.Name}: Max Lap Time, Min Lap Time'dan büyük olmalı.", error: true);
                return;
            }
            string lapText = row.LapDistance.Text.Trim();
            if (!MetreInput.TryParse(lapText == "0" ? "" : lapText, out double lapD))
            {
                SetMessage($"{r.Name}: Tur uzunluğu metre olmalı (ör. 400 ya da 1500,5; 0 = kullanılmıyor).", error: true);
                return;
            }
            var updated = r with
            {
                LapType = row.LapType.SelectedValue is LapType lt ? lt : LapType.Cumulative,
                SplitBase = row.SplitBase.SelectedValue is SplitBase sb ? sb : SplitBase.Gun,
                StartWindowSeconds = window, MinLapSeconds = min, MaxLapSeconds = max, LapDistanceM = lapD,
            };
            if (updated != r) updates.Add(updated);
        }
        if (updates.Count == 0)
        {
            SetMessage("Değişiklik yok.");
            return;
        }
        bool approve = false;
        if (_rt.ResultsFinal)
        {
            if (!FormDialog.Confirm(this, "Sonuçlar KESİNLEŞTİRİLMİŞ. Zamanlama ayarları değişirse görünen ara süreler ve Mat Time değişebilir. Ham okumalar değişmez. Onaylıyor musunuz?")) return;
            approve = true;
        }
        try
        {
            foreach (var u in updates) _rt.SaveRace(u, approve);
            Vm.RefreshAllCourses();
            Reload();
            SetMessage($"Zamanlama ayarları kaydedildi ({updates.Count} mesafe).", ok: true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            Reload();
            SetMessage(ex.Message, error: true);
        }
    }

    // ===================================================================== 7) ödül kuralları

    private sealed class AwardRow
    {
        public required Race Race;
        public required TextBox Overall, Male, Female, Age, Group, Reserve;
        public required CheckBox None;   // Revizyon 43-C: açık seçim "Ödül yok" (tüm sayılar 0 olan kural)
        public required ComboBox Basis;
    }

    private readonly List<AwardRow> _awardRows = [];

    private UIElement AwardsPage()
    {
        var panel = new StackPanel();
        panel.Children.Add(StatusLine(_rt.GetSetupSummary().Of(SetupStep.Awards)));
        _awardRows.Clear();
        var races = _rt.Engine.Races.ToList();
        if (races.Count == 0)
        {
            panel.Children.Add(Note("Önce 4. adımda mesafe tanımlayın."));
            return panel;
        }
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        string[] heads = ["MESAFE", "ÖDÜL YOK", "GENEL", "ERKEK", "KADIN", "YAŞ KAT.", "GRUP", "YEDEK", "SIRALAMA", "DURUM"];
        double[] widths = [120, 75, 60, 60, 60, 64, 60, 60, 96, 140];
        foreach (double w in widths) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < heads.Length; i++) Place(grid, new TextBlock { Text = heads[i], FontSize = 11, Foreground = Theme.Brush("MutedBrush") }, 0, i);
        foreach (var r in races)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var rule = _rt.GetAwardRules(r.Id);
            TextBox N(int? v) => new() { Text = v?.ToString(CultureInfo.InvariantCulture) ?? "", FontFamily = new FontFamily("Consolas") };
            var ar = new AwardRow
            {
                Race = r, Overall = N(rule?.Overall), Male = N(rule?.Male), Female = N(rule?.Female), Age = N(rule?.AgeCategory), Group = N(rule?.Group), Reserve = N(rule?.Reserve),
                Basis = FormDialog.NewCombo([("Gun", (object?)false), ("Mat", true)], _rt.AwardOnMat(r.Id)),
                None = new CheckBox
                {
                    IsChecked = rule is { Overall: 0, Male: 0, Female: 0, AgeCategory: 0, Group: 0, Reserve: 0 }, VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = "Bu mesafede ödül verilmeyecek (açık seçim; tüm sayılar 0 kaydedilir).",
                },
            };
            var numbers = new[] { ar.Overall, ar.Male, ar.Female, ar.Age, ar.Group, ar.Reserve };
            void SyncNone()
            {
                bool none = ar.None.IsChecked == true;
                foreach (var b in numbers)
                {
                    if (none) b.Text = "0";
                    b.IsEnabled = !none && !_rt.ReadOnly;
                }
            }
            ar.None.Checked += (_, _) => SyncNone();
            ar.None.Unchecked += (_, _) => SyncNone();
            SyncNone();
            Place(grid, new TextBlock { Text = r.Name, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }, row, 0);
            Place(grid, ar.None, row, 1);
            Place(grid, ar.Overall, row, 2);
            Place(grid, ar.Male, row, 3);
            Place(grid, ar.Female, row, 4);
            Place(grid, ar.Age, row, 5);
            Place(grid, ar.Group, row, 6);
            Place(grid, ar.Reserve, row, 7);
            Place(grid, ar.Basis, row, 8);
            Place(grid, new TextBlock
            {
                Text = rule is null ? "Seçim yapılmadı" : ar.None.IsChecked == true ? "Ödül yok" : "Tanımlı", ToolTip = rule is null ? null : $"Kaydeden: {rule.UpdatedBy}", VerticalAlignment = VerticalAlignment.Center,
                Foreground = Theme.Brush(rule is null ? "RedBrush" : "GreenBrush"),
            }, row, 9);
            _awardRows.Add(ar);
        }
        panel.Children.Add(grid);
        var save = Btn("Ödül Kurallarını Kaydet", SaveAwards, primary: true);
        save.HorizontalAlignment = HorizontalAlignment.Left;
        save.Margin = new Thickness(0, 12, 0, 0);
        save.IsEnabled = !_rt.ReadOnly;
        panel.Children.Add(save);
        panel.Children.Add(Note("• Her mesafe için açık seçim zorunludur: ödül sayılarını girin ya da \"Ödül yok\" işaretleyin. Seçim yapılmayan mesafe (kırmızı) kurulumu engeller.\n" +
                                "• Sayılar her klasmanda ödül verilen sporcu sayısıdır (0 = bu klasmanda ödül yok). Satırı tamamen boş bırakılan mesafenin kuralı tanımlanmamış kalır.\n" +
                                "• Toplu Derece ödül koruması bu kuralları kullanır; kural tanımlanmamış mesafede toplu derece hesaplanamaz (korumasız işlem yapılmaz).\n" +
                                "• Sıralama (Gun / Mat) kural bilgisi olarak saklanır; koruma güvenli olması için her iki sıralamada da uygulanır (mevcut kural)."));
        return panel;
    }

    private void SaveAwards()
    {
        var plans = new List<(AwardRow Row, AwardRules? Rules)>();
        foreach (var row in _awardRows)
        {
            var boxes = new[] { row.Overall, row.Male, row.Female, row.Age, row.Group, row.Reserve };
            if (boxes.All(b => b.Text.Trim().Length == 0))
            {
                plans.Add((row, null));
                continue;
            }
            var values = new int[boxes.Length];
            for (int i = 0; i < boxes.Length; i++)
            {
                string t = boxes[i].Text.Trim();
                if (t.Length == 0) values[i] = 0;
                else if (!int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out values[i]) || values[i] > 10000)
                {
                    SetMessage($"{row.Race.Name}: ödül sayıları 0 ya da pozitif tam sayı olmalı.", error: true);
                    return;
                }
            }
            plans.Add((row, new AwardRules(row.Race.Id, values[0], values[1], values[2], values[3], values[4], values[5])));
        }
        try
        {
            int saved = 0;
            foreach (var (row, rules) in plans)
            {
                if (rules is not null)
                {
                    var current = _rt.GetAwardRules(row.Race.Id);
                    if (current is null || current with { UpdatedUtc = default, UpdatedBy = "" } != rules)
                    {
                        _rt.SaveAwardRules(rules);
                        saved++;
                    }
                }
                if (rules is not null || _rt.GetAwardRules(row.Race.Id) is not null) _rt.SetAwardBasis(row.Race.Id, row.Basis.SelectedValue is true);
            }
            Reload();
            SetMessage(saved > 0 ? $"Ödül kuralları kaydedildi ({saved} mesafe)." : "Ödül kurallarında değişiklik yok.", ok: true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetMessage(ex.Message, error: true);
        }
    }

    // ===================================================================== 8) özet

    private sealed record SummaryRow(SetupStep Step, string Title, string Status, string Importance, string Detail);

    private UIElement SummaryPage()
    {
        var s = _rt.GetSetupSummary();
        var panel = new StackPanel();
        var tiles = new WrapPanel();
        void T(string label, int n, bool warn = false)
        {
            tiles.Children.Add(Tile(label, out var v, 128));
            SetTile(v, n, warn);
        }
        tiles.Children.Add(Tile("Yarış", out var name, 260));
        name.Text = _rt.Name;
        name.FontSize = 15;
        T("Sporcu", s.Athletes);
        T("Mesafe", s.Races);
        T("Kontrol noktası (TP)", s.Checkpoints);
        T("Bilgisayar", s.Computers);
        T("Reader", s.Readers);
        tiles.Children.Add(Tile("Bağlı reader", out var conn, 128));
        conn.Text = s.Readers == 0 ? "—" : $"{s.ConnectedReaders} / {s.Readers}";
        tiles.Children.Add(Tile("Start penceresi", out var win, 128));
        win.Text = s.StartWindow;
        panel.Children.Add(tiles);

        var rows = s.Items.Select(i => new SummaryRow(i.Step, i.Title, EventRuntime.StatusText(i.Status), i.Critical ? "Zorunlu" : "İsteğe bağlı", i.Detail)).ToList();
        var grid = NewGrid();
        grid.Columns.Add(Col("ADIM", nameof(SummaryRow.Title), 190));
        grid.Columns.Add(Col("DURUM", nameof(SummaryRow.Status), 150));
        grid.Columns.Add(Col("ÖNEM", nameof(SummaryRow.Importance), 100));
        var detail = Col("AYRINTI", nameof(SummaryRow.Detail), double.NaN);
        detail.ElementStyle = new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap) } };
        grid.Columns.Add(detail);
        GridLook.Apply(grid);
        grid.ItemsSource = rows;
        grid.RowHeight = double.NaN;   // ayrıntı metni sarılır; sabit 24 px satır metni kırpıyordu
        grid.MinRowHeight = 24;
        grid.MaxHeight = 360;
        grid.MouseDoubleClick += (_, _) => { if (grid.SelectedItem is SummaryRow r) Go(r.Step); };
        panel.Children.Add(grid);
        var row = Buttons(panel);
        row.Children.Add(Btn("Seçili Adımı Düzenle", () => { if (grid.SelectedItem is SummaryRow r) Go(r.Step); }));

        if (s.Blocking.Count > 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "Kurulumu tamamlamak için zorunlu eksikler:\n" + string.Join("\n", s.Blocking.Select(b => $"• {b.Title}: {b.Detail}")),
                Foreground = Theme.Brush("RedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
            });
        }
        else
        {
            panel.Children.Add(new TextBlock
            {
                Text = "Zorunlu eksik yok; kurulum tamamlanabilir." + (s.Items.Any(i => i.Status != SetupStatus.Done) ? " İsteğe bağlı eksikler ve uyarılar yukarıda; daha sonra tamamlanabilir." : ""),
                Foreground = Theme.Brush("GreenBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
            });
        }
        panel.Children.Add(Note((s.Offline ? "• Çevrimdışı kurulum: reader bağlantısının olmaması kritik hata değildir; reader'lar yarış günü bağlanır.\n" : "") +
                                "• \"Kurulumu Tamamla ve Yarışı Aç\" resmi start VERMEZ, saati başlatmaz ve reader'lara bağlanmaz. Resmi start yarış günü Manuel Start ile verilir.\n" +
                                "• Bu özet daha sonra Veri → Yarış Kurulumu / Kurulum Özeti ile yeniden açılabilir. Reader Yönetimi, Mesafe Düzenle ve Veri Yönetimi aynı verileri kullanır."));
        return panel;
    }

    // ===================================================================== ortak

    private static StackPanel Buttons(Panel parent)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var holder = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(holder);
        parent.Children.Add(row);
        return holder;
    }

    private static UIElement StatusLine(SetupItem item) => new TextBlock
    {
        Text = $"● {EventRuntime.StatusText(item.Status)}{(item.Critical ? " (zorunlu)" : " (isteğe bağlı)")} — {item.Detail}",
        TextWrapping = TextWrapping.Wrap, Foreground = StatusBrush(item.Status, item.Critical), Margin = new Thickness(0, 0, 0, 4),
    };

    // ===================================================================== tanılama

    internal string PageText() => string.Join("\n", Texts(_page).Where(t => t.Length > 0));

    /// <summary>Revizyon 44 tanılama: Reader adımındaki mesafe kutuları (Tag "race:Id") ve açık / kapalı durumu.</summary>
    internal IReadOnlyList<(string Tag, bool Expanded)> RaceBoxes() =>
        [.. Descendants<Expander>(_page).Where(x => x.Tag is string t && t.StartsWith("race:", StringComparison.Ordinal)).Select(x => ((string)x.Tag, x.IsExpanded))];

    internal IReadOnlyList<string> StepTexts() =>
        [.. _stepList.Items.OfType<ListBoxItem>().Select(i => string.Join(" ", Texts(i).Where(t => t.Length > 0)))];

    internal IReadOnlyList<string> PageButtons() =>
        [.. Descendants<Button>(_page).Where(b => b.IsVisible).Select(b => b.Content?.ToString() ?? "")];

    internal IReadOnlyList<string> BottomButtons() =>
        [.. new[] { _back, _next, _complete }.Where(b => b.Visibility == Visibility.Visible).Select(b => b.Content?.ToString() ?? "")];

    /// <summary>Revizyon 46 tanılama: sayfadaki nokta kartlarının Bilgisayar açılır listeleri (Tag "pc:Id"; ortak nokta her mesafe kutusunda ayrı kart).</summary>
    internal int PointComboCount() => Descendants<ComboBox>(_page).Count(c => c.Tag is string t && t.StartsWith("pc:", StringComparison.Ordinal));

    internal string MessageText => _message.Text;

    /// <summary>Revizyon 43-C tanılama: İleri / Tamamla etkinliği, kırmızı neden metni ve sol listede seçilebilir adımlar.</summary>
    internal bool NextEnabled => _next.IsEnabled;

    internal bool CompleteEnabled => _complete.IsEnabled;

    internal string GateText => _gate.Visibility == Visibility.Visible ? _gate.Text : "";

    internal IReadOnlyList<bool> StepEnabled() => [.. _stepList.Items.OfType<ListBoxItem>().Select(i => i.IsEnabled)];

    /// <summary>Tanılama: veri dışarıdan değişti — adım durumlarını ve düğmeleri yeniden hesapla.</summary>
    internal void RefreshForDiagnostics() => Reload();

    /// <summary>Revizyon 43 tanılama: Mesafeler tablosunun sütun başlıkları ve satırları.</summary>
    internal IReadOnlyList<string> DistanceHeaders() => _distanceGrid is { } g ? [.. g.Columns.Select(c => c.Header?.ToString() ?? "")] : [];

    internal IReadOnlyList<RaceRow> DistanceGridRows() => _distanceGrid?.ItemsSource as IReadOnlyList<RaceRow> ?? [];

    internal void ClickBottom(string text)
    {
        var b = new[] { _back, _next, _complete }.First(x => (x.Content?.ToString() ?? "").StartsWith(text, StringComparison.Ordinal));
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    internal Func<string?>? RaceInfoSaveForDiagnostics => _raceInfoSave;

    internal void SetRaceInfoForDiagnostics(string name, string date, string org)
    {
        var boxes = Descendants<TextBox>(_page).ToList();
        if (boxes.Count < 3) return;
        boxes[0].Text = name;
        boxes[1].Text = date;
        boxes[2].Text = org;
    }

    private static IEnumerable<string> Texts(DependencyObject root)
    {
        if (root is TextBlock tb) yield return tb.Text;
        if (root is TextBox tx) yield return tx.Text;
        if (root is ContentControl { Content: string s }) yield return s;
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            foreach (string t in Texts(VisualTreeHelper.GetChild(root, i))) yield return t;
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var inner in Descendants<T>(child)) yield return inner;
        }
    }
}
