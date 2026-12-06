using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>
/// Revizyon 32: eski program yarışında mesafe parkurunun özgün EventData tanımıyla karşılaştırılması.
/// </summary>
/// <param name="Race">YBT mesafe adı.</param>
/// <param name="IsDefault">Parkur hiç kaydedilmemiş: YBT'nin varsayılan kuralıyla (organizasyonun noktalarından) kuruluyor.</param>
/// <param name="Original">Özgün EventData'daki nokta adları (parkur sırasıyla).</param>
/// <param name="Current">YBT'deki nokta adları (parkur sırasıyla).</param>
/// <param name="Extra">YBT parkurunda olup özgün tanımda olmayan noktalar.</param>
/// <param name="Missing">Özgün tanımda olup YBT parkurunda olmayan noktalar.</param>
/// <param name="Repair">Güvenli düzeltme (yalnızca parkur hiç kaydedilmemişse ve tüm noktalar mevcut noktalarla eşleşiyorsa): özgün tanımdaki parkur.</param>
public sealed record LegacyCourseFinding(string Race, bool IsDefault, IReadOnlyList<string> Original, IReadOnlyList<string> Current,
    IReadOnlyList<string> Extra, IReadOnlyList<string> Missing, IReadOnlyList<CourseEditItem>? Repair, string? Problem);

public sealed partial class EventRuntime
{
    /// <summary>Özgün eski program EventData.txt: Import\Eski program kopyası ya da kökteki özgün dosya. YBT'nin kendi yazdığı dosya kullanılmaz.</summary>
    public string? LegacyEventDataPath()
    {
        if (!IsLegacyRace || RaceFolderPath is not { } folder) return null;
        string copy = Path.Combine(folder, RaceFolder.ImportDir, "Eski program", RaceFolder.EventDataFile);
        if (File.Exists(copy)) return copy;
        string root = Path.Combine(folder, RaceFolder.EventDataFile);
        return LegacyOriginalFiles().Contains(RaceFolder.EventDataFile) && File.Exists(root) ? root : null;
    }

    /// <summary>
    /// Revizyon 32: eski program yarışında her mesafenin parkurunu kendi özgün EventData CheckPoints tanımıyla karşılaştırır (YALNIZCA OKUR).
    /// Mesafeler birbirinden bağımsızdır; bir mesafenin noktası diğerine eklenmez. Yalnızca farklı olan mesafeler döner.
    /// <list type="bullet">
    /// <item>Parkur hiç kaydedilmemişse (varsayılan kural organizasyonun noktalarını kullanır) özgün tanıma göre kaydetmek güvenli düzeltmedir:
    /// kullanıcı düzenlemesi yoktur. Özgün noktalardan biri yarışta yoksa düzeltme önerilmez (nokta uydurulmaz).</item>
    /// <item>Kayıtlı parkur özgün tanımdan farklıysa kullanıcı düzenlemesi sayılır ve korunur (yalnızca bildirilir).</item>
    /// </list>
    /// </summary>
    public IReadOnlyList<LegacyCourseFinding> AuditLegacyCourses()
    {
        if (LegacyEventDataPath() is not { } path) return [];
        var notes = new List<string>();
        List<LegacyDistance> distances;
        try
        {
            distances = LegacyFormats.ParseEventData(LegacyRaceFolder.ReadLines(path), notes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _log.Error("Revizyon 32: özgün EventData okunamadı, parkur karşılaştırması yapılmadı: " + path, ex);
            return [];
        }
        var points = Engine.Points;
        var list = new List<LegacyCourseFinding>();
        foreach (var d in distances.Where(d => !IsUnusedGroup(d.Name)))
        {
            var race = Engine.Races.FirstOrDefault(r => string.Equals(r.Name.Trim(), d.Name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (race is null || d.Checkpoints.Count == 0) continue;
            var course = GetCourse(race.Id);
            var original = d.Checkpoints.Select(c => c.Name.Trim()).ToList();
            var current = course.Points.Select(e => e.Point.Name.Trim()).ToList();
            bool sameFinish = course.Points.Count > 0 && course.Points[^1].Point.Kind == PointKind.Finish;
            // Son nokta Finish'tir; adı farklı olsa da (ana Finish yeniden adlandırılmış olabilir) Finish ile karşılaştırılır.
            var origCore = original.Take(original.Count - 1).ToList();
            var curCore = sameFinish ? current.Take(current.Count - 1).ToList() : current;
            if (origCore.SequenceEqual(curCore, StringComparer.OrdinalIgnoreCase) && sameFinish) continue;
            var extra = curCore.Where(n => !origCore.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
            var missing = origCore.Where(n => !curCore.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();

            IReadOnlyList<CourseEditItem>? repair = null;
            string? problem = null;
            if (course.IsDefault)
            {
                var items = new List<CourseEditItem>();
                for (int i = 0; i < d.Checkpoints.Count && problem is null; i++)
                {
                    var cp = d.Checkpoints[i];
                    bool last = i == d.Checkpoints.Count - 1;
                    var kind = last ? PointKind.Finish : i == 0 && d.StartMats ? PointKind.Start : PointKind.Checkpoint;
                    var match = points.Where(p => p.Kind == kind && string.Equals(p.Name.Trim(), cp.Name.Trim(), StringComparison.OrdinalIgnoreCase)).OrderBy(p => p.Id).FirstOrDefault();
                    if (match is null && last) match = FinishOf(race.Id) ?? MainFinish;
                    if (match is null)
                    {
                        problem = $"\"{cp.Name}\" ({KindLabel(kind)}) yarışta tanımlı değil; nokta uydurulmaz, parkur elle düzenlenmeli.";
                        break;
                    }
                    items.Add(new CourseEditItem(match.Id, match.Name, kind, kind == PointKind.Start ? 0 : cp.Meters ?? 0));
                }
                if (problem is null && ValidateCourse(race.Id, items) is { } invalid) problem = invalid;
                if (problem is null) repair = items;
            }
            list.Add(new LegacyCourseFinding(race.Name, course.IsDefault, original, current, extra, missing, repair, problem));
        }
        return list;
    }

    /// <summary>
    /// Revizyon 32 güvenli düzeltmesi (yeniden işleme içinde, önce yedek alınmış olarak): parkuru hiç kaydedilmemiş eski yarış mesafelerini
    /// özgün EventData tanımına göre kaydeder. Kayıtlı (kullanıcının düzenlediği) parkurlara dokunulmaz; ham okuma değişmez.
    /// </summary>
    private List<string> RepairLegacyCourses()
    {
        var applied = new List<string>();
        foreach (var f in AuditLegacyCourses().Where(f => f.Repair is not null))
        {
            var race = Engine.Races.First(r => r.Name == f.Race);
            SaveCourse(race.Id, f.Repair!);
            applied.Add($"{f.Race}: parkur özgün EventData tanımına göre kaydedildi ({string.Join(", ", f.Original)})" +
                        (f.Extra.Count > 0 ? $"; organizasyonun diğer noktalarından gelen {string.Join(", ", f.Extra)} bu mesafeden çıkarıldı (nokta ve ham okumaları silinmedi)" : "") + ".");
        }
        return applied;
    }
}
