using System.Globalization;
using System.Text.Json;
using Timing.App.Manual;
using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 74: sporcu değişikliğinin önceki ve sonraki hali (geri alma yükü). Before null = işlemde oluşturuldu; After null = silindi.</summary>
public sealed record AthleteChange(Athlete? Before, Athlete? After);

/// <summary>Geri alma sonucu (yalnızca bilgi).</summary>
public sealed record UndoResult(bool Done, string Message, long UndoId = 0);

/// <summary>Manuel Derece Ekle kaydetme isteği. Neden zorunlu; kesinleşmiş sonuçta yetkili onayı zorunlu.</summary>
public sealed record ManualDegreeRequest(string Bib, DateTime? Start, DateTime? Finish, IReadOnlyDictionary<int, DateTime> Edits, string Source, string Reason,
    bool AcceptWarnings, string ApprovedBy = "");

/// <summary>
/// Revizyon 74: kalıcı, yarışa özel geri alma (YBT.db <c>undo_history</c>) ve Manuel Derece Ekle kaydı.
/// <list type="bullet">
/// <item>Geri alınabilir: sporcu bilgisi / durum / mesafe / grup (tekli ve toplu, tek işlem), sporcu silme, manuel derece / düzeltme / tahmini geçiş işlemleri.</item>
/// <item>Kapsam DIŞI (bu tabloya hiç yazılmaz): ham okumalar, canlı veri, ReaderData / çevrimdışı içe aktarma, merkezi aktarım, resmi start, reader komutları.</item>
/// <item>Yalnızca ilgili işlem tersine çevrilir (veritabanı geri yüklenmez). Sporcu sonradan başka yoldan değiştiyse geri alma YAPILMAZ (üzerine yazılmaz).</item>
/// </list>
/// </summary>
public sealed partial class EventRuntime
{
    private static readonly JsonSerializerOptions UndoJson = new() { IncludeFields = false };

    /// <summary>Geri alma geçmişi değişti (yeni geri alınabilir işlem ya da geri alma).</summary>
    public event Action? UndoChanged;

    internal static UndoRecord AthleteUndo(string description) => new(UndoKinds.Athletes, description, "");

    internal static string AthleteUndoPayload(IEnumerable<(Athlete? Before, Athlete? After)> changes) =>
        JsonSerializer.Serialize(changes.Select(c => new AthleteChange(c.Before, c.After)).ToList(), UndoJson);

    internal static IReadOnlyList<AthleteChange> ReadAthleteUndo(string payload) =>
        JsonSerializer.Deserialize<List<AthleteChange>>(payload, UndoJson) ?? [];

    /// <summary>Tek sporcu değişikliğinin kısa açıklaması (Geri Al ipucu ve denetim kaydı). Kişisel değer (e-posta / telefon) yazılmaz, yalnızca alan adı.</summary>
    internal static string DescribeAthleteChange(Athlete? before, Athlete after)
    {
        string who = $"{after.Bib} {after.DisplayName}".Trim();
        if (before is null) return $"Sporcu eklendi: {who}";
        var fields = new List<string>();
        if (before.StatusOverride != after.StatusOverride) fields.Add($"durum {StatusName(before.StatusOverride)} → {StatusName(after.StatusOverride)}");
        if (before.Bib != after.Bib) fields.Add($"göğüs no {before.Bib} → {after.Bib}");
        if (!string.Equals(before.ChipId, after.ChipId, StringComparison.Ordinal)) fields.Add("chip");
        if (before.FirstName != after.FirstName || before.LastName != after.LastName) fields.Add("ad soyad");
        if (before.Country != after.Country) fields.Add($"ülke {Show(before.Country)} → {Show(after.Country)}");
        if (before.Club != after.Club) fields.Add("kulüp");
        if (before.Gender != after.Gender) fields.Add("cinsiyet");
        if (before.AgeCategory != after.AgeCategory) fields.Add("kategori");
        if (before.RaceId != after.RaceId) fields.Add("mesafe");
        if (before.GroupId != after.GroupId) fields.Add("yarış grubu");
        if (before.Email != after.Email) fields.Add("e-posta");
        if (before.Phone != after.Phone) fields.Add("telefon");
        if (before.City != after.City || before.Town != after.Town) fields.Add("şehir / ilçe");
        if (before.Extra != after.Extra || before.BirthDate != after.BirthDate) fields.Add("ek bilgi");
        return $"Sporcu {who}: " + (fields.Count == 0 ? "değişiklik yok" : string.Join(", ", fields));

        static string Show(string s) => s.Length == 0 ? "boş" : s;
    }

