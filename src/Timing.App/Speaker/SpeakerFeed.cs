using System.Collections.Concurrent;
using Timing.Racing;

namespace Timing.App.Speaker;

/// <summary>Revizyon 33: spiker ekranının nokta süzgeci.</summary>
public enum SpeakerPointMode
{
    /// <summary>Tüm Finish noktalarındaki GEÇERLİ finişler (varsayılan).</summary>
    AllFinish,

    /// <summary>Belirli bir Finish noktasındaki geçerli finişler.</summary>
    Finish,

    /// <summary>Belirli bir kontrol noktası (sporcunun KENDİ parkurunda ara nokta rolündeki geçişleri).</summary>
    Checkpoint,
}

/// <summary>Revizyon 33: spiker ekranı süzgeci. <paramref name="RaceId"/> 0 = tüm mesafeler.</summary>
public sealed record SpeakerFilter(int RaceId, SpeakerPointMode Mode, int PointId)
{
    public static SpeakerFilter Default { get; } = new(0, SpeakerPointMode.AllFinish, 0);

    public bool Matches(SpeakerEntry e) =>
        (RaceId == 0 || e.RaceId == RaceId) && Mode switch
        {
            SpeakerPointMode.AllFinish => e.Role == PointKind.Finish,
            SpeakerPointMode.Finish => e.Role == PointKind.Finish && e.PointId == PointId,
            _ => e.Role == PointKind.Checkpoint && e.PointId == PointId,
        };
}

/// <summary>
/// Revizyon 33: spiker ekranındaki bir geçiş. <paramref name="Role"/> = noktanın SPORCUNUN parkurundaki rolü (Finish ya da Checkpoint).
/// <paramref name="Live"/>: geçiş, pencere açıkken bağlı reader'dan canlı geldi; false = geçmiş inceleme (sonuç motorundan okunan).
/// </summary>
public sealed record SpeakerEntry(long Seq, int AthleteId, int RaceId, int PointId, PointKind Role, DateTime PassTime, bool Live);

/// <summary>Revizyon 33: nokta süzgeci seçeneği (adlar yarıştan okunur; sabit kodlanmaz).</summary>
public sealed record SpeakerPointOption(SpeakerPointMode Mode, int PointId, string PointName);

/// <summary>
/// Revizyon 33: bir kutucukta gösterilen değerler. Hesaplanmamış süre null'dur (ekranda sahte zaman gösterilmez).
/// <paramref name="FinishStatus"/>: Finish geçişi artık geçerli finish değilse (ör. sonradan DSQ) sporcunun güncel durumu; aksi halde null.
/// <paramref name="Provisional"/>: sıralama geçici (sonuçlar kesinleştirilmedi).
/// </summary>
public sealed record SpeakerTile(
    SpeakerEntry Entry,
    string Bib,
    string Name,
    string RaceName,
    string Country,
    string Gender,
    string AgeCategory,
    string Club,
    string PointName,
    DateTime PassTime,
    TimeSpan? GunTime,
    TimeSpan? MatTime,
    int? OverallRank,
    int? CategoryRank,
    AthleteStatus? FinishStatus);

