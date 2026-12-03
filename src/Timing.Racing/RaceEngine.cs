namespace Timing.Racing;

/// <summary>
/// Yarış sonuç motoru. Ham okumaları sporcu başına "geçiş"lere toplar ve Gun Time, Mat Time,
/// ara süreler, tur süreleri, sıralama ve durum hesaplar. Tümü bellekte tutulur; veritabanındaki
/// ham okumalardan her zaman yeniden kurulabilir. Okuma sırasından bağımsız aynı sonucu üretir.
///
/// Kurallar:
///  • Aynı noktada, birbirine <c>crossingGap</c>'ten yakın okumalar tek geçiş sayılır (ilk görülme / son görülme).
///  • Resmi start = sporcunun yarış grubunun resmi start zamanı (<see cref="OfficialStartOf"/>; şimdilik parkur mesafesinin start zamanı).
///  • Start matı geçişi = start noktasındaki geçişin SON görülme zamanı (resmi starttan önceyse resmi start).
///  • Finish = finish noktasındaki geçişin İLK görülme zamanı; tur sayısı kadar geçiş gerekir.
///  • Gun Time = finish − resmi start. Resmi start ya da finish yoksa boş.
///  • Mat Time = finish − start matı geçişi. Start matı ya da finish yoksa boş; eksik zaman tahmin edilmez.
///  • Sıralama Gun Time'a göre (eşitlikte Mat Time; Mat Time'ı boş olan sona); DNS/DNF/DSQ sıralamaya girmez.
/// </summary>
public sealed class RaceEngine(TimeSpan crossingGap)
{
    private sealed class Crossing
    {
        public DateTime First;
        public DateTime Last;
        public int Reads;
        public bool Manual;
    }

    private sealed class State
    {
        public required Athlete A;
        public List<Crossing>?[] ByPoint = [];
        public AthleteResult Result = null!;
        public bool Dirty;
        public int Reads;
    }

    private sealed class UnknownAcc
    {
        public DateTime First;
        public DateTime Last;
        public int Count;
        public int LastPointId;
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<int, Race> _races = [];
    private TimingPoint[] _points = [];
    private readonly Dictionary<int, int> _pointIndex = [];
    private int[] _startIdx = [];
    private int[] _finishIdx = [];
    private int[] _checkIdx = [];
    private readonly Dictionary<int, State> _byId = [];
    private readonly Dictionary<string, State> _byChip = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, State> _byBib = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, List<State>> _byRace = [];
    private readonly Dictionary<string, UnknownAcc> _unknown = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<State> _dirty = [];
    private readonly HashSet<int> _dirtyRaces = [];
    private readonly Dictionary<int, RaceSummary> _summaries = [];
    private long _processed;
    private int _finishedTotal;

    /// <summary>
    /// Yarışın varsayılan tag cooldown süresi: aynı noktada bu süreden yakın okumalar tek geçiş sayılır.
    /// Yalnızca işlenmiş geçişleri etkiler; ham okumalar olduğu gibi kalır. Değiştirildikten sonra
    /// okumalar yeniden uygulanmalıdır (motor baştan kurulur).
    /// </summary>
    public TimeSpan CrossingGap { get; set; } = crossingGap;

    public long ProcessedReads
    {
        get { lock (_gate) return _processed; }
    }

    public int FinishedCount
    {
        get { lock (_gate) return _finishedTotal; }
    }

    public int AthleteCount
    {
        get { lock (_gate) return _byId.Count; }
    }

    public int MatchedChipCount
    {
        get { lock (_gate) return _byChip.Count; }
    }

    public int UnknownTagCount
    {
        get { lock (_gate) return _unknown.Count; }
    }

    /// <summary>Tüm durumu sıfırlar ve verilen tanımlarla yeniden kurar (okumalar ayrıca uygulanmalıdır).</summary>
    public void Load(IEnumerable<Race> races, IEnumerable<TimingPoint> points, IEnumerable<Athlete> athletes)
    {
        lock (_gate)
        {
            _races.Clear();
            _byId.Clear();
            _byChip.Clear();
            _byBib.Clear();
            _byRace.Clear();
            _unknown.Clear();
            _dirty.Clear();
            _dirtyRaces.Clear();
            _summaries.Clear();
            _processed = 0;
            _finishedTotal = 0;

            foreach (var r in races)
            {
                _races[r.Id] = r;
                _byRace[r.Id] = [];
                _dirtyRaces.Add(r.Id);
            }

            _points = [.. points.OrderBy(p => p.SortOrder).ThenBy(p => p.Id)];
            _pointIndex.Clear();
            for (int i = 0; i < _points.Length; i++) _pointIndex[_points[i].Id] = i;
            _startIdx = IndicesOf(PointKind.Start);
            _finishIdx = IndicesOf(PointKind.Finish);
            _checkIdx = IndicesOf(PointKind.Checkpoint);

            foreach (var a in athletes) AddAthlete(a);
        }
    }

