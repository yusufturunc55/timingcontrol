using Timing.Racing;

namespace Timing.App;

/// <summary>Mesafe parkurunun çözümlenmiş bir noktası: fiziksel zaman noktası + bu mesafedeki sırası ve km değeri.</summary>
public sealed record CourseEntry(TimingPoint Point, int SortOrder, int DistanceM);

/// <summary>
/// Mesafenin parkuru (Revizyon 10). <see cref="IsDefault"/>: mesafe için parkur henüz düzenlenmemiş; yarışın tüm noktaları
/// gösterilir (sonuç motoru da şu an tüm noktaları tüm mesafelere uygular).
/// </summary>
public sealed record CourseView(int RaceId, IReadOnlyList<CourseEntry> Points, bool IsDefault);

/// <summary>Mesafe düzenleme ekranından gelen satır (sıra = listedeki konum). PointId 0 = yeni nokta.</summary>
public sealed record CourseEditItem(int PointId, string Name, PointKind Kind, int DistanceM);

/// <summary>Mesafe kartındaki bağlantı göstergesi.</summary>
public enum RaceLinkState
{
    /// <summary>Gerekli tüm reader'lar doğrulanmış bağlantıda (yeşil).</summary>
    Online,
    /// <summary>Gerekli reader'lardan en az biri bağlı değil, bağlanıyor ya da yapılandırılmamış (kırmızı).</summary>
    Offline,
    /// <summary>Parkur noktalarına hiç reader atanmamış: bağlantı doğrulanamaz (kırmızı).</summary>
    NoReaders,
    /// <summary>Simülasyon yarışı: sanal reader'lar gerçek bağlantı gibi gösterilmez (gri).</summary>
    Simulation,
}

/// <summary>Mesafenin bağlantı durumu ve bağlı / gerekli reader sayıları.</summary>
public sealed record RaceLinkStatus(RaceLinkState State, int Online, int Total)
{
    /// <summary>Gerekli reader'ların durumlarından mesafe durumunu çıkarır. Yalnızca doğrulanmış (Connected) bağlantı online sayılır.</summary>
    public static RaceLinkStatus Evaluate(IReadOnlyCollection<(Timing.Reader.ConnectionState State, bool Configured)> required, bool simulation)
    {
        int online = required.Count(r => r.State == Timing.Reader.ConnectionState.Connected && (simulation || r.Configured));
        if (simulation) return new RaceLinkStatus(RaceLinkState.Simulation, online, required.Count);
        if (required.Count == 0) return new RaceLinkStatus(RaceLinkState.NoReaders, 0, 0);
        return new RaceLinkStatus(online == required.Count ? RaceLinkState.Online : RaceLinkState.Offline, online, required.Count);
    }
}

public sealed partial class EventRuntime
{
    /// <summary>Mesafenin parkuru. Düzenlenmemişse yarışın tüm noktaları (nokta sırası ve noktanın kendi mesafe değeriyle; Finish için mesafe uzunluğu).</summary>
    public CourseView GetCourse(int raceId)
    {
        var points = Engine.Points;
        var byId = points.ToDictionary(p => p.Id);
        var rows = Db.GetCoursePoints().Where(c => c.RaceId == raceId && byId.ContainsKey(c.PointId)).ToList();
        if (rows.Count == 0)
        {
            // Finish noktasının kendi mesafesi yoksa mesafenin uzunluğu gösterilir (ör. Marathon → 42,195 km).
            int length = Engine.Races.FirstOrDefault(r => r.Id == raceId)?.DistanceM ?? 0;
            return new CourseView(raceId, [.. points.Select((p, i) => new CourseEntry(p, i + 1,
                p.Kind == PointKind.Finish && p.DistanceM == 0 ? length : p.DistanceM))], true);
        }
        return new CourseView(raceId, [.. rows.OrderBy(c => c.SortOrder).ThenBy(c => c.PointId).Select(c => new CourseEntry(byId[c.PointId], c.SortOrder, c.DistanceM))], false);
    }

