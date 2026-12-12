using System.Globalization;
using Timing.Racing;

namespace Timing.App.Manual;

/// <summary>Revizyon 74: Manuel Derece Ekle tablosundaki zamanın kaynağı.</summary>
public enum DegreeSource
{
    /// <summary>Gerçek reader okuması (ham chip). Değiştirilmez.</summary>
    Chip,
    /// <summary>Daha önce kaydedilmiş manuel geçiş (bu pencerede değiştirilmez; düzeltme Manuel Derece "Düzelt" ile).</summary>
    SavedManual,
    /// <summary>Yetkili düzeltmesi (değiştirilmez).</summary>
    Corrected,
    /// <summary>Bu pencerede operatörün girdiği zaman (START, FINISH ya da elle değiştirilen ara zaman) — kaydedilince "Manuel".</summary>
    Manual,
    /// <summary>Sistemin metre oranıyla hesapladığı ara zaman — kaydedilince "Tahmini"; resmi süre / parkur tamamlama kanıtı DEĞİLDİR.</summary>
    Estimated,
    /// <summary>Zaman yok (hesaplanamadı).</summary>
    Missing,
}

/// <summary>Planlanan satır. <paramref name="PrevAnchor"/> / <paramref name="NextAnchor"/>: tahminin dayandığı güvenilir geçişler (satır no; -1 = parkurda Start yokken girilen START).</summary>
public sealed record DegreeRow(int Index, int PointId, string Name, PointKind Role, double Metres, DateTime? Time, DegreeSource Source, TimeSpan? Elapsed,
    int PrevAnchor, int NextAnchor, string Note)
{
    public bool IsNew => Source is DegreeSource.Manual or DegreeSource.Estimated;

    public string SourceText => Source switch
    {
        DegreeSource.Chip => "Chip",
        DegreeSource.SavedManual => "Manuel (kayıtlı)",
        DegreeSource.Corrected => "Düzeltilmiş (yetkili)",
        DegreeSource.Manual => "Manuel",
        DegreeSource.Estimated => "Tahmini",
        _ => "Eksik",
    };
}

/// <summary>Planın sonucu: satırlar, START / FINISH, toplam süre ve doğrulama bulguları.</summary>
public sealed record DegreePlan(IReadOnlyList<DegreeRow> Rows, DateTime? Start, DateTime? Finish, TimeSpan? Total, IReadOnlyList<ManualPassIssue> Issues)
{
    public bool HasErrors => Issues.Any(i => i.Level == IssueLevel.Error);
    public bool HasWarnings => Issues.Any(i => i.Level == IssueLevel.Warning);
    public IEnumerable<DegreeRow> NewManual => Rows.Where(r => r.Source == DegreeSource.Manual);
    public IEnumerable<DegreeRow> NewEstimates => Rows.Where(r => r.Source == DegreeSource.Estimated);
}

