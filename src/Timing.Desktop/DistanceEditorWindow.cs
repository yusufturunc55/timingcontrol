using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Timing.App;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>Mesafe Düzenle penceresindeki kontrol noktası satırı (Start / ara TP / Finish).</summary>
public sealed class DistancePointRow : ObservableObject
{
    /// <summary>0 = yeni nokta (kaydedilince yalnızca bu mesafeye ait yeni nokta oluşturulur; Revizyon 16).</summary>
    public int PointId { get; set; }
    public PointKind Kind { get; init; } = PointKind.Checkpoint;

    /// <summary>Parkurun sabit noktası: en alttaki Finish. Silinemez, taşınamaz, türü değişmez.</summary>
    public bool IsFixed { get; set; }

    /// <summary>
    /// Revizyon 53: "Start / Finish Aynı Yer" mesafesinin Start satırı — fiziksel nokta Finish'tir (<see cref="PointId"/> = Finish noktası),
    /// 0 m. Kaydedilmez (ayrı nokta oluşturmaz), silinmez; işaret kaldırılınca kaybolur.
    /// </summary>
    public bool IsSharedMat { get; init; }

    private string _name = "";
    public string Name { get => _name; set => Set(ref _name, value); }

    private string _km = "";
    /// <summary>Km metin olarak ("5", "21,1"); Start için 0, Finish için mesafe uzunluğu (kendiliğinden).</summary>
    public string Km { get => _km; set => Set(ref _km, value); }

    /// <summary>Noktaya atanmış reader'lar (yalnızca bilgi; atama Reader Yönetimi'ndedir).</summary>
    public string Readers { get; set; } = "";
    /// <summary>Bu noktayı kullanan diğer mesafeler (ortak nokta; Revizyon 16).</summary>
    public string Shared { get; set; } = "";

    public string KindText => Kind switch { PointKind.Start => "Start", PointKind.Finish => "Finish", _ => "TP" };
    public string Icon => Kind switch { PointKind.Start => "", PointKind.Finish => "", _ => "" };
}

/// <summary>Mesafe Düzenle penceresinin ana pencereden kullandığı işlemler (mevcut iletişim pencereleri; kod tekrarı yok).</summary>
internal sealed record DistanceEditorActions(
    Action<Window> NewDistanceOrGroup,
    Func<int, string, Window, Task> DeleteRace,
    Action<int, string> DeleteGroup,
    Func<int?, Window, Task> Assign,
    Action AfterSave);

/// <summary>
/// Mesafe Düzenle penceresi (Revizyon 14; Revizyon 18'de sadeleştirildi). Solda mesafe ayarları (ad, uzunluk, Gun Time, durum,
/// Select Lap Type, zaman referansı; Min / Max Lap Time ve Lap Distance kapalı "Gelişmiş Ayarlar" bölümünde), sağda kontrol noktaları
/// kompakt satırlarda: ikon, ad, km, sil. Start elle eklenir (km 0, silinebilir), ara TP'lerin adı ve km'si kullanıcıdan, satırlar km'ye
/// göre sıralanır; Finish en altta sabit (km = mesafe uzunluğu, silinemez; Revizyon 31: birden fazla Finish noktası varsa ölçüm noktası
/// seçilir, varsayılan ana makinedeki ortak Finish; başka Finish noktası TP olarak eklenebilir). Altta yalnızca Kaydet / Vazgeç. Reader atamaları,
/// saat senkronizasyonu ve Start / Finish lokasyonu bu pencerede yoktur (Reader Yönetimi); kayıtlı değerler korunur.
/// </summary>
public sealed class DistanceEditorWindow : FormDialog
{
    private readonly EventRuntime _rt;
    private readonly DistanceEditorActions _actions;
    private readonly ObservableCollection<DistanceItem> _items = [];
    private readonly ListBox _list;
    private readonly TextBox _name, _length, _laps, _maxLap, _lapDistance;
    private readonly DurationBoxes _minLap;   // Revizyon 42: En Kısa Geçerli Derece (Saat / Dakika / Saniye)
    private readonly ComboBox _lapType, _splitBase, _windowMode;
    private readonly TextBox _window;
    private readonly TextBlock _status, _message, _title, _gun, _clock, _windowInfo;
    private readonly StackPanel _rowsPanel = new();
    private readonly FrameworkElement _raceFields, _pointsArea, _groupNote, _advanced;
    private readonly Button _add, _addStart, _advancedToggle;
    /// <summary>Revizyon 16: yüklenen parkurdaki Start noktası (çıkarılıp yeniden eklenirse aynı nokta kullanılır); yoksa 0.</summary>
    private int _courseStartId;
    private DistanceItem? _current;
    private string _loadedState = "";
    private bool _suppress;
    private readonly bool _single;
    private readonly bool _setup;
    private readonly int _singleRaceId;

    public ObservableCollection<DistancePointRow> Rows { get; } = [];

    private static bool En => Loc.Instance.Language == "en";
    private static string L(string tr, string en) => En ? en : tr;
    private static string KmText(double m) => MetreInput.Text(m);
    private static string AdvancedText(bool open) => (open ? "▾ " : "▸ ") + L("Gelişmiş Ayarlar", "Advanced Settings");

    /// <summary>
    /// <paramref name="single"/> = true: kartın düzenleme ikonundan açılan pencere — yalnızca o mesafe. false: Mesafeler başlığındaki
    /// yönetim ikonundan açılan pencere (solda ayrıca mesafe / grup listesi, yeni, sil, sporculara ata).
    /// </summary>
    /// <param name="setup">Revizyon 43-B: Kurulum Sihirbazı'ndan açıldı — uzunluk, tur ve En Kısa Geçerli Derece ana bölümde (gelişmişte değil).</param>
    internal DistanceEditorWindow(EventRuntime rt, DistanceEditorActions actions, Window owner, int selectRaceId, bool single = false, bool setup = false)
        : base(single ? L("Mesafe Düzenle", "Edit Distance") : L("Mesafe Yönetimi", "Distances"), owner, single ? 700 : 900, L("Kaydet", "Save"), showCancel: true)
    {
        _rt = rt;
        _actions = actions;
        _single = single;
        _setup = setup;
        _singleRaceId = selectRaceId;
        var res = Application.Current.Resources;

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(single ? 250 : 300) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        root.ColumnDefinitions.Add(new ColumnDefinition());

        // ---------------- sol: (yönetimde) mesafe listesi + mesafe ayarları
        var left = new StackPanel();
        var listSection = new StackPanel { Visibility = single ? Visibility.Collapsed : Visibility.Visible };
        left.Children.Add(listSection);
        listSection.Children.Add(Section(L("MESAFELER", "DISTANCES")));
        _list = new ListBox
        {
            ItemsSource = _items, Height = 150, DisplayMemberPath = nameof(DistanceItem.Label),
            BorderBrush = Theme.Brush("GridLineBrush"), BorderThickness = new Thickness(1),
        };
        _list.SelectionChanged += (_, e) => OnSelectionChanged(e);
        listSection.Children.Add(_list);
        var listBar = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        listBar.Children.Add(Mini(L("+ Yeni", "+ New"), () => RunListAction(() => _actions.NewDistanceOrGroup(this)), L("Yeni parkur mesafesi ya da yarış grubu", "New course distance or race group")));
        listBar.Children.Add(Mini(L("Sil", "Delete"), DeleteSelected, L("Sporcular ve chip kayıtları silinmez", "Athletes and chips are not deleted")));
        listBar.Children.Add(Mini(L("Sporculara Ata…", "Assign…"), () => RunListAction(() => _actions.Assign(_current is { RaceId: > 0 } c ? c.RaceId : null, this)),
            L("Tablodaki işaretli (yoksa seçili) sporculara mesafe / grup atar", "Assigns to checked (or selected) athletes in the table")));
        listSection.Children.Add(listBar);

        left.Children.Add(Section(L("MESAFE AYARLARI", "DISTANCE SETTINGS"), single ? 0 : 10));
        _name = new TextBox();
        left.Children.Add(Field(L("MESAFE ADI", "NAME"), _name));
        _length = new TextBox { FontFamily = new FontFamily("Consolas"), ToolTip = L("Metre olarak (ör. 350, 5000, 21097,5, 42195). Finish mesafesi bu değerdir.", "Metres (e.g. 350, 5000, 21097.5, 42195). Finish distance.") };
        _laps = new TextBox { FontFamily = new FontFamily("Consolas"), ToolTip = L("Tur sayısı (1–500)", "Laps (1–500)") };
        _minLap = new DurationBoxes();
        _maxLap = new TextBox { FontFamily = new FontFamily("Consolas"), ToolTip = L("ss:dd:sn — 00:00:00 = sınır yok", "hh:mm:ss — 00:00:00 = no limit") };
        _lapDistance = new TextBox { FontFamily = new FontFamily("Consolas"), ToolTip = L("Tur uzunluğu, metre (ör. 400 ya da 1500,5); 0 = kullanılmıyor (şimdilik yalnızca kaydedilir)", "Lap length in metres; 0 = not used") };
        var raceFields = new StackPanel();
        if (setup)
        {
            // Revizyon 43-B: kurulumda mesafe yalnızca bu pencereden yapılandırılır — uzunluk, tur ve En Kısa Geçerli Derece görünür.
            raceFields.Children.Add(Pair(Field(L("PARKUR UZUNLUĞU (m)", "COURSE LENGTH (m)"), _length), Field(L("TUR", "LAPS"), _laps)));
            raceFields.Children.Add(Field(L("EN KISA GEÇERLİ DERECE", "MINIMUM VALID TIME"), _minLap));
        }
        else raceFields.Children.Add(Field(L("PARKUR UZUNLUĞU (m)", "COURSE LENGTH (m)"), _length));
        // Gun Time (resmi start) yalnızca gösterilir; değiştirmek Manuel Start ekranındadır (resmi sonuçları etkiler).
        _gun = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 14, Margin = new Thickness(0, 2, 0, 0) };
        _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        var gunField = Field("GUN TIME", _gun);
        gunField.ToolTip = L("Resmi başlangıç zamanı; Manuel Start ekranından verilir.", "Official start; set in Manual Start.");
        raceFields.Children.Add(Pair(gunField, Field(L("DURUM", "STATUS"), _status)));

