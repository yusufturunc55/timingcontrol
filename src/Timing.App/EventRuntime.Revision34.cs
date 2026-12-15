using Timing.App.Manual;
using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>
/// Revizyon 34: manuel derece girişi, yetkili düzeltme, toplu derece hesaplama (tahmin) ve ödül kuralları.
/// <list type="bullet">
/// <item>Gerçek reader geçişi, manuel geçiş ve tahmini geçiş ayrı saklanır: ham okuma (raw_reads) hiç değişmez; manuel geçiş
/// <c>manual_times</c> + <c>manual_time_info</c>; tahmin <c>estimated_passes</c>.</item>
/// <item>Manuel geçiş sonucu etkiler (resmi giriştir); tahmini geçiş sonucu, Gun / Mat Time'ı ve sayaçları ETKİLEMEZ.</item>
/// <item>Gerçek ölçüm yalnızca yetkili onay + neden ile düzeltilir; ham kayıt korunur, sonuç düzeltilmiş zamanı kullanır.</item>
/// <item>Her işlem tek veritabanı işlemiyle yazılır, işlem grubu olarak geri alınır; geri alma sonradan gelen gerçek veriyi silmez.</item>
/// </list>
/// </summary>
public sealed partial class EventRuntime
{
    private BatchEstimator? _batch;
    private readonly HashSet<int> _notifiedConflicts = [];

    /// <summary>Manuel geçiş, düzeltme ya da geri alma yapıldı (arayüz Geçiş Süreleri ipuçlarını yeniler).</summary>
    public event Action? ManualPassesChanged;

    /// <summary>İşlemi yapan / onaylayan Windows kullanıcısı.</summary>
    public static string CurrentUser => Environment.UserName is { Length: > 0 } u ? u : "kullanıcı";

    /// <summary>Toplu derece hesaplama (tek motor: Toplu Derece Hesaplama ekranı ve YBT Asistan).</summary>
    public BatchEstimator Batch => _batch ??= new BatchEstimator(this);

    // ===================================================================== parkur satırları

    /// <summary>Mesafenin parkur metreleri (nokta no → metre). Metre tanımlı değilse 0 (tahmin yapılmaz).</summary>
    internal Dictionary<int, double> CourseMetres(int raceId) =>
        GetCourse(raceId).Points.GroupBy(e => e.Point.Id).ToDictionary(g => g.Key, g => g.First().DistanceM);

    /// <summary>
    /// Revizyon 93: parkur yuvasının resmi metresi — ROLÜNDEN: Start yuvası her zaman 0 m, diğerleri noktanın bu parkurdaki metresi.
    /// Kök neden: ortak Start / Finish'te Start yuvası Finish noktasıdır (aynı fiziksel nokta / reader); nokta kimliğiyle okunan metre
    /// Start'a Finish'in metresini veriyordu ("Metre sırası hatalı (Finish 10000 m, 4K 4000 m, Finish 10000 m)"). Yuva metresi BURADAN alınır.
    /// </summary>
    public static double SlotMetres(CourseLayoutSlot slot, IReadOnlyDictionary<int, double> metres) =>
        slot.Role == PointKind.Start ? 0 : metres.TryGetValue(slot.Point.Id, out double m) ? m : slot.Point.DistanceM;

    /// <summary>
    /// Sporcunun kendi parkuru (parkurdaki rolüyle) ve yalnızca GERÇEK reader geçişleri: manuel / düzeltilmiş geçiş ve tahmin bu
    /// listede boştur. Toplu tahmin bunları dayanak almaz (Revizyon 34: "önceki ve sonraki geçerli gerçek ölçüm").
    /// </summary>
    public IReadOnlyList<CourseSlot> RealSlotsOf(Athlete a, IReadOnlyList<CourseLayoutSlot>? layout = null, Dictionary<int, double>? metres = null)
    {
        layout ??= Engine.GetCourseSlots(a.RaceId);
        metres ??= CourseMetres(a.RaceId);
        var r = Engine.GetResult(a.Id);
        var times = r?.CourseTimes;
        var manual = r?.CourseManual;
        var slots = new CourseSlot[layout.Count];
        for (int i = 0; i < layout.Count; i++)
        {
            var p = layout[i].Point;
            bool isManual = manual is not null && i < manual.Length && manual[i];
            slots[i] = new CourseSlot(p.Id, p.Name, layout[i].Role, SlotMetres(layout[i], metres),
                !isManual && times is not null && i < times.Length ? times[i] : null);
        }
        return slots;
    }

