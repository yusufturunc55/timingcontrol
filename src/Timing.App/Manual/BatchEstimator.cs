using System.Globalization;
using Timing.Racing;
using Timing.Storage;

namespace Timing.App.Manual;

/// <summary>Revizyon 34: toplu derece hesaplama isteği (Toplu Derece Hesaplama ekranı ya da YBT Asistan).</summary>
/// <param name="BibFrom">İsteğe bağlı göğüs no aralığı başı (boş = sınır yok).</param>
/// <param name="FaultFrom">İsteğe bağlı arıza başlangıcı: tahmin bu aralığın dışında kalırsa üretilmez.</param>
/// <param name="Reason">Hesaplama nedeni (zorunlu; her tahmine yazılır).</param>
/// <param name="AwardProtection">Ödül koruması (varsayılan açık). Kapatmak için ödül kuralları tanımlı olmalı ve yetkili onayı gerekir.</param>
public sealed record BatchRequest(int RaceId, int PointId, string BibFrom, string BibTo, DateTime? FaultFrom, DateTime? FaultTo, string Reason,
    bool AwardProtection = true, string ProtectionOffApprovedBy = "", string Command = "Toplu Derece Hesaplama");

public enum BatchRowState
{
    /// <summary>Hesaplanabilir: onayla tahmini geçiş oluşturulur.</summary>
    Computable = 0,
    /// <summary>Ödül koruması: toplu işlem dışında, manuel incelenir (DNS / DNF / DSQ yapılmaz, sıralamadan çıkarılmaz).</summary>
    AwardProtected = 1,
    /// <summary>Yetersiz veri: önceki / sonraki gerçek ölçüm ya da metre yok, sıra hatalı vb. Derece üretilmez.</summary>
    Insufficient = 2,
}

/// <summary>Önizleme satırı (eksik geçişi olan bir sporcu).</summary>
public sealed record BatchRow(Athlete Athlete, AthleteResult Result, BatchRowState State, DateTime? Estimate, CourseSlot? Prev, CourseSlot? Next,
    string Note, AwardRisk? Risk, IReadOnlyList<string> MissingPoints, int? GenderRank);

/// <summary>
/// Toplu işlem analizi / önizlemesi (Revizyon 35). Analiz yalnızca okur; ödül kuralı, neden ya da kesinleşmiş sonuç analizi ENGELLEMEZ,
/// yalnızca uygulamayı engeller (<see cref="ApplyBlocker"/>). <see cref="AnalysisError"/> doluysa analiz yapılamamıştır (satır yok).
/// Sayaçlar tekildir: her sporcu tek grupta (Toplam = Geçişi mevcut + Tahmini mevcut + Eksik + Değerlendirilemeyen; Eksik = Hesaplanabilir + Ödül + Hesaplanamayan).
/// </summary>
public sealed class BatchPreview
{
    public required BatchRequest Request { get; init; }
    public required string RaceName { get; init; }
    public required string PointName { get; init; }
    public required IReadOnlyList<BatchRow> Rows { get; init; }
    /// <summary>Analiz yapılamadı (mesafe / nokta yok, nokta parkurda değil, Start / Finish, geçersiz arıza aralığı, teknik hata).</summary>
    public string? AnalysisError { get; init; }
    /// <summary>Analiz yapıldı ama uygulama engelli (ödül kuralı tanımsız, koruma onaysız kapatıldı, sonuç kesinleşmiş, salt okunur).</summary>
    public string? ApplyBlocker { get; init; }
    /// <summary>Geriye uyumluluk: analiz hatası ya da uygulama engeli.</summary>
    public string? Blocker => AnalysisError ?? ApplyBlocker;
    public AwardRules? Rules { get; init; }
    /// <summary>Ödül kuralı tanımsız: ödül adayları belirlenemedi (analiz yapıldı, uygulama engelli).</summary>
    public bool RulesMissing => AnalysisError is null && Rules is null;
    public DateTime CreatedAt { get; init; } = DateTime.Now;

    /// <summary>Mesafedeki (göğüs no aralığındaki) kayıtlı sporcu.</summary>
    public int Total { get; init; }
    /// <summary>Noktada gerçek ya da onaylı manuel geçişi olan.</summary>
    public int Passed { get; init; }
    /// <summary>Bunların manuel / düzeltilmiş olanları (bilgi).</summary>
    public int PassedManual { get; init; }
    /// <summary>Noktada etkin tahmini geçişi olan (üzerine yazılmaz).</summary>
    public int AlreadyEstimated { get; init; }
    /// <summary>Noktada ve sonrasında geçişi yok: başlamamış, koşuda ya da yarışı bırakmış — henüz değerlendirilemez.</summary>
    public int Pending { get; init; }
    /// <summary>Mesafede herhangi bir geçişi olan sporcu (0 ise yarış verileri işlenmemiş).</summary>
    public int WithAnyPass { get; init; }

