namespace Timing.Racing;

/// <summary>Revizyon 15: ara süre gösterimi.</summary>
public enum LapType
{
    /// <summary>Başlangıçtan itibaren birikimli süre (varsayılan; önceki davranış).</summary>
    Cumulative = 0,
    /// <summary>İki ardışık kontrol noktası arasında geçen süre.</summary>
    LapTime = 1,
}

/// <summary>
/// Revizyon 15: ara sürelerin başlangıcı. Revizyon 85 (kullanıcı standardı): sonuç ekranı, dışa aktarma ve bütün çıktılarda START, ara noktalar ve
/// FINISH HER ZAMAN resmi yarış başlangıcından (Gun) hesaplanır; <see cref="Mat"/> yalnızca eski kayıtlarda saklı değer olarak okunur, hesapta
/// KULLANILMAZ (Mat Time sonucu ayrıca hesaplanır ve değişmez).
/// </summary>
public enum SplitBase
{
    /// <summary>Resmi start (Gun Time başlangıcı; tek geçerli referans).</summary>
    Gun = 0,
    /// <summary>Eski ayar (Revizyon 15–84): sporcunun kendi start matı. Revizyon 85'ten beri gösterimde yok sayılır.</summary>
    Mat = 1,
}

/// <summary>Parkurda Start'tan sonraki bir durak: ara nokta (sonuç motorundaki ara nokta sırası) ya da Finish.</summary>
public readonly record struct CourseStop(int CheckIndex, bool IsFinish)
{
    public static CourseStop Finish => new(-1, true);
}

/// <summary>Hesaplanan gösterim değerleri (<see cref="LapCalculator.Compute"/>).</summary>
/// <param name="Course">Revizyon 17: parkur sırasıyla Geçiş Süreleri — Start (parkurda varsa), ara noktalar, Finish. Geçiş yoksa null.</param>
public sealed record LapView(TimeSpan?[] Splits, bool[] Suspicious, TimeSpan? FirstLap, bool FirstLapSuspicious, bool AnySuspicious, TimeSpan?[]? Course = null);