    // ===================================================================== manuel derece sayfası

    /// <summary>Göğüs numarasıyla sporcunun manuel derece sayfası; sporcu, mesafe ya da parkur yoksa null (nedeni <paramref name="error"/>).</summary>
    public ManualSheet? GetManualSheet(string bib, out string error)
    {
        error = "";
        bib = (bib ?? "").Trim();
        var a = bib.Length == 0 ? null : Engine.FindByBib(bib);
        if (a is null)
        {
            error = bib.Length == 0 ? "Göğüs numarası yazın." : $"{bib} numaralı sporcu bu yarışta yok.";
            return null;
        }
        var race = Engine.Races.FirstOrDefault(r => r.Id == a.RaceId);
        if (race is null)
        {
            error = $"{bib} numaralı sporcunun mesafesi atanmamış; parkur noktaları gösterilemez.";
            return null;
        }
        var result = Engine.GetResult(a.Id)!;
        var layout = Engine.GetCourseSlots(race.Id);
        var metres = CourseMetres(race.Id);
        var gun = Engine.GetOfficialStart(a.Id);
        var chipStart = Engine.GetChipStart(a.Id);
        var crossings = Engine.GetCrossings(a.Id);
        var overrides = Engine.GetOverrides(a.Id);
        var manual = Db.GetManualEntries().Where(m => !m.Cancelled && m.Bib == a.Bib).ToList();
        var estimates = Db.GetEstimates(activeOnly: true).Where(e => e.AthleteId == a.Id).ToDictionary(e => e.PointId);
        var rows = new List<ManualSheetRow>(layout.Count);
        for (int i = 0; i < layout.Count; i++)
        {
            var p = layout[i].Point;
            var t = result.CourseTimes is { } ct && i < ct.Length ? ct[i] : null;
            bool isManual = result.CourseManual is { } cm && i < cm.Length && cm[i];
            var source = t is null ? (estimates.ContainsKey(p.Id) ? PassSource.Estimated : PassSource.Missing)
                : overrides.ContainsKey(p.Id) ? PassSource.Corrected
                : isManual ? PassSource.Manual : PassSource.Real;
            // Gösterilen manuel kayıt: düzeltmede son etkin düzeltme; manuel geçişte zamanı eşleşen son kayıt.
            var record = source switch
            {
                PassSource.Corrected => manual.LastOrDefault(m => m.PointId == p.Id && m.Kind == ManualEntryKind.Correction),
                PassSource.Manual => manual.LastOrDefault(m => m.PointId == p.Id && m.Kind == ManualEntryKind.Entry && m.Time == t)
                                     ?? manual.LastOrDefault(m => m.PointId == p.Id && m.Kind == ManualEntryKind.Entry),
                _ => null,
            };
            var real = crossings.Where(c => c.PointId == p.Id && c.RealReads > 0).Select(c => c.First).ToList();
            var shown = t ?? (source == PassSource.Estimated ? estimates[p.Id].Time : null);
            rows.Add(new ManualSheetRow(i, p, layout[i].Role, SlotMetres(layout[i], metres), shown, source,
                shown is DateTime s1 && gun is DateTime g ? s1 - g : null, shown is DateTime s2 && chipStart is DateTime cs ? s2 - cs : null,
                record, estimates.GetValueOrDefault(p.Id), real));
        }
        var evaluation = AwardGuard.Evaluate(Engine, GetAwardRules(race.Id) ?? new AwardRules(race.Id, 0, 0, 0, 0, 0, 0));
        int? genderRank = evaluation.GenderRank.TryGetValue(a.Id, out int gr) ? gr : null;
        return new ManualSheet(a, race, result, gun, chipStart, genderRank, rows, ResultsFinal, race.Layout);
    }

    /// <summary>Revizyon 75: işlem özeti / geri alma metninde derece (Gun Time) gösterilir; resmi start yoksa reader saati biçimi.</summary>
    private static string DegreeSummary(ManualSheet sheet, DateTime time) =>
        sheet.OfficialStart is DateTime g ? "Gun " + RaceDegree.Text(time - g) : TimeFormat.Clock(time);