    private int[] IndicesOf(PointKind kind) =>
        [.. Enumerable.Range(0, _points.Length).Where(i => _points[i].Kind == kind)];

    public IReadOnlyList<TimingPoint> Checkpoints
    {
        get { lock (_gate) return [.. _checkIdx.Select(i => _points[i])]; }
    }

    public IReadOnlyList<TimingPoint> Points
    {
        get { lock (_gate) return [.. _points]; }
    }

    public IReadOnlyList<Race> Races
    {
        get { lock (_gate) return [.. _races.Values.OrderBy(r => r.SortOrder).ThenBy(r => r.Id)]; }
    }

    public IReadOnlyList<Athlete> Athletes
    {
        get { lock (_gate) return [.. _byId.Values.Select(s => s.A)]; }
    }

    public void UpsertRace(Race race)
    {
        lock (_gate)
        {
            _races[race.Id] = race;
            if (!_byRace.TryGetValue(race.Id, out var list)) _byRace[race.Id] = list = [];
            foreach (var s in list) MarkDirty(s);
            _dirtyRaces.Add(race.Id);
        }
    }

    public void RemoveRace(int raceId)
    {
        lock (_gate)
        {
            _races.Remove(raceId);
            _byRace.Remove(raceId);
            _summaries.Remove(raceId);
        }
    }

    /// <summary>Sporcuyu ekler ya da günceller. Sporcunun önceki geçişleri temizlenir; çağıran okumaları yeniden uygulamalıdır.</summary>
    public void UpsertAthlete(Athlete athlete)
    {
        lock (_gate)
        {
            RemoveAthleteCore(athlete.Id);
            AddAthlete(athlete);
        }
    }

    /// <summary>
    /// Sporcuların yarış grubunu değiştirir. Yarış grubu sonuç hesabını (geçişler, süreler, sıralama) etkilemediği için
    /// sonuçlar sıfırlanmaz ve yeniden hesaplanmaz. Değişen sporcu sayısını döner.
    /// </summary>
    public int SetGroups(IReadOnlyCollection<int> athleteIds, int groupId)
    {
        lock (_gate)
        {
            int changed = 0;
            foreach (int id in athleteIds)
            {
                if (!_byId.TryGetValue(id, out var s) || s.A.GroupId == groupId) continue;
                s.A = s.A with { GroupId = groupId };
                changed++;
            }
            return changed;
        }
    }

    public void RemoveAthlete(int athleteId)
    {
        lock (_gate) RemoveAthleteCore(athleteId);
    }

    private void RemoveAthleteCore(int athleteId)
    {
        if (!_byId.Remove(athleteId, out var old)) return;
        if (_byChip.TryGetValue(old.A.ChipId, out var c) && ReferenceEquals(c, old)) _byChip.Remove(old.A.ChipId);
        if (_byBib.TryGetValue(old.A.Bib, out var b) && ReferenceEquals(b, old)) _byBib.Remove(old.A.Bib);
        if (_byRace.TryGetValue(old.A.RaceId, out var list)) list.Remove(old);
        if (old.Result.Status == AthleteStatus.Finished) _finishedTotal--;
        old.Dirty = false;
        _dirtyRaces.Add(old.A.RaceId);
    }

    private void AddAthlete(Athlete a)
    {
        var s = new State { A = a, ByPoint = new List<Crossing>?[_points.Length] };
        s.Result = new AthleteResult(a.Id, a.StatusOverride ?? AthleteStatus.Registered, null, null, null, null,
            new TimeSpan?[_checkIdx.Length], [], null, null, false, 0);
        _byId[a.Id] = s;
        if (a.ChipId.Length > 0)
        {
            _byChip[a.ChipId] = s;
            _unknown.Remove(a.ChipId);
        }
        if (a.Bib.Length > 0) _byBib[a.Bib] = s;
        if (!_byRace.TryGetValue(a.RaceId, out var list)) _byRace[a.RaceId] = list = [];
        list.Add(s);
        MarkDirty(s);
        _dirtyRaces.Add(a.RaceId);
    }

