using Timing.Racing;

namespace Timing.App;

/// <summary>
/// Finish noktaları.
/// <list type="bullet">
/// <item>Revizyon 15-B: ana Finish (sıradaki ilk Finish) ana bilgisayardır; her yarışta bulunur, silinemez, türü değişmez. Yeni mesafe
/// varsayılan olarak ana Finish ile başlar.</item>
/// <item>Revizyon 31: farklı mesafelerin Finish alanları farklı fiziksel yerlerde olabilir. Reader Yönetimi'nden birden fazla Finish ölçüm
/// noktası tanımlanır (ad sabit kodlanmaz); her birinin kendi reader'ı, IP'si ve saha bilgisayarı olabilir. Her mesafe parkurunun SON
/// noktası olarak kendi Finish ölçüm noktasını seçer; bir Finish noktası birden fazla mesafede ortak kullanılabilir, başka bir mesafede ara
/// nokta (TP) olarak da kullanılabilir. Sporcunun geçerli finish'i yalnızca kendi mesafesinin Finish noktasından alınır; başka Finish
/// noktasındaki ham okuma silinmez, uyarı olarak görünür.</item>
/// </list>
/// </summary>
public sealed partial class EventRuntime
{
    /// <summary>Ana Finish noktası (sıradaki ilk Finish; ana bilgisayar). Yeni mesafelerin varsayılan Finish'i.</summary>
    public TimingPoint? MainFinish => Engine.Points.Where(p => p.Kind == PointKind.Finish).OrderBy(p => p.SortOrder).ThenBy(p => p.Id).FirstOrDefault();

    /// <summary>Revizyon 31: bütün Finish ölçüm noktaları (ana Finish ilk sırada).</summary>
    public IReadOnlyList<TimingPoint> FinishPoints => [.. Engine.Points.Where(p => p.Kind == PointKind.Finish).OrderBy(p => p.SortOrder).ThenBy(p => p.Id)];

    /// <summary>
    /// Reader ana Finish noktasına atanmışsa ana makinenin reader'ıdır (bilgisayar seçimi yoktur). Revizyon 31: diğer Finish noktalarının
    /// reader'ları saha bilgisayarına bağlı olabilir (bilgisayar adı / IP sorulur).
    /// </summary>
    public bool IsMainMachineReader(ReaderConfig config) => MainFinish is { } f && config.PointId == f.Id;

    /// <summary>Revizyon 31: mesafenin Finish ölçüm noktası — parkurun son noktası (parkur kaydedilmemişse ana Finish).</summary>
    public TimingPoint? FinishOf(int raceId)
    {
        var course = GetCourse(raceId);
        return !course.IsDefault && course.Points.LastOrDefault(e => e.Point.Kind == PointKind.Finish) is { } last ? last.Point : MainFinish;
    }

    /// <summary>Revizyon 31: Finish noktasını kendi Finish'i olarak kullanan mesafeler.</summary>
    public IReadOnlyList<Race> RacesFinishingAt(int pointId) => [.. Engine.Races.Where(r => FinishOf(r.Id)?.Id == pointId)];

