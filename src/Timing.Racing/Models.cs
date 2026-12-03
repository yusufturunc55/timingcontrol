using System.Globalization;

namespace Timing.Racing;

public enum PointKind
{
    Start,
    Checkpoint,
    Finish,
}

public enum AthleteStatus
{
    Registered,
    Started,
    Finished,
    Dns,
    Dnf,
    Dsq,
}

/// <summary>
/// Parkur mesafesi (Course Distance): fiziksel parkur (ör. Marathon, Half Marathon, 10K). Adlar sabit değildir; başlangıç
/// listesinden ya da elle oluşturulur. Sonuç hesabı (gun time, tur, cooldown) parkur mesafesine göre yapılır.
/// Yarış grubu (<see cref="RaceGroup"/>) ve yaş kategorisi bundan bağımsızdır.
/// </summary>
/// <param name="DistanceM">Parkur uzunluğu (metre). 0 = belirtilmedi.</param>
/// <param name="GunTime">Start (silah) zamanı; reader saatiyle aynı saat düzleminde. Null = henüz başlamadı.</param>
/// <param name="MinLapSeconds">Starttan sonra bu süreden önce gelen finish okumaları sayılmaz.</param>
/// <param name="CooldownSeconds">Bu mesafeye özel tag cooldown (0 = yarışın varsayılanı).</param>
public sealed record Race(int Id, string Name, int SortOrder, int DistanceM, int Laps, DateTime? GunTime, int MinLapSeconds, int CooldownSeconds = 0)
{
    /// <summary>Sporcunun mesafesi atanmamış (RaceId = 0). Mesafe kendiliğinden atanmaz.</summary>
    public const int Unassigned = 0;

    /// <summary>Mesafe adlarını karşılaştırma anahtarı: baş/son boşluk atılır, iç boşluklar teke indirilir, büyük/küçük harf duyarsız.</summary>
    public static string NameKey(string name) =>
        string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    /// <summary>Uzunluğu km olarak yazar ("42,195"); belirtilmemişse boş.</summary>
    public string KmText => DistanceM <= 0 ? "" : (DistanceM / 1000.0).ToString("0.###", CultureInfo.CurrentCulture);
}

/// <summary>
/// Yarış grubu (Race Group): Genel, Elite, Wheelchair gibi; parkur mesafesinden ve yaş kategorisinden bağımsızdır.
/// Aynı parkur mesafesinde birden çok grup olabilir; bir grup birden çok parkurda kullanılabilir. Adlar sabit değildir.
/// (Gruplara ileride ayrı başlangıç saati verilebilmesi için ayrı kayıt olarak tutulur; başlangıç saati henüz yok.)
/// </summary>
public sealed record RaceGroup(int Id, string Name, int SortOrder)
{
    /// <summary>Sporcunun yarış grubu atanmamış (GroupId = 0). Grup kendiliğinden atanmaz.</summary>
    public const int None = 0;
}

/// <summary>Zaman alma noktası. Birden çok reader aynı noktaya bağlanabilir (ana + yedek hat).</summary>
/// <param name="CooldownSeconds">Bu noktaya özel tag cooldown (0 = mesafenin ya da yarışın varsayılanı).</param>
public sealed record TimingPoint(int Id, string Name, PointKind Kind, int SortOrder, int DistanceM, int CooldownSeconds = 0);

public sealed record Athlete(
    int Id,
    string Bib,
    string ChipId,
    string FirstName,
    string LastName,
    int RaceId,
    string Country,
    string Club,
    string Gender,
    string AgeCategory,
    AthleteStatus? StatusOverride,
    string BirthDate = "",
    int GroupId = RaceGroup.None)
{
    // RaceId = parkur mesafesi (Course Distance), GroupId = yarış grubu (Race Group), AgeCategory = yaş kategorisi.
    // Üçü birbirinden bağımsızdır; biri diğerinden çıkarılmaz.

    public string FullName => (FirstName + " " + LastName).Trim();

    /// <summary>Sporcu bilgisi henüz yüklenmemiş kayıtlarda ekranda gösterilen ifade. Veritabanına yazılmaz (isim uydurulmaz).</summary>
    public const string UnregisteredLabel = "Kayıtsız";

    /// <summary>Ad ve soyad boş: başlangıç listesi henüz bu göğüs numarasına işlenmedi.</summary>
    public bool IsUnregistered => FirstName.Length == 0 && LastName.Length == 0;

    /// <summary>Ekranda gösterilen ad: ad soyad; yoksa "Kayıtsız".</summary>
    public string DisplayName => IsUnregistered ? UnregisteredLabel : FullName;

    /// <summary>
    /// Tag List'ten oluşturulmuş, henüz sporcu bilgisi yüklenmemiş kayıt (chip var, ad ve soyad boş).
    /// Sporcu bilgisi uydurulmaz; Excel listesi eşleştirildiğinde doldurulur.
    /// </summary>
    public bool IsChipOnly => ChipId.Length > 0 && FirstName.Length == 0 && LastName.Length == 0;
}