    public int MissingTotal => Rows.Count;
    public int Computable => Rows.Count(r => r.State == BatchRowState.Computable);
    public int Protected => Rows.Count(r => r.State == BatchRowState.AwardProtected);
    public int Insufficient => Rows.Count(r => r.State == BatchRowState.Insufficient);
    /// <summary>Oluşturulacak toplam tahmini geçiş (sporcu başına bir nokta).</summary>
    public int EstimatesToCreate => Computable;
    public bool ReasonMissing => string.IsNullOrWhiteSpace(Request.Reason);
    public bool CanApply => AnalysisError is null && ApplyBlocker is null && !ReasonMissing && Computable > 0;

    /// <summary>Hesaplanacak listesi boşsa nedeni (kullanıcıya açıkça); dolu ise null.</summary>
    public string? EmptyReason
    {
        get
        {
            if (AnalysisError is { } e) return e;
            if (Computable > 0) return null;
            bool ranged = Request.BibFrom.Trim().Length + Request.BibTo.Trim().Length > 0;
            if (Total == 0) return ranged ? "Göğüs numarası aralığında bu mesafeye ait sporcu bulunamadı." : "Seçilen mesafede kayıtlı sporcu yok.";
            if (WithAnyPass == 0) return "Yarış verileri henüz işlenmemiş: bu mesafede hiçbir sporcunun geçişi yok.";
            if (MissingTotal == 0) return AlreadyEstimated > 0
                ? $"Seçilen kontrol noktasında eksik geçiş bulunamadı ({AlreadyEstimated:N0} sporcunun tahmini geçişi zaten var)."
                : "Seçilen kontrol noktasında eksik geçiş bulunamadı.";
            if (Rows.Where(r => r.State == BatchRowState.Insufficient).Any(r => r.Note.Contains("metre", StringComparison.OrdinalIgnoreCase)) && Insufficient == MissingTotal)
            {
                return "Kontrol noktalarının metre bilgileri eksik: tahmin hesaplanamaz (Mesafe Düzenle'de km girin).";
            }
            if (Insufficient > 0 && Protected == 0) return "Eksik geçişlerin hiçbiri hesaplanamadı: önceki veya sonraki gerçek geçişler eksik (nedenler \"Hesaplanamayan\" sekmesinde).";
            if (Protected > 0) return "Eksik geçişi olan sporcuların tümü ödül koruması nedeniyle hariç ya da hesaplanamıyor (\"Ödül adayları\" ve \"Hesaplanamayan\" sekmeleri).";
            return "Hesaplanabilir eksik geçiş yok.";
        }
    }

    public string Summary => AnalysisError is not null
        ? $"{RaceName} / {PointName}: analiz yapılamadı — {AnalysisError}"
        : $"{RaceName} / {PointName}: {Total:N0} sporcu — geçişi mevcut {Passed:N0}, tahmini mevcut {AlreadyEstimated:N0}, eksik geçişi bulunan {MissingTotal:N0} " +
          $"(hesaplanabilir {Computable:N0}, ödül koruması nedeniyle hariç {Protected:N0}, yetersiz veri nedeniyle hesaplanamayan {Insufficient:N0}), " +
          $"henüz değerlendirilemeyen {Pending:N0}; oluşturulacak tahmini geçiş {EstimatesToCreate:N0}." +
          (RulesMissing ? " Ödül kuralları tanımlanmamış: ödül adayları belirlenemedi." : "");
}


public sealed record BatchApplyResult(bool Applied, long OperationId, int Added, BatchPreview Fresh, string Message);

