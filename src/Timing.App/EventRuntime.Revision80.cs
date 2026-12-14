using System.Globalization;
using System.Text;
using System.Text.Json;
using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>
/// Revizyon 80: geri alma onay penceresinde gösterilen tek satır. <see cref="Current"/> = şu anki değer, <see cref="Previous"/> = geri alınca
/// dönülecek değer. Kişisel veri (e-posta / telefon) değeri YAZILMAZ, yalnızca "değişti (gizli)".
/// </summary>
public sealed record UndoPreviewItem(string Bib, string Name, string What, string Current, string Previous, bool Recalculated);

/// <summary>
/// Revizyon 80: geri alınacak işlemin önizlemesi (yalnızca okur). <see cref="UndoId"/> &gt; 0 = ana Geri Al sırasındaki kayıt (<c>undo_history</c>);
/// 0 ise <see cref="OperationId"/> doğrudan geri alınır (Manuel Derece Girişi, Toplu Derece, Asistan). <see cref="Fingerprint"/> etkilenen kayıtların
/// o anki durumudur: onayda yeniden hesaplanır, farklıysa işlem YAPILMAZ ve yeni önizleme gösterilir.
/// </summary>
public sealed record UndoPreview(long UndoId, long OperationId, string Description, DateTime AtUtc, string UserName,
    IReadOnlyList<UndoPreviewItem> Items, int Athletes, int Records, int Degrees, int Recalculated, string? Blocker, string Fingerprint)
{
    public bool CanUndo => Blocker is null;

    /// <summary>Kısa sayaç metni (pencere ve tanılama).</summary>
    public string CountText()
    {
        var parts = new List<string> { $"{Athletes} sporcu", $"{Records} kayıt" };
        if (Degrees > 0) parts.Add($"{Degrees} derece");
        if (Recalculated > 0) parts.Add($"{Recalculated} otomatik yeniden hesaplanan ara derece");
        return string.Join(" · ", parts);
    }
}

/// <summary>
/// Revizyon 80: onaylı geri alma sonucu. <see cref="Changed"/> doluysa pencere açıkken kayıtlar değişti: hiçbir şey yazılmadı, kullanıcıya
/// güncel önizleme yeniden gösterilmelidir.
/// </summary>
public sealed record UndoConfirmResult(bool Done, string Message, UndoPreview? Changed = null);

/// <summary>
/// Revizyon 80: Geri Al onay mekanizmasının servis tarafı. Önizleme veritabanına YAZMAZ (yalnızca <see cref="NextUndo"/>'nun mevcut "başka
/// ekrandan geri alınmış" işaretlemesi). Onay <see cref="ConfirmUndo"/> ile: önizleme yeniden kurulur, parmak izi / engel denetlenir, sonra mevcut
/// geri alma (<see cref="UndoLast"/> ya da <see cref="UndoPassOperation"/>) çalışır. Ham chip okumaları hiçbir yolda değişmez.
/// </summary>
public sealed partial class EventRuntime
{
    private const int PreviewItemLimit = 2000;

    /// <summary>Ana Geri Al düğmesi / Ctrl+Z'nin geri alacağı işlemin önizlemesi; geri alınacak işlem yoksa null.</summary>
    public UndoPreview? PreviewNextUndo()
    {
        var e = NextUndo();
        if (e is null) return null;
        return e.Kind switch
        {
            UndoKinds.Athletes => PreviewAthleteUndo(e),
            UndoKinds.Passes => PreviewPassUndoCore(e.OperationId!.Value, e),
            _ => new UndoPreview(e.Id, 0, e.Description, e.CreatedUtc, e.UserName, [], 0, 0, 0, 0, $"Bilinmeyen geri alma türü: {e.Kind}", e.Kind),
        };
    }

    /// <summary>Belirli manuel derece / düzeltme / tahmin işleminin (assistant_operations) geri alma önizlemesi.</summary>
    public UndoPreview PreviewPassUndo(long operationId) => PreviewPassUndoCore(operationId, null);

