using System.Globalization;
using Timing.Racing;

namespace Timing.App.Manual;

/// <summary>Revizyon 74 / 78: Manuel Derece Ekle tablosundaki zamanın kaynağı.</summary>
public enum DegreeSource
{
    /// <summary>Gerçek reader okuması (ham chip; değişmeyen satırda milisaniyesiyle korunur).</summary>
    Chip,
    /// <summary>Daha önce kaydedilmiş manuel geçiş.</summary>
    SavedManual,
    /// <summary>Yetkili düzeltmesi (kayıtlı).</summary>
    Corrected,
    /// <summary>Bu pencerede operatörün doğrudan girdiği derece — kaydedilince "Manuel"; sabit referanstır.</summary>
    Manual,
    /// <summary>Sistemin bu pencerede otomatik (yeniden) hesapladığı derece — turuncu; doğrulanmış gerçek geçiş / rekor kanıtı DEĞİLDİR.</summary>
    Estimated,
    /// <summary>Zaman yok (hesaplanamadı).</summary>
    Missing,
    /// <summary>Revizyon 78: daha önce kaydedilmiş tahmini ara geçiş (sonuca girmez).</summary>
    SavedEstimate,
    /// <summary>Revizyon 78: daha önce otomatik yeniden hesaplanıp düzeltme kaydı olarak saklanmış derece.</summary>
    SavedRecalculated,
}

/// <summary>Planlanan satır. <paramref name="Time"/> = yeni (sonuçta kullanılacak) zaman, <paramref name="Current"/> = pencere açılırken mevcut zaman.
/// <paramref name="PrevAnchor"/> / <paramref name="NextAnchor"/>: otomatik hesabın dayandığı referans satırlar (-1 = parkurda Start yokken girilen START).</summary>
public sealed record DegreeRow(int Index, int PointId, string Name, PointKind Role, double Metres, DateTime? Time, DegreeSource Source, TimeSpan? Elapsed,
    int PrevAnchor, int NextAnchor, string Note, DateTime? Current = null, DegreeSource CurrentSource = DegreeSource.Missing, bool Locked = false)
{
    /// <summary>Yeni zaman mevcut zamandan farklı (kaydedilecek satır).</summary>
    public bool Changed => Time != Current && Time is not null && Source is DegreeSource.Manual or DegreeSource.Estimated;

    public bool IsNew => Changed;

    /// <summary>Yeni − mevcut (yalnızca ikisi de varsa).</summary>
    public TimeSpan? Difference => Time is DateTime t && Current is DateTime c ? t - c : null;

    public string SourceText => TextOf(Source);

    public string CurrentSourceText => TextOf(CurrentSource);

    public static string TextOf(DegreeSource s) => s switch
    {
        DegreeSource.Chip => "Chip",
        DegreeSource.SavedManual => "Manuel (kayıtlı)",
        DegreeSource.Corrected => "Düzeltilmiş (yetkili)",
        DegreeSource.Manual => "Manuel",
        DegreeSource.Estimated => "Tahmini (otomatik)",
        DegreeSource.SavedEstimate => "Tahmini (kayıtlı)",
        DegreeSource.SavedRecalculated => "Otomatik (kayıtlı)",
        _ => "Eksik",
    };
}

/// <summary>Planın sonucu: satırlar, START / FINISH, toplam süre ve doğrulama bulguları.</summary>
public sealed record DegreePlan(IReadOnlyList<DegreeRow> Rows, DateTime? Start, DateTime? Finish, TimeSpan? Total, IReadOnlyList<ManualPassIssue> Issues)
{
    public bool HasErrors => Issues.Any(i => i.Level == IssueLevel.Error);
    public bool HasWarnings => Issues.Any(i => i.Level == IssueLevel.Warning);
    public IEnumerable<DegreeRow> Changes => Rows.Where(r => r.Changed);
    public IEnumerable<DegreeRow> NewManual => Changes.Where(r => r.Source == DegreeSource.Manual);
    public IEnumerable<DegreeRow> NewEstimates => Changes.Where(r => r.Source == DegreeSource.Estimated);
}