    private static string StatusName(AthleteStatus? s) => s is { } v ? StatusCode(v) : "Normal";

    /// <summary>
    /// Toplu sporcu düzenlemesi (ör. seçili sporcuların durumu): TEK veritabanı işlemi ve TEK geri alma kaydı. Göğüs no / chip çakışması varsa
    /// hiçbiri yazılmaz. Değişen sporcu sayısını döner.
    /// </summary>
    public int SaveAthletesBulk(IReadOnlyList<Athlete> athletes, string description)
    {
        EnsureWritable();
        var byId = Engine.Athletes.ToDictionary(a => a.Id);
        var change = athletes.Where(a => a.Id != 0 && byId.TryGetValue(a.Id, out var cur) && cur != a).ToList();
        if (change.Count == 0) return 0;
        var ids = change.Select(a => a.Id).ToHashSet();
        var others = Engine.Athletes.Where(a => !ids.Contains(a.Id)).ToList();
        foreach (var a in change)
        {
            if (a.Bib.Trim().Length == 0) throw new ArgumentException("Göğüs numarası boş olamaz.");
            if (others.Any(o => string.Equals(o.Bib, a.Bib.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                change.Count(c => string.Equals(c.Bib.Trim(), a.Bib.Trim(), StringComparison.OrdinalIgnoreCase)) > 1)
            {
                throw new ArgumentException($"Göğüs numarası {a.Bib} başka bir sporcuda kayıtlı.");
            }
        }
        using (BeginBulk())
        {
            lock (_applyGate)
            {
                var saved = Db.ApplyAthleteChanges(change, [], AthleteUndo($"{description}: {change.Count} sporcu"),
                    s => AthleteUndoPayload([.. s.Select(a => ((Athlete?)byId[a.Id], (Athlete?)a))]));
                if (saved.Count <= 200)
                {
                    foreach (var a in saved) ReapplyAthlete(a);
                }
                else Rebuild();
            }
        }
        _log.Info($"Toplu sporcu düzenlemesi: {description} — {change.Count} sporcu (tek işlem). Ham okumalar değişmedi.");
        RecalculateNow();
        StructureChanged?.Invoke();
        UndoChanged?.Invoke();
        return change.Count;
    }

    // ===================================================================== geri alma

    /// <summary>Sıradaki geri alınabilir işlem (en son, geri alınmamış). Başka ekrandan geri alınmış manuel işlem atlanır ve işaretlenir.</summary>
    public UndoEntry? NextUndo()
    {
        var ops = (Dictionary<long, AssistantOperation>?)null;
        foreach (var e in Db.GetUndoHistory().Where(e => !e.Undone).Reverse())
        {
            if (e.Kind == UndoKinds.Passes && e.OperationId is long op)
            {
                ops ??= Db.GetAssistantOperations().ToDictionary(o => o.Id);
                if (!ops.TryGetValue(op, out var o) || o.Undone)
                {
                    Db.MarkUndone(e.Id, "İşlem başka ekrandan geri alınmıştı.");
                    continue;
                }
            }
            return e;
        }
        return null;
    }

    /// <summary>
    /// Son geri alınabilir işlemi tersine çevirir. Sporcu işleminde sporcunun şu anki hali işlemdeki "sonraki" hal değilse (sonradan değişti)
    /// hiçbir şey yazılmaz. Ham okumalar, canlı veri ve resmi start etkilenmez. Sonuç denetim kaydına yazılır.
    /// </summary>
    public UndoResult UndoLast()
    {
        EnsureWritable();
        var e = NextUndo();
        if (e is null) return new UndoResult(false, "Geri alınabilecek işlem yok.");
        try
        {
            return e.Kind switch
            {
                UndoKinds.Athletes => UndoAthletes(e),
                UndoKinds.Passes => UndoPasses(e),
                _ => new UndoResult(false, $"Bilinmeyen geri alma türü: {e.Kind}"),
            };
        }
        finally
        {
            UndoChanged?.Invoke();
        }
    }

    private UndoResult UndoAthletes(UndoEntry e)
    {
        var changes = ReadAthleteUndo(e.Payload);
        var current = Engine.Athletes.ToDictionary(a => a.Id);
        var conflicts = new List<string>();
        foreach (var c in changes)
        {
            int id = c.After?.Id ?? c.Before!.Id;
            current.TryGetValue(id, out var now);
            if (c.After is not null && now != c.After) conflicts.Add(c.After.Bib);
            else if (c.After is null && now is not null) conflicts.Add(now.Bib);
        }
        // Geri yüklenecek göğüs no / chip başka (işlem dışı) sporcuda olmamalı.
        var touched = changes.Select(c => c.After?.Id ?? c.Before!.Id).ToHashSet();
        var others = Engine.Athletes.Where(a => !touched.Contains(a.Id)).ToList();
        foreach (var b in changes.Select(c => c.Before).OfType<Athlete>())
        {
            if (others.Any(o => string.Equals(o.Bib, b.Bib, StringComparison.OrdinalIgnoreCase)) ||
                (b.ChipId.Length > 0 && others.Any(o => ChipIds.Key(o.ChipId) == ChipIds.Key(b.ChipId))))
            {
                conflicts.Add(b.Bib);
            }
        }
        if (conflicts.Count > 0)
        {
            string list = string.Join(", ", conflicts.Distinct().Take(8)) + (conflicts.Distinct().Count() > 8 ? ", …" : "");
            string msg = $"Geri alınamadı: \"{e.Description}\" — sporcu kaydı bu işlemden sonra değişmiş ya da göğüs no / chip başka sporcuda (göğüs no {list}). " +
                         "Sonraki değişikliklerin üzerine yazılmadı; hiçbir şey değiştirilmedi.";
            _log.Warn("GERİ ALMA REDDEDİLDİ #" + e.Id.ToString(CultureInfo.InvariantCulture) + ": " + msg);
            return new UndoResult(false, msg, e.Id);
        }
        var restore = changes.Select(c => c.Before).OfType<Athlete>().ToList();
        var remove = changes.Where(c => c.Before is null && c.After is not null).Select(c => c.After!.Id).ToList();
        string note = $"Geri alındı ({changes.Count} sporcu)";
        using (BeginBulk())
        {
            lock (_applyGate)
            {
                Db.ApplyAthleteUndo(e.Id, restore, remove, note);
                if (restore.Count + remove.Count <= 200)
                {
                    foreach (int id in remove) Engine.RemoveAthlete(id);
                    foreach (var a in restore) ReapplyAthlete(a);
                }
                else Rebuild();
            }
        }
        RecalculateNow();
        StructureChanged?.Invoke();
        _log.Info($"GERİ ALMA #{e.Id}: \"{e.Description}\" geri alındı — {changes.Count} sporcu önceki haline döndü. Geri alan: {CurrentUser}. " +
                  "Ham okumalar, canlı veri ve resmi start etkilenmedi.");
        return new UndoResult(true, $"Geri alındı: {e.Description}", e.Id);
    }

    private UndoResult UndoPasses(UndoEntry e)
    {
        var r = UndoPassOperation(e.OperationId!.Value);
        Db.MarkUndone(e.Id, r.Message);
        _log.Info($"GERİ ALMA #{e.Id}: \"{e.Description}\" — {r.Message} Geri alan: {CurrentUser}.");
        return new UndoResult(true, $"Geri alındı: {e.Description}", e.Id);
    }

    // ===================================================================== sporcu düzenleme seçenekleri

    /// <summary>
    /// Ülke seçenekleri: yarıştaki sporcuların (StartList) ülke değerlerinden benzersiz, alfabetik liste. Sabit dünya listesi YOK; değerler
    /// dosyadaki biçimiyle (ör. TUR, GER) kalır, başka standarda dönüştürülmez.
    /// </summary>
    public IReadOnlyList<string> CountryOptions() =>
        [.. Engine.Athletes.Select(a => a.Country.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.Ordinal)
            .OrderBy(c => c, StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), CompareOptions.IgnoreCase))];