    /// <summary>
    /// Onaylanan önizlemeyi uygular. Önizleme yeniden kurulur: geri alınacak işlem değiştiyse ya da etkilenen kayıtlar (sporcu bilgisi, manuel
    /// geçiş, tahmin, gerçek geçiş sayısı) pencere açıkken değiştiyse HİÇBİR ŞEY YAZILMAZ ve güncel önizleme döner. Engel varsa yazılmaz.
    /// </summary>
    public UndoConfirmResult ConfirmUndo(UndoPreview shown)
    {
        EnsureWritable();
        var fresh = shown.UndoId > 0 ? PreviewNextUndo() : PreviewPassUndo(shown.OperationId);
        if (fresh is null) return new UndoConfirmResult(false, "Geri alınacak işlem artık yok; hiçbir şey değiştirilmedi.");
        if (fresh.UndoId != shown.UndoId || fresh.OperationId != shown.OperationId || fresh.Fingerprint != shown.Fingerprint)
        {
            _log.Warn($"GERİ ALMA BEKLETİLDİ: \"{shown.Description}\" — onay penceresi açıkken kayıtlar değişti; güncel bilgiler yeniden gösteriliyor. Hiçbir şey yazılmadı.");
            return new UndoConfirmResult(false, "Onay penceresi açıkken kayıtlar değişti. Güncel bilgileri kontrol edip yeniden onaylayın; hiçbir şey değiştirilmedi.", fresh);
        }
        if (fresh.Blocker is { } blocker) return new UndoConfirmResult(false, blocker);
        if (shown.UndoId > 0)
        {
            var r = UndoLast();
            return new UndoConfirmResult(r.Done, r.Message);
        }
        var p = UndoPassOperation(shown.OperationId);
        UndoChanged?.Invoke();
        return new UndoConfirmResult(true, p.Message);
    }

    // ===================================================================== sporcu işlemleri

    private UndoPreview PreviewAthleteUndo(UndoEntry e)
    {
        var changes = ReadAthleteUndo(e.Payload);
        var current = Engine.Athletes.ToDictionary(a => a.Id);
        var items = new List<UndoPreviewItem>();
        foreach (var c in changes)
        {
            int id = c.After?.Id ?? c.Before!.Id;
            current.TryGetValue(id, out var now);
            var shownAthlete = now ?? c.After ?? c.Before!;
            string bib = shownAthlete.Bib, name = shownAthlete.DisplayName;
            if (c.Before is null)
            {
                items.Add(new UndoPreviewItem(bib, name, "Sporcu kaydı", "Kayıtlı (bu işlemle eklendi)", "Kayıt kaldırılacak", false));
                continue;
            }
            if (c.After is null)
            {
                items.Add(new UndoPreviewItem(c.Before.Bib, c.Before.DisplayName, "Sporcu kaydı", "Silinmiş", "Kayıt geri gelecek", false));
                continue;
            }
            var fields = AthleteFieldChanges(now ?? c.After, c.Before);
            if (fields.Count == 0) items.Add(new UndoPreviewItem(bib, name, "Sporcu kaydı", "—", "—", false));
            foreach (var (what, cur, prev) in fields) items.Add(new UndoPreviewItem(bib, name, what, cur, prev, false));
        }
        string? blocker = AthleteUndoConflict(e, changes);
        var touched = changes.Select(c => c.After?.Id ?? c.Before!.Id).Distinct().ToList();
        var sb = new StringBuilder("A|").Append(e.Id).Append('|');
        foreach (int id in touched.Order())
        {
            sb.Append(id).Append('=').Append(current.TryGetValue(id, out var a) ? JsonSerializer.Serialize(a, UndoJson) : "-").Append(';');
        }
        sb.Append('|').Append(blocker);
        return new UndoPreview(e.Id, 0, e.Description, e.CreatedUtc, e.UserName, Limit(items), touched.Count, changes.Count, 0, 0, blocker,
            Hash(sb.ToString()));
    }

    /// <summary>
    /// Sporcu geri almasını engelleyen durum (sporcu bu işlemden sonra değişti ya da geri yüklenecek göğüs no / chip başka sporcuda); yoksa null.
    /// <see cref="UndoLast"/> ile aynı kural (tek kaynak).
    /// </summary>
    private string? AthleteUndoConflict(UndoEntry e, IReadOnlyList<AthleteChange> changes)
    {
        var current = Engine.Athletes.ToDictionary(a => a.Id);
        var conflicts = new List<string>();
        foreach (var c in changes)
        {
            int id = c.After?.Id ?? c.Before!.Id;
            current.TryGetValue(id, out var now);
            if (c.After is not null && now != c.After) conflicts.Add(c.After.Bib);
            else if (c.After is null && now is not null) conflicts.Add(now.Bib);
        }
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
        if (conflicts.Count == 0) return null;
        var distinct = conflicts.Distinct().ToList();
        string list = string.Join(", ", distinct.Take(8)) + (distinct.Count > 8 ? ", …" : "");
        return $"Geri alınamadı: \"{e.Description}\" — sporcu kaydı bu işlemden sonra değişmiş ya da göğüs no / chip başka sporcuda (göğüs no {list}). " +
               "Sonraki değişikliklerin üzerine yazılmadı; hiçbir şey değiştirilmedi.";
    }

