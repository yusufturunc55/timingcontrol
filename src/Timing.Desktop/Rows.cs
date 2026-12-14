using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;
using Timing.App;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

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

    private int _rank;
    /// <summary>
    /// Revizyon 27: "Sıra" sütunu — satırın süzülmüş ve sıralanmış görünümdeki konumu (1, 2, 3 …). Aktif sıralamaya ve süzgeçlere göre
    /// yeniden hesaplanır; göğüs numarası, kayıt sırası ya da resmi derece değildir. Görünümde olmayan satırda 0 (boş gösterilir).
    /// </summary>
    public int Rank
    {
        get => _rank;
        set
        {
            if (_rank == value) return;
            _rank = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Rank)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RankText)));
        }
    }

    public string RankText => _rank > 0 ? _rank.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";

    public string Bib => A.Bib;
    public string ChipId => A.ChipId;
    /// <summary>Sporcu bilgisi yoksa "Kayıtsız" (isim uydurulmaz).</summary>
    public string Name => A.DisplayName;
    public string Country => A.Country;
    public string Club => A.Club;
    public string Gender => A.Gender;
    public string AgeCategory => A.AgeCategory;
    /// <summary>Revizyon 42: En Kısa Geçerli Derece dolmadan gelen (finiş sayılmayan) finish okuması varsa "⚠" (süre değişmez).</summary>
    public string GunTime => TimeFormat.Gun(R.GunTime) + (R.EarlyFinishReads > 0 ? SuspectMark : "");
    /// <summary>Start matı okuması yoksa boş (Revizyon 09: Gun Time'a eşitlenmez, tahmin edilmez).</summary>
    public string MatTime => TimeFormat.Mat(R.MatTime);
    /// <summary>Revizyon 15: F.Lap (ilk etap). Gerekli geçiş yoksa boş; Min / Max Lap Time dışındaysa "⚠" ile işaretli.</summary>
    public string FirstLap => R.FirstLap is null ? "" : TimeFormat.Lap(R.FirstLap) + (R.FirstLapSuspicious ? SuspectMark : "");

    /// <summary>Şüpheli etap işareti (Min / Max Lap Time dışında). Ham okuma ve süre değişmez; yalnızca gösterim.</summary>
    public const string SuspectMark = " ⚠";

    /// <summary>Ekranda gösterilen ara süre (mesafenin Lap Type / başlangıç ayarına göre; Revizyon 15).</summary>
    public TimeSpan? SplitAt(int index)
    {
        var view = R.SplitView ?? R.Splits;
        return index < view.Length ? view[index] : null;
    }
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

    // ---- Revizyon 17: Geçiş Süreleri (tek sütun, parkur sırasıyla) ----

    /// <summary>Mesafe başına Geçiş Süreleri sırası (nokta etiketi ve ipucu); <see cref="MainViewModel"/> yapı yenilenince doldurur.</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<PassSlot>> Layouts { get; set; } = new Dictionary<int, IReadOnlyList<PassSlot>>();

    /// <summary>Henüz geçilmemiş nokta.</summary>
    public const string NotPassed = "--:--:--";

    /// <summary>Geçiş süresi gösterimi: ss:dd:sn (iki basamaklı saat, sabit genişlik; ör. 00:02:10).</summary>
    public static string PassText(TimeSpan? value) => value is TimeSpan t && t >= TimeSpan.Zero
        ? string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}")
        : NotPassed;

    /// <summary>
    /// Sporcunun kendi mesafesinin parkur sırasıyla geçiş süreleri: Start (tanımlıysa), ara noktalar, Finish. Her değer kendi
    /// yerindedir; geçilmemiş nokta "--:--:--" (eksik geçiş sonrakileri kaydırmaz). İpucunda nokta adı, türü ve km.
    /// </summary>
    public IReadOnlyList<PassCell> Passes
    {
        get
        {
            if (A.IsUnregistered || !Layouts.TryGetValue(A.RaceId, out var layout) || layout.Count == 0) return [];
            var values = R.CoursePasses;
            var times = R.CourseTimes;
            var est = Estimates;
            var cells = new PassCell[layout.Count];
            DateTime? prevTime = null;
            for (int i = 0; i < layout.Count; i++)
            {
                var v = values is not null && i < values.Length ? values[i] : null;
                var real = times is not null && i < times.Length ? times[i] : null;
                if (v is null && real is null && est.Count > 0 && est.TryGetValue((A.Id, layout[i].PointId), out var e))
                {
                    // Revizyon 26: tahmini geçiş — gerçek değil; turuncu "~" ile, ipucunda yöntem / önceki / sonraki / neden / onay.
                    cells[i] = new PassCell("~" + PassText(EstimateDisplay(e.Time, prevTime)), EstimateTip(layout[i], e), false, true);
                    prevTime = e.Time;
                    continue;
                }
                // Revizyon 34: elle girilen / yetkili düzeltilmiş geçiş mavi; ipucunda kaynak, neden, tarih, onaylayan.
                bool manual = v is not null && R.CourseManual is { } cm && i < cm.Length && cm[i];
                cells[i] = manual
                    ? new PassCell(PassText(v), ManualTip(layout[i], real, ManualInfo.GetValueOrDefault((A.Id, layout[i].PointId))), true, false, true)
                    : new PassCell(PassText(v), v is not null ? layout[i].Tip + "\nKaynak: reader ölçümü (gerçek)" : layout[i].Tip, v is not null);
                if (real is not null) prevTime = real;
            }
            return cells;
        }
    }

    /// <summary>Revizyon 26: etkin tahmini geçişler (sporcu, nokta). Ham okuma / resmi süre değildir; <see cref="MainViewModel"/> doldurur.</summary>
    public static IReadOnlyDictionary<(int AthleteId, int PointId), EstimatedPass> Estimates { get; set; } = new Dictionary<(int, int), EstimatedPass>();

    /// <summary>Tahmini zamanın Geçiş Süreleri'ndeki karşılığı: mesafenin hesap biçimiyle (Cumulative: gerçek geçişlerin başlangıç
    /// noktasından; Lap Time: önceki geçişten). Başlangıç bulunamazsa boş.</summary>
    private TimeSpan? EstimateDisplay(DateTime estimate, DateTime? previous)
    {
        var lapType = RaceInfo.TryGetValue(A.RaceId, out var info) ? info.Race.LapType : LapType.Cumulative;
        if (lapType == LapType.LapTime) return previous is { } p ? estimate - p : null;
        var values = R.CoursePasses;
        var times = R.CourseTimes;
        if (values is null || times is null) return null;
        for (int k = 0; k < values.Length && k < times.Length; k++)
        {
            if (values[k] is { } v && times[k] is { } t) return estimate - (t - v);
        }
        return null;
    }

    private static string EstimateTip(PassSlot slot, EstimatedPass e)
    {
        string Name(int id) => Layouts.Values.SelectMany(l => l).FirstOrDefault(s => s.PointId == id)?.Name ?? "?";
        return $"{slot.Name} — TAHMİNİ GEÇİŞ (gerçek okuma değil, resmi süre değil)\n" +
               $"Tahmini zaman: {e.Time:HH:mm:ss}\nYöntem: {e.Method}\n" +
               $"Önceki gerçek geçiş: {Name(e.PrevPointId)} {e.PrevTime:HH:mm:ss}\nSonraki gerçek geçiş: {Name(e.NextPointId)} {e.NextTime:HH:mm:ss}\n" +
               $"Neden: {e.Reason}\nOluşturma: {e.CreatedUtc.ToLocalTime():dd.MM.yyyy HH:mm:ss}\nOnaylayan: {e.CreatedBy} (işlem #{e.OperationId})";
    }

    /// <summary>Revizyon 34: etkin manuel geçiş / düzeltme kayıtları (sporcu, nokta); <see cref="MainViewModel"/> doldurur.</summary>
    public static IReadOnlyDictionary<(int AthleteId, int PointId), ManualEntryRecord> ManualInfo { get; set; } = new Dictionary<(int, int), ManualEntryRecord>();

    private static string ManualTip(PassSlot slot, DateTime? time, ManualEntryRecord? m)
    {
        if (m is null) return $"{slot.Name} — MANUEL GEÇİŞ (reader ölçümü değil)\nZaman: {time:HH:mm:ss.ff}";
        bool correction = m.Kind == ManualEntryKind.Correction;
        bool recalculated = m.InputMode == (int)ManualInputMode.Recalculated;   // Revizyon 78: otomatik yeniden hesaplanan derece
        string mode = m.InputMode switch { 1 => "Gun derecesi", 2 => "Mat derecesi", 3 => "otomatik hesaplanan derece", _ => "mutlak geçiş saati" };
        string title = recalculated ? "OTOMATİK YENİDEN HESAPLANAN DERECE (tahmini; gerçek ölçüm değil — ham reader kaydı değişmedi)"
            : correction ? "YETKİLİ DÜZELTME (ham reader kaydı değişmedi)" : "MANUEL GEÇİŞ (reader ölçümü değil)";
        return $"{slot.Name} — {title}\n" +
               $"Zaman: {m.Time:HH:mm:ss.ff}" + (m.InputText.Length > 0 ? $"  (girilen {mode}: {m.InputText})" : "") + "\n" +
               (correction && m.ReplacedTime is DateTime old ? $"Düzeltilen ölçüm: {old:HH:mm:ss.ff}\n" : "") +
               $"Veri kaynağı: {(m.Source.Length > 0 ? m.Source : "—")}\nİşlem nedeni: {(m.Reason.Length > 0 ? m.Reason : m.Note)}\n" +
               $"İşlem tarihi: {m.CreatedUtc.ToLocalTime():dd.MM.yyyy HH:mm:ss}\n" +
               $"Kaydeden: {(m.CreatedBy.Length > 0 ? m.CreatedBy : "—")}" + (m.ApprovedBy.Length > 0 ? $"\nOnaylayan yetkili: {m.ApprovedBy}" : "") +
               (m.OperationId > 0 ? $"\nİşlem #{m.OperationId}" : "") + (m.Warnings.Length > 0 ? $"\nOnaylanan uyarı: {m.Warnings}" : "");
    }

    /// <summary>Geçiş Süreleri metni (arama, kopyalama ve tanılama için): "00:02:10, 00:25:22, …".</summary>
    public string PassesText => string.Join(", ", Passes.Select(p => p.Text));   // Revizyon 57: kutucuklarda virgül yok

    /// <summary>Geçilen nokta sayısı (sıralama: en çok ilerleyen önce).</summary>
    public int PassedCount => R.CoursePasses?.Count(v => v is not null) ?? 0;

    /// <summary>Ara kontrol noktası süresi (sütun bağlaması: "[0]", "[1]" …).</summary>
    public string this[int index] => SplitAt(index) is TimeSpan t
        ? TimeFormat.Lap(t) + (R.SplitSuspicious is { } s && index < s.Length && s[index] ? SuspectMark : "")
        : "";

    public void Update(AthleteResult result)
    {
        R = result;
        _sortKey = null;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    // ---- Revizyon 24: sonuç sıralama seçenekleri ----

    /// <summary>Mesafe başına ayarlar ve parkur düzeni (Start / TP / Finish türleri); <see cref="MainViewModel"/> yapı yenilenince doldurur.</summary>
    public static IReadOnlyDictionary<int, (Race Race, IReadOnlyList<PointKind> Layout)> RaceInfo { get; set; } = new Dictionary<int, (Race, IReadOnlyList<PointKind>)>();

    private ResultSortKey? _sortKey;
    /// <summary>Sıralama anahtarı (sonuç değişene kadar önbellekte). Yalnızca okur; sonuçları değiştirmez.</summary>
    public ResultSortKey SortKey
    {
        get
        {
            if (_sortKey is { } k) return k;
            var info = RaceInfo.TryGetValue(A.RaceId, out var i) && !A.IsUnregistered ? i : default;
            var key = ResultOrdering.KeyOf(A, R, info.Race, info.Layout);
            _sortKey = key;
            return key;
        }
    }

    /// <summary>Yapı yenilenince (parkur / mesafe ayarı değişmiş olabilir) önbelleği boşaltır.</summary>
    public void ResetSortKey() => _sortKey = null;
}

