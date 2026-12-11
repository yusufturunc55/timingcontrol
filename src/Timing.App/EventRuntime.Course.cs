using Timing.Racing;

namespace Timing.App;

/// <summary>Mesafe parkurunun çözümlenmiş bir noktası: fiziksel zaman noktası + bu mesafedeki sırası ve km değeri.</summary>
public sealed record CourseEntry(TimingPoint Point, int SortOrder, double DistanceM);

/// <summary>
/// Mesafenin parkuru (Revizyon 10). <see cref="IsDefault"/>: mesafe için parkur henüz düzenlenmemiş; yarışın noktalarından bu
/// mesafeye ait olanlar gösterilir (Revizyon 27: <see cref="RaceEngine.InDefaultCourse"/> — sonuç motoruyla aynı kural).
/// </summary>
public sealed record CourseView(int RaceId, IReadOnlyList<CourseEntry> Points, bool IsDefault);

/// <summary>Mesafe düzenleme ekranından gelen satır (sıra = listedeki konum). PointId 0 = yeni nokta.</summary>
public sealed record CourseEditItem(int PointId, string Name, PointKind Kind, double DistanceM);

/// <summary>Mesafe kartındaki bağlantı göstergesi.</summary>
public enum RaceLinkState
{
    /// <summary>Gerekli tüm reader'lar doğrulanmış bağlantıda (yeşil).</summary>
    Online,
    /// <summary>Gerekli reader'lardan en az biri bağlı değil, bağlanıyor ya da yapılandırılmamış (siyah).</summary>
    Offline,
    /// <summary>Parkur noktalarına hiç reader atanmamış: bağlantı doğrulanamaz (siyah).</summary>
    NoReaders,
    /// <summary>Simülasyon yarışı: sanal reader'lar gerçek bağlantı gibi gösterilmez (kırmızı).</summary>
    Simulation,
    /// <summary>Revizyon 55: hepsi bağlı ama en az birinin saati referansla doğrulanmadı / tolerans dışında (kırmızı).</summary>
    ClockUnverified,
}