    /// <summary>
    /// Yarışta Finish noktası yoksa (eski dosya) "Finish" adıyla en sona ekler. Mevcut noktalar, reader'lar ve ham okumalar değişmez.
    /// Salt okunur modda hiçbir şey yazılmaz. Nokta eklendiyse true.
    /// </summary>
    public bool EnsureMainFinish()
    {
        if (ReadOnly || MainFinish is not null) return false;
        int sort = Engine.Points.Count == 0 ? 1 : Engine.Points.Max(p => p.SortOrder) + 1;
        string name = Engine.Points.Any(p => string.Equals(p.Name, "Finish", StringComparison.OrdinalIgnoreCase)) ? "Finish (Ana Makine)" : "Finish";
        Db.SavePoint(new TimingPoint(0, name, PointKind.Finish, sort, 0));
        Rebuild();
        _log.Info($"Finish noktası yoktu; ana makine Finish noktası \"{name}\" eklendi. Diğer noktalar, reader'lar ve ham okumalar değişmedi.");
        StructureChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Revizyon 15-B düzeltmesi: yeni mesafenin parkuru yalnızca ana Finish noktasıyla başlar (km = mesafe uzunluğu). Start ve ara TP
    /// kendiliğinden eklenmez; kullanıcı Mesafe Düzenle penceresinden ekler. Revizyon 31: Finish seçimi Mesafe Düzenle'den değiştirilir.
    /// </summary>
    private void InitNewRaceCourse(Race race)
    {
        if (MainFinish is not { } finish) return;
        Db.SaveCourse(race.Id, [new CoursePoint(race.Id, finish.Id, 1, race.DistanceM)]);
        PushCourses();
        _log.Info($"Yeni mesafe \"{race.Name}\" parkuru: yalnızca {finish.Name} (Ana Makine). Start ve ara noktalar kullanıcı tarafından eklenir.");
    }

    /// <summary>
    /// Revizyon 31: mesafenin Finish ölçüm noktasını değiştirir (parkurun son noktası; km = mesafe uzunluğu). Parkurun diğer noktaları
    /// değişmez; parkuru hiç kaydedilmemiş mesafede önce mevcut (varsayılan) parkur yazılır. Ham okumalar değişmez; sonuçlar yeniden hesaplanır.
    /// </summary>
    public CourseView SetRaceFinish(int raceId, int finishPointId)
    {
        EnsureWritable();
        var race = Engine.Races.FirstOrDefault(r => r.Id == raceId) ?? throw new ArgumentException("Mesafe bulunamadı.");
        var finish = Engine.Points.FirstOrDefault(p => p.Id == finishPointId && p.Kind == PointKind.Finish)
                     ?? throw new ArgumentException("Seçilen nokta bir Finish ölçüm noktası değil.");
        var course = GetCourse(raceId).Points.ToList();
        int last = course.FindLastIndex(e => e.Point.Kind == PointKind.Finish);
        var items = course.Select(e => new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM)).ToList();
        var finishItem = new CourseEditItem(finish.Id, finish.Name, PointKind.Finish, race.DistanceM > 0 ? race.DistanceM : last >= 0 ? course[last].DistanceM : 0);
        if (last >= 0) items[last] = finishItem;
        else items.Add(finishItem);
        // Aynı Finish noktası parkurda ara nokta olarak da duruyorsa (ör. önceki seçim) çift kayıt olmasın: ara noktadaki kopya çıkarılır.
        for (int i = items.Count - 2; i >= 0; i--)
        {
            if (items[i].PointId == finish.Id) items.RemoveAt(i);
        }
        var saved = SaveCourse(raceId, items);
        _log.Info($"Revizyon 31: \"{race.Name}\" mesafesinin Finish ölçüm noktası \"{finish.Name}\" yapıldı. Ham okumalar değişmedi; sonuçlar yeniden hesaplandı.");
        return saved;
    }

    /// <summary>Mesafe uzunluğu değişince parkurun son (Finish) noktasının km'si eski uzunluğa eşitse yenisiyle güncellenir (Finish km = mesafe uzunluğu).</summary>
    private void SyncCourseFinishKm(Race old, Race saved)
    {
        if (old.DistanceM == saved.DistanceM) return;
        var rows = Db.GetCoursePoints().Where(c => c.RaceId == saved.Id).OrderBy(c => c.SortOrder).ThenBy(c => c.PointId).ToList();
        var kinds = Engine.Points.ToDictionary(p => p.Id, p => p.Kind);
        if (rows.Count == 0 || rows[^1] is not { } last || kinds.GetValueOrDefault(last.PointId) != PointKind.Finish || last.DistanceM != old.DistanceM) return;
        rows[^1] = last with { DistanceM = saved.DistanceM };
        Db.SaveCourse(saved.Id, rows);
    }