    /// <summary>Noktayı parkurunda kullanan diğer mesafelerin adları (ortak nokta uyarısı için). Varsayılan parkurlar dahil değildir.</summary>
    public IReadOnlyList<string> RacesUsingPoint(int pointId, int exceptRaceId)
    {
        var names = Engine.Races.ToDictionary(r => r.Id, r => r.Name);
        return [.. Db.GetCoursePoints().Where(c => c.PointId == pointId && c.RaceId != exceptRaceId)
            .Select(c => names.GetValueOrDefault(c.RaceId)).OfType<string>().Distinct()];
    }

    private static int KindRank(PointKind k) => k switch { PointKind.Start => 0, PointKind.Finish => 2, _ => 1 };

    /// <summary>Parkur satırlarını denetler; sorun yoksa null, varsa kullanıcıya gösterilecek açıklama.</summary>
    public string? ValidateCourse(int raceId, IReadOnlyList<CourseEditItem> items)
    {
        if (items.Count == 0) return "Parkurda en az bir nokta olmalı (ör. Start ve Finish).";
        var points = Engine.Points;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int prevRank = -1, prevKm = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            string name = it.Name.Trim();
            string row = $"{i + 1}. satır";
            if (name.Length == 0) return $"{row}: nokta adı boş olamaz.";
            if (name.Length > 40) return $"{row}: nokta adı en fazla 40 karakter olabilir.";
            if (!names.Add(name)) return $"\"{name}\" adı parkurda birden fazla kez var.";
            if (it.DistanceM < 0) return $"{row}: km değeri negatif olamaz.";
            if (it.PointId > 0)
            {
                if (points.All(p => p.Id != it.PointId)) return $"{row}: nokta bulunamadı (başka bir pencerede silinmiş olabilir).";
                if (points.FirstOrDefault(p => p.Id != it.PointId && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) is { } other
                    && items.All(x => x.PointId != other.Id))
                {
                    return $"{row}: \"{name}\" adında başka bir nokta zaten var. Aynı noktayı kullanmak için satırı silip noktayı adıyla ekleyin.";
                }
            }
            int rank = KindRank(it.Kind);
            if (rank < prevRank) return $"{row}: sıra hatalı — Start en üstte, TP noktaları ortada, Finish en altta olmalı.";
            prevRank = rank;
            if (it.DistanceM > 0)
            {
                if (it.DistanceM < prevKm) return $"{row}: km değeri önceki noktadan küçük olamaz (sıra ile km uyumlu olmalı).";
                prevKm = it.DistanceM;
            }
        }
        return null;
    }

    /// <summary>
    /// Mesafenin parkurunu kaydeder (Revizyon 10). Yeni ad verilen satır için aynı adda nokta varsa o (ortak) nokta kullanılır,
    /// yoksa yeni zaman noktası oluşturulur. Ad ya da tür değişikliği fiziksel noktaya yazılır (o noktayı kullanan tüm mesafeleri
    /// etkiler). Parkurdan çıkarılan nokta yarıştan SİLİNMEZ; reader atamaları ve ham okumalar değişmez. Tür değişirse sonuçlar
    /// ham okumalardan yeniden hesaplanır.
    /// </summary>
    public CourseView SaveCourse(int raceId, IReadOnlyList<CourseEditItem> items)
    {
        EnsureWritable();
        var race = Engine.Races.FirstOrDefault(r => r.Id == raceId) ?? throw new ArgumentException("Mesafe bulunamadı.");
        if (ValidateCourse(raceId, items) is { } error) throw new ArgumentException(error);

        var before = GetCourse(raceId);
        bool rebuild = false;
        var changes = new List<string>();
        var course = new List<CoursePoint>(items.Count);
        var current = Db.GetPoints();
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            string name = it.Name.Trim();
            TimingPoint? p = it.PointId > 0
                ? current.First(x => x.Id == it.PointId)
                : current.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (p is null)
            {
                p = Db.SavePoint(new TimingPoint(0, name, it.Kind, NewPointSortOrder(current, it.Kind), it.DistanceM));
                current = Db.GetPoints();
                changes.Add($"yeni nokta \"{name}\" ({KindLabel(it.Kind)})");
                rebuild = true;
            }
            else if (p.Name != name || p.Kind != it.Kind)
            {
                changes.Add(p.Name != name ? $"\"{p.Name}\" → \"{name}\"" : $"\"{name}\" türü {KindLabel(p.Kind)} → {KindLabel(it.Kind)}");
                p = Db.SavePoint(p with { Name = name, Kind = it.Kind });
                current = Db.GetPoints();
                rebuild = true;
            }
            course.Add(new CoursePoint(raceId, p.Id, i + 1, it.DistanceM));
        }
        Db.SaveCourse(raceId, course);

        var removed = before.IsDefault ? [] : before.Points.Where(e => course.All(c => c.PointId != e.Point.Id)).Select(e => e.Point.Name).ToList();
        if (rebuild) Rebuild();
        _log.Info($"Parkur kaydedildi: {race.Name} → {string.Join(", ", course.Select(c => current.First(p => p.Id == c.PointId).Name + (c.DistanceM > 0 ? $" ({c.DistanceM / 1000.0:0.###} km)" : "")))}" +
                  (changes.Count > 0 ? $". Nokta değişiklikleri: {string.Join("; ", changes)}" : "") +
                  (removed.Count > 0 ? $". Parkurdan çıkarılan (yarıştan silinmedi): {string.Join(", ", removed)}" : "") +
                  ". Ham okumalar ve reader atamaları değişmedi.");
        StructureChanged?.Invoke();
        return GetCourse(raceId);
    }

    /// <summary>
    /// Revizyon 12: mesafenin bağlantı durumu. Gerekli reader'lar = parkurdaki noktalara atanmış, etkin ve bu mesafeye
    /// (ya da tüm mesafelere) bağlı reader'lar (yedekler dahil). Durum reader'ların gerçek bağlantı durumundan alınır.
    /// </summary>
    public RaceLinkStatus GetRaceLinkStatus(int raceId)
    {
        var pointIds = GetCourse(raceId).Points.Select(e => e.Point.Id).ToHashSet();
        var required = Readers.Where(r => r.Config.Enabled && pointIds.Contains(r.Config.PointId) && (r.Config.RaceId == 0 || r.Config.RaceId == raceId))
            .Select(r => (r.State, Configured: !string.IsNullOrWhiteSpace(r.Config.Host) && r.Config.Port > 0)).ToList();
        return RaceLinkStatus.Evaluate(required, DataClass == Timing.Protocol.DataClass.Sim);
    }

    public static string KindLabel(PointKind kind) => kind switch { PointKind.Start => "Start", PointKind.Finish => "Finish", _ => "TP" };

    /// <summary>Yeni noktanın genel sırası: Finish en sona, diğerleri ilk Finish noktasının önüne (ara süre sütunları sıralı kalsın).</summary>
    private int NewPointSortOrder(List<TimingPoint> current, PointKind kind)
    {
        var ordered = current.OrderBy(p => p.SortOrder).ThenBy(p => p.Id).ToList();
        int firstFinish = ordered.FindIndex(p => p.Kind == PointKind.Finish);
        if (kind == PointKind.Finish || firstFinish < 0) return ordered.Count + 1;
        for (int i = 0; i < ordered.Count; i++)
        {
            int wanted = i < firstFinish ? i + 1 : i + 2;
            if (ordered[i].SortOrder != wanted) Db.SavePoint(ordered[i] with { SortOrder = wanted });
        }
        return firstFinish + 1;
    }
}
