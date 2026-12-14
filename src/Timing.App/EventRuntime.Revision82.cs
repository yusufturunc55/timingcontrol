using System.Globalization;
using Timing.Clock;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;

namespace Timing.App;

/// <summary>Revizyon 82: hedefin başlangıç koşulu — start noktasındaki reader'lardan en az biri bağlı ve saati doğrulanmış (yeşil) mi.</summary>
public sealed record StartReadiness(bool Ready, string Text);

/// <summary>Revizyon 82: merkezi sunucuya bildirilen resmi start (mesafe ya da mesafedeki yarış grubu).</summary>
public sealed record CentralOfficialStart(string DistanceUid, string? Group, string Start, int Attempt = 1);

/// <summary>
/// Revizyon 82: mesafe seçimli YARIŞ START. Sol paneldeki seçim kutusu hedefi (mesafe / grup) hazırlığa alır ya da çıkarır — reader kartı
/// hazırlığıyla (Revizyon 81) aynı liste. YARIŞ START yalnızca hazırlıktaki hedefleri, hepsi başlangıç koşulunu sağlıyorsa, AYNI Master Clock
/// zamanıyla başlatır (kısmi start yok; sorunlu hedef bildirilir). Seçilmeyen / daha önce başlamış hedeflere dokunulmaz. Reader rengi fiziksel
/// cihazın durumudur; mesafenin yarış durumu (hazır / başladı) ayrı gösterilir.
/// </summary>
public sealed partial class EventRuntime
{
    /// <summary>Hazırlıktaki bütün hedefler (seçim sırasıyla).</summary>
    public IReadOnlyList<StartPrepEntry> PreparedStartTargets()
    {
        lock (_startPrepGate) return [.. _startPreps.Values.OrderBy(e => e.PreparedAt)];
    }

    public bool IsStartPrepared(StartPrepTarget target)
    {
        lock (_startPrepGate) return _startPreps.ContainsKey(target);
    }