/// <summary>
/// Revizyon 15 — ara süre gösterimi (Cumulative / Lap Time), F.Lap ve şüpheli etap işareti. Saf hesaptır: yalnızca sonuç
/// motorunun bulduğu geçiş zamanlarını okur; ham okumaları, geçişleri, resmi Gun Time / Mat Time ve sıralamayı DEĞİŞTİRMEZ.
/// Eksik geçişten süre uydurulmaz: bir etabın iki ucundan biri yoksa o etap boş kalır (atlanan nokta köprülenmez).
/// </summary>
public static class LapCalculator
{
    /// <param name="race">Mesafe ayarları (Lap Type, başlangıç, Min / Max Lap Time, tur sayısı).</param>
    /// <param name="gun">Resmi start (yoksa her şey boş).</param>
    /// <param name="chipStart">Sporcunun geçerli start matı geçişi (yoksa null).</param>
    /// <param name="checkPass">Ara noktalardaki geçerli geçiş (mutlak zaman; motorun ara nokta sırasıyla). Geçiş yoksa null.</param>
    /// <param name="firstFinish">İlk geçerli finish geçişi (çok turlu yarışta 1. turun sonu); yoksa null.</param>
    /// <param name="laps">Tur süreleri (motorun hesapladığı; çok turlu yarışta her tur sınırlarla denetlenir).</param>
    /// <param name="course">Mesafenin parkuru: Start'tan sonraki duraklar sırasıyla (ara noktalar, en sonda Finish).</param>
    /// <param name="courseHasStart">Revizyon 17: parkurda Start noktası var mı (Geçiş Süreleri'nin ilk değeri Start olur).</param>
    /// <param name="finish">Revizyon 17: resmi (son turun) finish geçişi; verilmezse <paramref name="firstFinish"/>.</param>
    public static LapView Compute(Race race, DateTime? gun, DateTime? chipStart, IReadOnlyList<DateTime?> checkPass,
        DateTime? firstFinish, IReadOnlyList<TimeSpan> laps, IReadOnlyList<CourseStop> course, bool courseHasStart = false, DateTime? finish = null)
    {
        var splits = new TimeSpan?[checkPass.Count];
        var suspicious = new bool[checkPass.Count];
        // Revizyon 17: parkur sırasıyla geçiş süreleri; her nokta kendi yerinde (eksik geçiş sonrakileri kaydırmaz).
        var passes = new TimeSpan?[(courseHasStart ? 1 : 0) + course.Count];
        if (gun is null) return new LapView(splits, suspicious, null, false, false, passes);

        // Revizyon 85: referans HER ZAMAN resmi start (Gun) — mesafenin eski "Mat" ayarı yok sayılır. START = start halısı geçişi − resmi start,
        // ara noktalar ve FINISH = geçiş − resmi start. Milisaniye korunur; yuvarlama yalnızca gösterimde. Geçiş yoksa boş.
        DateTime? origin = gun;
        int slot = 0;
        if (courseHasStart) passes[slot++] = Between(gun, chipStart);
        if (race.LapType == LapType.Cumulative)
        {
            for (int k = 0; k < checkPass.Count; k++) splits[k] = Between(origin, checkPass[k]);
        }

        bool any = false, firstSuspicious = false;
        TimeSpan? firstLap = null;
        DateTime? prev = origin;
        for (int i = 0; i < course.Count; i++)
        {
            var stop = course[i];
            DateTime? pass = stop.IsFinish ? firstFinish : stop.CheckIndex >= 0 && stop.CheckIndex < checkPass.Count ? checkPass[stop.CheckIndex] : null;
            var leg = Between(prev, pass);
            bool outside = leg is TimeSpan l && OutOfRange(race, l);
            if (!stop.IsFinish && stop.CheckIndex >= 0 && stop.CheckIndex < checkPass.Count)
            {
                if (race.LapType == LapType.LapTime) splits[stop.CheckIndex] = leg;
                suspicious[stop.CheckIndex] = outside;
            }
            // Cumulative: başlangıçtan bu noktaya; Lap Time: önceki noktadan bu noktaya (iki uçtan biri yoksa boş, köprü kurulmaz).
            passes[slot++] = race.LapType == LapType.LapTime ? leg
                : stop.IsFinish ? Between(origin, finish ?? firstFinish) : Between(origin, pass);
            any |= outside;
            if (i == 0)
            {
                firstLap = FirstLap(chipStart, pass);
                firstSuspicious = firstLap is TimeSpan f && OutOfRange(race, f);
            }
            prev = pass; // geçiş yoksa sonraki etap da boş kalır (köprü kurulmaz)
            if (stop.IsFinish) break;
        }

        // Çok turlu yarışta her tur ayrıca sınırlarla denetlenir (tek turda tur = tüm yarış olduğundan denetlenmez).
        if (race.Laps > 1)
        {
            foreach (var lap in laps) any |= OutOfRange(race, lap);
        }
        return new LapView(splits, suspicious, firstLap, firstSuspicious, any || firstSuspicious, passes);
    }

    /// <summary>
    /// F.Lap tanımı (bağımsız tutulur; eski programdaki kesin davranış doğrulanınca yalnızca burası değişir):
    /// sporcunun Start halısı geçişi ile parkurdaki ilk sonraki noktanın (ilk ara nokta ya da ara nokta yoksa Finish)
    /// geçişi arasındaki süre. İki geçişten biri yoksa ya da sıra bozuksa boş.
    /// </summary>
    public static TimeSpan? FirstLap(DateTime? startMatPass, DateTime? firstPointPass) => Between(startMatPass, firstPointPass);

    /// <summary>Min Lap Time / Max Lap Time dışında mı? 0 = o sınır uygulanmaz.</summary>
    public static bool OutOfRange(Race race, TimeSpan leg) =>
        (race.MinLapSeconds > 0 && leg < TimeSpan.FromSeconds(race.MinLapSeconds))
        || (race.MaxLapSeconds > 0 && leg > TimeSpan.FromSeconds(race.MaxLapSeconds));

    private static TimeSpan? Between(DateTime? from, DateTime? to) =>
        from is DateTime a && to is DateTime b && b >= a ? b - a : null;
}
