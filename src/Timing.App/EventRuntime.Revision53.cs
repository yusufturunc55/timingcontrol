using Timing.Racing;

namespace Timing.App;

/// <summary>
/// Revizyon 53: parkurun mantıksal satırı. <see cref="SharedMat"/> = "Start / Finish Aynı Yer" mesafesinin Start satırı: fiziksel nokta
/// mesafenin Finish noktasıdır (aynı cihazlar), rolü Start, mesafesi 0 m. Ayrı bir nokta kaydı DEĞİLDİR (Revizyon 52: ayrı Start noktası
/// mesafe başına mükerrer cihaz seçimi istiyordu).
/// </summary>
public sealed record CourseRow(TimingPoint Point, PointKind Role, double DistanceM, bool SharedMat);

public sealed partial class EventRuntime
{
    /// <summary>
    /// Revizyon 53: ortak halılı mesafenin Start'ı olarak kullanılan fiziksel nokta (motorun Start yuvası, <see cref="RaceEngine.GetCourseSlots"/>)
    /// — parkurda ayrı Start noktası varsa null (o nokta Start satırı olarak zaten görünür). Kaynak motor olduğundan görünüm ile sonuç hesabı
    /// aynı kuralı kullanır.
    /// </summary>
    public TimingPoint? SharedStartOf(int raceId)
    {
        if (Engine.Races.FirstOrDefault(r => r.Id == raceId) is not { Layout: StartFinishLayout.Shared }) return null;
        var slots = Engine.GetCourseSlots(raceId);
        return slots.Count > 1 && slots[0].Role == PointKind.Start && slots[0].Point.Kind != PointKind.Start ? slots[0].Point : null;
    }

    /// <summary>
    /// Revizyon 53: mesafenin parkur satırları — Mesafe Düzenle ve kurulum sihirbazı bunları gösterir. Ortak halıda en üstte Start (0 m,
    /// Finish ile aynı fiziksel nokta), ardından kayıtlı parkur (ara noktalar, en sonda Finish). Ayrı Start'lı ya da ortak işaretsiz mesafede
    /// kayıtlı parkurun aynısı. Yalnızca okur; hiçbir şey kaydetmez.
    /// </summary>
    public IReadOnlyList<CourseRow> GetCourseRows(int raceId)
    {
        var rows = new List<CourseRow>();
        if (SharedStartOf(raceId) is { } mat) rows.Add(new CourseRow(mat, PointKind.Start, 0, true));
        var course = GetCourse(raceId).Points;
        for (int i = 0; i < course.Count; i++)
        {
            var e = course[i];
            var role = e.Point.Kind == PointKind.Finish && i < course.Count - 1 ? PointKind.Checkpoint : e.Point.Kind;
            rows.Add(new CourseRow(e.Point, role, e.Point.Kind == PointKind.Start ? 0 : e.DistanceM, false));
        }
        return rows;
    }

    /// <summary>
    /// Revizyon 53: açılış denetimi — "Start / Finish Aynı Yer" işaretli her mesafede Start ve Finish satırı bulunmalı. Ortak halının Start'ı
    /// kayıtlı Finish'ten türetildiğinden (ek kayıt yok) önceki sürümlerde işaretlenmiş mesafeler kendiliğinden tamamdır; Finish'i bulunamayan
    /// mesafe günlüğe yazılır ve adı döner. Hiçbir şey yazmaz, sahte geçiş zamanı üretmez.
    /// </summary>
    public IReadOnlyList<string> AuditSharedCourses()
    {
        var problems = new List<string>();
        foreach (var race in Engine.Races.Where(r => r.Layout == StartFinishLayout.Shared))
        {
            var rows = GetCourseRows(race.Id);
            bool ok = rows.Count >= 2 && rows[0].Role == PointKind.Start && rows[^1].Role == PointKind.Finish
                      && rows.Count(r => r.Role == PointKind.Start) == 1;
            if (ok) continue;
            problems.Add(race.Name);
            _log.Warn($"Revizyon 53: ortak Start / Finish parkuru eksik: {race.Name} → {string.Join(", ", rows.Select(r => $"{r.Point.Name} ({r.Role})"))}. Mesafe Düzenle'den Finish noktasını kontrol edin.");
        }
        return problems;
    }
}
