namespace Timing.Racing;

/// <summary>
/// Revizyon 24: sonuç tablosunun sıralama seçenekleri (eski programdaki "On Bib / On Gun Result …" açılır kutusu).
/// İç adlar kalıcı kayıtta kullanılır; arayüz <see cref="ResultOrdering.Label"/> ile Türkçe / İngilizce etiket gösterir.
/// </summary>
public enum ResultSortMode
{
    OnBib = 0,
    OnGunResult = 1,
    OnMatResult = 2,
    OnWarnings = 3,
    OnMissedCheckpoints = 4,
    FastestLap = 5,
}

/// <summary>Bir sporcunun uyarı sayıları (<see cref="ResultOrdering.WarningsOf"/>). Kritik uyarılar önce gelir.</summary>
public readonly record struct ResultWarnings(int Critical, int Normal)
{
    public int Total => Critical + Normal;
    public bool Any => Total > 0;
}

/// <summary>
/// Sıralama için bir kez hesaplanan sporcu anahtarı (100.000 satırda karşılaştırma başına yeniden hesap yapılmaz).
/// </summary>
/// <param name="Valid">Geçerli derece: durum FINISHED (sonuç motorunun sıralamaya aldığı sporcu).</param>
/// <param name="Missed">Parkurda geçişi olmayan nokta sayısı; sporcunun parkurda hiç geçişi yoksa ya da parkur bilgisi yoksa null.</param>
/// <param name="Fastest">En hızlı geçerli etap (F.Lap ya da çok turlu yarışta tur süresi); yoksa null.</param>
public readonly record struct ResultSortKey(string Bib, bool Valid, TimeSpan? Gun, TimeSpan? Mat, ResultWarnings Warnings, int? Missed, TimeSpan? Fastest);

/// <summary>
/// Revizyon 24: sonuç tablosu sıralaması. Saf hesaptır: yalnızca sonuç motorunun ürettiği değerleri OKUR; sporcu verisini,
/// resmi sonuçları (Gun / Mat Time, derece), F.Lap'ı ve Geçiş Sürelerini DEĞİŞTİRMEZ. Süzgeçler sıralamadan önce uygulanır
/// (sıralama yalnızca görünen satırların düzenidir). Her seçenekte eşitlik göğüs numarasıyla bozulur.
/// </summary>
public static class ResultOrdering
{
    /// <summary>Açılır kutudaki sıra.</summary>
    public static IReadOnlyList<ResultSortMode> Modes { get; } =
        [ResultSortMode.OnBib, ResultSortMode.OnGunResult, ResultSortMode.OnMatResult, ResultSortMode.OnWarnings, ResultSortMode.OnMissedCheckpoints, ResultSortMode.FastestLap];

    public static string Label(ResultSortMode mode, bool english = false) => mode switch
    {
        ResultSortMode.OnBib => english ? "Bib No" : "Göğüs No",
        ResultSortMode.OnGunResult => "Gun Time",
        ResultSortMode.OnMatResult => "Mat Time",
        ResultSortMode.OnWarnings => english ? "Warnings" : "Uyarılar",
        ResultSortMode.OnMissedCheckpoints => english ? "Missed Checkpoints" : "Eksik Kontrol Noktaları",
        ResultSortMode.FastestLap => english ? "Fastest Lap" : "En Hızlı Etap",
        _ => mode.ToString(),
    };

    /// <summary>Kalıcı kayıttaki iç adı çözer (ör. "OnGunResult"); tanınmazsa false.</summary>
    public static bool TryParse(string? text, out ResultSortMode mode)
    {
        mode = ResultSortMode.OnBib;
        return !string.IsNullOrWhiteSpace(text) && Enum.TryParse(text.Trim(), ignoreCase: false, out mode) && Enum.IsDefined(mode);
    }

