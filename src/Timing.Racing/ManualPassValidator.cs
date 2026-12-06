namespace Timing.Racing;

/// <summary>Revizyon 34: manuel derece satırındaki verinin kaynağı.</summary>
public enum PassSource
{
    /// <summary>Geçiş yok (--:--:--).</summary>
    Missing = 0,
    /// <summary>Reader ölçümü (ham chip okuması).</summary>
    Real = 1,
    /// <summary>Elle girilen geçiş (kamera, yedek reader, görevli kaydı …).</summary>
    Manual = 2,
    /// <summary>Gerçek ölçümün yetkili onayıyla düzeltilmiş hali (ham okuma değişmez; sonuç düzeltilmiş zamanı kullanır).</summary>
    Corrected = 3,
    /// <summary>Hesaplanan tahmini geçiş (Revizyon 26 / 34). Resmi süre ve parkur tamamlama kanıtı DEĞİLDİR.</summary>
    Estimated = 4,
}

/// <summary>Manuel girişin yazıldığı biçim. Mutlak saat ile derece birbirine karıştırılmaz.</summary>
public enum ManualInputMode
{
    /// <summary>Mutlak geçiş saati (HH:mm:ss[.ff]).</summary>
    Clock = 0,
    /// <summary>Resmi starta (Gun) göre geçiş derecesi.</summary>
    GunDegree = 1,
    /// <summary>Sporcunun start matı geçişine (Mat) göre geçiş derecesi.</summary>
    MatDegree = 2,
}

/// <summary>Doğrulama için sporcunun kendi parkurundaki bir nokta.</summary>
/// <param name="Time">Noktada geçerli (gerçek / manuel / düzeltilmiş) geçiş; tahmini geçiş burada YOKTUR (sıra denetiminde kullanılmaz).</param>
public sealed record ValidationSlot(int PointId, string Name, PointKind Role, double Metres, DateTime? Time, PassSource Source);

/// <summary>Kaydedilmek istenen yeni geçiş (slot sırası = parkur sırası).</summary>
public sealed record ManualPassEntry(int SlotIndex, DateTime Time);

public enum IssueLevel
{
    /// <summary>Kayıt engellenir.</summary>
    Error = 0,
    /// <summary>Kayıt ancak kullanıcı ayrıca onaylarsa yapılır.</summary>
    Warning = 1,
}

public sealed record ManualPassIssue(int SlotIndex, IssueLevel Level, string Code, string Message);

/// <summary>
/// Revizyon 34: manuel geçişlerin parkur sırasına göre doğrulanması (yalnızca okur, deterministik).
/// <list type="bullet">
/// <item>Hata (kayıt engellenir): resmi start yok; resmi starttan önce (negatif derece); önceki noktadan erken / aynı; sonraki noktadan
/// geç / aynı; Start satırı resmi startla uyumsuz (motorun kabul ettiği aralık dışında); Finish Min Lap Time'dan kısa.</item>
/// <item>Uyarı (ayrı onay gerekir): olağan dışı etap süresi — etap hızı sporcunun çevresindeki geçerli geçişlerden hesaplanan
/// ortalama hızından <see cref="UnusualPaceFactor"/> kat hızlı ya da yavaş.</item>
/// </list>
/// Geçersiz saat metni ayrıştırmada (<see cref="ManualTimeInput"/>) yakalanır.
/// </summary>
public static class ManualPassValidator
{
    /// <summary>
    /// Olağan dışı etap eşiği: etap hızı sporcunun kendi ortalama hızının bu kat fazlası ya da bu kata bölümü dışında ise uyarı.
    /// Organizasyona özel bir sayı değildir; yalnızca uyarı üretir (kayıt kullanıcı onayıyla yapılabilir).
    /// </summary>
    public const double UnusualPaceFactor = 2.0;

    /// <summary>Motorun start matı geçişini kabul ettiği aralık (resmi starttan önce / sonra). <see cref="RaceEngine"/> ile aynı.</summary>
    public static readonly TimeSpan StartEarly = TimeSpan.FromSeconds(2);
    /// <summary>Revizyon 36 öncesi sabit pencere; çağıran mesafenin Start Geçiş Penceresini vermezse kullanılır.</summary>
    public static readonly TimeSpan StartLate = RaceEngine.LegacyStartWindow;

