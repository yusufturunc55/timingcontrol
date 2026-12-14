using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 84: fiziksel START (reader Time Stamp girişi) değerlendirmesinin kaydı — kabul ya da ret nedeniyle.</summary>
public sealed record PhysicalStartEvent(DateTime ReceivedUtc, int ReaderId, string Reader, string Raw, DateTime ReaderTime, string Extra,
    bool Accepted, bool SamePress, string Reason, IReadOnlyList<string> Targets, DateTime? Gun);

/// <summary>Revizyon 84: sıfırlanan bir denemenin geçmiş kaydı (resmi start silinmez, buraya alınır).</summary>
public sealed record RaceAttemptHistory(int Attempt, DateTime? Gun, IReadOnlyList<GroupGunHistory> Groups, DateTime ResetAt, string ResetBy,
    int Started, int Finished, int Passes);

public sealed record GroupGunHistory(int GroupId, string Name, DateTime Gun);

/// <summary>
/// Revizyon 84: mesafenin yarış denemesi. <see cref="Attempt"/> 1'den başlar, her sıfırlamada artar. <see cref="Cutoff"/> = son sıfırlama anı:
/// bu andan ÖNCEKİ geçişler (gerçek okuma, elle geçiş, düzeltme) bu mesafenin sonucuna GİRMEZ; ham okumalar silinmez, değişmez.
/// </summary>
public sealed record RaceAttemptState(int RaceId, int Attempt, DateTime? Cutoff, IReadOnlyList<RaceAttemptHistory> History);

/// <summary>Sıfırlama penceresinde bir mesafe: resmi start, geçen süre, start alan / finish yapan sporcu, temizlenecek sonuçlar.</summary>
public sealed record RaceResetItem(int RaceId, string Name, int Attempt, DateTime? Gun, TimeSpan? Elapsed, int Started, int Finished, int Passes,
    int ManualPasses, int Estimates, int StatusOverrides, IReadOnlyList<string> Groups, string? Blocker);

public sealed record RaceResetPreview(IReadOnlyList<RaceResetItem> Items, string Fingerprint);

public sealed record RaceResetResult(bool Done, bool Changed, string Message, IReadOnlyList<int> RaceIds, RaceResetPreview? Current);

/// <summary>Merkeze bildirilecek sıfırlama (mesafe + yeni deneme numarası).</summary>
public sealed record CentralStartReset(int RaceId, string DistanceUid, int Attempt, string ResetAt);

public sealed partial class EventRuntime
{
    private const string AttemptsKey = "race_attempts_r84";
    private const string CentralResetsKey = "central_resets_r84";

    /// <summary>Aynı basışın ikinci kaydı (gerçek cihazda ~0,3 sn sonra) bu aralıkta yok sayılır.</summary>
    public static readonly TimeSpan SamePressWindow = TimeSpan.FromSeconds(3);

    /// <summary>Kayıttaki reader zamanı ile Master Clock arasındaki en büyük fark: daha eskisi geçmişten kalan / yeniden gönderilen paket sayılır.</summary>
    public static readonly TimeSpan PhysicalStartFreshness = TimeSpan.FromSeconds(10);

    private readonly Lock _attemptGate = new();
    private Dictionary<int, RaceAttemptState>? _attempts;
    private readonly Lock _physicalGate = new();
    private readonly Dictionary<int, DateTime> _lastStamp = [];
    private readonly Dictionary<int, DateTime> _clockChangeUntilUtc = [];
    private Channel<(int ReaderId, IpicoTimestamp Stamp, DateTime PcUtc)>? _stampQueue;

    /// <summary>Fiziksel START kaydı değerlendirildi (her kayıt; arka plan iş parçacığında).</summary>
    public event Action<PhysicalStartEvent>? PhysicalStartReceived;

    /// <summary>Yarış sıfırlandı (arayüz ve merkezi bildirim için).</summary>
    public event Action<RaceResetResult>? RaceResetDone;

    public PhysicalStartEvent? LastPhysicalStart { get; private set; }

    // ===================================================================== yarış denemeleri