/// <summary>Revizyon 17: Geçiş Süreleri'nde bir noktanın etiketi ve ipucu (ör. "5K · TP · 5 km — Cumulative").</summary>
public sealed record PassSlot(int PointId, string Name, string Tip);

/// <summary>Revizyon 17: Geçiş Süreleri hücresindeki bir değer.</summary>
public sealed record PassCell(string Text, string Tip, bool Passed, bool Estimated = false, bool Manual = false)
{
    // Revizyon 26: tahmini geçiş turuncu (vurgu) renkte. Revizyon 34: manuel / düzeltilmiş geçiş mavi; gerçek geçiş normal yazı.
    public Brush Brush => Estimated ? Theme.Brush("AccentBrush") : Manual ? Theme.Brush("InfoBrush") : Passed ? Theme.Brush("TextBrush") : Theme.Brush("MutedBrush");
}

/// <summary>Tablo sütunu tanımı: başlık anahtarı, bağlama yolu ve hızlı sıralama karşılaştırıcısı.</summary>
public sealed record ColumnDef(string Key, string HeaderKey, string? HeaderText, string Path, double Width, bool Mono, Comparison<AthleteRow> Compare, Func<AthleteRow, bool>? Empty = null)
{
    public string Header => HeaderText ?? Loc.T(HeaderKey);