/// <summary>
/// Revizyon 74: START ve FINISH verildiğinde eksik ara noktaların geçiş zamanlarını noktaların GERÇEK metre değerleriyle orantılı hesaplar.
/// Revizyon 78: BÜTÜN satırlar (START, ara noktalar, FINISH; chip / manuel / düzeltilmiş / tahmini) değiştirilebilir. Yalnızca okur (deterministik).
/// <list type="bullet">
/// <item>Referanslar: START, FINISH ve operatörün elle değiştirdiği ("Manuel") satırlar. İki referans arasındaki bütün diğer satırlar sporcunun eski etap
/// oranları korunarak yeniden hesaplanır: yeni = yeniA + (eski − eskiA) · (yeniB − yeniA) / (eskiB − eskiA). İki referans değişmediyse satır AYNEN kalır
/// (gerçek chip milisaniyesi korunur).</item>
/// <item>Referanslar arasında geçerli eski zaman dağılımı yoksa (ör. eski FINISH yok) mevcut zamanlı satırlar korunur; zamanı olmayan satırlar en yakın
/// zamanlı satırlar arasında metreyle orantılı hesaplanır (metresi bilinmeyen nokta uydurulmaz).</item>
/// <item>Eski START yoksa oran hesabında START = resmi start (Gun Time referansı). Resmi Gun Start hiçbir zaman değişmez.</item>
/// <item>Düzeltme kaydı yazılamayan satırlar kilitlidir ve sabit referanstır (<see cref="LockReason"/>: çok turlu mesafe, ortak Start / Finish halısı).</item>
/// <item>Kronolojik sıra ve mevcut manuel geçiş kuralları (<see cref="ManualPassValidator"/>: resmi start, start penceresi, En Kısa Geçerli Derece) uygulanır.</item>
/// </list>
/// </summary>
public static class ManualDegreePlanner
{
    public const string DisplayFormat = "dd.MM.yyyy HH:mm:ss.fff";

    private static readonly string[] DateFormats =
    [
        "dd.MM.yyyy HH:mm:ss.FFFFFFF", "d.M.yyyy HH:mm:ss.FFFFFFF", "dd.MM.yyyy HH:mm:ss", "d.M.yyyy HH:mm:ss", "dd.MM.yyyy HH:mm", "d.M.yyyy HH:mm",
        "yyyy-MM-dd HH:mm:ss.FFFFFFF", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm",
    ];

    private static readonly string[] TimeFormats = ["H:mm:ss.FFFFFFF", "H:mm:ss", "H:mm"];

    public static string Text(DateTime? t) => t is DateTime v ? v.ToString(DisplayFormat, CultureInfo.InvariantCulture) : "";

