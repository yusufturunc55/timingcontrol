using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;
using Timing.App;
using Timing.Racing;
using Timing.Reader;

namespace Timing.Desktop;

/// <summary>Sporcu tablosunun bir satırı. Görüntü metinleri istendiğinde üretilir; 100.000 satırda bellek düşük kalır.</summary>
public sealed class AthleteRow(Athlete athlete, AthleteResult result, string raceName, string groupName = "") : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public Athlete A { get; private set; } = athlete;
    public AthleteResult R { get; private set; } = result;
    /// <summary>Kayıtsız satırda mesafe boş gösterilir (başlangıç listesi yüklenince dolar).</summary>
    public string RaceName { get; private set; } = athlete.IsUnregistered ? "" : raceName;
    /// <summary>Yarış grubu (parkur mesafesinden bağımsız); atanmamışsa boş.</summary>
    public string GroupName { get; private set; } = groupName;

    private bool _isChecked;
    /// <summary>Seçim kutusu (toplu işlem ve seçilenleri dışa aktarma için).</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value) return;
            _isChecked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
        }
    }

    public string Bib => A.Bib;
    public string ChipId => A.ChipId;
    /// <summary>Sporcu bilgisi yoksa "Kayıtsız" (isim uydurulmaz).</summary>
    public string Name => A.DisplayName;
    public string Country => A.Country;
    public string Club => A.Club;
    public string Gender => A.Gender;
    public string AgeCategory => A.AgeCategory;
    public string GunTime => TimeFormat.Gun(R.GunTime);
    /// <summary>Start matı okuması yoksa boş (Revizyon 09: Gun Time'a eşitlenmez, tahmin edilmez).</summary>
    public string MatTime => TimeFormat.Mat(R.MatTime);
    public string FirstPass => TimeFormat.ShowClock(R.FirstPass);
    public string LastPass => TimeFormat.ShowClock(R.LastPass);
    public string Finish => TimeFormat.ShowClock(R.FinishTime);
    public string Laps => R.Laps.Length <= 1 ? "" : string.Join("  ", R.Laps.Select(l => TimeFormat.Lap(l)));
    public string OverallRank => R.OverallRank?.ToString(CultureInfo.InvariantCulture) ?? "";
    public string CategoryRank => R.CategoryRank?.ToString(CultureInfo.InvariantCulture) ?? "";
    public string Status => StatusLabel(R.Status);
    public AthleteStatus StatusValue => R.Status;
    public Brush StatusBrush => StatusColor(R.Status);

    /// <summary>Durum etiketleri iki dilde de aynı kısa kodlardır (yarış terminolojisi).</summary>
    public static string StatusLabel(AthleteStatus status) => status switch
    {
        AthleteStatus.Finished => "FINISHED",
        AthleteStatus.Started => "RUNNING",
        AthleteStatus.Dns => "DNS",
        AthleteStatus.Dnf => "DNF",
        AthleteStatus.Dsq => "DSQ",
        _ => "WAITING",
    };

    /// <summary>FINISHED yeşil, DNF kırmızı, DNS mavi, DSQ turuncu, RUNNING sarı, WAITING gri.</summary>
    public static Brush StatusColor(AthleteStatus status) => Theme.Brush(status switch
    {
        AthleteStatus.Finished => "GreenBrush",
        AthleteStatus.Dnf => "RedBrush",
        AthleteStatus.Dns => "InfoBrush",
        AthleteStatus.Dsq => "AccentBrush",
        AthleteStatus.Started => "AmberBrush",
        _ => "MutedBrush",
    });

    /// <summary>Ara kontrol noktası süresi (sütun bağlaması: "[0]", "[1]" …).</summary>
    public string this[int index] => index < R.Splits.Length ? TimeFormat.Lap(R.Splits[index]) : "";

    public void Update(AthleteResult result)
    {
        R = result;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }
}