    /// <summary>Bir chip okumasını uygular. Chip bir sporcuya aitse true döner; değilse "bilinmeyen chip" olarak sayılır.</summary>
    public bool ApplyRead(string tagId, int pointId, DateTime readerTime)
    {
        lock (_gate)
        {
            if (!_byChip.TryGetValue(tagId, out var s))
            {
                if (!_unknown.TryGetValue(tagId, out var u))
                {
                    _unknown[tagId] = u = new UnknownAcc { First = readerTime, Last = readerTime };
                }
                if (readerTime < u.First) u.First = readerTime;
                if (readerTime >= u.Last)
                {
                    u.Last = readerTime;
                    u.LastPointId = pointId;
                }
                u.Count++;
                return false;
            }
            if (!_pointIndex.TryGetValue(pointId, out int pi)) return true; // Reader bir noktaya bağlı değil: sporcu bilinir ama geçiş sayılmaz.
            AddCrossing(s, pi, readerTime, manual: false);
            s.Reads++;
            _processed++;
            MarkDirty(s);
            return true;
        }
    }

    /// <summary>Manuel zaman girişi (göğüs numarasıyla). Sporcu ya da nokta bulunamazsa false.</summary>
    public bool ApplyManual(string bib, int pointId, DateTime time)
    {
        lock (_gate)
        {
            if (!_byBib.TryGetValue(bib, out var s) || !_pointIndex.TryGetValue(pointId, out int pi)) return false;
            AddCrossing(s, pi, time, manual: true);
            MarkDirty(s);
            return true;
        }
    }

    private void AddCrossing(State s, int pi, DateTime time, bool manual)
    {
        var list = s.ByPoint[pi] ??= new List<Crossing>(1);
        // Tag cooldown: önce noktaya, sonra mesafeye özel değer; yoksa yarışın varsayılanı.
        int seconds = _points[pi].CooldownSeconds;
        if (seconds <= 0 && _races.TryGetValue(s.A.RaceId, out var race)) seconds = race.CooldownSeconds;
        var gap = seconds > 0 ? TimeSpan.FromSeconds(seconds) : CrossingGap;
        int insertAt = list.Count;
        for (int i = 0; i < list.Count; i++)
        {
            var c = list[i];
            if (time >= c.First - gap && time <= c.Last + gap)
            {
                if (time < c.First) c.First = time;
                if (time > c.Last) c.Last = time;
                c.Reads++;
                c.Manual |= manual;
                // Genişleyen geçiş komşusuyla birleşebilir.
                if (i + 1 < list.Count && list[i + 1].First - c.Last <= gap) Merge(list, i);
                if (i > 0 && c.First - list[i - 1].Last <= gap) Merge(list, i - 1);
                return;
            }
            if (time < c.First)
            {
                insertAt = i;
                break;
            }
        }
        list.Insert(insertAt, new Crossing { First = time, Last = time, Reads = 1, Manual = manual });
    }

    private static void Merge(List<Crossing> list, int i)
    {
        var a = list[i];
        var b = list[i + 1];
        if (b.First < a.First) a.First = b.First;
        if (b.Last > a.Last) a.Last = b.Last;
        a.Reads += b.Reads;
        a.Manual |= b.Manual;
        list.RemoveAt(i + 1);
    }

    private void MarkDirty(State s)
    {
        if (s.Dirty) return;
        s.Dirty = true;
        _dirty.Add(s);
    }