    /// <param name="startWindow">Revizyon 36: mesafenin etkin Start Geçiş Penceresi (<see cref="RaceEngine.StartWindowOf"/>); null = <see cref="StartLate"/>.</param>
    public static List<ManualPassIssue> Validate(IReadOnlyList<ValidationSlot> slots, IReadOnlyList<ManualPassEntry> entries,
        DateTime? officialStart, int minLapSeconds = 0, TimeSpan? startWindow = null)
    {
        var late = startWindow ?? StartLate;
        var issues = new List<ManualPassIssue>();
        if (entries.Count == 0) return issues;
        if (officialStart is not DateTime gun)
        {
            foreach (var e in entries) issues.Add(new(e.SlotIndex, IssueLevel.Error, "no-start", "Resmi start verilmemiş; geçiş derecesi hesaplanamaz. Önce mesafeye start verin."));
            return issues;
        }

        // Birleşik zaman çizelgesi: mevcut geçerli geçişler + yeni girişler (yeni giriş aynı satırdaki eskisinin yerine geçer).
        var times = new DateTime?[slots.Count];
        var isNew = new bool[slots.Count];
        for (int i = 0; i < slots.Count; i++) times[i] = slots[i].Time;
        foreach (var e in entries)
        {
            if (e.SlotIndex < 0 || e.SlotIndex >= slots.Count)
            {
                issues.Add(new(e.SlotIndex, IssueLevel.Error, "slot", "Nokta sporcunun parkurunda değil."));
                continue;
            }
            if (isNew[e.SlotIndex])
            {
                issues.Add(new(e.SlotIndex, IssueLevel.Error, "twice", $"{slots[e.SlotIndex].Name}: aynı noktaya iki giriş yapılamaz."));
                continue;
            }
            isNew[e.SlotIndex] = true;
            times[e.SlotIndex] = e.Time;
        }

        DateTime? chipStart = slots.Count > 0 && slots[0].Role == PointKind.Start ? times[0] : null;
        foreach (var e in entries)
        {
            int i = e.SlotIndex;
            if (i < 0 || i >= slots.Count || !isNew[i] || times[i] != e.Time) continue;
            var s = slots[i];
            var t = e.Time;
            if (s.Role == PointKind.Start)
            {
                if (t < gun - StartEarly || t > gun + late)
                {
                    issues.Add(new(i, IssueLevel.Error, "start-window",
                        $"{s.Name}: start matı geçişi resmi startla uyumsuz ({Clock(t)}; resmi start {Clock(gun)}). Sonuç motoru yalnızca resmi starttan " +
                        $"{StartEarly.TotalSeconds:0} sn önce ile Start Geçiş Penceresi sonu ({(int)late.TotalMinutes:00}:{late.Seconds:00}) arasını start kabul eder."));
                }
            }
            else if (t < gun)
            {
                issues.Add(new(i, IssueLevel.Error, "negative", $"{s.Name}: geçiş resmi starttan ({Clock(gun)}) önce — derece negatif olur."));
                continue;
            }

            int prev = -1, next = -1;
            for (int k = i - 1; k >= 0; k--)
            {
                if (times[k] is not null) { prev = k; break; }
            }
            for (int k = i + 1; k < slots.Count; k++)
            {
                if (times[k] is not null) { next = k; break; }
            }
            if (prev >= 0 && times[prev]!.Value >= t)
            {
                issues.Add(new(i, IssueLevel.Error, "before-prev",
                    $"{s.Name}: geçiş ({Clock(t)}) önceki noktadan ({slots[prev].Name} {Clock(times[prev])}) daha erken ya da aynı."));
            }
            if (next >= 0 && times[next]!.Value <= t)
            {
                issues.Add(new(i, IssueLevel.Error, "after-next",
                    $"{s.Name}: geçiş ({Clock(t)}) sonraki noktadan ({slots[next].Name} {Clock(times[next])}) daha geç ya da aynı."));
            }
            if (s.Role == PointKind.Finish && minLapSeconds > 0 && t - (chipStart ?? gun) < TimeSpan.FromSeconds(minLapSeconds))
            {
                issues.Add(new(i, IssueLevel.Error, "min-lap",
                    $"{s.Name}: Finish süresi mesafenin Min Lap Time değerinden ({TimeSpan.FromSeconds(minLapSeconds):hh\\:mm\\:ss}) kısa; sonuç motoru bu geçişi finiş saymaz."));
            }
            if (issues.Any(x => x.SlotIndex == i && x.Level == IssueLevel.Error)) continue;
            if (Unusual(slots, times, i) is { } warn) issues.Add(new(i, IssueLevel.Warning, "unusual-leg", warn));
        }
        return issues;
    }

