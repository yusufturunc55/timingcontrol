using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Ayarlar penceresi: solda kategori menüsü, sağda seçilen kategorinin ayarları.
/// Genel ayarlar bir taslak üzerinde düzenlenir; Uygula / Kaydet ile doğrulanıp yürürlüğe girer.
/// Yarışa özel ayarlar yarış dosyasına, reader'a özel ayarlar reader kaydına yazılır.
/// Henüz geliştirilmemiş bölümler pasif ve "geliştirme aşamasında" olarak gösterilir.
/// </summary>
public sealed class SettingsWindow : Window
{
    private enum Scope { General, Event, Reader, Planned, Info }

    private readonly MainViewModel _vm;
    private readonly MainWindow _main;
    private readonly ListBox _categories = new();
    private readonly ContentControl _host = new();
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
    private readonly List<(int Category, Func<string?> Commit)> _commits = [];
    private readonly List<FrameworkElement> _pages = [];
    private AppSettings _draft;
    private int _eventCooldown;
    private int _eventStartWindow;
    private readonly Dictionary<int, int> _raceCooldown = [];
    private readonly Dictionary<int, int> _pointCooldown = [];
    private StackPanel _page = new();
    private int _building;

    /// <summary>Kapanınca açılması istenen (geri yüklenmiş) yarış dosyası.</summary>
    public string? EventToOpen { get; private set; }

    private static string L(string tr, string en) => Loc.Instance.Language == "en" ? en : tr;

    private EventRuntime? Rt => _vm.Runtime;

