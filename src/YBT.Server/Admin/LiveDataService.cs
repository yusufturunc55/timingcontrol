using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace Ybt.Server.Admin;

/// <summary>
/// Revizyon 96: Web Admin "Canlı Veriler". Kaynaklar YALNIZCA gerçek kayıtlardır:
/// <list type="bullet">
/// <item>merkezdeki saha ham okumaları (<c>ybt_chip_reads</c>, Agent'ın gönderdiği, değiştirilmemiş),</item>
/// <item>Agent'ların heartbeat ile bildirdiği yerel aktarım sayaçları (<c>ybt_device_transfer</c>; çevrimdışı bilgisayarınki "son bilinen", güncel toplama girmez),</item>
/// <item>YBT.exe'nin canlı anlık görüntüsü (<c>ybt_live_snapshots</c>: sporcu / chip eşleşmesi ve YBT'nin RESMİ geçişleri).</item>
/// </list>
/// Sunucu sonuç HESAPLAMAZ: geçerli geçiş = YBT'nin bildirdiği geçiş; ham okuma yalnızca bunlarla etiketlenir. Kaynak yoksa değer null ("Bilinmiyor").
/// Ana makineye (YBT.exe) doğrudan bağlı reader'ların okumaları merkeze gelmez; bu ekranda yalnızca saha (Agent) okumaları vardır.
/// </summary>
public sealed class LiveDataService(IAdminStore store, DeviceService devices, RaceService races, TimeProvider time, ILogger<LiveDataService> log)
{
    public const int MaxAthletes = 50_000;
    public const int MaxChipsPerAthlete = 10;
    public const int MaxPassesPerAthlete = 400;
    public const int PageLimit = 500;
    public const int ExportLimit = 100_000;
    /// <summary>YBT'nin geçiş zamanı = ilk okumanın zamanı; okuma ile geçiş bu kadar yakınsa aynı okuma sayılır (reader zamanı ms çözünürlüklü).</summary>
    public static readonly TimeSpan MatchTolerance = TimeSpan.FromMilliseconds(500);
    /// <summary>Bağlı reader'da bu süre okuma yoksa nokta "okuma yok" uyarısına girer.</summary>
    public static readonly TimeSpan QuietAfter = TimeSpan.FromMinutes(3);
    /// <summary>Okuma yokluğunu reader / anten sorunu sayabilmek için gereken kanıt: sonraki noktalardan geçip bu noktada geçişi olmayan sporcu sayısı.</summary>
    public const int SkipEvidence = 3;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly ConcurrentDictionary<long, Snapshot> _cache = new();

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    // ------------------------------------------------------------------ anlık görüntü (YBT.exe → sunucu)

    /// <summary>YBT.exe'nin canlı anlık görüntüsünü doğrular ve yazar. Eski revizyon yok sayılır (false).</summary>
    public async Task<(bool Accepted, long Revision)> SaveSnapshotAsync(string uid, LiveSnapshotUpload req, CancellationToken ct)
    {
        uid = Guid.TryParse(uid, out var g) && g != Guid.Empty ? g.ToString("D") : throw new AdminValidationException("Yarış kimliği geçersiz.");
        var race = await store.FindRaceAsync(uid, ct).ConfigureAwait(false)
            ?? throw new StoreNotFoundException("Yarış merkezi sunucuda yok; önce yarış tanımı gönderilmeli.");
        var data = Validate(uid, req);
        string content = JsonSerializer.Serialize(data, Json);
        bool ok = await store.SaveLiveSnapshotAsync(new LiveSnapshotRecord(race.Id, data.Revision, Now, content), ct).ConfigureAwait(false);
        if (ok) _cache.TryRemove(race.Id, out _);
        else log.LogDebug("Canlı anlık görüntü: yarış {Race} için eski revizyon {Revision} yok sayıldı.", race.Id, data.Revision);
        return (ok, data.Revision);
    }

