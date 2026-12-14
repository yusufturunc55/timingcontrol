using System.Globalization;
using System.Text;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;

namespace Timing.App.Assistant;

public enum AuditLevel
{
    Info,
    Warning,
    Problem,
}

/// <summary>Denetim bulgusu: ne görüldü, kaç kayıt, olası nedenler (doğrulanmamış), örnekler.</summary>
public sealed record AuditFinding(AuditLevel Level, string Topic, string Text, int Count, IReadOnlyList<string> Causes, IReadOnlyList<string> Examples);

public sealed record AuditReport(string RaceName, DateTime At, IReadOnlyList<AuditFinding> Findings)
{
    public string ToText()
    {
        var sb = new StringBuilder();
        int problems = Findings.Count(f => f.Level == AuditLevel.Problem);
        int warnings = Findings.Count(f => f.Level == AuditLevel.Warning);
        sb.AppendLine($"Yarış denetimi — {RaceName} ({At:HH:mm:ss}): {problems} sorun, {warnings} uyarı. Sonuçlar değiştirilmedi.");
        if (Findings.Count == 0) sb.AppendLine("• Denetlenen başlıklarda bulgu yok.");
        foreach (var f in Findings.OrderByDescending(f => f.Level))
        {
            string tag = f.Level switch { AuditLevel.Problem => "SORUN", AuditLevel.Warning => "UYARI", _ => "BİLGİ" };
            sb.AppendLine($"[{tag}] {f.Topic}: {f.Text}");
            foreach (var e in f.Examples.Take(5)) sb.AppendLine("    – " + e);
            if (f.Examples.Count > 5) sb.AppendLine($"    … ve {f.Examples.Count - 5:N0} kayıt daha");
            if (f.Causes.Count > 0) sb.AppendLine("    Olası nedenler (doğrulanmadı): " + string.Join("; ", f.Causes));
        }
        return sb.ToString().TrimEnd();
    }
}

/// <summary>
/// Revizyon 26: yarış verisinin akıllı denetimi — YALNIZCA okur. Bulgular olası nedenleriyle raporlanır; elektrik kesintisi gibi
/// sahadan doğrulanamayan bir neden kesin olarak söylenmez, hiçbir sonuç / süre / ham okuma değiştirilmez.
/// </summary>
public static class RaceAudit
{
    private static readonly string[] OutageCauses =
        ["reader bağlı değil ya da kapalı", "anten / kablo / halı sorunu", "ağ bağlantısı kesildi", "saha bilgisayarındaki dosya henüz aktarılmadı",
         "reader yanlış noktaya atanmış"];

