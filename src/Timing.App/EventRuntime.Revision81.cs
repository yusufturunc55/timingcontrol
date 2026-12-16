using Timing.Clock;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;

namespace Timing.App;

/// <summary>Revizyon 81: START hazırlığının hedefi — resmi startı henüz verilmemiş mesafe (<see cref="GroupId"/> 0) ya da yarış grubu.</summary>
public sealed record StartPrepTarget(int RaceId, int GroupId, string Name)
{
    public bool IsGroup => GroupId > 0;

    /// <summary>Revizyon 82: kimlik mesafe / grup numarasıdır (ad değişse de aynı hedef).</summary>
    public bool Equals(StartPrepTarget? other) => other is not null && RaceId == other.RaceId && GroupId == other.GroupId;

    public override int GetHashCode() => HashCode.Combine(RaceId, GroupId);
}

/// <summary>Revizyon 82: hazırlıktaki tek hedef. <paramref name="ReaderId"/> 0 = sol paneldeki seçim kutusu, değilse reader kartındaki "Start Vermeye Hazır".</summary>
public sealed record StartPrepEntry(StartPrepTarget Target, int ReaderId, DateTime PreparedAt, string UserName);

/// <summary>Revizyon 81: reader kartındaki etkin START hazırlığı (yalnızca bellek; resmi start DEĞİL, yarış başlamamıştır).</summary>
public sealed record StartPrep(int ReaderId, IReadOnlyList<StartPrepTarget> Targets, DateTime PreparedAt, string UserName)
{
    public string TargetText => string.Join(", ", Targets.Select(t => t.Name));
}

/// <summary>Revizyon 81: hazırlık kartının görünümü — renk ortak reader ışığından (READER RENK STANDARDI), START yalnızca yeşilde etkin.</summary>
public sealed record StartPrepView(StartPrep Prep, ReaderLight Light)
{
    public bool CanStart => Light.Color == ReaderLightColor.Green;
}

/// <summary>Revizyon 81 / 82: START sonucu — aynı anda başlatılan bütün hedefler aynı resmi start zamanını alır.</summary>
public sealed record StartGiven(DateTime GunTime, IReadOnlyList<StartPrepTarget> Targets, string Message);

/// <summary>
/// Revizyon 81: START görevi olan reader için manuel start hazırlığı. "Start Vermeye Hazır" yalnızca reader GERÇEKTEN bağlı ve saati doğrulanmış
/// şekilde eşitken (ortak ışık yeşil) yapılır; hazırlık bu denetimleri geçersiz kılmaz — START anında yeniden denetlenir. Hazırlık yarışı başlatmaz,
/// hiçbir şey yazmaz; reader bağlantısına ve ham chip okumalarına dokunulmaz. START: resmi Gun Start (<see cref="SetGun"/> / <see cref="SetGroupGun"/>,
/// mevcut kayıt ve merkezi sunucu bildirimi yolu) yalnızca startı verilmemiş hedeflere yazılır — verilmiş start'ın üzerine YAZILMAZ.
/// Revizyon 82: hazırlık hedef (mesafe / grup) başınadır; reader kartı, sol paneldeki seçim kutuları ve YARIŞ START düğmesi aynı listeyi ve aynı
/// start yazma yolunu (<see cref="StartTargets"/>) kullanır.
/// </summary>
public sealed partial class EventRuntime
{
    private readonly Dictionary<StartPrepTarget, StartPrepEntry> _startPreps = [];
    private readonly Lock _startPrepGate = new();

    /// <summary>
    /// Tanılama / test: hazırlık kararında kullanılan ışık. YALNIZCA simülasyon yarışında dikkate alınır (simülasyon reader'ı hiçbir zaman yeşil
    /// olmadığından arayüz tanılaması başka yoldan sınanamaz); gerçek yarışta her zaman <see cref="GetReaderLight"/>.
    /// </summary>
    public Func<ReaderRuntime, ReaderLight>? StartPrepLightOverride { get; set; }

    /// <summary>Hazırlık ve START için kullanılan ışık (gerçek yarışta ortak kural).</summary>
    public ReaderLight StartPrepLight(ReaderRuntime reader) =>
        DataClass == DataClass.Sim && StartPrepLightOverride is { } o ? o(reader) : GetReaderLight(reader);