    /// <summary>Mat Time sütun anahtarı (kayıtlı ayarlardaki eski "ChipTime" anahtarı AppSettings'te buna taşınır).</summary>
    public const string MatKey = "MatTime";

    /// <summary>Revizyon 15: F.Lap sütun anahtarı.</summary>
    public const string FirstLapKey = "FLap";

    /// <summary>Revizyon 17: Geçiş Süreleri sütun anahtarı (tek, geniş sütun; her TP için ayrı sütun yoktur).</summary>
    public const string PassesKey = "Passes";

    /// <summary>Zaman/süre sütunu: değerler sağa hizalanır (Revizyon 09).</summary>
    public bool IsTime => Key is "Gun" or MatKey or FirstLapKey or "First" or "Last" or "Finish" || Key.StartsWith("Split", StringComparison.Ordinal);

    /// <summary>
    /// Ana tablo sütunları. Revizyon 17: ara noktalar için ayrı sütun üretilmez; tüm geçişler F.Lap'tan sonraki tek
    /// "Geçiş Süreleri" sütunundadır (sporcunun kendi mesafesinin parkur sırasıyla).
    /// </summary>
    public static List<ColumnDef> Build()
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
            // Revizyon 15: Gun, Mat, F.Lap, ardından ara süreler.
            new(FirstLapKey, "Col.FirstLap", null, "FirstLap", 86, true, (x, y) => Cmp(x.R.FirstLap, y.R.FirstLap), r => r.R.FirstLap is null),
        };
        // Revizyon 17: Geçiş Süreleri — sıralama: en çok noktadan geçen önce, eşitlikte Gun Time.
        list.Add(new(PassesKey, "Col.Passes", null, "PassesText", 380, true,
            (x, y) => x.PassedCount != y.PassedCount ? y.PassedCount.CompareTo(x.PassedCount) : Cmp(x.R.GunTime, y.R.GunTime),
            r => r.PassedCount == 0));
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