    /// <summary>Cinsiyet seçenekleri: yarıştaki geçerli değerler (verinin biçimi korunur); veri yoksa E / K.</summary>
    public IReadOnlyList<string> GenderOptions()
    {
        var list = Engine.Athletes.Select(a => a.Gender.Trim()).Where(g => g.Length > 0).Distinct(StringComparer.Ordinal).OrderBy(g => g, StringComparer.Ordinal).ToList();
        return list.Count > 0 ? list : ["E", "K"];
    }

    /// <summary>Mesafenin mevcut yaş kategorileri (o mesafedeki sporcuların değerleri; alfabetik).</summary>
    public IReadOnlyList<string> AgeCategoryOptions(int raceId) =>
        [.. Engine.Athletes.Where(a => a.RaceId == raceId).Select(a => a.AgeCategory.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.Ordinal)
            .OrderBy(c => c, StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), CompareOptions.IgnoreCase))];

    // ===================================================================== Manuel Derece Ekle

    /// <summary>Pencerenin hesap önizlemesi (hiçbir şey yazmaz).</summary>
    public DegreePlan PlanManualDegree(ManualSheet sheet, DateTime? start, DateTime? finish, IReadOnlyDictionary<int, DateTime>? edits) =>
        ManualDegreePlanner.Plan(sheet, start, finish, edits, Engine.StartWindowOf(sheet.Race.Id));

    /// <summary>
    /// Manuel Derece Ekle (Revizyon 74; Revizyon 78: bütün satırlar düzenlenebilir). Değişen bütün dereceler TEK veritabanı işleminde (tek işlem
    /// kaydı, tek Geri Al) yazılır:
    /// <list type="bullet">
    /// <item>Operatörün girdiği derece "Manuel": eksik noktada yeni manuel geçiş; sonuçta zamanı olan (chip / manuel / düzeltilmiş) noktada yetkili
    /// düzeltme kaydı (ham chip okuması silinmez / değişmez; sonuç düzeltilmiş zamanı kullanır).</item>
    /// <item>Otomatik yeniden hesaplanan derece: sonuçta zamanı olan noktada düzeltme kaydı (giriş biçimi <see cref="ManualInputMode.Recalculated"/>;
    /// motor onu manuel sayar, gerçek ölçüm / kanıt değildir); zamanı olmayan noktada tahmini ara geçiş (motora VERİLMEZ).</item>
    /// </list>
    /// Mevcut ölçüm değişiyorsa yetkili onayı zorunlu. Resmi start değişmez. Hata varsa hiçbir şey yazılmaz.
    /// </summary>
    public ManualSaveResult SaveManualDegree(ManualDegreeRequest req)
    {
        EnsureWritable();
        var sheet = GetManualSheet(req.Bib, out string error);
        if (sheet is null) return Fail(error);
        string reason = (req.Reason ?? "").Trim(), approvedBy = (req.ApprovedBy ?? "").Trim(), source = (req.Source ?? "").Trim();
        if (reason.Length == 0) return Fail("İşlem nedeni zorunludur.");
        // Revizyon 75: girişler yarış derecesidir (Gun Time); resmi start bilinmiyorsa mutlak zaman hesaplanmaz, sahte saat oluşturulmaz.
        if (sheet.OfficialStart is not DateTime official) return Fail("Resmi start (yarış / grup) bilinmiyor: derece mutlak zamana çevrilemez. Önce resmi starti girin.");
        if (sheet.ResultsFinal && approvedBy.Length == 0)
        {
            return Fail("Sonuçlar kesinleştirilmiş: resmi sonuç değişikliği için yetkili onayı (onaylayan yetkilinin adı) zorunludur.");
        }
        // Revizyon 76: manuel derecelerin kesirli saniyesi 0 (resmi starta göre tam saniye); hesaplanan ara geçişler kendi hassasiyetinde kalır.
        DateTime? Whole(DateTime? t) => t is DateTime v ? official + RaceDegree.WholeSeconds(v - official) : null;
        req = req with
        {
            Start = Whole(req.Start), Finish = Whole(req.Finish),
            Edits = req.Edits.ToDictionary(e => e.Key, e => Whole(e.Value)!.Value),
        };
        var plan = PlanManualDegree(sheet, req.Start, req.Finish, req.Edits);
        if (plan.HasErrors) return new ManualSaveResult(false, 0, plan.Issues, "Hatalı kayıt sonuçlara işlenmedi. Hataları düzeltin.");
        if (plan.HasWarnings && !req.AcceptWarnings)
        {
            return new ManualSaveResult(false, 0, plan.Issues, "Uyarılar var: değerleri kontrol edin; yine de kaydetmek için uyarıları ayrıca onaylayın.");
        }
        var changes = plan.Changes.ToList();
        if (changes.Count == 0) return Fail("Kaydedilecek değişiklik yok: yeni derece girin (START, FINISH ya da bir ara nokta).");
        bool Corrects(DegreeRow r) => ManualDegreePlanner.HasResultTime(sheet.Rows[r.Index]);
        var corrections = changes.Where(Corrects).ToList();
        var newEstimates = changes.Where(r => r.Source == DegreeSource.Estimated && !Corrects(r)).ToList();
        if (corrections.Count > 0 && approvedBy.Length == 0)
        {
            return Fail($"Mevcut ölçüm değişiyor ({string.Join(", ", corrections.Select(r => r.Name).Distinct())}): ham kayıt korunur, sonuç düzeltilmiş " +
                        "dereceyi kullanır — yetkili onayı (onaylayan yetkilinin adı) zorunludur.");
        }
        if (sheet.ResultsFinal && newEstimates.Count > 0)
        {
            return Fail("Sonuçlar kesinleştirilmiş: tahmini ara geçiş eklenemez (yalnızca manuel geçiş, yetkili onayıyla).");
        }
        string warnings = string.Join(" | ", plan.Issues.Where(i => i.Level == IssueLevel.Warning).Select(i => i.Message));
        var a = sheet.Athlete;
        var manualItems = changes.Where(r => r.Source == DegreeSource.Manual || Corrects(r)).Select(r =>
        {
            bool auto = r.Source == DegreeSource.Estimated;
            bool correction = Corrects(r);
            return new NewManualEntry(a.Bib, a.Id, r.PointId, r.Time!.Value, correction ? ManualEntryKind.Correction : ManualEntryKind.Entry,
                (int)(auto ? ManualInputMode.Recalculated : ManualInputMode.GunDegree), RaceDegree.Text(r.Time!.Value - official), official,
                auto ? "Otomatik yeniden hesaplama (Manuel Derece Ekle)" : source, reason, approvedBy, correction ? r.Current : null, warnings);
        }).ToList();
        var rows = plan.Rows;
        DateTime AnchorTime(int index, bool previous) => index >= 0 && rows[index].Time is DateTime t ? t : previous ? plan.Start ?? official : plan.Finish ?? official;
        int AnchorPoint(int index) => index >= 0 ? rows[index].PointId : 0;
        var estimates = newEstimates.Select(r => new NewEstimate(a.Id, sheet.Race.Id, r.PointId, r.Time!.Value,
            r.Current is null ? "Manuel Derece Ekle — metre oranı" : "Manuel Derece Ekle — etap oranı korunarak yeniden hesaplandı",
            AnchorPoint(r.PrevAnchor), AnchorTime(r.PrevAnchor, true), AnchorPoint(r.NextAnchor), AnchorTime(r.NextAnchor, false), reason)).ToList();
        // Yenilenen noktalardaki eski etkin tahminler "yenilendi" olur; bu işlem geri alınınca yeniden etkin olur.
        var renewedPoints = changes.Select(r => r.PointId).ToHashSet();
        var supersede = Db.GetEstimates(activeOnly: true).Where(e => e.AthleteId == a.Id && renewedPoints.Contains(e.PointId)).Select(e => e.Id).ToList();
        int manualCount = changes.Count(r => r.Source == DegreeSource.Manual);
        int autoCorrections = corrections.Count(r => r.Source == DegreeSource.Estimated);
        string summary = $"{a.Bib} {a.DisplayName}: " +
                         string.Join(", ", changes.Where(r => r.Source == DegreeSource.Manual).Select(r => $"{r.Name} {RaceDegree.Text(r.Time!.Value - official)}")) +
                         (autoCorrections > 0 ? $"{(manualCount > 0 ? "; " : "")}{autoCorrections} otomatik yeniden hesaplanan derece" : "") +
                         (estimates.Count > 0 ? $"{(manualCount + autoCorrections > 0 ? "; " : "")}{estimates.Count} tahmini ara geçiş" : "");
        var (op, _) = Db.AddManualEntries(CurrentUser, "Manuel Derece Ekle", "manual", summary, manualItems, estimates, supersede);
        lock (_applyGate)
        {
            foreach (var m in manualItems)
            {
                if (m.Kind == ManualEntryKind.Correction) Engine.SetOverride(m.AthleteId, m.PointId, m.Time);
                else Engine.ApplyManual(m.Bib, m.PointId, m.Time);
            }
        }
        _log.Info($"MANUEL DERECE EKLE işlem #{op}: {summary}. Kaynak: {(source.Length == 0 ? "—" : source)}. Neden: {reason}. Kaydeden: {CurrentUser}" +
                  (approvedBy.Length > 0 ? $", onaylayan yetkili: {approvedBy}" : "") + (warnings.Length > 0 ? $". Onaylanan uyarılar: {warnings}" : "") +
                  $". {manualCount} manuel, {corrections.Count} düzeltme kaydı ({autoCorrections} otomatik), {estimates.Count} tahmini ara geçiş (motora verilmez). " +
                  "Ham reader kayıtları ve resmi start değişmedi.");
        RecalculateNow();
        Assistant.CheckRealData();
        Assistant.NotifyEstimatesChanged();
        ManualPassesChanged?.Invoke();
        UndoChanged?.Invoke();
        return new ManualSaveResult(true, op, plan.Issues,
            $"İşlem #{op} kaydedildi: {manualCount} manuel derece, {autoCorrections} otomatik yeniden hesaplanan derece, {estimates.Count} tahmini ara geçiş. " +
            "Sonuçlar güncellendi.");

        static ManualSaveResult Fail(string message) => new(false, 0, [new ManualPassIssue(-1, IssueLevel.Error, "request", message)], message);
    }
}