    /// <summary>Bekleyen değişiklikleri hesaplar, sıralamaları günceller ve değişen sonuçları döner.</summary>
    public IReadOnlyList<AthleteResult> Recalculate()
    {
        lock (_gate)
        {
            if (_dirty.Count == 0 && _dirtyRaces.Count == 0) return [];
            var changed = new HashSet<State>();

            foreach (var s in _dirty)
            {
                if (!s.Dirty) continue; // Bu arada silinmiş.
                s.Dirty = false;
                var old = s.Result;
                var now = Derive(s) with { OverallRank = old.OverallRank, CategoryRank = old.CategoryRank };
                if (old.Status != now.Status || old.GunTime != now.GunTime || old.MatTime != now.MatTime)
                {
                    _dirtyRaces.Add(s.A.RaceId);
                }
                if (old.Status == AthleteStatus.Finished) _finishedTotal--;
                if (now.Status == AthleteStatus.Finished) _finishedTotal++;
                s.Result = now;
                changed.Add(s);
            }
            _dirty.Clear();

            foreach (int raceId in _dirtyRaces)
            {
                if (_byRace.TryGetValue(raceId, out var list)) Rank(raceId, list, changed);
            }
            _dirtyRaces.Clear();

            var result = new List<AthleteResult>(changed.Count);
            foreach (var s in changed) result.Add(s.Result);
            return result;
        }
    }

    private void Rank(int raceId, List<State> list, HashSet<State> changed)
    {
        var finished = new List<State>();
        int started = 0;
        foreach (var s in list)
        {
            var st = s.Result.Status;
            if (st is not (AthleteStatus.Registered or AthleteStatus.Dns)) started++;
            if (st == AthleteStatus.Finished) finished.Add(s);
            else if (s.Result.OverallRank is not null || s.Result.CategoryRank is not null)
            {
                s.Result = s.Result with { OverallRank = null, CategoryRank = null };
                changed.Add(s);
            }
        }

        finished.Sort(static (x, y) =>
        {
            int c = Nullable.Compare(x.Result.GunTime, y.Result.GunTime);
            if (c != 0) return c;
            // Mat Time boş olan, eşit Gun Time'da sona (Nullable.Compare boşu öne alırdı).
            c = (x.Result.MatTime, y.Result.MatTime) switch
            {
                (null, null) => 0,
                (null, _) => 1,
                (_, null) => -1,
                var (mx, my) => mx.Value.CompareTo(my.Value),
            };
            return c != 0 ? c : string.CompareOrdinal(x.A.Bib, y.A.Bib);
        });

        var categoryCounters = new Dictionary<(string, string), int>();
        for (int i = 0; i < finished.Count; i++)
        {
            var s = finished[i];
            var key = (s.A.Gender, s.A.AgeCategory);
            int cat = categoryCounters.GetValueOrDefault(key) + 1;
            categoryCounters[key] = cat;
            if (s.Result.OverallRank != i + 1 || s.Result.CategoryRank != cat)
            {
                s.Result = s.Result with { OverallRank = i + 1, CategoryRank = cat };
                changed.Add(s);
            }
        }
        _summaries[raceId] = new RaceSummary(raceId, list.Count, started, finished.Count);
    }

    private AthleteResult Derive(State s)
    {
        var a = s.A;
        DateTime? first = null, last = null;
        foreach (var list in s.ByPoint)
        {
            if (list is null) continue;
            foreach (var c in list)
            {
                if (first is null || c.First < first) first = c.First;
                if (last is null || c.Last > last) last = c.Last;
            }
        }

        var splits = new TimeSpan?[_checkIdx.Length];
        TimeSpan[] laps = [];
        TimeSpan? gunTime = null, matTime = null;
        bool startMissing = false, finished = false, active = false;
        DateTime? finishTime = null;

        // Resmi start yoksa geçerli start/finish geçişi belirlenemez: Gun Time ve Mat Time boş kalır (tahmin edilmez).
        if (_races.TryGetValue(a.RaceId, out var race) && OfficialStartOf(a) is DateTime gun)
        {
            DateTime? chipStart = ChipStartOf(s, gun);

            var from = (chipStart ?? gun).AddSeconds(race.MinLapSeconds);
            List<DateTime>? fin = null;
            foreach (int pi in _finishIdx)
            {
                if (s.ByPoint[pi] is not { } list) continue;
                foreach (var c in list)
                {
                    if (c.First >= from) (fin ??= []).Add(c.First);
                }
            }

            int needed = Math.Max(1, race.Laps);
            if (fin is not null)
            {
                fin.Sort();
                int n = Math.Min(fin.Count, needed);
                laps = new TimeSpan[n];
                var prev = chipStart ?? gun;
                for (int i = 0; i < n; i++)
                {
                    laps[i] = fin[i] - prev;
                    prev = fin[i];
                }
                if (fin.Count >= needed)
                {
                    finished = true;
                    var f = fin[needed - 1];
                    finishTime = f;
                    gunTime = f - gun;
                    // Onaylı kural (Revizyon 09): start matı okuması yoksa Mat Time BOŞ; Gun Time'a eşitlenmez.
                    matTime = chipStart is DateTime cs ? f - cs : null;
                    startMissing = chipStart is null;
                }
            }

            for (int k = 0; k < _checkIdx.Length; k++)
            {
                if (s.ByPoint[_checkIdx[k]] is not { } list) continue;
                foreach (var c in list)
                {
                    if (c.First < gun) continue;
                    var split = c.First - gun;
                    if (splits[k] is null || split < splits[k]) splits[k] = split;
                }
                if (splits[k] is not null) active = true;
            }
            active |= chipStart is not null || fin is not null;
        }

        var status = a.StatusOverride
            ?? (finished ? AthleteStatus.Finished : active ? AthleteStatus.Started : AthleteStatus.Registered);
        return new AthleteResult(a.Id, status, gunTime, matTime, first, last, splits, laps, null, null, startMissing, s.Reads, finishTime);
    }