    /// <summary>Noktayı parkurunda START görevinde (ayrı Start ya da ortak Start / Finish halısı) kullanan mesafeler — motorun parkur yuvalarından.</summary>
    public IReadOnlyList<Race> StartRoleRacesAt(int pointId) =>
        [.. Engine.Races.Where(r => Engine.GetCourseSlots(r.Id).Any(s => s.Role == PointKind.Start && s.Point.Id == pointId))];

    /// <summary>Reader'ın START görevi var mı (dosya kaynağı ve yarıştan kaldırılmış reader hariç).</summary>
    public bool HasStartRole(ReaderRuntime reader) =>
        (DataClass == DataClass.Sim || !IsFileReader(reader.Config)) && !IsRemovedReader(reader.Config.Id) && StartRoleRacesAt(reader.Config.PointId).Count > 0;

    /// <summary>Hedefin resmi startı henüz verilmemiş mi (mesafe: kendi startı yok; grup: kendi startı yok ve resmi startı olmayan sporcusu var).</summary>
    public bool IsStartPending(StartPrepTarget t)
    {
        if (!t.IsGroup) return Engine.Races.FirstOrDefault(r => r.Id == t.RaceId) is { GunTime: null };
        return Groups.FirstOrDefault(g => g.Id == t.GroupId) is { GunTime: null }
               && Engine.Athletes.Any(a => a.GroupId == t.GroupId && (t.RaceId == 0 || a.RaceId == t.RaceId) && Engine.GetOfficialStart(a.Id) is null);
    }

    /// <summary>
    /// Reader'ın noktasında resmi startı henüz verilmemiş hedefler: startı olmayan mesafeler ve kendi startı olmayan, noktadaki mesafelerde resmi
    /// startı bulunmayan sporcusu olan yarış grupları. Başlamış mesafe / grup listelenmez; diğerleri bağımsız değerlendirilir.
    /// </summary>
    public IReadOnlyList<StartPrepTarget> StartPrepCandidates(ReaderRuntime reader)
    {
        var races = StartRoleRacesAt(reader.Config.PointId);
        var list = races.Where(r => r.GunTime is null).Select(r => new StartPrepTarget(r.Id, 0, r.Name)).ToList();
        // Revizyon 103 (kök neden): grup startı motorda GENELDİR (sporcunun mesafe startından önce gelir). Birden çok mesafeye yayılan grup
        // (ör. bütün mesafelerin "Genel" grubu) burada hedef olursa bir mesafenin START'ı diğer mesafelerin sporcularını da o saatten başlatır.
        // Yalnızca tek mesafeye özgü gruplar hedef olabilir (Mesafeler paneliyle aynı ilke).
        var raceIds = races.Select(r => r.Id).ToHashSet();
        foreach (var g in Groups.Where(g => g.GunTime is null && !SpansDistances(g.Id)))
        {
            bool waiting = Engine.Athletes.Any(a => a.GroupId == g.Id && raceIds.Contains(a.RaceId) && Engine.GetOfficialStart(a.Id) is null);
            if (waiting) list.Add(new StartPrepTarget(0, g.Id, "Grup: " + g.Name));
        }
        return list;
    }

    /// <summary>Revizyon 103: grubun sporcuları birden çok mesafede mi (böyle grubun startı mesafeleri birbirine bağlar).</summary>
    public bool SpansDistances(int groupId) =>
        Engine.Athletes.Where(a => a.GroupId == groupId).Select(a => a.RaceId).Distinct().Skip(1).Any();

    /// <summary>Etkin reader kartı hazırlığı (yoksa null).</summary>
    public StartPrep? GetStartPrep(int readerId)
    {
        lock (_startPrepGate)
        {
            var mine = _startPreps.Values.Where(e => e.ReaderId == readerId).ToList();
            return mine.Count == 0 ? null : new StartPrep(readerId, [.. mine.Select(e => e.Target)], mine.Min(e => e.PreparedAt), mine[0].UserName);
        }
    }

    /// <summary>Kart görünümü: hazırlık yoksa null; varsa güncel ışıkla.</summary>
    public StartPrepView? GetStartPrepView(ReaderRuntime reader) =>
        GetStartPrep(reader.Config.Id) is { } p ? new StartPrepView(p, StartPrepLight(reader)) : null;