/// <summary>
/// Revizyon 74: START ve FINISH (ve elle değiştirilen ara zamanlar) verildiğinde eksik ara noktaların geçiş zamanlarını, noktaların
/// GERÇEK metre değerleriyle orantılı olarak hesaplar. Yalnızca okur (deterministik); hiçbir şey kaydetmez.
/// <list type="bullet">
/// <item>Gerçek chip, kayıtlı manuel ve yetkili düzeltme satırları korunur ve tahminin dayanağıdır (en yakın önceki / sonraki güvenilir geçiş).</item>
/// <item>Metresi bilinmeyen (0) ara nokta tahmin edilmez (uydurulmaz); dayanaklar arasında metre artmıyorsa tahmin yapılmaz.</item>
/// <item>Kronolojik sıra ve mevcut manuel geçiş kuralları (<see cref="ManualPassValidator"/>: resmi start, start penceresi, En Kısa Geçerli Derece)
/// uygulanır. Tahminler sıra denetimine dayanak olmaz.</item>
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

    /// <param name="start">Girilen START (parkurda Start yoksa yalnızca hesap dayanağı, 0 m; kaydedilmez).</param>
    /// <param name="finish">Girilen FINISH.</param>
    /// <param name="edits">Operatörün elle değiştirdiği ara satırlar (satır no → zaman).</param>
    public static DegreePlan Plan(ManualSheet sheet, DateTime? start, DateTime? finish, IReadOnlyDictionary<int, DateTime>? edits = null,
        TimeSpan? startWindow = null)
    {
        edits ??= new Dictionary<int, DateTime>();
        var rows = sheet.Rows;
        int startRow = rows.FirstOrDefault(r => r.Role == PointKind.Start)?.Index ?? -1;
        int finishRow = rows.LastOrDefault(r => r.Role == PointKind.Finish)?.Index ?? -1;
        var issues = new List<ManualPassIssue>();
        var times = new DateTime?[rows.Count];
        var sources = new DegreeSource[rows.Count];
        var notes = new string[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            notes[i] = "";
            switch (r.Source)
            {
                case PassSource.Real:
                    (times[i], sources[i]) = (r.Time, DegreeSource.Chip);
                    continue;
                case PassSource.Manual:
                    (times[i], sources[i]) = (r.Time, DegreeSource.SavedManual);
                    continue;
                case PassSource.Corrected:
                    (times[i], sources[i]) = (r.Time, DegreeSource.Corrected);
                    continue;
            }
            DateTime? given = i == startRow ? start : i == finishRow ? finish : edits.TryGetValue(i, out var e) ? e : null;
            (times[i], sources[i]) = given is DateTime g ? ((DateTime?)g, DegreeSource.Manual) : ((DateTime?)null, DegreeSource.Missing);
        }
        if (start is not null && startRow >= 0 && sources[startRow] is DegreeSource.Chip or DegreeSource.SavedManual or DegreeSource.Corrected)
        {
            notes[startRow] = "START'ta mevcut geçiş korunur; girilen START kullanılmadı.";
        }
        if (finish is not null && finishRow >= 0 && sources[finishRow] is DegreeSource.Chip or DegreeSource.SavedManual or DegreeSource.Corrected)
        {
            notes[finishRow] = "FINISH'te mevcut geçiş korunur; girilen FINISH kullanılmadı.";
        }

        // Dayanaklar: zamanı olan (korunan ya da operatörün girdiği) satırlar; parkurda Start yoksa girilen START 0 m'de sanal dayanak.
        var anchors = new List<(int Index, double Metres, DateTime Time)>();
        if (startRow < 0 && start is DateTime vs) anchors.Add((-1, 0, vs));
        for (int i = 0; i < rows.Count; i++)
        {
            if (times[i] is DateTime t) anchors.Add((i, MetresOf(rows[i]), t));
        }
        var prev = new int[rows.Count];
        var next = new int[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            prev[i] = next[i] = int.MinValue;
            if (sources[i] != DegreeSource.Missing) continue;
            double m = MetresOf(rows[i]);
            var before = anchors.LastOrDefault(a => a.Item1 < i, (int.MinValue, 0d, default(DateTime)));
            var after = anchors.FirstOrDefault(a => a.Item1 > i, (int.MinValue, 0d, default(DateTime)));
            if (before.Item1 == int.MinValue || after.Item1 == int.MinValue)
            {
                notes[i] = before.Item1 == int.MinValue ? "Önce START (ya da önceki geçiş) gerekli." : "Sonra FINISH (ya da sonraki geçiş) gerekli.";
                continue;
            }
            if (rows[i].Role != PointKind.Start && m <= 0)
            {
                notes[i] = "Noktanın metresi tanımlı değil; orantılı hesap yapılmadı (Mesafe Düzenle).";
                continue;
            }
            if (after.Item2 <= before.Item2 || m < before.Item2 || m > after.Item2)
            {
                notes[i] = "Dayanak noktalar arasında metre artmıyor; hesap yapılmadı.";
                continue;
            }
            double ratio = (m - before.Item2) / (after.Item2 - before.Item2);
            long ticks = before.Item3.Ticks + (long)Math.Round((after.Item3.Ticks - before.Item3.Ticks) * ratio);
            times[i] = new DateTime(ticks, before.Item3.Kind);
            sources[i] = DegreeSource.Estimated;
            prev[i] = before.Item1;
            next[i] = after.Item1;
        }

        // Kronolojik sıra: zamanı olan bütün satırlar (sanal START dahil) parkur sırasında artmalı.
        DateTime? last = startRow < 0 ? start : null;
        for (int i = 0; i < rows.Count; i++)
        {
            if (times[i] is not DateTime t) continue;
            if (last is DateTime l && t <= l)
            {
                issues.Add(new ManualPassIssue(i, IssueLevel.Error, "order",
                    $"{rows[i].Point.Name}: {Text(t)} önceki geçişten ({Text(l)}) sonra olmalı (kronolojik sıra)."));
            }
            last = t;
        }

        // Operatörün girdiği yeni manuel geçişler mevcut kurallarla doğrulanır (resmi start, start penceresi, En Kısa Geçerli Derece, olağan dışı etap).
        var entries = Enumerable.Range(0, rows.Count).Where(i => sources[i] == DegreeSource.Manual).Select(i => new ManualPassEntry(i, times[i]!.Value)).ToList();
        foreach (var issue in ManualPassValidator.Validate(sheet.Slots, entries, sheet.OfficialStart, sheet.Race.MinLapSeconds, startWindow))
        {
            if (issue.Code == "order" && issues.Any(x => x.SlotIndex == issue.SlotIndex && x.Code == "order")) continue;
            issues.Add(issue);
        }

        DateTime? planStart = startRow >= 0 ? times[startRow] : start;
        DateTime? planFinish = finishRow >= 0 ? times[finishRow] : finish;
        DateTime? reference = planStart ?? sheet.OfficialStart;
        var result = new List<DegreeRow>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            result.Add(new DegreeRow(i, r.Point.Id, r.Point.Name, r.Role, MetresOf(r), times[i], sources[i],
                times[i] is DateTime t && reference is DateTime rf ? t - rf : null,
                prev[i] == int.MinValue ? int.MinValue : prev[i], next[i] == int.MinValue ? int.MinValue : next[i], notes[i]));
        }
        TimeSpan? total = planStart is DateTime ps && planFinish is DateTime pf ? pf - ps : null;
        return new DegreePlan(result, planStart, planFinish, total, issues);
    }

    private static double MetresOf(ManualSheetRow r) => r.Role == PointKind.Start ? 0 : r.Metres;
}