/// <summary>
/// Revizyon 33 — Canlı Spiker Ekranı akışı. YALNIZCA OKUR: sporcu kayıtlarını, ham okumaları ve resmi sonuçları değiştirmez.
/// <list type="bullet">
/// <item>Canlı geçiş yalnızca <see cref="ObserveLive"/> ile bildirilen okumalardan doğar (<see cref="EventRuntime.LiveTagApplied"/>: bağlı reader'dan
/// gelen okuma). Sonradan içe aktarılan dosyalar ve açılışta yeniden kurulan geçmiş canlı akışa düşmez.</item>
/// <item>Akış kurulduğunda var olan tüm geçişler "bilinen" sayılır (geçmiş yarış açılınca binlerce sporcu yeni görünmez).</item>
/// <item>Aynı geçişin tekrar okumaları (motorun tag cooldown ile birleştirdiği aynı geçiş) yeni kayıt üretmez; Finish'te sporcu başına tek kayıt.</item>
/// <item>Sıra = gerçek geçiş zamanı (reader'ın ürettiği ilk görülme), Mat Time değil.</item>
/// <item>Finish: yalnızca sonuç motorunun GEÇERLİ saydığı finish (sporcunun kendi parkurunun Finish'i). Kontrol noktası: noktanın sporcunun
/// kendi parkurunda ara nokta rolünde olması (Revizyon 32 kuralı; tanımsız nokta gösterilmez).</item>
/// </list>
/// İş parçacığı: <see cref="ObserveLive"/>, <see cref="NotifyResultsChanged"/> ve <see cref="MarkStructureChanged"/> her iş parçacığından çağrılabilir
/// (yalnızca kuyruğa ekler); diğerleri tek bir (arayüz) iş parçacığından çağrılır.
/// </summary>
public sealed class SpeakerFeed
{
    private readonly RaceEngine _engine;
    private readonly Lock _gate = new();
    private readonly ConcurrentQueue<(string Tag, int PointId, DateTime Time)> _observed = new();
    private readonly ConcurrentQueue<int> _recalculated = new();
    private readonly Dictionary<(int Athlete, int Point), List<KnownCrossing>> _known = [];
    private readonly Dictionary<int, SpeakerEntry> _finishByAthlete = [];
    private readonly Dictionary<int, (int PointId, DateTime First, DateTime Last)> _watch = [];
    private readonly List<SpeakerEntry> _entries = [];
    private List<(string Tag, int PointId, DateTime Time)> _retry = [];
    private Dictionary<int, Dictionary<int, PointKind>> _roles = [];
    private Dictionary<int, string> _raceNames = [];
    private Dictionary<int, TimingPoint> _points = [];
    private volatile bool _structureDirty;
    private long _seq;

    public SpeakerFeed(RaceEngine engine)
    {
        _engine = engine;
        lock (_gate)
        {
            RefreshCaches();
            Baseline();
        }
    }

    /// <summary>Bellekte tutulan en çok canlı geçiş (en eskiler atılır; ham kayıtlar ve sonuçlar etkilenmez).</summary>
    public int MaxEntries { get; init; } = 20000;

    /// <summary>En son verilen sıra numarası (durdurma anında saklanır; sonrası "yeni" sayılır).</summary>
    public long LastSeq => Interlocked.Read(ref _seq);

    /// <summary>Bekleyen (henüz işlenmemiş) canlı okuma sayısı.</summary>
    public int PendingCount => _observed.Count + _retry.Count;

    /// <summary>Canlı okuma bildirimi (chip, nokta, reader zamanı). Okuma akışını bekletmez: yalnızca kuyruğa ekler.</summary>
    public void ObserveLive(string tagId, int pointId, DateTime readerTime) => _observed.Enqueue((tagId, pointId, readerTime));

    /// <summary>Sonucu yeniden hesaplanan sporcular (geç geçerli olan finişler için).</summary>
    public void NotifyResultsChanged(IEnumerable<int> athleteIds)
    {
        foreach (int id in athleteIds) _recalculated.Enqueue(id);
    }

    /// <summary>Yarış yapısı değişti (mesafe, parkur, sporcu listesi): ad ve parkur önbellekleri bir sonraki işlemde yenilenir.</summary>
    public void MarkStructureChanged() => _structureDirty = true;