    /// <summary>"Start Vermeye Hazır" yapılamıyorsa nedeni (yapılabiliyorsa null).</summary>
    public string? StartPrepBlocker(ReaderRuntime reader)
    {
        if (ReadOnly) return "Yarış salt okunur açık.";
        if (ResultsFinal) return "Sonuçlar kesinleşmiş; START verilemez.";
        if (!HasStartRole(reader)) return "Bu reader'ın START görevi yok.";
        if (GetStartPrep(reader.Config.Id) is not null) return "START hazırlığı zaten etkin.";
        var free = FreeCandidates(reader);
        if (free.Count == 0)
        {
            return StartPrepCandidates(reader).Count == 0
                ? "Bu reader'ın mesafelerine / gruplarına START verilmiş; yeniden hazırlık yapılamaz."
                : "Başlamamış mesafeler zaten START için seçili (başka reader kartında ya da Mesafeler panelinde).";
        }
        var light = StartPrepLight(reader);
        return light.Color switch
        {
            ReaderLightColor.Green => null,
            ReaderLightColor.Black => "Reader bağlı değil (" + light.Text + "). START hazırlığı için reader bağlı ve saati doğrulanmış olmalı.",
            _ => "Reader saati doğrulanmış şekilde eşit değil (" + light.Text + "). Önce Zamanı Eşitle.",
        };
    }

    /// <summary>Hazırlıkta olmayan başlamamış hedefler.</summary>
    private List<StartPrepTarget> FreeCandidates(ReaderRuntime reader)
    {
        lock (_startPrepGate) return [.. StartPrepCandidates(reader).Where(t => !_startPreps.ContainsKey(t))];
    }

    /// <summary>
    /// Hazırlığa geçer (kart turuncu, START BEKLENİYOR). <paramref name="targets"/> null = hazırlıkta olmayan bütün başlamamış hedefler.
    /// Yarış başlamaz, hiçbir kayıt değişmez. Koşul sağlanmıyorsa <see cref="InvalidOperationException"/>.
    /// </summary>
    public StartPrep PrepareStart(int readerId, IReadOnlyList<StartPrepTarget>? targets, string userName)
    {
        var reader = Readers.FirstOrDefault(r => r.Config.Id == readerId) ?? throw new ArgumentException("Reader bulunamadı.");
        if (StartPrepBlocker(reader) is { } blocked) throw new InvalidOperationException(blocked);
        var free = FreeCandidates(reader);
        var chosen = targets is null ? free : [.. targets.Where(free.Contains)];
        if (chosen.Count == 0) throw new InvalidOperationException("START verilecek mesafe / grup seçilmedi.");
        string user = userName.Trim().Length > 0 ? userName.Trim() : "Operatör";
        var at = Now;
        lock (_startPrepGate)
        {
            foreach (var t in chosen) _startPreps[t] = new StartPrepEntry(t, readerId, at, user);
        }
        var prep = GetStartPrep(readerId)!;
        _log.Info($"START hazırlığı: {reader.Config.Name} ({StartPrepLight(reader).Text}) → {prep.TargetText} — {user}. Yarış başlamadı; reader okumaya devam ediyor.");
        return prep;
    }

    /// <summary>Reader kartı hazırlığını iptal eder (resmi start yazılmaz). Hazırlık yoksa false.</summary>
    public bool CancelStartPrep(int readerId, string userName)
    {
        List<StartPrepEntry> removed;
        lock (_startPrepGate)
        {
            removed = [.. _startPreps.Values.Where(e => e.ReaderId == readerId)];
            foreach (var e in removed) _startPreps.Remove(e.Target);
        }
        if (removed.Count == 0) return false;
        string name = Readers.FirstOrDefault(r => r.Config.Id == readerId)?.Config.Name ?? readerId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _log.Info($"START hazırlığı iptal edildi: {name} → {string.Join(", ", removed.Select(e => e.Target.Name))} — {userName}. Resmi start yazılmadı.");
        return true;
    }

    /// <summary>
    /// Master Clock: START anının saati. Gerçek yarışta doğrulanmış referans (NTP) saati — reader saatleri bununla eşit olduğu için bilgisayar saatinin
    /// sapması resmi starta geçmez; referans yoksa (reader yeşil olamaz) ya da simülasyonda <see cref="Now"/>.
    /// </summary>
    public DateTime StartClockNow()
    {
        if (DataClass != DataClass.Sim && ReferenceClock?.Current is { } r)
        {
            var utc = DateTime.UtcNow;
            return DateTime.SpecifyKind(utc - r.PcOffset + ReferenceZone.GetUtcOffset(utc), DateTimeKind.Unspecified);
        }
        return Now;
    }