/// <summary>Revizyon 24: "Sırala" açılır kutusunun karşılaştırıcısı (her zaman artan; boşlar sonda; eşitlikte göğüs no).</summary>
public sealed class ResultModeComparer(ResultSortMode mode) : IComparer
{
    public ResultSortMode Mode { get; } = mode;

    public int Compare(object? x, object? y) => ResultOrdering.Compare(Mode, ((AthleteRow)x!).SortKey, ((AthleteRow)y!).SortKey);
}

/// <summary>Canlı geçiş satırı (Canlı Geçişler sekmesi ve sağ paneldeki Son Chip Geçişleri).</summary>
public sealed record PassRow(string Time, string ChipId, string Bib, string Name, string Point, string Reader, string Note, Brush Brush);

/// <summary>Ham chip kaydı satırı (Ham Chip Verileri sekmesi).</summary>
public sealed record RawRow(long Seq, string Reader, string Kind, string ChipId, string ReaderTime, string Flag, string Lrc, string PcTime, string RawLine);

/// <summary>Olay kaydı / sistem uyarısı satırı; renk önem düzeyine göredir.</summary>
public sealed record LogRow(string Time, string Level, string Message, Brush Brush);

public sealed partial class RaceCard : ObservableObject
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
    /// <summary>Bağlantı göstergesi rengi: READER RENK STANDARDI (yeşil / kırmızı / siyah).</summary>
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

/// <summary>
/// Sağ paneldeki reader satırı. Revizyon 25: satır bir ölçüm noktası grubudur (Finish tek satır; dosya kaynakları noktanın satırında).
/// Bağlan / Kes yalnızca fiziksel reader'ı olan satırda vardır.
/// </summary>
public sealed class ReaderRow(ReaderGroup group) : ObservableObject
{
    public ReaderGroup Group { get; set; } = group;
    /// <summary>Bağlantı işlemleri için fiziksel reader; yalnızca dosya kaynağıysa null.</summary>
    public ReaderRuntime? Runtime => Group.Primary;
    public string Key => Group.Key;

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

    private System.Windows.Visibility _actionVisibility = System.Windows.Visibility.Visible;
    /// <summary>Yalnızca dosya kaynağından oluşan satırda Bağlan / Kes gizlenir (bağlanılacak cihaz yok).</summary>
    public System.Windows.Visibility ActionVisibility { get => _actionVisibility; set => Set(ref _actionVisibility, value); }

    public bool IsActive => Runtime is { } r && r.State != ConnectionState.Disconnected;
}