/// <summary>
/// Revizyon 10: parkur mesafesinin bir noktası (mesafenin parkuru: Start, ara TP noktaları, Finish). Nokta fiziksel zaman
/// noktasıdır (<see cref="TimingPoint"/>: ad, tür, bağlı reader'lar); aynı nokta birden çok mesafenin parkurunda olabilir.
/// Sıra ve km değeri mesafeye özeldir. Sonuç hesabı noktanın türüne göre yapılır; parkur tanımı hesabı değiştirmez.
/// </summary>
/// <param name="DistanceM">Bu mesafede noktanın starttan uzaklığı (metre). 0 = belirtilmedi.</param>
public sealed record CoursePoint(int RaceId, int PointId, int SortOrder, int DistanceM);

/// <summary>Reader'a özel ayarlar; yarış dosyasında reader başına ayrı saklanır.</summary>
/// <param name="DeviceId">Cihaz kimliği (seri no vb.); bilgi amaçlı.</param>
/// <param name="ComputerName">Reader'ın bağlı olduğu saha bilgisayarının adı (boş = tanımlanmadı).</param>
/// <param name="ComputerIp">Saha bilgisayarının IP adresi (boş = tanımlanmadı).</param>
/// <param name="RaceId">Atanan yarış/mesafe (0 = tüm mesafeler). Bilgi amaçlıdır; sonuç hesabı zaman noktasına göre yapılır.</param>
/// <param name="StreamKind">0 = ham akış (belgeye göre port 10000), 1 = First/Last Seen akışı (belgeye göre port 10200).</param>
public sealed record ReaderConfig(int Id, string Name, string Host, int Port, int PointId, bool Enabled,
    string DeviceId = "", int StreamKind = 0, bool AutoReconnect = true, int ConnectTimeoutSeconds = 5,
    string ComputerName = "", string ComputerIp = "", int RaceId = 0);

public sealed record ManualTime(int Id, string Bib, int PointId, DateTime Time, string Note, DateTime CreatedUtc);

/// <summary>Bir sporcunun hesaplanmış sonucu. Değiştirilemez; arayüze güvenle aktarılır.</summary>
/// <param name="GunTime">Gun Time = geçerli finish geçişi − sporcunun yarış grubunun resmi start zamanı. Resmi start ya da finish yoksa boş.</param>
/// <param name="MatTime">Mat Time = geçerli finish matı geçişi − sporcunun kendi geçerli start matı geçişi. Start ya da finish yoksa boş (tahmin edilmez).</param>
/// <param name="Splits">Ara kontrol noktaları sırasıyla, resmi starta göre süre.</param>
/// <param name="ChipStartMissing">Sporcu bitirdi ama geçerli start matı okuması yok; bu yüzden Mat Time boş.</param>
public sealed record AthleteResult(
    int AthleteId,
    AthleteStatus Status,
    TimeSpan? GunTime,
    TimeSpan? MatTime,
    DateTime? FirstPass,
    DateTime? LastPass,
    TimeSpan?[] Splits,
    TimeSpan[] Laps,
    int? OverallRank,
    int? CategoryRank,
    bool ChipStartMissing,
    int ReadCount,
    DateTime? FinishTime = null);

public sealed record RaceSummary(int RaceId, int Registered, int Started, int Finished);

/// <summary>Sol paneldeki özel seçenekler için sayılar (Tüm Sporcular, Kayıtsız, Mesafesi Atanmamış) ve yarış grubu başına sayılar (anahtar: GroupId).</summary>
public sealed record PanelCounts(RaceSummary All, RaceSummary Unregistered, RaceSummary Unassigned, IReadOnlyDictionary<int, RaceSummary> Groups);

public sealed record UnknownTag(string TagId, DateTime First, DateTime Last, int Count, int LastPointId);

public sealed record CrossingInfo(int PointId, DateTime First, DateTime Last, int Reads, bool Manual);