    private Dictionary<int, RaceAttemptState> Attempts
    {
        get
        {
            lock (_attemptGate)
            {
                if (_attempts is not null) return _attempts;
                _attempts = [];
                if (Db.GetSetting(AttemptsKey) is { Length: > 0 } json)
                {
                    try
                    {
                        foreach (var s in JsonSerializer.Deserialize<List<RaceAttemptState>>(json) ?? []) _attempts[s.RaceId] = s;
                    }
                    catch (JsonException ex)
                    {
                        // Bozuk kayıt sessizce yok sayılmaz: günlüğe yazılır; kesim zamanı uygulanamaz (sonuçlar sıfırlama öncesi gibi görünebilir).
                        _log.Error("Yarış denemesi kaydı okunamadı (" + AttemptsKey + "); kesim zamanları uygulanmadı", ex);
                    }
                }
                return _attempts;
            }
        }
    }

    /// <summary>Mesafenin güncel denemesi (sıfırlanmamışsa deneme 1, kesim yok).</summary>
    public RaceAttemptState AttemptOf(int raceId)
    {
        lock (_attemptGate) return Attempts.TryGetValue(raceId, out var s) ? s : new RaceAttemptState(raceId, 1, null, []);
    }

    /// <summary>Açılışta: kayıtlı kesim zamanları motora verilir (ham okumalar değişmez; yalnızca sonuç hesabı).</summary>
    internal void ApplyAttemptCutoffs()
    {
        lock (_attemptGate)
        {
            foreach (var s in Attempts.Values.Where(s => s.Cutoff is not null)) Engine.SetReadCutoff(s.RaceId, s.Cutoff);
        }
    }

    private void SaveAttempts()
    {
        lock (_attemptGate) Db.SetSetting(AttemptsKey, JsonSerializer.Serialize(Attempts.Values.OrderBy(s => s.RaceId).ToList()));
    }

    // ===================================================================== yarışı sıfırla

    /// <summary>Sıfırlanabilir (resmi startı verilmiş) mesafe var mı — araç çubuğu düğmesi.</summary>
    public bool CanResetAnyRace => !ReadOnly && !ResultsFinal && Engine.Races.Any(r => StartedGunOf(r) is not null);

    /// <summary>Mesafenin resmi startı: kendi startı ya da mesafedeki sporcuların kullandığı grup startı (en erken).</summary>
    private DateTime? StartedGunOf(Race race)
    {
        if (race.GunTime is { } g) return g;
        var groups = StartedGroupsOf(race.Id);
        return groups.Count == 0 ? null : groups.Min(x => x.GunTime);
    }

    private List<RaceGroup> StartedGroupsOf(int raceId)
    {
        var ids = Engine.Athletes.Where(a => a.RaceId == raceId && a.GroupId != RaceGroup.None).Select(a => a.GroupId).ToHashSet();
        return [.. Groups.Where(g => g.GunTime is not null && ids.Contains(g.Id))];
    }