    /// <summary>
    /// Tarih + saat ("13.12.2026 09:41:07.250") ya da yalnızca saat ("09:41:07.250") ayrıştırır. Yalnızca saatte gün <paramref name="notBefore"/>'dan
    /// alınır; saat ondan önceyse ertesi gün kabul edilir (gece yarısını aşan yarış). Kesirli saniye korunur (yuvarlanmaz).
    /// </summary>
    public static bool TryParse(string? text, DateTime notBefore, out DateTime time)
    {
        string s = (text ?? "").Trim().Replace(',', '.');
        if (DateTime.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out time)) return true;
        if (DateTime.TryParseExact(s, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.NoCurrentDateDefault, out var clock))
        {
            time = notBefore.Date + clock.TimeOfDay;
            if (time < notBefore) time = time.AddDays(1);
            return true;
        }
        time = default;
        return false;
    }

    /// <summary>
    /// Revizyon 78: satırın düzeltme kaydıyla değiştirilememe nedeni (null = değiştirilebilir). Yalnızca sonuçta zamanı olan (gerçek / manuel /
    /// düzeltilmiş) satırlar için: çok turlu mesafede düzeltme noktadaki bütün turların yerine geçer; ortak Start / Finish halısında tek noktanın
    /// düzeltilmesi start ve finişi birlikte etkiler (Revizyon 34 / 49 kuralları).
    /// </summary>
    public static string? LockReason(ManualSheet sheet, ManualSheetRow r)
    {
        if (r.Source is not (PassSource.Real or PassSource.Manual or PassSource.Corrected)) return null;
        if (sheet.Race.Laps > 1) return $"{sheet.Race.Laps} turlu mesafe: mevcut ölçüm bu pencerede değiştirilemez (düzeltme bütün turların yerine geçer).";
        if (sheet.Layout == StartFinishLayout.Shared && r.Role is PointKind.Start or PointKind.Finish)
        {
            return "Ortak Start / Finish halısı: mevcut ölçüm değiştirilemez (tek noktanın düzeltilmesi start ve finişi birlikte etkiler).";
        }
        return null;
    }

    /// <summary>Kayıtlı satır kaynağı → tablo kaynağı.</summary>
    public static DegreeSource CurrentSourceOf(ManualSheetRow r) => r.Source switch
    {
        PassSource.Real => DegreeSource.Chip,
        PassSource.Manual => DegreeSource.SavedManual,
        PassSource.Corrected => r.Manual?.InputMode == (int)ManualInputMode.Recalculated ? DegreeSource.SavedRecalculated : DegreeSource.Corrected,
        PassSource.Estimated => DegreeSource.SavedEstimate,
        _ => DegreeSource.Missing,
    };

    /// <summary>Satırın sonuçta (motorda) zamanı var mı: değişikliği düzeltme kaydıdır; yoksa yeni giriş / tahmin.</summary>
    public static bool HasResultTime(ManualSheetRow r) => r.Source is PassSource.Real or PassSource.Manual or PassSource.Corrected;

    /// <param name="start">Girilen START (parkurda Start yoksa yalnızca hesap dayanağı, 0 m; kaydedilmez).</param>
    /// <param name="finish">Girilen FINISH.</param>
    /// <param name="edits">Operatörün elle değiştirdiği satırlar (satır no → zaman; START / FINISH satırı da olabilir).</param>
    public static DegreePlan Plan(ManualSheet sheet, DateTime? start, DateTime? finish, IReadOnlyDictionary<int, DateTime>? edits = null,
        TimeSpan? startWindow = null)
    {
        var rows = sheet.Rows;
        int n = rows.Count;
        int startRow = rows.FirstOrDefault(r => r.Role == PointKind.Start)?.Index ?? -1;
        int finishRow = rows.LastOrDefault(r => r.Role == PointKind.Finish)?.Index ?? -1;
        var official = sheet.OfficialStart;
        var issues = new List<ManualPassIssue>();
        var cur = new DateTime?[n];
        var curSource = new DegreeSource[n];
        var locked = new string?[n];
        var notes = new string[n];
        for (int i = 0; i < n; i++)
        {
            cur[i] = rows[i].Time;
            curSource[i] = CurrentSourceOf(rows[i]);
            locked[i] = LockReason(sheet, rows[i]);
            notes[i] = locked[i] ?? "";
        }

        // Operatörün değerleri. Mevcut zamanla aynı tam saniyeye düşen değer "değişmedi" sayılır (gerçek okumanın milisaniyesi korunur).
        var pins = new Dictionary<int, DateTime>();
        foreach (var (k, v) in edits ?? new Dictionary<int, DateTime>()) pins[k] = v;
        if (startRow >= 0 && start is DateTime s0) pins[startRow] = s0;
        if (finishRow >= 0 && finish is DateTime f0) pins[finishRow] = f0;
        foreach (int k in pins.Keys.ToList())
        {
            if (k < 0 || k >= n)
            {
                pins.Remove(k);
                continue;
            }
            if (locked[k] is not null)
            {
                if (cur[k] != pins[k] && !SameWholeSecond(official, cur[k], pins[k]))
                {
                    issues.Add(new ManualPassIssue(k, IssueLevel.Error, "locked", $"{rows[k].Point.Name}: {locked[k]}"));
                }
                pins.Remove(k);
                continue;
            }
            if (cur[k] is DateTime c && (c == pins[k] || SameWholeSecond(official, c, pins[k]))) pins.Remove(k);
        }

        // Referanslar (satır no sırasıyla): START, FINISH, elle değiştirilen ve kilitli satırlar. Eski START yoksa oran hesabında resmi start.
        var refs = new SortedDictionary<int, (DateTime Old, DateTime New)>();
        DateTime? virtualStart = startRow < 0 ? start ?? official : null;
        if (startRow < 0 && official is DateTime og && virtualStart is DateTime vs0) refs[-1] = (og, vs0);
        for (int i = 0; i < n; i++)
        {
            bool isEnd = i == startRow || i == finishRow;
            if (!isEnd && !pins.ContainsKey(i) && locked[i] is null) continue;
            DateTime? old = cur[i] ?? (i == startRow ? official : null);
            DateTime? nw = pins.TryGetValue(i, out var p) ? p : old;
            // Eski değeri olmayan referans (ör. ilk kez girilen FINISH) oran dayanağı olamaz: DateTime.MinValue işareti.
            if (nw is DateTime nv) refs[i] = (old ?? DateTime.MinValue, nv);
        }

        var times = new DateTime?[n];
        var sources = new DegreeSource[n];
        var prev = Enumerable.Repeat(int.MinValue, n).ToArray();
        var next = Enumerable.Repeat(int.MinValue, n).ToArray();
        var keys = refs.Keys.ToList();
        for (int i = 0; i < n; i++)
        {
            if (pins.TryGetValue(i, out var pin))
            {
                (times[i], sources[i]) = (pin, DegreeSource.Manual);
                continue;
            }
            if (locked[i] is not null || cur[i] is not DateTime c)
            {
                (times[i], sources[i]) = (cur[i], curSource[i]);
                continue;
            }
            // Zamanı olan, referans olmayan satır: iki yanındaki referansın eski → yeni dağılımına göre (oran korunur).
            int a = keys.LastOrDefault(k => k < i, int.MinValue), b = keys.FirstOrDefault(k => k > i, int.MinValue);
            DateTime nt = c;
            if (a != int.MinValue && b != int.MinValue && (i != startRow && i != finishRow))
            {
                var (oa, na) = refs[a];
                var (ob, nb) = refs[b];
                if (oa != DateTime.MinValue && ob != DateTime.MinValue && ob > oa && (na != oa || nb != ob))
                {
                    double ratio = (double)(c.Ticks - oa.Ticks) / (ob.Ticks - oa.Ticks);
                    nt = new DateTime(na.Ticks + (long)Math.Round((nb.Ticks - na.Ticks) * ratio), c.Kind);
                    prev[i] = a;
                    next[i] = b;
                }
            }
            times[i] = nt;
            sources[i] = nt != c ? DegreeSource.Estimated : curSource[i];
        }

        // Zamanı olmayan satırlar: en yakın zamanlı satırlar arasında metreyle orantılı (Revizyon 74 kuralı).
        var anchors = new List<(int Index, double Metres, DateTime Time)>();
        if (startRow < 0 && start is DateTime vs) anchors.Add((-1, 0, vs));
        for (int i = 0; i < n; i++)
        {
            if (times[i] is DateTime t) anchors.Add((i, MetresOf(rows[i]), t));
        }
        for (int i = 0; i < n; i++)
        {
            if (times[i] is not null || locked[i] is not null) continue;
            sources[i] = DegreeSource.Missing;
            double m = MetresOf(rows[i]);
            var before = anchors.LastOrDefault(x => x.Index < i, (Index: int.MinValue, Metres: 0d, Time: default(DateTime)));
            var after = anchors.FirstOrDefault(x => x.Index > i, (Index: int.MinValue, Metres: 0d, Time: default(DateTime)));
            if (before.Index == int.MinValue || after.Index == int.MinValue)
            {
                notes[i] = before.Index == int.MinValue ? "Önce START (ya da önceki geçiş) gerekli." : "Sonra FINISH (ya da sonraki geçiş) gerekli.";
                continue;
            }
            if (rows[i].Role != PointKind.Start && m <= 0)
            {
                notes[i] = "Noktanın metresi tanımlı değil; orantılı hesap yapılmadı (Mesafe Düzenle).";
                continue;
            }
            if (after.Metres <= before.Metres || m < before.Metres || m > after.Metres)
            {
                notes[i] = "Dayanak noktalar arasında metre artmıyor; hesap yapılmadı.";
                continue;
            }
            double ratio = (m - before.Metres) / (after.Metres - before.Metres);
            long ticks = before.Time.Ticks + (long)Math.Round((after.Time.Ticks - before.Time.Ticks) * ratio);
            times[i] = new DateTime(ticks, before.Time.Kind);
            sources[i] = DegreeSource.Estimated;
            prev[i] = before.Index;
            next[i] = after.Index;
        }

        // Kronolojik sıra: zamanı olan bütün satırlar (sanal START dahil) parkur sırasında artmalı.
        DateTime? last = startRow < 0 ? start : null;
        for (int i = 0; i < n; i++)
        {
            if (times[i] is not DateTime t) continue;
            if (last is DateTime l && t <= l)
            {
                issues.Add(new ManualPassIssue(i, IssueLevel.Error, "order",
                    $"{rows[i].Point.Name}: {Text(t)} önceki geçişten ({Text(l)}) sonra olmalı (kronolojik sıra)."));
            }
            last = t;
        }

        // Operatörün girdiği değerler mevcut kurallarla doğrulanır (resmi start, start penceresi, En Kısa Geçerli Derece, olağan dışı etap). Sıra
        // denetiminin dayanağı: sonuçta zamanı olacak satırların YENİ değerleri (tahminler hariç).
        var slots = rows.Select((r, i) => new ValidationSlot(r.Point.Id, r.Point.Name, r.Role, r.Metres,
            HasResultTime(r) || sources[i] == DegreeSource.Manual ? times[i] : null, r.Source)).ToList();
        var entries = Enumerable.Range(0, n).Where(i => sources[i] == DegreeSource.Manual && times[i] != cur[i])
            .Select(i => new ManualPassEntry(i, times[i]!.Value)).ToList();
        foreach (var e in entries) slots[e.SlotIndex] = slots[e.SlotIndex] with { Time = null };
        foreach (var issue in ManualPassValidator.Validate(slots, entries, official, sheet.Race.MinLapSeconds, startWindow))
        {
            if (issue.Code is "before-prev" or "after-next" && issues.Any(x => x.SlotIndex == issue.SlotIndex && x.Code == "order")) continue;
            issues.Add(issue);
        }

        DateTime? planStart = startRow >= 0 ? times[startRow] : start;
        DateTime? planFinish = finishRow >= 0 ? times[finishRow] : finish;
        DateTime? reference = official ?? planStart;
        var result = new List<DegreeRow>(n);
        for (int i = 0; i < n; i++)
        {
            var r = rows[i];
            result.Add(new DegreeRow(i, r.Point.Id, r.Point.Name, r.Role, MetresOf(r), times[i], sources[i],
                times[i] is DateTime t && reference is DateTime rf ? t - rf : null, prev[i], next[i], notes[i], cur[i], curSource[i], locked[i] is not null));
        }
        TimeSpan? total = planStart is DateTime ps && planFinish is DateTime pf ? pf - ps : null;
        return new DegreePlan(result, planStart, planFinish, total, issues);
    }

    /// <summary>İki zaman resmi starta göre aynı tam saniye derecesinde mi (kutulardaki tam saniye değer mevcut gerçek zamanla aynı).</summary>
    private static bool SameWholeSecond(DateTime? official, DateTime? a, DateTime b) =>
        official is DateTime g && a is DateTime x && RaceDegree.WholeSeconds(x - g) == RaceDegree.WholeSeconds(b - g);

    private static double MetresOf(ManualSheetRow r) => r.Role == PointKind.Start ? 0 : r.Metres;
}