    /// <summary>
    /// Sporcunun resmi start zamanı: yarış grubunun resmi startı. Gruba özel start zamanı Manuel Start ekranıyla
    /// eklenecek; o zamana dek parkur mesafesinin start zamanı kullanılır (farklı mesafeler farklı start alabilir).
    /// Start verilmemişse null.
    /// </summary>
    private DateTime? OfficialStartOf(Athlete a) =>
        _races.TryGetValue(a.RaceId, out var race) ? race.GunTime : null;

    /// <summary>Sporcunun resmi start zamanı (bkz. <see cref="OfficialStartOf"/>); verilmemişse null.</summary>
    public DateTime? GetOfficialStart(int athleteId)
    {
        lock (_gate) return _byId.TryGetValue(athleteId, out var s) ? OfficialStartOf(s.A) : null;
    }

    private DateTime? ChipStartOf(State s, DateTime gun)
    {
        DateTime? chipStart = null;
        foreach (int pi in _startIdx)
        {
            if (s.ByPoint[pi] is not { } list) continue;
            foreach (var c in list)
            {
                if (c.Last < gun.AddSeconds(-2) || c.First > gun.AddHours(1)) continue;
                var t = c.Last < gun ? gun : c.Last;
                if (chipStart is null || t < chipStart) chipStart = t;
            }
        }
        return chipStart;
    }

    /// <summary>
    /// Sporcunun geçerli start matı geçişi (start matındaki son görülme). Resmi start verilmemişse ya da geçerli
    /// start okuması yoksa null döner; bu durumda Mat Time UYDURULMAZ.
    /// </summary>
    public DateTime? GetChipStart(int athleteId)
    {
        lock (_gate)
        {
            if (!_byId.TryGetValue(athleteId, out var s) || OfficialStartOf(s.A) is not DateTime gun) return null;
            return ChipStartOf(s, gun);
        }
    }

    /// <summary>
    /// Revizyon 12: bir parkur mesafesindeki sporculardan her noktada GEÇERLİ geçişi olanların sayısı (anahtar: nokta no).
    /// Sonuç hesabıyla aynı kurallar: Start = geçerli start matı geçişi (Mat Time'da kullanılan); TP = resmi starttan sonraki
    /// geçiş (ara süre); Finish = geçerli finish (gerekli tur sayısı tamamlanmış; sporcu bitişini yaptığı noktada sayılır).
    /// Resmi start verilmemişse geçerli geçiş yoktur (0). Tekrar okumalar sayıyı artırmaz; sporcu her noktada bir kez sayılır.
    /// Ham okumalardan beslendiği için sonradan eklenen okumalar (ör. içe aktarılan ara nokta kayıtları) da sayıya yansır.
    /// </summary>
    public Dictionary<int, int> CountAthletesAtPoints(int raceId)
    {
        lock (_gate)
        {
            var counts = new Dictionary<int, int>();
            if (!_byRace.TryGetValue(raceId, out var list)) return counts;
            foreach (var s in list)
            {
                if (OfficialStartOf(s.A) is not DateTime gun) continue;
                for (int i = 0; i < s.ByPoint.Length; i++)
                {
                    if (s.ByPoint[i] is not { Count: > 0 } crossings) continue;
                    bool valid = _points[i].Kind switch
                    {
                        PointKind.Start => crossings.Any(c => !(c.Last < gun.AddSeconds(-2) || c.First > gun.AddHours(1))),
                        PointKind.Finish => s.Result.FinishTime is DateTime f && crossings.Any(c => c.First == f),
                        _ => crossings.Any(c => c.First >= gun),
                    };
                    if (valid) counts[_points[i].Id] = counts.GetValueOrDefault(_points[i].Id) + 1;
                }
            }
            return counts;
        }
    }