    public static LiveSnapshotUpload Validate(string uid, LiveSnapshotUpload req)
    {
        if (req.Revision <= 0) throw new AdminValidationException("Anlık görüntü revizyonu geçersiz.");
        if (req.CrossingGapSeconds is < 0 or > 3600) throw new AdminValidationException("Geçiş birleştirme süresi geçersiz.");
        var athletes = req.Athletes ?? [];
        if (athletes.Count > MaxAthletes) throw new AdminValidationException($"En çok {MaxAthletes} sporcu gönderilebilir.");
        string prefix = uid + "/";
        var distances = new List<LiveDistanceUpload>();
        foreach (var d in req.Distances ?? [])
        {
            if (!Owned(d.Uid, prefix) || d.MinLapSeconds is < 0 or > 864_000 || d.Attempt is < 0 or > 10_000) throw new AdminValidationException("Mesafe bilgisi geçersiz.");
            distances.Add(d with { Uid = d.Uid.Trim().ToLowerInvariant(), Name = Text(d.Name, 200) });
        }
        var list = new List<LiveAthleteUpload>(athletes.Count);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var a in athletes)
        {
            if (string.IsNullOrWhiteSpace(a.Key) || a.Key.Length > 64 || !keys.Add(a.Key.Trim())) throw new AdminValidationException("Sporcu anahtarı geçersiz ya da tekrarlı.");
            var chips = (a.Chips ?? []).Select(c => (c ?? "").Trim()).Where(c => c.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            if (chips.Count > MaxChipsPerAthlete || chips.Any(c => c.Length > 64)) throw new AdminValidationException("Sporcunun chip bilgisi geçersiz.");
            var passes = a.Passes ?? [];
            if (passes.Count > MaxPassesPerAthlete) throw new AdminValidationException("Sporcunun geçiş sayısı çok fazla.");
            foreach (var p in passes)
                if (!Owned(p.PointUid, prefix) || p.Source is not ("chip" or "manual") || p.Role is not (null or "start" or "checkpoint" or "finish"))
                    throw new AdminValidationException("Geçiş bilgisi geçersiz (nokta, kaynak ya da rol).");
            if (a.OfficialStart is { Length: > 0 } s && ParseLocal(s) is null) throw new AdminValidationException("Resmi start zamanı geçersiz.");
            list.Add(new LiveAthleteUpload(a.Key.Trim(), Text(a.Bib, 32), Text(a.Name, 200), (a.DistanceUid ?? "").Trim().ToLowerInvariant(), Text(a.Status, 32),
                a.OfficialStart is { Length: > 0 } st ? st.Trim() : null, chips,
                [.. passes.Select(p => p with { PointUid = p.PointUid.Trim().ToLowerInvariant() })]));
        }
        var ready = (req.StartReady ?? []).Take(500).Select(x => Guid.TryParse(x, out var g) ? g.ToString("D") : null).OfType<string>()
            .Distinct(StringComparer.Ordinal).ToList();
        return new LiveSnapshotUpload(req.Revision, req.CrossingGapSeconds, distances, list, ready);

        static bool Owned(string? v, string prefix) => v is { Length: > 0 and <= 200 } && v.Trim().StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        static string Text(string? v, int max) => (v ?? "").Trim() is var t && t.Length > max ? t[..max] : (v ?? "").Trim();
    }

    // ------------------------------------------------------------------ bağlam

    private sealed record Point(string Uid, string Name, string Role, double Meters);

    private sealed class Snapshot
    {
        public long Revision;
        public DateTime ReceivedUtc;
        public int CrossingGapSeconds;
        public Dictionary<string, LiveAthleteUpload> ByChip = new(StringComparer.Ordinal);
        public Dictionary<string, DateTime?> StartOf = new(StringComparer.Ordinal);
        public Dictionary<string, LiveDistanceUpload> Distances = new(StringComparer.Ordinal);
        public List<LiveAthleteUpload> Athletes = [];
        public int ChipPasses, ManualPasses;
    }

    private sealed class Context
    {
        public required CentralRace Race;
        public required Dictionary<string, Point> Points;
        public required Dictionary<string, RaceDistanceDef> Distances;
        public required Dictionary<long, Computer> Computers;
        public required IReadOnlyDictionary<long, DeviceLink> Links;
        public required List<Reader> Readers;
        public required IReadOnlyDictionary<long, ReaderStatusRecord> Status;
        public required List<RaceAssignment> Assignments;
        public Snapshot? Snap;
        public required Dictionary<string, Reader> ReaderByUid;

        public string PointName(string uid) => Points.TryGetValue(uid, out var p) ? p.Name : uid.Length == 0 ? "—" : "Bilinmeyen nokta";
        public string ComputerName(long id) => Computers.TryGetValue(id, out var c) ? c.Name : $"#{id}";
        public string ReaderName(string uid) => ReaderByUid.TryGetValue(uid, out var r) ? r.Name : uid.Length > 8 ? uid[..8] + "…" : uid;
        public bool Online(long computerId) => Links.TryGetValue(computerId, out var l) && l.Connection == DeviceConnection.Online;
    }