    /// <summary>Ekran girdilerini ayrıştırır ve doğrular (hiçbir şey yazmaz). Ayrıştırılamayan metin "Geçersiz saat" hatasıdır.</summary>
    public (List<ManualPassEntry> Entries, List<ManualPassIssue> Issues, List<(ManualInput Input, DateTime? Reference)> Parsed) CheckManualInputs(
        ManualSheet sheet, IReadOnlyList<ManualInput> inputs, bool correction = false)
    {
        var entries = new List<ManualPassEntry>();
        var issues = new List<ManualPassIssue>();
        var parsed = new List<(ManualInput, DateTime?)>();
        var day = (sheet.OfficialStart ?? Now).Date;
        foreach (var input in inputs)
        {
            var row = input.Slot >= 0 ? sheet.Rows.FirstOrDefault(r => r.Index == input.Slot && r.Point.Id == input.PointId)
                : sheet.Rows.FirstOrDefault(r => r.Point.Id == input.PointId);
            if (row is null)
            {
                issues.Add(new(-1, IssueLevel.Error, "slot", "Nokta sporcunun parkurunda değil."));
                continue;
            }
            if (!correction && !row.CanEnter)
            {
                issues.Add(new(row.Index, IssueLevel.Error, "locked",
                    $"{row.Name}: {row.SourceText.ToLowerInvariant()} ölçüm var; düzenlemeye kapalı. Düzeltme için \"Düzelt\" (yetkili onayı ve neden gerekir)."));
                continue;
            }
            if (correction && row.CanEnter)
            {
                issues.Add(new(row.Index, IssueLevel.Error, "nothing", $"{row.Name}: düzeltilecek ölçüm yok; eksik noktaya normal giriş yapın."));
                continue;
            }
            DateTime? reference = input.Mode switch
            {
                ManualInputMode.GunDegree => sheet.OfficialStart,
                ManualInputMode.MatDegree => sheet.ChipStart,
                _ => null,
            };
            if (input.Mode == ManualInputMode.MatDegree && row.Role == PointKind.Start)
            {
                issues.Add(new(row.Index, IssueLevel.Error, "mat-start", $"{row.Name}: start matı geçişi Mat derecesiyle girilemez (Mat derecesi start matından ölçülür)."));
                continue;
            }
            if (!ManualTimeInput.TryParse(input.Text, input.Mode, day, reference, out var time, out string err))
            {
                issues.Add(new(row.Index, IssueLevel.Error, "invalid", $"{row.Name}: {err}"));
                continue;
            }
            entries.Add(new ManualPassEntry(row.Index, time));
            parsed.Add((input, reference));
        }
        var slots = sheet.Slots.ToList();
        if (correction)
        {
            // Düzeltilen satırın eski değeri sıra denetiminde kullanılmaz.
            foreach (var e in entries) slots[e.SlotIndex] = slots[e.SlotIndex] with { Time = null };
        }
        issues.AddRange(ManualPassValidator.Validate(slots, entries, sheet.OfficialStart, sheet.Race.MinLapSeconds, Engine.StartWindowOf(sheet.Race.Id)));
        return (entries, issues, parsed);
    }

    /// <summary>
    /// Eksik (ya da yalnızca tahmini) noktalara manuel geçiş kaydeder. Hata varsa hiçbir şey yazılmaz; uyarı varsa yalnızca
    /// <see cref="ManualSaveRequest.AcceptWarnings"/> ile. Neden zorunlu; kesinleşmiş sonuçta yetkili onayı zorunlu.
    /// Tüm girişler tek veritabanı işlemiyle (tek işlem grubu) yazılır, sonuçlar hemen yeniden hesaplanır.
    /// </summary>
    public ManualSaveResult SaveManualPasses(ManualSaveRequest req) => SaveCore(req.Bib, req.Inputs, req.Source, req.Reason, req.AcceptWarnings,
        req.ApprovedBy, correction: false);

    /// <summary>
    /// Gerçek ölçümün (ya da önceden girilmiş manuel geçişin) düzeltilmesi: işlem nedeni ve yetkili onayı zorunlu. Ham reader kaydı
    /// silinmez / değişmez; sonuç hesabı bu noktada düzeltilmiş zamanı kullanır. Geri alınınca ham ölçüm yeniden geçerli olur.
    /// </summary>
    public ManualSaveResult CorrectPass(ManualCorrectionRequest req) => SaveCore(req.Bib, [req.Input], req.Source, req.Reason, req.AcceptWarnings,
        req.ApprovedBy, correction: true);