    /// <summary>
    /// Sıfırlama önizlemesi (yalnızca okur): <paramref name="raceIds"/> null = resmi startı verilmiş bütün mesafeler. Grup startı başka mesafede de
    /// kullanılan bir grup varsa o mesafe de seçilmeden sıfırlanamaz (engel metni).
    /// </summary>
    public RaceResetPreview PreviewRaceReset(IReadOnlyCollection<int>? raceIds = null)
    {
        var now = StartClockNow();
        var chosen = raceIds?.ToHashSet();
        var items = new List<RaceResetItem>();
        var estimates = ActiveEstimatesByRace();
        foreach (var race in Engine.Races.Where(r => StartedGunOf(r) is not null && (chosen is null || chosen.Contains(r.Id))))
        {
            var gun = StartedGunOf(race);
            int started = 0, finished = 0, passes = 0, manual = 0, statuses = 0;
            foreach (var a in Engine.Athletes.Where(a => a.RaceId == race.Id))
            {
                if (a.StatusOverride is not null) statuses++;
                if (Engine.GetResult(a.Id) is not { } r) continue;
                int n = r.CourseTimes?.Count(t => t is not null) ?? 0;
                if (n > 0) started++;
                if (r.Status == AthleteStatus.Finished) finished++;
                passes += n;
                manual += r.CourseManual?.Count(m => m) ?? 0;
            }
            var groups = StartedGroupsOf(race.Id);
            string? blocker = null;
            foreach (var g in groups)
            {
                var other = Engine.Athletes.Where(a => a.GroupId == g.Id && a.RaceId != race.Id).Select(a => a.RaceId).Distinct()
                    .Where(id => chosen is not null && !chosen.Contains(id)).ToList();
                if (other.Count > 0)
                {
                    string names = string.Join(", ", Engine.Races.Where(r => other.Contains(r.Id)).Select(r => r.Name));
                    blocker = $"\"{g.Name}\" grubunun startı {names} mesafesinde de kullanılıyor; o mesafeyi de seçin.";
                }
            }
            items.Add(new RaceResetItem(race.Id, race.Name, AttemptOf(race.Id).Attempt, gun, gun is { } gg ? now - gg : null,
                started, finished, passes, manual, estimates.GetValueOrDefault(race.Id)?.Count ?? 0, statuses, [.. groups.Select(g => g.Name)], blocker));
        }
        return new RaceResetPreview(items, ResetFingerprint(items));
    }

    private Dictionary<int, List<long>> ActiveEstimatesByRace()
    {
        var athleteRace = Engine.Athletes.ToDictionary(a => a.Id, a => a.RaceId);
        return Db.GetEstimates(activeOnly: true).Where(e => athleteRace.ContainsKey(e.AthleteId))
            .GroupBy(e => athleteRace[e.AthleteId]).ToDictionary(g => g.Key, g => g.Select(e => e.Id).ToList());
    }

    // Kullanıcının karar verdiği durum: hangi mesafeler, resmi startları, grup startları ve deneme numaraları. Sporcu geçiş sayıları canlı yarışta
    // sürekli değiştiğinden parmak izine girmez (pencerede bilgi olarak gösterilir).
    private string ResetFingerprint(IEnumerable<RaceResetItem> items) => string.Join(";", items.OrderBy(i => i.RaceId).Select(i =>
        FormattableString.Invariant($"{i.RaceId}:{i.Attempt}:{i.Gun?.Ticks}:{string.Join(",", StartedGroupsOf(i.RaceId).Select(g => $"{g.Id}@{g.GunTime?.Ticks}"))}")));

    /// <summary>
    /// YARIŞI SIFIRLA (onaydan sonra). Pencere açıkken resmi start / deneme değiştiyse hiçbir şey yazılmaz (<see cref="RaceResetResult.Changed"/>,
    /// güncel önizleme). Seçilen mesafeler hiç start verilmemiş duruma döner: resmi Gun Start (ve yalnızca bu mesafelerde kullanılan grup startları)
    /// geçmişe alınıp kaldırılır, yeni deneme açılır ve sıfırlama anından ÖNCEKİ bütün geçişler bu mesafelerin sonucuna girmez (Gun / Mat, ara ve
    /// finish dereceleri, sıralamalar, sayaçlar boşalır). Ham chip okumaları, elle geçiş kayıtları, sporcular, StartList, chip eşleştirmeleri,
    /// parkur ve reader bağlantıları DEĞİŞMEZ; diğer mesafelere dokunulmaz. Önce güvenlik yedeği alınır.
    /// <paramref name="prepareAgain"/>: START noktasındaki reader yeşilse mesafe yeniden START için seçilir (turuncu bekleme).
    /// </summary>
    public RaceResetResult ResetRaces(IReadOnlyCollection<int> raceIds, string userName, string fingerprint, bool prepareAgain = true)
    {
        EnsureWritable();
        if (ResultsFinal) throw new InvalidOperationException("Sonuçlar kesinleşmiş; yarış sıfırlanamaz.");
        if (raceIds.Count == 0) throw new InvalidOperationException("Sıfırlanacak mesafe seçilmedi.");
        var preview = PreviewRaceReset(raceIds);
        if (preview.Items.Count != raceIds.Count || preview.Fingerprint != fingerprint)
        {
            _log.Warn("Yarışı Sıfırla uygulanmadı: onay penceresi açıkken resmi start / deneme değişti; güncel bilgi yeniden soruldu.");
            return new RaceResetResult(false, true, "Pencere açıkken yarış durumu değişti. Güncel bilgiyle yeniden onaylayın.", [], preview);
        }
        if (preview.Items.FirstOrDefault(i => i.Blocker is not null) is { } blocked) throw new InvalidOperationException(blocked.Name + ": " + blocked.Blocker);
        string user = userName.Trim().Length > 0 ? userName.Trim() : "Operatör";
        string? backup = RaceFolderPath is { } folder ? SafetyBackup(Path.Combine(folder, RaceFolder.BackupDir)) : null;
        var cutoff = StartClockNow();
        string resetText = cutoff.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture);