    private async Task<Context> ContextAsync(long raceId, CancellationToken ct)
    {
        var race = await store.GetRaceAsync(raceId, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Yarış bulunamadı.");
        var computers = (await store.ListComputersAsync(ct).ConfigureAwait(false)).ToDictionary(c => c.Id);
        var readers = (await store.ListReadersAsync(ct).ConfigureAwait(false)).ToList();
        var status = (await store.ListReaderStatusAsync(ct).ConfigureAwait(false)).ToDictionary(s => s.ReaderId);
        var points = new Dictionary<string, Point>(StringComparer.Ordinal);
        foreach (var d in race.Definition.Distances)
            foreach (var p in d.Points)
                points.TryAdd(p.Uid.ToLowerInvariant(), new Point(p.Uid.ToLowerInvariant(), p.Name, p.Role, p.Meters));
        return new Context
        {
            Race = race,
            Points = points,
            Distances = race.Definition.Distances.ToDictionary(d => d.Uid.ToLowerInvariant(), StringComparer.Ordinal),
            Computers = computers,
            Links = await devices.LinksAsync(computers.Values, ct).ConfigureAwait(false),
            Readers = readers,
            Status = status,
            Assignments = [.. (await store.ListRaceAssignmentsAsync(ct).ConfigureAwait(false)).Where(a => a.RaceId == race.Id)],
            Snap = await SnapshotAsync(race.Id, ct).ConfigureAwait(false),
            ReaderByUid = readers.Where(r => r.DeviceUid.Length > 0).GroupBy(r => r.DeviceUid.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal),
        };
    }

    private async Task<Snapshot?> SnapshotAsync(long raceId, CancellationToken ct)
    {
        var rec = await store.GetLiveSnapshotAsync(raceId, ct).ConfigureAwait(false);
        if (rec is null) return null;
        if (_cache.TryGetValue(raceId, out var cached) && cached.Revision == rec.Revision) return cached;
        LiveSnapshotUpload? data;
        try
        {
            data = JsonSerializer.Deserialize<LiveSnapshotUpload>(rec.Content, Json);
        }
        catch (JsonException ex)
        {
            log.LogError(ex, "Canlı anlık görüntü okunamadı (yarış {Race}).", raceId);
            return null;
        }
        if (data is null) return null;
        var s = new Snapshot { Revision = rec.Revision, ReceivedUtc = rec.ReceivedUtc, CrossingGapSeconds = data.CrossingGapSeconds };
        foreach (var d in data.Distances ?? []) s.Distances[d.Uid] = d;
        foreach (var a in data.Athletes ?? [])
        {
            s.Athletes.Add(a);
            s.StartOf[a.Key] = a.OfficialStart is { } st ? ParseLocal(st) : null;
            foreach (var c in a.Chips ?? []) s.ByChip.TryAdd(c, a);   // aynı chip iki sporcuda: ilk kayıt (YBT eşleştirmesi tekil olmalı)
            foreach (var p in a.Passes ?? [])
                if (p.Source == "manual") s.ManualPasses++;
                else s.ChipPasses++;
        }
        _cache[raceId] = s;
        return s;
    }

    /// <summary>Kapsam: yarışa atanmış bilgisayarlar + bu yarışa okuma göndermiş bilgisayarlar.</summary>
    private static HashSet<long> ScopeComputers(Context c, ChipReadAggregate agg, IEnumerable<DeviceTransferRecord> transfers)
    {
        var set = c.Assignments.Select(a => a.ComputerId).ToHashSet();
        foreach (var g in agg.Groups) set.Add(g.ComputerId);
        foreach (var t in transfers.Where(t => string.Equals(t.RaceUid, c.Race.RaceUid, StringComparison.OrdinalIgnoreCase))) set.Add(t.ComputerId);
        return set;
    }

    // ------------------------------------------------------------------ özet sayaçlar

    public async Task<object> SummaryAsync(long raceId, CancellationToken ct)
    {
        var c = await ContextAsync(raceId, ct).ConfigureAwait(false);
        var now = Now;
        var agg = await store.AggregateChipReadsAsync(c.Race.RaceUid, now.AddMinutes(-1), now.AddMinutes(-1), ct).ConfigureAwait(false);
        var transfers = await store.ListDeviceTransfersAsync(ct).ConfigureAwait(false);
        var scope = ScopeComputers(c, agg, transfers);
        var byComputer = transfers.ToDictionary(t => t.ComputerId);
        var passed = (await store.ListDevicePassedAsync(ct).ConfigureAwait(false)).ToDictionary(p => p.ComputerId);   // Revizyon 103
        long pendingNow = 0, rejectedNow = 0, pendingOffline = 0;
        int reporting = 0, errorComputers = 0;
        var rows = new List<object>();
        foreach (long id in scope.OrderBy(x => c.ComputerName(x), StringComparer.CurrentCulture))
        {
            bool online = c.Online(id);
            byComputer.TryGetValue(id, out var t);
            // Bildirim bu yarışa ait değilse sayılmaz (başka yarış görevi).
            bool forRace = t is not null && string.Equals(t.RaceUid, c.Race.RaceUid, StringComparison.OrdinalIgnoreCase);
            bool current = forRace && online;
            if (current)
            {
                reporting++;
                pendingNow += t!.Pending;
                rejectedNow += t.Rejected;
                if (t.Rejected > 0 || t.Message.Length > 0) errorComputers++;
            }
            else if (forRace) pendingOffline += t!.Pending;
            long serverReads = agg.Groups.Where(g => g.ComputerId == id).Sum(g => g.Count);
            rows.Add(new
            {
                id, name = c.ComputerName(id), online, current,
                lastSeenUtc = c.Links.GetValueOrDefault(id)?.Credential?.LastHeartbeatUtc,
                reportedUtc = forRace ? t!.ReportedUtc : (DateTime?)null,
                localTotal = forRace ? t!.LocalTotal : (long?)null,
                sent = forRace ? t!.Sent : (long?)null,
                pending = forRace ? t!.Pending : (long?)null,
                rejected = forRace ? t!.Rejected : (long?)null,
                lastReadUtc = forRace ? t!.LastReadUtc : null,
                lastTransferUtc = forRace ? t!.LastTransferUtc : null,
                message = forRace ? t!.Message : "",
                serverReads,
                // Revizyon 103: Agent'ın kendi yerel okumalarından saydığı tekil geçen sporcu (bu yarış; sunucu saymaz).
                passedLocal = RaceService.PassedView(passed.GetValueOrDefault(id), c.Race, online),
                note = !forRace ? (t is null ? "Aktarım bilgisi bildirilmedi (Agent sürümü eski olabilir ya da hiç bağlanmadı)." : "Agent başka bir yarış görevini bildiriyor.")
                    : online ? "" : "Bilgisayar çevrimdışı: sayaçlar son bilinen değerdir, güncel değildir.",
            });
        }

        var scopeReaders = c.Readers.Where(r => r.Enabled && r.ComputerId is { } pc && scope.Contains(pc)).ToList();
        int readersConnected = scopeReaders.Count(r => c.Status.TryGetValue(r.Id, out var s) && races.IsCurrent(r, s) && s.Connected);
        var snap = c.Snap;
        long? unknownChips = null, unknownReads = null;
        if (snap is not null)
        {
            var unknown = agg.Chips.Where(kv => !snap.ByChip.ContainsKey(kv.Key)).ToList();
            unknownChips = unknown.Count;
            unknownReads = unknown.Sum(kv => kv.Value);
        }
        double? snapAge = snap is null ? null : Math.Round((now - snap.ReceivedUtc).TotalSeconds);
        return new
        {
            race = RaceInfo(c.Race),
            generatedUtc = now,
            snapshot = snap is null ? null : new { revision = snap.Revision, receivedUtc = snap.ReceivedUtc, ageSeconds = snapAge, stale = snapAge > 60, athletes = snap.Athletes.Count },
            counters = new
            {
                rawTotal = agg.Total,
                transferred = agg.Total,
                lastMinute = agg.Recent,
                pending = new { value = reporting > 0 ? pendingNow : (long?)null, offlineLastKnown = pendingOffline, reporting },
                validPasses = snap is null ? (long?)null : snap.ChipPasses + snap.ManualPasses,
                chipPasses = snap?.ChipPasses,
                manualPasses = snap?.ManualPasses,
                unknownChips,
                unknownReads,
                computers = new { online = scope.Count(c.Online), total = scope.Count },
                readers = new { connected = readersConnected, total = scopeReaders.Count },
                transferErrors = new { value = reporting > 0 ? rejectedNow : (long?)null, computers = errorComputers },
            },
            computers = rows,
            notes = new[]
            {
                "Ham okuma = saha bilgisayarlarının (Agent) merkeze aktardığı okumalar; ana makineye (YBT.exe) doğrudan bağlı reader okumaları merkeze gelmez.",
                "Geçerli geçiş = YBT'nin resmi sonuç motorunun bildirdiği geçişler (sunucu sonuç hesaplamaz).",
                "Bekleyen aktarım yalnızca çevrimiçi bilgisayarların güncel bildiriminden toplanır; çevrimdışı bilgisayarın sayısı ayrıca \"son bilinen\" olarak gösterilir.",
            },
        };
    }

    private static object RaceInfo(CentralRace r) => new { id = r.Id, uid = r.RaceUid, name = r.Name, state = RaceService.Code(r.State), stateName = RaceService.Name(r.State) };

    // ------------------------------------------------------------------ okuma tabloları

    /// <summary>Tablo süzgeçleri (Web Admin sorgu dizgisinden).</summary>
    public sealed record Filter(string Tab, string? Status, string? Distance, string? Point, long? Computer, string? Reader, string? Chip, string? Bib, string? Name,
        string? From, string? To, long? Before, int Limit);

    public sealed record Row(long Seq, string Chip, string Bib, string Name, string Distance, string Point, string Computer, string Reader, string ReaderTime,
        string? Degree, DateTime? StoredUtc, double? DelaySeconds, string Status, string StatusText, string Source);

    public async Task<object> ReadsAsync(long raceId, Filter f, CancellationToken ct)
    {
        var c = await ContextAsync(raceId, ct).ConfigureAwait(false);
        var (rows, next, note) = f.Tab == "valid" ? await ValidRowsAsync(c, f, ct).ConfigureAwait(false) : await RawRowsAsync(c, f, ct).ConfigureAwait(false);
        return new
        {
            race = RaceInfo(c.Race),
            tab = f.Tab == "valid" ? "valid" : "raw",
            rows,
            next,
            note,
            snapshot = c.Snap is null ? null : new { revision = c.Snap.Revision, receivedUtc = c.Snap.ReceivedUtc },
            options = new
            {
                distances = c.Race.Definition.Distances.Select(d => new { uid = d.Uid.ToLowerInvariant(), name = d.Name }),
                points = c.Points.Values.Select(p => new { uid = p.Uid, name = p.Name }),
                computers = c.Assignments.Select(a => a.ComputerId).Distinct().Select(id => new { id, name = c.ComputerName(id) }),
                readers = c.Readers.Where(r => r.Enabled && r.ComputerId is { } pc && c.Assignments.Any(a => a.ComputerId == pc) && r.DeviceUid.Length > 0)
                    .Select(r => new { uid = r.DeviceUid.ToLowerInvariant(), name = r.Name }),
            },
        };
    }

    /// <summary>Süzgeçteki göğüs no / ad / mesafe → chip kümesi (null = süzme yok). Anlık görüntü yoksa bu süzgeçler sonuç vermez.</summary>
    private static HashSet<string>? ChipFilter(Context c, Filter f)
    {
        bool athleteFilter = f.Bib is { Length: > 0 } || f.Name is { Length: > 0 } || f.Distance is { Length: > 0 };
        HashSet<string>? chips = null;
        if (athleteFilter)
        {
            chips = new HashSet<string>(StringComparer.Ordinal);
            if (c.Snap is not null)
                foreach (var a in c.Snap.Athletes.Where(a => AthleteMatches(a, f)))
                    foreach (var ch in a.Chips ?? []) chips.Add(ch);
        }
        if (f.Chip is { Length: > 0 } chip)
        {
            if (chips is null) chips = new HashSet<string>(StringComparer.Ordinal) { chip.Trim() };
            else chips.IntersectWith([chip.Trim()]);
        }
        return chips;
    }

    private static bool AthleteMatches(LiveAthleteUpload a, Filter f) =>
        (f.Bib is not { Length: > 0 } b || string.Equals(a.Bib, b.Trim(), StringComparison.OrdinalIgnoreCase))
        && (f.Name is not { Length: > 0 } n || a.Name.Contains(n.Trim(), StringComparison.CurrentCultureIgnoreCase))
        && (f.Distance is not { Length: > 0 } d || string.Equals(a.DistanceUid, d.Trim(), StringComparison.OrdinalIgnoreCase));

    private static string? ReaderTimeBound(string? v, bool end)
    {
        // "yyyy-MM-ddTHH:mm" (tarayıcı) → reader zamanı metin biçimi
        if (string.IsNullOrWhiteSpace(v)) return null;
        if (!DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) throw new AdminValidationException("Tarih aralığı geçersiz.");
        return end ? t.ToString("yyyy-MM-dd HH:mm:59.999", CultureInfo.InvariantCulture) : t.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
    }

    private async Task<(List<Row> Rows, long? Next, string? Note)> RawRowsAsync(Context c, Filter f, CancellationToken ct)
    {
        var chips = ChipFilter(c, f);
        string? note = chips is not null && c.Snap is null && (f.Bib is { Length: > 0 } || f.Name is { Length: > 0 } || f.Distance is { Length: > 0 })
            ? "Göğüs no / ad / mesafe süzgeci için YBT'den sporcu listesi gelmedi." : null;
        var query = new ChipReadQuery(c.Race.RaceUid, f.Before, 1000, f.Point is { Length: > 0 } p ? [p.Trim().ToLowerInvariant()] : null,
            f.Reader is { Length: > 0 } r ? [r.Trim().ToLowerInvariant()] : null, f.Computer, chips, ReaderTimeBound(f.From, false), ReaderTimeBound(f.To, true));
        var rows = new List<Row>();
        long? cursor = f.Before;
        // Durum süzgeci sunucuda uygulanır: en çok 20 sayfa (20.000 okuma) taranır.
        for (int page = 0; page < 20 && rows.Count < f.Limit; page++)
        {
            var reads = await store.QueryChipReadsAsync(query with { BeforeSeq = cursor }, ct).ConfigureAwait(false);
            if (reads.Count == 0) { cursor = null; break; }
            foreach (var read in reads)
            {
                cursor = read.Seq;
                var row = RawRow(c, read);
                if (StatusMatches(row.Status, f.Status)) rows.Add(row);
                if (rows.Count >= f.Limit) break;
            }
            if (reads.Count < query.Limit && rows.Count < f.Limit) { cursor = null; break; }
        }
        return (rows, rows.Count >= f.Limit || cursor is not null ? cursor : null, note);
    }

    private static bool StatusMatches(string status, string? filter) => filter switch
    {
        null or "" or "all" => true,
        "notcounted" => status is "prestart" or "repeat" or "minlap" or "notcounted" or "nostart",
        _ => status == filter,
    };

    private Row RawRow(Context c, CentralChipRead r)
    {
        var snap = c.Snap;
        string point = c.PointName(r.PointUid);
        DateTime? stored = r.StoredUtc;
        double delay = Math.Round((r.StoredUtc - r.ReceivedUtc).TotalSeconds, 1);
        if (snap is null)
            return new Row(r.Seq, r.Chip, "", "", "", point, c.ComputerName(r.ComputerId), c.ReaderName(r.ReaderUid), r.ReaderTime, null, stored, delay,
                "nosnapshot", "Sporcu listesi gelmedi (YBT canlı bilgi göndermiyor)", "chip");
        if (!snap.ByChip.TryGetValue(r.Chip, out var a))
            return new Row(r.Seq, r.Chip, "", "", "", point, c.ComputerName(r.ComputerId), c.ReaderName(r.ReaderUid), r.ReaderTime, null, stored, delay,
                "unknown", "Bilinmeyen chip (YBT'de eşleşen sporcu yok)", "chip");
        var t = ParseLocal(r.ReaderTime);
        var start = snap.StartOf.GetValueOrDefault(a.Key);
        string? degree = t is { } tt && start is { } st ? Degree(tt - st) : null;
        var (status, text) = Classify(c, snap, a, r, t, start);
        return new Row(r.Seq, r.Chip, a.Bib, a.Name, DistanceName(c, a.DistanceUid), point, c.ComputerName(r.ComputerId), c.ReaderName(r.ReaderUid), r.ReaderTime,
            degree, stored, delay, status, text, "chip");
    }

    /// <summary>
    /// Ham okumanın etiketi (YALNIZCA görünüm; YBT'nin sonucu değişmez): YBT'nin resmi geçişine eşit → geçerli; start öncesi; aynı geçişin tekrar okuması;
    /// Finish'te En Kısa Geçerli Derece dolmadan; okuma anlık görüntüden yeniyse "YBT değerlendirmesi bekleniyor"; aksi halde sonuca sayılmadı.
    /// </summary>
    private static (string, string) Classify(Context c, Snapshot snap, LiveAthleteUpload a, CentralChipRead r, DateTime? t, DateTime? start)
    {
        if (t is null) return ("notcounted", "Reader zamanı okunamadı");
        var passes = start is { } s0
            ? (a.Passes ?? []).Where(p => p.PointUid == r.PointUid).Select(p => s0.AddMilliseconds(p.GunMs)).ToList()
            : [];
        if (passes.Any(p => (t.Value - p).Duration() <= MatchTolerance)) return ("valid", "Geçerli geçiş (YBT resmi)");
        bool newer = r.StoredUtc > snap.ReceivedUtc;
        if (start is not { } st) return newer ? ("waiting", "YBT değerlendirmesi bekleniyor") : ("nostart", "Resmi start verilmedi");
        if (t.Value < st) return ("prestart", "Start öncesi okuma (sonuca girmez)");
        if (snap.CrossingGapSeconds > 0 && passes.Any(p => t.Value > p && t.Value - p <= TimeSpan.FromSeconds(snap.CrossingGapSeconds)))
            return ("repeat", "Aynı geçişin tekrar okuması");
        if (newer) return ("waiting", "YBT değerlendirmesi bekleniyor");
        if (c.Distances.TryGetValue(a.DistanceUid, out var d) && d.Points.Any(p => string.Equals(p.Uid, r.PointUid, StringComparison.OrdinalIgnoreCase) && p.Role == "finish")
            && snap.Distances.TryGetValue(a.DistanceUid, out var ld) && ld.MinLapSeconds > 0 && t.Value < st.AddSeconds(ld.MinLapSeconds))
            return ("minlap", "En Kısa Geçerli Derece dolmadan (sonuca girmez)");
        return ("notcounted", "Sonuca sayılmadı (YBT kuralları)");
    }

    private static string DistanceName(Context c, string uid) =>
        c.Distances.TryGetValue(uid, out var d) ? d.Name : c.Snap?.Distances.TryGetValue(uid, out var ld) == true ? ld.Name : "";

    private async Task<(List<Row> Rows, long? Next, string? Note)> ValidRowsAsync(Context c, Filter f, CancellationToken ct)
    {
        var snap = c.Snap;
        if (snap is null) return ([], null, "YBT'den canlı geçiş bilgisi gelmedi: YBT.exe'de yarış açık ve merkezi sunucuya gönderilmiş olmalı.");
        string? point = f.Point is { Length: > 0 } p ? p.Trim().ToLowerInvariant() : null;
        var from = f.From is { Length: > 0 } ? ParseLocal(ReaderTimeBound(f.From, false)!) : null;
        var to = f.To is { Length: > 0 } ? ParseLocal(ReaderTimeBound(f.To, true)!) : null;
        var all = new List<(LiveAthleteUpload A, LivePassUpload P, DateTime T)>();
        foreach (var a in snap.Athletes)
        {
            if (!AthleteMatches(a, f) || f.Chip is { Length: > 0 } ch && !(a.Chips ?? []).Contains(ch.Trim())) continue;
            if (snap.StartOf.GetValueOrDefault(a.Key) is not { } st) continue;
            foreach (var pass in a.Passes ?? [])
            {
                if (point is not null && pass.PointUid != point) continue;
                var t = st.AddMilliseconds(pass.GunMs);
                if (from is { } lo && t < lo || to is { } hi && t > hi) continue;
                all.Add((a, pass, t));
            }
        }
        bool deviceFilter = f.Computer is not null || f.Reader is { Length: > 0 };
        all.Sort((x, y) => y.T.CompareTo(x.T));
        int offset = (int)Math.Clamp(f.Before ?? 0, 0, int.MaxValue);
        var rows = new List<Row>();
        int i = offset;
        // Cihaz süzgeci eşleşen ham okumaya bakar: sayfalar halinde ilerlenir.
        while (i < all.Count && rows.Count < f.Limit)
        {
            var batch = all.Skip(i).Take(Math.Max(f.Limit, 200)).ToList();
            var matched = await MatchReadsAsync(c, batch, ct).ConfigureAwait(false);
            foreach (var (a, pass, t) in batch)
            {
                i++;
                matched.TryGetValue((a.Key, pass.PointUid, t), out var read);
                if (deviceFilter && (read is null || f.Computer is { } pc && read.ComputerId != pc
                    || f.Reader is { Length: > 0 } ru && read.ReaderUid != ru.Trim().ToLowerInvariant())) continue;
                string chip = read?.Chip ?? (a.Chips is { Count: > 0 } cs ? cs[0] : "");
                rows.Add(new Row(read?.Seq ?? 0, chip, a.Bib, a.Name, DistanceName(c, a.DistanceUid), c.PointName(pass.PointUid),
                    read is null ? "—" : c.ComputerName(read.ComputerId), read is null ? "—" : c.ReaderName(read.ReaderUid),
                    t.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture), Degree(TimeSpan.FromMilliseconds(pass.GunMs)),
                    read?.StoredUtc, read is null ? null : Math.Round((read.StoredUtc - read.ReceivedUtc).TotalSeconds, 1),
                    pass.Source == "manual" ? "manual" : "valid",
                    pass.Source == "manual" ? "Manuel derece (YBT)" : read is null ? "Geçerli geçiş (ana makine ya da merkezde olmayan okuma)" : "Geçerli geçiş (YBT resmi)",
                    pass.Source));
                if (rows.Count >= f.Limit) break;
            }
        }
        return (rows, i < all.Count ? i : null, $"{all.Count} geçerli geçiş (YBT revizyon {snap.Revision}).");
    }