    /// <summary>Göğüs numarası: sayısal olanlar sayı olarak (2 &lt; 10), sonra sayısal olmayanlar metin olarak, boş en sonda.</summary>
    public static int CompareBib(string? x, string? y)
    {
        x ??= "";
        y ??= "";
        if (x.Length == 0 || y.Length == 0) return x.Length == 0 ? (y.Length == 0 ? 0 : 1) : -1;
        bool nx = long.TryParse(x, out long a), ny = long.TryParse(y, out long b);
        return nx && ny ? a.CompareTo(b) : nx ? -1 : ny ? 1 : string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase);
    }

    /// <summary>
    /// Sporcunun uyarıları (yalnızca sonuç motorunun zaten işaretlediği durumlar; yeni kural eklenmez):
    /// <list type="bullet">
    /// <item>Kritik — Min / Max Lap Time dışındaki her etap (tabloda ⚠): ara nokta etapları, F.Lap; çok turlu yarışta tur.</item>
    /// <item>Kritik — Finish'i olan sporcuda parkurdaki geçilmemiş her ara nokta (TP).</item>
    /// <item>Kritik — Revizyon 42: En Kısa Geçerli Derece dolmadan gelen her finish geçişi (<see cref="AthleteResult.EarlyFinishReads"/>; tabloda Gun Time ⚠).</item>
    /// <item>Uyarı — Finish'i olan sporcuda parkurda Start varken start halısı okuması yok (Mat Time boş).</item>
    /// </list>
    /// </summary>
    /// <param name="layout">Sporcunun mesafesinin parkur düzeni (Start varsa, TP'ler, Finish); <see cref="AthleteResult.CourseReached"/> ile aynı sıra.</param>
    public static ResultWarnings WarningsOf(AthleteResult r, IReadOnlyList<PointKind>? layout)
    {
        int critical = 0, normal = 0;
        int suspiciousSplits = r.SplitSuspicious?.Count(x => x) ?? 0;
        critical += suspiciousSplits + (r.FirstLapSuspicious ? 1 : 0);
        // LapSuspicious = herhangi bir etap / tur şüpheli; ara nokta ve F.Lap dışındaki (çok turlu yarışta tur) için bir kez sayılır.
        if (r.LapSuspicious && suspiciousSplits == 0 && !r.FirstLapSuspicious) critical++;
        // Revizyon 42: En Kısa Geçerli Derece dolmadan gelen (finiş sayılmayan) her finish geçişi.
        critical += r.EarlyFinishReads;

        if (r.FinishTime is not null && r.CourseReached is { } reached && layout is not null)
        {
            for (int i = 0; i < reached.Length && i < layout.Count; i++)
            {
                if (reached[i]) continue;
                if (layout[i] == PointKind.Checkpoint) critical++;
                else if (layout[i] == PointKind.Start) normal++;
            }
        }
        return new ResultWarnings(critical, normal);
    }

    /// <summary>
    /// Parkurda geçişi olmayan Start / TP / Finish sayısı. Sporcunun parkurda hiç geçişi yoksa (başlamamış, resmi start yok,
    /// parkur bilgisi yok) null: bu sporcular "eksik nokta" sıralamasında en altta kalır.
    /// </summary>
    public static int? MissedCheckpoints(AthleteResult r)
    {
        if (r.CourseReached is not { Length: > 0 } reached) return null;
        int passed = reached.Count(x => x);
        return passed == 0 ? null : reached.Length - passed;
    }

    /// <summary>
    /// En hızlı geçerli etap: F.Lap ve (çok turlu yarışta) motorun hesapladığı tur süreleri arasından en kısası.
    /// Min / Max Lap Time dışındaki (⚠) değerler geçerli sayılmaz. Hiç geçerli etap yoksa null.
    /// </summary>
    public static TimeSpan? FastestLap(AthleteResult r, Race? race)
    {
        TimeSpan? best = null;
        void Consider(TimeSpan t)
        {
            if (t <= TimeSpan.Zero) return;
            if (race is not null && LapCalculator.OutOfRange(race, t)) return;
            if (best is null || t < best) best = t;
        }
        if (r.FirstLap is TimeSpan f && !r.FirstLapSuspicious) Consider(f);
        if (race is { Laps: > 1 }) foreach (var lap in r.Laps) Consider(lap);
        return best;
    }

    public static ResultSortKey KeyOf(Athlete a, AthleteResult r, Race? race, IReadOnlyList<PointKind>? layout) =>
        new(a.Bib, r.Status == AthleteStatus.Finished, r.GunTime, r.MatTime, WarningsOf(r, layout), MissedCheckpoints(r), FastestLap(r, race));

    /// <summary>
    /// Seçeneğe göre karşılaştırma (her zaman artan; boş / geçersiz değerler sonda; eşitlikte göğüs no):
    /// <list type="bullet">
    /// <item>Göğüs No: sayısal göğüs numarası.</item>
    /// <item>Gun / Mat Time: önce geçerli derecesi olanlar (FINISHED) süreye göre, sonra süresi olup derecesi olmayanlar
    /// (ör. elle DSQ / DNF), en sonda süresi olmayanlar.</item>
    /// <item>Uyarılar: kritik uyarı sayısı çok olan önce, sonra toplam uyarı; uyarısız sporcular altta.</item>
    /// <item>Eksik Kontrol Noktaları: eksik nokta sayısı çok olan önce; eksiği olmayanlar sonra; parkurda hiç geçişi olmayanlar en altta.</item>
    /// <item>En Hızlı Etap: en kısa geçerli etap önce; geçerli etap verisi olmayanlar altta.</item>
    /// </list>
    /// </summary>
    public static int Compare(ResultSortMode mode, in ResultSortKey x, in ResultSortKey y)
    {
        int c = mode switch
        {
            ResultSortMode.OnGunResult => CompareTime(x.Valid, x.Gun, y.Valid, y.Gun),
            ResultSortMode.OnMatResult => CompareTime(x.Valid, x.Mat, y.Valid, y.Mat),
            ResultSortMode.OnWarnings => x.Warnings.Critical != y.Warnings.Critical
                ? y.Warnings.Critical.CompareTo(x.Warnings.Critical)
                : y.Warnings.Total.CompareTo(x.Warnings.Total),
            ResultSortMode.OnMissedCheckpoints => CompareMissed(x.Missed, y.Missed),
            ResultSortMode.FastestLap => (x.Fastest, y.Fastest) switch
            {
                (null, null) => 0,
                (null, _) => 1,
                (_, null) => -1,
                var (a, b) => a!.Value.CompareTo(b!.Value),
            },
            _ => 0,
        };
        return c != 0 ? c : CompareBib(x.Bib, y.Bib);
    }

    /// <summary>Sıralanmış kopya (testler ve dışa aktarma için; kaynak listeyi değiştirmez). Kararlı sıralama.</summary>
    public static List<T> Sort<T>(IEnumerable<T> items, Func<T, ResultSortKey> key, ResultSortMode mode)
    {
        var keyed = items.Select(i => (Item: i, Key: key(i))).ToList();
        return [.. keyed.OrderBy(k => k, Comparer<(T Item, ResultSortKey Key)>.Create((p, q) => Compare(mode, p.Key, q.Key))).Select(k => k.Item)];
    }

    private static int CompareTime(bool validX, TimeSpan? x, bool validY, TimeSpan? y)
    {
        int tierX = x is null ? 2 : validX ? 0 : 1, tierY = y is null ? 2 : validY ? 0 : 1;
        if (tierX != tierY) return tierX.CompareTo(tierY);
        return x is TimeSpan a && y is TimeSpan b ? a.CompareTo(b) : 0;
    }

    private static int CompareMissed(int? x, int? y)
    {
        if (x is null || y is null) return x is null ? (y is null ? 0 : 1) : -1;
        return y.Value.CompareTo(x.Value);
    }
}