    /// <summary>
    /// Finish kuralı. Finish noktasının türü değişmez; mevcut bir nokta Finish yapılamaz (yeni Finish ölçüm noktası tanımlanır).
    /// Revizyon 31: yeni Finish noktası eklenebilir; adı başka bir Finish noktasıyla aynı olamaz.
    /// </summary>
    private void CheckFinishRule(TimingPoint? existing, PointKind newKind, IEnumerable<TimingPoint> points, string? newName = null)
    {
        if (existing?.Kind == PointKind.Finish && newKind != PointKind.Finish)
        {
            throw new InvalidOperationException($"\"{existing.Name}\" Finish noktasıdır; türü değiştirilemez.");
        }
        if (existing is not null && existing.Kind != PointKind.Finish && newKind == PointKind.Finish)
        {
            throw new InvalidOperationException($"\"{existing.Name}\" noktası Finish yapılamaz. Farklı bir Finish alanı için Reader Yönetimi → Kontrol Noktaları → Ekle ile " +
                                                "yeni Finish ölçüm noktası tanımlayın.");
        }
        if (existing is null && newKind == PointKind.Finish && newName is { } n
            && points.Any(p => p.Kind == PointKind.Finish && string.Equals(p.Name.Trim(), n.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"\"{n.Trim()}\" adında bir Finish noktası zaten var.");
        }
    }

    /// <summary>
    /// Revizyon 31: Finish noktası silinebilir mi? Ana Finish silinemez; bir mesafenin Finish'i olarak (ya da parkurunda) kullanılan Finish
    /// noktası, önce o mesafelerin Finish seçimi değiştirilmeden silinemez. Sorun yoksa null.
    /// </summary>
    private string? FinishDeleteProblem(TimingPoint finish)
    {
        if (MainFinish?.Id == finish.Id) return $"\"{finish.Name}\" ana Finish noktasıdır (Ana Makine); silinemez.";
        var using_ = RacesUsingPoint(finish.Id, 0);
        return using_.Count > 0
            ? $"\"{finish.Name}\" Finish noktası {string.Join(", ", using_)} mesafesinin parkurunda kullanılıyor. Önce Mesafe Düzenle'den bu mesafelerin Finish seçimini değiştirin."
            : null;
    }

    /// <summary>
    /// Revizyon 31: sporcunun KENDİ mesafesinin parkurunda olmayan bir Finish noktasında okunması (yanlış Finish). Ham okuma silinmez, sonuca
    /// girmez; uyarı olarak raporlanır. Dönen: sporcu sayısı, okuma sayısı ve örnekler (göğüs no → nokta). Yalnızca okur.
    /// </summary>
    public (int Athletes, long Reads, IReadOnlyList<string> Examples) WrongFinishReads(int maxExamples = 10)
    {
        var finishes = FinishPoints.ToDictionary(p => p.Id);
        if (finishes.Count < 2) return (0, 0, []);
        var readerPoint = Readers.ToDictionary(r => r.Config.Id, r => r.Config.PointId);
        var byChip = new Dictionary<string, Athlete>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in Engine.Athletes.Where(a => a.ChipId.Length > 0)) byChip.TryAdd(a.ChipId, a);
        var courseOf = Engine.Races.ToDictionary(r => r.Id, r => Engine.GetCourseLayout(r.Id).Select(p => p.Id).ToHashSet());
        var athletes = new Dictionary<int, string>();
        long reads = 0;
        Db.StreamTagReads((reader, tag, _) =>
        {
            int pid = readerPoint.GetValueOrDefault(reader);
            if (!finishes.TryGetValue(pid, out var p) || !byChip.TryGetValue(tag, out var a) || !courseOf.TryGetValue(a.RaceId, out var course) || course.Contains(pid)) return;
            reads++;
            athletes.TryAdd(a.Id, $"#{a.Bib} ({Engine.Races.FirstOrDefault(r => r.Id == a.RaceId)?.Name}) → \"{p.Name}\"");
        });
        return (athletes.Count, reads, [.. athletes.Values.Take(maxExamples)]);
    }
}
