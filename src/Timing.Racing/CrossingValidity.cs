namespace Timing.Racing;

/// <summary>Revizyon 90: bir sporcunun derece / geçiş sorunları.</summary>
public enum CrossingIssueKind
{
    /// <summary>Gun Time ya da Mat Time sıfır / negatif (FINISH resmi starttan ya da START halısından önce) — KESİN geçersiz.</summary>
    NegativeTime,
    /// <summary>START halısı geçişi FINISH'ten sonra — KESİN geçersiz.</summary>
    StartAfterFinish,
    /// <summary>Parkur sırasında sonraki noktanın zamanı öncekinden erken (ör. FINISH 40K'dan önce) — şüpheli: hangi okumanın yanlış olduğu bilinmez.</summary>
    OutOfOrder,
    /// <summary>İki gerçek geçiş arası (ya da resmi starttan geçişe) hız, mesafenin gerçek verisinden hesaplanan üst sınırın üzerinde — şüpheli.</summary>
    ImpossibleSpeed,
}

/// <summary>Revizyon 90: tek bir sorun. <see cref="Invalid"/> = kesin geçersiz; aksi halde operatör incelemesi gerekir (otomatik DQ YOK).</summary>
public sealed record CrossingIssue(CrossingIssueKind Kind, bool Invalid, int Slot, string Text);

/// <summary>Revizyon 90: mesafenin hız modeli — olanaksız hız sınırı (m/s; null = yeterli veri yok, hız denetimi yapılmaz) ve metresi şüpheli etaplar (yuva → yuva).</summary>
public sealed record SpeedModel(double? Ceiling, IReadOnlySet<(int From, int To)> MetreSuspects);

/// <summary>Revizyon 90: sporcunun parkur yuvası (motorun yuva sırası): rol, resmi metre, zaman, gerçek reader geçişi mi.</summary>
public readonly record struct CrossingSlot(string Name, PointKind Role, double Meters, DateTime? Time, bool Real);

/// <summary>
/// Revizyon 90: ORTAK derece / geçiş doğrulaması — YBT Kontrol (<c>RaceIntegrity</c>), YBT Asistan denetimi ve Parkur Takibi aynı kuralları
/// buradan kullanır. Yalnızca okur; hiçbir kaydı değiştirmez, sporcuyu DQ yapmaz. Kesin geçersiz: negatif / sıfır Gun ya da Mat Time, START
/// FINISH'ten sonra. Şüpheli (operatör incelemesi): kronolojik olarak ters geçiş, mesafenin kendi verisine göre olanaksız etap hızı. Hız sınırı
/// sabit kodlanmaz: <see cref="BuildModel"/> mesafedeki sporcuların kendi medyan hızlarından hesaplanır (az veri varsa hız denetimi yapılmaz).
/// </summary>
public static class CrossingValidity
{
    /// <summary>Hız modeli için gereken en az sporcu / etap sayısı (daha azında hız denetimi yapılmaz — tek sporcunun hızına göre karar verilmez).</summary>
    public const int MinSamples = 50;
    /// <summary>Sınır = <see cref="CeilingFactor"/> × sporcuların kendi medyan etap hızlarının %99,9 değeri (en hızlı sporcunun temposunun iki katı).</summary>
    public const double CeilingFactor = 2.0, CeilingPercentile = 0.999;
    /// <summary>Parkur sırasında ardışık iki nokta arasında sporcuların medyan hızı, mesafenin genel medyan etap hızının bu katından büyükse noktanın metresi şüphelidir.</summary>
    public const double MetreSuspectFactor = 1.8;

    /// <summary>Bir etap: önceki gerçek geçişin yuvası (−1 = resmi start) → bu geçişin yuvası, hız (m/s).</summary>
    public readonly record struct Segment(int From, int To, double Speed);

    /// <summary>Sporcunun art arda (zaman sırasıyla) gerçek geçişleri arasındaki etaplar; resmi starttan ilk geçişe dahil, START halısı hariç.</summary>
    public static IEnumerable<Segment> Segments(DateTime? officialStart, IReadOnlyList<CrossingSlot> slots)
    {
        double lastM = 0;
        int lastI = -1;
        DateTime? lastT = officialStart;
        foreach (var (s, i) in slots.Select((s, i) => (s, i)).Where(x => x.s.Real && x.s.Time is not null && x.s.Role != PointKind.Start && x.s.Meters > 0)
                     .OrderBy(x => x.s.Time))
        {
            var t = s.Time!.Value;
            if (lastT is { } lt && t > lt && s.Meters > lastM) yield return new Segment(lastI, i, (s.Meters - lastM) / (t - lt).TotalSeconds);
            if (s.Meters > lastM) (lastM, lastI, lastT) = (s.Meters, i, t);
        }
    }

    /// <summary>Geriye uyumlu: etap hızları (m/s).</summary>
    public static IEnumerable<double> SegmentSpeeds(DateTime? officialStart, IReadOnlyList<CrossingSlot> slots) => Segments(officialStart, slots).Select(x => x.Speed);

