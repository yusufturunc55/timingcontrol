using System.Globalization;
using System.Text;
using Timing.App.Manual;
using Timing.Racing;
using Timing.Storage;

namespace Timing.App.Assistant;

/// <summary>Önizlemesi hazırlanmış, kullanıcı onayı bekleyen değişiklik.</summary>
public sealed record AssistantPreview(Guid Id, AssistantIntent Intent, string Command, string Title, string Details,
    int Changes, int NotComputable, bool CanApply, ParsedCommand Parsed);

/// <summary>Asistan yanıtı: metin ve (değişiklik isteğinde) onay bekleyen önizleme.</summary>
public sealed record AssistantReply(string Text, AssistantPreview? Preview = null, bool Changed = false);

/// <summary>Tahmin hesabının satırı (önizleme ve test için).</summary>
public sealed record EstimateCandidate(Athlete Athlete, Race Race, TimingPoint Point, InterpolationResult Result, IReadOnlyList<CourseSlot> Slots);

/// <summary>
/// Revizyon 26: YBT Asistan — aktif yarışın verileri üzerinde yerel, kurallı komut motoru.
/// <list type="bullet">
/// <item>Sorgular doğrudan yanıtlanır (veri değişmez).</item>
/// <item>Değişiklik (tahmini geçiş, Excel dosyası) önce önizlenir; "Onayla ve Uygula" ile tek veritabanı işleminde uygulanır, geri alınabilir.</item>
/// <item>Tahmini geçiş ham okuma değildir: reader sayaçlarına, Gun / Mat Time'a ve parkur tamamlama kanıtına girmez; ayrı tabloda durur.</item>
/// <item>Sohbet ve işlem geçmişi yarışın YBT.db dosyasında saklanır. Veri dışarı gönderilmez; ağ kullanılmaz.</item>
/// </list>
/// </summary>
public sealed partial class YbtAssistant(EventRuntime rt)
{
    private readonly Lock _gate = new();
    private AssistantPreview? _pending;

    /// <summary>Tahminler değişti (uygulama, geri alma, gerçek veriyle değiştirme). Arayüz Geçiş Süreleri'ni yeniler.</summary>
    public event Action? EstimatesChanged;

    /// <summary>Revizyon 34: tahminler başka bir yoldan (Toplu Derece Hesaplama, geri alma) değişti.</summary>
    internal void NotifyEstimatesChanged() => EstimatesChanged?.Invoke();

    /// <summary>Gerçek veri bazı tahminlerin yerini aldı (bildirim metni).</summary>
    public event Action<string>? Notice;

    public static string UserName => Environment.UserName is { Length: > 0 } u ? u : "kullanıcı";

    public AssistantPreview? Pending
    {
        get { lock (_gate) return _pending; }
    }

    public IReadOnlyList<AssistantMessage> History(int max = 500) => rt.Db.GetAssistantMessages(max);

    /// <summary>Kullanıcı mesajını işler; mesaj ve yanıt geçmişe yazılır.</summary>
    public AssistantReply Ask(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return new AssistantReply("Bir komut yazın. Örnekler için \"yardım\" yazabilirsiniz.");
        rt.Db.AddAssistantMessage(0, text);
        AssistantReply reply;
        try
        {
            reply = Handle(text);
        }
        catch (Exception ex)
        {
            rt.LogError("Asistan komutu işlenemedi: " + text, ex);
            reply = new AssistantReply("Komut işlenirken hata oluştu; hiçbir veri değiştirilmedi. Ayrıntı günlüğe yazıldı: " + ex.Message);
        }
        rt.Db.AddAssistantMessage(1, reply.Text + (reply.Preview is { } p ? "\n\n" + p.Details : ""));
        return reply;
    }

    private AssistantReply Handle(string text)
    {
        var parsed = AssistantParser.Parse(text, rt.Engine.Points, rt.Engine.Races);
        return parsed.Intent switch
        {
            AssistantIntent.Help => new AssistantReply(HelpText),
            AssistantIntent.Undo => UndoLast(),
            AssistantIntent.EstimateMissing => PreviewEstimates(parsed),
            AssistantIntent.ExportExcel => PreviewExport(parsed),
            AssistantIntent.PointNoData => new AssistantReply(PointNoData(parsed)),
            AssistantIntent.ReaderCheck => new AssistantReply(ReaderCheck()),
            AssistantIntent.MissingAtPoint => new AssistantReply(MissingAtPoint(parsed)),
            AssistantIntent.AthletePasses => new AssistantReply(AthletePasses(parsed.Bib!)),
            AssistantIntent.FinishWithoutStart => new AssistantReply(FinishWithoutStart(parsed.Race)),
            AssistantIntent.MissingCheckpoints => new AssistantReply(MissingCheckpoints(parsed.Race)),
            AssistantIntent.RecentFinishes => new AssistantReply(RecentFinishes(parsed.Minutes ?? 5, parsed.Race)),
            AssistantIntent.Duplicates => new AssistantReply(Duplicates()),
            AssistantIntent.Audit => new AssistantReply(RaceAudit.Run(rt).ToText()),
            AssistantIntent.WhyNoResults => new AssistantReply(WhyNoResults()),
            AssistantIntent.IntegrityCheck => new AssistantReply(IntegrityText(details: false)),
            AssistantIntent.ShowErrors => new AssistantReply(IntegrityText(details: true)),
            AssistantIntent.UnprocessedReads => new AssistantReply(UnprocessedReads()),
            AssistantIntent.ChipCheck => new AssistantReply(ChipCheck()),
            AssistantIntent.CompareLegacy => new AssistantReply(CompareLegacy()),
            AssistantIntent.SafeRepair => PreviewRepair(parsed),
            _ => new AssistantReply("Bu isteği anlayamadım; hiçbir işlem yapılmadı. Asistan serbest sohbet yapmaz, yalnızca tanımlı komutları " +
                                    "çalıştırır.\n\n" + HelpText),
        };
    }