    public SettingsWindow(MainViewModel vm, MainWindow main)
    {
        _vm = vm;
        _main = main;
        _draft = vm.Settings.Clone();
        Owner = main;
        Title = L("Ayarlar", "Settings");
        Width = 980;
        Height = 680;
        MinWidth = 820;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Theme.Brush("BgBrush");
        Foreground = Theme.Brush("TextBrush");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12.5;
        UseLayoutRounding = true;
        WindowFrame.Apply(this); // Revizyon 47: ortak özel başlık çubuğu

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(232) });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var left = new Border { Background = Theme.Brush("PanelBrush"), BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(0, 0, 1, 0), Child = _categories };
        _categories.Padding = new Thickness(8, 10, 8, 10);
        _categories.ItemContainerStyle = (Style)FindResource("CardItem");
        _categories.SelectionChanged += (_, _) =>
        {
            if (_categories.SelectedIndex >= 0 && _categories.SelectedIndex < _pages.Count) _host.Content = _pages[_categories.SelectedIndex];
        };
        Grid.SetColumn(left, 0);
        root.Children.Add(left);
        Grid.SetColumn(_host, 1);
        root.Children.Add(_host);

        var bar = new Border { Background = Theme.Brush("PanelBrush"), BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(14, 10, 14, 10) };
        var dock = new DockPanel { LastChildFill = true };
        Button MakeButton(string text, RoutedEventHandler click, bool primary = false, bool cancel = false)
        {
            var b = new Button { Content = text, MinWidth = 104, Margin = new Thickness(8, 0, 0, 0), IsCancel = cancel };
            if (primary) b.Style = (Style)FindResource("PrimaryButton");
            b.Click += click;
            DockPanel.SetDock(b, Dock.Right);
            return b;
        }
        // Sağdan sola: İptal, Uygula, Kaydet; solda Varsayılana Dön.
        dock.Children.Add(MakeButton(L("İptal", "Cancel"), (_, _) => Close(), cancel: true));
        dock.Children.Add(MakeButton(L("Uygula", "Apply"), (_, _) => Apply()));
        dock.Children.Add(MakeButton(L("Kaydet", "Save"), (_, _) => { if (Apply()) Close(); }, primary: true));
        var reset = new Button { Content = L("Varsayılana Dön", "Reset to Defaults"), MinWidth = 130, Margin = new Thickness(0, 0, 12, 0) };
        reset.Click += (_, _) => ResetCurrentCategory();
        DockPanel.SetDock(reset, Dock.Left);
        dock.Children.Add(reset);
        dock.Children.Add(_message);
        bar.Child = dock;
        Grid.SetRow(bar, 1);
        Grid.SetColumnSpan(bar, 2);
        root.Children.Add(bar);
        Content = root;

        LoadEventValues();
        BuildPages(0);
    }

    /// <summary>Tanılama: verilen kategoriyi seçer.</summary>
    public void SelectCategory(int index) => _categories.SelectedIndex = Math.Clamp(index, 0, _pages.Count - 1);

    public int CategoryCount => _pages.Count;

    private void LoadEventValues()
    {
        _raceCooldown.Clear();
        _pointCooldown.Clear();
        if (Rt is not { } rt) return;
        _eventCooldown = rt.CooldownSeconds;
        _eventStartWindow = rt.StartWindowSeconds;
        foreach (var r in rt.Engine.Races) _raceCooldown[r.Id] = r.CooldownSeconds;
        foreach (var p in rt.Engine.Points) _pointCooldown[p.Id] = p.CooldownSeconds;
    }

    // ------------------------------------------------------------------ sayfa kurma yardımcıları
    private void BuildPages(int select)
    {
        _commits.Clear();
        _pages.Clear();
        _categories.Items.Clear();
        (string Name, Action Build, bool Planned)[] categories =
        [
            (L("Genel Ayarlar", "General Settings"), BuildGeneral, false),
            (L("Zaman Biçimi", "Time Format"), BuildTime, false),
            (L("Görüntü Ayarları", "Display Settings"), BuildDisplay, false),
            (L("Reader Ayarları", "Reader Settings"), BuildReaders, false),
            (L("Lisans", "Licence"), BuildLicence, false),
            (L("Dijital Ekran", "Digital Display"), BuildDigitalDisplay, true),
            (L("SMS Gateway", "SMS Gateway"), BuildSms, true),
            (L("Merkezi Sunucu", "Cloud Server"), BuildCloud, false),
            (L("E-posta Ayarları", "Email Settings"), BuildEmail, true),
            (L("Mesaj Şablonları", "Messages Format"), BuildMessages, false),
            (L("Veritabanı ve Yedekleme", "Database & Backup"), BuildBackup, false),
        ];
        for (int i = 0; i < categories.Length; i++)
        {
            _building = i;
            _page = new StackPanel { Margin = new Thickness(22, 16, 22, 18) };
            categories[i].Build();
            _pages.Add(new ScrollViewer { Content = _page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            var item = new DockPanel();
            if (categories[i].Planned)
            {
                var tag = new TextBlock { Text = L("yakında", "soon"), FontSize = 10, Foreground = Theme.Brush("MutedBrush"), VerticalAlignment = VerticalAlignment.Center, FontStyle = FontStyles.Italic };
                DockPanel.SetDock(tag, Dock.Right);
                item.Children.Add(tag);
            }
            item.Children.Add(new TextBlock { Text = categories[i].Name, FontSize = 13, Foreground = categories[i].Planned ? Theme.Brush("MutedBrush") : Theme.Brush("TextBrush") });
            _categories.Items.Add(item);
        }
        _categories.SelectedIndex = select;
        _host.Content = _pages[select];
    }

    private void Header(string title, Scope scope)
    {
        var (text, brushKey) = scope switch
        {
            Scope.General => (L("GENEL — bu bilgisayardaki tüm yarışlar için", "GENERAL — all events on this computer"), "AccentBrush"),
            Scope.Event => (L("BU YARIŞ — yarış dosyasında saklanır", "THIS EVENT — stored in the event file"), "GreenBrush"),
            Scope.Reader => (L("READER'A ÖZEL — her reader için ayrı saklanır", "PER READER — stored separately for each reader"), "GreenBrush"),
            Scope.Planned => (L("GELİŞTİRME AŞAMASINDA — henüz çalışmıyor", "IN DEVELOPMENT — not working yet"), "AmberBrush"),
            _ => (L("BİLGİ", "INFORMATION"), "MutedBrush"),
        };
        var panel = new StackPanel { Margin = new Thickness(0, _page.Children.Count == 0 ? 0 : 22, 0, 10) };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Theme.Brush(brushKey), Margin = new Thickness(0, 3, 0, 0) });
        panel.Children.Add(new Border { Height = 1, Background = Theme.Brush("BorderBrush"), Margin = new Thickness(0, 8, 0, 0) });
        _page.Children.Add(panel);
    }

    private void Row(string label, FrameworkElement control, string? hint = null)
    {
        var grid = new Grid { Margin = new Thickness(0, 5, 0, 5) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(270) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        left.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        if (hint is not null) left.Children.Add(new TextBlock { Text = hint, Style = (Style)FindResource("Small"), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        grid.Children.Add(left);
        control.VerticalAlignment = VerticalAlignment.Center;
        if (control is TextBox or ComboBox) control.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
        _page.Children.Add(grid);
    }

    private void Note(string text) =>
        _page.Children.Add(new TextBlock { Text = text, Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 4) });

    private void AddCommit(Func<string?> commit) => _commits.Add((_building, commit));

    private void Text(string label, Func<string> get, Action<string> set, string? hint = null, Func<string, string?>? validate = null, double width = 300)
    {
        var box = new TextBox { Text = get(), Width = width };
        Row(label, box, hint);
        AddCommit(() =>
        {
            string value = box.Text.Trim();
            if (validate?.Invoke(value) is { } problem) return $"{label}: {problem}";
            set(value);
            return null;
        });
    }

    private void Int(string label, Func<int> get, Action<int> set, int min, int max, string? hint = null)
    {
        var box = new TextBox { Text = get().ToString(CultureInfo.InvariantCulture), Width = 90 };
        // Rakam dışı karakter girişi engellenir.
        box.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsAsciiDigit);
        DataObject.AddPastingHandler(box, (_, e) =>
        {
            if (e.DataObject.GetData(typeof(string)) is not string s || !s.All(char.IsAsciiDigit)) e.CancelCommand();
        });
        Row(label, box, hint);
        AddCommit(() =>
        {
            if (!int.TryParse(box.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value < min || value > max)
            {
                return L($"{label}: {min} ile {max} arasında bir sayı girin.", $"{label}: enter a number between {min} and {max}.");
            }
            set(value);
            return null;
        });
    }

    /// <summary>Revizyon 36: dakika:saniye süre kutusu (ör. 15:00).</summary>
    private void Duration(string label, Func<int> get, Action<int> set, string? hint = null)
    {
        var box = new TextBox { Text = EventRuntime.StartWindowText(get()), Width = 80, FontFamily = new FontFamily("Consolas") };
        Row(label, box, hint);
        AddCommit(() =>
        {
            if (!EventRuntime.TryParseStartWindow(box.Text, out int seconds))
            {
                return L($"{label}: dakika:saniye yazın (ör. 15:00); 00:01 ile 360:00 arası.", $"{label}: enter minutes:seconds (e.g. 15:00); 00:01 to 360:00.");
            }
            set(seconds);
            return null;
        });
    }

    private void Check(string label, Func<bool> get, Action<bool> set, string? hint = null)
    {
        var box = new CheckBox { IsChecked = get() };
        Row(label, box, hint);
        AddCommit(() =>
        {
            set(box.IsChecked == true);
            return null;
        });
    }

    private void Combo<T>(string label, IEnumerable<(string Text, T Value)> items, Func<T> get, Action<T> set, string? hint = null, double width = 300)
    {
        var combo = FormDialog.NewCombo(items.Select(i => (i.Text, (object?)i.Value)), get());
        combo.Width = width;
        Row(label, combo, hint);
        AddCommit(() =>
        {
            if (combo.SelectedValue is T value) set(value);
            return null;
        });
    }

    private void Folder(string label, Func<string?> get, Action<string?> set, string emptyText, string? hint = null)
    {
        var box = new TextBox { Text = get() ?? "", Width = 360 };
        var browse = new Button { Content = L("Seç…", "Browse…"), Margin = new Thickness(6, 0, 0, 0), Style = (Style)FindResource("MiniButton") };
        browse.Click += (_, _) =>
        {
            var dialog = new OpenFolderDialog { InitialDirectory = Directory.Exists(box.Text) ? box.Text : null };
            if (dialog.ShowDialog(this) == true) box.Text = dialog.FolderName;
        };
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(box);
        panel.Children.Add(browse);
        Row(label, panel, (hint is null ? "" : hint + " ") + L($"Boş = {emptyText}", $"Empty = {emptyText}"));
        AddCommit(() =>
        {
            string value = box.Text.Trim();
            if (value.Length == 0)
            {
                set(null);
                return null;
            }
            if (DataPaths.CheckWritableFolder(value) is { } problem) return $"{label}: {problem}";
            set(value);
            return null;
        });
    }

    /// <summary>Henüz geliştirilmemiş bir ayarı pasif (kullanılamaz) gösterir.</summary>
    private void Passive(string label, string kind = "text", string? hint = null)
    {
        FrameworkElement control = kind switch
        {
            "check" => new CheckBox { IsEnabled = false },
            "button" => new Button { Content = label, IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Left, Style = (Style)FindResource("MiniButton") },
            _ => new TextBox { IsEnabled = false, Width = 300, Text = "" },
        };
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(control);
        panel.Children.Add(new TextBlock
        {
            Text = L("geliştirme aşamasında", "in development"), FontSize = 10.5, FontStyle = FontStyles.Italic, Foreground = Theme.Brush("AmberBrush"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
        });
        Row(label, panel, hint);
        if (_page.Children[^1] is Grid g && g.Children[0] is StackPanel s) s.Opacity = 0.6;
    }

    private void ReadOnlyRow(string label, string value, bool copy = false)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new TextBlock { Text = value, FontFamily = new FontFamily("Consolas"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 430 });
        if (copy)
        {
            var b = new Button { Content = L("Kopyala", "Copy"), Style = (Style)FindResource("MiniButton"), Margin = new Thickness(10, 0, 0, 0) };
            b.Click += (_, _) => Clipboard.SetText(value);
            panel.Children.Add(b);
        }
        Row(label, panel);
    }

    private Button ActionButton(string text, Action onClick, bool enabled = true)
    {
        var b = new Button { Content = text, IsEnabled = enabled, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 8, 0) };
        b.Click += (_, _) =>
        {
            try
            {
                onClick();
            }
            catch (Exception ex)
            {
                ShowMessage(ex.Message, error: true);
            }
        };
        return b;
    }

    private void ShowMessage(string text, bool error = false)
    {
        _message.Text = text;
        _message.Foreground = Theme.Brush(error ? "RedBrush" : "GreenBrush");
    }

    private static (string, int)[] DecimalChoices() =>
    [
        (L("s:dd:ss — ondalık yok", "h:mm:ss — no decimals"), 0),
        (L("s:dd:ss.y — onda bir", "h:mm:ss.f — tenths"), 1),
        (L("s:dd:ss.yy — yüzde bir", "h:mm:ss.ff — hundredths"), 2),
    ];

    // ------------------------------------------------------------------ 1) Genel
    private void BuildGeneral()
    {
        Header(L("Genel Ayarlar", "General Settings"), Scope.General);
        Folder(L("Yarış klasörü (Base Folder)", "Race folder (Base Folder)"), () => _draft.BaseFolder, v => _draft.BaseFolder = v, L(@"varsayılan: C:\YBT", @"default: C:\YBT"),
            L("Her yarış bu klasörde kendi alt klasöründe tutulur (YBT.db, ReaderData, Export, Import, Backup). Bu klasöre yalnızca yarış klasörleri yazılır. Değişiklik program yeniden başlatılınca geçerli olur; mevcut yarışlar taşınmaz.",
              "Each race is kept in its own sub-folder here (YBT.db, ReaderData, Export, Import, Backup). Only race folders are written here. Takes effect after restart; existing races are not moved."));
        Combo(L("Dil (Language)", "Language"), [("Türkçe", "tr"), ("English", "en")], () => _draft.Language, v => _draft.Language = v);
        Int(L("Canlı geçiş listesi kayıt sayısı (LiveView Items)", "LiveView items"), () => _draft.LiveViewItems, v => _draft.LiveViewItems = v, 5, 500);
        Int(L("Tag cooldown — yeni yarışlar için varsayılan (sn)", "Tag cooldown — default for new events (s)"), () => _draft.TagCooldownSeconds, v => _draft.TagCooldownSeconds = v, 1, 3600,
            L("Aynı noktada bu süreden yakın okumalar tek geçiş sayılır. Ham chip kayıtları silinmez; yalnızca işlenmiş geçişler ve sonuç hesabı etkilenir.",
              "Reads at the same point closer than this count as one crossing. Raw chip records are never deleted; only processed crossings and results are affected."));
        Duration(L("Start Geçiş Penceresi — yeni yarışlar için varsayılan (dd:ss)", "Start window — default for new events (mm:ss)"), () => _draft.StartWindowSeconds, v => _draft.StartWindowSeconds = v,
            L("Start halısındaki okuma, her grubun resmi startından bu süre sonuna kadar başlıyorsa geçerli start sayılır. Yeni yarış bu değeri alır; mesafeye özel süre Mesafe Düzenle'de.",
              "A start-mat read counts as the start if it begins between the group's official start and the end of this window. New events take this value; per-distance times are set in Edit Distance."));
        Int(L("Veri işleme iş parçacığı (Tag Threads)", "Tag threads"), () => _draft.TagThreads, v => _draft.TagThreads = v, 1, 16,
            L("Satır çözümleme için. Diske yazma her zaman tek ve sıralıdır. Ölçüm: TEST_REPORT.md.", "For line parsing. Disk writes are always single and ordered. See TEST_REPORT.md."));
        Check(L("Salt okunur mod (Read Only)", "Read only"), () => _draft.ReadOnly, v => _draft.ReadOnly = v,
            L("Açıkken reader bağlanamaz ve hiçbir kayıt değiştirilemez; yalnız görüntüleme ve dışa aktarma.", "No reader connections and no changes; viewing and export only."));
        Check(L("Katı yükleme (Load Strict)", "Load strict"), () => _draft.LoadStrict, v => _draft.LoadStrict = v,
            L("Sporcu CSV'sinde tek bir sorun varsa (yinelenen göğüs/chip, hatalı chip, boş mesafe) hiçbir kayıt alınmaz.", "If the athlete CSV has any problem, nothing is imported."));
        Check(L("Canlı geçiş listesini otomatik temizle (Auto Clear LiveView)", "Auto clear LiveView"), () => _draft.AutoClearLiveView, v => _draft.AutoClearLiveView = v,
            L("Yalnızca ekrandaki listeyi temizler; kayıtlar veritabanında durur.", "Clears only the on-screen list; records stay in the database."));
        Int(L("  …şu kadar saniye yeni okuma gelmezse", "  …after this many seconds without reads"), () => _draft.AutoClearSeconds, v => _draft.AutoClearSeconds = v, 5, 3600);
        Check(L("Cinsiyet sütununu göster (Display Gender)", "Display gender"), () => _draft.DisplayGender, v => _draft.DisplayGender = v);

        var logoName = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), Text = LogoLabel() };
        string LogoLabel() => string.IsNullOrEmpty(_draft.CompanyLogoPath) ? L("(logo yok)", "(no logo)") : Path.GetFileName(_draft.CompanyLogoPath);
        var logoPanel = new StackPanel { Orientation = Orientation.Horizontal };
        logoPanel.Children.Add(logoName);
        var choose = new Button { Content = L("Logo seç…", "Choose logo…"), Style = (Style)FindResource("MiniButton") };
        choose.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog { Filter = L("Resim", "Image") + " (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp" };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                // Logo, özgün dosya silinse de kaybolmasın diye ayarlar klasörüne kopyalanır.
                string target = Path.Combine(_vm.Paths.Root, "logo" + Path.GetExtension(dialog.FileName).ToLowerInvariant());
                Directory.CreateDirectory(_vm.Paths.Root);
                File.Copy(dialog.FileName, target, overwrite: true);
                _draft.CompanyLogoPath = target;
                logoName.Text = LogoLabel();
            }
            catch (Exception ex)
            {
                ShowMessage(ex.Message, error: true);
            }
        };
        var remove = new Button { Content = L("Kaldır", "Remove"), Style = (Style)FindResource("MiniButton"), Margin = new Thickness(6, 0, 0, 0) };
        remove.Click += (_, _) =>
        {
            _draft.CompanyLogoPath = null;
            logoName.Text = LogoLabel();
        };
        logoPanel.Children.Add(choose);
        logoPanel.Children.Add(remove);
        Row(L("Şirket logosu (Company Logo)", "Company logo"), logoPanel, L("Üst menünün solunda gösterilir.", "Shown at the left of the top menu."));

        var always = new CheckBox { IsChecked = true, IsEnabled = false, Content = L("her zaman açık", "always on") };
        Row(L("Sporcuları otomatik kaydet (Auto Save Contestants)", "Auto save contestants"), always,
            L("Bu programda her değişiklik anında yarış dosyasına yazılır; kapatılamaz.", "Every change is written to the event file immediately; cannot be turned off."));
        Passive(L("Web servisleri (Web Services)", "Web services"), "check");
        Passive(L("Kontrol noktası adlarının üzerine yaz (Overwrite Checkpoint Names)", "Overwrite checkpoint names"), "check",
            L("Referans yazılımdaki davranışı netleşince eklenecek.", "To be added once the reference behaviour is clarified."));

        if (Rt is { } rt)
        {
            Header(L("Tag cooldown — bu yarış", "Tag cooldown — this event") + $": {rt.Name}", Scope.Event);
            Int(L("Yarışın varsayılan tag cooldown süresi (sn)", "Event default tag cooldown (s)"), () => _eventCooldown, v => _eventCooldown = v, 1, 3600);
            foreach (var race in rt.Engine.Races)
            {
                int id = race.Id;
                Int(L("Mesafe: ", "Distance: ") + race.Name, () => _raceCooldown.GetValueOrDefault(id), v => _raceCooldown[id] = v, 0, 3600);
            }
            foreach (var point in rt.Engine.Points)
            {
                int id = point.Id;
                Int(L("Kontrol noktası: ", "Checkpoint: ") + point.Name, () => _pointCooldown.GetValueOrDefault(id), v => _pointCooldown[id] = v, 0, 3600);
            }
            Note(L("0 = üstteki varsayılan kullanılır. Öncelik: kontrol noktası → mesafe → yarış varsayılanı. Değişiklikte sonuçlar ham okumalardan yeniden hesaplanır; ham kayıtlar değişmez. Reader bağlıyken değiştirilemez.",
                   "0 = use the default above. Priority: checkpoint → distance → event default. Results are recalculated from raw reads; raw records are unchanged. Cannot be changed while readers are connected."));

            // Revizyon 36: yarışın genel Start Geçiş Penceresi (YBT.db). Yarış sürerken de değiştirilebilir.
            Header(L("Start Geçiş Penceresi — bu yarış", "Start window — this event") + $": {rt.Name}", Scope.Event);
            Duration(L("Yarışın genel Start Geçiş Penceresi (dd:ss)", "Event start window (mm:ss)"), () => _eventStartWindow, v => _eventStartWindow = v);
            var specific = rt.Engine.Races.Where(r => r.StartWindowSeconds > 0).Select(r => $"{r.Name} {EventRuntime.StartWindowText(r.StartWindowSeconds)}").ToList();
            Note(L("Mesafeye özel süresi olmayan mesafeler bu değeri kullanır" + (specific.Count > 0 ? $" (mesafeye özel: {string.Join(", ", specific)})" : "") +
                   ". Değişiklik yarış sürerken de yapılabilir: start okumaları yeniden değerlendirilir, Gun / Mat Time ve geçiş süreleri gerekirse güncellenir; ham okumalar ve elle düzeltmeler değişmez. Kesinleşmiş sonuçta onay istenir.",
                   "Distances without their own time use this value. Can be changed during the race; start reads are re-evaluated, raw reads and manual corrections are kept. Final results require confirmation."));
        }
    }

    // ------------------------------------------------------------------ 2) Zaman
    private void BuildTime()
    {
        Header(L("Zaman Biçimi", "Time Format"), Scope.General);
        Combo(L("Saat biçimi", "Clock format"), [(L("24 saat (14:05:09)", "24-hour (14:05:09)"), true), (L("12 saat (2:05:09 PM)", "12-hour (2:05:09 PM)"), false)],
            () => _draft.Use24Hour, v => _draft.Use24Hour = v);
        Combo(L("Tarih biçimi", "Date format"), [("31.12.2026", "dd.MM.yyyy"), ("2026-12-31", "yyyy-MM-dd"), ("31/12/2026", "dd/MM/yyyy"), ("12/31/2026", "MM/dd/yyyy")],
            () => _draft.DateFormat, v => _draft.DateFormat = v);
        Combo(L("Saatlerde saniye kesri (milisaniye gösterimi)", "Clock fraction (milliseconds)"), DecimalChoices(), () => _draft.ClockDecimals, v => _draft.ClockDecimals = v,
            L("Reader çözünürlüğü 1/100 saniyedir; daha fazla basamak gösterilmez.", "Reader resolution is 1/100 s; more digits are not shown."));
        Combo(L("Gun Time biçimi", "Gun time format"), DecimalChoices(), () => _draft.GunDecimals, v => _draft.GunDecimals = v);
        Combo(L("Mat Time biçimi", "Mat time format"), DecimalChoices(), () => _draft.ChipDecimals, v => _draft.ChipDecimals = v);
        Combo(L("Tur ve ara süre (Lap / Split) biçimi", "Lap / split format"), DecimalChoices(), () => _draft.LapDecimals, v => _draft.LapDecimals = v);
        var zones = new List<(string, string)> { (L("Windows saat dilimi", "Windows time zone") + $" ({TimeZoneInfo.Local.DisplayName})", "") };
        zones.AddRange(TimeZoneInfo.GetSystemTimeZones().Select(z => (z.DisplayName, z.Id)));
        Combo(L("Saat dilimi", "Time zone"), zones, () => _draft.TimeZoneId, v => _draft.TimeZoneId = v,
            L("Yalnızca bilgisayarın kayıt alış saatlerinin gösterimi için. Reader zamanları saat dilimi taşımaz ve çevrilmez.",
              "Only for displaying this computer's receive times. Reader times carry no time zone and are not converted."), 400);
        Note(L("Bu ayarlar yalnızca ekrandaki gösterimi belirler. Daha az basamak seçilirse süre yuvarlanmaz, kesilerek gösterilir. Kaydedilmiş reader zamanları, hesaplanan süreler, sıralama ve dışa aktarılan dosyalar (her zaman tam çözünürlük) değişmez.",
               "These settings affect on-screen display only. With fewer digits the time is truncated, not rounded. Stored reader times, calculated times, ranking and exported files (always full resolution) are unchanged."));

        Header(L("Reader saati", "Reader clock"), Scope.Planned);
        Passive(L("Reader saat farkı göstergesi", "Reader clock offset indicator"), "check",
            L("Reader saatini okuma komutu sahada doğrulanınca etkinleşecek.", "Enabled once the reader clock query is verified on the device."));
        Passive(L("Zaman senkronizasyonu", "Time synchronisation"), "button",
            L("Reader saatini ayarlama komutu doğrulanmadı; cihaza gönderilmez.", "The set-clock command is unverified; nothing is sent to the device."));
    }

    // ------------------------------------------------------------------ 3) Görüntü
    private void BuildDisplay()
    {
        Header(L("Görüntü Ayarları", "Display Settings"), Scope.General);
        Combo(L("Tema", "Theme"), [(L("Koyu (antrasit)", "Dark (anthracite)"), "dark"), (L("Açık", "Light"), "light")], () => _draft.Theme, v => _draft.Theme = v,
            L("Program yeniden başlatılınca geçerli olur.", "Takes effect after restart."));
        Int(L("Yazı / arayüz ölçeği (%)", "Text / interface scale (%)"), () => _draft.UiScalePercent, v => _draft.UiScalePercent = v, 80, 150);
        Int(L("Tablo satır yüksekliği (piksel)", "Table row height (px)"), () => _draft.RowHeight, v => _draft.RowHeight = v, 18, 40);
        Int(L("Sol panel genişliği", "Left panel width"), () => _draft.LeftPanelWidth, v => _draft.LeftPanelWidth = v, 170, 600);
        Int(L("Sağ panel genişliği", "Right panel width"), () => _draft.RightPanelWidth, v => _draft.RightPanelWidth = v, 220, 800);
        Check(L("Sağ paneli göster", "Show right panel"), () => _draft.RightPanelVisible, v => _draft.RightPanelVisible = v);
        Combo(L("Cihaz durum renkleri", "Device status colours"),
            [(L("Standart — yeşil bağlı, kırmızı hata", "Standard — green online, red error"), "standard"), (L("Renk körlüğüne uygun — mavi bağlı, turuncu hata", "Colour-blind friendly — blue online, orange error"), "colorblind")],
            () => _draft.StatusColors, v => _draft.StatusColors = v, width: 360);
        Check(L("Tam ekran (F11)", "Full screen (F11)"), () => _draft.FullScreen, v => _draft.FullScreen = v);
        Check(L("Pencere konumunu ve boyutunu hatırla", "Remember window position and size"), () => _draft.RememberWindow, v => _draft.RememberWindow = v,
            L("Çoklu monitör: pencere en son bırakıldığı ekranda açılır.", "Multi-monitor: the window reopens on the screen where it was left."));

        var columns = new WrapPanel { MaxWidth = 460 };
        var boxes = new List<(string Key, CheckBox Box)>();
        foreach (var def in ColumnDef.Build())
        {
            var box = new CheckBox { Content = def.Header, IsChecked = !_draft.HiddenColumns.Contains(def.Key), Width = 150, Margin = new Thickness(0, 3, 0, 3) };
            boxes.Add((def.Key, box));
            columns.Children.Add(box);
        }
        Row(L("Tablo sütunları", "Table columns"), columns, L("İşaretli sütunlar gösterilir.", "Checked columns are shown."));
        AddCommit(() =>
        {
            var known = boxes.Select(b => b.Key).ToHashSet();
            var hidden = _draft.HiddenColumns.Where(k => !known.Contains(k)).ToList();
            hidden.AddRange(boxes.Where(b => b.Box.IsChecked != true).Select(b => b.Key));
            _draft.HiddenColumns = hidden;
            return null;
        });
    }

    // ------------------------------------------------------------------ 4) Reader
    private void BuildReaders()
    {
        Header(L("Yeni reader için varsayılanlar", "Defaults for new readers"), Scope.General);
        Text(L("Varsayılan reader IP adresi", "Default reader IP address"), () => _draft.Host, v => _draft.Host = v, L("İlk test cihazı: 172.29.7.7", "First test device: 172.29.7.7"),
            v => v.Length > 0 && Uri.CheckHostName(v) != UriHostNameType.Unknown ? null : L("geçerli bir IP adresi ya da makine adı girin.", "enter a valid IP address or host name."), 200);
        Int(L("Varsayılan TCP portu", "Default TCP port"), () => _draft.Port, v => _draft.Port = v, 1, 65535);
        Check(L("Otomatik yeniden bağlantı", "Auto reconnect"), () => _draft.AutoReconnect, v => _draft.AutoReconnect = v);
        Int(L("Bağlantı zaman aşımı (sn)", "Connection timeout (s)"), () => _draft.ConnectTimeoutSeconds, v => _draft.ConnectTimeoutSeconds = v, 1, 60);

        // Revizyon 54: reader saat doğrulaması (yeşil ışık = bağlı + referans saat doğrulandı + fark bu tolerans içinde).
        Header(L("Reader saat doğrulaması", "Reader clock check"), Scope.General);
        Int(L("Kabul edilebilir saat farkı (ms)", "Accepted clock difference (ms)"), () => _draft.ClockToleranceMs, v => _draft.ClockToleranceMs = v, 10, 60000,
            L("Reader saati ile Türkiye saati (NTP) arasındaki fark, ölçüm belirsizliği dahil bu değeri aşarsa reader turuncu görünür. Okuma zamanları hiçbir durumda değiştirilmez.",
              "If the reader clock differs from the reference (NTP), including measurement uncertainty, by more than this, the reader is shown orange. Read times are never changed."));
        Text(L("Referans saat sunucuları (NTP)", "Reference time servers (NTP)"), () => _draft.ReferenceTimeServers, v => _draft.ReferenceTimeServers = v,
            L("Virgülle ayırın; sırayla denenir. Varsayılan: ulusal zaman (TÜBİTAK UME) ve tr.pool.ntp.org. İnternet yoksa referans doğrulanamaz ve reader'lar yeşil gösterilmez; yerel okuma ve hesaplar çalışmaya devam eder.",
              "Comma separated, tried in order. Default: national time (TÜBİTAK UME) and tr.pool.ntp.org. Without internet the reference cannot be verified and no reader is shown green; local reading and results keep working."),
            v => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).All(h => Uri.CheckHostName(h) != UriHostNameType.Unknown) ? null : L("geçerli sunucu adları girin.", "enter valid server names."), 360);

        Check(L("Zaman eşitlemesinde sesli bildirim", "Sound notification on clock synchronisation"), () => _draft.ClockSyncSound, v => _draft.ClockSyncSound = v,
            L("Zamanı Eşitle başarılı olup reader saati yeniden okunarak tolerans içinde doğrulandığında iki kısa bip. IPICO belgelerinde reader'ın dahili buzzer'ını uzaktan çaldıran komut yok; ses bu bilgisayardan verilir. Eşitleme başarısızsa ses yok.",
              "Two short beeps when Synchronise succeeds and the reader clock is re-read and verified within tolerance. IPICO documents no remote command for the reader's internal buzzer; the sound comes from this computer. No sound on failure."));

        Header(L("Bu yarışın reader'ları", "Readers in this event"), Scope.Reader);
        if (Rt is not { } rt)
        {
            Note(L("Açık yarış yok. Reader'lar yarışa ait olduğu için önce bir yarış açın.", "No event open. Readers belong to an event; open one first."));
        }
        else if (rt.Readers.Count == 0)
        {
            Note(L("Bu yarışta tanımlı reader yok. Ana ekranda \"Reader Ekle\".", "No readers in this event. Use \"Add Reader\" on the main screen."));
        }
        else
        {
            bool sim = rt.DataClass == DataClass.Sim;
            foreach (var reader in rt.Readers)
            {
                var r = reader;
                var c = r.Config;
                var panel = new StackPanel { Orientation = Orientation.Horizontal };
                var edit = new Button { Content = L("Düzenle…", "Edit…"), Style = (Style)FindResource("MiniButton") };
                edit.Click += (_, _) =>
                {
                    _main.EditReaderFromSettings(r, this);
                    BuildPages(_categories.SelectedIndex);
                };
                var result = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 300 };
                var test = new Button { Content = L("Bağlantı testi", "Connection test"), Style = (Style)FindResource("MiniButton"), Margin = new Thickness(6, 0, 0, 0), IsEnabled = !sim };
                test.Click += async (_, _) =>
                {
                    test.IsEnabled = false;
                    result.Foreground = Theme.Brush("MutedBrush");
                    result.Text = L("deneniyor…", "testing…");
                    var (ok, message) = await EventRuntime.TestConnectionAsync(c.Host, c.Port, TimeSpan.FromSeconds(c.ConnectTimeoutSeconds));
                    result.Foreground = Theme.Brush(ok ? "GreenBrush" : "RedBrush");
                    result.Text = message;
                    test.IsEnabled = true;
                };
                panel.Children.Add(edit);
                panel.Children.Add(test);
                panel.Children.Add(result);
                string stream = c.StreamKind == 1 ? "First/Last Seen" : L("ham akış", "raw stream");
                string detail = sim
                    ? L("simülatör", "simulator") + $" · {_vm.PointName(c.PointId)}"
                    : $"{c.Host}:{c.Port} · {_vm.PointName(c.PointId)} · {stream} · " + L($"zaman aşımı {c.ConnectTimeoutSeconds} sn", $"timeout {c.ConnectTimeoutSeconds} s")
                      + (c.AutoReconnect ? "" : L(" · otomatik bağlanma kapalı", " · auto reconnect off")) + (c.DeviceId.Length > 0 ? $" · ID {c.DeviceId}" : "");
                Row(c.Name, panel, detail);
            }
            Note(L("Reader ayarları (ad, IP, port, cihaz kimliği, kontrol noktası, akış türü, otomatik yeniden bağlantı, zaman aşımı) \"Düzenle\" penceresinde anında kaydedilir. Bağlantı testi yalnızca portun açık olup olmadığına bakar; cihaza hiçbir veri göndermez.",
                   "Reader settings are saved immediately in the Edit window. The connection test only checks whether the port is open; it sends nothing to the device."));
        }

        Header(L("Donanım kontrolü", "Hardware control"), Scope.Planned);
        Passive(L("Receiver ve halı tanımlama", "Receiver and mat definition"), "text",
            L("Okuma satırındaki receiver alanının eşlemesi sahada doğrulanmadı.", "The receiver field mapping in read lines is not verified on the device."));
        Passive(L("Buzzer ayarları", "Buzzer settings"), "check", L("Cihazın desteklediği doğrulanmadı.", "Device support is not verified."));
        Passive(L("Reader saat kontrolü", "Reader clock control"), "button", L("Saat okuma/ayarlama komutları doğrulanmadı.", "Clock query/set commands are not verified."));
    }

    // ------------------------------------------------------------------ 5) Lisans
    private void BuildLicence()
    {
        Header(L("Lisans ve yazılım bilgisi", "Licence and software information"), Scope.General);
        Text(L("Şirket adı", "Company name"), () => _draft.CompanyName, v => _draft.CompanyName = v, width: 360);
        var assembly = Assembly.GetExecutingAssembly();
        string exe = Environment.ProcessPath ?? "";
        string build = File.Exists(exe) ? File.GetLastWriteTime(exe).ToString("yyyyMMdd.HHmm", CultureInfo.InvariantCulture) : "?";
        ReadOnlyRow(L("Yazılım", "Software"), "YBT");
        ReadOnlyRow(L("Sürüm", "Version"), MainViewModel.Version);
        ReadOnlyRow(L("Build numarası", "Build number"), build);
        ReadOnlyRow(L("Kurulum kimliği", "Installation ID"), _draft.InstallationId, copy: true);
        ReadOnlyRow(L("Çalışma ortamı", "Runtime"), $".NET {Environment.Version} · {(Environment.Is64BitProcess ? "x64" : "x86")}");
        ReadOnlyRow(L("Yarış dosyası şeması", "Event file schema"), EventDatabase.SchemaVersion.ToString(CultureInfo.InvariantCulture));
        Note(L("Şirket içi geliştirilen bağımsız timing yazılımı. Harici lisans doğrulaması ya da abonelik yoktur; program internet bağlantısı olmadan çalışır. Kurulum kimliği bu bilgisayarda bir kez üretilir ve ileride merkezi sunucuya kayıt için kullanılacaktır.",
               "In-house standalone timing software. There is no external licence check or subscription; the program runs without an internet connection. The installation ID is generated once on this computer and will later be used to register with the central server."));
    }

    // ------------------------------------------------------------------ 6–9) Planlanan modüller
    private void BuildDigitalDisplay()
    {
        Header(L("Dijital Ekran", "Digital Display"), Scope.Planned);
        Note(L("Yarış süresi, canlı sonuç ve finish ekranları henüz geliştirilmedi. Aşağıdaki ayarlar modül hazır olduğunda etkinleşecek.", "Race clock, live results and finish screens are not built yet. These settings will be enabled when the module is ready."));
        foreach (string s in new[] { L("Yarış süresi ekranı", "Race clock screen"), L("Canlı sonuç ekranı", "Live results screen"), L("Finish ekranı", "Finish screen"), L("Genel ve kategori sıralaması", "Overall and category ranking"), L("Tam ekran görüntüleme", "Full-screen display") })
        {
            Passive(s, "check");
        }
        Passive(L("Harici monitör seçimi", "External monitor"));
        Passive(L("Logo ve renk ayarları", "Logo and colours"));
    }

    private void BuildSms()
    {
        Header("SMS Gateway", Scope.Planned);
        Note(L("SMS gönderimi henüz geliştirilmedi. Hiçbir sağlayıcı bilgisi ya da API anahtarı saklanmaz.", "SMS sending is not built yet. No provider details or API keys are stored."));
        Passive(L("Etkin", "Enabled"), "check");
        Passive(L("SMS sağlayıcı", "SMS provider"));
        Passive(L("API adresi", "API address"));
        Passive(L("API anahtarı", "API key"), "text", L("Etkinleştiğinde Windows veri korumasıyla şifrelenerek saklanacak; açık metin tutulmayacak.", "When enabled it will be stored encrypted with Windows data protection, never in plain text."));
        Passive(L("Gönderici adı", "Sender name"));
        Passive(L("Test mesajı gönder", "Send test message"), "button");
    }

    private void BuildCloud()
    {
        Header(L("Merkezi Sunucu", "Cloud Server"), Scope.General);
        Note(L("Revizyon 59: merkezi sunucu (YBT.Server + Web Admin) adresi buraya girilir — yerel Docker geliştirme ortamı ya da ileride üretim sunucusu. "
               + "Boş bırakılırsa sunucu kullanılmaz. Yarış zamanlaması (reader, ham okuma, Gun / Mat Time, çevrimdışı çalışma) sunucudan BAĞIMSIZDIR; sunucu kapalıyken de çalışır.",
               "Revision 59: enter the central server (YBT.Server + Web Admin) address — the local Docker development environment or, later, the production server. "
               + "Leave empty to use no server. Race timing (readers, raw reads, Gun / Mat time, offline work) is INDEPENDENT of the server and works while it is off."));
        var serverBox = new TextBox { Text = _draft.CentralServerUrl, Width = 300, Tag = "central:url" };
        Row(L("Sunucu adresi", "Server address"), serverBox, L("ör. http://127.0.0.1:8088 (Docker: YBT-Baslat.ps1 çıktısındaki adres)", "e.g. http://127.0.0.1:8088 (Docker: the address printed by YBT-Baslat.ps1)"));
        AddCommit(() =>
        {
            if (!CentralServer.TryParse(serverBox.Text, out var address, out var problem)) return L("Sunucu adresi: ", "Server address: ") + problem;
            _draft.CentralServerUrl = CentralServer.Normalize(address);
            return null;
        });
        var checkResult = new TextBlock { TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("Small"), Text = L("Denetlenmedi.", "Not checked.") };
        var checkButton = new Button { Content = L("Bağlantıyı Sına", "Test connection"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 3, 12, 3) };
        checkButton.Click += async (_, _) =>
        {
            try
            {
                if (!CentralServer.TryParse(serverBox.Text, out var address, out var problem) || address is null)
                {
                    checkResult.Text = problem ?? L("Önce sunucu adresini girin.", "Enter the server address first.");
                    checkResult.Foreground = Theme.Brush("AmberBrush");
                    return;
                }
                checkButton.IsEnabled = false;
                checkResult.Text = L("Denetleniyor…", "Checking…");
                checkResult.ClearValue(TextBlock.ForegroundProperty);
                var result = await CentralServer.CheckAsync(address, TimeSpan.FromSeconds(5));
                checkResult.Text = $"{DateTime.Now:HH:mm:ss} — {result.Message}";
                checkResult.Foreground = Theme.Brush(result.Ready ? "GreenBrush" : "RedBrush");
                _vm.Log.Info($"Merkezi sunucu bağlantı denetimi ({address.Authority}): {(result.Ready ? "hazır" : "hazır değil")} — {result.Message}");
            }
            catch (Exception ex)
            {
                checkResult.Text = L("Denetim yapılamadı: ", "Check failed: ") + ex.Message;
                checkResult.Foreground = Theme.Brush("RedBrush");
            }
            finally
            {
                checkButton.IsEnabled = true;
            }
        };
        var checkPanel = new StackPanel();
        checkPanel.Children.Add(checkButton);
        checkPanel.Children.Add(checkResult);
        Row(L("Bağlantı testi (salt okunur)", "Connection test (read-only)"), checkPanel,
            L("Yalnızca sunucunun sağlık yanıtı istenir; kimlik bilgisi ve yarış verisi gönderilmez. Sonuç anlıktır, 'çevrimiçi' sayılmaz.",
              "Only the server's health response is requested; no credentials or race data are sent. The result is momentary, not 'online'."));

        BuildCentralInventory(serverBox);

        // Revizyon 60: geliştirilmemiş alt özellikler AYRI ve açıkça "geliştirilmedi" olarak gösterilir (menü artık "yakında" değil).
        Header(L("YBT Agent ve veri aktarımı (geliştirilmedi)", "YBT Agent and data transfer (not built)"), Scope.Planned);
        // Revizyon 62: bu değer YBT.exe'nin (kullanıcı ayarlarının) kurulum kimliğidir; cihazın Agent ID'si DEĞİLDİR. Cihaz kimliği
        // YBT Client / YBT Agent servisinde (ProgramData) tutulur — iki kimlik aynı cihazı farklı gösterip karışıklık yaratmasın diye ayrı adlandırılır.
        ReadOnlyRow(L("YBT.exe kurulum kimliği", "YBT.exe installation id"), _draft.InstallationId, copy: true);
        Note(L("Bu kimlik yalnızca bu bilgisayardaki YBT.exe ayarlarına aittir; cihazın Agent ID'si DEĞİLDİR. Saha bilgisayarının Agent ID'si "
               + "YBT Client'ta (YBT Agent servisi) görünür. Web Admin'deki bilgisayar kimliğiyle otomatik eşleştirilmez; IP adresi ya da "
               + "bilgisayar adı benzerliğinden eşleştirme yapılmaz (güvenli eşleştirme sonraki revizyonda).",
               "This id belongs only to the YBT.exe settings on this computer; it is NOT the device's Agent ID. The field computer's Agent ID "
               + "is shown in YBT Client (YBT Agent service). It is never matched automatically with the Web Admin computer id, nor by IP "
               + "address or computer-name similarity (secure pairing comes in a later revision)."));
        ReadOnlyRow(L("Canlı veri aktarımı", "Live data transfer"), L("yok — YBT Agent / heartbeat / chip aktarımı geliştirilmedi", "none — YBT Agent / heartbeat / chip transfer not built"));
        Passive(L("Bilgisayar eşleştirme (pairing)", "Computer pairing"), "button");
        Passive(L("Otomatik veri aktarımı", "Automatic data transfer"), "check");
    }

    /// <summary>
    /// Revizyon 60: merkezi envanter (Web Admin bilgisayar / reader) senkronizasyonu. API anahtarı yalnızca salt okunur "inventory:read" kapsamlı
    /// anahtardır; Windows DPAPI ile şifreli saklanır (ayarlar.json'a, yarış klasörlerine, günlüklere yazılmaz). Web Admin yönetici parolası istenmez.
    /// </summary>
    private void BuildCentralInventory(TextBox serverBox)
    {
        Header(L("Merkezi Envanter Senkronizasyonu", "Central Inventory Sync"), Scope.General);
        Note(L("Web Admin'deki bilgisayar ve reader envanteri bu bilgisayara çekilir; yeni yarış kurulumunda cihaz seçiminde \"merkezi\" kaynaklı olarak görünür. "
               + "Merkezi kayıtlar yalnızca Web Admin'de değiştirilir (burada salt okunur). Yerel envanter ve doğrudan reader ekleme çalışmaya devam eder. "
               + "Başarılı senkronizasyon cihazların fiziksel olarak bağlı olduğu anlamına GELMEZ. Açık yarışların reader bağlantıları ve geçmiş yarışların atamaları değişmez.",
               "The Web Admin computer and reader inventory is pulled to this computer and appears as \"central\" in device selection during race setup. "
               + "Central records are edited only in Web Admin (read-only here). The local inventory and direct reader adding keep working. "
               + "A successful sync does NOT mean the devices are physically connected. Open races' reader connections and past races' assignments do not change."));
        var sync = _vm.CentralSync;
        string BoxUrl(out string? problem)
        {
            if (!CentralServer.TryParse(serverBox.Text, out var address, out problem) || address is null)
            {
                problem ??= L("Önce sunucu adresini girin.", "Enter the server address first.");
                return "";
            }
            return CentralServer.Normalize(address);
        }

        // ---- API anahtarı (gizli giriş, şifreli kayıt)
        var keyBox = new PasswordBox { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, Tag = "central:key" };
        var keyState = new TextBlock { Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        void ShowKeyState()
        {
            string url = BoxUrl(out _);
            bool has = url.Length > 0 && sync.Secrets.Has(url);
            keyState.Text = url.Length == 0 ? L("Sunucu adresi girilmedi.", "No server address.")
                : has ? L("Bu sunucu için anahtar kayıtlı (Windows DPAPI ile şifreli; açık metin gösterilmez).", "A key is stored for this server (encrypted with Windows DPAPI; never shown).")
                : L("Bu sunucu için anahtar kayıtlı değil.", "No key stored for this server.");
            keyState.Foreground = Theme.Brush(has ? "GreenBrush" : "MutedBrush");
        }
        var saveKey = new Button { Content = L("Anahtarı Kaydet", "Save key"), Style = (Style)FindResource("MiniButton"), Margin = new Thickness(8, 0, 0, 0), Tag = "central:savekey" };
        var removeKey = new Button { Content = L("Anahtarı Sil", "Remove key"), Style = (Style)FindResource("MiniButton"), Margin = new Thickness(6, 0, 0, 0), Tag = "central:removekey" };
        saveKey.Click += (_, _) =>
        {
            try
            {
                string url = BoxUrl(out string? problem);
                if (url.Length == 0) { ShowMessage(problem!, error: true); return; }
                sync.Secrets.Save(url, keyBox.Password);
                keyBox.Clear();
                _vm.Log.Info($"Merkezi envanter API anahtarı kaydedildi (şifreli, sunucu {new Uri(url).Authority}). Anahtar günlüğe yazılmaz.");
                // Revizyon 61: anahtarın ait olduğu adres ayarlara hemen yazılır (Envanter penceresi / sihirbaz aynı sunucuyu kullanır).
                _vm.CommitCentralServerUrl(url);
                _draft.CentralServerUrl = url;
                sync.Refresh(url);
                ShowKeyState();
                ShowMessage(L("Anahtar şifreli olarak kaydedildi.", "Key saved encrypted."));
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or PlatformNotSupportedException)
            {
                ShowMessage(L("Anahtar kaydedilemedi: ", "Key not saved: ") + ex.Message, error: true);
            }
        };
        removeKey.Click += (_, _) =>
        {
            try
            {
                string url = BoxUrl(out string? problem);
                if (url.Length == 0) { ShowMessage(problem!, error: true); return; }
                bool removed = sync.Secrets.Remove(url);
                _vm.Log.Info($"Merkezi envanter API anahtarı silindi (sunucu {new Uri(url).Authority}): {(removed ? "evet" : "kayıt yoktu")}. Son sağlam önbellek korunur.");
                sync.Refresh(url);
                ShowKeyState();
                ShowMessage(removed ? L("Anahtar silindi. Son sağlam önbellek korunuyor.", "Key removed. The last good cache is kept.") : L("Kayıtlı anahtar yoktu.", "No key was stored."));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ShowMessage(L("Anahtar silinemedi: ", "Key not removed: ") + ex.Message, error: true);
            }
        };
        var keyButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        saveKey.Margin = new Thickness(0);
        keyButtons.Children.Add(saveKey);
        keyButtons.Children.Add(removeKey);
        var keyPanel = new StackPanel();
        keyPanel.Children.Add(keyBox);
        keyPanel.Children.Add(keyButtons);
        keyPanel.Children.Add(keyState);
        Row(L("Envanter API anahtarı", "Inventory API key"), keyPanel,
            L("Web Admin → Ayarlar → API Anahtarları'nda oluşturulan salt okunur (inventory:read) anahtar. Yönetici parolası GİRİLMEZ.",
              "The read-only (inventory:read) key created in Web Admin → Settings → API Keys. Do NOT enter the admin password."));
        serverBox.TextChanged += (_, _) => ShowKeyState();
        ShowKeyState();

        Check(L("Otomatik envanter senkronizasyonu", "Automatic inventory sync"), () => _draft.CentralAutoSync, v => _draft.CentralAutoSync = v,
            L("Açılışta, yeni yarış öncesinde ve aşağıdaki aralıkta (adres ve anahtar kayıtlıysa).", "At start-up, before a new race and at the interval below (when address and key are stored)."));
        Int(L("Senkronizasyon aralığı (sn)", "Sync interval (s)"), () => _draft.CentralSyncIntervalSeconds, v => _draft.CentralSyncIntervalSeconds = v, 15, 3600);

        // ---- elle senkronizasyon ve durum
        var syncButton = new Button { Content = L("Envanteri Senkronize Et", "Sync inventory"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 3, 12, 3), Tag = "central:sync" };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Tag = "central:status" };
        var details = new TextBlock { TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 11.5, Margin = new Thickness(0, 4, 0, 0), Tag = "central:details" };
        void ShowState(CentralSyncState st)
        {
            string url = BoxUrl(out _);
            if (url.Length > 0 && !CentralInventoryCache.SameServer(st.ServerUrl, url)) st = sync.Refresh(url);
            status.Text = st.Status switch
            {
                CentralSyncStatus.Ok => L("● Envanter bağlantısı: başarılı — ", "● Inventory link: OK — "),
                CentralSyncStatus.Running => L("● Senkronize ediliyor… ", "● Syncing… "),
                CentralSyncStatus.Unauthorized => L("● Anahtar geçersiz / iptal — ", "● Key invalid / revoked — "),
                CentralSyncStatus.Unreachable => L("● Bağlantı yok — ", "● No connection — "),
                CentralSyncStatus.InvalidResponse => L("● Yanıt doğrulanamadı — ", "● Response not verified — "),
                CentralSyncStatus.NotSynced => L("● Henüz senkronize edilmedi — ", "● Not synced yet — "),
                _ => L("● Yapılandırılmadı — ", "● Not configured — "),
            } + st.Message;
            // Revizyon 61: ortak ışık — yeşil doğrulandı, turuncu son sağlam önbellek, kırmızı önbellek de yok.
            status.Foreground = Theme.Brush(st.Status == CentralSyncStatus.Running ? "MutedBrush" : InventoryWindow.LightBrushKey(st.Light));
            details.Text =
                L("Çalışma şekli        : ", "Mode                 : ") + st.Mode + "\n" +
                L("Son başarılı senk.   : ", "Last successful sync : ") + (st.LastSuccessUtc is { } ok ? ok.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture) : "—") + "\n" +
                L("Son deneme           : ", "Last attempt         : ") + (st.LastAttemptUtc is { } at ? at.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture) : "—") + "\n" +
                L("Merkezi bilgisayar   : ", "Central computers    : ") + (st.HasCache ? st.Computers.ToString(CultureInfo.InvariantCulture) : "—") + "\n" +
                L("Merkezi reader       : ", "Central readers      : ") + (st.HasCache ? st.Readers.ToString(CultureInfo.InvariantCulture) : "—") + "\n" +
                L("Envanter revizyonu   : ", "Inventory revision   : ") + (st.Revision?.ToString(CultureInfo.InvariantCulture) ?? "—") + "\n" +
                L("Yerel önbellek      : ", "Local cache          : ") + st.CacheState;
            syncButton.IsEnabled = st.Status != CentralSyncStatus.Running;
        }
        void OnState(CentralSyncState st) => Dispatcher.BeginInvoke(() => ShowState(st));
        sync.StateChanged += OnState;
        Closed += (_, _) => sync.StateChanged -= OnState;
        syncButton.Click += async (_, _) =>
        {
            try
            {
                string url = BoxUrl(out string? problem);
                if (url.Length == 0) { ShowMessage(problem!, error: true); return; }
                syncButton.IsEnabled = false;
                // Revizyon 61 kök neden düzeltmesi: senkronizasyon kutudaki adresle yapılıyor ama sihirbaz kayıtlı (boş / eski) adresi okuyordu.
                // Adres önce ayarlara yazılır; bütün ekranlar aynı servis ve aynı önbelleği kullanır.
                _vm.CommitCentralServerUrl(url);
                _draft.CentralServerUrl = url;
                var result = await _vm.SyncCentralAsync("elle (Ayarlar)");
                ShowState(sync.State);
                ShowMessage(result.Message, error: result.Status != CentralSyncStatus.Ok);
            }
            catch (Exception ex)
            {
                _vm.Log.Error("Merkezi envanter senkronizasyonu (elle) yapılamadı", ex);
                ShowMessage(L("Senkronizasyon yapılamadı: ", "Sync failed: ") + ex.Message, error: true);
            }
            finally
            {
                syncButton.IsEnabled = !sync.IsRunning;
            }
        };
        var syncPanel = new StackPanel();
        syncPanel.Children.Add(syncButton);
        syncPanel.Children.Add(status);
        syncPanel.Children.Add(details);
        Row(L("Envanter senkronizasyonu", "Inventory sync"), syncPanel,
            L("Yalnızca envanter okunur; yarış verisi gönderilmez. Başarısız denemede son sağlam önbellek silinmez. Senkronize Et / Anahtarı Kaydet sunucu adresini hemen kaydeder.",
              "Only the inventory is read; no race data is sent. A failed attempt never deletes the last good cache. Sync / Save key store the server address immediately."));
        ShowState(sync.State);
    }

    private void BuildEmail()
    {
        Header(L("E-posta Ayarları", "Email Settings"), Scope.Planned);
        Note(L("E-posta gönderimi henüz geliştirilmedi. Hiçbir sunucu bilgisi ya da parola saklanmaz.", "Email sending is not built yet. No server details or passwords are stored."));
        Passive(L("SMTP sunucusu", "SMTP server"));
        Passive(L("SMTP portu", "SMTP port"));
        Passive("TLS / SSL", "check");
        Passive(L("Gönderici adresi", "Sender address"));
        Passive(L("Kullanıcı adı", "User name"));
        Passive(L("Parola", "Password"), "text", L("Etkinleştiğinde Windows veri korumasıyla şifrelenerek saklanacak; açık metin tutulmayacak.", "When enabled it will be stored encrypted with Windows data protection, never in plain text."));
        Passive(L("Test e-postası gönder", "Send test email"), "button");
    }

    // ------------------------------------------------------------------ 10) Mesaj şablonları
    private void BuildMessages()
    {
        Header(L("Mesaj Şablonları", "Messages Format"), Scope.General);
        Note(L("Şablonlar kaydedilir ve önizlenir; SMS / e-posta gönderimi henüz geliştirilmediği için hiçbir mesaj gönderilmez.", "Templates are saved and previewed; since SMS / email sending is not built yet, no message is sent.")
             + "\n" + L("Kullanılabilir alanlar: ", "Available fields: ") + string.Join("  ", MessageTemplate.Fields.Select(f => "{" + f + "}")));
        var sample = new Dictionary<string, string>
        {
            ["ad"] = "Ayşe", ["soyad"] = "Yılmaz", ["gogus"] = "1042", ["yaris"] = _vm.Runtime?.Name ?? "İstanbul Maratonu", ["mesafe"] = "10K", ["nokta"] = "5K",
            ["sure"] = TimeFormat.Gun(new TimeSpan(0, 0, 48, 21, 370)), ["chip_sure"] = TimeFormat.Mat(new TimeSpan(0, 0, 47, 55, 120)), ["sira"] = "128", ["kategori_sira"] = "9",
        };
        void Template(string label, Func<string> get, Action<string> set)
        {
            var box = new TextBox { Text = get(), Width = 440, Height = 58, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, Width = 440, Margin = new Thickness(0, 4, 0, 0), Foreground = Theme.Brush("AccentBrush") };
            void Refresh() => preview.Text = "→ " + MessageTemplate.Render(box.Text, sample);
            box.TextChanged += (_, _) => Refresh();
            Refresh();
            var panel = new StackPanel();
            panel.Children.Add(box);
            panel.Children.Add(preview);
            Row(label, panel);
            AddCommit(() =>
            {
                var unknown = MessageTemplate.UnknownFields(box.Text);
                if (unknown.Count > 0) return $"{label}: " + L("tanınmayan alan ", "unknown field ") + string.Join(", ", unknown.Select(u => "{" + u + "}"));
                set(box.Text.Trim());
                return null;
            });
        }
        Template(L("Finish bildirimi", "Finish notification"), () => _draft.TemplateFinish, v => _draft.TemplateFinish = v);
        Template(L("Ara geçiş bildirimi", "Split notification"), () => _draft.TemplateSplit, v => _draft.TemplateSplit = v);
        Template(L("Yarış sonuç mesajı", "Race result message"), () => _draft.TemplateResult, v => _draft.TemplateResult = v);
        Passive(L("SMS şablonu seçimi", "SMS template selection"));
        Passive(L("E-posta şablonu seçimi", "Email template selection"));
    }

    // ------------------------------------------------------------------ 11) Veritabanı ve yedekleme
    private void BuildBackup()
    {
        Header(L("Veritabanı ve disk", "Database and disk"), Scope.Info);
        ReadOnlyRow(L("Ana veri klasörü", "Base folder"), _vm.Paths.DataRoot);
        ReadOnlyRow(L("Ayar ve kayıt klasörü", "Settings and log folder"), _vm.Paths.Root);
        if (Rt is { } rt)
        {
            ReadOnlyRow(L("Açık yarış dosyası", "Open event file"), rt.Db.Path);
            ReadOnlyRow(L("Yarış dosyası boyutu", "Event file size"), Size(rt.Db.FileSizeBytes()) + $" · {rt.Db.RawCount:N0} " + L("ham kayıt", "raw records"));
        }
        else
        {
            ReadOnlyRow(L("Açık yarış dosyası", "Open event file"), L("(açık yarış yok)", "(no event open)"));
        }
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(_vm.Paths.DataRoot))!);
            ReadOnlyRow(L("Diskte boş alan", "Free disk space"), $"{Size(drive.AvailableFreeSpace)} / {Size(drive.TotalSize)}  ({drive.Name})");
        }
        catch (Exception)
        {
            ReadOnlyRow(L("Diskte boş alan", "Free disk space"), "?");
        }
        ReadOnlyRow(L("Yedeklerin toplam boyutu", "Total backup size"), Size(BackupManager.FolderSize(_vm.BackupDir)) + "  ·  " + _vm.BackupDir);

        Header(L("Otomatik yedekleme", "Automatic backup"), Scope.General);
        Check(L("Otomatik yedekleme", "Automatic backup"), () => _draft.AutoBackup, v => _draft.AutoBackup = v,
            L("Yarış açıkken, yeni veri geldiyse belirlenen aralıkla yedek alınır. Kayıt durdurulmaz.", "While an event is open, a backup is taken at the interval if new data arrived. Recording is not interrupted."));
        Int(L("Yedekleme sıklığı (dakika)", "Backup interval (minutes)"), () => _draft.BackupIntervalMinutes, v => _draft.BackupIntervalMinutes = v, 1, 1440);
        Folder(L("Yedekleme klasörü", "Backup folder"), () => _draft.BackupFolder, v => _draft.BackupFolder = v, L("ana veri klasöründeki \"yedekler\"", "\"yedekler\" in the base folder"),
            L("Mümkünse yarış dosyasından farklı bir diskte olsun.", "Preferably on a different disk from the event file."));
        Int(L("Saklanacak yedek sayısı (yarış başına)", "Backups to keep (per event)"), () => _draft.BackupKeep, v => _draft.BackupKeep = v, 1, 100);

        Header(L("İşlemler", "Actions"), Scope.Event);
        var actions = new WrapPanel();
        bool hasEvent = Rt is not null;
        actions.Children.Add(ActionButton(L("Şimdi yedekle", "Back up now"), async () =>
        {
            ShowMessage(L("Yedek alınıyor…", "Backing up…"));
            string? path = await _vm.BackupNowAsync();
            if (path is null) ShowMessage(L("Yedekleme başarısız; ayrıntı Sistem Uyarıları'nda.", "Backup failed; see System Warnings."), error: true);
            else ShowMessage(L("Yedek alındı: ", "Backup created: ") + path);
        }, hasEvent));
        actions.Children.Add(ActionButton(L("Ham veriyi arşivle (CSV)", "Archive raw data (CSV)"), async () =>
        {
            var runtime = Rt!;
            string cls = runtime.DataClass == DataClass.Sim ? "SIMULASYON" : "GERCEK";
            string path = Path.Combine(_vm.BackupDir, $"{DataPaths.SafeFileName(runtime.Name)}_{cls}_ham_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
            ShowMessage(L("Arşivleniyor…", "Archiving…"));
            long count = await Task.Run(() => runtime.ExportRawCsv(path));
            ShowMessage(L($"{count:N0} ham kayıt arşivlendi: ", $"{count:N0} raw records archived: ") + path);
        }, hasEvent));
        actions.Children.Add(ActionButton(L("Yedekten geri yükle…", "Restore from backup…"), () =>
        {
            if (Rt?.HasActiveReaders == true) throw new InvalidOperationException(L("Reader bağlıyken geri yükleme yapılamaz. Önce bağlantıları kesin.", "Cannot restore while readers are connected. Disconnect first."));
            var dialog = new OpenFileDialog { Filter = L("Yarış yedeği", "Event backup") + $" (*{EventDatabase.Extension})|*{EventDatabase.Extension}", InitialDirectory = Directory.Exists(_vm.BackupDir) ? _vm.BackupDir : null };
            if (dialog.ShowDialog(this) != true) return;
            string restored = BackupManager.Restore(dialog.FileName, _vm.Paths);
            EventToOpen = restored;
            ShowMessage(L("Yedek yeni bir yarış dosyası olarak geri yüklendi; pencere kapanınca açılacak: ", "Backup restored as a new event file; it will open when this window closes: ") + restored);
        }));
        actions.Children.Add(ActionButton(L("Yedek klasörünü aç", "Open backup folder"), () =>
        {
            Directory.CreateDirectory(_vm.BackupDir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_vm.BackupDir}\"") { UseShellExecute = true });
        }));
        _page.Children.Add(actions);
        Note(L("Geri yükleme var olan hiçbir yarış dosyasının üzerine yazmaz; yedek, adı \"(geri yüklenen)\" ile biten yeni bir yarış olarak açılır. Ham okumalar hiçbir işlemde silinmez.",
               "Restore never overwrites an existing event file; the backup opens as a new event whose name ends with \"(geri yüklenen)\". Raw reads are never deleted."));
    }

    private static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.InvariantCulture) + " GB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0.0", CultureInfo.InvariantCulture) + " MB",
        _ => (bytes / 1024.0).ToString("0", CultureInfo.InvariantCulture) + " KB",
    };

    // ------------------------------------------------------------------ uygula / sıfırla
    private bool Commit(bool reportErrors)
    {
        foreach (var (category, commit) in _commits)
        {
            string? problem;
            try
            {
                problem = commit();
            }
            catch (Exception ex)
            {
                problem = ex.Message;
            }
            if (problem is null) continue;
            if (reportErrors)
            {
                _categories.SelectedIndex = category;
                ShowMessage(problem, error: true);
                return false;
            }
        }
        return true;
    }

    /// <summary>Tanılama (--r36): Uygula düğmesiyle aynı yol.</summary>
    internal bool ApplyForDiagnostics() => Apply();

    /// <summary>Revizyon 60 tanılaması: kategori listesindeki metinler (ad + varsa "yakında").</summary>
    internal IReadOnlyList<string> CategoryTextsForDiagnostics() =>
        [.. _categories.Items.OfType<DockPanel>().Select(d => string.Join(" | ", d.Children.OfType<TextBlock>().Select(t => t.Text)))];

    /// <summary>Revizyon 60 tanılaması: sayfalarda Tag'i verilen öğe (mantıksal ağaçta arar).</summary>
    internal T? TaggedForDiagnostics<T>(string tag) where T : FrameworkElement
    {
        foreach (var page in _pages)
        {
            var stack = new Stack<object>([page]);
            while (stack.Count > 0)
            {
                var item = stack.Pop();
                if (item is T fe && Equals(fe.Tag, tag)) return fe;
                if (item is DependencyObject d) foreach (object child in LogicalTreeHelper.GetChildren(d)) stack.Push(child);
            }
        }
        return null;
    }

    /// <summary>Tanılama (--r36): alt satırdaki ileti.</summary>
    internal string MessageForDiagnostics => _message.Text;

    private bool Apply()
    {
        if (!Commit(reportErrors: true)) return false;
        var current = _vm.Settings;
        var rt = Rt;

        // Etkin yarışta (reader bağlıyken) veri akışını etkileyebilecek değişiklikler engellenir.
        bool active = rt?.HasActiveReaders == true;
        bool cooldownChanged = rt is not null && (_eventCooldown != rt.CooldownSeconds
            || rt.Engine.Races.Any(r => _raceCooldown.GetValueOrDefault(r.Id) != r.CooldownSeconds)
            || rt.Engine.Points.Any(p => _pointCooldown.GetValueOrDefault(p.Id) != p.CooldownSeconds));
        if (active && (cooldownChanged || _draft.ReadOnly != current.ReadOnly))
        {
            _categories.SelectedIndex = 0;
            ShowMessage(L("Reader bağlıyken tag cooldown ve salt okunur mod değiştirilemez. Önce \"Tümünü Kes\" ile bağlantıları kesin; diğer ayarlar değişmedi.",
                          "Tag cooldown and read-only mode cannot be changed while readers are connected. Disconnect first; no settings were changed."), error: true);
            return false;
        }

        string windowNote = "";
        try
        {
            if (rt is not null && cooldownChanged)
            {
                bool wasReadOnly = rt.ReadOnly;
                if (wasReadOnly && !_draft.ReadOnly) rt.ReadOnly = false;
                rt.SetCooldown(_eventCooldown);
                foreach (var race in rt.Engine.Races.Where(r => _raceCooldown.GetValueOrDefault(r.Id) != r.CooldownSeconds).ToList())
                {
                    rt.SaveRace(race with { CooldownSeconds = _raceCooldown.GetValueOrDefault(race.Id) });
                }
                foreach (var point in rt.Engine.Points.Where(p => _pointCooldown.GetValueOrDefault(p.Id) != p.CooldownSeconds).ToList())
                {
                    rt.SavePoint(point with { CooldownSeconds = _pointCooldown.GetValueOrDefault(point.Id) });
                }
                rt.Rebuild();
                rt.RecalculateNow();
            }
            // Revizyon 36: Start Geçiş Penceresi reader bağlıyken de değişebilir (yalnızca sonuç hesabı); kesinleşmiş sonuçta açık onay.
            if (rt is not null && _eventStartWindow != rt.StartWindowSeconds)
            {
                bool approve = false;
                if (rt.ResultsFinal)
                {
                    if (!FormDialog.Confirm(this, L($"Sonuçlar KESİNLEŞTİRİLMİŞ. Start Geçiş Penceresi {EventRuntime.StartWindowText(rt.StartWindowSeconds)} → {EventRuntime.StartWindowText(_eventStartWindow)} olacak; " +
                                                    "start okumaları yeniden değerlendirilir, Mat Time ve geçiş süreleri değişebilir. Ham okumalar ve elle düzeltmeler değişmez. Onaylıyor musunuz?",
                                                    "Results are FINAL. The start window will change and Mat Time may change. Raw reads are kept. Confirm?")))
                    {
                        _categories.SelectedIndex = 0;
                        ShowMessage(L("Start Geçiş Penceresi değişikliği onaylanmadı; ayarlar kaydedilmedi.", "Start window change not confirmed; settings not saved."), error: true);
                        return false;
                    }
                    approve = true;
                }
                var change = rt.SetStartWindow(_eventStartWindow, approve);
                windowNote = L($" Start Geçiş Penceresi: {change.Athletes:N0} sporcu yeniden değerlendirildi; start yeni bulunan {change.Gained:N0}, startı kalmayan {change.Lost:N0}, start zamanı değişen {change.Moved:N0}.",
                               $" Start window: {change.Athletes:N0} athletes re-evaluated; gained {change.Gained:N0}, lost {change.Lost:N0}, moved {change.Moved:N0}.");
            }
        }
        catch (Exception ex)
        {
            _categories.SelectedIndex = 0;
            ShowMessage(ex.Message, error: true);
            return false;
        }

        bool restart = (_draft.BaseFolder ?? "") != (current.BaseFolder ?? "") || _draft.Theme != current.Theme;
        _vm.ApplySettings(_draft.Clone());
        ShowMessage(restart
            ? L("Ayarlar kaydedildi. Ana veri klasörü ve tema değişikliği program yeniden başlatılınca geçerli olur.", "Settings saved. Base folder and theme changes take effect after restart.")
            : L("Ayarlar kaydedildi ve uygulandı.", "Settings saved and applied.") + windowNote);
        return true;
    }

    /// <summary>
    /// Tanılama: pencerenin kendi denetimlerini kullanarak gerçek akışı sınar ve sonucu metin olarak döner.
    /// Açık yarış SİMÜLASYON olmalıdır (çağıran --demo ile sağlar).
    /// </summary>
    public async Task<string> RunSelfTestAsync()
    {
        var report = new System.Text.StringBuilder();
        void Line(string name, bool ok, string detail = "") => report.AppendLine($"{(ok ? "GEÇTİ " : "KALDI ")} {name}{(detail.Length > 0 ? " — " + detail : "")}");
        TextBox IntBox(int category, int index) =>
            ((ScrollViewer)_pages[category]).Content is StackPanel p
                ? p.Children.OfType<Grid>().Select(g => g.Children.Count > 1 ? g.Children[1] : null).OfType<TextBox>().Where(t => t.Width == 90).ElementAt(index)
                : throw new InvalidOperationException();
        var rt = Rt!;

        // 1) Geçersiz sayı reddedilir, hiçbir şey kaydedilmez.
        int before = _vm.Settings.LiveViewItems;
        IntBox(0, 0).Text = "9999";
        bool rejected = !Apply();
        Line("Sınır dışı sayı reddedilir (LiveView Items = 9999)", rejected && _vm.Settings.LiveViewItems == before, _message.Text);
        IntBox(0, 0).Text = "40";

        // 2) Reader bağlıyken yarış cooldown değişikliği engellenir.
        int eventCooldownIndex = 4; // Genel sayfasındaki sayı kutuları: LiveView, varsayılan cooldown, threads, auto-clear sn, yarış cooldown…
        int cooldownBefore = rt.CooldownSeconds;
        IntBox(0, eventCooldownIndex).Text = (cooldownBefore + 15).ToString(CultureInfo.InvariantCulture);
        bool blocked = rt.HasActiveReaders && !Apply();
        Line("Reader bağlıyken tag cooldown değişikliği engellenir", blocked && rt.CooldownSeconds == cooldownBefore && _vm.Settings.LiveViewItems == before, _message.Text);

        // 3) Bağlantılar kesilince aynı değişiklik uygulanır; ham kayıt sayısı değişmez.
        await rt.DisconnectAllAsync();
        await rt.FlushAsync(TimeSpan.FromSeconds(10));
        long rawBefore = rt.Db.RawCount;
        int finishedBefore = rt.Engine.FinishedCount;
        bool applied = Apply();
        Line("Bağlantı kesilince ayarlar uygulanır", applied && _vm.Settings.LiveViewItems == 40 && rt.CooldownSeconds == cooldownBefore + 15, _message.Text);
        Line("Cooldown değişikliği ham kayıtları silmez", rt.Db.RawCount == rawBefore, $"ham kayıt {rawBefore:N0} → {rt.Db.RawCount:N0}, finish {finishedBefore:N0} → {rt.Engine.FinishedCount:N0}");

        // 4) Ayarlar dosyaya yazıldı ve yeniden okununca aynı.
        var reloaded = AppSettings.Load(_vm.Paths.SettingsPath);
        Line("Ayarlar dosyaya yazılır ve yeniden okunur", reloaded.LiveViewItems == 40 && reloaded.InstallationId == _vm.Settings.InstallationId);
        Line("Yarışa özel cooldown yarış dosyasında saklanır", rt.Db.GetSetting("cooldown_seconds") == (cooldownBefore + 15).ToString(CultureInfo.InvariantCulture));

        // 5) Varsayılana Dön: taslak sıfırlanır, Uygula'ya basılana dek yürürlüğe girmez.
        _categories.SelectedIndex = 0;
        ResetCurrentCategory();
        bool notYet = _vm.Settings.LiveViewItems == 40;
        bool resetApplied = Apply() && _vm.Settings.LiveViewItems == 25 && rt.CooldownSeconds == 60;
        Line("Varsayılana Dön taslağı sıfırlar; Uygula ile yürürlüğe girer", notYet && resetApplied, $"LiveView {_vm.Settings.LiveViewItems}, cooldown {rt.CooldownSeconds} sn");

        // 6) Salt okunur mod değişikliği engeller.
        rt.ReadOnly = true;
        bool readOnlyBlocks = false;
        try
        {
            rt.SetGun(rt.Engine.Races[0].Id, rt.Now, "öz sınama");
        }
        catch (InvalidOperationException)
        {
            readOnlyBlocks = true;
        }
        rt.ReadOnly = false;
        Line("Salt okunur modda değişiklik reddedilir", readOnlyBlocks);

        // 7) Yedekleme ve geri yükleme.
        string? backup = await _vm.BackupNowAsync();
        bool backupOk = backup is not null && File.Exists(backup);
        Line("Şimdi yedekle", backupOk, backup ?? "");
        if (backupOk)
        {
            string restored = BackupManager.Restore(backup!, _vm.Paths);
            using var check = EventDatabase.Open(restored);
            Line("Yedekten geri yükleme (yeni dosya, aynı veri)", check.RawCount == rt.Db.RawCount && check.DataClass == rt.DataClass && restored != rt.Db.Path && check.QuickCheck() == "ok",
                $"{check.RawCount:N0} ham kayıt");
        }
        return report.ToString();
    }

    private static readonly string[][] CategoryProperties =
    [
        [nameof(AppSettings.BaseFolder), nameof(AppSettings.Language), nameof(AppSettings.LiveViewItems), nameof(AppSettings.TagCooldownSeconds), nameof(AppSettings.StartWindowSeconds), nameof(AppSettings.TagThreads),
         nameof(AppSettings.ReadOnly), nameof(AppSettings.LoadStrict), nameof(AppSettings.AutoClearLiveView), nameof(AppSettings.AutoClearSeconds), nameof(AppSettings.DisplayGender),
         nameof(AppSettings.CompanyLogoPath)],
        [nameof(AppSettings.Use24Hour), nameof(AppSettings.DateFormat), nameof(AppSettings.ClockDecimals), nameof(AppSettings.GunDecimals), nameof(AppSettings.ChipDecimals),
         nameof(AppSettings.LapDecimals), nameof(AppSettings.TimeZoneId)],
        [nameof(AppSettings.Theme), nameof(AppSettings.UiScalePercent), nameof(AppSettings.RowHeight), nameof(AppSettings.HiddenColumns), nameof(AppSettings.LeftPanelWidth),
         nameof(AppSettings.RightPanelWidth), nameof(AppSettings.RightPanelVisible), nameof(AppSettings.StatusColors), nameof(AppSettings.FullScreen), nameof(AppSettings.RememberWindow)],
        [nameof(AppSettings.Host), nameof(AppSettings.Port), nameof(AppSettings.AutoReconnect), nameof(AppSettings.ConnectTimeoutSeconds),
         nameof(AppSettings.ClockToleranceMs), nameof(AppSettings.ReferenceTimeServers), nameof(AppSettings.ClockSyncSound)],
        [nameof(AppSettings.CompanyName)],
        [], [], [nameof(AppSettings.CentralServerUrl), nameof(AppSettings.CentralAutoSync), nameof(AppSettings.CentralSyncIntervalSeconds)], [],
        [nameof(AppSettings.TemplateFinish), nameof(AppSettings.TemplateSplit), nameof(AppSettings.TemplateResult)],
        [nameof(AppSettings.AutoBackup), nameof(AppSettings.BackupIntervalMinutes), nameof(AppSettings.BackupFolder), nameof(AppSettings.BackupKeep)],
    ];

    /// <summary>Seçili kategorideki genel ayarları varsayılana döndürür (taslakta; Uygula'ya basılana dek yürürlüğe girmez).</summary>
    private void ResetCurrentCategory()
    {
        int index = Math.Max(0, _categories.SelectedIndex);
        Commit(reportErrors: false); // Diğer kategorilerde yazılmış değerler kaybolmasın.
        var defaults = new AppSettings();
        foreach (string name in CategoryProperties[index])
        {
            var property = typeof(AppSettings).GetProperty(name)!;
            property.SetValue(_draft, property.GetValue(defaults));
        }
        if (index == 0 && Rt is { } rt)
        {
            _eventCooldown = defaults.TagCooldownSeconds;
            foreach (var r in rt.Engine.Races) _raceCooldown[r.Id] = 0;
            foreach (var p in rt.Engine.Points) _pointCooldown[p.Id] = 0;
        }
        BuildPages(index);
        ShowMessage(CategoryProperties[index].Length == 0
            ? L("Bu kategoride sıfırlanacak ayar yok.", "Nothing to reset in this category.")
            : L("Bu kategori varsayılana döndürüldü. Yürürlüğe girmesi için \"Uygula\" ya da \"Kaydet\"e basın.", "This category was reset to defaults. Press Apply or Save to take effect."));
    }
}
