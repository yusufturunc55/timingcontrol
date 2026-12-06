using Timing.App;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 52: GERÇEK yarış veritabanlarının KOPYASINDA (kaynak <c>YBT_R35_REAL</c>; <c>derle.ps1</c> C:\YBT altındaki YBT.db içeren klasörleri
/// yazar) açılış düzeltmesi: ortak Start / Finish işaretli mesafede geçişsiz ayrı Start kalmaz; ham okumalar, elle zamanlar, noktalar ve reader
/// kayıtları değişmez; Start ve Finish yuvaları korunur. Değişken yoksa test HİÇBİR ŞEY DENETLEMEDEN geçer ve bunu yazar. Özgün klasöre yazılmaz.
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon52GercekYarisTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Folders() => Revizyon35GercekYarisTests.Folders();

    [Theory]
    [MemberData(nameof(Folders))]
    public async Task Gercek_yaris_kopyasinda_ortak_start_finish_duzeltmesi_veriyi_silmez(string real)
    {
        if (real.Length == 0)
        {
            output.WriteLine("YBT_R35_REAL tanımlı değil ya da YBT.db yok: gerçek yarış kopyası DENETLENMEDİ.");
            return;
        }
        using var dir = new TempDir();
        string copy = dir.File("Kopya");
        Directory.CreateDirectory(copy);
        foreach (string f in Directory.EnumerateFiles(real, "YBT.db*").Where(f => !f.EndsWith(RaceLock.Extension, StringComparison.OrdinalIgnoreCase))) File.Copy(f, Path.Combine(copy, Path.GetFileName(f)));
        string db = Path.Combine(copy, RaceFolder.DbFileName);

        // Açılış düzeltmesinden ÖNCE: doğrudan veritabanından (Open düzeltmeyi uygular).
        long raw;
        int points, readers;
        using (var before = EventDatabase.Open(db))
        {
            raw = before.RawCount;
            points = before.GetPoints().Count;
            readers = before.GetReaders().Count;
        }
        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("kopya.log")), new RuntimeOptions { FolderServices = false });
        output.WriteLine($"=== {Path.GetFileName(real)}: {rt.Engine.Races.Count} mesafe, {raw} ham kayıt, eski program: {rt.IsLegacyRace} ===");
        Assert.Equal(raw, rt.Db.RawCount);
        Assert.Equal(points, rt.Db.GetPoints().Count);
        Assert.Equal(readers, rt.Db.GetReaders().Count);
        Assert.Empty(rt.AuditSharedCourses()); // Revizyon 53
        foreach (var race in rt.Engine.Races)
        {
            var course = rt.GetCourse(race.Id).Points;
            output.WriteLine($"{race.Name}: düzen {race.Layout}, parkur {string.Join(" → ", course.Select(e => e.Point.Name))}");
            var slots = rt.Engine.GetCourseSlots(race.Id);
            if (race.Layout == StartFinishLayout.Shared)
            {
                Assert.Equal(PointKind.Start, slots[0].Role);
                // Revizyon 53: parkur satırlarında tek Start (ilk) ve Finish (son); Mesafe Düzenle bunları gösterir.
                var rows = rt.GetCourseRows(race.Id);
                Assert.Equal(PointKind.Start, rows[0].Role);
                Assert.Equal(PointKind.Finish, rows[^1].Role);
                Assert.Single(rows, r => r.Role == PointKind.Start);
            }
            if (!rt.ForbidsSeparateStart(race) || course.All(e => e.Point.Kind != PointKind.Start)) continue;
            // Kalan ayrı Start yalnızca geçişi olduğu için korunmuş olabilir; kurulumda sorun olarak görünür.
            Assert.Contains("ayrı Start eklenemez", rt.DistanceSetupProblem(race.Id));
        }
    }
}