/// <summary>Tablo sütunu tanımı: başlık anahtarı, bağlama yolu ve hızlı sıralama karşılaştırıcısı.</summary>
public sealed record ColumnDef(string Key, string HeaderKey, string? HeaderText, string Path, double Width, bool Mono, Comparison<AthleteRow> Compare, Func<AthleteRow, bool>? Empty = null)
{
    public string Header => HeaderText ?? Loc.T(HeaderKey);

    /// <summary>Mat Time sütun anahtarı (kayıtlı ayarlardaki eski "ChipTime" anahtarı AppSettings'te buna taşınır).</summary>
    public const string MatKey = "MatTime";

    /// <summary>Zaman/süre sütunu: değerler sağa hizalanır (Revizyon 09).</summary>
    public bool IsTime => Key is "Gun" or MatKey or "First" or "Last" or "Finish" || Key.StartsWith("Split", StringComparison.Ordinal);

    /// <summary>Ara nokta sütunları yarışın kontrol noktalarından dinamik üretilir (sabit mesafe listesi yoktur).</summary>
    public static List<ColumnDef> Build(IReadOnlyList<TimingPoint> checkpoints)
    {
        static int Text(string x, string y) => string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase);
        static int Bib(AthleteRow x, AthleteRow y)
        {
            bool nx = long.TryParse(x.Bib, out long a), ny = long.TryParse(y.Bib, out long b);
            return nx && ny ? a.CompareTo(b) : nx ? -1 : ny ? 1 : Text(x.Bib, y.Bib);
        }
        static int Cmp<T>(T? x, T? y) where T : struct, IComparable<T> =>
            x is null ? (y is null ? 0 : 1) : y is null ? -1 : x.Value.CompareTo(y.Value);
        // Sıralamalar mesafe içinde anlamlıdır: önce mesafe, sonra sıra.
        static int ByRaceThen(AthleteRow x, AthleteRow y, int rank) => x.A.RaceId != y.A.RaceId ? x.A.RaceId.CompareTo(y.A.RaceId) : rank;

        var list = new List<ColumnDef>
        {
            new("Bib", "Col.Bib", null, "Bib", 66, true, Bib),
            new("Name", "Col.Name", null, "Name", 156, false, (x, y) => Text(x.Name, y.Name)),
            new("Race", "Col.Race", null, "RaceName", 112, false, (x, y) => Text(x.RaceName, y.RaceName)),
            new("Group", "Col.Group", null, "GroupName", 96, false, (x, y) => Text(x.GroupName, y.GroupName)),
            new("Country", "Col.Country", null, "Country", 54, false, (x, y) => Text(x.Country, y.Country)),
            new("Club", "Col.Club", null, "Club", 128, false, (x, y) => Text(x.Club, y.Club)),
            new("Gender", "Col.Gender", null, "Gender", 46, false, (x, y) => Text(x.Gender, y.Gender)),
            new("Age", "Col.Age", null, "AgeCategory", 66, false, (x, y) => Text(x.AgeCategory, y.AgeCategory)),
            new("Gun", "Col.Gun", null, "GunTime", 90, true, (x, y) => Cmp(x.R.GunTime, y.R.GunTime), r => r.R.GunTime is null),
            // Revizyon 09: Gun Time, Mat Time yan yana; hemen ardından ara geçiş süreleri.
            new(MatKey, "Col.MatTime", null, "MatTime", 96, true, (x, y) => Cmp(x.R.MatTime, y.R.MatTime), r => r.R.MatTime is null),
        };
        for (int i = 0; i < checkpoints.Count; i++)
        {
            int index = i;
            list.Add(new ColumnDef("Split" + checkpoints[i].Id, "", checkpoints[i].Name.ToUpper(CultureInfo.CurrentCulture), $"[{i}]", 86, true,
                (x, y) => Cmp(index < x.R.Splits.Length ? x.R.Splits[index] : null, index < y.R.Splits.Length ? y.R.Splits[index] : null),
                r => index >= r.R.Splits.Length || r.R.Splits[index] is null));
        }
        list.Add(new("First", "Col.First", null, "FirstPass", 90, true, (x, y) => Cmp(x.R.FirstPass, y.R.FirstPass), r => r.R.FirstPass is null));
        list.Add(new("Last", "Col.Last", null, "LastPass", 90, true, (x, y) => Cmp(x.R.LastPass, y.R.LastPass), r => r.R.LastPass is null));
        list.Add(new("Finish", "Col.Finish", null, "Finish", 90, true, (x, y) => Cmp(x.R.FinishTime, y.R.FinishTime), r => r.R.FinishTime is null));
        list.Add(new("Laps", "Col.Laps", null, "Laps", 160, true, (x, y) => x.R.Laps.Length.CompareTo(y.R.Laps.Length)));
        list.Add(new("Overall", "Col.Overall", null, "OverallRank", 60, true, (x, y) => ByRaceThen(x, y, Cmp(x.R.OverallRank, y.R.OverallRank)), r => r.R.OverallRank is null));
        list.Add(new("Category", "Col.Category", null, "CategoryRank", 50, true, (x, y) => ByRaceThen(x, y, Cmp(x.R.CategoryRank, y.R.CategoryRank)), r => r.R.CategoryRank is null));
        list.Add(new("Status", "Col.Status", null, "Status", 92, false, (x, y) => x.StatusValue.CompareTo(y.StatusValue)));
        return list;
    }
}