    /// <summary>
    /// Olağan dışı etap: yeni geçişin önceki ve sonraki etap hızları, sporcunun girişin çevresindeki (önceki → sonraki ya da
    /// başlangıç → önceki) ortalama hızıyla karşılaştırılır. Metre bilgisi yoksa denetlenmez.
    /// </summary>
    private static string? Unusual(IReadOnlyList<ValidationSlot> slots, DateTime?[] times, int i)
    {
        var s = slots[i];
        if (s.Metres <= 0 && s.Role != PointKind.Start) return null;
        int prev = -1, next = -1;
        for (int k = i - 1; k >= 0; k--)
        {
            if (times[k] is not null && (slots[k].Metres > 0 || slots[k].Role == PointKind.Start)) { prev = k; break; }
        }
        for (int k = i + 1; k < slots.Count; k++)
        {
            if (times[k] is not null && slots[k].Metres > 0) { next = k; break; }
        }
        if (prev < 0 || next < 0) return null;
        double ref_ = Pace(slots[prev].Metres, times[prev]!.Value, slots[next].Metres, times[next]!.Value);
        if (double.IsNaN(ref_)) return null;
        double a = Pace(slots[prev].Metres, times[prev]!.Value, s.Metres, times[i]!.Value);
        double b = Pace(s.Metres, times[i]!.Value, slots[next].Metres, times[next]!.Value);
        foreach (var (leg, from, to) in new[] { (a, slots[prev].Name, s.Name), (b, s.Name, slots[next].Name) })
        {
            if (double.IsNaN(leg)) continue;
            if (leg > ref_ * UnusualPaceFactor || leg < ref_ / UnusualPaceFactor)
            {
                return $"{s.Name}: olağan dışı etap süresi ({from} → {to} {PaceText(leg)}/km; sporcunun bu bölümdeki ortalaması {PaceText(ref_)}/km). " +
                       "Değeri kontrol edin; yine de kaydetmek için ayrıca onay gerekir.";
            }
        }
        return null;
    }

    /// <summary>Saniye / km. Metre ya da zaman farkı pozitif değilse NaN.</summary>
    private static double Pace(double m1, DateTime t1, double m2, DateTime t2)
    {
        if (m2 <= m1 || t2 <= t1) return double.NaN;
        return (t2 - t1).TotalSeconds / ((m2 - m1) / 1000.0);
    }

    private static string PaceText(double secPerKm) => TimeSpan.FromSeconds(Math.Round(secPerKm)).ToString(@"m\:ss");

    private static string Clock(DateTime? t) => t is DateTime d ? d.ToString("HH:mm:ss.ff", System.Globalization.CultureInfo.InvariantCulture) : "—";
}

/// <summary>
/// Revizyon 34: manuel giriş metninin ayrıştırılması. Mutlak saat (Clock) yarış gününün saatidir; derece (Gun / Mat) açıkça seçilen
/// referansa EKLENİR. Ayrıştırılamayan metin geçersiz saat olarak raporlanır; hiçbir değer tahmin edilmez.
/// </summary>
public static class ManualTimeInput
{
    /// <summary>
    /// <paramref name="text"/>: Clock için "HH:mm[:ss[.ff]]"; derece için "[H:]mm:ss[.ff]" (saat 99'a kadar). Başarılıysa mutlak zaman.
    /// Derece modunda referans (<paramref name="reference"/>) zorunludur.
    /// </summary>
    public static bool TryParse(string text, ManualInputMode mode, DateTime day, DateTime? reference, out DateTime time, out string error)
    {
        time = default;
        error = "";
        text = (text ?? "").Trim();
        if (text.Length == 0)
        {
            error = "Boş değer.";
            return false;
        }
        if (mode == ManualInputMode.Clock)
        {
            if (!TimeFormat.TryParseClock(text, day, out time))
            {
                error = $"Geçersiz saat: \"{text}\" (ör. 09:39:18 ya da 09:39:18.25).";
                return false;
            }
            return true;
        }
        if (reference is not DateTime r)
        {
            error = mode == ManualInputMode.MatDegree
                ? "Mat derecesi için sporcunun start matı geçişi yok; mutlak saat ya da Gun derecesi girin."
                : "Gun derecesi için resmi start yok.";
            return false;
        }
        if (!TryParseDegree(text, out var span))
        {
            error = $"Geçersiz derece: \"{text}\" (ör. 0:39:18 ya da 39:18.25).";
            return false;
        }
        time = r + span;
        return true;
    }

    /// <summary>"[H:]mm:ss[.ff]" → süre (negatif kabul edilmez).</summary>
    public static bool TryParseDegree(string text, out TimeSpan span)
    {
        span = default;
        string[] parts = text.Trim().Replace(',', '.').Split(':');
        if (parts.Length is not (2 or 3)) return false;
        int h = 0, m;
        int idx = 0;
        if (parts.Length == 3)
        {
            if (!int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out h) || h > 99) return false;
            idx = 1;
        }
        if (!int.TryParse(parts[idx], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out m) || m > 59) return false;
        if (!double.TryParse(parts[idx + 1], System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out double s) || s >= 60) return false;
        span = new TimeSpan(h, m, 0) + TimeSpan.FromMilliseconds(Math.Round(s * 1000));
        return true;
    }
}