    public const string HelpText = """
        Yapabildiklerim (aktif yarışın verileriyle; serbest yazım kabul edilir):
        • "CP2 neden veri göndermiyor?" — noktanın reader'ları, son okuma, olası nedenler
        • "CP2 noktasındaki eksik geçişleri bul." — sonraki noktadan geçip bu noktada okunmayanlar
        • "CP2 eksik geçişlerini tahmin et" (isteğe bağlı "09:30-10:15" kesinti aralığı) — önizleme, onayla uygulanır
        • "125 numaralı sporcunun bütün geçişlerini göster."
        • "Start yapmadan Finish yapan sporcuları listele."
        • "10K yarışındaki eksik kontrol noktalarını bul."
        • "Son 5 dakikada kaç sporcu Finish yaptı?"
        • "Reader bağlantılarını kontrol et."
        • "Mükerrer chip kayıtlarını bul."
        • "Yarış sonuçlarını Excel olarak dışa aktar." — önizleme, onayla yazılır
        • "Yarıştaki bütün uyarıları kontrol et."
        • "Son yaptığın işlemi geri al."
        Veri işleme ve denetim (Revizyon 29):
        • "Bu yarışın dereceleri neden gelmedi?"
        • "Bütün yarış verilerini kontrol et." / "Yarıştaki bütün veri hatalarını göster."
        • "İşlenmeyen reader kayıtlarını bul." / "Chip eşleştirmelerini kontrol et."
        • "Eksik dereceleri yeniden hesapla." / "ReaderData dosyalarını tekrar değerlendir." /
          "Güvenli şekilde düzeltilebilen hataları düzelt." — önizleme, onayla uygulanır (önce yedek alınır)
        • "Eski program sonuçlarıyla YBT sonuçlarını karşılaştır."
        """;

    // ===================================================================== yardımcılar