/// <summary>
/// Revizyon 34: toplu eksik ara geçiş hesaplama — Revizyon 26 doğrusal interpolasyonu (metre oranı, sporcunun kendi parkuru ve kendi
/// GERÇEK reader geçişleri) + ödül koruması + önizleme / onay. Ekran ve YBT Asistan aynı motoru kullanır.
/// <list type="bullet">
/// <item>Yalnızca mesafenin parkurundaki kontrol noktası (TP rolü). Start ve Finish tahminle oluşturulmaz; parkurda olmayan nokta eksik sayılmaz.</item>
/// <item>Eksik = noktada gerçek / onaylı manuel geçiş ve etkin tahmin yok, sonraki bir noktada geçişi var (sporcu noktayı geçmiş).</item>
/// <item>Önceki ve sonraki gerçek ölçüm yoksa, metre eksikse, sıra hatalıysa ya da tahmin arıza aralığının dışındaysa derece üretilmez.</item>
/// <item>Mevcut gerçek, manuel ya da tahmini geçişin üzerine yazılmaz. Tahmin sonuca, Gun / Mat Time'a ve sayaçlara girmez.</item>
/// <item>Ödül kuralları tanımlanmamışsa analiz yapılır ama tahmin kaydedilmez (Revizyon 35); koruma varsayılan açıktır.</item>
/// <item>Hesaplama nedeni yalnızca uygulamada zorunludur; analiz nedensiz yapılır (Revizyon 35).</item>
/// </list>
/// </summary>
public sealed class BatchEstimator(EventRuntime rt)
{
    /// <summary>Revizyon 34 adı; <see cref="Analyze"/> ile aynı.</summary>
    public BatchPreview Preview(BatchRequest req) => Analyze(req);

    /// <summary>
    /// Revizyon 35: otomatik analiz (yalnızca okur, hiçbir şey yazmaz). Mesafe ve nokta geçerliyse ödül kuralı / neden / kesinleşmiş sonuç
    /// durumundan BAĞIMSIZ olarak tüm sporcular sınıflandırılır; bunlar yalnızca <see cref="BatchPreview.ApplyBlocker"/> olur. Teknik hata
    /// <see cref="BatchPreview.AnalysisError"/> olarak döner (sessizce boş sonuç verilmez) ve günlüğe yazılır.
    /// </summary>
    public BatchPreview Analyze(BatchRequest req)
    {
        var race = rt.Engine.Races.FirstOrDefault(r => r.Id == req.RaceId);
        var point = rt.Engine.Points.FirstOrDefault(p => p.Id == req.PointId);
        BatchPreview Error(string why) => new()
        {
            Request = req, RaceName = race?.Name ?? "?", PointName = point?.Name ?? "?", Rows = [], AnalysisError = why,
        };
        if (race is null) return Error("Mesafe bulunamadı.");
        if (point is null) return Error("Kontrol noktası bulunamadı.");
        try
        {
            return AnalyzeCore(req, race, point, Error);
        }
        catch (Exception ex)
        {
            rt.LogError($"Toplu derece analizi başarısız ({race.Name} / {point.Name})", ex);
            return Error("Analiz sırasında teknik hata oluştu: " + ex.Message + " (ayrıntı günlükte).");
        }
    }