    /// <summary>Bekleyen canlı okumaları işler. Yeni (gösterilebilir) geçiş sayısını döner.</summary>
    public int Process()
    {
        lock (_gate)
        {
            var batch = _retry;
            _retry = [];
            while (_observed.TryDequeue(out var o)) batch.Add(o);
            int added = 0;
            foreach (var g in batch.GroupBy(o => (o.Tag, o.PointId)))
            {
                if (_engine.FindByChip(g.Key.Tag) is not { } athlete) continue;
                var (crossings, result, pending) = _engine.GetLiveState(athlete.Id);
                if (pending)
                {
                    _retry.AddRange(g); // sonuç henüz hesaplanmadı: bir sonraki turda
                    continue;
                }
                foreach (var c in crossings)
                {
                    if (c.PointId != g.Key.PointId || !g.Any(o => o.Time >= c.First && o.Time <= c.Last)) continue;
                    var (known, isNew) = Track(athlete.Id, c);
                    if (!isNew)
                    {
                        // Aynı geçiş; okumalar karışık sırayla geldiyse ilk görülme daha erkene kayabilir: kayıt gerçek geçiş zamanına taşınır.
                        if (known.Entry is { } en && c.First < en.PassTime && _entries.Contains(en)) Replace(known, en with { PassTime = c.First });
                        continue;
                    }
                    known.Entry = Classify(athlete, c, result);
                    if (known.Entry is not null) added++;
                }
            }
            added += CheckWatch();
            if (_structureDirty)
            {
                _structureDirty = false;
                RefreshCaches();
                Baseline(); // yeniden yüklenen geçişler "bilinen" sayılır (canlı olarak bildirilmedikçe gösterilmez)
            }
            while (_entries.Count > MaxEntries)
            {
                var last = _entries[^1];
                _entries.RemoveAt(_entries.Count - 1);
                if (_finishByAthlete.TryGetValue(last.AthleteId, out var f) && f.Seq == last.Seq) _finishByAthlete.Remove(last.AthleteId);
            }
            return added;
        }
    }

    /// <summary>Süzgece uyan canlı geçişler, en yeni (geçiş zamanı) önce.</summary>
    public IReadOnlyList<SpeakerEntry> Live(SpeakerFilter filter, int skip = 0, int take = int.MaxValue)
    {
        lock (_gate) return [.. _entries.Where(filter.Matches).Skip(skip).Take(take)];
    }

    /// <summary>Süzgece uyan ve <paramref name="afterSeq"/>'ten sonra gelen canlı geçiş sayısı (durdurulmuşken "yeni geçiş" sayacı).</summary>
    public int CountSince(long afterSeq, SpeakerFilter filter)
    {
        lock (_gate) return _entries.Count(e => e.Seq > afterSeq && filter.Matches(e));
    }

    /// <summary>
    /// Geçmiş inceleme: sonuç motorundaki TÜM geçişlerden (canlı + içe aktarılmış + açılışta kurulan) süzgece uyanlar, en yeni önce.
    /// Canlı akışa eklenmez; "yeni" olarak işaretlenmez.
    /// </summary>
    public IReadOnlyList<SpeakerEntry> History(SpeakerFilter filter)
    {
        lock (_gate)
        {
            var list = new List<SpeakerEntry>();
            foreach (var a in _engine.Athletes)
            {
                if (filter.RaceId != 0 && a.RaceId != filter.RaceId) continue;
                var (crossings, result, _) = _engine.GetLiveState(a.Id);
                if (crossings.Count == 0) continue;
                if (filter.Mode == SpeakerPointMode.Checkpoint)
                {
                    if (RoleOf(a.RaceId, filter.PointId) != PointKind.Checkpoint) continue;
                    foreach (var c in crossings.Where(c => c.PointId == filter.PointId))
                    {
                        list.Add(new SpeakerEntry(0, a.Id, a.RaceId, c.PointId, PointKind.Checkpoint, c.First, false));
                    }
                    continue;
                }
                var finish = crossings.FirstOrDefault(c => RoleOf(a.RaceId, c.PointId) == PointKind.Finish && IsValidFinish(result, c));
                if (finish is null || (filter.Mode == SpeakerPointMode.Finish && finish.PointId != filter.PointId)) continue;
                list.Add(new SpeakerEntry(0, a.Id, a.RaceId, finish.PointId, PointKind.Finish, finish.First, false));
            }
            list.Sort((x, y) => y.PassTime.CompareTo(x.PassTime));
            return list;
        }
    }

