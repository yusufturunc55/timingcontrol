using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 27: mesafe bazlı Geçiş Süreleri — parkuru kaydedilmemiş mesafenin görünümü (kart, Mesafe Düzenle) motorun Geçiş Süreleri
/// düzeniyle aynıdır; başka mesafenin (km'si daha uzun) noktaları görünmez. Kayıtlı parkurlar değişmez.
/// </summary>
public class Revizyon27AppTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Simulasyon_mesafelerinde_parkur_gorunumu_ve_gecis_duzeni_kendi_noktalari()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File("sim27.tcc"), "Sim27", DataClass.Sim, new AppLog(dir.File("s.log")), new RuntimeOptions(), SampleData.Generate(80, seed: 7));
        var expected = new Dictionary<string, string[]>
        {
            ["10K"] = ["Start", "5K", "Finish"],
            ["15.5K"] = ["Start", "5K", "10K", "15K", "Finish"],
            ["Half Marathon"] = ["Start", "5K", "10K", "15K", "20K", "Finish"],
            ["Marathon"] = ["Start", "5K", "10K", "15K", "20K", "25K", "30K", "35K", "40K", "Finish"],
        };
        foreach (var race in rt.Engine.Races.Where(r => expected.ContainsKey(r.Name)))
        {
            var view = rt.GetCourse(race.Id);
            var layout = rt.Engine.GetCourseLayout(race.Id).Select(p => p.Name).ToArray();
            output.WriteLine($"{race.Name}: {string.Join(", ", layout)}");
            Assert.True(view.IsDefault);
            Assert.Equal(expected[race.Name], view.Points.Select(e => e.Point.Name).ToArray());
            Assert.Equal(expected[race.Name], layout);
            foreach (var a in rt.Engine.Athletes.Where(a => a.RaceId == race.Id))
            {
                var r = rt.Engine.GetResult(a.Id)!;
                if (r.CoursePasses is { } passes) Assert.Equal(layout.Length, passes.Length);
            }
        }
    }

    [Fact]
    public async Task Yeni_nokta_eklenince_sabitlenen_parkur_ayni_kalir()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File("sim27b.tcc"), "Sim27b", DataClass.Sim, new AppLog(dir.File("s.log")), new RuntimeOptions(), SampleData.Generate(40, seed: 3));
        var k10 = rt.Engine.Races.Single(r => r.Name == "10K");
        var mar = rt.Engine.Races.Single(r => r.Name == "Marathon");
        var before = rt.Engine.GetCourseLayout(k10.Id).Select(p => p.Id).ToArray();
        // Marathon'a yeni nokta eklenir → diğer mesafelerin varsayılan parkuru o anki haliyle sabitlenir (Revizyon 16).
        var course = rt.GetCourse(mar.Id);
        var items = course.Points.Take(course.Points.Count - 1).Select(e => new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM))
            .Append(new CourseEditItem(0, "HM", PointKind.Checkpoint, 21097)).OrderBy(i => i.DistanceM).ToList();
        rt.SaveCourse(mar.Id, [.. items, new CourseEditItem(course.Points[^1].Point.Id, "Finish", PointKind.Finish, 42195)]);
        Assert.False(rt.GetCourse(k10.Id).IsDefault);
        Assert.Equal(before, rt.Engine.GetCourseLayout(k10.Id).Select(p => p.Id).ToArray());
        Assert.Equal(["Start", "5K", "Finish"], rt.Engine.GetCourseLayout(k10.Id).Select(p => p.Name).ToArray());
        Assert.DoesNotContain("HM", rt.Engine.GetCourseLayout(k10.Id).Select(p => p.Name));
    }

    /// <summary>
    /// Gerçek yarış veritabanının KOPYASINDA mesafe parkurları (YBT_R27_REAL = YBT.db kopyasının yolu; yoksa denetimsiz geçer).
    /// Her sporcunun Geçiş Süreleri dizisi kendi mesafesinin parkur uzunluğunda olmalı. Ad / göğüs no yazılmaz.
    /// </summary>
    [Fact]
    public async Task Gercek_yaris_kopyasinda_gecis_dizileri_kendi_parkur_uzunlugunda()
    {
        string? src = Environment.GetEnvironmentVariable("YBT_R27_REAL");
        if (string.IsNullOrWhiteSpace(src) || !File.Exists(src)) return;
        using var dir = new TempDir();
        string db = dir.File(RaceFolder.DbFileName);
        File.Copy(src, db);
        // Revizyon 49: kapatılmamış (WAL kipindeki) yarışta veri henüz YBT.db-wal dosyasındadır; yalnızca YBT.db kopyalanırsa boş veritabanı açılır.
        if (File.Exists(src + "-wal")) File.Copy(src + "-wal", db + "-wal");
        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("r.log")), new RuntimeOptions { FolderServices = false });
        foreach (var race in rt.Engine.Races)
        {
            var layout = rt.Engine.GetCourseLayout(race.Id);
            var athletes = rt.Engine.Athletes.Where(a => a.RaceId == race.Id).ToList();
            int wrong = athletes.Count(a => (rt.Engine.GetResult(a.Id)?.CoursePasses is { } p && p.Length != layout.Count)
                                           || (rt.Engine.GetResult(a.Id)?.CourseSplits is { } s && s.Length != layout.Count)); // Revizyon 32: resmi ara süreler de
            output.WriteLine($"{race.Name} ({race.DistanceM} m, parkur kayıtlı: {!rt.GetCourse(race.Id).IsDefault}): {string.Join(", ", layout.Select(p => p.Name))} · {athletes.Count} sporcu, uyumsuz {wrong}");
            // Revizyon 32: nokta başına geçişi olan sporcu sayısı (yalnızca sayı; ad / göğüs no yazılmaz).
            var results = athletes.Select(a => rt.Engine.GetResult(a.Id)?.CoursePasses).OfType<TimeSpan?[]>().ToList();
            output.WriteLine("  geçiş sayıları: " + string.Join(", ", layout.Select((p, i) => $"{p.Name} {results.Count(v => i < v.Length && v[i] is not null)}")));
            Assert.Equal(0, wrong);
        }
    }
}