        _lapType = FormDialog.NewCombo([("Cumulative", (object?)LapType.Cumulative), ("Lap Time", (object?)LapType.LapTime)], LapType.Cumulative);
        _lapType.ToolTip = L("Cumulative: başlangıçtan birikimli. Lap Time: iki nokta arası.", "Cumulative: from the start. Lap Time: between points.");
        // Revizyon 85: kontrol noktası dereceleri her zaman resmi starttan (Gun Time). Seçenek bilgi amaçlı, değiştirilemez.
        _splitBase = FormDialog.NewCombo([("Gun Time (resmi start)", (object?)SplitBase.Gun)], SplitBase.Gun);
        _splitBase.IsEnabled = false;
        _splitBase.ToolTip = L("START, ara noktalar ve FINISH resmi yarış başlangıcından hesaplanır (Gun Time). Mat Time ayrıca hesaplanır.",
            "START, checkpoints and FINISH are measured from the official start (Gun Time). Mat Time is calculated separately.");
        ToolTipService.SetShowOnDisabled(_splitBase, true);
        raceFields.Children.Add(Pair(Field("SELECT LAP TYPE", _lapType), Field(L("ZAMAN REFERANSI", "TIME REFERENCE"), _splitBase)));

        // Revizyon 36: Start Geçiş Penceresi — yarışın genel değeri ya da mesafeye özel süre (parkur uzunluğundan türetilmez).
        _windowMode = FormDialog.NewCombo([(L("Genel ayar", "General"), (object?)false), (L("Mesafeye özel", "This distance"), (object?)true)], false);
        _windowMode.ToolTip = L("Genel değer: Ayarlar → Genel → bu yarış.", "General value: Settings → General → this event.");
        _window = new TextBox { FontFamily = new FontFamily("Consolas"), ToolTip = L("dakika:saniye — ör. 30:00 (resmi starttan itibaren)", "minutes:seconds — e.g. 30:00 (from the official start)") };
        _windowMode.SelectionChanged += (_, _) => SyncWindowMode();
        raceFields.Children.Add(Field(L("START GEÇİŞ PENCERESİ (dd:ss)", "START WINDOW (mm:ss)"), Pair(_windowMode, _window)));
        _windowInfo = new TextBlock { Style = (Style)res["Small"], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
        raceFields.Children.Add(_windowInfo);

        // Revizyon 18: Min / Max Lap Time ve Lap Distance (yönetimde Tur da) varsayılan olarak kapalı "Gelişmiş Ayarlar"da.
        var advanced = new StackPanel { Visibility = Visibility.Collapsed };
        // Revizyon 42: En Kısa Geçerli Derece tam genişlikte kendi satırında (Saat / Dakika / Saniye).
        if (!setup) advanced.Children.Add(Field(L("EN KISA GEÇERLİ DERECE (MIN LAP)", "MINIMUM VALID TIME (MIN LAP)"), _minLap));
        advanced.Children.Add(Pair(Field("MAX LAP TIME", _maxLap), Field(L("TUR UZUNLUĞU (m)", "LAP LENGTH (m)"), _lapDistance)));
        if (!single && !setup) advanced.Children.Add(Field(L("TUR", "LAPS"), _laps));
        _advanced = advanced;
        _advancedToggle = new Button
        {
            Content = AdvancedText(false), Style = (Style)res["MiniButton"], HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0),
            ToolTip = L("Min / Max Lap Time ve Lap Distance", "Min / Max Lap Time and Lap Distance"),
        };
        _advancedToggle.Click += (_, _) => AdvancedOpen = !AdvancedOpen;
        raceFields.Children.Add(_advancedToggle);
        raceFields.Children.Add(advanced);
        _raceFields = raceFields;
        left.Children.Add(raceFields);
        _length.TextChanged += (_, _) => SyncFinishKm();
        Grid.SetColumn(left, 0);
        root.Children.Add(left);

        // ---------------- sağ: kontrol noktaları (üstte yalnızca Start Ekle / TP Ekle)
        var right = new DockPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        _add = new Button { Content = L("+ TP Ekle", "+ Add TP"), Style = (Style)res["MiniButton"], Margin = new Thickness(6, 0, 0, 0), ToolTip = L("Kontrol noktası ekler; adını ve mesafesini (m) siz yazarsınız", "Adds a split point (distance in metres)") };
        _add.Click += (_, _) => OnAddTp();
        _addStart = new Button { Content = L("+ Start Ekle", "+ Add Start"), Style = (Style)res["MiniButton"], ToolTip = L("En üste Start (0 m) ekler", "Adds Start (0 m) at the top") };
        _addStart.Click += (_, _) => AddStart();
        DockPanel.SetDock(_add, Dock.Right);
        head.Children.Add(_add);
        DockPanel.SetDock(_addStart, Dock.Right);
        head.Children.Add(_addStart);
        _title = Section(L("KONTROL NOKTALARI", "CONTROL POINTS"));
        _title.Margin = new Thickness(0, 4, 0, 0);
        head.Children.Add(_title);
        DockPanel.SetDock(head, Dock.Top);
        right.Children.Add(head);