/// <summary>ListCollectionView için hızlı karşılaştırıcı (yansıma kullanmaz; 100.000 satırı anında sıralar).</summary>
public sealed class RowComparer(Comparison<AthleteRow> compare, bool descending, Func<AthleteRow, bool>? empty = null) : IComparer
{
    public int Compare(object? x, object? y)
    {
        var a = (AthleteRow)x!;
        var b = (AthleteRow)y!;
        if (empty is not null)
        {
            // Boş değerler sıralama yönünden bağımsız olarak her zaman sonda.
            bool ea = empty(a), eb = empty(b);
            if (ea != eb) return ea ? 1 : -1;
        }
        int c = compare(a, b);
        return descending ? -c : c;
    }
}

/// <summary>Canlı geçiş satırı (Canlı Geçişler sekmesi ve sağ paneldeki Son Chip Geçişleri).</summary>
public sealed record PassRow(string Time, string ChipId, string Bib, string Name, string Point, string Reader, string Note, Brush Brush);

/// <summary>Ham chip kaydı satırı (Ham Chip Verileri sekmesi).</summary>
public sealed record RawRow(long Seq, string Reader, string Kind, string ChipId, string ReaderTime, string Flag, string Lrc, string PcTime, string RawLine);

/// <summary>Olay kaydı / sistem uyarısı satırı; renk önem düzeyine göredir.</summary>
public sealed record LogRow(string Time, string Level, string Message, Brush Brush);

public sealed class RaceCard : ObservableObject
{
    /// <summary>Sol paneldeki özel seçenekler (gerçek mesafe değildir).</summary>
    public const int AllId = 0, UnregisteredId = -1, UnassignedId = -2;

    /// <summary>Yarış grubu kartlarının numarası (mesafe kartlarıyla çakışmasın diye negatif aralıkta).</summary>
    public static int GroupCardId(int groupId) => -1000 - groupId;

    public int Id { get; init; }
    public bool IsAll => Id == AllId;
    /// <summary>Parkur mesafesi kartı (Tüm Sporcular, yarış grubu, Kayıtsız, Mesafesi Atanmamış değil).</summary>
    public bool IsRace => Id > 0;

    /// <summary>Yarış grubu kartında grubun numarası; diğer kartlarda 0.</summary>
    public int GroupId { get; init; }
    public bool IsGroup => GroupId > 0;

