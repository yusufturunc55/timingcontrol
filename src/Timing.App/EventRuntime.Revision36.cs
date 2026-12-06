using System.Globalization;
using Timing.Racing;

namespace Timing.App;

/// <summary>
/// Revizyon 36: Start Geçiş Penceresi değişikliğinin sonucu (yalnızca bilgi). Sayılar değişiklikten hemen önceki ve sonraki
/// motor sonuçlarının karşılaştırmasıdır: <see cref="Gained"/> = start matı geçişi (Mat Time başlangıcı) yeni bulunan,
/// <see cref="Lost"/> = artık geçerli startı olmayan, <see cref="Moved"/> = start zamanı değişen sporcu. Ham okumalar değişmez.
/// </summary>
public sealed record StartWindowChange(TimeSpan Before, TimeSpan After, int Athletes, int Gained, int Lost, int Moved)
{
    public int Changed => Gained + Lost + Moved;
}

public sealed partial class EventRuntime
{
    /// <summary>Revizyon 36: yarışın genel Start Geçiş Penceresi (saniye) — YBT.db meta.</summary>
    public const string StartWindowKey = "start_window_seconds";

    /// <summary>Yarışın genel Start Geçiş Penceresi (saniye). Mesafeye özel değeri olmayan mesafeler bunu kullanır.</summary>
    public int StartWindowSeconds => (int)Engine.StartWindow.TotalSeconds;

    /// <summary>Son Start Geçiş Penceresi değişikliğinin etkisi (bu oturumda; yalnızca bilgi). Değişiklik olmadıysa null.</summary>
    public StartWindowChange? LastStartWindowChange { get; private set; }

    /// <summary>Saniye → "dd:ss" (dakika:saniye; 60 dakikadan uzun süreler de dakika olarak yazılır, ör. 90:00).</summary>
    public static string StartWindowText(int seconds) =>
        string.Create(CultureInfo.InvariantCulture, $"{seconds / 60:00}:{seconds % 60:00}");