    /// <summary>Resmi geçişleri merkezdeki ham okumalarla eşleştirir (aynı chip, aynı nokta, zaman ±<see cref="MatchTolerance"/>).</summary>
    private async Task<Dictionary<(string, string, DateTime), CentralChipRead>> MatchReadsAsync(Context c, List<(LiveAthleteUpload A, LivePassUpload P, DateTime T)> batch,
        CancellationToken ct)
    {
        var result = new Dictionary<(string, string, DateTime), CentralChipRead>();
        var chipPasses = batch.Where(x => x.P.Source == "chip" && x.A.Chips is { Count: > 0 }).ToList();
        if (chipPasses.Count == 0) return result;
        var chips = chipPasses.SelectMany(x => x.A.Chips!).ToHashSet(StringComparer.Ordinal);
        var points = chipPasses.Select(x => x.P.PointUid).ToHashSet(StringComparer.Ordinal);
        var reads = await store.QueryChipReadsAsync(new ChipReadQuery(c.Race.RaceUid, null, 5000, points, null, null, chips), ct).ConfigureAwait(false);
        var index = reads.GroupBy(r => (r.Chip, r.PointUid)).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var (a, p, t) in chipPasses)
        {
            CentralChipRead? best = null;
            var bestGap = TimeSpan.MaxValue;
            foreach (var chip in a.Chips!)
                if (index.TryGetValue((chip, p.PointUid), out var list))
                    foreach (var r in list)
                        if (ParseLocal(r.ReaderTime) is { } rt && (rt - t).Duration() is var gap && gap <= MatchTolerance && gap < bestGap)
                        {
                            best = r;
                            bestGap = gap;
                        }
            if (best is not null) result[(a.Key, p.PointUid, t)] = best;
        }
        return result;
    }

    // ------------------------------------------------------------------ yoğunluk ve uyarılar

    public async Task<object> DensityAsync(long raceId, int minutes, CancellationToken ct)
    {
        minutes = Math.Clamp(minutes, 5, 240);
        var c = await ContextAsync(raceId, ct).ConfigureAwait(false);
        var now = Now;
        var end = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc);
        var startUtc = end.AddMinutes(-(minutes - 1));
        var agg = await store.AggregateChipReadsAsync(c.Race.RaceUid, now.AddMinutes(-1), startUtc, ct).ConfigureAwait(false);
        var pointUids = c.Points.Keys.Concat(agg.Minutes.Select(m => m.PointUid)).Distinct(StringComparer.Ordinal).ToList();
        var series = pointUids.Select(uid =>
        {
            var counts = new int[minutes];
            foreach (var m in agg.Minutes.Where(m => m.PointUid == uid))
            {
                int k = (int)Math.Round((m.MinuteUtc - startUtc).TotalMinutes);
                if (k >= 0 && k < minutes) counts[k] += m.Count;
            }
            return new { uid, name = c.PointName(uid), counts, total = counts.Sum() };
        }).Where(s => c.Points.ContainsKey(s.uid) || s.total > 0).ToList();
        return new { race = RaceInfo(c.Race), startUtc, minutes, series, note = "Dakika = saha bilgisayarının okumayı aldığı an. Ana makine reader okumaları dahil değildir." };
    }

    public async Task<object> AlertsAsync(long raceId, CancellationToken ct)
    {
        var c = await ContextAsync(raceId, ct).ConfigureAwait(false);
        var now = Now;
        var agg = await store.AggregateChipReadsAsync(c.Race.RaceUid, now.AddMinutes(-1), now, ct).ConfigureAwait(false);
        var transfers = (await store.ListDeviceTransfersAsync(ct).ConfigureAwait(false)).ToDictionary(t => t.ComputerId);
        var plan = (c.Race.Definition.Plan ?? []).ToDictionary(p => p.PointUid.ToLowerInvariant(), StringComparer.Ordinal);
        var alerts = new List<object>();
        foreach (var point in c.Points.Values)
        {
            var groups = agg.Groups.Where(g => g.PointUid == point.Uid).ToList();
            DateTime? lastRead = groups.Count == 0 ? null : groups.Max(g => g.LastReceivedUtc);
            long reads = groups.Sum(g => g.Count);
            var computers = c.Assignments.Where(a => a.PointUid.Equals(point.Uid, StringComparison.OrdinalIgnoreCase)).Select(a => a.ComputerId).Distinct().ToList();
            void Add(string level, string kind, string text) =>
                alerts.Add(new { level, kind, pointUid = point.Uid, point = point.Name, text, lastReadUtc = lastRead, reads });

            if (computers.Count == 0)
            {
                if (plan.TryGetValue(point.Uid, out var item) && item.ComputerUid.Length == 0)
                    Add("info", "main", "Ana makine (YBT.exe) noktası: okumaları merkeze gelmez; durumu YBT.exe'de izleyin.");
                else Add("warn", "unassigned", "Bu noktaya saha bilgisayarı atanmamış.");
                continue;
            }
            var offline = computers.Where(id => !c.Online(id)).ToList();
            foreach (long id in offline)
                Add("bad", "offline", $"{c.ComputerName(id)} çevrimdışı (son görülme {Fmt(c.Links.GetValueOrDefault(id)?.Credential?.LastHeartbeatUtc)}). Son bilinen sayaçlar güncel değildir.");
            foreach (long id in computers.Where(c.Online))
                if (transfers.TryGetValue(id, out var t) && string.Equals(t.RaceUid, c.Race.RaceUid, StringComparison.OrdinalIgnoreCase) && (t.Rejected > 0 || t.Message.Length > 0))
                    Add("warn", "transfer", $"{c.ComputerName(id)}: aktarım sorunu — {(t.Rejected > 0 ? $"{t.Rejected} okuma sunucuda reddedildi. " : "")}{t.Message}".Trim());
            var readers = c.Readers.Where(r => r.Enabled && r.ComputerId is { } pc && computers.Contains(pc)).ToList();
            if (readers.Count == 0)
            {
                Add("warn", "noreader", "Noktanın bilgisayarına reader atanmamış.");
                continue;
            }
            var connected = readers.Where(r => c.Status.TryGetValue(r.Id, out var s) && races.IsCurrent(r, s) && s.Connected).ToList();
            foreach (var r in readers.Except(connected).Where(r => r.ComputerId is { } pc && c.Online(pc)))
                Add("bad", "readerdown", $"Reader {r.Name} bağlı değil — bağlantı arızası (sporcu geçmemesiyle karıştırılmamalı).");
            if (connected.Count == 0) continue;
            if (lastRead is { } lr && now - lr <= QuietAfter) continue;
            int evidence = SkippedHere(c, point);
            if (evidence >= SkipEvidence)
                Add("bad", "noreads", $"Reader bağlı ama {(lastRead is null ? "hiç okuma yok" : $"{Math.Round((now - lastRead.Value).TotalMinutes)} dk'dır okuma yok")}; sonraki noktalardan {evidence} sporcu geçti — reader / anten / aktarım sorunu şüphesi.");
            else
                Add("info", "quiet", $"Reader bağlı, {(lastRead is null ? "henüz okuma yok" : $"{Math.Round((now - lastRead.Value).TotalMinutes)} dk'dır okuma yok")} — henüz sporcu geçmemiş olabilir.");
        }
        return new { race = RaceInfo(c.Race), generatedUtc = now, alerts, snapshot = c.Snap is not null };

        static string Fmt(DateTime? u) => u is { } v ? v.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture) : "hiç";
    }

    /// <summary>Bu noktanın SONRASINDAKİ bir noktada (aynı mesafe, daha büyük metre) resmi geçişi olup bu noktada geçişi olmayan sporcu sayısı.</summary>
    private static int SkippedHere(Context c, Point point)
    {
        if (c.Snap is null) return 0;
        int n = 0;
        foreach (var a in c.Snap.Athletes)
        {
            if (!c.Distances.TryGetValue(a.DistanceUid, out var d)) continue;
            var here = d.Points.FirstOrDefault(p => p.Uid.Equals(point.Uid, StringComparison.OrdinalIgnoreCase) && p.Role != "start");
            if (here is null) continue;
            var later = d.Points.Where(p => p.Meters > here.Meters).Select(p => p.Uid.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
            var passes = a.Passes ?? [];
            if (passes.Any(p => later.Contains(p.PointUid)) && !passes.Any(p => p.PointUid == point.Uid)) n++;
        }
        return n;
    }

    // ------------------------------------------------------------------ dışa aktarma

    public async Task<(byte[] Content, string ContentType, string FileName, int Rows)> ExportAsync(long raceId, Filter f, string format, int tzOffsetMinutes, CancellationToken ct)
    {
        var all = new List<Row>();
        var page = f with { Limit = PageLimit, Before = null };
        var c = await ContextAsync(raceId, ct).ConfigureAwait(false);
        while (all.Count < ExportLimit)
        {
            var (rows, next, _) = page.Tab == "valid" ? await ValidRowsAsync(c, page, ct).ConfigureAwait(false) : await RawRowsAsync(c, page, ct).ConfigureAwait(false);
            all.AddRange(rows);
            if (next is null || rows.Count == 0) break;
            page = page with { Before = next };
        }
        var offset = TimeSpan.FromMinutes(-Math.Clamp(tzOffsetMinutes, -900, 900));
        string[] headers = ["Sıra No", "Chip No", "Göğüs No", "Ad Soyad", "Mesafe", "Kontrol Noktası", "Bilgisayar", "Reader", "Gerçek Geçiş Saati",
            "Gun Time Geçiş Derecesi", "Sunucuya Ulaşma Saati", "Aktarım Gecikmesi (sn)", "Veri Durumu"];
        var table = all.Select((r, i) => new[]
        {
            (i + 1).ToString(CultureInfo.InvariantCulture), r.Chip, r.Bib, r.Name, r.Distance, r.Point, r.Computer, r.Reader, r.ReaderTime, r.Degree ?? "",
            r.StoredUtc is { } s ? (s + offset).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : "",
            r.DelaySeconds?.ToString("0.0", CultureInfo.InvariantCulture) ?? "", r.StatusText,
        }).ToList();
        string stamp = Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string kind = f.Tab == "valid" ? "gecerli-gecisler" : "ham-okumalar";
        return format == "xlsx"
            ? (LiveExport.Xlsx(kind == "ham-okumalar" ? "Ham okumalar" : "Geçerli geçişler", headers, table), LiveExport.XlsxType, $"canli-{kind}-{raceId}-{stamp}.xlsx", all.Count)
            : (LiveExport.Csv(headers, table), "text/csv; charset=utf-8", $"canli-{kind}-{raceId}-{stamp}.csv", all.Count);
    }

    // ------------------------------------------------------------------ biçim yardımcıları

    /// <summary>Yerel saat metni ("yyyy-MM-dd HH:mm:ss.fff" ya da "yyyy-MM-ddTHH:mm:ss.fff"); saat dilimi uygulanmaz (reader / YBT yerel saati).</summary>
    public static DateTime? ParseLocal(string text) =>
        DateTime.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? DateTime.SpecifyKind(t, DateTimeKind.Unspecified) : null;

    /// <summary>"S:dd:ss.fff" (negatifse başta "-").</summary>
    public static string Degree(TimeSpan d)
    {
        string sign = d < TimeSpan.Zero ? "-" : "";
        var a = d.Duration();
        return $"{sign}{(int)a.TotalHours}:{a.Minutes:00}:{a.Seconds:00}.{a.Milliseconds:000}";
    }
}
