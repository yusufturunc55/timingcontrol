using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

public sealed partial class EventRuntime
{
    /// <summary>
    /// Revizyon 52: "Start / Finish Aynı Yer" işaretli mesafenin parkurunda ayrı Start noktası olamaz — Start ve Finish aynı fiziksel noktadır
    /// (Finish). Kök neden: Revizyon 50'de işaretten sonra Mesafe Düzenle'deki "Start Ekle" her mesafeye yeni, ayrı bir Start noktası
    /// oluşturabiliyordu; kurulum o noktalar için ayrıca bilgisayar / reader istiyordu. Eski program yarışları (ortak halıları parkurda ayrı Start
    /// ile dönüştürülmüş) bu kuraldan muaftır; davranışları değişmez.
    /// </summary>
    public bool ForbidsSeparateStart(Race race) => race.Layout == StartFinishLayout.Shared && !IsLegacyRace;

    internal const string SharedStartError =
        "Start / Finish aynı yerde: bu mesafeye ayrı Start eklenemez (Start ve Finish ortak noktadır, cihazlar \"Ortak Start / Finish\" alanında seçilir). " +
        "Ayrı Start gerekiyorsa önce \"Start / Finish Aynı Yer\" işaretini kaldırın.";

    /// <summary>Mesafenin sporcularının verilen noktalardaki geçişi (gerçek ya da elle) var mı.</summary>
    private bool RaceHasCrossingsAt(int raceId, IReadOnlyCollection<int> pointIds) =>
        Engine.Athletes.Where(a => a.RaceId == raceId).Any(a => Engine.GetCrossings(a.Id).Any(c => pointIds.Contains(c.PointId)));

    /// <summary>
    /// Revizyon 52: açılışta (ve istenince) ortak halılı mesafelerin parkurunda kalmış ayrı Start noktalarını bu mesafelerin parkurundan çıkarır.
    /// Nokta, reader'ı ve ham okumaları SİLİNMEZ (başka mesafe kullanabilir). O Start'ta bu mesafenin geçişi varsa dokunulmaz (sonuç sessizce
    /// değişmez); kurulum adımı sorunu gösterir. Ham okuma varsa önce güvenlik yedeği. Salt okunur ya da eski program yarışında hiçbir şey yapmaz.
    /// Düzeltilen mesafe adları döner.
    /// </summary>
    public IReadOnlyList<string> NormalizeSharedStarts()
    {
        if (ReadOnly || IsLegacyRace) return [];
        var done = new List<string>();
        bool backedUp = false;
        foreach (var race in Engine.Races.Where(ForbidsSeparateStart).ToList())
        {
            var course = GetCourse(race.Id);
            var starts = course.Points.Where(e => e.Point.Kind == PointKind.Start).Select(e => e.Point.Id).ToList();
            if (starts.Count == 0) continue;
            if (RaceHasCrossingsAt(race.Id, starts))
            {
                _log.Warn($"Revizyon 52: \"{race.Name}\" ortak Start / Finish olarak işaretli ama parkurundaki ayrı Start'ta geçiş kayıtları var; parkur değiştirilmedi. " +
                          "Kurulumda sorun olarak gösterilir (işareti kaldırın ya da Start'ı Mesafe Düzenle'den çıkarın).");
                continue;
            }
            if (!backedUp && RaceFolderPath is { } folder && Db.RawCount > 0)
            {
                SafetyBackup(Path.Combine(folder, RaceFolder.BackupDir));
                backedUp = true;
            }
            var keep = course.Points.Where(e => e.Point.Kind != PointKind.Start).ToList();
            Db.SaveCourse(race.Id, [.. keep.Select((e, i) => new CoursePoint(race.Id, e.Point.Id, i + 1, e.DistanceM))]);
            done.Add($"{race.Name} (çıkarılan: {string.Join(", ", course.Points.Where(e => e.Point.Kind == PointKind.Start).Select(e => e.Point.Name))})");
        }
        if (done.Count > 0)
        {
            PushCourses();
            _log.Info("Revizyon 52: ortak Start / Finish mesafelerinin parkurundaki ayrı Start noktaları parkurdan çıkarıldı (noktalar, reader'lar ve ham okumalar silinmedi): " +
                      string.Join("; ", done) + ".");
            StructureChanged?.Invoke();
        }
        return done;
    }
}