    /// <summary>Göğüs numarasıyla arama: sporcunun süzgece uyan geçişleri (geçmiş dahil), en yeni önce. Sporcu yoksa null.</summary>
    public (Athlete Athlete, IReadOnlyList<SpeakerEntry> Entries)? Search(string bib, SpeakerFilter filter)
    {
        if (_engine.FindByBib(bib.Trim()) is not { } a) return null;
        var any = filter with { RaceId = 0 };
        lock (_gate)
        {
            var (crossings, result, _) = _engine.GetLiveState(a.Id);
            var list = new List<SpeakerEntry>();
            if (any.Mode == SpeakerPointMode.Checkpoint)
            {
                if (RoleOf(a.RaceId, any.PointId) == PointKind.Checkpoint)
                {
                    list.AddRange(crossings.Where(c => c.PointId == any.PointId)
                        .Select(c => new SpeakerEntry(0, a.Id, a.RaceId, c.PointId, PointKind.Checkpoint, c.First, false)));
                }
            }
            else if (crossings.FirstOrDefault(c => RoleOf(a.RaceId, c.PointId) == PointKind.Finish && IsValidFinish(result, c)) is { } f
                     && (any.Mode == SpeakerPointMode.AllFinish || f.PointId == any.PointId))
            {
                list.Add(new SpeakerEntry(0, a.Id, a.RaceId, f.PointId, PointKind.Finish, f.First, false));
            }
            list.Sort((x, y) => y.PassTime.CompareTo(x.PassTime));
            return (a, list);
        }
    }

    /// <summary>Nokta süzgeci seçenekleri: önce Finish noktaları, sonra en az bir mesafenin parkurunda ara nokta olan noktalar.</summary>
    public IReadOnlyList<SpeakerPointOption> PointOptions()
    {
        lock (_gate)
        {
            var points = _engine.Points.OrderBy(p => p.SortOrder).ThenBy(p => p.Id).ToList();
            var list = new List<SpeakerPointOption> { new(SpeakerPointMode.AllFinish, 0, "") };
            list.AddRange(points.Where(p => p.Kind == PointKind.Finish).Select(p => new SpeakerPointOption(SpeakerPointMode.Finish, p.Id, p.Name)));
            var asCheckpoint = _roles.Values.SelectMany(r => r.Where(x => x.Value == PointKind.Checkpoint).Select(x => x.Key)).ToHashSet();
            list.AddRange(points.Where(p => asCheckpoint.Contains(p.Id)).Select(p => new SpeakerPointOption(SpeakerPointMode.Checkpoint, p.Id, p.Name)));
            return list;
        }
    }

    /// <summary>Kutucuk değerleri sonuç motorundan GÜNCEL okunur (ör. sıralama, sonradan verilen resmi start). Sporcu yoksa null.</summary>
    public SpeakerTile? BuildTile(SpeakerEntry e)
    {
        if (_engine.GetAthlete(e.AthleteId) is not { } a) return null;
        var r = _engine.GetResult(a.Id);
        Dictionary<int, string> raceNames;
        Dictionary<int, TimingPoint> points;
        lock (_gate)
        {
            raceNames = _raceNames;
            points = _points;
        }
        TimeSpan? gun = null, mat = null;
        int? overall = null, category = null;
        AthleteStatus? finishStatus = null;
        var passTime = e.PassTime;
        if (e.Role == PointKind.Finish)
        {
            if (r is { Status: AthleteStatus.Finished, FinishTime: DateTime f })
            {
                // Resmi sonuçla aynı değerler (ana tablo / Canlı Geçişler ile aynı).
                gun = r.GunTime;
                mat = r.MatTime;
                overall = r.OverallRank;
                category = r.CategoryRank;
                passTime = f;
            }
            else
            {
                finishStatus = r?.Status ?? AthleteStatus.Registered;
            }
        }
        else
        {
            if (_engine.GetOfficialStart(a.Id) is DateTime g && e.PassTime >= g) gun = e.PassTime - g;
            if (_engine.GetChipStart(a.Id) is DateTime cs && e.PassTime >= cs) mat = e.PassTime - cs; // start matı yoksa boş (uydurulmaz)
        }
        return new SpeakerTile(e, a.Bib, a.DisplayName, a.IsUnregistered ? "" : raceNames.GetValueOrDefault(a.RaceId, ""), a.Country, a.Gender,
            a.AgeCategory, a.Club, points.GetValueOrDefault(e.PointId)?.Name ?? "", passTime, gun, mat, overall, category, finishStatus);
    }

    // ---------------- iç işlemler ----------------