    private BatchPreview AnalyzeCore(BatchRequest req, Race race, TimingPoint point, Func<string, BatchPreview> error)
    {
        var layout = rt.Engine.GetCourseSlots(race.Id);
        int idx = -1;
        for (int i = 0; i < layout.Count; i++)
        {
            if (layout[i].Point.Id == point.Id) idx = i;
        }
        if (idx < 0) return error($"\"{point.Name}\" {race.Name} parkurunda tanımlı değil; bu mesafenin sporcuları için eksik sayılmaz.");
        if (layout[idx].Role != PointKind.Checkpoint) return error("Start ve Finish zamanları toplu tahmin yöntemiyle oluşturulmaz; yalnızca ara kontrol noktaları.");
        if ((req.FaultFrom is null) != (req.FaultTo is null)) return error("Arıza aralığı için başlangıç ve bitiş birlikte girilmeli (ya da ikisi de boş).");
        if (req.FaultFrom is DateTime ff && req.FaultTo is DateTime ft && ft <= ff) return error("Arıza bitiş zamanı başlangıçtan sonra olmalı.");
        var metres = rt.CourseMetres(race.Id);

        // Uygulama engelleri (analizi durdurmaz).
        var rules = rt.GetAwardRules(race.Id);
        string? applyBlocker =
            rt.ReadOnly ? "Yarış salt okunur açık; değişiklik yapılamaz."
            : rules is null ? $"{race.Name} için ödül kuralları tanımlanmamış: ödül koruması doğrulanamadığı için tahmin kaydedilemez. \"Ödül Kuralları…\" ile tanımlayın (ödül yoksa 0)."
            : !req.AwardProtection && string.IsNullOrWhiteSpace(req.ProtectionOffApprovedBy) ? "Ödül koruması kapatılamaz: yetkili onayı (onaylayan yetkilinin adı) gerekli."
            : rt.ResultsFinal ? "Sonuçlar kesinleştirilmiş: toplu tahmin uygulanmaz (önce kesinleştirmeyi kaldırın)."
            : null;

        var evaluation = rules is null ? null : AwardGuard.Evaluate(rt.Engine, rules);
        var genderRanks = evaluation?.GenderRank ?? AwardGuard.Evaluate(rt.Engine, new AwardRules(race.Id, 0, 0, 0, 0, 0, 0)).GenderRank;
        var active = rt.Db.GetEstimates(activeOnly: true).Select(e => (e.AthleteId, e.PointId)).ToHashSet();
        var unreliable = rt.Assistant.UnreliablePoints();
        (DateTime, DateTime)? window = req.FaultFrom is DateTime a0 && req.FaultTo is DateTime b0 ? (a0, b0) : null;
        var rows = new List<BatchRow>();
        int total = 0, passed = 0, passedManual = 0, estimated = 0, pending = 0, withAny = 0;
        foreach (var a in rt.Engine.Athletes.Where(x => x.RaceId == race.Id && !x.IsUnregistered && InBibRange(x.Bib, req.BibFrom, req.BibTo)))
        {
            total++;
            var r = rt.Engine.GetResult(a.Id);
            var times = r?.CourseTimes;
            if (times is not null && times.Any(t => t is not null)) withAny++;
            if (r is null || times is null || idx >= times.Length)
            {
                pending++;
                continue;
            }
            if (times[idx] is not null)
            {
                passed++;
                if (r.CourseManual is { } cm && idx < cm.Length && cm[idx]) passedManual++;
                continue;
            }
            if (active.Contains((a.Id, point.Id)))
            {
                estimated++;                                                               // tahmini geçiş var: üzerine yazılmaz
                continue;
            }
            if (!times.Skip(idx + 1).Any(t => t is not null))
            {
                pending++;                                                                 // noktayı henüz geçmemiş (ya da başlamamış / bırakmış)
                continue;
            }
            var missing = new List<string>();
            for (int k = 0; k < layout.Count && k < times.Length; k++)
            {
                if (layout[k].Role == PointKind.Checkpoint && times[k] is null && times.Skip(k + 1).Any(t => t is not null)) missing.Add(layout[k].Point.Name);
            }
            int? gr = genderRanks.TryGetValue(a.Id, out int g) ? g : null;
            if (req.AwardProtection && evaluation is not null && evaluation.Protected.TryGetValue(a.Id, out var risk))
            {
                rows.Add(new BatchRow(a, r, BatchRowState.AwardProtected, null, null, null, string.Join("; ", risk.Reasons), risk, missing, gr));
                continue;
            }
            var slots = rt.RealSlotsOf(a, layout, metres);
            var est = PassInterpolator.Estimate(slots, idx, unreliable, window);
            rows.Add(est.Ok
                ? new BatchRow(a, r, BatchRowState.Computable, est.Time, slots[est.PrevIndex], slots[est.NextIndex], "", null, missing, gr)
                : new BatchRow(a, r, BatchRowState.Insufficient, null, est.PrevIndex >= 0 ? slots[est.PrevIndex] : null,
                    est.NextIndex >= 0 ? slots[est.NextIndex] : null, est.Reason, null, missing, gr));
        }
        rows.Sort((x, y) => CompareBib(x.Athlete.Bib, y.Athlete.Bib));
        return new BatchPreview
        {
            Request = req, RaceName = race.Name, PointName = point.Name, Rows = rows, Rules = rules, ApplyBlocker = applyBlocker,
            Total = total, Passed = passed, PassedManual = passedManual, AlreadyEstimated = estimated, Pending = pending, WithAnyPass = withAny,
        };
    }

    /// <summary>
    /// Onay: güncel sonuçlar ve ödül adayları YENİDEN hesaplanır (önizlemeden bu yana gelen gerçek veri önceliklidir), yalnızca hâlâ
    /// hesaplanabilir olanlar tek veritabanı işlemiyle (tek işlem grubu, geri alınabilir) yazılır.
    /// </summary>
    public BatchApplyResult Apply(BatchRequest req, BatchPreview? shown = null) => Apply([req], shown is null ? null : [shown]);

