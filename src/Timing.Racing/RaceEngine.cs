namespace Timing.Racing;

/// <summary>
/// Yarış sonuç motoru. Ham okumaları sporcu başına "geçiş"lere toplar ve Gun Time, Mat Time,
/// ara süreler, tur süreleri, sıralama ve durum hesaplar. Tümü bellekte tutulur; veritabanındaki
/// ham okumalardan her zaman yeniden kurulabilir. Okuma sırasından bağımsız aynı sonucu üretir.
///
/// Kurallar:
///  • Aynı noktada, birbirine <c>crossingGap</c>'ten yakın okumalar tek geçiş sayılır (ilk görülme / son görülme).
///  • Resmi start = sporcunun yarış grubunun resmi start zamanı (<see cref="OfficialStartOf"/>; şimdilik parkur mesafesinin start zamanı).
///  • Start matı geçişi = start noktasındaki geçişin SON görülme zamanı (resmi starttan önceyse resmi start); geçiş resmi start ile
///    Start Geçiş Penceresi (Revizyon 36; mesafeye özel ya da yarışın genel değeri) arasında başlamalıdır.
///  • Finish = finish noktasındaki geçişin İLK görülme zamanı; tur sayısı kadar geçiş gerekir.
///  • Revizyon 15-B: parkuru tanımlı mesafede Start / Finish noktaları parkurdakilerdir (mesafe başına farklı lokasyon); parkur
///    yoksa tüm Start / Finish türündeki noktalar. Ortak halıda (<see cref="StartFinishLayout.Shared"/>) Finish noktası start matı da
///    sayılır: start = resmi starttan sonraki ilk geçiş (Min Lap Time dolmadan ve ilk ara nokta geçişinden önce); finish = ondan
///    sonraki, Min Lap Time'ı dolduran ve (varsa) ilk ara nokta geçişinden sonraki geçiş. Start geçişi finish sayılmaz.
///  • Okumaların geliş sırası (canlı, sonradan içe aktarılan Start / TP / Finish dosyaları) sonucu değiştirmez; yalnızca reader'ın
///    özgün geçiş zamanları kullanılır.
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
        // Revizyon 34: geçişteki reader (ham chip) okuması sayısı; 0 ise geçiş yalnızca elle girilmiştir.
        public int RealReads;
    }

    private sealed class State
    {
        public required Athlete A;
        public List<Crossing>?[] ByPoint = [];
        // Revizyon 34: yetkili onaylı düzeltme (nokta no → tek geçiş). Ham geçişler (ByPoint) değişmez; sonuç hesabı düzeltmeyi kullanır.
        public Dictionary<int, List<Crossing>>? Overrides;
        // Revizyon 95: ortak Start / Finish halısında yuvaya özel düzeltme (nokta no → sırasıyla (düzeltilen zaman, yeni zaman)). Noktadaki bütün
        // geçişler değil, YALNIZCA düzeltilen geçiş değişir — START düzeltmesi FINISH'i (ya da tersi) silmez. Ham geçişler değişmez.
        public Dictionary<int, List<(DateTime Replaced, DateTime Time)>>? SlotOverrides;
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
    // Revizyon 84: mesafe başına yarış denemesi kesim zamanı ("Yarışı Sıfırla"). Tamamı bu andan önce kalan geçişler sonuç hesabına girmez;
    // ham geçişler (ByPoint) ve düzeltmeler bellekte / veritabanında değişmez.
    private readonly Dictionary<int, DateTime> _readCutoffs = [];
    private readonly Dictionary<int, RaceSummary> _summaries = [];
    // Revizyon 15: mesafe parkurlarının nokta sırası (nokta no). Yalnızca ara süre gösterimi ve F.Lap için; resmi süreleri etkilemez.
    private readonly Dictionary<int, int[]> _coursePoints = [];
    private readonly Dictionary<int, CourseStop[]> _courseStops = [];
    // Revizyon 15-B: mesafe başına Start ve Finish nokta dizinleri (parkurdan; parkur yoksa tüm Start / Finish noktaları).
    private readonly Dictionary<int, (int[] Start, int[] Finish)> _ends = [];
    /// <summary>Revizyon 16: mesafenin parkurundaki ara noktalar (_checkIdx sırasına göre). Parkuru olmayan mesafede null = tüm ara noktalar.</summary>
    private readonly Dictionary<int, bool[]?> _courseChecks = [];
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
            _courseStops.Clear();
            _ends.Clear();
            _courseChecks.Clear();

            foreach (var a in athletes) AddAthlete(a);
        }
    }

    private int[] IndicesOf(PointKind kind) =>
        [.. Enumerable.Range(0, _points.Length).Where(i => _points[i].Kind == kind)];

    /// <summary>
    /// Organizasyondaki TÜM ara kontrol noktaları (sporcunun parkurundan bağımsız; motorun iç dizini). Revizyon 32: sonuç görünümü ve
    /// dışa aktarma bunu KULLANMAZ — mesafenin kendi noktaları <see cref="GetCourseSlots"/>, değerler <see cref="AthleteResult.CourseSplits"/>
    /// ve <see cref="AthleteResult.CoursePasses"/>.
    /// </summary>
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

    /// <summary>
    /// Revizyon 15: mesafelerin parkur sırası (anahtar: mesafe no; değer: noktalar sırasıyla). Listede olmayan mesafe
    /// varsayılan parkuru (tüm noktalar) kullanır. Yalnızca ara süre gösterimini (Lap Time), F.Lap ve şüpheli etap
    /// işaretini etkiler; Gun Time, Mat Time, sıralama ve geçişler değişmez.
    /// </summary>
    public void SetCourses(IReadOnlyDictionary<int, IReadOnlyList<int>> pointIdsByRace)
    {
        lock (_gate)
        {
            _coursePoints.Clear();
            foreach (var (raceId, ids) in pointIdsByRace) _coursePoints[raceId] = [.. ids];
            _courseStops.Clear();
            _ends.Clear();
            _courseChecks.Clear();
            foreach (var list in _byRace.Values)
            {
                foreach (var s in list) MarkDirty(s);
            }
        }
    }

    /// <summary>
    /// Revizyon 27: parkuru kaydedilmemiş (varsayılan) mesafede nokta bu mesafeye ait mi? Start ve Finish her zaman; ara nokta yalnızca
    /// km değeri mesafe uzunluğundan küçükse (ör. 10K mesafesinde 5K, 15K değil). Uzunluk ya da noktanın km'si bilinmiyorsa (0) nokta
    /// dahil edilir (önceki davranış). Kayıtlı parkuru olan mesafeyi etkilemez.
    /// </summary>
    public static bool InDefaultCourse(TimingPoint point, double raceLengthM) =>
        point.Kind != PointKind.Checkpoint || raceLengthM <= 0 || point.DistanceM <= 0 || point.DistanceM < raceLengthM;

    private double RaceLength(int raceId) => _races.TryGetValue(raceId, out var r) ? r.DistanceM : 0;

    /// <summary>Revizyon 31: ana Finish noktasının dizini (sıradaki ilk Finish; yoksa −1). Parkuru kaydedilmemiş mesafelerin Finish'i.</summary>
    private int MainFinishIndex => _finishIdx.Length > 0 ? _finishIdx[0] : -1;

    /// <summary>
    /// Revizyon 31: durak numarasının noktası. 0 .. ara nokta sayısı − 1: ara nokta (TP); sonrası: başka mesafenin Finish noktasının bu mesafede
    /// ara nokta olarak kullanılması (<c>_finishIdx[k − ara nokta sayısı]</c>). Resmi <see cref="AthleteResult.Splits"/> yalnızca TP'leri taşır.
    /// </summary>
    private int StopPoint(int k) => k < _checkIdx.Length ? _checkIdx[k] : _finishIdx[k - _checkIdx.Length];

    /// <summary>Revizyon 90: en az bu kadar ara nokta, finish okumasından sonra parkur sırasıyla ve zaman sırasıyla geçilmişse okuma finiş değildir.</summary>
    public const int ContinuationEvidence = 2;

    /// <summary>
    /// Revizyon 90: sporcu <paramref name="after"/> anından sonra parkurundaki ara noktaların en az <see cref="ContinuationEvidence"/> tanesini
    /// parkur sırasıyla ve artan zamanla (gerçek reader okumasıyla) geçti mi — yani yarışa devam etti mi. Çok turlu mesafede (Finish her turda
    /// geçilir) uygulanmaz.
    /// </summary>
    private bool ContinuedAfter(State s, Race race, DateTime after)
    {
        if (race.Laps > 1) return false;
        int found = 0;
        var last = after;
        foreach (var stop in StopsOf(race.Id))
        {
            if (stop.IsFinish || stop.CheckIndex < 0 || At(s, StopPoint(stop.CheckIndex)) is not { } list) continue;
            DateTime? next = null;
            foreach (var c in list)
            {
                if (c.RealReads > 0 && c.First > last && (next is null || c.First < next)) next = c.First;
            }
            if (next is not { } t) continue;
            last = t;
            if (++found >= ContinuationEvidence) return true;
        }
        return false;
    }

    /// <summary>
    /// Revizyon 31: kayıtlı parkurda mesafenin Finish'i — parkur sırasındaki SON Finish türü nokta (yoksa −1). Parkurda ondan önceki Finish
    /// türü noktalar (başka mesafenin Finish'i) bu mesafede ara nokta gibi kullanılır.
    /// </summary>
    private int CourseFinishOf(IReadOnlyList<int> order)
    {
        for (int i = order.Count - 1; i >= 0; i--)
        {
            if (_points[order[i]].Kind == PointKind.Finish) return order[i];
        }
        return -1;
    }

    /// <summary>Mesafenin Start'tan sonraki durakları (ara noktalar, en sonda Finish). Parkuru yoksa mesafeye ait noktalar (<see cref="InDefaultCourse"/>) sırasıyla.</summary>
    private CourseStop[] StopsOf(int raceId)
    {
        if (_courseStops.TryGetValue(raceId, out var cached)) return cached;
        double length = RaceLength(raceId);
        bool saved = _coursePoints.TryGetValue(raceId, out var ids);
        List<int> order = saved
            ? [.. ids!.Where(_pointIndex.ContainsKey).Select(id => _pointIndex[id])]
            : [.. Enumerable.Range(0, _points.Length).Where(pi => InDefaultCourse(_points[pi], length) && (_points[pi].Kind != PointKind.Finish || pi == MainFinishIndex))];
        int ownFinish = saved ? CourseFinishOf(order) : -1;
        var stops = new List<CourseStop>();
        foreach (int pi in order)
        {
            switch (_points[pi].Kind)
            {
                case PointKind.Checkpoint:
                    int k = Array.IndexOf(_checkIdx, pi);
                    if (k >= 0) stops.Add(new CourseStop(k, false));
                    break;
                case PointKind.Finish when saved && pi != ownFinish:
                    // Revizyon 31: başka mesafenin Finish noktası bu parkurda ara nokta (TP) olarak.
                    int fi = Array.IndexOf(_finishIdx, pi);
                    if (fi >= 0) stops.Add(new CourseStop(_checkIdx.Length + fi, false));
                    break;
                case PointKind.Finish:
                    if (!stops.Any(x => x.IsFinish)) stops.Add(CourseStop.Finish);
                    break;
            }
        }
        // Finish her zaman en sonda (parkur kuralı); varsa sonrasındaki noktalar etap hesabına alınmaz.
        int f = stops.FindIndex(x => x.IsFinish);
        if (f >= 0 && f < stops.Count - 1) stops.RemoveRange(f + 1, stops.Count - f - 1);
        return _courseStops[raceId] = [.. stops];
    }

    /// <summary>Revizyon 15-B: mesafenin Start ve Finish noktaları (dizin). Parkurda yoksa tüm Start / Finish türündeki noktalar.</summary>
    private (int[] Start, int[] Finish) EndsOf(int raceId)
    {
        if (_ends.TryGetValue(raceId, out var cached)) return cached;
        // Revizyon 31: parkuru kaydedilmemiş mesafenin Finish'i ana Finish'tir (sıradaki ilk Finish); ek Finish noktaları kendiliğinden eklenmez.
        int[] start = _startIdx, finish = MainFinishIndex >= 0 ? [MainFinishIndex] : [];
        if (_coursePoints.TryGetValue(raceId, out var ids))
        {
            var idx = ids.Where(_pointIndex.ContainsKey).Select(id => _pointIndex[id]).ToList();
            int[] s = [.. idx.Where(i => _points[i].Kind == PointKind.Start)];
            // Revizyon 31: mesafenin Finish'i parkurdaki SON Finish türü noktadır (her mesafe kendi Finish ölçüm noktasını kullanır;
            // başka mesafenin Finish noktasındaki okuma bu mesafenin sporcusu için finish sayılmaz). Öndeki Finish türü noktalar ara noktadır.
            int own = CourseFinishOf(idx);
            int[] f = own >= 0 ? [own] : [];
            // Revizyon 15-B düzeltmesi: parkurda Start yoksa start halısı da yoktur (başka mesafenin Start'ı kullanılmaz):
            // Gun Time resmi starttan hesaplanır, Mat Time ve F.Lap boş kalır. Finish her parkurda bulunur.
            start = s;
            if (f.Length > 0) finish = f;
        }
        return _ends[raceId] = (start, finish);
    }

    /// <summary>
    /// Revizyon 16: ara nokta (TP) k bu mesafenin parkurunda mı? Parkuru olmayan (eski, varsayılan) mesafede tüm ara noktalar geçerlidir.
    /// Başka mesafenin TP'sindeki okuma bu mesafenin sporcusu için geçiş süresi üretmez.
    /// </summary>
    private bool InCourse(int raceId, int k)
    {
        if (k >= _checkIdx.Length) return StopsOf(raceId).Any(x => !x.IsFinish && x.CheckIndex == k); // Revizyon 31: Finish noktası ara nokta olarak
        if (!_courseChecks.TryGetValue(raceId, out var mask))
        {
            mask = null;
            if (_coursePoints.TryGetValue(raceId, out var ids))
            {
                mask = new bool[_checkIdx.Length];
                foreach (int id in ids)
                {
                    if (_pointIndex.TryGetValue(id, out int pi) && Array.IndexOf(_checkIdx, pi) is int c and >= 0) mask[c] = true;
                }
            }
            else
            {
                // Revizyon 27: varsayılan parkurda başka mesafenin (km'si bu mesafeden uzun) ara noktası bu sporcuya geçiş üretmez.
                double length = RaceLength(raceId);
                if (_checkIdx.Any(pi => !InDefaultCourse(_points[pi], length)))
                {
                    mask = [.. _checkIdx.Select(pi => InDefaultCourse(_points[pi], length))];
                }
            }
            _courseChecks[raceId] = mask;
        }
        return mask is null || mask[k];
    }

    /// <summary>
    /// Revizyon 50: "Start / Finish Aynı Yer" (ortak halı) işaretli ve parkurunda ayrı Start noktası olmayan mesafenin start halısı = kendi
    /// Finish noktası (dizin). Değilse null. Eski program yarışlarında parkurda ayrı Start bulunduğundan bu yol kullanılmaz (davranış aynı).
    /// </summary>
    private int? SharedMatIndex(int raceId)
    {
        if (!_races.TryGetValue(raceId, out var race) || race.Layout != StartFinishLayout.Shared) return null;
        var (start, finish) = EndsOf(raceId);
        return start.Length == 0 && finish.Length > 0 ? finish[0] : null;
    }

    /// <summary>Revizyon 15-B: mesafenin Start ve Finish nokta numaraları (sonuç hesabında kullanılanlar).</summary>
    public (IReadOnlyList<int> Start, IReadOnlyList<int> Finish) GetEndPoints(int raceId)
    {
        lock (_gate)
        {
            var (s, f) = EndsOf(raceId);
            return ([.. s.Select(i => _points[i].Id)], [.. f.Select(i => _points[i].Id)]);
        }
    }

    /// <summary>
    /// Revizyon 17: mesafenin Geçiş Süreleri sırası — <see cref="AthleteResult.CoursePasses"/> ile aynı sıra ve uzunlukta:
    /// Start (parkurda tanımlıysa), parkurdaki ara noktalar, en sonda Finish.
    /// </summary>
    public IReadOnlyList<TimingPoint> GetCourseLayout(int raceId) => [.. GetCourseSlots(raceId).Select(s => s.Point)];

    /// <summary>
    /// Revizyon 32: mesafenin KENDİ parkur noktaları ve bu parkurdaki rolleri (<see cref="GetCourseLayout"/> ve
    /// <see cref="AthleteResult.CoursePasses"/> / <see cref="AthleteResult.CourseSplits"/> ile aynı sıra ve uzunlukta). Rol noktanın
    /// türünden değil parkurdaki yerinden gelir: başka mesafenin Finish noktası bu parkurda ara nokta ise rolü
    /// <see cref="PointKind.Checkpoint"/>'tir (Revizyon 31). Parkurda tanımlı olmayan nokta listede YOKTUR.
    /// </summary>
    public IReadOnlyList<CourseLayoutSlot> GetCourseSlots(int raceId)
    {
        lock (_gate)
        {
            var (start, finish) = EndsOf(raceId);
            var list = new List<CourseLayoutSlot>();
            if (start.Length > 0) list.Add(new(_points[start[0]], PointKind.Start));
            else if (SharedMatIndex(raceId) is int mat) list.Add(new(_points[mat], PointKind.Start)); // Revizyon 50: ortak halıda Start = Finish noktası
            foreach (var stop in StopsOf(raceId))
            {
                if (!stop.IsFinish) list.Add(new(_points[StopPoint(stop.CheckIndex)], PointKind.Checkpoint));
                else list.Add(new(_points[finish.Length > 0 ? finish[0] : _finishIdx[0]], PointKind.Finish)); // durakta Finish varsa Finish noktası vardır
            }
            return list;
        }
    }

    private Dictionary<int, DateTime> _groupGun = [];

    /// <summary>
    /// Revizyon 21: yarış gruplarının kendi resmi start zamanları (yalnızca verilmiş olanlar). Grubu start almış sporcunun Gun Time'ı ve
    /// geçerli start halısı penceresi grubun startına göre hesaplanır; grubu start almamışsa mesafenin startı kullanılır.
    /// </summary>
    public void SetGroupStarts(IEnumerable<RaceGroup> groups)
    {
        lock (_gate)
        {
            var map = groups.Where(g => g.GunTime is not null).ToDictionary(g => g.Id, g => g.GunTime!.Value);
            bool same = map.Count == _groupGun.Count && map.All(kv => _groupGun.TryGetValue(kv.Key, out var v) && v == kv.Value);
            if (same) return;
            var changed = map.Keys.Union(_groupGun.Keys).Where(id => !map.TryGetValue(id, out var a) || !_groupGun.TryGetValue(id, out var b) || a != b).ToHashSet();
            _groupGun = map;
            foreach (var s in _byId.Values.Where(s => changed.Contains(s.A.GroupId)))
            {
                MarkDirty(s);
                _dirtyRaces.Add(s.A.RaceId);
            }
        }
    }

    public void UpsertRace(Race race)
    {
        lock (_gate)
        {
            _races[race.Id] = race;
            // Revizyon 27: varsayılan parkur mesafe uzunluğuna bağlıdır; uzunluk değişince yeniden kurulur.
            _courseStops.Remove(race.Id);
            _courseChecks.Remove(race.Id);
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
    /// Revizyon 77: yalnızca e-posta / telefon alanlarını değiştirir (geçişler, mesafe, grup, chip ve sonuç hesabı DEĞİŞMEZ). Sonuç satırı
    /// güncel sporcu bilgisini taşısın diye sporcu yeniden hesaplanmak üzere işaretlenir. Değişen sporcu sayısını döner.
    /// </summary>
    public int SetContacts(IReadOnlyList<(int AthleteId, string Email, string Phone)> contacts)
    {
        lock (_gate)
        {
            int changed = 0;
            foreach (var (id, email, phone) in contacts)
            {
                if (!_byId.TryGetValue(id, out var s) || (s.A.Email == email && s.A.Phone == phone)) continue;
                s.A = s.A with { Email = email, Phone = phone };
                MarkDirty(s);
                changed++;
            }
            return changed;
        }
    }

    /// <summary>
    /// Sporcuların yarış grubunu değiştirir. Değişen sporcu sayısını döner. Revizyon 49 (denetim bulgusu): grubun kendi resmi startı varsa
    /// (Revizyon 21, <see cref="OfficialStartOf"/>) Gun Time ve start penceresi değişir; resmi startı değişen sporcu yeniden hesaplanır. Önceden
    /// "grup sonucu etkilemez" varsayımıyla hesap yapılmıyor, sonuç ancak yeni okuma gelince / yeniden açılınca düzeliyordu.
    /// </summary>
    public int SetGroups(IReadOnlyCollection<int> athleteIds, int groupId)
    {
        lock (_gate)
        {
            int changed = 0;
            foreach (int id in athleteIds)
            {
                if (!_byId.TryGetValue(id, out var s) || s.A.GroupId == groupId) continue;
                var before = OfficialStartOf(s.A);
                s.A = s.A with { GroupId = groupId };
                changed++;
                if (OfficialStartOf(s.A) != before)
                {
                    MarkDirty(s);
                    _dirtyRaces.Add(s.A.RaceId);
                }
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

    /// <summary>
    /// Revizyon 34: gerçek ölçümün yetkili onaylı düzeltmesi. Sonuç hesabı bu noktada YALNIZCA verilen zamanı kullanır; ham geçişler
    /// (reader okumaları) silinmez, değişmez (<see cref="GetCrossings"/> onları göstermeye devam eder). <paramref name="time"/> null ise
    /// düzeltme kaldırılır. Sporcu ya da nokta bulunamazsa false.
    /// </summary>
    public bool SetOverride(int athleteId, int pointId, DateTime? time)
    {
        lock (_gate)
        {
            if (!_byId.TryGetValue(athleteId, out var s) || !_pointIndex.TryGetValue(pointId, out int pi)) return false;
            if (time is DateTime t)
            {
                (s.Overrides ??= [])[pi] = [new Crossing { First = t, Last = t, Reads = 1, RealReads = 0, Manual = true }];
            }
            else if (s.Overrides is { } o)
            {
                o.Remove(pi);
                if (o.Count == 0) s.Overrides = null;
            }
            MarkDirty(s);
            return true;
        }
    }

    /// <summary>
    /// Revizyon 95: ortak Start / Finish halısında yuvaya özel yetkili düzeltme. Noktadaki geçişlerden <paramref name="replaced"/> zamanını içeren
    /// (±2 sn) geçiş sonuç hesabında <paramref name="time"/> ile değiştirilir; diğer geçişler (ör. START düzeltilirken FINISH) aynen kalır. Düzeltmeler
    /// verildiği sırayla uygulanır. Ham geçişler silinmez / değişmez. Sporcu ya da nokta bulunamazsa false.
    /// </summary>
    public bool SetSlotOverride(int athleteId, int pointId, DateTime replaced, DateTime time)
    {
        lock (_gate)
        {
            if (!_byId.TryGetValue(athleteId, out var s) || !_pointIndex.TryGetValue(pointId, out int pi)) return false;
            s.SlotOverrides ??= [];
            if (!s.SlotOverrides.TryGetValue(pi, out var list)) s.SlotOverrides[pi] = list = [];
            list.Add((replaced, time));
            MarkDirty(s);
            return true;
        }
    }

    /// <summary>Revizyon 95: nokta, sporcunun mesafesinde ortak Start / Finish halısı mı (START ve FINISH aynı noktada).</summary>
    public bool IsSharedMatOf(int athleteId, int pointId)
    {
        lock (_gate)
        {
            return _byId.TryGetValue(athleteId, out var s) && _pointIndex.TryGetValue(pointId, out int pi) && SharedMatIndex(s.A.RaceId) == pi;
        }
    }

    /// <summary>Revizyon 95: yuvaya özel düzeltmeleri geçiş listesine uygular (yeni liste; kaynak liste değişmez).</summary>
    private static List<Crossing>? ApplySlotOverrides(List<Crossing>? source, List<(DateTime Replaced, DateTime Time)> edits)
    {
        var list = source is null ? [] : new List<Crossing>(source);
        var tolerance = TimeSpan.FromSeconds(2);
        foreach (var (replaced, time) in edits)
        {
            int hit = list.FindIndex(c => c.RealReads == 0 && c.First == replaced);
            if (hit < 0) hit = list.FindIndex(c => replaced >= c.First - tolerance && replaced <= c.Last + tolerance);
            if (hit >= 0) list.RemoveAt(hit);
            list.Add(new Crossing { First = time, Last = time, Reads = 1, RealReads = 0, Manual = true });
        }
        list.Sort((a, b) => a.First.CompareTo(b.First));
        return list.Count > 0 ? list : null;
    }

    /// <summary>Revizyon 34: sporcunun etkin düzeltmeleri (nokta no → zaman).</summary>
    public IReadOnlyDictionary<int, DateTime> GetOverrides(int athleteId)
    {
        lock (_gate)
        {
            if (!_byId.TryGetValue(athleteId, out var s) || s.Overrides is null) return new Dictionary<int, DateTime>();
            return s.Overrides.ToDictionary(kv => _points[kv.Key].Id, kv => kv.Value[0].First);
        }
    }

    /// <summary>
    /// Sonuç hesabının kullandığı geçişler: düzeltme varsa o, yoksa ham geçişler. Revizyon 84: mesafenin kesim zamanı varsa tamamı bu andan önce
    /// kalan geçişler (önceki yarış denemesi) dışarıda kalır; kesimi aşan geçiş değiştirilmeden kullanılır (yapay zaman üretilmez).
    /// </summary>
    private List<Crossing>? At(State s, int pi)
    {
        var list = s.Overrides is { } o && o.TryGetValue(pi, out var l) ? l : s.ByPoint[pi];
        if (s.SlotOverrides is { } so && so.TryGetValue(pi, out var edits)) list = ApplySlotOverrides(list, edits);
        if (list is null || !_readCutoffs.TryGetValue(s.A.RaceId, out var cut)) return list;
        bool any = false;
        foreach (var c in list) if (c.Last < cut) { any = true; break; }
        if (!any) return list;
        var kept = list.Where(c => c.Last >= cut).ToList();
        return kept.Count > 0 ? kept : null;
    }

    /// <summary>
    /// Revizyon 84: mesafenin yarış denemesi kesim zamanı (null = kaldır). Mesafenin sporcuları yeniden hesaplanır. Ham geçişler değişmez.
    /// </summary>
    public void SetReadCutoff(int raceId, DateTime? cutoff)
    {
        lock (_gate)
        {
            if (cutoff is { } c) _readCutoffs[raceId] = c;
            else if (!_readCutoffs.Remove(raceId)) return;
            _dirtyRaces.Add(raceId);
            foreach (var s in _byId.Values) if (s.A.RaceId == raceId) MarkDirty(s);
        }
    }

    public DateTime? GetReadCutoff(int raceId)
    {
        lock (_gate) return _readCutoffs.TryGetValue(raceId, out var c) ? c : null;
    }

    /// <summary>Geçiş elle mi (reader okuması yok) ya da yetkili düzeltme mi.</summary>
    private static bool IsManual(State s, int pi, Crossing c) => (s.Overrides?.ContainsKey(pi) ?? false) || c.RealReads == 0;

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
                if (!manual) c.RealReads++;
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
        list.Insert(insertAt, new Crossing { First = time, Last = time, Reads = 1, RealReads = manual ? 0 : 1, Manual = manual });
    }

    private static void Merge(List<Crossing> list, int i)
    {
        var a = list[i];
        var b = list[i + 1];
        if (b.First < a.First) a.First = b.First;
        if (b.Last > a.Last) a.Last = b.Last;
        a.Reads += b.Reads;
        a.RealReads += b.RealReads;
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
        for (int pi0 = 0; pi0 < s.ByPoint.Length; pi0++)
        {
            if (At(s, pi0) is not { } list) continue;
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
        LapView? view = null;
        bool[]? reached = null;
        DateTime?[]? courseTimes = null;
        TimeSpan?[]? courseSplits = null;
        bool[]? courseManual = null;
        int earlyFinish = 0, contradictedFinish = 0;

        // Resmi start yoksa geçerli start/finish geçişi belirlenemez: Gun Time ve Mat Time boş kalır (tahmin edilmez).
        if (_races.TryGetValue(a.RaceId, out var race) && OfficialStartOf(a) is DateTime gun)
        {
            var (_, finishSet) = EndsOf(race.Id);
            bool shared = race.Layout == StartFinishLayout.Shared;
            var firstTp = shared ? FirstCoursePass(s, race.Id, gun) : null;
            var start = StartOf(s, race, gun, firstTp);
            DateTime? chipStart = start?.Time;

            var from = (chipStart ?? gun).AddSeconds(race.MinLapSeconds);
            List<DateTime>? fin = null;
            foreach (int pi in finishSet)
            {
                if (At(s, pi) is not { } list) continue;
                foreach (var c in list)
                {
                    if (c.First < from)
                    {
                        // Revizyon 42: En Kısa Geçerli Derece dolmadan gelen reader geçişi finiş sayılmaz (önceki davranış) ama uyarı olarak
                        // sayılır. Yalnızca resmi starttan sonra; ortak halıda start tarafındaki okumalar (start geçişi, tekrarları, ilk ara
                        // nokta geçişinden önceki her okuma) sayılmaz. Ham okuma ve sonuç değişmez.
                        if (race.MinLapSeconds > 0 && c.RealReads > 0 && c.First >= gun
                            && (!shared || (firstTp is DateTime tpEarly && c.First > tpEarly && !(start is { } st0 && c.First <= st0.Crossing.Last))))
                        {
                            earlyFinish++;
                        }
                        continue;
                    }
                    // Ortak halı: start geçişi ve ondan önceki / içindeki tekrar okumalar finish sayılmaz; finish ilk ara nokta geçişinden sonradır.
                    if (shared && (ReferenceEquals(c, start?.Crossing) || (start is { } st && c.First <= st.Crossing.Last) || (firstTp is DateTime tp && c.First <= tp))) continue;
                    // Revizyon 90: sporcu bu finish okumasından SONRA parkurda en az iki ara noktayı sırasıyla geçtiyse okuma KESİN olarak finiş
                    // değildir (yarışa devam etti) — finiş sayılmaz, uyarı olarak sayılır. Ham okuma silinmez; elle girilen geçiş ve çok turlu
                    // mesafe bu kurala girmez.
                    if (c.RealReads > 0 && ContinuedAfter(s, race, c.First))
                    {
                        contradictedFinish++;
                        continue;
                    }
                    (fin ??= []).Add(c.First);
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
                // Revizyon 16: geçiş süreleri yalnızca sporcunun kendi mesafesinin parkurundaki TP'lerden.
                if (!InCourse(race.Id, k) || At(s, _checkIdx[k]) is not { } list) continue;
                foreach (var c in list)
                {
                    if (c.First < gun) continue;
                    var split = c.First - gun;
                    if (splits[k] is null || split < splits[k]) splits[k] = split;
                }
                if (splits[k] is not null) active = true;
            }
            active |= chipStart is not null || fin is not null;

            // Revizyon 15: gösterim değerleri (Cumulative / Lap Time, F.Lap, şüpheli etap). Yukarıdaki resmi değerler değişmez.
            var stops = StopsOf(a.RaceId);
            // Revizyon 31: parkurda başka mesafenin Finish noktası ara nokta olarak varsa geçiş dizisi o noktalar için uzatılır (resmi Splits değişmez).
            int extra = stops.Any(x => !x.IsFinish && x.CheckIndex >= splits.Length) ? _finishIdx.Length : 0;
            var pass = new DateTime?[splits.Length + extra];
            for (int k = 0; k < splits.Length; k++) pass[k] = splits[k] is TimeSpan sp ? gun + sp : null;
            foreach (var stop in stops)
            {
                if (stop.IsFinish || stop.CheckIndex < splits.Length || At(s, StopPoint(stop.CheckIndex)) is not { } list) continue;
                foreach (var c in list)
                {
                    if (c.First < gun) continue;
                    pass[stop.CheckIndex] = c.First; // ara nokta kuralı: resmi starttan sonraki ilk geçiş
                    active = true;
                    break;
                }
            }
            // Revizyon 50: ortak Start / Finish halısında (parkurda ayrı Start yok) start geçişi Finish noktasındadır; Geçiş Süreleri'nde
            // Start ve Finish iki ayrı mantıksal geçiş olarak gösterilir (start = StartOf'un seçtiği geçiş, finish = sonraki geçerli geçiş).
            bool courseHasStart = EndsOf(race.Id).Start.Length > 0 || SharedMatIndex(race.Id) is not null;
            view = LapCalculator.Compute(race, gun, chipStart, pass, fin is { Count: > 0 } ? fin[0] : null, laps, stops,
                courseHasStart: courseHasStart, finish: finishTime);
            if (extra > 0) view = view with { Splits = view.Splits[..splits.Length], Suspicious = view.Suspicious[..splits.Length] };

            // Revizyon 24: parkurdaki her noktada geçerli geçiş var mı (Geçiş Süreleri düzeniyle aynı sıra). Yalnızca görünüm.
            reached = new bool[(courseHasStart ? 1 : 0) + stops.Length];
            // Revizyon 26: aynı düzende gerçek geçiş zamanları (yalnızca bilgi; tahmini geçiş hesabı bunları okur, hiçbir süreyi değiştirmez).
            courseTimes = new DateTime?[reached.Length];
            // Revizyon 34: geçişin kaynağı (elle girilen / düzeltilmiş → true). Yalnızca görünüm ve çıktı ayrımı.
            courseManual = new bool[reached.Length];
            int slot = 0;
            if (courseHasStart)
            {
                courseTimes[slot] = chipStart;
                courseManual[slot] = start is { } sp0 && IsManual(s, sp0.PointIndex, sp0.Crossing);
                reached[slot++] = chipStart is not null;
            }
            foreach (var stop in stops)
            {
                bool tp = !stop.IsFinish && stop.CheckIndex >= 0 && stop.CheckIndex < pass.Length && pass[stop.CheckIndex] is not null;
                courseTimes[slot] = stop.IsFinish ? (finished ? finishTime : null) : tp ? pass[stop.CheckIndex] : null;
                if (courseTimes[slot] is DateTime ct)
                {
                    courseManual[slot] = stop.IsFinish
                        ? finishSet.Any(fi => At(s, fi) is { } fl && fl.Any(c => c.First == ct && IsManual(s, fi, c)))
                        : At(s, StopPoint(stop.CheckIndex)) is { } tl && tl.Any(c => c.First == ct && IsManual(s, StopPoint(stop.CheckIndex), c));
                }
                reached[slot++] = stop.IsFinish ? finished : tp;
            }
            // Revizyon 32: resmi ara süreler sporcunun KENDİ parkur düzeninde (resmi starttan; Finish = Gun Time). Parkurda olmayan nokta yok.
            courseSplits = new TimeSpan?[courseTimes.Length];
            for (int i = 0; i < courseTimes.Length; i++) courseSplits[i] = courseTimes[i] is DateTime t ? t - gun : null;
        }

        var status = a.StatusOverride
            ?? (finished ? AthleteStatus.Finished : active ? AthleteStatus.Started : AthleteStatus.Registered);
        return new AthleteResult(a.Id, status, gunTime, matTime, first, last, splits, laps, null, null, startMissing, s.Reads, finishTime,
            view?.Splits, view?.Suspicious, view?.FirstLap, view?.FirstLapSuspicious ?? false, view?.AnySuspicious ?? false, view?.Course, reached, courseTimes, courseSplits, courseManual, earlyFinish, contradictedFinish);
    }

    /// <summary>
    /// Sporcunun resmi start zamanı: yarış grubunun kendi startı verilmişse o (Revizyon 21), yoksa parkur mesafesinin startı.
    /// Mesafesi atanmamış sporcunun resmi startı yoktur. Start verilmemişse null (ilk chip okumasından start ÜRETİLMEZ).
    /// </summary>
    private DateTime? OfficialStartOf(Athlete a)
    {
        if (!_races.TryGetValue(a.RaceId, out var race)) return null;
        return a.GroupId != RaceGroup.None && _groupGun.TryGetValue(a.GroupId, out var g) ? g : race.GunTime;
    }

    /// <summary>Sporcunun resmi start zamanı (bkz. <see cref="OfficialStartOf"/>); verilmemişse null.</summary>
    public DateTime? GetOfficialStart(int athleteId)
    {
        lock (_gate) return _byId.TryGetValue(athleteId, out var s) ? OfficialStartOf(s.A) : null;
    }

    /// <summary>Sporcunun geçerli start matı geçişi: zaman, kullanılan geçiş ve noktası.</summary>
    private sealed record StartPass(DateTime Time, Crossing Crossing, int PointIndex);

    /// <summary>
    /// Revizyon 36: önceki sürümlerin sabit start penceresi (resmi starttan 1 saat). Pencere ayarı olmayan (Revizyon 36 öncesi) yarışlara
    /// açılışta bu değer yazılır; böylece mevcut yarışların sonuçları kendiliğinden değişmez.
    /// </summary>
    public static readonly TimeSpan LegacyStartWindow = TimeSpan.FromHours(1);

    /// <summary>Revizyon 36: Start Geçiş Penceresi için izin verilen en uzun süre.</summary>
    public static readonly TimeSpan MaxStartWindow = TimeSpan.FromHours(6);

    private TimeSpan _startWindow = LegacyStartWindow;

    /// <summary>
    /// Revizyon 36: yarışın varsayılan Start Geçiş Penceresi (mesafeye özel değer yoksa kullanılır). Değişince tüm sporcuların sonucu
    /// ham geçişlerden yeniden hesaplanır; ham geçişler ve elle düzeltmeler değişmez.
    /// </summary>
    public TimeSpan StartWindow
    {
        get { lock (_gate) return _startWindow; }
        set
        {
            if (value <= TimeSpan.Zero || value > MaxStartWindow) throw new ArgumentOutOfRangeException(nameof(value), "Start Geçiş Penceresi 1 sn ile 6 saat arasında olmalı.");
            lock (_gate)
            {
                if (value == _startWindow) return;
                _startWindow = value;
                foreach (var s in _byId.Values) MarkDirty(s);
                foreach (int id in _races.Keys) _dirtyRaces.Add(id);
            }
        }
    }

    /// <summary>Revizyon 36: mesafenin etkin Start Geçiş Penceresi (mesafeye özel değer, yoksa yarışın varsayılanı).</summary>
    public TimeSpan StartWindowOf(int raceId)
    {
        lock (_gate) return _races.TryGetValue(raceId, out var race) ? WindowOf(race) : _startWindow;
    }

    private TimeSpan WindowOf(Race race) => race.StartWindowSeconds > 0 ? TimeSpan.FromSeconds(race.StartWindowSeconds) : _startWindow;

    /// <summary>
    /// Geçerli start matı geçişi: mesafenin Start noktalarında resmi starttan (2 sn tolerans) Start Geçiş Penceresi sonuna kadar BAŞLAYAN
    /// geçişin SON görülmesi (resmi starttan önceyse resmi start). Yarıştan önce biten geçiş start sayılmaz; pencereden sonra başlayan geçiş
    /// start sayılmaz (silinmez, ham kayıt olarak durur). Ayrı Start noktasında elle girilen / yetkili düzeltilmiş start geçişi pencere sonundan
    /// bağımsız korunur.
    /// Ortak halıda (Shared) Finish noktasındaki geçiş de adaydır; yalnızca zamana bakılmaz (Revizyon 36): yalnızca sporcunun resmi starttan
    /// sonraki İLK geçişi, ilk ara nokta geçişinden ÖNCE ise ve (Min Lap Time dolmadan başladıysa ya da sonrasında bir ara nokta geçişi
    /// varsa) start sayılır. Ara nokta kanıtı olmadan Min Lap Time'dan sonra gelen tek geçiş finish adayıdır (pencere açık olsa da).
    /// </summary>
    private StartPass? StartOf(State s, Race race, DateTime gun, DateTime? firstTp)
    {
        var (startSet, finishSet) = EndsOf(race.Id);
        StartPass? best = null;
        var early = gun.AddSeconds(-2);
        var late = gun + WindowOf(race);
        foreach (int pi in startSet) Scan(pi, shared: false);
        if (race.Layout == StartFinishLayout.Shared)
        {
            foreach (int pi in finishSet)
            {
                if (Array.IndexOf(startSet, pi) < 0) Scan(pi, shared: true);
            }
        }
        return best;

        void Scan(int pi, bool shared)
        {
            if (At(s, pi) is not { } list) return;
            foreach (var c in list)
            {
                if (c.Last < early) continue; // yarış öncesi okuma start değildir
                if (shared)
                {
                    // Ortak halıda yalnızca ilk geçiş start olabilir; ilk ara nokta geçişinden sonraki geçiş finish adayıdır. Halıdaki elle girilen
                    // geçiş de pencereye uyar (pencereden sonraki elle girilmiş geçiş finish'tir, start yapılmaz).
                    if (firstTp is DateTime b && c.First >= b) return;
                    bool beforeMinLap = race.MinLapSeconds <= 0 || c.First < gun.AddSeconds(race.MinLapSeconds);
                    if (c.First <= late && (beforeMinLap || firstTp is not null)) Consider(c, pi);
                    return;
                }
                // Ayrı Start noktası: elle girilen / yetkili düzeltilmiş start geçişi pencere sonundan bağımsız korunur.
                if (c.First <= late || IsManual(s, pi, c)) Consider(c, pi);
            }
        }

        void Consider(Crossing c, int pi)
        {
            var t = c.Last < gun ? gun : c.Last;
            if (best is null || t < best.Time) best = new StartPass(t, c, pi);
        }
    }

    /// <summary>
    /// Revizyon 36: mesafenin start penceresi durumu (yalnızca okur). <c>OutsideWindow</c> = geçerli startı olmayan ama Start noktasında
    /// pencere sonundan sonra başlayan okuması bulunan sporcu (ortak halıda: ilk ara noktadan önceki ilk geçişi pencereden sonra olan).
    /// Bu okumalar silinmez; pencere uzatılınca yeniden değerlendirilir.
    /// </summary>
    public StartWindowStats GetStartWindowStats(int raceId)
    {
        lock (_gate)
        {
            if (!_races.TryGetValue(raceId, out var race) || !_byRace.TryGetValue(raceId, out var list)) return new StartWindowStats(raceId, _startWindow, 0, 0, 0);
            var window = WindowOf(race);
            var (startSet, finishSet) = EndsOf(raceId);
            int athletes = 0, valid = 0, outside = 0;
            foreach (var s in list)
            {
                athletes++;
                if (OfficialStartOf(s.A) is not DateTime gun) continue;
                bool shared = race.Layout == StartFinishLayout.Shared;
                var firstTp = shared ? FirstCoursePass(s, raceId, gun) : null;
                if (StartOf(s, race, gun, firstTp) is not null)
                {
                    valid++;
                    continue;
                }
                var late = gun + window;
                bool any = startSet.Any(pi => At(s, pi) is { } l && l.Any(c => c.First > late));
                if (!any && shared && firstTp is DateTime tp)
                {
                    any = finishSet.Any(pi => Array.IndexOf(startSet, pi) < 0 && At(s, pi) is { } l
                        && l.FirstOrDefault(c => c.Last >= gun.AddSeconds(-2)) is { } c && c.First > late && c.First < tp);
                }
                if (any) outside++;
            }
            return new StartWindowStats(raceId, window, athletes, valid, outside);
        }
    }

    /// <summary>Revizyon 15-B: sporcunun parkurdaki ara noktalardan (TP) resmi starttan sonraki en erken geçişi. Yoksa null.</summary>
    private DateTime? FirstCoursePass(State s, int raceId, DateTime gun)
    {
        DateTime? first = null;
        foreach (var stop in StopsOf(raceId))
        {
            if (stop.IsFinish || At(s, StopPoint(stop.CheckIndex)) is not { } list) continue;
            foreach (var c in list)
            {
                if (c.First < gun) continue;
                if (first is null || c.First < first) first = c.First;
                break;
            }
        }
        return first;
    }

    private StartPass? StartOf(State s, DateTime gun)
    {
        if (!_races.TryGetValue(s.A.RaceId, out var race)) return null;
        var firstTp = race.Layout == StartFinishLayout.Shared ? FirstCoursePass(s, race.Id, gun) : null;
        return StartOf(s, race, gun, firstTp);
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
            return StartOf(s, gun)?.Time;
        }
    }

    /// <summary>
    /// Revizyon 12: bir parkur mesafesindeki sporculardan her noktada GEÇERLİ geçişi olanların sayısı (anahtar: nokta no).
    /// Sonuç hesabıyla aynı kurallar: Start = geçerli start matı geçişi (Mat Time'da kullanılan); TP = resmi starttan sonraki
    /// geçiş (ara süre); Finish = geçerli finish (gerekli tur sayısı tamamlanmış; sporcu bitişini yaptığı noktada sayılır).
    /// Resmi start verilmemişse geçerli geçiş yoktur (0). Tekrar okumalar sayıyı artırmaz; sporcu her noktada bir kez sayılır.
    /// Ham okumalardan beslendiği için sonradan eklenen okumalar (ör. içe aktarılan ara nokta kayıtları) da sayıya yansır.
    /// </summary>
    public Dictionary<int, int> CountAthletesAtPoints(int raceId) => CountCore(raceId, separateSharedStart: false).Points;

    /// <summary>
    /// Revizyon 54: parkur satırları için sayaçlar — <c>Starts</c> start geçişi alan sporcu sayısı (ortak halıda da Finish'ten AYRI), <c>Points</c>
    /// noktalardaki geçerli geçişler; ortak halıda (ayrı Start noktası yok) start geçişi Finish noktasının sayısına EKLENMEZ.
    /// </summary>
    public (int Starts, Dictionary<int, int> Points) CountAthletesAtCourse(int raceId) => CountCore(raceId, separateSharedStart: true);

    private (int Starts, Dictionary<int, int> Points) CountCore(int raceId, bool separateSharedStart)
    {
        lock (_gate)
        {
            int starts = 0;
            var counts = new Dictionary<int, int>();
            if (!_byRace.TryGetValue(raceId, out var list)) return (0, counts);
            var (startSet, finishSet) = EndsOf(raceId);
            foreach (var s in list)
            {
                if (OfficialStartOf(s.A) is not DateTime gun) continue;
                // Start: sonuçta kullanılan start geçişinin noktası (ortak halıda mesafenin Start noktasına yazılır).
                if (StartOf(s, gun) is { } st)
                {
                    starts++;
                    int at = _points[st.PointIndex].Kind == PointKind.Start || startSet.Length == 0 ? st.PointIndex : startSet[0];
                    if (!separateSharedStart || _points[at].Kind == PointKind.Start) counts[_points[at].Id] = counts.GetValueOrDefault(_points[at].Id) + 1;
                }
                for (int i = 0; i < s.ByPoint.Length; i++)
                {
                    if (At(s, i) is not { Count: > 0 } crossings) continue;
                    bool valid = _points[i].Kind switch
                    {
                        PointKind.Start => false,
                        PointKind.Finish => Array.IndexOf(finishSet, i) >= 0
                            ? s.Result.FinishTime is DateTime f && crossings.Any(c => c.First == f)
                            // Revizyon 31: başka mesafenin Finish noktası bu mesafede ara nokta ise TP kuralı.
                            : Array.IndexOf(_finishIdx, i) is int fi && fi >= 0 && InCourse(raceId, _checkIdx.Length + fi) && crossings.Any(c => c.First >= gun),
                        // Revizyon 16: TP yalnızca bu mesafenin parkurundaysa sayılır (mesafe sayaçları bağımsız).
                        _ => Array.IndexOf(_checkIdx, i) is int ck && ck >= 0 && InCourse(raceId, ck) && crossings.Any(c => c.First >= gun),
                    };
                    if (valid) counts[_points[i].Id] = counts.GetValueOrDefault(_points[i].Id) + 1;
                }
            }
            return (starts, counts);
        }
    }

    public AthleteResult? GetResult(int athleteId)
    {
        lock (_gate) return _byId.TryGetValue(athleteId, out var s) ? s.Result : null;
    }

    /// <summary>
    /// Revizyon 33 (Spiker Ekranı): sporcunun geçişleri, sonucu ve sonucun henüz yeniden hesaplanmayı bekleyip beklemediği TEK kilit altında
    /// (geçiş eklendi ama sonuç / sıralama henüz güncellenmedi ise <c>Pending</c>). Yalnızca okur.
    /// </summary>
    public (IReadOnlyList<CrossingInfo> Crossings, AthleteResult? Result, bool Pending) GetLiveState(int athleteId)
    {
        lock (_gate)
        {
            if (!_byId.TryGetValue(athleteId, out var s)) return ([], null, false);
            var crossings = new List<CrossingInfo>();
            for (int i = 0; i < s.ByPoint.Length; i++)
            {
                if (s.ByPoint[i] is not { } list) continue;
                foreach (var c in list) crossings.Add(new CrossingInfo(_points[i].Id, c.First, c.Last, c.Reads, c.Manual, c.RealReads));
            }
            crossings.Sort((x, y) => x.First.CompareTo(y.First));
            return (crossings, s.Result, s.Dirty || _dirtyRaces.Contains(s.A.RaceId));
        }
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
                foreach (var c in list) result.Add(new CrossingInfo(_points[i].Id, c.First, c.Last, c.Reads, c.Manual, c.RealReads));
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