        var footer = new StackPanel();
        // Saat senkronizasyonu Reader Yönetimi'ndedir; burada yalnızca doğrulanmamış reader varsa kısa uyarı görünür.
        _clock = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0), Foreground = Theme.Brush("ReaderRedBrush"), Visibility = Visibility.Collapsed };
        footer.Children.Add(_clock);
        _message = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        footer.Children.Add(_message);
        DockPanel.SetDock(footer, Dock.Bottom);
        right.Children.Add(footer);

        var scroll = new ScrollViewer { Content = _rowsPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 360 };
        var group = new TextBlock
        {
            Text = L("Yarış grubunun parkuru yoktur; yalnızca adı değiştirilir.", "A race group has no course; only its name is edited here."),
            Style = (Style)res["Small"], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed,
        };
        var center = new Grid { VerticalAlignment = VerticalAlignment.Top };
        center.Children.Add(scroll);
        center.Children.Add(group);
        _pointsArea = scroll;
        _groupNote = group;
        right.Children.Add(center);
        Grid.SetColumn(right, 2);
        root.Children.Add(right);

        AddElement(root);
        // Kaydet: kaydeder ve kapanır (hata varsa pencere açık kalır, mesaj altta). Vazgeç: kaydetmeden kapanır.
        Validate = SaveCore;
        Rows.CollectionChanged += (_, _) => RebuildRows();
        Reload(selectRaceId, 0);
    }

    /// <summary>Gelişmiş Ayarlar bölümü açık mı (varsayılan kapalı).</summary>
    public bool AdvancedOpen
    {
        get => _advanced.Visibility == Visibility.Visible;
        set
        {
            _advanced.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            _advancedToggle.Content = AdvancedText(value);
        }
    }

    // ================================================================== liste

    private void Reload(int raceId, int groupId)
    {
        _suppress = true;
        _items.Clear();
        foreach (var r in _rt.Engine.Races)
        {
            if (_single && r.Id != _singleRaceId) continue;
            _items.Add(new DistanceItem(L("Parkur mesafesi", "Course distance"), r.Name, MetreInput.Display(r.DistanceM),
                _rt.Engine.GetSummary(r.Id).Registered.ToString("N0"), r.Id, 0));
        }
        var groupCounts = _rt.Engine.GetPanelCounts().Groups;
        foreach (var g in _rt.Groups.Where(_ => !_single))
        {
            _items.Add(new DistanceItem(L("Yarış grubu", "Race group"), g.Name, "—", (groupCounts.GetValueOrDefault(g.Id)?.Registered ?? 0).ToString("N0"), 0, g.Id));
        }
        var pick = _items.FirstOrDefault(i => (raceId > 0 && i.RaceId == raceId) || (groupId > 0 && i.GroupId == groupId)) ?? _items.FirstOrDefault();
        _list.SelectedItem = pick;
        _suppress = false;
        if (pick is not null) Load(pick);
        else Clear();
    }

    private void OnSelectionChanged(SelectionChangedEventArgs e)
    {
        if (_suppress || _list.SelectedItem is not DistanceItem next || ReferenceEquals(next, _current)) return;
        if (!ConfirmLeave())
        {
            _suppress = true;
            _list.SelectedItem = _current;
            _suppress = false;
            return;
        }
        Load(next);
    }

    /// <summary>Kaydedilmemiş değişiklik varsa sorar: Evet = kaydet, Hayır = bırak, İptal = kal. Devam edilebilirse true.</summary>
    private bool ConfirmLeave()
    {
        if (!IsDirty) return true;
        var answer = MessageBox.Show(this, L($"\"{_current?.Name}\" için kaydedilmemiş değişiklikler var. Kaydedilsin mi?", $"\"{_current?.Name}\" has unsaved changes. Save them?"),
            Loc.T("Dlg.Confirm"), MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return answer switch { MessageBoxResult.Yes => Save(), MessageBoxResult.No => true, _ => false };
    }

    private async void RunListAction(Func<Task> action) => await Safely("Mesafe listesi işlemi", async () =>
    {
        if (!ConfirmLeave()) return;
        var keep = _current;
        await action();
        _actions.AfterSave();
        var before = _items.Select(i => (i.RaceId, i.GroupId)).ToHashSet();
        Reload(keep?.RaceId ?? 0, keep?.GroupId ?? 0);
        // Yeni oluşturulan mesafe / grup varsa o seçilir.
        if (_items.FirstOrDefault(i => !before.Contains((i.RaceId, i.GroupId))) is { } created) { _list.SelectedItem = created; Load(created); }
    });

    /// <summary>Revizyon 49: olay işleyicisinden başlayan işlem — hata günlüğe ayrıntılı yazılır ve kullanıcıya gösterilir (programı kapatmaz).</summary>
    private async Task Safely(string what, Func<Task> body)
    {
        try { await body(); }
        catch (Exception ex)
        {
            _rt.LogError(what, ex);
            FormDialog.Error(this, what + " tamamlanamadı:\n" + ex.Message);
        }
    }

    private void RunListAction(Action action) => RunListAction(() => { action(); return Task.CompletedTask; });

    private async void DeleteSelected() => await Safely("Mesafe / grup silme", DeleteSelectedAsync);

    private async Task DeleteSelectedAsync()
    {
        if (_current is not { } item) return;
        if (item.GroupId > 0)
        {
            string gm = L($"\"{item.Name}\" yarış grubu silinsin mi?\n\nBu gruptaki {item.Athletes} sporcu SİLİNMEZ; parkur mesafesi, göğüs no, chip ve ham okumaları korunur. Yalnızca grupları boş kalır.",
                          $"Delete race group \"{item.Name}\"?\n\nThe {item.Athletes} athletes in it are NOT deleted; only their group becomes empty.");
            if (!FormDialog.Confirm(this, gm)) return;
            _actions.DeleteGroup(item.GroupId, item.Name);
        }
        else
        {
            int count = _rt.Engine.GetSummary(item.RaceId).Registered;
            // Revizyon 43: ilişkili kayıtlar (sporcu, chip, reader, ham okuma, resmi start) sayılarıyla; hiçbiri silinmez.
            string message = L(_rt.GetDistanceDeleteImpact(item.RaceId).Question(),
                               $"Delete \"{item.Name}\"?\n\nThe {count:N0} athletes in it are NOT deleted; they become \"No Distance Assigned\".");
            if (!FormDialog.Confirm(this, message)) return;
            await _actions.DeleteRace(item.RaceId, item.Name, this);
        }
        _actions.AfterSave();
        _current = null;
        _loadedState = "";
        Reload(0, 0);
    }

    // ================================================================== seçili mesafe

    private Race? CurrentRace => _current is { RaceId: > 0 } c ? _rt.Engine.Races.FirstOrDefault(r => r.Id == c.RaceId) : null;

    private void Clear()
    {
        _current = null;
        Rows.Clear();
        _name.Text = "";
        _loadedState = "";
        _add.IsEnabled = _addStart.IsEnabled = false;
    }

    private void Load(DistanceItem item)
    {
        _current = item;
        _message.Text = "";
        if (item.GroupId > 0 && _rt.Groups.FirstOrDefault(g => g.Id == item.GroupId) is { } group)
        {
            _name.Text = group.Name;
            _raceFields.Visibility = Visibility.Collapsed;
            _pointsArea.Visibility = Visibility.Collapsed;
            _clock.Visibility = Visibility.Collapsed;
            _groupNote.Visibility = Visibility.Visible;
            _add.IsEnabled = _addStart.IsEnabled = false;
            Rows.Clear();
            _loadedState = State();
            return;
        }
        var race = CurrentRace;
        if (race is null)
        {
            Clear();
            return;
        }
        _raceFields.Visibility = Visibility.Visible;
        _pointsArea.Visibility = Visibility.Visible;
        _groupNote.Visibility = Visibility.Collapsed;
        _add.IsEnabled = true;
        if (_single) Title = L("Mesafe Düzenle — ", "Edit Distance — ") + race.Name;
        _name.Text = race.Name;
        _length.Text = MetreInput.Text(race.DistanceM);
        _laps.Text = race.Laps.ToString(CultureInfo.InvariantCulture);
        _minLap.Seconds = race.MinLapSeconds;
        _maxLap.Text = DurationText(race.MaxLapSeconds);
        _lapDistance.Text = race.LapDistanceM > 0 ? MetreInput.Text(race.LapDistanceM) : "0";
        _lapType.SelectedValue = race.LapType;
        _splitBase.SelectedValue = SplitBase.Gun;   // Revizyon 85: tek referans
        _windowMode.SelectedValue = race.StartWindowSeconds > 0;
        _window.Text = EventRuntime.StartWindowText(race.StartWindowSeconds > 0 ? race.StartWindowSeconds : _rt.StartWindowSeconds);
        SyncWindowMode();
        RefreshWindowInfo(race);
        _gun.Text = race.GunTime is { } g0 ? g0.ToString("HH:mm:ss", CultureInfo.InvariantCulture) : "—";
        _status.Text = race.GunTime is { } gun
            ? L("Başladı", "Started") + (_rt.Now >= gun ? $" · {(_rt.Now - gun):hh\\:mm\\:ss}" : "")
            : L("Başlamadı", "Not started");
        _status.Foreground = race.GunTime is null ? Theme.Brush("MutedBrush") : Theme.Brush("AccentBrush");

        // Revizyon 53: satırlar motorla aynı parkur görünümünden — ortak halıda en üstte Start (0 m, Finish ile aynı fiziksel nokta).
        var readers = _rt.Readers.Select(r => r.Config).ToList();
        var rows = _rt.GetCourseRows(race.Id).Select(e => e.SharedMat ? SharedMatRow(e.Point, readers, race.Id) : NewRow(e.Point, e.DistanceM, readers, race.Id)).ToList();
        // Yalnızca Finish sabittir (en altta; eksikse ana Finish eklenir). Start kendiliğinden eklenmez — kullanıcı "Start Ekle" ile ekler.
        if (rows.Count == 0 || rows[^1].Kind != PointKind.Finish)
        {
            var p = _rt.MainFinish is { } mf && rows.All(r => r.PointId != mf.Id) ? mf : _rt.Engine.Points.FirstOrDefault(x => x.Kind == PointKind.Finish && rows.All(r => r.PointId != x.Id));
            rows.Add(p is not null ? NewRow(p, race.DistanceM, readers, race.Id) : new DistancePointRow { Kind = PointKind.Finish, Name = "Finish", Readers = L("Atanmadı", "Not assigned") });
        }
        rows[^1].IsFixed = true;
        if (rows[0].Kind == PointKind.Start) rows[0].Km = "0";
        _courseStartId = rows[0] is { Kind: PointKind.Start, IsSharedMat: false } ? rows[0].PointId : 0;
        _suppress = true;
        Rows.Clear();
        foreach (var r in rows) Rows.Add(r);
        _suppress = false;
        RebuildRows();
        SyncFinishKm();
        RefreshClock();
        _loadedState = State();
    }

    /// <summary>
    /// Saat senkronizasyonu Reader Yönetimi'ndedir; burada yalnızca bu mesafenin noktalarındaki bir reader'ın saati doğrulanmadıysa kısa
    /// uyarı görünür (simülasyon ya da doğrulanmış saatte satır gizli).
    /// </summary>
    private void RefreshClock()
    {
        var pointIds = Rows.Select(r => r.PointId).Where(id => id > 0).ToHashSet();
        var readers = _rt.Readers.Select(r => r.Config).Where(r => pointIds.Contains(r.PointId)).Select(r => r.Id).ToHashSet();
        var warn = _rt.GetClockStatuses().Where(s => readers.Contains(s.ReaderId) && s.NeedsWarning).ToList();
        _clock.Text = warn.Count == 0 ? "" : L("⚠ Saat doğrulanmadı: ", "⚠ Clock not verified: ") + string.Join(", ", warn.Select(s => s.ReaderName));
        _clock.ToolTip = L("Saat Senkronizasyonu: Reader Yönetimi / Veri menüsü", "Clock sync: Reader Management / Data menu");
        _clock.Visibility = warn.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private DistancePointRow NewRow(TimingPoint p, double distanceM, List<ReaderConfig> readers, int raceId)
    {
        var names = readers.Where(r => r.PointId == p.Id).Select(r => r.Name + (OpsStatus.ComputerLabel(_rt, r) is { Length: > 0 } pc ? $" ({pc})" : "")).ToList();
        return new DistancePointRow
        {
            PointId = p.Id, Kind = p.Kind, Name = p.Name, Km = KmText(distanceM),
            Readers = names.Count > 0 ? string.Join(", ", names) : L("Atanmadı", "Not assigned"),
            Shared = string.Join(", ", _rt.RacesUsingPoint(p.Id, raceId, includeDefault: true)),
        };
    }

    private string SharedMatTip => L("Start / Finish aynı yerde: Start (0 m) ve Finish aynı fiziksel nokta ve aynı cihazlardır; iki ayrı geçiş olarak hesaplanır. " +
                                     "Kaldırmak için kurulumdaki \"Start / Finish Aynı Yer\" işaretini kaldırın.",
                                     "Start and Finish share one mat: same point and devices, two separate passes.");

    /// <summary>Revizyon 53: ortak halının Start satırı — Finish noktasının cihazları, 0 m, ad "Start".</summary>
    private DistancePointRow SharedMatRow(TimingPoint finish, List<ReaderConfig> readers, int raceId)
    {
        var f = NewRow(finish, 0, readers, raceId);
        return new DistancePointRow { PointId = finish.Id, Kind = PointKind.Start, IsSharedMat = true, Name = "Start", Km = "0", Readers = f.Readers };
    }

    /// <summary>Finish km'si mesafe uzunluğudur (soldaki Uzunluk alanından değişir).</summary>
    private void SyncFinishKm()
    {
        if (Rows.Count == 0 || Rows[^1] is not { IsFixed: true, Kind: PointKind.Finish } finish) return;
        if (MetreInput.TryParse(_length.Text, out double m) && m > 0) finish.Km = KmText(m);
    }

    /// <summary>Değişiklik denetimi için alanların ve satırların metin özeti.</summary>
    private string State() =>
        string.Join("|", _name.Text.Trim(), _length.Text.Trim(), _laps.Text.Trim(), _minLap.RawText, _maxLap.Text.Trim(), _lapDistance.Text.Trim(),
            _lapType.SelectedValue, _splitBase.SelectedValue, _windowMode.SelectedValue, _window.Text.Trim()) + "#" +
        string.Join(";", Rows.Select(r => $"{r.PointId}:{r.Kind}:{r.Name.Trim()}:{r.Km.Trim()}"));

    public bool IsDirty => _current is not null && State() != _loadedState;

    // ================================================================== satırlar

    /// <summary>Satır sütunları: ikon | ad | (Finish: Ana Makine) | km | sil / kilit.</summary>
    private static Grid RowGrid()
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        return g;
    }

    private void RebuildRows()
    {
        if (_suppress) return;
        _rowsPanel.Children.Clear();
        var res = Application.Current.Resources;
        var icon = (FontFamily)res["IconFont"];
        // Revizyon 52: ortak Start / Finish mesafesinde ayrı Start eklenmez (Start = Finish noktası).
        bool sharedMat = CurrentRace is { } cr && _rt.ForbidsSeparateStart(cr);
        _addStart.IsEnabled = _add.IsEnabled && !HasStart && !sharedMat;
        _addStart.ToolTip = sharedMat ? L("Start / Finish aynı yerde: Start, Finish noktasıdır; ayrı Start eklenmez.", "Start and Finish share one mat: no separate Start.") : L("En üste Start (0 m) ekler", "Adds Start (0 m) at the top");
        ToolTipService.SetShowOnDisabled(_addStart, true);
        foreach (var row in Rows)
        {
            bool isStart = row.Kind == PointKind.Start;
            bool isFinish = row.IsFixed && row.Kind == PointKind.Finish;
            bool kmLocked = row.IsFixed || isStart; // Start 0 km, Finish = mesafe uzunluğu
            var g = RowGrid();
            Put(g, 0, new TextBlock
            {
                Text = row.Icon, FontFamily = icon, FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
                Foreground = row.Kind == PointKind.Checkpoint ? Theme.Brush("MutedBrush") : Theme.Brush("AccentBrush"), ToolTip = row.KindText,
            });

            var name = new TextBox { Margin = new Thickness(4, 0, 6, 0), VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 40, ToolTip = row.KindText };
            name.SetBinding(TextBox.TextProperty, new Binding(nameof(DistancePointRow.Name)) { Source = row, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            // Revizyon 16: ortak noktanın adı tek mesafeden değiştirilemez (diğer mesafeyi etkilerdi).
            if (row.PointId > 0 && row.Shared.Length > 0)
            {
                name.IsReadOnly = true;
                name.Foreground = Theme.Brush("MutedBrush");
                name.ToolTip = L("Ortak nokta: adı burada değiştirilemez", "Shared point: name cannot be changed here");
            }
            Put(g, 1, name);

            // Revizyon 31: Finish noktası adı Reader Yönetimi'nde tanımlanır; buradan değiştirilmez (ortak / başka mesafede TP olabilir).
            if (row.Kind == PointKind.Finish && row.PointId > 0)
            {
                name.IsReadOnly = true;
                name.Foreground = Theme.Brush("MutedBrush");
                name.ToolTip = L("Finish ölçüm noktası: adı Reader Yönetimi'nde değiştirilir", "Finish point: rename it in Reader Management");
            }
            // Revizyon 53: ortak halının Start satırı Finish ile aynı fiziksel nokta ve cihazlardır; adı / yeri buradan değişmez.
            if (row.IsSharedMat)
            {
                name.IsReadOnly = true;
                name.Foreground = Theme.Brush("MutedBrush");
                name.ToolTip = SharedMatTip;
                Put(g, 2, new TextBlock
                {
                    Text = L("Finish ile aynı yer", "Same mat as Finish"), Style = (Style)res["Small"], FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush("AccentBrush"),
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), ToolTip = SharedMatTip,
                });
            }

            if (isFinish)
            {
                var finishes = _rt.FinishPoints;
                if (finishes.Count > 1)
                {
                    Put(g, 2, FinishPicker(row, finishes));
                }
                else
                {
                    Put(g, 2, new TextBlock
                    {
                        Text = L("Ana Makine", "Main PC"), Style = (Style)res["Small"], FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush("AccentBrush"),
                        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
                        ToolTip = L("Ortak Finish: ana bilgisayar. Ayrı Finish alanı için Reader Yönetimi'nden yeni Finish noktası tanımlayın.",
                                    "Common Finish: main computer. Define another Finish point in Reader Management for a separate finish area."),
                    });
                }
            }

            var kmPanel = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            var kmLabel = new TextBlock { Text = "m", Style = (Style)res["Small"], VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            DockPanel.SetDock(kmLabel, Dock.Right);
            kmPanel.Children.Add(kmLabel);
            var km = new TextBox
            {
                FontFamily = new FontFamily("Consolas"), TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center,
                IsReadOnly = kmLocked, Focusable = !kmLocked,
                ToolTip = isStart ? L("Start her zaman 0 m", "Start is always 0 m")
                        : isFinish ? L("Parkur uzunluğu (m)", "Course length (m)")
                        : L("Kontrol noktası mesafesi (m), ör. 5000 ya da 21097,5", "Checkpoint distance (m), e.g. 5000 or 21097.5"),
            };
            if (kmLocked) km.Foreground = Theme.Brush("MutedBrush");
            km.SetBinding(TextBox.TextProperty, new Binding(nameof(DistancePointRow.Km)) { Source = row, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            // Revizyon 18: km girilince ara noktalar km'ye göre sıralanır.
            if (!kmLocked) km.LostKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(() => SortByKm(), System.Windows.Threading.DispatcherPriority.Background);
            kmPanel.Children.Add(km);
            Put(g, 3, kmPanel);

            Put(g, 4, isFinish || row.IsSharedMat
                ? new TextBlock { Text = "", FontFamily = icon, FontSize = 12, Foreground = Theme.Brush("MutedBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                                  ToolTip = row.IsSharedMat ? SharedMatTip : L("Finish sabittir: silinemez", "Finish is fixed: cannot be removed") }
                : IconButton("", L("Sil", "Remove"), () => Remove(row)));

            _rowsPanel.Children.Add(new Border
            {
                Child = g, BorderBrush = isFinish ? Theme.Brush("AccentDimBrush") : Theme.Brush("GridLineBrush"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2), Padding = new Thickness(6, 3, 4, 3), Margin = new Thickness(0, 0, 0, 3), Background = Theme.Brush("InputBrush"),
                Tag = row,
            });
        }
    }

    /// <summary>
    /// Revizyon 31: Finish satırındaki ölçüm noktası seçimi (yalnızca birden fazla Finish noktası varsa). Ana Finish "(Ana Makine)" ile
    /// işaretlenir. Seçim satırın noktasını değiştirir; kayıt Kaydet ile yapılır (ham okumalar değişmez).
    /// </summary>
    private ComboBox FinishPicker(DistancePointRow row, IReadOnlyList<TimingPoint> finishes)
    {
        int mainId = _rt.MainFinish?.Id ?? 0;
        var combo = FormDialog.NewCombo([.. finishes.Select(p => (p.Name + (p.Id == mainId ? L(" (Ana Makine)", " (Main PC)") : ""), (object?)p.Id))], row.PointId);
        combo.MinWidth = 150;
        combo.Margin = new Thickness(0, 0, 8, 0);
        combo.ToolTip = L("Bu mesafenin Finish ölçüm noktası. Sporcunun geçerli finish'i yalnızca bu noktadan alınır.",
                          "This distance's Finish point. Valid finishes come only from this point.");
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedValue is not int id || id == row.PointId) return;
            SelectFinish(row, id);
        };
        return combo;
    }

    /// <summary>Revizyon 31: Finish satırının noktasını seçilen Finish ölçüm noktası yapar (yalnızca pencere; kayıt Kaydet ile).</summary>
    public bool SelectFinish(DistancePointRow row, int finishPointId)
    {
        if (!row.IsFixed || CurrentRace is not { } race || _rt.FinishPoints.FirstOrDefault(p => p.Id == finishPointId) is not { } p) return false;
        var fresh = NewRow(p, 0, [.. _rt.Readers.Select(r => r.Config)], race.Id);
        row.PointId = p.Id;
        row.Name = p.Name;
        row.Readers = fresh.Readers;
        row.Shared = fresh.Shared;
        Dispatcher.BeginInvoke(RebuildRows, System.Windows.Threading.DispatcherPriority.Background);
        return true;
    }

    /// <summary>
    /// Revizyon 31: başka bir Finish ölçüm noktasını bu mesafede ara nokta (TP) olarak ekler (ör. 10K'nın Finish alanı 21K için ara geçiş).
    /// km kullanıcı tarafından girilir. Bu mesafenin kendi Finish'i ya da parkurda zaten olan nokta eklenmez (null).
    /// </summary>
    public DistancePointRow? AddFinishAsTp(int finishPointId)
    {
        if (CurrentRace is not { } race || Rows.Any(r => r.PointId == finishPointId)
            || _rt.FinishPoints.FirstOrDefault(p => p.Id == finishPointId) is not { } p) return null;
        var fresh = NewRow(p, 0, [.. _rt.Readers.Select(r => r.Config)], race.Id);
        var row = new DistancePointRow { PointId = p.Id, Kind = PointKind.Finish, Name = p.Name, Km = "", Readers = fresh.Readers, Shared = fresh.Shared };
        Rows.Insert(Math.Max(FirstTpIndex, Rows.Count - 1), row);
        return row;
    }

    /// <summary>"+ TP Ekle" düğmesi: birden fazla Finish noktası varsa menü (yeni TP / Finish noktasını TP olarak); yoksa doğrudan yeni TP.</summary>
    private void OnAddTp()
    {
        var others = CurrentRace is null ? [] : _rt.FinishPoints.Where(p => Rows.All(r => r.PointId != p.Id)).ToList();
        if (others.Count == 0)
        {
            AddPoint("", "", focus: true);
            return;
        }
        var menu = new ContextMenu { PlacementTarget = _add, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var plain = new MenuItem { Header = L("Yeni ara nokta (TP)", "New split point (TP)") };
        plain.Click += (_, _) => AddPoint("", "", focus: true);
        menu.Items.Add(plain);
        menu.Items.Add(new Separator());
        foreach (var p in others)
        {
            var item = new MenuItem { Header = L($"Finish noktası TP olarak: {p.Name}", $"Finish point as TP: {p.Name}") };
            item.Click += (_, _) => AddFinishAsTp(p.Id);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private static void Put(Grid g, int column, UIElement element)
    {
        Grid.SetColumn(element, column);
        g.Children.Add(element);
    }

    private static Button IconButton(string glyph, string tip, Action click)
    {
        var b = new Button
        {
            Content = glyph, FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 11, Width = 24, Height = 22,
            Padding = new Thickness(0), ToolTip = tip, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Right,
        };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Yeni ara nokta: Finish'in hemen önüne (km verilmişse km sırasına göre doğru yere).</summary>
    public DistancePointRow AddPoint(string name, string km, bool focus = false)
    {
        var row = new DistancePointRow { Kind = PointKind.Checkpoint, Name = name, Km = km, Readers = L("Atanmadı", "Not assigned") };
        int at = Math.Max(FirstTpIndex, Rows.Count - 1);
        if (MetreInput.TryParse(km, out double m) && m > 0)
        {
            for (int i = FirstTpIndex; i < Rows.Count - 1; i++)
            {
                if (MetreInput.TryParse(Rows[i].Km, out double other) && other > m) { at = i; break; }
            }
        }
        Rows.Insert(at, row);
        if (focus)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (_rowsPanel.Children.OfType<Border>().FirstOrDefault(b => ReferenceEquals(b.Tag, row)) is { Child: Grid g }
                    && g.Children.OfType<TextBox>().FirstOrDefault() is { } box)
                {
                    box.Focus();
                    box.BringIntoView();
                }
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
        return row;
    }

    /// <summary>
    /// Revizyon 18: ara noktaları km değerine göre sıralar (Start en üstte, Finish en altta kalır; km'si okunamayan satır Finish'in
    /// önüne gider, kayıtta hata verir). Sıra değiştiyse true.
    /// </summary>
    public bool SortByKm()
    {
        int first = FirstTpIndex, last = Rows.Count - 1; // last = Finish
        if (last - first < 2) return false;
        var tps = Rows.Skip(first).Take(last - first).ToList();
        var sorted = tps.OrderBy(r => MetreInput.TryParse(r.Km, out double m) && r.Km.Trim().Length > 0 ? m : double.MaxValue).ToList();
        if (sorted.SequenceEqual(tps)) return false;
        for (int i = 0; i < sorted.Count; i++)
        {
            int from = Rows.IndexOf(sorted[i]);
            if (from != first + i) Rows.Move(from, first + i);
        }
        return true;
    }

    /// <summary>Parkurda Start satırı var mı (en üstte).</summary>
    public bool HasStart => Rows.Count > 0 && Rows[0].Kind == PointKind.Start;

    /// <summary>İlk ara noktanın sırası: Start varsa 1, yoksa 0.</summary>
    private int FirstTpIndex => HasStart ? 1 : 0;

    /// <summary>
    /// Start halısını parkurun en üstüne ekler (km 0). Revizyon 16: başka mesafenin Start noktası kullanılmaz — bu mesafenin parkurunda
    /// kayıtlı Start varsa (çıkarılıp yeniden ekleniyorsa) o, yoksa kayıtta bu mesafeye ait yeni "Start" noktası oluşur. Zaten Start varsa null.
    /// </summary>
    public DistancePointRow? AddStart()
    {
        if (HasStart || CurrentRace is not { } race || _rt.ForbidsSeparateStart(race)) return null; // Revizyon 52
        var readers = _rt.Readers.Select(r => r.Config).ToList();
        var own = _courseStartId > 0 ? _rt.Engine.Points.FirstOrDefault(p => p.Id == _courseStartId && p.Kind == PointKind.Start) : null;
        var row = own is not null ? NewRow(own, 0, readers, race.Id) : new DistancePointRow { Kind = PointKind.Start, Name = "Start", Km = "0", Readers = L("Atanmadı", "Not assigned") };
        row.Km = "0";
        Rows.Insert(0, row);
        return row;
    }

    /// <summary>
    /// Revizyon 16 altyapısı: başka mesafelerin parkurundaki, bu parkurda olmayan TP noktaları (aynı fiziksel reader'ı birden fazla
    /// mesafede kullanma). Revizyon 18'de pencerede düğmesi yok; altyapı ve tanılama için korunur.
    /// </summary>
    public IReadOnlyList<TimingPoint> SharedCandidates()
    {
        if (CurrentRace is not { } race) return [];
        var used = _rt.Db.GetCoursePoints().Where(c => c.RaceId != race.Id).Select(c => c.PointId).ToHashSet();
        return [.. _rt.Engine.Points.Where(p => p.Kind == PointKind.Checkpoint && used.Contains(p.Id) && Rows.All(r => r.PointId != p.Id))
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Id)];
    }

    /// <summary>
    /// Revizyon 16 altyapısı: başka mesafenin TP noktasını (aynı reader / ham okumalar) bu mesafeye ekler. km başlangıçta diğer mesafedeki
    /// değerdir ve bu mesafe için değiştirilebilir; ad ortaktır (buradan değiştirilemez). Aday değilse null.
    /// </summary>
    public DistancePointRow? AddShared(int pointId)
    {
        if (CurrentRace is not { } race || SharedCandidates().FirstOrDefault(p => p.Id == pointId) is not { } p) return null;
        double km = _rt.Db.GetCoursePoints().FirstOrDefault(c => c.PointId == p.Id && c.RaceId != race.Id)?.DistanceM ?? p.DistanceM;
        var row = AddPoint(p.Name, KmText(km));
        var shared = NewRow(p, km, [.. _rt.Readers.Select(r => r.Config)], race.Id);
        row.PointId = shared.PointId;
        row.Readers = shared.Readers;
        row.Shared = shared.Shared;
        RebuildRows();
        return row;
    }

    /// <summary>Start ya da ara noktayı parkurdan çıkarır (yarıştan silinmez). Sabit Finish çıkarılamaz (false).</summary>
    public bool Remove(DistancePointRow row)
    {
        if (row.IsFixed || row.IsSharedMat) return false; // Revizyon 53: ortak halının Start satırı silinmez
        Rows.Remove(row);
        return true;
    }

    // ================================================================== kaydet

    /// <summary>Satırları çalışma katmanının beklediği biçime çevirir. Start km = 0; Finish km = mesafe uzunluğu (girilmişse).</summary>
    private (List<CourseEditItem>? Items, string? Error) BuildItems(double lengthM)
    {
        var items = new List<CourseEditItem>();
        for (int i = 0; i < Rows.Count; i++)
        {
            var r = Rows[i];
            if (r.IsSharedMat) continue; // Revizyon 53: ortak halının Start satırı Finish noktasıdır, ayrı nokta kaydı yok
            double m;
            if (r.Kind == PointKind.Start) m = 0;
            else if (r.IsFixed && r.Kind == PointKind.Finish && lengthM > 0) m = lengthM;
            else if (!MetreInput.TryParse(r.Km, out m))
            {
                return (null, L($"\"{r.Name.Trim()}\": mesafe (m) okunamadı (ör. 5000 ya da 21097,5; negatif olamaz).",
                                $"\"{r.Name.Trim()}\": distance (m) not readable (e.g. 5000 or 21097.5); it cannot be negative."));
            }
            items.Add(new CourseEditItem(r.PointId, r.Name, r.Kind, m));
        }
        return (items, null);
    }

    /// <summary>Seçili mesafeyi (ya da grup adını) kaydeder, pencere açık kalır. Başarılıysa true; hata metni pencerede gösterilir.</summary>
    public bool Save()
    {
        string? error = SaveCore();
        _message.Text = error ?? L("Kaydedildi.", "Saved.");
        _message.Foreground = error is null ? Theme.Brush("GreenBrush") : Theme.Brush("RedBrush");
        return error is null;
    }

    private string? SaveCore()
    {
        if (_current is not { } item) return L("Mesafe seçin.", "Select a distance.");
        try
        {
            if (item.GroupId > 0)
            {
                var group = _rt.Groups.First(g => g.Id == item.GroupId);
                if (_name.Text.Trim() != group.Name) _rt.SaveGroup(group with { Name = _name.Text });
                _actions.AfterSave();
                Reload(0, item.GroupId);
                return null;
            }
            var race = CurrentRace ?? throw new InvalidOperationException(L("Mesafe bulunamadı (başka pencerede silinmiş olabilir).", "Distance not found."));
            if (_name.Text.Trim().Length == 0) return L("Mesafe adı boş olamaz.", "Name cannot be empty.");
            // Revizyon 43-C: uzunluk metre (ondalıklı). Kurulumda zorunlu; mevcut yarışta değiştirilmeyen eski değer olduğu gibi kabul edilir.
            if (!MetreInput.TryParse(_length.Text, out double length)) return L("Parkur uzunluğu: metre girin (ör. 5000, 21097,5, 42195); negatif olamaz.", "Course length: enter metres (e.g. 5000, 21097.5, 42195).");
            if ((_setup || length != race.DistanceM) && MetreInput.CheckRaceLength(length, required: _setup) is { } lengthError) return lengthError;
            if (!int.TryParse(_laps.Text, out int laps) || laps is < 1 or > 500) return Advanced(L("Tur sayısı 1–500 olmalı.", "Laps must be 1–500."));
            if (!_minLap.TryGetSeconds(out int minLap, out string? minError)) return Advanced(L("En Kısa Geçerli Derece: ", "Minimum valid time: ") + minError);
            if (!TryParseDuration(_maxLap.Text, out int maxLap)) return Advanced(L("Max Lap Time: ss:dd:sn yazın (ör. 01:30:00).", "Max Lap Time: enter hh:mm:ss."));
            if (minLap > 0 && maxLap > 0 && maxLap <= minLap) return Advanced(L("Max Lap Time, Min Lap Time'dan büyük olmalı.", "Max Lap Time must be greater than Min Lap Time."));
            string lapDistanceText = _lapDistance.Text.Trim();
            if (!MetreInput.TryParse(lapDistanceText == "0" ? "" : lapDistanceText, out double lapDistance))
            {
                return Advanced(L("Tur uzunluğu: metre yazın (ör. 400 ya da 1500,5); 0 = kullanılmıyor.", "Lap length: metres (e.g. 400 or 1500.5); 0 = not used."));
            }
            int windowSeconds = 0;
            if (_windowMode.SelectedValue is true && !EventRuntime.TryParseStartWindow(_window.Text, out windowSeconds))
            {
                return L("Start Geçiş Penceresi: dakika:saniye yazın (ör. 30:00); 00:01 ile 360:00 arası.", "Start window: enter minutes:seconds (e.g. 30:00); 00:01 to 360:00.");
            }
            var lapType = _lapType.SelectedValue is LapType lt ? lt : LapType.Cumulative;
            var splitBase = _splitBase.SelectedValue is SplitBase sb ? sb : SplitBase.Gun;
            SortByKm();
            var (items, buildError) = BuildItems(length);
            if (buildError is not null) return buildError;
            if (_rt.ValidateDistanceCourse(race.Id, items!, length) is { } problem) return problem;
            // Revizyon 41: reader atanmış nokta parkurdan çıkıyor ve başka hiçbir mesafenin parkurunda kalmıyorsa önce sorulur
            // (nokta yarıştan silinmez; reader ataması ve ham okumalar değişmez, ancak o reader'ın okumaları hiçbir sonuca girmez).
            if (_rt.ReadersLeftWithoutCourse(race.Id, items!) is { Count: > 0 } orphan
                && !Ask(L("Parkurdan çıkarılan şu noktalara reader atanmış ve bu noktalar başka hiçbir mesafenin parkurunda değil:\n\n" +
                          string.Join("\n", orphan.Select(o => $"• {o.Point.Name}: {string.Join(", ", o.Readers.Select(r => r.Config.Name))}")) +
                          "\n\nKaydedilirse nokta ve reader kayıtları SİLİNMEZ, ham okumalar korunur; ancak bu reader'ların okumaları hiçbir mesafenin sonucuna girmez. " +
                          "Reader'ı başka noktaya almak için Reader Yönetimi'ni kullanın.\n\nYine de kaydedilsin mi?",
                          "Readers are assigned to points removed from the course and used by no other distance. Their reads will not count. Save anyway?")))
            {
                return L("Kaydedilmedi: reader atanmış nokta parkurdan çıkarılıyordu.", "Not saved: a point with readers was being removed.");
            }

            // Start / Finish lokasyonu (Revizyon 15-B) bu pencerede gösterilmez; kayıtlı değer olduğu gibi korunur.
            var updated = race with
            {
                Name = _name.Text, DistanceM = length, Laps = laps, MinLapSeconds = minLap,
                MaxLapSeconds = maxLap, LapDistanceM = lapDistance, LapType = lapType, SplitBase = splitBase, StartWindowSeconds = windowSeconds,
            };
            // Revizyon 36: kesinleşmiş sonuçta start penceresi değişikliği açık onay ister (Mat Time ve geçiş süreleri değişebilir).
            bool approve = false;
            if (windowSeconds != race.StartWindowSeconds && _rt.ResultsFinal)
            {
                if (!Confirm(this, L($"Sonuçlar KESİNLEŞTİRİLMİŞ. \"{race.Name}\" için Start Geçiş Penceresi {_rt.StartWindowLabel(race)} → {_rt.StartWindowLabel(updated)} olacak; " +
                                     "start okumaları yeniden değerlendirilir, Mat Time ve geçiş süreleri değişebilir. Ham okumalar ve elle düzeltmeler değişmez. Onaylıyor musunuz?",
                                     $"Results are FINAL. Start window of \"{race.Name}\" changes; Mat Time may change. Raw reads are kept. Confirm?")))
                {
                    return L("Start Geçiş Penceresi değişikliği onaylanmadı; hiçbir şey kaydedilmedi.", "Start window change not confirmed; nothing saved.");
                }
                approve = true;
            }
            if (updated with { Name = updated.Name.Trim() } != race) _rt.SaveRace(updated, approve);
            _rt.SaveCourse(race.Id, items!);
            _actions.AfterSave();
            Reload(race.Id, 0);
            return null;
        }
        catch (ArgumentException ex)
        {
            return ex.Message.Contains("Min Lap", StringComparison.Ordinal) ? Advanced(ex.Message) : ex.Message;
        }
    }

    /// <summary>Revizyon 36: "Genel ayarı kullan" seçiliyken süre kutusu kapalıdır ve yarışın genel değerini gösterir.</summary>
    private void SyncWindowMode()
    {
        bool specific = _windowMode.SelectedValue is true;
        _window.IsEnabled = specific;
        if (!specific) _window.Text = EventRuntime.StartWindowText(_rt.StartWindowSeconds);
    }

    /// <summary>Revizyon 36: kayıtlı pencereyle geçerli start sayısı ve pencere dışında kalan start okuması (yalnızca bilgi; okumalar silinmez).</summary>
    private void RefreshWindowInfo(Race race)
    {
        var st = _rt.Engine.GetStartWindowStats(race.Id);
        _windowInfo.Text = race.GunTime is null && _rt.Groups.All(g => g.GunTime is null)
            ? L("Resmi start verilmedi; pencere her grubun resmi startından itibaren uygulanır.", "No official start yet; the window runs from each group's official start.")
            : L($"Etkin: {_rt.StartWindowLabel(race)} · geçerli start {st.ValidStarts:N0} / {st.Athletes:N0}", $"Active: {_rt.StartWindowLabel(race)} · valid starts {st.ValidStarts:N0} / {st.Athletes:N0}")
              + (st.OutsideWindow > 0
                  ? L($" · pencereden sonra start okuması olan {st.OutsideWindow:N0} sporcu (okumalar silinmez; pencere uzatılırsa yeniden değerlendirilir)",
                      $" · {st.OutsideWindow:N0} athletes with start reads after the window (kept; re-evaluated if the window is extended)")
                  : "");
        // Ortak halıda Min Lap Time yoksa (yalnızca eski program aktarımı) start ile finish yalnızca sıra ve ara noktayla ayrılır.
        bool sharedNoMinLap = race.Layout == StartFinishLayout.Shared && race.MinLapSeconds <= 0;
        if (sharedNoMinLap)
        {
            _windowInfo.Text += L(" ⚠ Ortak halıda Min Lap Time tanımlı değil: pencere uzatılırsa start okuması kaçmış sporcunun finish okuması start sayılabilir. Gelişmiş Ayarlar'dan Min Lap Time girin.",
                                  " ⚠ Shared mat without Min Lap Time: with a longer window a finish read of an athlete whose start was missed may count as the start. Set Min Lap Time in Advanced Settings.");
        }
        _windowInfo.Foreground = st.OutsideWindow > 0 || sharedNoMinLap ? Theme.Brush("AmberBrush") : Theme.Brush("MutedBrush");
    }

    /// <summary>Hata Gelişmiş Ayarlar'daki bir alana aitse bölüm açılır (alan görünsün).</summary>
    private string Advanced(string error)
    {
        AdvancedOpen = true;
        return error;
    }

    // ================================================================== yardımcılar

    /// <summary>Saniye → "ss:dd:sn" (00:00:00 = sınır yok).</summary>
    internal static string DurationText(int seconds) =>
        string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}");

    /// <summary>"ss:dd:sn" ya da "dd:sn" → saniye. Boş = 0 (sınır yok). Negatif ya da hatalı değer reddedilir.</summary>
    internal static bool TryParseDuration(string text, out int seconds)
    {
        seconds = 0;
        string t = text.Trim();
        if (t.Length == 0) return true;
        string[] parts = t.Split(':');
        if (parts.Length is < 2 or > 3) return false;
        var values = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out values[i])) return false;
            if (i > 0 && values[i] > 59) return false;
        }
        seconds = parts.Length == 3 ? values[0] * 3600 + values[1] * 60 + values[2] : values[0] * 60 + values[1];
        return seconds <= 100 * 3600;
    }

    private static TextBlock Section(string text, double top = 0) =>
        new() { Text = text, Style = (Style)Application.Current.Resources["SectionTitle"], Margin = new Thickness(0, top, 0, 4) };

    private static StackPanel Field(string label, FrameworkElement control)
    {
        var p = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        p.Children.Add(new TextBlock { Text = label, Style = (Style)Application.Current.Resources["Small"], Margin = new Thickness(0, 0, 0, 3) });
        p.Children.Add(control);
        return p;
    }

    /// <summary>İki alanı yan yana yerleştirir.</summary>
    private static Grid Pair(FrameworkElement a, FrameworkElement b)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition());
        a.Margin = new Thickness(0, a.Margin.Top, 4, 0);
        b.Margin = new Thickness(4, b.Margin.Top, 0, 0);
        Grid.SetColumn(b, 1);
        g.Children.Add(a);
        g.Children.Add(b);
        return g;
    }

    private static Button Mini(string text, Action click, string tip)
    {
        var b = new Button { Content = text, Style = (Style)Application.Current.Resources["MiniButton"], Margin = new Thickness(0, 0, 6, 4), ToolTip = tip };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>
    /// Kaydet (DialogResult true) ve Vazgeç (DialogResult false) sormadan kapanır; Vazgeç kaydedilmemiş değişiklikleri uygulamaz.
    /// Pencere köşesindeki × ile kapatılırken kaydedilmemiş değişiklik sorulur.
    /// </summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_closeWithoutAsking && DialogResult is null && !ConfirmLeave()) e.Cancel = true;
        base.OnClosing(e);
    }

    private bool _closeWithoutAsking;

    // ================================================================== tanılama erişimi
    internal void SelectForDiagnostics(int raceId)
    {
        var item = _items.First(i => i.RaceId == raceId);
        _suppress = true;
        _list.SelectedItem = item;
        _suppress = false;
        Load(item);
    }

    internal string NameText { get => _name.Text; set => _name.Text = value; }
    internal string LengthText { get => _length.Text; set => _length.Text = value; }
    internal string MessageText => _message.Text;
    internal LapType LapTypeValue { get => (LapType)_lapType.SelectedValue; set => _lapType.SelectedValue = value; }
    internal SplitBase SplitBaseValue { get => (SplitBase)_splitBase.SelectedValue; set => _splitBase.SelectedValue = value; }
    internal bool SplitBaseEnabled => _splitBase.IsEnabled;
    internal string MinLapText { get => _minLap.Text; set => _minLap.Text = value; }
    internal DurationBoxes MinLapBoxes => _minLap;
    internal string MaxLapText { get => _maxLap.Text; set => _maxLap.Text = value; }
    internal string LapDistanceText { get => _lapDistance.Text; set => _lapDistance.Text = value; }
    internal bool StartWindowSpecific { get => _windowMode.SelectedValue is true; set => _windowMode.SelectedValue = value; }
    internal string StartWindowTextBox { get => _window.Text; set => _window.Text = value; }
    internal bool StartWindowBoxEnabled => _window.IsEnabled;
    internal string StartWindowInfo => _windowInfo.Text;
    internal string GunText => _gun.Text;
    internal string StatusText => _status.Text;
    internal bool AddStartEnabled => _addStart.IsEnabled;
    internal void ScrollPointsToEndForDiagnostics() => (_pointsArea as ScrollViewer)?.ScrollToEnd();
    /// <summary>Kısa saat uyarısı (yalnızca doğrulanmamış reader varsa; aksi halde boş ve gizli).</summary>
    internal string ClockText => _clock.Visibility == Visibility.Visible ? _clock.Text : "";
    internal int RowElementCount => _rowsPanel.Children.Count;
    /// <summary>Penceredeki tüm düğme metinleri (tanılama: kaldırılan düğmeler yok, yalnızca Start Ekle / TP Ekle / Kaydet / Vazgeç).</summary>
    internal IReadOnlyList<string> ButtonTexts => [.. FindButtons(this).Where(b => b.IsVisible).Select(b => b.Content?.ToString() ?? "")];
    /// <param name="confirm">Revizyon 41: soru penceresi yerine verilecek yanıt (null = "evet"; tanılama ekranda soru açmaz). Sorulan metin <see cref="LastQuestion"/>.</param>
    internal string? SaveForDiagnostics(Func<string, bool>? confirm = null)
    {
        _confirmOverride = confirm ?? (_ => true);
        try
        {
            return Save() ? null : _message.Text;
        }
        finally
        {
            _confirmOverride = null;
        }
    }

    private Func<string, bool>? _confirmOverride;

    /// <summary>Revizyon 41: kayıtta sorulan son soru (tanılama / test).</summary>
    internal string? LastQuestion { get; private set; }

    private bool Ask(string question)
    {
        LastQuestion = question;
        return _confirmOverride?.Invoke(question) ?? Confirm(this, question);
    }

    private static IEnumerable<Button> FindButtons(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Button b) yield return b;
            foreach (var inner in FindButtons(child)) yield return inner;
        }
    }

    /// <summary>Tanılama: kaydedilmemiş değişiklik sorusu açmadan kapatır (değişiklikler kaydedilmez).</summary>
    internal void CloseForDiagnostics()
    {
        _closeWithoutAsking = true;
        Close();
    }
}