    /// <summary>Birden çok mesafe / nokta isteği TEK işlem grubu olarak uygulanır (asistan komutu birden çok mesafeyi kapsayabilir).</summary>
    public BatchApplyResult Apply(IReadOnlyList<BatchRequest> requests, IReadOnlyList<BatchPreview>? shown = null)
    {
        if (requests.Count == 0) throw new ArgumentException("İstek yok.");
        var fresh = requests.Select(Preview).ToList();
        var first = fresh[0];
        if (fresh.FirstOrDefault(p => p.Blocker is not null) is { } blocked) return new BatchApplyResult(false, 0, 0, blocked, blocked.Blocker!);
        if (fresh.Any(p => p.ReasonMissing)) return new BatchApplyResult(false, 0, 0, first, "Hesaplama nedeni zorunludur.");
        if (fresh.Sum(p => p.Computable) == 0) return new BatchApplyResult(false, 0, 0, first, "Uygulanacak tahmin yok.");
        var items = new List<NewEstimate>();
        foreach (var p in fresh)
        {
            var req = p.Request;
            string window = req.FaultFrom is DateTime f && req.FaultTo is DateTime t ? $", arıza {f:HH\\:mm}–{t:HH\\:mm}" : "";
            string bibs = req.BibFrom.Trim().Length + req.BibTo.Trim().Length > 0 ? $", göğüs no {req.BibFrom.Trim()}–{req.BibTo.Trim()}" : "";
            string protection = req.AwardProtection ? "ödül koruması açık" : $"ödül koruması KAPALI (onaylayan yetkili: {req.ProtectionOffApprovedBy.Trim()})";
            string reason = $"{req.Reason.Trim()} — toplu derece hesaplama ({p.RaceName} / {p.PointName}{window}{bibs}; {protection})";
            items.AddRange(p.Rows.Where(r => r.State == BatchRowState.Computable).Select(r => new NewEstimate(r.Athlete.Id, req.RaceId, req.PointId,
                r.Estimate!.Value, PassInterpolator.Method, r.Prev!.Value.PointId, r.Prev.Value.Real!.Value, r.Next!.Value.PointId, r.Next.Value.Real!.Value, reason)));
        }
        string summary = string.Join(" ", fresh.Select(p => p.Summary)) + $" Neden: {first.Request.Reason.Trim()}.";
        var (op, added, skipped) = rt.Db.ApplyEstimates(EventRuntime.CurrentUser, first.Request.Command, summary, items);
        int shownComputable = shown?.Sum(p => p.Computable) ?? -1, shownProtected = shown?.Sum(p => p.Protected) ?? -1;
        int nowComputable = fresh.Sum(p => p.Computable), nowProtected = fresh.Sum(p => p.Protected), nowInsufficient = fresh.Sum(p => p.Insufficient);
        string diff = shown is not null && (shownComputable != nowComputable || shownProtected != nowProtected)
            ? $" Önizlemeden bu yana durum değişti (hesaplanabilir {shownComputable:N0} → {nowComputable:N0}, ödül koruması {shownProtected:N0} → {nowProtected:N0}); güncel duruma göre uygulandı."
            : "";
        rt.LogInfo($"Toplu derece hesaplama işlem #{op}: {added:N0} tahmini geçiş eklendi ({skipped:N0} mükerrer atlandı). {summary} Onaylayan: {EventRuntime.CurrentUser}. " +
                   "Ham okumalar, Gun / Mat Time ve sayaçlar değişmedi." + diff);
        rt.Assistant.NotifyEstimatesChanged();
        return new BatchApplyResult(true, op, added, first,
            $"İşlem #{op} uygulandı: {added:N0} tahmini geçiş oluşturuldu ({nowProtected:N0} ödül adayı ve {nowInsufficient:N0} yetersiz veri hariç).{diff} " +
            "Geçiş Süreleri'nde turuncu \"~\" ile görünür; tek işlem olarak geri alınabilir.");
    }

    /// <summary>Göğüs no aralığı: iki uç da sayıysa sayısal, değilse metin karşılaştırması. Boş uç sınır değildir.</summary>
    public static bool InBibRange(string bib, string from, string to)
    {
        from = (from ?? "").Trim();
        to = (to ?? "").Trim();
        if (from.Length > 0 && CompareBib(bib, from) < 0) return false;
        if (to.Length > 0 && CompareBib(bib, to) > 0) return false;
        return true;
    }

    public static int CompareBib(string x, string y)
    {
        bool nx = long.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out long a);
        bool ny = long.TryParse(y, NumberStyles.None, CultureInfo.InvariantCulture, out long b);
        return nx && ny ? a.CompareTo(b) : string.CompareOrdinal(x, y);
    }
}