    public AthleteResult? GetResult(int athleteId)
    {
        lock (_gate) return _byId.TryGetValue(athleteId, out var s) ? s.Result : null;
    }

    public Athlete? GetAthlete(int athleteId)
    {
        lock (_gate) return _byId.TryGetValue(athleteId, out var s) ? s.A : null;
    }

    public Athlete? FindByBib(string bib)
    {
        lock (_gate) return _byBib.TryGetValue(bib, out var s) ? s.A : null;
    }

    public Athlete? FindByChip(string chip)
    {
        lock (_gate) return _byChip.TryGetValue(chip, out var s) ? s.A : null;
    }

    public IReadOnlyList<CrossingInfo> GetCrossings(int athleteId)
    {
        lock (_gate)
        {
            var result = new List<CrossingInfo>();
            if (!_byId.TryGetValue(athleteId, out var s)) return result;
            for (int i = 0; i < s.ByPoint.Length; i++)
            {
                if (s.ByPoint[i] is not { } list) continue;
                foreach (var c in list) result.Add(new CrossingInfo(_points[i].Id, c.First, c.Last, c.Reads, c.Manual));
            }
            result.Sort((x, y) => x.First.CompareTo(y.First));
            return result;
        }
    }

    /// <summary>
    /// Sol panelin özel grupları (Revizyon 06): tüm sporcular, Kayıtsız (ad/soyad yok) ve kayıtlı ama mesafesi atanmamış
    /// (mesafe kaydı yok). Kayıtsız satırlar "mesafesi atanmamış" sayılmaz; iki grup birbirinden ayrıdır.
    /// Start alan = durumu Bekliyor ve DNS dışında olan; finish = geçerli finish.
    /// </summary>
    public PanelCounts GetPanelCounts()
    {
        lock (_gate)
        {
            int[] all = new int[3], unregistered = new int[3], unassigned = new int[3];
            var groups = new Dictionary<int, int[]>();
            foreach (var s in _byId.Values)
            {
                var st = s.Result.Status;
                bool started = st is not (AthleteStatus.Registered or AthleteStatus.Dns);
                bool finished = st == AthleteStatus.Finished;
                Count(all);
                if (s.A.IsUnregistered) Count(unregistered);
                else if (!_races.ContainsKey(s.A.RaceId)) Count(unassigned);
                if (s.A.GroupId != RaceGroup.None)
                {
                    if (!groups.TryGetValue(s.A.GroupId, out var g)) groups[s.A.GroupId] = g = new int[3];
                    Count(g);
                }

                void Count(int[] c)
                {
                    c[0]++;
                    if (started) c[1]++;
                    if (finished) c[2]++;
                }
            }
            return new PanelCounts(
                new RaceSummary(0, all[0], all[1], all[2]),
                new RaceSummary(0, unregistered[0], unregistered[1], unregistered[2]),
                new RaceSummary(0, unassigned[0], unassigned[1], unassigned[2]),
                groups.ToDictionary(kv => kv.Key, kv => new RaceSummary(kv.Key, kv.Value[0], kv.Value[1], kv.Value[2])));
        }
    }

    public RaceSummary GetSummary(int raceId)
    {
        lock (_gate)
        {
            return _summaries.TryGetValue(raceId, out var s)
                ? s
                : new RaceSummary(raceId, _byRace.TryGetValue(raceId, out var l) ? l.Count : 0, 0, 0);
        }
    }

    public IReadOnlyList<UnknownTag> GetUnknownTags()
    {
        lock (_gate)
        {
            return [.. _unknown.Select(kv => new UnknownTag(kv.Key, kv.Value.First, kv.Value.Last, kv.Value.Count, kv.Value.LastPointId))
                .OrderByDescending(u => u.Last)];
        }
    }
}