    private ManualSaveResult SaveCore(string bib, IReadOnlyList<ManualInput> inputs, string source, string reason, bool acceptWarnings,
        string approvedBy, bool correction)
    {
        EnsureWritable();
        var sheet = GetManualSheet(bib, out string error);
        if (sheet is null) return Fail(error);
        if (inputs.Count == 0) return Fail("Kaydedilecek değer yok: eksik satıra geçiş saati ya da geçiş derecesi yazın.");
        reason = (reason ?? "").Trim();
        approvedBy = (approvedBy ?? "").Trim();
        source = (source ?? "").Trim();
        if (reason.Length == 0) return Fail("İşlem nedeni zorunludur.");
        if (correction && approvedBy.Length == 0) return Fail("Gerçek ölçümün düzeltilmesi için yetkili onayı (onaylayan yetkilinin adı) zorunludur.");
        if (correction && sheet.Race.Laps > 1)
        {
            // Revizyon 49 (denetim bulgusu): düzeltme noktadaki BÜTÜN geçişlerin yerine tek geçiş koyar; çok turlu yarışta tur sayısına ulaşılamaz ve
            // bitirmiş sporcu "Yarışta" durumuna düşerdi. Hangi turun düzeltildiği bu ekranda belirlenemediği için düzeltme engellenir (hiçbir şey yazılmaz).
            return Fail($"\"{sheet.Race.Name}\" {sheet.Race.Laps} turlu: çok turlu yarışta ölçüm düzeltmesi bu sürümde yapılamaz (düzeltme noktadaki " +
                        "bütün tur geçişlerinin yerine geçer ve sporcunun turları silinmiş olurdu). Ham okumalar ve mevcut sonuç değişmedi.");
        }
        if (sheet.ResultsFinal && approvedBy.Length == 0)
        {
            return Fail("Sonuçlar kesinleştirilmiş: resmi sonuç değişikliği için yetkili onayı (onaylayan yetkilinin adı) zorunludur.");
        }
        var (entries, issues, parsed) = CheckManualInputs(sheet, inputs, correction);
        if (issues.Any(i => i.Level == IssueLevel.Error)) return new ManualSaveResult(false, 0, issues, "Hatalı kayıt sonuçlara işlenmedi. Hataları düzeltin.");
        if (issues.Any(i => i.Level == IssueLevel.Warning) && !acceptWarnings)
        {
            return new ManualSaveResult(false, 0, issues, "Uyarılar var: değerleri kontrol edin; yine de kaydetmek için uyarıları ayrıca onaylayın.");
        }
        string warnings = string.Join(" | ", issues.Where(i => i.Level == IssueLevel.Warning).Select(i => i.Message));
        var items = new List<NewManualEntry>();
        for (int k = 0; k < entries.Count; k++)
        {
            var e = entries[k];
            var row = sheet.Rows[e.SlotIndex];
            var (input, reference) = parsed[k];
            items.Add(new NewManualEntry(sheet.Athlete.Bib, sheet.Athlete.Id, row.Point.Id, e.Time,
                correction ? ManualEntryKind.Correction : ManualEntryKind.Entry, (int)input.Mode, input.Text.Trim(), reference,
                source, reason, approvedBy, correction ? row.Time : null, warnings));
        }
        string kind = correction ? "correction" : "manual";
        string summary = $"{sheet.Athlete.Bib} {sheet.Athlete.DisplayName}: " +
                         string.Join(", ", items.Select((i, k) => $"{sheet.Rows[entries[k].SlotIndex].Name} {DegreeSummary(sheet, i.Time)}"));
        var (op, _) = Db.AddManualEntries(CurrentUser, correction ? "Manuel derece düzeltme" : "Manuel derece girişi", kind, summary, items);
        lock (_applyGate)
        {
            foreach (var i in items)
            {
                if (correction) ApplyCorrection(i.AthleteId, i.PointId, i.Time, i.ReplacedTime);
                else Engine.ApplyManual(i.Bib, i.PointId, i.Time);
            }
        }
        _log.Info((correction ? "YETKİLİ DÜZELTME" : "MANUEL DERECE") + $" işlem #{op}: {summary}. Kaynak: {(source.Length == 0 ? "—" : source)}. " +
                  $"Neden: {reason}. Kaydeden: {CurrentUser}" + (approvedBy.Length > 0 ? $", onaylayan yetkili: {approvedBy}" : "") +
                  (warnings.Length > 0 ? $". Onaylanan uyarılar: {warnings}" : "") + ". Ham reader kayıtları değişmedi.");
        RecalculateNow();
        Assistant.CheckRealData();   // manuel geçiş gelen noktadaki tahmin geçmişe alınır
        ManualPassesChanged?.Invoke();
        return new ManualSaveResult(true, op, issues, $"İşlem #{op} kaydedildi: {items.Count} {(correction ? "düzeltme" : "manuel geçiş")}. Sonuçlar güncellendi.");

        static ManualSaveResult Fail(string message) => new(false, 0, [new ManualPassIssue(-1, IssueLevel.Error, "request", message)], message);
    }