/// <summary>Mesafenin bağlantı durumu ve bağlı / gerekli reader sayıları.</summary>
public sealed record RaceLinkStatus(RaceLinkState State, int Online, int Total)
{
    /// <summary>Revizyon 71: READER RENK STANDARDI rengi (en kötü reader).</summary>
    public ReaderLightColor Light { get; init; }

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
            double length = Engine.Races.FirstOrDefault(r => r.Id == raceId)?.DistanceM ?? 0;
            // Revizyon 27: motorla aynı kural — km'si mesafeden uzun ara nokta (başka mesafenin noktası) bu mesafeye ait sayılmaz.
            // Revizyon 31: varsayılan parkurda yalnızca ana Finish (ek Finish ölçüm noktaları kendiliğinden eklenmez; motorla aynı kural).
            int mainFinish = MainFinish?.Id ?? 0;
            return new CourseView(raceId, [.. points.OrderBy(p => p.SortOrder).ThenBy(p => p.Id)
                .Where(p => RaceEngine.InDefaultCourse(p, length) && (p.Kind != PointKind.Finish || p.Id == mainFinish)).Select((p, i) => new CourseEntry(p, i + 1,
                p.Kind == PointKind.Finish && p.DistanceM == 0 ? length : p.DistanceM))], true);
        }
        return new CourseView(raceId, [.. rows.OrderBy(c => c.SortOrder).ThenBy(c => c.PointId).Select(c => new CourseEntry(byId[c.PointId], c.SortOrder, c.DistanceM))], false);
    }

    /// <summary>
    /// Noktayı parkurunda kullanan diğer mesafelerin adları (ortak nokta uyarısı için). <paramref name="includeDefault"/>: parkuru hiç
    /// kaydedilmemiş (tüm noktaları kullanan) eski mesafeler de sayılır.
    /// </summary>
    public IReadOnlyList<string> RacesUsingPoint(int pointId, int exceptRaceId, bool includeDefault = false)
    {
        var rows = Db.GetCoursePoints();
        var withCourse = rows.Select(c => c.RaceId).ToHashSet();
        return [.. Engine.Races.Where(r => r.Id != exceptRaceId
                && (rows.Any(c => c.RaceId == r.Id && c.PointId == pointId) || (includeDefault && !withCourse.Contains(r.Id))))
            .Select(r => r.Name).Distinct()];
    }

    /// <summary>
    /// Revizyon 16: seçim listelerinde nokta etiketi — farklı mesafelerde aynı adlı Start / TP olabileceğinden kullanıldığı mesafeler
    /// parantez içinde yazılır (ör. "Start (5K)", "Köprü (10K, 21K)"). Finish ortak ana noktadır; yalnızca adı.
    /// </summary>
    public string PointLabel(TimingPoint p)
    {
        if (p.Kind == PointKind.Finish) return p.Name;
        var races = RacesUsingPoint(p.Id, 0);
        return races.Count > 0 ? $"{p.Name} ({string.Join(", ", races)})" : p.Name;
    }

    /// <summary>
    /// Revizyon 16: parkuru hiç kaydedilmemiş (varsayılan: tüm noktalar) diğer mesafelerin o anki parkurunu kalıcı yazar. Böylece bir
    /// mesafeye eklenen yeni Start / TP noktası eski mesafelere kendiliğinden eklenmez. Mevcut noktalar ve sırası olduğu gibi korunur.
    /// </summary>
    private void FreezeDefaultCourses(int exceptRaceId)
    {
        var withCourse = Db.GetCoursePoints().Select(c => c.RaceId).ToHashSet();
        foreach (var r in Engine.Races.Where(r => r.Id != exceptRaceId && !withCourse.Contains(r.Id)).ToList())
        {
            var view = GetCourse(r.Id);
            Db.SaveCourse(r.Id, [.. view.Points.Select((e, i) => new CoursePoint(r.Id, e.Point.Id, i + 1, e.DistanceM))]);
            _log.Info($"Revizyon 16: \"{r.Name}\" mesafesinin parkuru sabitlendi ({string.Join(", ", view.Points.Select(e => e.Point.Name))}); başka mesafeye eklenen noktalar bu mesafeye eklenmez.");
        }
    }

    private static int KindRank(PointKind k) => k switch { PointKind.Start => 0, PointKind.Finish => 2, _ => 1 };

    /// <summary>Parkur satırlarını denetler; sorun yoksa null, varsa kullanıcıya gösterilecek açıklama.</summary>
    public string? ValidateCourse(int raceId, IReadOnlyList<CourseEditItem> items)
    {
        if (items.Count == 0) return "Parkurda en az bir nokta olmalı (ör. Start ve Finish).";
        var points = Engine.Points;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int prevRank = -1; double prevKm = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            string name = it.Name.Trim();
            string row = $"{i + 1}. satır";
            if (name.Length == 0) return $"{row}: nokta adı boş olamaz.";
            if (name.Length > 40) return $"{row}: nokta adı en fazla 40 karakter olabilir.";
            if (!names.Add(name)) return $"\"{name}\" adı parkurda birden fazla kez var.";
            if (it.DistanceM < 0) return $"{row}: metre değeri negatif olamaz.";
            if (it.PointId > 0)
            {
                if (points.FirstOrDefault(p => p.Id == it.PointId) is not { } existing) return $"{row}: nokta bulunamadı (başka bir pencerede silinmiş olabilir).";
                // Revizyon 16: mesafeler bağımsızdır. Ad aynı mesafe içinde benzersizdir; başka mesafede aynı ad kullanılabilir.
                // Kullanıcının elle ortak kullandığı (aynı reader'lı) noktanın adı / türü tek bir mesafeden değiştirilemez — diğer mesafeyi etkilerdi.
                if ((!string.Equals(existing.Name, name, StringComparison.Ordinal) || existing.Kind != it.Kind)
                    && RacesUsingPoint(existing.Id, raceId, includeDefault: true) is { Count: > 0 } others)
                {
                    return $"{row}: \"{existing.Name}\" noktası {string.Join(", ", others)} mesafesinde de kullanılıyor (ortak nokta). Diğer mesafeyi etkilememek için adı / türü burada değiştirilemez; " +
                           "bu mesafeye ayrı bir nokta gerekiyorsa satırı silip \"TP Ekle\" ile yeni nokta ekleyin.";
                }
            }
            // Revizyon 31: parkurun ortasındaki Finish türü nokta (başka mesafenin Finish'i) bu mesafede ara noktadır; ortada yeni Finish
            // noktası oluşturulmaz (Finish ölçüm noktası Reader Yönetimi'nde tanımlanır ya da parkurun son noktası olur).
            if (it.Kind == PointKind.Finish && it.PointId <= 0 && i < items.Count - 1) return $"{row}: parkurun ortasında yeni Finish noktası oluşturulamaz; Finish parkurun son noktasıdır.";
            if (it.Kind == PointKind.Finish && it.PointId > 0 && items.Take(i).Any(x => x.PointId == it.PointId)) return $"{row}: aynı Finish noktası parkurda birden fazla kez kullanılamaz.";
            int rank = it.Kind == PointKind.Finish && i < items.Count - 1 ? 1 : KindRank(it.Kind);
            if (rank < prevRank) return $"{row}: sıra hatalı — Start en üstte, TP noktaları ortada, Finish en altta olmalı.";
            prevRank = rank;
            if (it.DistanceM > 0)
            {
                if (it.DistanceM < prevKm) return $"{row}: metre değeri önceki noktadan küçük olamaz (parkur sırası ile metre uyumlu olmalı).";
                prevKm = it.DistanceM;
            }
        }
        return null;
    }

    /// <summary>
    /// Revizyon 14 — Mesafe Düzenle penceresinin kuralları (genel <see cref="ValidateCourse"/> kurallarına ek olarak):
    /// parkur Finish ile biter (Revizyon 31: mesafenin kendi Finish ölçüm noktası; varsayılan ana makinedeki ortak Finish); Start isteğe bağlıdır (eklendiyse en üstte, tek, km = 0); her ara noktanın km değeri vardır ve Finish'ten
    /// büyük olamaz; mesafe uzunluğu girilmişse Finish km'si uzunluğa eşittir. Sorun yoksa null.
    /// </summary>
    public string? ValidateDistanceCourse(int raceId, IReadOnlyList<CourseEditItem> items, double raceLengthM)
    {
        // TP km'si Finish'i geçiyorsa açık mesaj (genel kuraldaki "önceki noktadan küçük" yerine).
        if (items.Count > 0 && items[^1] is { Kind: PointKind.Finish, DistanceM: > 0 } last
            && items.Take(items.Count - 1).FirstOrDefault(i => i.Kind == PointKind.Checkpoint && i.DistanceM > last.DistanceM) is { } beyond)
        {
            return $"\"{beyond.Name.Trim()}\" ara noktasının mesafesi ({MetreInput.Display(beyond.DistanceM)}) parkur uzunluğunu / Finish'i ({MetreInput.Display(last.DistanceM)}) aşamaz.";
        }
        if (ValidateCourse(raceId, items) is { } error) return error;
        if (items[^1].Kind != PointKind.Finish) return "Parkur Finish noktasıyla bitmeli; Finish her zaman en sonda kalır.";
        if (items.Count(i => i.Kind == PointKind.Start) > 1) return "Parkurda yalnızca bir Start noktası olabilir.";
        if (items.Any(i => i.Kind == PointKind.Start) && Engine.Races.FirstOrDefault(r => r.Id == raceId) is { } shared && ForbidsSeparateStart(shared)) return SharedStartError; // Revizyon 52
        // Revizyon 31: mesafenin Finish'i son noktadır. Ortada yalnızca MEVCUT bir Finish ölçüm noktası (başka mesafenin Finish'i) ara nokta
        // olarak kullanılabilir; parkurun ortasında yeni Finish noktası oluşturulmaz, aynı Finish iki kez yer almaz.
        if (items.Take(items.Count - 1).Any(i => i.Kind == PointKind.Finish && i.PointId <= 0)) return "Parkurun ortasında yeni Finish noktası oluşturulamaz; Finish parkurun son noktasıdır.";
        if (items.Where(i => i.Kind == PointKind.Finish && i.PointId > 0).GroupBy(i => i.PointId).Any(g => g.Count() > 1)) return "Aynı Finish noktası parkurda birden fazla kez kullanılamaz.";
        // Revizyon 15-B düzeltmesi: Start isteğe bağlıdır (kullanıcı ekler); eklendiyse en üstte ve km = 0.
        bool hasStart = items[0].Kind == PointKind.Start;
        if (!hasStart && items.Any(i => i.Kind == PointKind.Start)) return "Start noktası parkurun en üstünde olmalı.";
        if (hasStart && items[0].DistanceM != 0) return "Start noktasının mesafesi 0 m olmalı.";
        double finishM = items[^1].DistanceM;
        if (raceLengthM > 0 && finishM != raceLengthM)
        {
            return $"Finish mesafesi ({MetreInput.Display(finishM)}) parkur uzunluğuna ({MetreInput.Display(raceLengthM)}) eşit olmalı.";
        }
        for (int i = hasStart ? 1 : 0; i < items.Count - 1; i++)
        {
            var it = items[i];
            if (it.DistanceM <= 0) return $"\"{it.Name.Trim()}\" kontrol noktası için mesafe (m) girin (0'dan büyük).";
            if (finishM > 0 && it.DistanceM > finishM)
            {
                return $"\"{it.Name.Trim()}\" ara noktasının mesafesi ({MetreInput.Display(it.DistanceM)}) parkur uzunluğunu / Finish'i ({MetreInput.Display(finishM)}) aşamaz.";
            }
        }
        return null;
    }

    /// <summary>
    /// Mesafenin parkurunu kaydeder (Revizyon 10; Revizyon 16: mesafe bazlı bağımsız). PointId 0 olan satır için her zaman bu mesafeye ait
    /// yeni zaman noktası oluşturulur (aynı adlı başka nokta kullanılmaz). Ortak noktanın adı / türü burada değiştirilemez
    /// (<see cref="ValidateCourse"/>). Parkurdan çıkarılan nokta yarıştan SİLİNMEZ; reader atamaları ve ham okumalar değişmez. Tür değişirse sonuçlar
    /// ham okumalardan yeniden hesaplanır.
    /// </summary>
    public CourseView SaveCourse(int raceId, IReadOnlyList<CourseEditItem> items)
    {
        EnsureWritable();
        var race = Engine.Races.FirstOrDefault(r => r.Id == raceId) ?? throw new ArgumentException("Mesafe bulunamadı.");
        if (ValidateCourse(raceId, items) is { } error) throw new ArgumentException(error);
        // Revizyon 52: veri modeli kuralı — ortak Start / Finish mesafesinin parkuruna ayrı Start yazılmaz (hangi ekrandan gelirse gelsin).
        if (ForbidsSeparateStart(race) && items.Any(i => i.Kind == PointKind.Start)) throw new ArgumentException(SharedStartError);

        // Revizyon 15-B: Finish sabittir (Ana Makine). Hiçbir şey yazılmadan önce denetlenir: Finish'in türü değişmez,
        // başka bir nokta Finish yapılamaz, Finish varken yeni Finish noktası oluşturulmaz.
        var existingPoints = Db.GetPoints();
        foreach (var it in items)
        {
            var match = it.PointId > 0 ? existingPoints.FirstOrDefault(x => x.Id == it.PointId) : null;
            if (match is null || match.Kind != it.Kind) CheckFinishRule(match, it.Kind, existingPoints, it.Name);
        }

        var before = GetCourse(raceId);
        // Revizyon 16: yeni nokta yalnızca bu mesafeye aittir; varsayılan parkurlu eski mesafeler önce sabitlenir ki onlara yansımasın.
        if (items.Any(i => i.PointId <= 0)) FreezeDefaultCourses(raceId);
        bool rebuild = false;
        var changes = new List<string>();
        var course = new List<CoursePoint>(items.Count);
        var current = Db.GetPoints();
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            string name = it.Name.Trim();
            // Revizyon 16: PointId 0 = bu mesafeye ait YENİ nokta (aynı adlı başka mesafenin noktası kendiliğinden kullanılmaz).
            // Başka mesafedeki noktayı ortak kullanmak kullanıcının açık seçimidir (PointId ile gelir).
            TimingPoint? p = it.PointId > 0 ? current.First(x => x.Id == it.PointId) : null;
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
        else PushCourses(); // Revizyon 15: Lap Time / F.Lap parkur sırasını kullanır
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
        var readers = Readers.Where(r => r.Config.Enabled && pointIds.Contains(r.Config.PointId) && (r.Config.RaceId == 0 || r.Config.RaceId == raceId)).ToList();
        var required = readers.Select(r => (r.State, Configured: !string.IsNullOrWhiteSpace(r.Config.Host) && r.Config.Port > 0)).ToList();
        var status = RaceLinkStatus.Evaluate(required, DataClass == Timing.Protocol.DataClass.Sim);
        // Revizyon 71: READER RENK STANDARDI — durum ortak ışıktan (uzak saha bilgisayarının güncel bildirimi dahil); en kötü reader belirler.
        var lights = readers.Select(r => GetReaderLight(r).Color).ToList();
        var light = ReaderStatusStandard.Worst(lights);
        status = status with { Light = light };
        if (lights.Count == 0 || status.State == RaceLinkState.Simulation) return status;
        return status with
        {
            Online = lights.Count(c => c != ReaderLightColor.Black),
            State = light switch { ReaderLightColor.Green => RaceLinkState.Online, ReaderLightColor.Red => RaceLinkState.ClockUnverified, _ => RaceLinkState.Offline },
        };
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