    /// <summary>
    /// Reader kartındaki START: saat basıldığı anda alınır; reader yeniden denetlenir (bağlı + saat doğrulanmış değilse RED, hazırlık sürer). Startı bu
    /// arada başka yoldan verilmiş hedef atlanır (üzerine yazılmaz). Resmi start ortak yoldan (<see cref="StartTargets"/>) kaydedilir.
    /// </summary>
    public StartGiven GiveStart(int readerId, string userName)
    {
        var at = StartClockNow();
        EnsureWritable();
        if (ResultsFinal) throw new InvalidOperationException("Sonuçlar kesinleşmiş; START verilemez.");
        var reader = Readers.FirstOrDefault(r => r.Config.Id == readerId) ?? throw new ArgumentException("Reader bulunamadı.");
        var prep = GetStartPrep(readerId) ?? throw new InvalidOperationException("Bu reader için START hazırlığı yok.");
        var light = StartPrepLight(reader);
        if (light.Color != ReaderLightColor.Green)
        {
            string why = light.Color == ReaderLightColor.Black ? "Reader bağlı değil" : "Reader saati doğrulanmış şekilde eşit değil";
            _log.Warn($"START reddedildi ({reader.Config.Name}): {why} — {light.Text}. Resmi start yazılmadı.");
            throw new InvalidOperationException(why + " (" + light.Text + "). START verilmedi.");
        }
        return StartTargets(prep.Targets, at, $"START düğmesi — {reader.Config.Name}", userName);
    }

    /// <summary>
    /// Ortak resmi start yazma yolu (reader kartı START ve YARIŞ START düğmesi): hedefler hazırlıktan çıkarılır; startı bu arada verilmiş hedef atlanır
    /// (üzerine yazılmaz); kalanların hepsine AYNI <paramref name="at"/> zamanı <see cref="SetGun"/> / <see cref="SetGroupGun"/> ile yazılır. Seçilmeyen
    /// hedeflere dokunulmaz. Hiç hedef kalmadıysa hiçbir şey yazılmaz.
    /// </summary>
    private StartGiven StartTargets(IReadOnlyList<StartPrepTarget> targets, DateTime at, string what, string userName, string? timeSource = null)
    {
        lock (_startPrepGate)
        {
            foreach (var t in targets) _startPreps.Remove(t);
        }
        // Revizyon 103: birden çok mesafeye yayılan grup hiçbir START yolundan başlatılmaz (diğer mesafelerin startını bağlardı) — savunma katmanı.
        foreach (var t in targets.Where(t => t.IsGroup && SpansDistances(t.GroupId)))
        {
            _log.Warn($"START: \"{t.Name}\" grubu birden çok mesafede sporcu içerdiği için başlatılmadı (her mesafenin startı bağımsızdır).");
        }
        var given = targets.Where(t => !(t.IsGroup && SpansDistances(t.GroupId))).Where(IsStartPending).ToList();
        if (given.Count == 0)
        {
                _log.Warn($"START verilmedi ({what}): hedeflerin ({string.Join(", ", targets.Select(t => t.Name))}) startı başka yoldan verilmiş. Hazırlık kapatıldı.");
            throw new InvalidOperationException("Bu hedeflerin startı zaten verilmiş; yeniden START verilmedi.");
        }
        string source = $"{what}, {(userName.Trim().Length > 0 ? userName.Trim() : "Operatör")}" +
                        (timeSource is not null ? ", " + timeSource : DataClass != DataClass.Sim && ReferenceClock?.Current is not null ? ", Master Clock (referans NTP saati)" : "");
        foreach (var t in given)
        {
            if (t.IsGroup) SetGroupGun(t.GroupId, at, source);
            else SetGun(t.RaceId, at, source);
        }
        RecalculateNow();
        string text = $"START verildi: {string.Join(", ", given.Select(t => t.Name))} — {TimeFormat.DateClock(at)}";
        _log.Info(text + $" (bilgisayar saati {TimeFormat.DateClock(Now)}). Ham okumalar değişmedi.");
        return new StartGiven(at, given, text);
    }
}