/// <summary>
/// Zaman GÖSTERİM seçenekleri. Yalnızca ekranda nasıl yazıldığını belirler; saklanan reader zamanlarını,
/// hesaplanan süreleri ve dışa aktarılan dosyaları değiştirmez.
/// </summary>
public sealed class TimeDisplayOptions
{
    public bool Use24Hour { get; init; } = true;
    public string DateFormat { get; init; } = "dd.MM.yyyy";
    /// <summary>Saat gösteriminde saniyenin ondalık basamağı (0–2). Reader çözünürlüğü 1/100 saniyedir.</summary>
    public int ClockDecimals { get; init; } = 2;
    public int GunDecimals { get; init; } = 2;
    /// <summary>Mat Time ondalık basamağı (eski adıyla Chip Time; kayıtlı ayarlarla uyum için ad korunur).</summary>
    public int ChipDecimals { get; init; } = 2;
    public int LapDecimals { get; init; } = 2;
}

public static class TimeFormat
{
    /// <summary>Ekranda kullanılan gösterim seçenekleri (Ayarlar → Zaman Biçimi).</summary>
    public static TimeDisplayOptions Display { get; set; } = new();

    /// <summary>Tam çözünürlüklü süre ("s:dd:ss.yy"). Dışa aktarma ve kayıtlar için; gösterim ayarlarından etkilenmez.</summary>
    public static string Duration(TimeSpan? value) => Duration(value, 2);

    /// <summary>Süreyi istenen ondalık basamakla yazar. Fazla basamaklar yuvarlanmaz, kesilir.</summary>
    public static string Duration(TimeSpan? value, int decimals)
    {
        if (value is not TimeSpan t) return "";
        string sign = t < TimeSpan.Zero ? "-" : "";
        t = t.Duration();
        string head = string.Create(CultureInfo.InvariantCulture, $"{sign}{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}");
        return decimals switch
        {
            <= 0 => head,
            1 => string.Create(CultureInfo.InvariantCulture, $"{head}.{t.Milliseconds / 100}"),
            _ => string.Create(CultureInfo.InvariantCulture, $"{head}.{t.Milliseconds / 10:00}"),
        };
    }

    public static string Gun(TimeSpan? value) => Duration(value, Display.GunDecimals);
    /// <summary>Mat Time gösterimi (ayar adı geriye uyum için ChipDecimals olarak kaldı).</summary>
    public static string Mat(TimeSpan? value) => Duration(value, Display.ChipDecimals);
    public static string Lap(TimeSpan? value) => Duration(value, Display.LapDecimals);

    /// <summary>Tam çözünürlüklü 24 saatlik saat. Dışa aktarma ve kayıtlar için.</summary>
    public static string Clock(DateTime? value) =>
        value is DateTime d ? d.ToString("HH:mm:ss.ff", CultureInfo.InvariantCulture) : "";

    public static string DateClock(DateTime? value) =>
        value is DateTime d ? d.ToString("dd.MM.yyyy HH:mm:ss.ff", CultureInfo.InvariantCulture) : "";

    private static string ClockPattern(bool withFraction)
    {
        var o = Display;
        string fraction = withFraction ? o.ClockDecimals switch { <= 0 => "", 1 => ".f", _ => ".ff" } : "";
        return o.Use24Hour ? "HH:mm:ss" + fraction : "h:mm:ss" + fraction + " tt";
    }

    /// <summary>Ekran için saat (12/24 saat ve ondalık ayarına göre).</summary>
    public static string ShowClock(DateTime? value, bool withFraction = true) =>
        value is DateTime d ? d.ToString(ClockPattern(withFraction), CultureInfo.InvariantCulture) : "";

    /// <summary>Ekran için tarih + saat.</summary>
    public static string ShowDateClock(DateTime? value) =>
        value is DateTime d ? d.ToString(Display.DateFormat + " " + ClockPattern(true), CultureInfo.InvariantCulture) : "";

    /// <summary>"HH:mm:ss" ya da "HH:mm:ss.ff" metnini verilen günün saatine çevirir.</summary>
    public static bool TryParseClock(string text, DateTime day, out DateTime result)
    {
        result = default;
        string[] parts = text.Trim().Replace(',', '.').Split(':');
        if (parts.Length is not (2 or 3)) return false;
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int h) || h > 23) return false;
        if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int m) || m > 59) return false;
        double s = 0;
        if (parts.Length == 3 && (!double.TryParse(parts[2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out s) || s >= 60))
        {
            return false;
        }
        result = day.Date + new TimeSpan(h, m, 0) + TimeSpan.FromMilliseconds(Math.Round(s * 1000));
        return true;
    }
}