    /// <summary>
    /// Revizyon 34: manuel derece, düzeltme ya da toplu tahmin işlemini işlem grubu olarak geri alır. Kayıtlar silinmez ("geri alındı" /
    /// iptal); ham okumalar ve sonradan gelen gerçek veri etkilenmez. Etkilenen sporcuların sonuçları yeniden hesaplanır.
    /// </summary>
    public PassUndoResult UndoPassOperation(long operationId)
    {
        EnsureWritable();
        var op = Db.GetAssistantOperations().FirstOrDefault(o => o.Id == operationId) ?? throw new ArgumentException($"İşlem #{operationId} bulunamadı.");
        if (op.Undone) throw new InvalidOperationException($"İşlem #{operationId} zaten geri alınmış.");
        var manual = Db.GetManualEntriesOf(operationId);
        int estimates = Db.GetEstimates(activeOnly: true).Count(e => e.OperationId == operationId);
        int total = Db.UndoAssistantOperation(operationId, CurrentUser);
        if (manual.Count > 0)
        {
            lock (_applyGate)
            {
                foreach (string bib in manual.Select(m => m.Bib).Distinct())
                {
                    if (Engine.FindByBib(bib) is { } a) ReapplyAthlete(a);
                }
            }
            RecalculateNow();
        }
        _log.Info($"İşlem #{operationId} ({op.Kind}) geri alındı: {estimates} tahmin, {manual.Count} manuel geçiş / düzeltme iptal edildi. Geri alan: {CurrentUser}. " +
                  "Ham okumalar ve sonradan gelen gerçek veri etkilenmedi.");
        Assistant.NotifyEstimatesChanged();
        ManualPassesChanged?.Invoke();
        string what = manual.Count > 0 ? $"{manual.Count} manuel geçiş / düzeltme" : $"{estimates} tahmini geçiş";
        return new PassUndoResult(operationId, op.Kind, estimates, manual.Count,
            $"İşlem #{operationId} geri alındı: {what} iptal edildi (geçmişte \"geri alındı\" olarak durur). Gerçek geçişler ve ham okumalar etkilenmedi.");
    }

    // ===================================================================== çakışmalar

    /// <summary>
    /// Manuel geçişi olan noktaya sonradan gerçek reader okuması geldiyse ve zamanlar aynı geçiş değilse çakışma (kullanıcıya bildirilir;
    /// hiçbir kayıt silinmez ya da değiştirilmez). Aynı geçiş içinde (tekrar okuma aralığında) kalan gerçek okuma manuel geçişi doğrular.
    /// </summary>
    public List<ManualConflict> GetManualConflicts()
    {
        var list = new List<ManualConflict>();
        var points = Engine.Points.ToDictionary(p => p.Id);
        foreach (var m in Db.GetManualEntries().Where(m => !m.Cancelled && m.Kind == ManualEntryKind.Entry))
        {
            if (Engine.FindByBib(m.Bib) is not { } a) continue;
            var real = Engine.GetCrossings(a.Id).Where(c => c.PointId == m.PointId && c.RealReads > 0).ToList();
            if (real.Count == 0 || real.Any(c => c.First <= m.Time && m.Time <= c.Last)) continue;
            list.Add(new ManualConflict(m, a, points.TryGetValue(m.PointId, out var p) ? p.Name : "?", [.. real.Select(c => c.First)]));
        }
        return list;
    }

