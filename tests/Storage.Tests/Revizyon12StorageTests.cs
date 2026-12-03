using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Storage.Tests;

/// <summary>
/// Revizyon 12: parkur satırları bellekte tutulur (mesafe kartlarının bağlantı göstergesi 2 sn'de bir okur, veritabanı
/// kilidini beklemesin diye). Parkura yazan her işlemden sonra okunan değer veritabanıyla aynı olmalıdır.
/// </summary>
public class Revizyon12StorageTests
{
    [Fact]
    public void Parkur_bellek_kopyasi_her_degisiklikten_sonra_yenilenir()
    {
        using var dir = new TempDir();
        List<CoursePoint> inMemory;
        using (var db = EventDatabase.Create(dir.File("k.tcc"), "K", DataClass.Real))
        {
        var a = db.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var b = db.SaveRace(new Race(0, "5K", 2, 5000, 1, null, 0));
        var start = db.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        var tp = db.SavePoint(new TimingPoint(0, "TP1", PointKind.Checkpoint, 2, 0));
        var finish = db.SavePoint(new TimingPoint(0, "Finish", PointKind.Finish, 3, 0));

        Assert.Empty(db.GetCoursePoints());
        db.SaveCourse(a.Id, [new(a.Id, start.Id, 1, 0), new(a.Id, tp.Id, 2, 5000), new(a.Id, finish.Id, 3, 10000)]);
        db.SaveCourse(b.Id, [new(b.Id, start.Id, 1, 0), new(b.Id, finish.Id, 2, 5000)]);
        Assert.Equal(5, db.GetCoursePoints().Count);

        // Dönen liste kopyadır: değiştirilmesi sonraki okumaları etkilemez.
        db.GetCoursePoints().Clear();
        Assert.Equal(5, db.GetCoursePoints().Count);

        // Nokta silinince parkurdan da çıkar (reader bağlı değil).
        Assert.True(db.DeletePoint(tp.Id));
        Assert.DoesNotContain(db.GetCoursePoints(), c => c.PointId == tp.Id);

        // Mesafe silinince parkuru da gider.
        Assert.True(db.DeleteRace(b.Id));
        Assert.All(db.GetCoursePoints(), c => Assert.Equal(a.Id, c.RaceId));

        // Sporcuları koruyarak silme de parkuru temizler.
        db.DeleteRaceKeepAthletes(a.Id);
        Assert.Empty(db.GetCoursePoints());

        // Yeniden açılan dosyada aynı sonuç (bellek kopyası veritabanından farklı değil).
        var c2 = db.SaveRace(new Race(0, "21K", 3, 21097, 1, null, 0));
        db.SaveCourse(c2.Id, [new(c2.Id, start.Id, 1, 0), new(c2.Id, finish.Id, 2, 21097)]);
        inMemory = db.GetCoursePoints();
        }
        using var reopened = EventDatabase.Open(dir.File("k.tcc"));
        Assert.Equal(inMemory, reopened.GetCoursePoints());
    }
}