    private void RefreshCaches()
    {
        var races = _engine.Races;
        _raceNames = races.ToDictionary(r => r.Id, r => r.Name);
        _points = _engine.Points.ToDictionary(p => p.Id);
        var roles = new Dictionary<int, Dictionary<int, PointKind>>();
        foreach (var race in races)
        {
            var map = new Dictionary<int, PointKind>();
            foreach (var slot in _engine.GetCourseSlots(race.Id))
            {
                // Revizyon 50: ortak Start / Finish halısında aynı nokta hem Start hem Finish yuvasıdır; spiker için Finish rolü geçerlidir
                // (geçişin finiş olup olmadığına motorun geçerli finişi karar verir — start geçişi finiş olarak gösterilmez).
                if (!map.TryAdd(slot.Point.Id, slot.Role) && slot.Role == PointKind.Finish) map[slot.Point.Id] = PointKind.Finish;
            }
            roles[race.Id] = map;
        }
        _roles = roles;
    }

    /// <summary>Var olan tüm geçişleri "bilinen" olarak işaretler (eklemeli; mevcut canlı kayıtlar silinmez).</summary>
    private void Baseline()
    {
        foreach (var a in _engine.Athletes)
        {
            foreach (var c in _engine.GetCrossings(a.Id)) Track(a.Id, c);
        }
    }

    /// <summary>Spiker akışının bildiği bir geçiş (zaman aralığı) ve varsa ekrandaki kaydı.</summary>
    private sealed class KnownCrossing(DateTime first, DateTime last)
    {
        public DateTime First = first;
        public DateTime Last = last;
        public SpeakerEntry? Entry;
    }

    /// <summary>
    /// Geçişi bilinenlerde arar (aynı sporcu + nokta, zaman aralığı çakışan = aynı geçiş; aralık genişletilir). Yoksa ekler.
    /// <c>IsNew</c> = daha önce bilinmiyordu.
    /// </summary>
    private (KnownCrossing Known, bool IsNew) Track(int athleteId, CrossingInfo c)
    {
        if (!_known.TryGetValue((athleteId, c.PointId), out var list)) _known[(athleteId, c.PointId)] = list = [];
        foreach (var k in list)
        {
            if (c.First <= k.Last && c.Last >= k.First)
            {
                if (c.First < k.First) k.First = c.First;
                if (c.Last > k.Last) k.Last = c.Last;
                return (k, false);
            }
        }
        var added = new KnownCrossing(c.First, c.Last);
        list.Add(added);
        return (added, true);
    }

    /// <summary>Ekrandaki kaydı (aynı sıra numarasıyla) yeni değeriyle değiştirir ve geçiş zamanına göre yeniden yerleştirir.</summary>
    private void Replace(KnownCrossing known, SpeakerEntry updated)
    {
        if (known.Entry is { } old) _entries.Remove(old);
        if (updated.Role == PointKind.Finish) _finishByAthlete[updated.AthleteId] = updated;
        known.Entry = updated;
        Insert(updated);
    }

    /// <summary>Noktanın sporcunun parkurundaki rolü. Mesafesi olmayan sporcu: noktanın kendi türü.</summary>
    private PointKind? RoleOf(int raceId, int pointId)
    {
        if (_roles.TryGetValue(raceId, out var map)) return map.TryGetValue(pointId, out var role) ? role : null;
        return _points.TryGetValue(pointId, out var p) ? p.Kind : null;
    }

    private static bool IsValidFinish(AthleteResult? r, CrossingInfo c) =>
        r is { Status: AthleteStatus.Finished, FinishTime: DateTime f } && f >= c.First && f <= c.Last;

    /// <summary>Yeni canlı geçişi sınıflar; gösterilecekse kaydı döner.</summary>
    private SpeakerEntry? Classify(Athlete a, CrossingInfo c, AthleteResult? result)
    {
        switch (RoleOf(a.RaceId, c.PointId))
        {
            case PointKind.Finish:
                if (IsValidFinish(result, c)) return AddFinish(a, c);
                // Henüz geçerli değil (ör. tur tamamlanmadı, resmi start sonradan verilecek): sonuç değişince yeniden bakılır.
                _watch[a.Id] = (c.PointId, c.First, c.Last);
                return null;
            case PointKind.Checkpoint:
                var e = new SpeakerEntry(Interlocked.Increment(ref _seq), a.Id, a.RaceId, c.PointId, PointKind.Checkpoint, c.First, true);
                Insert(e);
                return e;
            default:
                return null; // Start ya da sporcunun parkurunda olmayan nokta: spiker ekranında gösterilmez
        }
    }

