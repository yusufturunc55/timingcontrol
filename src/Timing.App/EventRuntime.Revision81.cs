using Timing.Clock;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;

namespace Timing.App;

/// <summary>Revizyon 81: START hazırlığının hedefi — resmi startı henüz verilmemiş mesafe (<see cref="GroupId"/> 0) ya da yarış grubu.</summary>
public sealed record StartPrepTarget(int RaceId, int GroupId, string Name)
{
    public bool IsGroup => GroupId > 0;
}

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

/// <summary>Revizyon 81: START düğmesinin sonucu.</summary>
public sealed record StartGiven(DateTime GunTime, IReadOnlyList<StartPrepTarget> Targets, string Message);

/// <summary>
/// Revizyon 81: START görevi olan reader için manuel start hazırlığı. "Start Vermeye Hazır" yalnızca reader GERÇEKTEN bağlı ve saati doğrulanmış
/// şekilde eşitken (ortak ışık yeşil) yapılır; hazırlık bu denetimleri geçersiz kılmaz — START anında yeniden denetlenir. Hazırlık yarışı başlatmaz,
/// hiçbir şey yazmaz; reader bağlantısına ve ham chip okumalarına dokunulmaz. START: resmi Gun Start (<see cref="SetGun"/> / <see cref="SetGroupGun"/>,
/// mevcut kayıt ve merkezi sunucu bildirimi yolu) yalnızca startı verilmemiş hedeflere yazılır — verilmiş start'ın üzerine YAZILMAZ.
/// </summary>
public sealed partial class EventRuntime
{
    private readonly Dictionary<int, StartPrep> _startPreps = [];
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

    /// <summary>
    /// Reader'ın noktasında resmi startı henüz verilmemiş hedefler: startı olmayan mesafeler ve kendi startı olmayan, noktadaki mesafelerde resmi
    /// startı bulunmayan sporcusu olan yarış grupları. Başlamış mesafe / grup listelenmez; diğerleri bağımsız değerlendirilir.
    /// </summary>
    public IReadOnlyList<StartPrepTarget> StartPrepCandidates(ReaderRuntime reader)
    {
        var races = StartRoleRacesAt(reader.Config.PointId);
        var list = races.Where(r => r.GunTime is null).Select(r => new StartPrepTarget(r.Id, 0, r.Name)).ToList();
        var raceIds = races.Select(r => r.Id).ToHashSet();
        foreach (var g in Groups.Where(g => g.GunTime is null))
        {
            bool waiting = Engine.Athletes.Any(a => a.GroupId == g.Id && raceIds.Contains(a.RaceId) && Engine.GetOfficialStart(a.Id) is null);
            if (waiting) list.Add(new StartPrepTarget(0, g.Id, "Grup: " + g.Name));
        }
        return list;
    }

    /// <summary>Etkin hazırlık (yoksa null).</summary>
    public StartPrep? GetStartPrep(int readerId)
    {
        lock (_startPrepGate) return _startPreps.GetValueOrDefault(readerId);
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
                : "Başlamamış mesafeler başka bir reader kartında START bekliyor.";
        }
        var light = StartPrepLight(reader);
        return light.Color switch
        {
            ReaderLightColor.Green => null,
            ReaderLightColor.Black => "Reader bağlı değil (" + light.Text + "). START hazırlığı için reader bağlı ve saati doğrulanmış olmalı.",
            _ => "Reader saati doğrulanmış şekilde eşit değil (" + light.Text + "). Önce Zamanı Eşitle.",
        };
    }

    /// <summary>Başka bir hazırlıkta beklemeyen başlamamış hedefler.</summary>
    private List<StartPrepTarget> FreeCandidates(ReaderRuntime reader)
    {
        lock (_startPrepGate)
        {
            var taken = _startPreps.Values.Where(p => p.ReaderId != reader.Config.Id).SelectMany(p => p.Targets).ToHashSet();
            return [.. StartPrepCandidates(reader).Where(t => !taken.Contains(t))];
        }
    }

    /// <summary>
    /// Hazırlığa geçer (kart turuncu, START BEKLENİYOR). <paramref name="targets"/> null = başka hazırlıkta olmayan bütün başlamamış hedefler.
    /// Yarış başlamaz, hiçbir kayıt değişmez. Koşul sağlanmıyorsa <see cref="InvalidOperationException"/>.
    /// </summary>
    public StartPrep PrepareStart(int readerId, IReadOnlyList<StartPrepTarget>? targets, string userName)
    {
        var reader = Readers.FirstOrDefault(r => r.Config.Id == readerId) ?? throw new ArgumentException("Reader bulunamadı.");
        if (StartPrepBlocker(reader) is { } blocked) throw new InvalidOperationException(blocked);
        var free = FreeCandidates(reader);
        var chosen = targets is null ? free : [.. targets.Where(free.Contains)];
        if (chosen.Count == 0) throw new InvalidOperationException("START verilecek mesafe / grup seçilmedi.");
        var prep = new StartPrep(readerId, chosen, Now, userName.Trim().Length > 0 ? userName.Trim() : "Operatör");
        lock (_startPrepGate) _startPreps[readerId] = prep;
        _log.Info($"START hazırlığı: {reader.Config.Name} ({StartPrepLight(reader).Text}) → {prep.TargetText} — {prep.UserName}. Yarış başlamadı; reader okumaya devam ediyor.");
        return prep;
    }

    /// <summary>Hazırlığı iptal eder (resmi start yazılmaz). Hazırlık yoksa false.</summary>
    public bool CancelStartPrep(int readerId, string userName)
    {
        StartPrep? prep;
        lock (_startPrepGate)
        {
            if (!_startPreps.Remove(readerId, out prep)) return false;
        }
        string name = Readers.FirstOrDefault(r => r.Config.Id == readerId)?.Config.Name ?? readerId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _log.Info($"START hazırlığı iptal edildi: {name} → {prep.TargetText} — {userName}. Resmi start yazılmadı.");
        return true;
    }

    /// <summary>
    /// START anının saati: gerçek yarışta doğrulanmış referans (NTP) saati — reader saatleri bununla eşit olduğu için bilgisayar saatinin sapması
    /// resmi starta geçmez; referans yoksa (yeşil olamaz) ya da simülasyonda <see cref="Now"/>.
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
    /// START: saat basıldığı anda alınır; reader yeniden denetlenir (bağlı + saat doğrulanmış değilse RED, hazırlık sürer). Startı bu arada başka yoldan
    /// verilmiş hedef atlanır (üzerine yazılmaz). Resmi start mevcut yolla kaydedilir (günlük, sonuç hesabı, merkezi sunucu bildirimi).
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
        var open = StartPrepCandidates(reader).ToHashSet();
        var given = prep.Targets.Where(open.Contains).ToList();
        lock (_startPrepGate) _startPreps.Remove(readerId);
        if (given.Count == 0)
        {
            _log.Warn($"START verilmedi ({reader.Config.Name}): hedeflerin ({prep.TargetText}) startı başka yoldan verilmiş. Hazırlık kapatıldı.");
            throw new InvalidOperationException("Bu hedeflerin startı zaten verilmiş; yeniden START verilmedi.");
        }
        string source = $"START düğmesi — {reader.Config.Name}, {(userName.Trim().Length > 0 ? userName.Trim() : "Operatör")}" +
                        (DataClass != DataClass.Sim && ReferenceClock?.Current is not null ? ", referans (NTP) saati" : "");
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