    /// <summary>
    /// Mesafe kartında grup seçimi için gösterilen yarış grupları: YALNIZCA bu mesafeye özgü gruplar (grup startı motorda genel olduğundan başka
    /// mesafede sporcusu olan grup burada listelenmez — o grubun startı diğer mesafeleri de başlatırdı) ve yalnızca mesafede birden çok grup varsa
    /// (tek grup = mesafenin kendisi; mesafe kutusu yeterli).
    /// </summary>
    public IReadOnlyList<StartPrepTarget> GroupTargetsOf(int raceId)
    {
        var ids = Engine.Athletes.Where(a => a.RaceId == raceId && a.GroupId != RaceGroup.None).Select(a => a.GroupId).ToHashSet();
        if (ids.Count < 2) return [];
        var elsewhere = Engine.Athletes.Where(a => a.RaceId != raceId && ids.Contains(a.GroupId)).Select(a => a.GroupId).ToHashSet();
        return [.. Groups.Where(g => ids.Contains(g.Id) && !elsewhere.Contains(g.Id)).OrderBy(g => g.SortOrder).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new StartPrepTarget(0, g.Id, "Grup: " + g.Name))];
    }

    /// <summary>Hedefin bağlı olduğu mesafeler (grup: resmi startı olmayan sporcularının mesafeleri).</summary>
    private IReadOnlyList<Race> RacesOf(StartPrepTarget t)
    {
        if (!t.IsGroup) return [.. Engine.Races.Where(r => r.Id == t.RaceId)];
        var ids = Engine.Athletes.Where(a => a.GroupId == t.GroupId && Engine.GetOfficialStart(a.Id) is null).Select(a => a.RaceId).ToHashSet();
        return [.. Engine.Races.Where(r => ids.Contains(r.Id))];
    }

    /// <summary>
    /// Başlangıç koşulu: hedefin her mesafesinde start noktasında (parkurda Start yoksa Finish noktasında) en az bir reader YEŞİL (bağlı + saat
    /// doğrulanmış). Değilse nedeni: reader yok / bağlı değil / saat doğrulanmadı. Fiziksel reader durumu değiştirilmez, yalnızca okunur.
    /// </summary>
    public StartReadiness GetStartReadiness(StartPrepTarget target)
    {
        if (ReadOnly) return new(false, "Yarış salt okunur açık.");
        if (ResultsFinal) return new(false, "Sonuçlar kesinleşmiş.");
        if (!IsStartPending(target)) return new(false, "START verilmiş.");
        var races = RacesOf(target);
        if (races.Count == 0) return new(false, "Grubun mesafesi yok.");
        foreach (var race in races)
        {
            var slots = Engine.GetCourseSlots(race.Id);
            var point = slots.FirstOrDefault(s => s.Role == PointKind.Start)?.Point ?? slots.LastOrDefault(s => s.Role == PointKind.Finish)?.Point;
            string where = races.Count > 1 ? race.Name + ": " : "";
            if (point is null) return new(false, where + "Parkurda start / finish noktası yok.");
            var readers = Readers.Where(r => r.Config.PointId == point.Id && (DataClass == DataClass.Sim || !IsFileReader(r.Config)) && !IsRemovedReader(r.Config.Id)).ToList();
            if (readers.Count == 0) return new(false, where + "Start noktasında reader yok.");
            var lights = readers.Select(r => (Reader: r, Light: StartPrepLight(r))).ToList();
            if (lights.Any(l => l.Light.Color == ReaderLightColor.Green)) continue;
            var red = lights.FirstOrDefault(l => l.Light.Color == ReaderLightColor.Red);
            return red.Reader is not null
                ? new(false, where + $"Reader saati doğrulanmadı ({red.Reader.Config.Name}).")
                : new(false, where + $"Reader bağlı değil ({lights[0].Reader.Config.Name}).");
        }
        return new(true, "START VERMEYE HAZIR");
    }

    /// <summary>Seçim kutusu: hedef seçilebilir mi (başlamış / salt okunur / kesinleşmiş değil).</summary>
    public bool CanSelectStart(StartPrepTarget target) => !ReadOnly && !ResultsFinal && IsStartPending(target);

    /// <summary>
    /// Seçim kutusu işaretlendi: hedef hazırlığa alınır (yarış başlamaz, kronometre çalışmaz, hiçbir kayıt değişmez). Cihaz koşulu sağlanmasa da
    /// seçilebilir — panel uyarıyı gösterir, YARIŞ START koşul sağlanana kadar vermez. Başlamış hedef seçilemez.
    /// </summary>
    public void SelectStartTarget(StartPrepTarget target, string userName)
    {
        if (!CanSelectStart(target)) throw new InvalidOperationException(IsStartPending(target) ? "Bu yarış için START seçilemez." : $"{target.Name}: START verilmiş; yeniden seçilemez.");
        string user = userName.Trim().Length > 0 ? userName.Trim() : "Operatör";
        lock (_startPrepGate)
        {
            if (_startPreps.ContainsKey(target)) return;
            _startPreps[target] = new StartPrepEntry(target, 0, Now, user);
        }
        _log.Info($"START için seçildi: {target.Name} — {user} ({GetStartReadiness(target).Text}). Yarış başlamadı.");
    }

    /// <summary>Seçim kaldırıldı: hedefin hazırlığı iptal (hangi yoldan hazırlandıysa). Resmi start yazılmaz.</summary>
    public bool DeselectStartTarget(StartPrepTarget target, string userName)
    {
        lock (_startPrepGate)
        {
            if (!_startPreps.Remove(target)) return false;
        }
        _log.Info($"START seçimi kaldırıldı: {target.Name} — {userName}. Resmi start yazılmadı.");
        return true;
    }

    /// <summary>YARIŞ START düğmesi etkin mi: en az bir hedef hazırlıkta ve hepsi başlangıç koşulunu sağlıyor. Sorunlu hedefler metinle.</summary>
    public (int Count, bool Ready, IReadOnlyList<string> Problems) RaceStartState()
    {
        var prepared = PreparedStartTargets();
        var problems = prepared.Select(e => (e.Target, R: GetStartReadiness(e.Target))).Where(x => !x.R.Ready).Select(x => $"{x.Target.Name}: {x.R.Text}").ToList();
        return (prepared.Count, prepared.Count > 0 && problems.Count == 0, problems);
    }

    /// <summary>
    /// YARIŞ START: saat basıldığı anda Master Clock'tan (<see cref="StartClockNow"/>) alınır. Hazırlıktaki hedeflerden biri bile koşulu sağlamıyorsa
    /// HİÇBİR start yazılmaz (kontrolsüz kısmi start yok), sorunlu hedefler bildirilir. Hepsi aynı zamanı alır. Hazırlık yoksa (ör. çift tıklamanın
    /// ikincisi) hiçbir şey değişmez.
    /// </summary>
    public StartGiven GiveRaceStart(string userName)
    {
        var at = StartClockNow();
        EnsureWritable();
        if (ResultsFinal) throw new InvalidOperationException("Sonuçlar kesinleşmiş; START verilemez.");
        var (count, ready, problems) = RaceStartState();
        if (count == 0) throw new InvalidOperationException("START için seçili mesafe yok; resmi start değişmedi.");
        if (!ready)
        {
            _log.Warn("YARIŞ START reddedildi (kısmi start verilmez): " + string.Join("; ", problems));
            throw new InvalidOperationException("START verilmedi — şu mesafeler başlangıç koşulunu sağlamıyor:\n" + string.Join("\n", problems));
        }
        return StartTargets([.. PreparedStartTargets().Select(e => e.Target)], at, "YARIŞ START düğmesi", userName);
    }

    // ===================================================================== merkezi sunucu

    /// <summary>
    /// Merkezi sunucuya bildirilecek resmi startlar: startı olan her mesafe ve kendi startı olan her grup (grubun sporcularının mesafeleri için).
    /// Merkezde kimliği yoksa ya da simülasyonsa boş.
    /// </summary>
    public IReadOnlyList<CentralOfficialStart> CentralOfficialStarts()
    {
        if (DataClass != DataClass.Real || CentralRaceUid is not { } uid) return [];
        static string T(DateTime t) => t.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture);
        var list = new List<CentralOfficialStart>();
        foreach (var race in Engine.Races.Where(r => r.GunTime is not null)) list.Add(new($"{uid}/d{race.Id}", null, T(race.GunTime!.Value), AttemptOf(race.Id).Attempt));
        foreach (var g in Groups.Where(g => g.GunTime is not null))
        {
            foreach (int raceId in Engine.Athletes.Where(a => a.GroupId == g.Id).Select(a => a.RaceId).Where(id => id > 0).Distinct())
                list.Add(new($"{uid}/d{raceId}", g.Name, T(g.GunTime!.Value), AttemptOf(raceId).Attempt));
        }
        return list;
    }
}