        var groupsToClear = new Dictionary<int, RaceGroup>();
        lock (_attemptGate)
        {
            foreach (var item in preview.Items)
            {
                var groups = StartedGroupsOf(item.RaceId);
                foreach (var g in groups) groupsToClear[g.Id] = g;
                var old = AttemptOf(item.RaceId);
                var hist = new RaceAttemptHistory(old.Attempt, Engine.Races.First(r => r.Id == item.RaceId).GunTime,
                    [.. groups.Select(g => new GroupGunHistory(g.Id, g.Name, g.GunTime!.Value))], cutoff, user, item.Started, item.Finished, item.Passes);
                Attempts[item.RaceId] = new RaceAttemptState(item.RaceId, old.Attempt + 1, cutoff, [.. old.History, hist]);
            }
            SaveAttempts();
        }
        // Kesim zamanı resmi start kaldırılmadan ÖNCE motora verilir: arada eski geçişlerle hesap yapılmaz.
        foreach (var item in preview.Items) Engine.SetReadCutoff(item.RaceId, cutoff);
        foreach (var item in preview.Items)
        {
            if (Engine.Races.First(r => r.Id == item.RaceId).GunTime is not null) SetGun(item.RaceId, null, $"Yarışı Sıfırla — {user}, deneme {item.Attempt} geçmişe alındı");
        }
        foreach (var g in groupsToClear.Values) SetGroupGun(g.Id, null, $"Yarışı Sıfırla — {user}");
        // Önceki denemenin tahmini ara geçişleri (Asistan / Manuel Derece Ekle) silinmez: "yerini aldı" olarak işaretlenir, geçmişte kalır.
        var estimates = ActiveEstimatesByRace();
        int superseded = 0;
        foreach (var item in preview.Items)
        {
            if (estimates.TryGetValue(item.RaceId, out var estIds) && estIds.Count > 0) superseded += Db.SupersedeEstimates(estIds, $"Yarışı Sıfırla — deneme {item.Attempt} kapatıldı ({user})");
        }
        lock (_startPrepGate)
        {
            foreach (var key in _startPreps.Keys.Where(t => preview.Items.Any(i => i.RaceId == t.RaceId) || groupsToClear.ContainsKey(t.GroupId)).ToList()) _startPreps.Remove(key);
        }
        AddCentralResets(preview.Items.Select(i => (i.RaceId, AttemptOf(i.RaceId).Attempt)), resetText);
        RecalculateNow();