    private SpeakerEntry AddFinish(Athlete a, CrossingInfo c)
    {
        if (_finishByAthlete.Remove(a.Id, out var old)) _entries.Remove(old); // sporcu başına tek finish kaydı
        var e = new SpeakerEntry(Interlocked.Increment(ref _seq), a.Id, a.RaceId, c.PointId, PointKind.Finish, c.First, true);
        _finishByAthlete[a.Id] = e;
        _watch.Remove(a.Id);
        Insert(e);
        return e;
    }

    private int CheckWatch()
    {
        var ids = new HashSet<int>();
        while (_recalculated.TryDequeue(out int id)) ids.Add(id);
        if (_watch.Count == 0) return 0;
        int added = 0;
        foreach (int id in ids)
        {
            if (!_watch.TryGetValue(id, out var w)) continue;
            var (crossings, result, pending) = _engine.GetLiveState(id);
            if (pending)
            {
                _recalculated.Enqueue(id);
                continue;
            }
            var c = crossings.FirstOrDefault(x => x.PointId == w.PointId && x.First <= w.Last && x.Last >= w.First);
            if (c is null || _engine.GetAthlete(id) is not { } a)
            {
                _watch.Remove(id);
                continue;
            }
            if (IsValidFinish(result, c))
            {
                var (known, _) = Track(id, c);
                known.Entry = AddFinish(a, c);
                added++;
            }
            else if (result?.FinishTime is DateTime f && (f < c.First || f > c.Last))
            {
                _watch.Remove(id); // finish başka bir geçişte
            }
        }
        return added;
    }

    /// <summary>Geçiş zamanına göre (en yeni önce; eşitse sonra gelen önce) yerine ekler.</summary>
    private void Insert(SpeakerEntry e)
    {
        int i = 0;
        while (i < _entries.Count && (_entries[i].PassTime > e.PassTime || (_entries[i].PassTime == e.PassTime && _entries[i].Seq > e.Seq))) i++;
        _entries.Insert(i, e);
    }
}

/// <summary>Revizyon 33: spiker akışını bir yarışa bağlar (canlı okuma, sonuç ve yapı olayları). Dispose ile ayrılır.</summary>
public sealed class SpeakerSubscription : IDisposable
{
    private readonly EventRuntime _rt;
    private readonly Action<string, int, DateTime> _live;
    private readonly Action<IReadOnlyList<AthleteResult>> _results;
    private readonly Action _structure;

    public SpeakerSubscription(EventRuntime rt)
    {
        _rt = rt;
        // Önce olaylara abone olunur, sonra mevcut geçişler "bilinen" sayılır: arada gelen okuma kaybolmaz (en kötü durumda geçmiş sayılır).
        SpeakerFeed? feed = null;
        var early = new ConcurrentQueue<(string, int, DateTime)>();
        _live = (tag, point, time) =>
        {
            if (feed is { } f) f.ObserveLive(tag, point, time);
            else early.Enqueue((tag, point, time));
        };
        _results = list => feed?.NotifyResultsChanged(list.Select(r => r.AthleteId));
        _structure = () => feed?.MarkStructureChanged();
        rt.LiveTagApplied += _live;
        rt.ResultsChanged += _results;
        rt.StructureChanged += _structure;
        feed = new SpeakerFeed(rt.Engine);
        while (early.TryDequeue(out var o)) feed.ObserveLive(o.Item1, o.Item2, o.Item3);
        Feed = feed;
    }

    public SpeakerFeed Feed { get; }

    public void Dispose()
    {
        _rt.LiveTagApplied -= _live;
        _rt.ResultsChanged -= _results;
        _rt.StructureChanged -= _structure;
    }
}