    /// <summary>
    /// Mesafenin hız modeli — yalnızca bu mesafenin gerçek verisinden: <paramref name="athletes"/> her sporcunun etapları. Sınır sporcuların KENDİ medyan
    /// hızlarından (tek bir hatalı okuma medyanı bozmaz). Parkur sırasında ardışık iki nokta arasında sporcuların çoğu "olanaksız hızlı" görünüyorsa
    /// sorun sporcuda değil noktanın metresindedir: o etap <see cref="SpeedModel.MetreSuspects"/>'e yazılır, hız denetiminde kullanılmaz.
    /// </summary>
    public static SpeedModel BuildModel(IEnumerable<IReadOnlyList<Segment>> athletes)
    {
        var list = athletes.Where(a => a.Count > 0).ToList();
        var medians = list.Where(a => a.Count >= 3).Select(a => Median(a.Select(x => x.Speed))).OrderBy(v => v).ToList();
        double? ceiling = medians.Count >= MinSamples ? CeilingFactor * medians[Math.Clamp((int)Math.Ceiling(CeilingPercentile * medians.Count) - 1, 0, medians.Count - 1)] : null;
        var suspects = new HashSet<(int, int)>();
        var all = list.SelectMany(a => a).ToList();
        if (all.Count >= MinSamples)
        {
            double overall = Median(all.Select(x => x.Speed));
            foreach (var g in all.Where(x => x.From >= 0 && x.To == x.From + 1).GroupBy(x => (x.From, x.To)))
            {
                var v = g.Select(x => x.Speed).ToList();
                if (v.Count >= MinSamples && Median(v) > MetreSuspectFactor * overall) suspects.Add(g.Key);
            }
        }
        return new SpeedModel(ceiling, suspects);
    }

    private static double Median(IEnumerable<double> values)
    {
        var v = values.OrderBy(x => x).ToList();
        return v.Count == 0 ? 0 : v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
    }

    /// <summary>
    /// Sporcunun sorunları. <paramref name="gun"/> / <paramref name="mat"/> motorun resmi değerleri; <paramref name="model"/> mesafenin hız
    /// modeli (<see cref="BuildModel"/>; null ya da sınırsız = hız denetimi yok). Elle girilen / düzeltilmiş geçişler (Real false) hız ve sıra denetimine girmez.
    /// </summary>
    public static IReadOnlyList<CrossingIssue> Check(DateTime? officialStart, TimeSpan? gun, TimeSpan? mat, IReadOnlyList<CrossingSlot> slots, SpeedModel? model)
    {
        var list = new List<CrossingIssue>();
        int finishSlot = -1, startSlot = -1;
        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].Role == PointKind.Finish && slots[i].Time is not null) finishSlot = i;
            if (slots[i].Role == PointKind.Start && startSlot < 0 && slots[i].Time is not null) startSlot = i;
        }
        if (gun is { } g && g <= TimeSpan.Zero) list.Add(new(CrossingIssueKind.NegativeTime, true, finishSlot, $"Gun Time {Sign(g)} — FINISH resmi starttan önce."));
        if (mat is { } m && m <= TimeSpan.Zero) list.Add(new(CrossingIssueKind.NegativeTime, true, finishSlot, $"Mat Time {Sign(m)} — FINISH START halısından önce."));
        if (startSlot >= 0 && finishSlot >= 0 && slots[startSlot].Time > slots[finishSlot].Time)
            list.Add(new(CrossingIssueKind.StartAfterFinish, true, startSlot, "START halısı geçişi FINISH'ten sonra."));

        // kronoloji: parkur sırasında sonraki gerçek geçiş öncekinden erken olamaz
        DateTime? prev = null;
        string prevName = "";
        for (int i = 0; i < slots.Count; i++)
        {
            var s = slots[i];
            if (!s.Real || s.Time is not { } t || s.Role == PointKind.Start) continue;
            if (prev is { } p && t < p)
            {
                list.Add(new(CrossingIssueKind.OutOfOrder, false, i, $"{s.Name} {t:HH:mm:ss} < {prevName} {p:HH:mm:ss} (parkur sırasına göre ters)."));
                continue;
            }
            prev = t;
            prevName = s.Name;
        }

        // olanaksız hız: zaman sırasında art arda iki gerçek geçiş arası (metresi şüpheli etap hariç); olanaksız geçiş sonraki etabın dayanağı olmaz
        if (model?.Ceiling is { } c)
        {
            double lastM = 0;
            int lastI = -1;
            DateTime? lastT = officialStart;
            string lastName = "resmi start";
            foreach (var (s, i) in slots.Select((s, i) => (s, i)).Where(x => x.s.Real && x.s.Time is not null && x.s.Role != PointKind.Start && x.s.Meters > 0)
                         .OrderBy(x => x.s.Time))
            {
                var t = s.Time!.Value;
                if (lastT is { } lt && s.Meters > lastM && t > lt && !model.MetreSuspects.Contains((lastI, i)))
                {
                    double v = (s.Meters - lastM) / (t - lt).TotalSeconds;
                    if (v > c)
                    {
                        list.Add(new(CrossingIssueKind.ImpossibleSpeed, false, i,
                            $"{lastName} → {s.Name}: {(s.Meters - lastM) / 1000:0.##} km {(t - lt):h\\:mm\\:ss} ({v * 3.6:0.#} km/sa; mesafe sınırı {c * 3.6:0.#} km/sa)."));
                        continue;
                    }
                }
                if (s.Meters > lastM) (lastM, lastI, lastT, lastName) = (s.Meters, i, t, s.Name);
            }
        }
        return list;
    }

    private static string Sign(TimeSpan t) => (t < TimeSpan.Zero ? "-" : "") + t.Duration().ToString(@"h\:mm\:ss");
}