        foreach (var item in preview.Items)
        {
            _log.Info($"YARIŞ SIFIRLANDI: {item.Name} — deneme {item.Attempt} → {item.Attempt + 1}; resmi start {TimeFormat.DateClock(item.Gun)} geçmişe alındı"
                      + (item.Groups.Count > 0 ? $" (grup startları: {string.Join(", ", item.Groups)})" : "")
                      + $"; geçen süre {(item.Elapsed is { } e ? RaceDegree.Text(e) : "—")}, start alan {item.Started}, finish {item.Finished}, temizlenen geçiş {item.Passes}"
                      + $" (elle {item.ManualPasses}, tahmini {item.Estimates}); kesim zamanı {TimeFormat.DateClock(cutoff)}; {user}. Ham chip okumaları, sporcular ve chip eşleştirmeleri değişmedi."
                      + (backup is not null ? $" Yedek: {Path.GetFileName(backup)}." : ""));
        }
        var ids = preview.Items.Select(i => i.RaceId).ToList();
        if (prepareAgain)
        {
            foreach (int id in ids)
            {
                var target = new StartPrepTarget(id, 0, Engine.Races.First(r => r.Id == id).Name);
                if (CanSelectStart(target) && GetStartReadiness(target).Ready) SelectStartTarget(target, user);
            }
        }
        var result = new RaceResetResult(true, false, $"Yarış sıfırlandı: {string.Join(", ", preview.Items.Select(i => i.Name))}. Yeni START verilebilir.", ids, null);
        StructureChanged?.Invoke();
        try
        {
            RaceResetDone?.Invoke(result);
        }
        catch (Exception ex)
        {
            _log.Error("Yarış sıfırlama dinleyicisi hatası (sıfırlama kaydedildi)", ex);
        }
        return result;
    }

    // ===================================================================== merkezi sunucu

    private List<CentralStartReset> LoadCentralResets()
    {
        if (Db.GetSetting(CentralResetsKey) is not { Length: > 0 } json) return [];
        try
        {
            return JsonSerializer.Deserialize<List<CentralStartReset>>(json) ?? [];
        }
        catch (JsonException ex)
        {
            _log.Error("Merkeze bildirilecek sıfırlama listesi okunamadı (" + CentralResetsKey + ")", ex);
            return [];
        }
    }

    private void AddCentralResets(IEnumerable<(int RaceId, int Attempt)> items, string resetAt)
    {
        if (DataClass != DataClass.Real || CentralRaceUid is not { } uid) return;
        lock (_attemptGate)
        {
            var list = LoadCentralResets();
            foreach (var (raceId, attempt) in items)
            {
                list.RemoveAll(x => x.RaceId == raceId);
                list.Add(new CentralStartReset(raceId, $"{uid}/d{raceId}", attempt, resetAt));
            }
            Db.SetSetting(CentralResetsKey, JsonSerializer.Serialize(list));
        }
    }

    /// <summary>Merkeze henüz bildirilmemiş sıfırlamalar (sunucu onaylayana kadar; YBT.exe kapanıp açılsa da korunur).</summary>
    public IReadOnlyList<CentralStartReset> CentralPendingResets()
    {
        if (DataClass != DataClass.Real || CentralRaceUid is null) return [];
        lock (_attemptGate) return LoadCentralResets();
    }

    /// <summary>Sunucu onayladı: bildirilen denemeler listeden çıkar (daha yeni deneme beklemede kalır).</summary>
    public void MarkCentralResetsSent(IEnumerable<CentralStartReset> sent)
    {
        lock (_attemptGate)
        {
            var list = LoadCentralResets();
            int n = list.RemoveAll(x => sent.Any(s => s.RaceId == x.RaceId && s.Attempt >= x.Attempt));
            if (n > 0) Db.SetSetting(CentralResetsKey, JsonSerializer.Serialize(list));
        }
    }

    // ===================================================================== fiziksel START

    /// <summary>Zamanı Eşitle sırasında ve hemen sonrasında reader'ın ürettiği zaman damgası START sayılmaz (belgede setdate davranışı tanımlı değil).</summary>
    internal void MarkClockChange(int readerId, TimeSpan after)
    {
        lock (_physicalGate) _clockChangeUntilUtc[readerId] = DateTime.UtcNow + after;
    }

    /// <summary>Canlı bağlantıdan gelen zaman damgası kaydı sıraya alınır (okuma hattını bekletmez; aynı reader'ın kayıtları geliş sırasıyla işlenir).</summary>
    internal void QueuePhysicalStart(int readerId, IpicoTimestamp stamp, DateTime pcReceivedUtc)
    {
        var queue = _stampQueue;
        if (queue is null)
        {
            var created = Channel.CreateUnbounded<(int, IpicoTimestamp, DateTime)>(new UnboundedChannelOptions { SingleReader = true });
            queue = Interlocked.CompareExchange(ref _stampQueue, created, null) ?? created;
            if (ReferenceEquals(queue, created)) _ = Task.Run(PhysicalStartLoopAsync);
        }
        queue.Writer.TryWrite((readerId, stamp, pcReceivedUtc));
    }

    private async Task PhysicalStartLoopAsync()
    {
        try
        {
            await foreach (var (readerId, stamp, pcUtc) in _stampQueue!.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
            {
                try
                {
                    HandlePhysicalStart(readerId, stamp, pcUtc);
                }
                catch (Exception ex)
                {
                    _log.Error($"Fiziksel START işlenemedi (ham paket kaydedildi): {stamp.Raw}", ex);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Beklenen: yarış kapatılırken kuyruk durdurulur.
        }
    }

    /// <summary>
    /// Fiziksel START (reader Time Stamp girişi): kayıt AYNEN günlüğe yazılır ve değerlendirilir. Kabul koşulları: canlı, yarışta etkin ve START görevi
    /// olan reader; aynı basışın ikinci kaydı değil; reader saati değiştirilmiyor; reader zamanı Master Clock'a göre taze (eski / yeniden gönderilen
    /// paket yeni yarış başlatmaz); reader YEŞİL (bağlı + saati doğrulanmış); bu reader'ın noktasında START için seçili (hazır) mesafe / grup var ve
    /// hepsi başlangıç koşulunu sağlıyor (kısmi start yok); kayıt mesafenin son sıfırlamasından sonra. Resmi Gun Start = reader'ın ürettiği zaman
    /// damgası (saniyenin yüzde biri dahil; ağ gecikmesi dereceye geçmez) — fare ile START ile aynı ortak yol (<see cref="StartTargets"/>). Kayıt
    /// chip okuması DEĞİLDİR; hiçbir sporcuya bireysel derece yazılmaz.
    /// </summary>
    public PhysicalStartEvent HandlePhysicalStart(int readerId, IpicoTimestamp stamp, DateTime pcReceivedUtc)
    {
        lock (_physicalGate)
        {
            var reader = Readers.FirstOrDefault(r => r.Config.Id == readerId);
            string name = reader?.Config.Name ?? readerId.ToString(CultureInfo.InvariantCulture);
            _log.Info($"FİZİKSEL START sinyali alındı: {name} — ham paket {stamp.Raw}, reader zaman damgası {TimeFormat.DateClock(stamp.ReaderTime)}"
                      + $" (bilgisayara ulaşma {TimeFormat.DateClock(pcReceivedUtc.ToLocalTime())}), ek baytlar {stamp.Extra} (belgede açıklanmıyor; yorumlanmadı).");
            PhysicalStartEvent Done(bool ok, string reason, IReadOnlyList<string>? targets = null, DateTime? gun = null, bool same = false)
            {
                var ev = new PhysicalStartEvent(pcReceivedUtc, readerId, name, stamp.Raw, stamp.ReaderTime, stamp.Extra, ok, same, reason, targets ?? [], gun);
                LastPhysicalStart = ev;
                if (ok) _log.Info($"FİZİKSEL START KABUL EDİLDİ: {name} → {string.Join(", ", ev.Targets)}; kaydedilen resmi Gun Start {TimeFormat.DateClock(gun)} (reader zaman damgası).");
                else _log.Warn($"FİZİKSEL START {(same ? "YOK SAYILDI" : "REDDEDİLDİ")}: {name} — {reason}" + (ev.Targets.Count > 0 ? $" (seçili: {string.Join(", ", ev.Targets)})" : "") + ". Resmi start yazılmadı.");
                reader?.AddEvent(!ok && !same, ok ? $"Fiziksel START kabul edildi: {string.Join(", ", ev.Targets)}" : $"Fiziksel START {(same ? "yok sayıldı" : "reddedildi")}: {reason}");
                try
                {
                    PhysicalStartReceived?.Invoke(ev);
                }
                catch (Exception ex)
                {
                    _log.Error("Fiziksel START dinleyicisi hatası", ex);
                }
                return ev;
            }

            if (reader is null) return Done(false, "Reader bu yarışta kayıtlı değil.");
            if (_lastStamp.TryGetValue(readerId, out var last) && stamp.ReaderTime >= last && stamp.ReaderTime - last <= SamePressWindow)
                return Done(false, $"Aynı basışın sonraki kaydı ({(stamp.ReaderTime - last).TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture)} sn sonra)", same: true);
            _lastStamp[readerId] = stamp.ReaderTime;

            if (ReadOnly) return Done(false, "Yarış salt okunur açık.");
            if (ResultsFinal) return Done(false, "Sonuçlar kesinleşmiş.");
            if (!HasStartRole(reader)) return Done(false, "Bu reader'ın START görevi yok (noktası hiçbir mesafenin start noktası değil, dosya kaynağı ya da yarıştan kaldırılmış).");
            if (_clockChangeUntilUtc.TryGetValue(readerId, out var until) && DateTime.UtcNow <= until)
                return Done(false, "Reader saati şu anda eşitleniyor; bu sırada gelen zaman damgası START sayılmaz.");
            var now = StartClockNow();
            if ((now - stamp.ReaderTime).Duration() > PhysicalStartFreshness)
                return Done(false, $"Eski ya da yeniden gönderilmiş paket: reader zamanı {TimeFormat.DateClock(stamp.ReaderTime)}, Master Clock {TimeFormat.DateClock(now)}"
                                   + $" (fark {(now - stamp.ReaderTime).TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)} sn > {PhysicalStartFreshness.TotalSeconds:0} sn)");
            var light = StartPrepLight(reader);
            if (light.Color != ReaderLightColor.Green)
                return Done(false, light.Color == ReaderLightColor.Black ? $"Reader bağlı değil ({light.Text})" : $"Reader zamanı doğrulanmamış ({light.Text}). Önce Zamanı Eşitle");

            var targets = PreparedStartTargets().Where(e => e.ReaderId == readerId || StartsAt(e.Target, reader.Config.PointId)).Select(e => e.Target).ToList();
            if (targets.Count == 0) return Done(false, "Bu reader'ın noktasında START için seçili (hazır) mesafe yok");
            var names = targets.Select(t => t.Name).ToList();
            var problems = targets.Select(t => (t, R: GetStartReadiness(t))).Where(x => !x.R.Ready).Select(x => $"{x.t.Name}: {x.R.Text}").ToList();
            if (problems.Count > 0) return Done(false, "Başlangıç koşulu sağlanmıyor (kısmi start verilmez): " + string.Join("; ", problems), names);
            foreach (var t in targets)
            {
                foreach (var race in RacesOf(t))
                {
                    if (AttemptOf(race.Id).Cutoff is { } cut && stamp.ReaderTime <= cut)
                        return Done(false, $"{race.Name}: kayıt son sıfırlamadan ({TimeFormat.DateClock(cut)}) önceki zamana ait", names);
                }
            }
            try
            {
                var given = StartTargets(targets, stamp.ReaderTime, $"FİZİKSEL START — {reader.Config.Name}", "Reader düğmesi", timeSource: $"reader zaman damgası, ham paket {stamp.Raw}");
                return Done(true, "Kabul edildi", [.. given.Targets.Select(t => t.Name)], given.GunTime);
            }
            catch (InvalidOperationException ex)
            {
                return Done(false, ex.Message, names);
            }
        }
    }

    /// <summary>Hedefin bütün mesafelerinin start noktası (parkurda Start yoksa Finish noktası) bu nokta mı.</summary>
    private bool StartsAt(StartPrepTarget target, int pointId)
    {
        var races = RacesOf(target);
        return races.Count > 0 && races.All(race =>
        {
            var slots = Engine.GetCourseSlots(race.Id);
            var point = slots.FirstOrDefault(s => s.Role == PointKind.Start)?.Point ?? slots.LastOrDefault(s => s.Role == PointKind.Finish)?.Point;
            return point?.Id == pointId;
        });
    }
}
