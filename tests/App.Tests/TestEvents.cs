using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 15-B düzeltmesinden önce yazılmış testlerin kurgusu: yeni yarışta yalnızca Finish kendiliğinden oluşur; bu testler
/// kullanıcının "Start" noktasını eklediği bir yarışla çalışır. Start noktası çalışma katmanının olağan yoluyla (SavePoint) eklenir.
/// </summary>
internal static class TestEvents
{
    public static EventRuntime CreateNew(string path, string name, DataClass dataClass, AppLog log, RuntimeOptions options, SampleData.Set? sample = null)
    {
        var rt = EventRuntime.CreateNew(path, name, dataClass, log, options, sample);
        if (sample is null && !rt.ReadOnly) rt.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        return rt;
    }

    /// <summary>
    /// Kullanıcının Mesafe Düzenle penceresinde "Start Ekle" yapması gibi: parkurunda Start olmayan her mesafenin en üstüne
    /// yarışın Start noktasını ekler (yeni mesafeler yalnızca Finish ile oluşur).
    /// </summary>
    public static void AddStartToCourses(EventRuntime rt)
    {
        var start = rt.Engine.Points.Where(p => p.Kind == PointKind.Start).OrderBy(p => p.SortOrder).ThenBy(p => p.Id).First();
        foreach (var race in rt.Engine.Races.ToList())
        {
            var course = rt.GetCourse(race.Id);
            if (course.IsDefault || course.Points.Any(e => e.Point.Kind == PointKind.Start)) continue;
            rt.SaveCourse(race.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0),
                .. course.Points.Select(e => new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM))]);
        }
    }
}