    /// <summary>"dd:ss" ya da yalnızca dakika ("15") → saniye. Saniye 0–59; toplam 1 sn ile 6 saat arası.</summary>
    public static bool TryParseStartWindow(string text, out int seconds)
    {
        seconds = 0;
        string t = text.Trim();
        if (t.Length == 0) return false;
        string[] parts = t.Split(':');
        if (parts.Length > 2) return false;
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int minutes)) return false;
        int secs = 0;
        if (parts.Length == 2 && (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out secs) || secs > 59 || parts[1].Length != 2)) return false;
        long total = minutes * 60L + secs;
        if (total < 1 || total > (long)RaceEngine.MaxStartWindow.TotalSeconds) return false;
        seconds = (int)total;
        return true;
    }

    /// <summary>
    /// Açılışta yarışın genel penceresini YBT.db'den yükler. Revizyon 36'dan önce oluşturulmuş yarışta değer yoktur: önceki sürümlerin
    /// sabit kuralı (<see cref="RaceEngine.LegacyStartWindow"/>) yazılır, böylece mevcut sonuçlar kendiliğinden değişmez.
    /// </summary>
    private void LoadStartWindow()
    {
        if (int.TryParse(Db.GetSetting(StartWindowKey), NumberStyles.None, CultureInfo.InvariantCulture, out int stored)
            && stored > 0 && stored <= RaceEngine.MaxStartWindow.TotalSeconds)
        {
            Engine.StartWindow = TimeSpan.FromSeconds(stored);
            return;
        }
        int legacy = (int)RaceEngine.LegacyStartWindow.TotalSeconds;
        Engine.StartWindow = RaceEngine.LegacyStartWindow;
        if (ReadOnly) return;
        Db.SetSetting(StartWindowKey, legacy.ToString(CultureInfo.InvariantCulture));
        _log.Info($"Start Geçiş Penceresi ayarı olmayan (önceki sürüm) yarış: önceki kuralla aynı {StartWindowText(legacy)} olarak kaydedildi (yarış: {Name}). " +
                  "Sonuçlar değişmez; Ayarlar → Genel ya da Mesafe Düzenle'den değiştirilebilir.");
    }

    /// <summary>
    /// Yarışın genel Start Geçiş Penceresini değiştirir. Reader bağlıyken de yapılabilir (yarış sürerken pencere uzatılabilir): yalnızca
    /// sonuç hesabı ham geçişlerden yeniden yapılır; ham okumalar, elle girilen ve düzeltilen geçişler değişmez. Kesinleşmiş sonuçta
    /// <paramref name="approveFinal"/> (kullanıcı onayı) olmadan yapılmaz.
    /// </summary>
    public StartWindowChange SetStartWindow(int seconds, bool approveFinal = false)
    {
        EnsureWritable();
        if (seconds < 1 || seconds > RaceEngine.MaxStartWindow.TotalSeconds)
        {
            throw new ArgumentException("Start Geçiş Penceresi 00:01 ile 360:00 (dakika:saniye) arasında olmalı.");
        }
        var before = Engine.StartWindow;
        var after = TimeSpan.FromSeconds(seconds);
        var affected = Engine.Races.Where(r => r.StartWindowSeconds <= 0).Select(r => r.Id).ToHashSet();
        if (before == after) return new StartWindowChange(before, after, 0, 0, 0, 0);
        GuardFinal(approveFinal);
        var change = MeasureStarts(affected, before, after, () =>
        {
            Db.SetSetting(StartWindowKey, seconds.ToString(CultureInfo.InvariantCulture));
            Engine.StartWindow = after;
        });
        LastStartWindowChange = change;
        _log.Warn($"AYAR DEĞİŞTİ: Start Geçiş Penceresi (yarış geneli) {StartWindowText((int)before.TotalSeconds)} → {StartWindowText(seconds)} (yarış: {Name})" +
                  (ResultsFinal ? " — kesinleşmiş sonuçta kullanıcı onayıyla" : "") + ". " + Describe(change));
        StructureChanged?.Invoke();
        return change;
    }

    /// <summary>Kesinleşmiş sonuçta start penceresi değişikliği kullanıcı onayı ister.</summary>
    private void GuardFinal(bool approveFinal)
    {
        if (ResultsFinal && !approveFinal)
        {
            throw new InvalidOperationException("Sonuçlar kesinleştirilmiş: Start Geçiş Penceresi değişikliği Mat Time ve geçiş sürelerini değiştirebilir. Değişiklik için onay gerekir.");
        }
    }

    /// <summary>Değişiklikten önce ve sonra mesafelerdeki sporcuların start matı geçişini karşılaştırır (motor sonuçları; ham okuma değişmez).</summary>
    private StartWindowChange MeasureStarts(HashSet<int> raceIds, TimeSpan before, TimeSpan after, Action change)
    {
        var ids = Engine.Athletes.Where(a => raceIds.Contains(a.RaceId)).Select(a => a.Id).ToList();
        var old = ids.ToDictionary(id => id, Engine.GetChipStart);
        change();
        RecalculateNow();
        int gained = 0, lost = 0, moved = 0;
        foreach (int id in ids)
        {
            var now = Engine.GetChipStart(id);
            var was = old[id];
            if (was is null && now is not null) gained++;
            else if (was is not null && now is null) lost++;
            else if (was != now) moved++;
        }
        return new StartWindowChange(before, after, ids.Count, gained, lost, moved);
    }

    private static string Describe(StartWindowChange c) =>
        c.Changed == 0
            ? $"Start geçişi değişen sporcu yok ({c.Athletes} sporcu yeniden değerlendirildi)."
            : $"{c.Athletes} sporcu yeniden değerlendirildi: start geçişi yeni bulunan {c.Gained}, geçerli startı kalmayan {c.Lost}, start zamanı değişen {c.Moved}. Ham okumalar değişmedi.";

    /// <summary>
    /// Mesafeyi kaydeder; Start Geçiş Penceresi değişiyorsa kesinleşmiş sonuçta <paramref name="approveFinal"/> ister ve etkisini günlüğe yazar.
    /// </summary>
    public Race SaveRace(Race race, bool approveFinal)
    {
        var old = race.Id == 0 ? null : Engine.Races.FirstOrDefault(r => r.Id == race.Id);
        if (race.StartWindowSeconds < 0 || race.StartWindowSeconds > RaceEngine.MaxStartWindow.TotalSeconds)
        {
            throw new ArgumentException("Start Geçiş Penceresi 00:01 ile 360:00 (dakika:saniye) arasında olmalı.");
        }
        if (old is null || old.StartWindowSeconds == race.StartWindowSeconds) return SaveRaceCore(race, requireMinLapForShared: true);
        GuardFinal(approveFinal);
        var before = Engine.StartWindowOf(old.Id);
        Race saved = null!;
        var change = MeasureStarts([old.Id], before, race.StartWindowSeconds > 0 ? TimeSpan.FromSeconds(race.StartWindowSeconds) : Engine.StartWindow,
            () => saved = SaveRaceCore(race, requireMinLapForShared: true));
        LastStartWindowChange = change;
        _log.Warn($"AYAR DEĞİŞTİ: \"{saved.Name}\" Start Geçiş Penceresi {StartWindowLabel(old)} → {StartWindowLabel(saved)}" +
                  (ResultsFinal ? " — kesinleşmiş sonuçta kullanıcı onayıyla" : "") + ". " + Describe(change));
        return saved;
    }

    /// <summary>Mesafenin pencere ayarının metni: "15:00 (genel)" ya da "30:00 (mesafeye özel)".</summary>
    public string StartWindowLabel(Race race) =>
        race.StartWindowSeconds > 0
            ? StartWindowText(race.StartWindowSeconds) + " (mesafeye özel)"
            : StartWindowText(StartWindowSeconds) + " (genel)";
}