    private static string T(DateTime t) => t.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    private static string D(TimeSpan t) => string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}");

    private static string List(IEnumerable<string> lines, int max = 40)
    {
        var all = lines.ToList();
        var sb = new StringBuilder();
        foreach (var l in all.Take(max)) sb.Append("• ").AppendLine(l);
        if (all.Count > max) sb.AppendLine($"… ve {all.Count - max:N0} satır daha.");
        return sb.ToString().TrimEnd();
    }

    private Dictionary<int, double> MetresOf(int raceId) =>
        rt.GetCourse(raceId).Points.GroupBy(e => e.Point.Id).ToDictionary(g => g.Key, g => g.First().DistanceM);

    /// <summary>Sporcunun kendi parkuru: nokta, parkur metresi, gerçek geçiş zamanı (motordan; tahminler dahil DEĞİL).</summary>
    public IReadOnlyList<CourseSlot> SlotsOf(Athlete a, IReadOnlyList<CourseLayoutSlot>? layout = null, Dictionary<int, double>? metres = null)
    {
        // Revizyon 93: yuvanın parkurdaki ROLÜ ve rol metresi (ortak Start / Finish'te Start yuvası Finish noktasıdır, 0 m).
        layout ??= rt.Engine.GetCourseSlots(a.RaceId);
        metres ??= MetresOf(a.RaceId);
        var times = rt.Engine.GetResult(a.Id)?.CourseTimes;
        var slots = new CourseSlot[layout.Count];
        for (int i = 0; i < layout.Count; i++)
        {
            var p = layout[i].Point;
            slots[i] = new CourseSlot(p.Id, p.Name, layout[i].Role, EventRuntime.SlotMetres(layout[i], metres),
                times is not null && i < times.Length ? times[i] : null);
        }
        return slots;
    }

    private string RaceName(int raceId) => rt.Engine.Races.FirstOrDefault(r => r.Id == raceId)?.Name ?? "(mesafesiz)";

    private IEnumerable<Race> RacesWithPoint(TimingPoint p) =>
        rt.Engine.Races.Where(r => rt.Engine.GetCourseLayout(r.Id).Any(x => x.Id == p.Id));

    // ===================================================================== sorgular

    private string PointNoData(ParsedCommand cmd)
    {
        var sb = new StringBuilder();
        var groups = rt.GetReaderGroups();
        foreach (var p in cmd.Points)
        {
            var races = RacesWithPoint(p).Select(r => r.Name).ToList();
            sb.AppendLine($"{p.Name} ({(races.Count > 0 ? string.Join(", ", races) : "hiçbir mesafenin parkurunda değil")}):");
            var mine = groups.Where(g => g.Point?.Id == p.Id).ToList();
            if (mine.Count == 0)
            {
                sb.AppendLine("• Bu noktaya atanmış reader ya da veri kaynağı yok. Olası neden: reader Reader Yönetimi'nde bu noktaya atanmamış.");
                continue;
            }
            foreach (var g in mine)
            {
                var s = rt.GetGroupStats(g);
                string state = g.FileOnly ? "dosya kaynağı (bağlantı yok)"
                    : string.Join(", ", g.Physical.Select(m => $"{EventRuntime.DisplayName(m.Config)}: {m.State}"));
                sb.AppendLine($"• {g.Name}: {state}; mükerrersiz okuma {s.DistinctReads:N0}; son chip geçişi {(s.LastReaderTime is { } t ? T(t) : "yok")}.");
            }
            int missing = MissingAt(p, null).Count;
            if (missing > 0) sb.AppendLine($"• Sonraki noktalardan geçip burada okunmayan sporcu: {missing:N0}.");
            sb.AppendLine("Olası nedenler (doğrulanmadı): reader bağlı değil ya da kapalı, anten / kablo, ağ bağlantısı, reader başka noktaya atanmış, " +
                          "saha bilgisayarındaki dosya henüz ReaderData klasörüne aktarılmamış. Elektrik kesintisi ancak sahadan doğrulanırsa söylenebilir.");
        }
        return sb.ToString().TrimEnd();
    }

    private string ReaderCheck()
    {
        var groups = rt.GetReaderGroups();
        if (groups.Count == 0) return "Bu yarışta tanımlı reader ya da veri kaynağı yok.";
        bool sim = rt.DataClass == Timing.Protocol.DataClass.Sim;
        var lines = groups.Select(g =>
        {
            var s = rt.GetGroupStats(g);
            string state = g.FileOnly ? "dosya kaynağı — bağlantı yok (Online gösterilmez)"
                : string.Join(", ", g.Physical.Select(m => $"{EventRuntime.DisplayName(m.Config)} {(sim ? "(sanal) " : "")}{m.State}"));
            return $"{g.Name} [{g.Point?.Name ?? "nokta yok"}]: {state}; okuma {s.DistinctReads:N0}; son {(s.LastReaderTime is { } t ? T(t) : "—")}";
        });
        var clocks = rt.GetClockStatuses().Where(c => c.State == ClockState.Drift).ToList();
        string clock = clocks.Count == 0 ? "" : "\nSaat farkı uyarısı: " + string.Join(", ", clocks.Select(c => $"{c.ReaderName} ({c.Offset?.TotalSeconds:0.#} sn)"));
        return "Reader / veri kaynağı durumu (yalnızca doğrulanmış bağlantı Online sayılır):\n" + List(lines, 60) + clock;
    }

    /// <summary>Noktada gerçek geçişi olmayan, ama parkurunda sonraki bir noktada gerçek geçişi olan sporcular.</summary>
    public List<(Athlete A, Race R)> MissingAt(TimingPoint p, Race? only)
    {
        var list = new List<(Athlete, Race)>();
        foreach (var race in RacesWithPoint(p).Where(r => only is null || r.Id == only.Id))
        {
            var layout = rt.Engine.GetCourseLayout(race.Id);
            int idx = layout.ToList().FindIndex(x => x.Id == p.Id);
            foreach (var a in rt.Engine.Athletes.Where(a => a.RaceId == race.Id))
            {
                var times = rt.Engine.GetResult(a.Id)?.CourseTimes;
                if (times is null || idx >= times.Length || times[idx] is not null) continue;
                if (times.Skip(idx + 1).Any(t => t is not null)) list.Add((a, race));
            }
        }
        return list;
    }

    private string MissingAtPoint(ParsedCommand cmd)
    {
        var sb = new StringBuilder();
        foreach (var p in cmd.Points)
        {
            var miss = MissingAt(p, cmd.Race);
            sb.AppendLine($"{p.Name}: sonraki noktalardan geçip bu noktada okunmayan {miss.Count:N0} sporcu.");
            if (miss.Count > 0) sb.AppendLine(List(miss.OrderBy(m => m.A.Bib, StringComparer.Ordinal).Select(m => $"{m.A.Bib} {m.A.DisplayName} ({m.R.Name})")));
        }
        if (cmd.Points.Count == 0) sb.Append("Hangi noktayı kastettiğinizi bulamadım. Nokta adını yarıştaki gibi yazın (ör. CP2).");
        else sb.Append("\nTahmin için: \"" + cmd.Points[0].Name + " eksik geçişlerini tahmin et\".");
        return sb.ToString().TrimEnd();
    }

    private string AthletePasses(string bib)
    {
        var a = rt.Engine.Athletes.FirstOrDefault(x => x.Bib == bib);
        if (a is null) return $"{bib} numaralı sporcu bu yarışta yok.";
        var r = rt.Engine.GetResult(a.Id)!;
        var sb = new StringBuilder($"{a.Bib} {a.DisplayName} — {RaceName(a.RaceId)}, durum {r.Status}");
        if (r.GunTime is { } g) sb.Append($", Gun {D(g)}");
        if (r.MatTime is { } m) sb.Append($", Mat {D(m)}");
        sb.AppendLine(".");
        var est = rt.Db.GetEstimates(activeOnly: true).Where(e => e.AthleteId == a.Id).ToDictionary(e => e.PointId);
        var slots = SlotsOf(a);
        var passes = r.CoursePasses;
        for (int i = 0; i < slots.Count; i++)
        {
            var s = slots[i];
            bool man = r.CourseManual is { } cm && i < cm.Length && cm[i];
            string val = s.Real is { } t ? $"{T(t)} ({(man ? "manuel" : "gerçek")}{(passes is not null && i < passes.Length && passes[i] is { } v ? ", " + D(v) : "")})"
                : est.TryGetValue(s.PointId, out var e) ? $"~{T(e.Time)} (TAHMİNİ — resmi değil)" : "--:--:-- (geçiş yok)";
            sb.AppendLine($"• {s.Name} ({s.Metres:N0} m): {val}");
        }
        int raw = a.ChipId.Length == 0 ? 0 : rt.Db.ReadsForTag(a.ChipId).Count;
        sb.Append($"Ham chip okuması: {raw:N0} (değiştirilmez).");
        return sb.ToString();
    }

    private IEnumerable<(Athlete A, AthleteResult R, Race Race)> Finishers(Race? only) =>
        rt.Engine.Races.Where(r => only is null || r.Id == only.Id)
            .SelectMany(race => rt.Engine.Athletes.Where(a => a.RaceId == race.Id).Select(a => (a, rt.Engine.GetResult(a.Id)!, race)))
            .Where(x => x.Item2.FinishTime is not null);

    private string FinishWithoutStart(Race? only)
    {
        var list = new List<string>();
        int noStartPoint = 0;
        foreach (var (a, r, race) in Finishers(only))
        {
            var layout = rt.Engine.GetCourseLayout(race.Id);
            if (layout.Count == 0 || layout[0].Kind != PointKind.Start)
            {
                noStartPoint++;
                continue;
            }
            if (r.CourseTimes is { Length: > 0 } t && t[0] is null) list.Add($"{a.Bib} {a.DisplayName} ({race.Name}), Gun {(r.GunTime is { } g ? D(g) : "—")}, Mat boş");
        }
        string extra = noStartPoint > 0 ? $"\n(Parkurunda Start noktası olmayan mesafelerdeki {noStartPoint:N0} finişer kapsam dışı — start halısı tanımlı değil.)" : "";
        return $"Start halısı okuması olmadan Finish yapan {list.Count:N0} sporcu{(only is null ? "" : $" ({only.Name})")}:\n" + List(list) + extra;
    }

    private string MissingCheckpoints(Race? only)
    {
        var lines = new List<string>();
        var perPoint = new Dictionary<string, int>();
        foreach (var (a, r, race) in Finishers(only))
        {
            // Revizyon 32: yalnızca sporcunun KENDİ parkurundaki TP'ler (rol parkurdaki yerinden; parkurda olmayan nokta eksik sayılmaz).
            var slots = rt.Engine.GetCourseSlots(race.Id);
            if (r.CourseTimes is not { } t) continue;
            var missed = slots.Select((s, i) => (s, i)).Where(x => x.s.Role == PointKind.Checkpoint && x.i < t.Length && t[x.i] is null).Select(x => x.s.Point.Name).ToList();
            if (missed.Count == 0) continue;
            foreach (var m in missed) perPoint[m] = perPoint.GetValueOrDefault(m) + 1;
            lines.Add($"{a.Bib} {a.DisplayName} ({race.Name}): {string.Join(", ", missed)}");
        }
        string head = $"Finish yapıp parkurundaki kontrol noktalarından en az birinde okunmayan {lines.Count:N0} sporcu{(only is null ? "" : $" ({only.Name})")}.";
        if (perPoint.Count > 0) head += "\nNokta başına: " + string.Join(", ", perPoint.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value:N0}"));
        return head + (lines.Count > 0 ? "\n" + List(lines) : "");
    }

    private string RecentFinishes(int minutes, Race? only)
    {
        var now = rt.Now;
        var from = now.AddMinutes(-minutes);
        var list = Finishers(only).Where(x => x.R.FinishTime >= from && x.R.FinishTime <= now).ToList();
        string by = string.Join(", ", list.GroupBy(x => x.Race.Name).Select(g => $"{g.Key} {g.Count():N0}"));
        return $"Son {minutes} dakikada ({T(from)}–{T(now)}{(rt.DataClass == Timing.Protocol.DataClass.Sim ? ", simülasyon saati" : "")}) Finish yapan: {list.Count:N0} sporcu" +
               (by.Length > 0 ? $" ({by})." : ".");
    }

    private string Duplicates()
    {
        var dup = RaceAudit.CountDuplicates(rt);
        var chips = rt.Engine.Athletes.Where(a => a.ChipId.Length > 0).GroupBy(a => a.ChipId, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList();
        var sb = new StringBuilder();
        sb.AppendLine($"Aynı reader'da aynı chip + aynı reader zamanıyla tekrarlanan ham satır: {dup.SameReader:N0}.");
        sb.AppendLine($"Aynı noktanın farklı kaynaklarında (ör. R01 ve dosya) aynı chip + aynı zaman: {dup.SamePoint:N0}.");
        sb.AppendLine("Bunlar ham kayıt olarak saklanır, silinmez; sonuç motoru aynı geçişi bir kez sayar.");
        sb.Append($"Birden fazla sporcuya verilmiş Chip ID: {chips.Count:N0}");
        if (chips.Count > 0) sb.Append("\n" + List(chips.Select(g => $"{g.Key}: {string.Join(", ", g.Select(a => a.Bib))}")));
        return sb.ToString();
    }

    // ===================================================================== tahmini geçiş

    /// <summary>
    /// Noktadaki eksik geçişler için tahminler (yalnızca hesap; hiçbir şey yazmaz; ödül koruması UYGULANMAZ — bilgi ve test içindir;
    /// uygulama her zaman <see cref="BatchEstimator"/> ile). Revizyon 34: nokta parkurdaki rolüyle değerlendirilir ve dayanak yalnızca
    /// sporcunun GERÇEK reader geçişleridir (manuel / tahmini geçiş dayanak değildir).
    /// </summary>
    public List<EstimateCandidate> ComputeEstimates(IReadOnlyList<TimingPoint> points, Race? only, (TimeSpan From, TimeSpan To)? window)
    {
        var unreliable = UnreliablePoints();
        var active = rt.Db.GetEstimates(activeOnly: true).Select(e => (e.AthleteId, e.PointId)).ToHashSet();
        var list = new List<EstimateCandidate>();
        foreach (var p in points)
        {
            foreach (var race in RacesWithPoint(p).Where(r => only is null || r.Id == only.Id))
            {
                var layout = rt.Engine.GetCourseSlots(race.Id);
                int idx = layout.ToList().FindIndex(x => x.Point.Id == p.Id);
                if (idx < 0 || layout[idx].Role != PointKind.Checkpoint) continue;
                var metres = rt.CourseMetres(race.Id);
                foreach (var a in rt.Engine.Athletes.Where(a => a.RaceId == race.Id))
                {
                    var times = rt.Engine.GetResult(a.Id)?.CourseTimes;
                    if (times is null || idx >= times.Length || times[idx] is not null || active.Contains((a.Id, p.Id))) continue;
                    // Yalnızca bu noktadan sonra geçişi olanlar (koşu sürenler ve başlamayanlar listeye girmez).
                    if (!times.Skip(idx + 1).Any(t => t is not null)) continue;
                    var slots = rt.RealSlotsOf(a, layout, metres);
                    (DateTime, DateTime)? w = null;
                    if (window is { } win)
                    {
                        // Revizyon 75: kesinti aralığı resmi starttan geçen süre; resmi start bilinmiyorsa aralık hesaplanmaz → tahmin yok.
                        if (rt.Engine.GetOfficialStart(a.Id) is not DateTime gun) continue;
                        w = (gun + win.From, gun + win.To);
                    }
                    list.Add(new EstimateCandidate(a, race, p, PassInterpolator.Estimate(slots, idx, unreliable, w), slots));
                }
            }
        }
        return list;
    }

    /// <summary>Reader saati ölçülen farkla güvenilmez (Drift) olan noktalar. Doğrulanmamış (Unverified) saat güvenilmez sayılmaz, raporda belirtilir.</summary>
    internal HashSet<int> UnreliablePoints()
    {
        var drift = rt.GetClockStatuses().Where(c => c.State == ClockState.Drift).Select(c => c.ReaderId).ToHashSet();
        return [.. rt.Readers.Where(r => drift.Contains(r.Config.Id)).Select(r => r.Config.PointId)];
    }


    /// <summary>
    /// Revizyon 34: komuttaki noktalar → mesafe başına toplu hesaplama istekleri (yalnızca parkurunda TP rolündeki mesafeler). Ödül
    /// koruması her zaman açık; neden = komut metni. Hata metni doluysa istek yok.
    /// </summary>
    private (List<BatchRequest> Requests, string? Error) EstimateRequests(ParsedCommand cmd)
    {
        var list = new List<BatchRequest>();
        foreach (var p in cmd.Points)
        {
            foreach (var race in RacesWithPoint(p).Where(r => cmd.Race is null || r.Id == cmd.Race.Id))
            {
                if (rt.Engine.GetCourseSlots(race.Id).FirstOrDefault(x => x.Point.Id == p.Id) is not { Role: PointKind.Checkpoint }) continue;
                // Revizyon 75: kesinti aralığı = mesafenin resmi startından geçen süre; resmi start yoksa aralıklı istek oluşturulmaz.
                if (cmd.Window is not null && race.GunTime is null) return ([], $"{race.Name}: resmi start bilinmiyor; kesinti aralığı (yarış derecesi) mutlak zamana çevrilemez.");
                var gun = race.GunTime ?? default;
                list.Add(new BatchRequest(race.Id, p.Id, "", "", cmd.Window is { } w ? gun + w.From : null, cmd.Window is { } w2 ? gun + w2.To : null,
                    $"YBT Asistan komutu: \"{cmd.Text}\"", AwardProtection: true, Command: cmd.Text));
            }
        }
        if (list.Count > 0) return (list, null);
        return (list, cmd.Points.Any(p => p.Kind is PointKind.Start or PointKind.Finish)
            ? "Start ve Finish tahmin edilmez; yalnızca ara kontrol noktaları (TP) için tahmin yapılır."
            : cmd.Points.Count > 0
                ? $"\"{string.Join(", ", cmd.Points.Select(p => p.Name).Distinct())}\" {(cmd.Race is { } r ? r.Name + " parkurunda" : "hiçbir mesafenin parkurunda")} ara kontrol noktası değil."
                : "Tahmin için bir ara kontrol noktası adı yazın (ör. \"CP2 eksik geçişlerini tahmin et\").");
    }

    private AssistantReply PreviewEstimates(ParsedCommand cmd)
    {
        if (rt.ReadOnly) return new AssistantReply("Yarış salt okunur açık; değişiklik yapılamaz.");
        var (requests, error) = EstimateRequests(cmd);
        if (error is not null) return new AssistantReply(error);
        // Revizyon 34: Toplu Derece Hesaplama ile AYNI motor (ödül koruması, gerçek ölçüm dayanağı, önizleme / onay).
        var previews = requests.Select(rt.Batch.Preview).ToList();
        bool final = rt.ResultsFinal;
        int computable = previews.Sum(p => p.Computable), missing = previews.Sum(p => p.MissingTotal);
        var sb = new StringBuilder();
        sb.AppendLine($"Yarış: {rt.Name}");
        sb.AppendLine($"Mesafe: {string.Join(", ", previews.Select(p => p.RaceName).Distinct())}");
        sb.AppendLine($"Nokta: {string.Join(", ", previews.Select(p => p.PointName).Distinct())}");
        sb.AppendLine($"Etkilenecek sporcu: {computable:N0} (eksik geçişi olan {missing:N0})");
        sb.AppendLine($"Ödül koruması nedeniyle hariç: {previews.Sum(p => p.Protected):N0} (manuel incelenir; DNS / DNF / DSQ yapılmaz, sıralamadan çıkarılmaz)");
        sb.AppendLine($"Yetersiz veri nedeniyle hesaplanamayan: {previews.Sum(p => p.Insufficient):N0}");
        sb.AppendLine($"Oluşturulacak tahmini geçiş: {computable:N0} (ayrı kayıt; ham okuma, Gun / Mat Time ve sayaçlar değişmez)");
        sb.AppendLine($"Yöntem: {PassInterpolator.Method} — sporcunun kendi parkur metreleri ve gerçek geçiş zamanları");
        if (cmd.Window is { } w) sb.AppendLine($"Kesinti aralığı (resmi starttan yarış derecesi): {RaceDegree.Text(w.From)}–{RaceDegree.Text(w.To)} (dışında kalan tahmin üretilmez)");
        foreach (var p in previews.Where(p => p.Blocker is not null)) sb.AppendLine($"{p.RaceName} / {p.PointName}: {p.Blocker}");
        foreach (var g in previews.SelectMany(p => p.Rows).Where(r => r.State == BatchRowState.Insufficient).GroupBy(r => r.Note)
                     .OrderByDescending(g => g.Count()).Take(8))
        {
            sb.AppendLine($"  – {g.Key}: {g.Count():N0}");
        }
        var guarded = previews.SelectMany(p => p.Rows).Where(r => r.State == BatchRowState.AwardProtected).ToList();
        if (guarded.Count > 0)
        {
            sb.AppendLine("Ödül adayları (toplu işleme alınmadı):");
            foreach (var r in guarded.Take(10)) sb.AppendLine($"  {r.Athlete.Bib} {r.Athlete.DisplayName}: {r.Risk!.Reasons[0]}");
            if (guarded.Count > 10) sb.AppendLine($"  … ve {guarded.Count - 10:N0} sporcu daha (Manuel Zaman → Toplu Derece Hesaplama ekranında tam liste).");
        }
        var ok = previews.SelectMany(p => p.Rows).Where(r => r.State == BatchRowState.Computable).ToList();
        if (ok.Count > 0)
        {
            sb.AppendLine("Örnek:");
            foreach (var r in ok.Take(5))
            {
                var p = r.Prev!.Value;
                var n = r.Next!.Value;
                var point = previews.First(x => x.Rows.Contains(r));
                sb.AppendLine($"  {r.Athlete.Bib}: {p.Name} {T(p.Real!.Value)} ({p.Metres} m) → ~{point.PointName} {T(r.Estimate!.Value)} → {n.Name} {T(n.Real!.Value)} ({n.Metres} m)");
            }
        }
        if (final) sb.AppendLine("Sonuçlar kesinleştirilmiş: tahmin uygulanamaz (önce kesinleştirmeyi kaldırın).");
        sb.Append("Tahminler resmi sonuç değildir; resmi kullanım organizasyon kuralı ve yetkili onayı gerektirir.");
        bool canApply = computable > 0 && !final && previews.All(p => p.Blocker is null);
        var preview = new AssistantPreview(Guid.NewGuid(), AssistantIntent.EstimateMissing, cmd.Text,
            $"{string.Join(", ", previews.Select(p => p.PointName).Distinct())} için {computable:N0} tahmini geçiş", sb.ToString(), computable,
            previews.Sum(p => p.Insufficient), canApply, cmd);
        lock (_gate) _pending = preview.CanApply ? preview : null;
        string head = preview.CanApply ? "Önizleme hazır. Uygulamak için \"Onayla ve Uygula\"."
            : previews.FirstOrDefault(p => p.Blocker is not null)?.Blocker is { } why ? "Uygulanamaz: " + why : "Uygulanacak tahmin yok.";
        _lastPreviews = previews;
        return new AssistantReply(head, preview);
    }

    private IReadOnlyList<BatchPreview>? _lastPreviews;

    private AssistantReply PreviewExport(ParsedCommand cmd)
    {
        string? folder = rt.RaceFolderPath is { } f ? Path.Combine(f, RaceFolder.ExportDir) : null;
        if (folder is null) return new AssistantReply("Yarış klasörü bulunamadı; Excel dışa aktarma için Veri → Dışa Aktar'ı kullanın.");
        var ids = ResultExporter.SelectAthletes(rt, cmd.Race is { } r ? new ExportRequest(ExportScope.Distance, r.Id) : new ExportRequest(ExportScope.All));
        string file = Path.Combine(folder, $"Sonuclar-{(cmd.Race?.Name ?? "Tum")}-{rt.Now:yyyyMMdd-HHmmss}.xlsx".Replace(' ', '_'));
        string details = $"Yarış: {rt.Name}\nKapsam: {(cmd.Race?.Name ?? "tüm mesafeler")}, {ids.Count:N0} sporcu\nDosya: {file}\n" +
                         "Resmi değerler yazılır; tahmini geçişler dosyaya yazılmaz.";
        var preview = new AssistantPreview(Guid.NewGuid(), AssistantIntent.ExportExcel, cmd.Text, "Excel dışa aktarma", details, 1, 0, ids.Count > 0, cmd);
        lock (_gate) _pending = preview.CanApply ? preview : null;
        return new AssistantReply(preview.CanApply ? "Önizleme hazır. Dosyayı yazmak için \"Onayla ve Uygula\"." : "Dışa aktarılacak sporcu yok.", preview);
    }

    /// <summary>Bekleyen önizlemeyi uygular. Tahminler aynı parametrelerle yeniden hesaplanır (bu arada gelen gerçek veri önceliklidir).</summary>
    public AssistantReply Confirm(Guid previewId)
    {
        AssistantPreview? p;
        lock (_gate)
        {
            p = _pending;
            if (p is null || p.Id != previewId) return Say("Onay bekleyen işlem yok (iptal edilmiş ya da zaten uygulanmış olabilir).");
            _pending = null;
        }
        if (p.Intent == AssistantIntent.ExportExcel)
        {
            var lines = p.Details.Split('\n');
            string file = lines.First(l => l.StartsWith("Dosya: ", StringComparison.Ordinal))["Dosya: ".Length..].Trim();
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var ids = ResultExporter.SelectAthletes(rt, p.Parsed.Race is { } r ? new ExportRequest(ExportScope.Distance, r.Id) : new ExportRequest(ExportScope.All));
            int n = ResultExporter.WriteXlsx(rt, file, ids);
            rt.LogInfo($"Asistan: sonuçlar Excel'e aktarıldı ({n:N0} satır) → {file}. Onaylayan: {UserName}.");
            return Say($"Excel dosyası yazıldı: {file} ({n:N0} satır). Dosya işlemi geri alınmaz; dosyayı silmek isterseniz kendiniz silebilirsiniz.");
        }
        if (p.Intent == AssistantIntent.SafeRepair) return ConfirmRepair(p);
        if (rt.ResultsFinal) return Say("Sonuçlar kesinleştirilmiş; tahmin uygulanmadı.");
        // Revizyon 34: onay anında güncel sonuçlar ve ödül adayları yeniden kontrol edilir; tüm mesafeler TEK işlem grubu.
        var (requests, error) = EstimateRequests(p.Parsed);
        if (error is not null) return Say(error);
        var result = rt.Batch.Apply(requests, _lastPreviews);
        if (!result.Applied) return Say("Uygulanmadı: " + result.Message);
        int diff = p.Changes - result.Added;
        string note = diff > 0 ? $" Önizlemeden bu yana {diff:N0} sporcunun durumu değişti (ör. gerçek veri geldi); onlara tahmin eklenmedi." : "";
        var reply = new AssistantReply(result.Message + note + " Geri almak için \"Son yaptığın işlemi geri al\".", null, true);
        rt.Db.AddAssistantMessage(1, reply.Text, result.OperationId);
        return reply;
    }

    public AssistantReply Cancel()
    {
        lock (_gate)
        {
            if (_pending is null) return new AssistantReply("İptal edilecek önizleme yok.");
            _pending = null;
        }
        return Say("Önizleme iptal edildi; hiçbir değişiklik yapılmadı.");
    }

    private AssistantReply Say(string text, bool changed = false)
    {
        rt.Db.AddAssistantMessage(1, text);
        return new AssistantReply(text, null, changed);
    }

    /// <summary>
    /// Son geri alınmamış işlemi işlem grubu olarak geri alır (tahminler "geri alındı", manuel geçiş / düzeltmeler iptal olur; kayıtlar
    /// silinmez; sonradan gelen gerçek veri etkilenmez).
    /// </summary>
    public AssistantReply UndoLast()
    {
        var op = rt.Db.GetAssistantOperations().LastOrDefault(o => !o.Undone);
        if (op is null) return new AssistantReply("Geri alınacak asistan işlemi yok.");
        var result = rt.UndoPassOperation(op.Id);
        return new AssistantReply(result.Message, null, true);
    }


    /// <summary>
    /// Gerçek geçişi gelen etkin tahminleri "gerçek veriyle değiştirildi" yapar (tahmin geçmişte kalır, gerçek veri gösterilir).
    /// Değiştirilen sayısını döndürür; varsa bildirim yapar.
    /// </summary>
    public int CheckRealData()
    {
        var active = rt.Db.GetEstimates(activeOnly: true);
        if (active.Count == 0) return 0;
        var byAthlete = rt.Engine.Athletes.ToDictionary(a => a.Id);
        var replaced = new List<long>();
        var layouts = new Dictionary<int, IReadOnlyList<TimingPoint>>();
        foreach (var e in active)
        {
            if (!byAthlete.TryGetValue(e.AthleteId, out var a)) continue;
            if (!layouts.TryGetValue(a.RaceId, out var layout)) layouts[a.RaceId] = layout = rt.Engine.GetCourseLayout(a.RaceId);
            int idx = layout.ToList().FindIndex(p => p.Id == e.PointId);
            var times = rt.Engine.GetResult(a.Id)?.CourseTimes;
            if (idx >= 0 && times is not null && idx < times.Length && times[idx] is not null) replaced.Add(e.Id);
        }
        int n = rt.Db.SupersedeEstimates(replaced, "Gerçek ya da onaylı manuel geçiş geldi (gerçek veri önceliklidir)");
        if (n > 0)
        {
            string text = $"{n:N0} tahmini geçişin yerine gerçek okuma geldi; Geçiş Süreleri gerçek değeri gösteriyor (tahminler geçmişte saklandı).";
            rt.LogInfo("Asistan: " + text);
            rt.Db.AddAssistantMessage(1, text);
            EstimatesChanged?.Invoke();
            Notice?.Invoke(text);
        }
        return n;
    }
}