    /// <summary>Alan bazında şu anki / geri yüklenecek değerler. E-posta ve telefon değerleri gösterilmez (kişisel veri).</summary>
    private List<(string What, string Current, string Previous)> AthleteFieldChanges(Athlete now, Athlete before)
    {
        var list = new List<(string, string, string)>();
        void Add(string what, string cur, string prev)
        {
            if (!string.Equals(cur, prev, StringComparison.Ordinal)) list.Add((what, Show(cur), Show(prev)));
        }
        Add("Durum", StatusName(now.StatusOverride), StatusName(before.StatusOverride));
        Add("Göğüs no", now.Bib, before.Bib);
        Add("Chip", now.ChipId, before.ChipId);
        Add("Ad", now.FirstName, before.FirstName);
        Add("Soyad", now.LastName, before.LastName);
        Add("Ülke", now.Country, before.Country);
        Add("Kulüp", now.Club, before.Club);
        Add("Cinsiyet", now.Gender, before.Gender);
        Add("Kategori", now.AgeCategory, before.AgeCategory);
        Add("Mesafe", RaceName(now.RaceId), RaceName(before.RaceId));
        Add("Yarış grubu", now.GroupId.ToString(CultureInfo.InvariantCulture), before.GroupId.ToString(CultureInfo.InvariantCulture));
        Add("Şehir", now.City, before.City);
        Add("İlçe", now.Town, before.Town);
        if (!string.Equals(now.Email, before.Email, StringComparison.Ordinal)) list.Add(("E-posta", "değişti (gizli)", "önceki değer (gizli)"));
        if (!string.Equals(now.Phone, before.Phone, StringComparison.Ordinal)) list.Add(("Telefon", "değişti (gizli)", "önceki değer (gizli)"));
        if (now.Extra != before.Extra || now.BirthDate != before.BirthDate) list.Add(("Ek bilgi", "değişti", "önceki hali"));
        return list;

        static string Show(string s) => s.Length == 0 ? "boş" : s;
        string RaceName(int id) => id == 0 ? "" : Engine.Races.FirstOrDefault(r => r.Id == id)?.Name ?? "#" + id.ToString(CultureInfo.InvariantCulture);
    }

    // ===================================================================== manuel derece / düzeltme / tahmin işlemleri