    /// <summary>
    /// Revizyon 12: sol panelde yalnızca Tüm Sporcular ve parkur mesafesi kartları görünür. Yarış grubu, Kayıtsız ve
    /// Mesafesi Atanmamış kartları (süzgeç altyapısı) listede kalır ama panelde gösterilmez.
    /// </summary>
    public System.Windows.Visibility PanelVisibility => IsAll || IsRace ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    /// <summary>Bağlantı göstergesi ve yarış süresi yalnızca parkur mesafesi kartlarında.</summary>
    public System.Windows.Visibility RaceOnlyVisibility => IsRace ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    private Brush _linkBrush = Brushes.Gray;
    /// <summary>Bağlantı göstergesi rengi: yeşil (tüm gerekli reader'lar online), kırmızı (biri bile değil), gri (simülasyon).</summary>
    public Brush LinkBrush { get => _linkBrush; set => Set(ref _linkBrush, value); }

    private string _linkTip = "";
    public string LinkTip { get => _linkTip; set => Set(ref _linkTip, value); }

    private string _name = "";
    public string Name { get => _name; set => Set(ref _name, value); }

    private int _registered;
    public int Registered { get => _registered; set => Set(ref _registered, value); }

    private int _started;
    public int Started { get => _started; set => Set(ref _started, value); }

    private int _finished;
    public int Finished { get => _finished; set => Set(ref _finished, value); }

    private string _clockText = "--:--:--";
    /// <summary>Resmi starttan beri geçen süre (ss:dd:sn); yarış başlamadıysa "--:--:--".</summary>
    public string ClockText { get => _clockText; set => Set(ref _clockText, value); }

    private string _clockTip = "";
    /// <summary>Resmi start saati (ipucu olarak).</summary>
    public string ClockTip { get => _clockTip; set => Set(ref _clockTip, value); }

    // ---- Revizyon 10: açılır parkur (Start / TP / Finish) ----
    private bool _isExpanded;
    /// <summary>Kartın parkur ayrıntısı açık mı (yalnızca parkur mesafesi kartlarında).</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            Set(ref _isExpanded, value);
            Raise(nameof(DetailVisibility));
            Raise(nameof(ChevronGlyph));
        }
    }
    public System.Windows.Visibility DetailVisibility => _isExpanded && IsRace ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    /// <summary>Segoe MDL2: aşağı (kapalı) / yukarı (açık) ok.</summary>
    public string ChevronGlyph => _isExpanded ? "" : "";

    public System.Collections.ObjectModel.ObservableCollection<CoursePointRow> CoursePoints { get; } = [];

    private bool _courseIsDefault;
    /// <summary>Parkur henüz düzenlenmemiş (yarışın tüm noktaları gösteriliyor); ipucunda belirtilir.</summary>
    public bool CourseIsDefault { get => _courseIsDefault; set => Set(ref _courseIsDefault, value); }
}

/// <summary>
/// Mesafe kartında açılan parkur satırı (Revizyon 12): nokta ikonu ve adı solda, geçerli geçiş yapan sporcu sayısı sağda.
/// Tür, km ve reader ataması ipucunda (Tip).
/// </summary>
public sealed record CoursePointRow(string Name, string Kind, string Icon, Brush IconBrush, int Passes, string Tip)
{
    public string PassesText => Passes.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
}

public sealed class ReaderRow(ReaderRuntime runtime) : ObservableObject
{
    public ReaderRuntime Runtime { get; } = runtime;
    public int Id => Runtime.Config.Id;

    private string _name = "";
    public string Name { get => _name; set => Set(ref _name, value); }

    private string _sub = "";
    public string Sub { get => _sub; set => Set(ref _sub, value); }

    private string _stateText = "";
    public string StateText { get => _stateText; set => Set(ref _stateText, value); }

    private Brush _stateBrush = Brushes.Gray;
    public Brush StateBrush { get => _stateBrush; set => Set(ref _stateBrush, value); }

    private string _stats = "";
    public string Stats { get => _stats; set => Set(ref _stats, value); }

    private string _actionText = "";
    public string ActionText { get => _actionText; set => Set(ref _actionText, value); }

    public bool IsActive => Runtime.State != ConnectionState.Disconnected;
}