    /// <summary>Yeni (daha önce bildirilmemiş) çakışmalar için bildirim metni; yoksa null.</summary>
    public string? CheckManualConflicts()
    {
        var fresh = GetManualConflicts().Where(c => _notifiedConflicts.Add(c.Manual.ManualId)).ToList();
        if (fresh.Count == 0) return null;
        string text = $"{fresh.Count} manuel geçişin noktasına sonradan farklı zamanlı gerçek okuma geldi (ör. #{fresh[0].Athlete.Bib} {fresh[0].PointName}: " +
                      $"manuel {TimeFormat.Clock(fresh[0].Manual.Time)}, gerçek {TimeFormat.Clock(fresh[0].RealTimes[0])}). Manuel Derece Girişi'nde inceleyin; hiçbir kayıt silinmedi.";
        _log.Warn("MANUEL / GERÇEK ÇAKIŞMA: " + string.Join("; ", fresh.Select(c =>
            $"{c.Athlete.Bib} {c.PointName} manuel {TimeFormat.Clock(c.Manual.Time)} (işlem #{c.Manual.OperationId}) ↔ gerçek {string.Join(", ", c.RealTimes.Select(t => TimeFormat.Clock(t)))}")));
        return text;
    }

    // ===================================================================== ödül kuralları

    /// <summary>Mesafenin ödül kuralları; tanımlanmamışsa null (korumasız toplu işlem yapılmaz).</summary>
    public AwardRules? GetAwardRules(int raceId) => Db.GetAwardRules().FirstOrDefault(r => r.RaceId == raceId) is { } r
        ? new AwardRules(r.RaceId, r.Overall, r.Male, r.Female, r.AgeCategory, r.Group, r.Reserve, r.UpdatedUtc, r.UpdatedBy)
        : null;

    public void SaveAwardRules(AwardRules rules)
    {
        EnsureWritable();
        if (Engine.Races.All(r => r.Id != rules.RaceId)) throw new ArgumentException("Mesafe bulunamadı.");
        Db.SaveAwardRule(new AwardRuleRecord(rules.RaceId, rules.Overall, rules.Male, rules.Female, rules.AgeCategory, rules.Group, rules.Reserve,
            DateTime.UtcNow, CurrentUser));
        _log.Info($"Ödül kuralları ({Engine.Races.First(r => r.Id == rules.RaceId).Name}): genel {rules.Overall}, erkek {rules.Male}, kadın {rules.Female}, " +
                  $"yaş kategorisi {rules.AgeCategory}, yarış grubu {rules.Group}, yedek {rules.Reserve}. Kaydeden: {CurrentUser}.");
    }

    /// <summary>Mesafenin ödül kuralını kaldırır: kural TANIMSIZ olur ve o mesafede toplu derece hesaplama yapılmaz.</summary>
    public void RemoveAwardRules(int raceId)
    {
        EnsureWritable();
        if (GetAwardRules(raceId) is null) return;
        Db.RemoveAwardRule(raceId);
        string name = Engine.Races.FirstOrDefault(r => r.Id == raceId)?.Name ?? raceId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _log.Info($"Ödül kuralları kaldırıldı ({name}); bu mesafede toplu derece hesaplama tanımsız kural nedeniyle yapılmaz. Kaldıran: {CurrentUser}.");
    }

    /// <summary>
    /// Revizyon 95: yetkili düzeltmeyi motora uygulayan TEK yol (kayıt, açılışta yeniden yükleme, geri alma). Ortak Start / Finish halısında
    /// (START ve FINISH aynı nokta) yalnızca düzeltilen geçiş değişir (<see cref="RaceEngine.SetSlotOverride"/>); diğer noktalarda önceki davranış —
    /// noktanın sonuç zamanı düzeltmedir (<see cref="RaceEngine.SetOverride"/>). Ham okumalar değişmez.
    /// </summary>
    private void ApplyCorrection(int athleteId, int pointId, DateTime time, DateTime? replaced)
    {
        if (replaced is DateTime old && Engine.IsSharedMatOf(athleteId, pointId)) Engine.SetSlotOverride(athleteId, pointId, old, time);
        else Engine.SetOverride(athleteId, pointId, time);
    }

    /// <summary>Manuel / düzeltme kayıtlarını motora uygular (iptal edilenler hariç). Düzeltmede noktanın son kaydı geçerlidir.</summary>
    private void ApplyManualRecords(IEnumerable<ManualEntryRecord> records)
    {
        foreach (var m in records)
        {
            if (m.Cancelled) continue;
            if (m.Kind == ManualEntryKind.Correction)
            {
                if (Engine.FindByBib(m.Bib) is { } a) ApplyCorrection(a.Id, m.PointId, m.Time, m.ReplacedTime);
            }
            else
            {
                Engine.ApplyManual(m.Bib, m.PointId, m.Time);
            }
        }
    }
}