    private UndoPreview PreviewPassUndoCore(long operationId, UndoEntry? entry)
    {
        long undoId = entry?.Id ?? 0;
        var op = Db.GetAssistantOperations().FirstOrDefault(o => o.Id == operationId);
        if (op is null)
        {
            return new UndoPreview(undoId, operationId, entry?.Description ?? $"İşlem #{operationId}", entry?.CreatedUtc ?? DateTime.UtcNow, entry?.UserName ?? "",
                [], 0, 0, 0, 0, $"İşlem #{operationId} bulunamadı.", "P|missing|" + operationId.ToString(CultureInfo.InvariantCulture));
        }
        string description = entry?.Description ?? $"{OperationTitle(op)}: {op.Summary}";
        var manual = Db.GetManualEntriesOf(operationId).Where(m => !m.Cancelled).ToList();
        var estimates = Db.GetEstimates(activeOnly: false);
        var active = estimates.Where(x => x.OperationId == operationId && x.Status == EstimateStatus.Active).ToList();
        string renewed = EventDatabase.RenewedNote(operationId);
        var restored = estimates.Where(x => x.Status == EstimateStatus.Superseded && x.StatusNote == renewed).ToList();
        bool autoEstimates = string.Equals(op.Command, "Manuel Derece Ekle", StringComparison.Ordinal);
        var points = Engine.Points.ToDictionary(p => p.Id);
        var pointOrder = Engine.Points.Select((p, i) => (p.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var byId = Engine.Athletes.ToDictionary(a => a.Id);

        var items = new List<(int AthleteId, int Order, UndoPreviewItem Item)>();
        foreach (var m in manual)
        {
            var a = Engine.FindByBib(m.Bib) ?? (byId.TryGetValue(m.AthleteId, out var x) ? x : null);
            int aid = a?.Id ?? m.AthleteId;
            bool recalc = m.InputMode == (int)ManualInputMode.Recalculated;
            string kind = m.Kind == ManualEntryKind.Correction ? (recalc ? "otomatik düzeltme" : "düzeltme") : "manuel geçiş";
            string previous = m.Kind == ManualEntryKind.Correction
                ? m.ReplacedTime is DateTime old ? Degree(aid, old) + " (gerçek ölçüm)" : "ölçüm"
                : restored.FirstOrDefault(r => r.AthleteId == aid && r.PointId == m.PointId) is { } prevEst ? "~" + Degree(aid, prevEst.Time) + " (önceki tahmin)" : "geçiş yok";
            items.Add((aid, Order(m.PointId), new UndoPreviewItem(a?.Bib ?? m.Bib, a?.DisplayName ?? "", $"{PointName(m.PointId)} · {kind}", Degree(aid, m.Time),
                previous, recalc)));
        }
        foreach (var est in active)
        {
            byId.TryGetValue(est.AthleteId, out var a);
            string previous = restored.FirstOrDefault(r => r.AthleteId == est.AthleteId && r.PointId == est.PointId) is { } prevEst
                ? "~" + Degree(est.AthleteId, prevEst.Time) + " (önceki tahmin)" : "tahmin yok";
            string kind = autoEstimates ? "otomatik ara derece" : "tahmini geçiş";
            items.Add((est.AthleteId, Order(est.PointId), new UndoPreviewItem(a?.Bib ?? "", a?.DisplayName ?? "", $"{PointName(est.PointId)} · {kind}",
                "~" + Degree(est.AthleteId, est.Time), previous, autoEstimates)));
        }
        // Önceki tahmini geri gelen ama bu işlemde yeni değeri olmayan nokta (nadir): yine de gösterilir.
        foreach (var r in restored.Where(r => !manual.Any(m => m.PointId == r.PointId && (Engine.FindByBib(m.Bib)?.Id ?? m.AthleteId) == r.AthleteId) &&
                                              !active.Any(x => x.AthleteId == r.AthleteId && x.PointId == r.PointId)))
        {
            byId.TryGetValue(r.AthleteId, out var a);
            items.Add((r.AthleteId, Order(r.PointId), new UndoPreviewItem(a?.Bib ?? "", a?.DisplayName ?? "", $"{PointName(r.PointId)} · önceki tahmin",
                "—", "~" + Degree(r.AthleteId, r.Time) + " (önceki tahmin)", false)));
        }
        var ordered = items.OrderBy(i => byId.TryGetValue(i.AthleteId, out var a) ? a.Bib : "", StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Order)
            .Select(i => i.Item).ToList();
        var athletes = items.Select(i => i.AthleteId).Distinct().ToList();

        string? blocker = op.Undone ? $"İşlem #{operationId} zaten geri alınmış; hiçbir şey değiştirilmedi." : null;
        if (blocker is null && ordered.Count == 0) blocker = $"İşlem #{operationId} içinde geri alınacak etkin kayıt kalmadı (kayıtlar gerçek veriyle değiştirilmiş ya da iptal edilmiş).";
        var sb = new StringBuilder("P|").Append(operationId).Append('|').Append(op.Undone).Append("|m:");
        foreach (var m in manual.OrderBy(m => m.ManualId)) sb.Append(m.ManualId).Append(',');
        sb.Append("|e:");
        foreach (var x in active) sb.Append(x.Id).Append(',');
        sb.Append("|r:");
        foreach (var x in restored) sb.Append(x.Id).Append(',');
        sb.Append("|g:");
        foreach (int aid in athletes.Order())
        {
            // Yeni gerçek veri (okuma) gelmesi: sporcunun gerçek geçiş / okuma sayısı.
            var crossings = Engine.GetCrossings(aid);
            sb.Append(aid).Append('=').Append(crossings.Count).Append('/').Append(crossings.Sum(c => c.RealReads)).Append(';');
        }
        return new UndoPreview(undoId, operationId, description, entry?.CreatedUtc ?? op.CreatedUtc, entry?.UserName ?? op.UserName, Limit(ordered),
            athletes.Count, manual.Count + active.Count, ordered.Count, ordered.Count(i => i.Recalculated), blocker, Hash(sb.ToString()));

        string PointName(int id) => points.TryGetValue(id, out var p) ? PointRoleName(p) : "#" + id.ToString(CultureInfo.InvariantCulture);
        int Order(int id) => pointOrder.TryGetValue(id, out int i) ? i : int.MaxValue;
    }

    private static string OperationTitle(AssistantOperation op) => op.Kind switch
    {
        "correction" => "Manuel derece düzeltme",
        "manual" => op.Command.Length > 0 ? op.Command : "Manuel derece",
        "estimate" => "Toplu derece / tahmini geçiş",
        _ => op.Command.Length > 0 ? op.Command : op.Kind,
    };

    /// <summary>Derece metni resmi starttan (Gun); resmi start yoksa saat (sahte derece üretilmez).</summary>
    private string Degree(int athleteId, DateTime time) =>
        Engine.GetOfficialStart(athleteId) is DateTime g ? RaceDegree.Text(time - g) : TimeFormat.Clock(time) + " (saat)";

    private static IReadOnlyList<UndoPreviewItem> Limit(List<UndoPreviewItem> items) => items.Count <= PreviewItemLimit ? items : items.Take(PreviewItemLimit).ToList();

    private static string Hash(string text) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