    private static string T(DateTime t) => t.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    public static AuditReport Run(EventRuntime rt)
    {
        var e = rt.Engine;
        var list = new List<AuditFinding>();
        var athletes = e.Athletes;
        var races = e.Races;
        var layouts = races.ToDictionary(r => r.Id, r => e.GetCourseLayout(r.Id));
        // Revizyon 32: noktanın bu parkurdaki rolü (başka mesafenin Finish noktası burada TP olabilir).
        var roles = races.ToDictionary(r => r.Id, r => e.GetCourseSlots(r.Id).Select(s => s.Role).ToList());
        var results = athletes.ToDictionary(a => a.Id, a => e.GetResult(a.Id));

        // 1) Nokta bazında: hiç veri gelmeyen ve geride kalan (sonraki noktada görülen sporcuların önemli kısmı bu noktada yok) noktalar.
        var seen = new Dictionary<int, int>();
        var missedAt = new Dictionary<int, int>();
        var expected = new Dictionary<int, int>();
        var lastAt = new Dictionary<int, DateTime>();
        foreach (var a in athletes)
        {
            if (!layouts.TryGetValue(a.RaceId, out var layout) || results[a.Id]?.CourseTimes is not { } t) continue;
            for (int i = 0; i < layout.Count && i < t.Length; i++)
            {
                int pid = layout[i].Id;
                bool later = t.Skip(i + 1).Any(x => x is not null);
                if (t[i] is { } at)
                {
                    seen[pid] = seen.GetValueOrDefault(pid) + 1;
                    if (!lastAt.TryGetValue(pid, out var l) || at > l) lastAt[pid] = at;
                }
                if (later && roles[a.RaceId][i] != PointKind.Start) // Revizyon 50: rol (ortak halıda Start yuvası Finish noktasıdır)
                {
                    expected[pid] = expected.GetValueOrDefault(pid) + 1;
                    if (t[i] is null) missedAt[pid] = missedAt.GetValueOrDefault(pid) + 1;
                }
            }
        }
        var coursePoints = layouts.Values.SelectMany(l => l).GroupBy(p => p.Id).Select(g => g.First()).ToList();
        int anyPassers = seen.Values.DefaultIfEmpty(0).Max();
        foreach (var p in coursePoints)
        {
            int s = seen.GetValueOrDefault(p.Id);
            int exp = expected.GetValueOrDefault(p.Id);
            int miss = missedAt.GetValueOrDefault(p.Id);
            if (s == 0 && anyPassers > 0 && (p.Kind != PointKind.Start || exp > 0))
            {
                list.Add(new AuditFinding(AuditLevel.Problem, "Veri gelmeyen nokta", $"{p.Name}: hiçbir sporcu için geçerli geçiş yok.", 0, OutageCauses, []));
            }
            else if (exp >= 10 && miss * 5 >= exp)
            {
                list.Add(new AuditFinding(AuditLevel.Warning, "Eksik geçiş yoğunluğu",
                    $"{p.Name}: sonraki noktadan geçen {exp:N0} sporcunun {miss:N0} tanesi (%{100.0 * miss / exp:0}) bu noktada okunmadı" +
                    (lastAt.TryGetValue(p.Id, out var la) ? $"; son geçiş {T(la)}." : "."),
                    miss, [.. OutageCauses, "sporcular halının dışından geçti"], []));
            }
        }

        // 2) Reader / bilgisayar bağlantıları (yalnızca gerçek yarışta canlı reader'lar; dosya kaynakları bağlantısızdır).
        if (rt.DataClass == DataClass.Real)
        {
            var off = rt.Readers.Where(r => r.Config.Enabled && EventRuntime.SourceKindOf(r.Config) == ReaderSourceKind.LiveReader
                                            && r.State != ConnectionState.Connected).ToList();
            if (off.Count > 0)
            {
                list.Add(new AuditFinding(AuditLevel.Warning, "Bağlı olmayan reader", $"{off.Count} etkin reader şu an bağlı değil.", off.Count,
                    ["reader kapalı", "IP / port hatalı", "ağ / switch sorunu", "bağlantı henüz başlatılmadı"],
                    [.. off.Select(r => $"{EventRuntime.DisplayName(r.Config)} ({r.Config.Host}:{r.Config.Port}) — {r.State}" +
                                       (r.LastTagReaderTime is { } lt ? $", son chip {T(lt)}" : ""))]));
            }
        }

        // 3) Saat senkronizasyonu.
        var clocks = rt.GetClockStatuses();
        var drift = clocks.Where(c => c.State == ClockState.Drift).ToList();
        if (drift.Count > 0)
        {
            list.Add(new AuditFinding(AuditLevel.Problem, "Saat farkı", $"{drift.Count} reader'ın saati bilgisayar saatinden tolerans dışında farklı.", drift.Count,
                ["reader saati ayarlanmamış", "GPS / NTP senkronu yok"], [.. drift.Select(c => $"{c.ReaderName}: {c.Offset?.TotalSeconds:0.#} sn")]));
        }
        int unverified = clocks.Count(c => c.State == ClockState.Unverified);
        if (unverified > 0)
        {
            list.Add(new AuditFinding(AuditLevel.Info, "Doğrulanmamış saat", $"{unverified} reader'ın saati doğrulanmadı (ölçüm yok). Saatler düzeltilmez.", unverified, [], []));
        }

        // 4) Finişerlerde eksik Start / TP, sıra hatası, şüpheli etap.
        var noStart = new List<string>();
        var noTp = new List<string>();
        var order = new List<string>();
        var speed = new List<string>();
        var suspicious = new List<string>();
        var early = new List<string>();   // Revizyon 42: En Kısa Geçerli Derece dolmadan gelen (finiş sayılmayan) finish okuması
        foreach (var a in athletes)
        {
            var r = results[a.Id];
            if (r is null || !layouts.TryGetValue(a.RaceId, out var layout)) continue;
            var t = r.CourseTimes;
            if (r.FinishTime is not null && t is not null)
            {
                if (layout.Count > 0 && layout[0].Kind == PointKind.Start && t.Length > 0 && t[0] is null) noStart.Add($"{a.Bib} {a.DisplayName}");
                var role = roles[a.RaceId];
                var missed = layout.Select((p, i) => (p, i)).Where(x => x.i < role.Count && role[x.i] == PointKind.Checkpoint && x.i < t.Length && t[x.i] is null).Select(x => x.p.Name).ToList();
                if (missed.Count > 0) noTp.Add($"{a.Bib} {a.DisplayName}: {string.Join(", ", missed)}");
            }
            if (r.LapSuspicious || r.FirstLapSuspicious || (r.SplitSuspicious?.Any(s => s) ?? false)) suspicious.Add($"{a.Bib} {a.DisplayName}");
            if (r.EarlyFinishReads > 0) early.Add($"{a.Bib} {a.DisplayName}: {r.EarlyFinishReads} geçiş");
        }
        if (noStart.Count > 0)
        {
            list.Add(new AuditFinding(AuditLevel.Warning, "Start okuması olmayan finişer", $"{noStart.Count:N0} sporcu start halısında okunmadan Finish yaptı (Mat Time boş).",
                noStart.Count, ["start halısı geç açıldı ya da kapalıydı", "sporcu halının yanından geçti", "chip takılı değildi / zayıf okuma"], noStart));
        }
        if (noTp.Count > 0)
        {
            list.Add(new AuditFinding(AuditLevel.Warning, "Eksik kontrol noktası", $"{noTp.Count:N0} finişer parkurundaki en az bir TP'de okunmadı.", noTp.Count,
                ["nokta veri göndermedi (bkz. nokta bulguları)", "sporcu parkuru kısalttı (doğrulanmadan söylenemez)", "zayıf okuma"], noTp));
        }
        // Revizyon 90: derece / geçiş doğrulaması ORTAK kuraldan (YBT Kontrol ve Parkur Takibi ile aynı: Processing.DegreeReview).
        var review = Processing.DegreeReview.Run(rt);
        var byBib = athletes.ToDictionary(a => a.Id);
        string Who(int id) => byBib.TryGetValue(id, out var x) ? $"{x.Bib} {x.DisplayName}" : id.ToString(CultureInfo.InvariantCulture);
        var invalid = review.Items.Where(i => i.Invalid).Select(i => $"{Who(i.AthleteId)}: {i.Text}").ToList();
        foreach (var i in review.Items)
        {
            foreach (var x in i.Issues.Where(x => !x.Invalid))
                (x.Kind == CrossingIssueKind.OutOfOrder ? order : speed).Add($"{Who(i.AthleteId)}: {x.Text}");
        }
        var contradicted = review.ContradictedFinishes.Select(c => $"{Who(c.AthleteId)}: {c.Reads} okuma").ToList();
        if (invalid.Count > 0)
        {
            list.Add(new AuditFinding(AuditLevel.Problem, "Kesin geçersiz derece", $"{invalid.Count:N0} sporcuda negatif / sıfır derece ya da START FINISH'ten sonra.", invalid.Count,
                ["reader saatleri farklı", "start halısı okuması yanlış sporcuya / noktaya atanmış"], invalid));
        }
        if (order.Count > 0)
        {
            list.Add(new AuditFinding(AuditLevel.Problem, "Hatalı geçiş sırası", $"{order.Count:N0} geçişte sonraki noktanın zamanı öncekinden erken (inceleme gerekir; otomatik DQ yok).", order.Count,
                ["reader saatleri farklı", "nokta yanlış mesafe / sıraya atanmış", "reader yanlış noktaya atanmış"], order));
        }
        if (speed.Count > 0)
        {
            list.Add(new AuditFinding(AuditLevel.Warning, "Olanaksız etap hızı", $"{speed.Count:N0} geçişte etap hızı mesafenin kendi verisinden hesaplanan sınırın üzerinde (inceleme gerekir; otomatik DQ yok).", speed.Count,
                ["okuma yanlış sporcuya / noktaya atanmış", "sporcu parkuru kısalttı (doğrulanmadan söylenemez)", "reader saati farklı"], speed));
        }
        if (contradicted.Count > 0)
        {
            list.Add(new AuditFinding(AuditLevel.Warning, "Finiş sayılmayan finish okuması",
                $"{contradicted.Count:N0} sporcu Finish okumasından sonra parkurda en az {RaceEngine.ContinuationEvidence} ara noktayı sırasıyla geçti; bu okumalar finiş sayılmadı, silinmedi.", contradicted.Count,
                ["sporcu finish halısının üzerinden / yakınından geçti", "ortak noktada okuma", "reader yanlış noktaya atanmış"], contradicted));
        }
        if (early.Count > 0)
        {
            list.Add(new AuditFinding(AuditLevel.Warning, "En Kısa Geçerli Derece altında finish okuması",
                $"{early.Count:N0} sporcuda mesafenin En Kısa Geçerli Derecesi dolmadan Finish okuması var; bu okumalar finiş sayılmadı, silinmedi (⚠).", early.Count,
                ["sporcu finish halısının yakınından geçti / ısınma", "parkur kısaltıldı (doğrulanmadan söylenemez)", "En Kısa Geçerli Derece mesafeye uygun değil"], early));
        }
        if (suspicious.Count > 0)
        {
            list.Add(new AuditFinding(AuditLevel.Warning, "Olağan dışı etap süresi", $"{suspicious.Count:N0} sporcuda Min / Max Lap sınırı dışında etap (⚠).", suspicious.Count,
                ["eksik okuma nedeniyle iki etap birleşti", "Min / Max Lap ayarı mesafeye uygun değil", "saat farkı"], suspicious));
        }

        // 5) Chip'ler: okuması olmayan kayıtlı chip'ler (yarış başladıysa), bilinmeyen chip'ler, aynı chip'i taşıyan sporcular.
        int registered = athletes.Count(a => a.ChipId.Length > 0);
        int noRead = athletes.Count(a => a.ChipId.Length > 0 && (results[a.Id]?.ReadCount ?? 0) == 0);
        if (anyPassers > 0 && noRead > 0)
        {
            list.Add(new AuditFinding(AuditLevel.Info, "Okunmayan chip", $"{registered:N0} kayıtlı chip'ten {noRead:N0} tanesi hiç okunmadı.", noRead,
                ["sporcu yarışa katılmadı (DNS)", "chip bozuk / takılmadı", "Chip ID yanlış eşleştirilmiş"], []));
        }
        var unknown = e.GetUnknownTags();
        if (unknown.Count > 0)
        {
            var pts = e.Points.ToDictionary(p => p.Id, p => p.Name);
            list.Add(new AuditFinding(AuditLevel.Warning, "Bilinmeyen chip", $"Hiçbir sporcuya atanmamış {unknown.Count:N0} chip okundu.", unknown.Count,
                ["Tag List / başlangıç listesinde eksik eşleştirme", "yedek ya da başka yarışın chip'i", "test chip'i"],
                [.. unknown.OrderByDescending(u => u.Count).Select(u => $"{u.TagId}: {u.Count} okuma, son {T(u.Last)} ({pts.GetValueOrDefault(u.LastPointId, "?")})")]));
        }
        var dupChips = athletes.Where(a => a.ChipId.Length > 0).GroupBy(a => a.ChipId, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList();
        if (dupChips.Count > 0)
        {
            list.Add(new AuditFinding(AuditLevel.Problem, "Aynı chip birden fazla sporcuda", $"{dupChips.Count:N0} Chip ID birden fazla sporcuya atanmış.", dupChips.Count,
                ["başlangıç listesi / Tag List hatası"], [.. dupChips.Select(g => $"{g.Key}: {string.Join(", ", g.Select(a => a.Bib))}")]));
        }

        // 6) Mükerrer ham kayıtlar ve sporcunun parkurunda olmayan noktalardaki okumalar (yanlış mesafe eşleştirmesi şüphesi).
        var dup = CountDuplicates(rt, out var offCourse);
        if (dup.SameReader > 0 || dup.SamePoint > 0)
        {
            list.Add(new AuditFinding(AuditLevel.Info, "Mükerrer ham okuma",
                $"Aynı reader'da tekrarlanan {dup.SameReader:N0}, aynı noktanın farklı kaynaklarında tekrarlanan {dup.SamePoint:N0} okuma. Silinmez; motor bir kez sayar.",
                (int)Math.Min(int.MaxValue, dup.SameReader + dup.SamePoint), ["aynı dosya iki kez içe aktarıldı", "canlı kayıt + ReaderData kopyası"], []));
        }
        if (offCourse.Count > 0)
        {
            list.Add(new AuditFinding(AuditLevel.Warning, "Parkur dışı nokta okuması",
                $"{offCourse.Count:N0} sporcu, kendi mesafesinin parkurunda olmayan bir noktada okundu (sonuca katılmaz).", offCourse.Count,
                ["sporcu yanlış mesafeye atanmış", "nokta parkura eklenmemiş", "sporcu başka parkurdan geçti"], offCourse));
        }

        return new AuditReport(rt.Name, rt.Now, list);
    }

    public static (long SameReader, long SamePoint) CountDuplicates(EventRuntime rt) => CountDuplicates(rt, out _);

    /// <summary>Ham okumaları bir kez tarar (yalnızca okur): mükerrer okumalar ve sporcunun parkurunda olmayan noktalardaki okumalar.</summary>
    public static (long SameReader, long SamePoint) CountDuplicates(EventRuntime rt, out List<string> offCourse)
    {
        var e = rt.Engine;
        var readerPoint = rt.Readers.ToDictionary(r => r.Config.Id, r => r.Config.PointId);
        var byChip = new Dictionary<string, Athlete>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in e.Athletes.Where(a => a.ChipId.Length > 0)) byChip.TryAdd(a.ChipId, a);
        var courseOf = e.Races.ToDictionary(r => r.Id, r => e.GetCourseLayout(r.Id).Select(p => p.Id).ToHashSet());
        var points = e.Points.ToDictionary(p => p.Id, p => p.Name);
        var sameReader = new HashSet<(int, string, long)>();
        var samePoint = new HashSet<(int, string, long)>();
        long dr = 0, dp = 0;
        var off = new Dictionary<int, string>();
        rt.Db.StreamTagReads((reader, tag, time) =>
        {
            if (!sameReader.Add((reader, tag, time.Ticks)))
            {
                dr++;
                return;
            }
            int pid = readerPoint.GetValueOrDefault(reader);
            if (pid != 0 && !samePoint.Add((pid, tag, time.Ticks))) dp++;
            if (pid != 0 && byChip.TryGetValue(tag, out var a) && courseOf.TryGetValue(a.RaceId, out var course) && course.Count > 0
                && !course.Contains(pid) && !off.ContainsKey(a.Id))
            {
                off[a.Id] = $"{a.Bib} {a.DisplayName}: {points.GetValueOrDefault(pid, "?")} ({T(time)})";
            }
        });
        offCourse = [.. off.Values];
        return (dr, dp);
    }
}
