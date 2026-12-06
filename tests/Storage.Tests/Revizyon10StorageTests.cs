using Microsoft.Data.Sqlite;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Storage.Tests;

/// <summary>Revizyon 10: mesafe parkuru (course_points) kaydı, şema 7 → 8 yükseltmesi ve silmelerde temizlik.</summary>
public class Revizyon10StorageTests
{
    [Fact]
    public void Parkur_kaydedilir_okunur_ve_yeniden_kaydedilince_degistirilir()
    {
        using var dir = new TempDir();
        using var db = EventDatabase.Create(dir.File("c.tcc"), "C", DataClass.Real);
        var race = db.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var start = db.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        var tp = db.SavePoint(new TimingPoint(0, "5K", PointKind.Checkpoint, 2, 5000));
        var finish = db.SavePoint(new TimingPoint(0, "Finish", PointKind.Finish, 3, 0));

        db.SaveCourse(race.Id, [new(race.Id, start.Id, 1, 0), new(race.Id, tp.Id, 2, 5000), new(race.Id, finish.Id, 3, 10000)]);
        Assert.Equal([(start.Id, 1, 0), (tp.Id, 2, 5000), (finish.Id, 3, 10000)],
            db.GetCoursePoints().Where(c => c.RaceId == race.Id).Select(c => (c.PointId, c.SortOrder, c.DistanceM)));

        db.SaveCourse(race.Id, [new(race.Id, start.Id, 1, 0), new(race.Id, finish.Id, 2, 10000)]);
        Assert.Equal([start.Id, finish.Id], db.GetCoursePoints().Select(c => c.PointId));
        Assert.Equal(3, db.GetPoints().Count); // parkurdan çıkan nokta silinmez
    }

    [Fact]
    public void Sema_7_dosyasi_8_e_yukseltilir_veriler_korunur()
    {
        using var dir = new TempDir();
        string path = dir.File("s7.tcc");
        using (var db = EventDatabase.Create(path, "S7", DataClass.Real))
        {
            db.SaveRace(new Race(0, "Marathon", 1, 42195, 1, null, 0));
            var point = db.SavePoint(new TimingPoint(0, "Finish", PointKind.Finish, 1, 0));
            db.SaveReader(new ReaderConfig(0, "R", "172.29.7.7", 10000, point.Id, true));
            var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, "058000000001", 0, 1, new DateTime(2026, 12, 6, 9, 40, 0)));
            db.AppendReads([new RawRead(1, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, 1)]);
        }
        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = "DROP TABLE course_points; UPDATE meta SET value='7' WHERE key='schema_version';";
            cmd.ExecuteNonQuery();
        }
        using var upgraded = EventDatabase.Open(path);
        Assert.Equal(EventDatabase.SchemaVersion.ToString(), upgraded.GetSetting("schema_version"));
        Assert.Empty(upgraded.GetCoursePoints()); // eski dosyada parkur yok → varsayılan (tüm noktalar) gösterilir
        Assert.Equal(1, upgraded.RawCount);
        Assert.Single(upgraded.GetReaders());
        Assert.Equal("ok", upgraded.QuickCheck());
    }

    [Fact]
    public void Nokta_ya_da_mesafe_silinince_parkur_satirlari_temizlenir()
    {
        using var dir = new TempDir();
        using var db = EventDatabase.Create(dir.File("d.tcc"), "D", DataClass.Real);
        var a = db.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var b = db.SaveRace(new Race(0, "21K", 2, 21097, 1, null, 0));
        var c = db.SaveRace(new Race(0, "5K", 3, 5000, 1, null, 0));
        var tp = db.SavePoint(new TimingPoint(0, "TP", PointKind.Checkpoint, 1, 0));
        var fin = db.SavePoint(new TimingPoint(0, "Finish", PointKind.Finish, 2, 0));
        foreach (var r in new[] { a, b, c }) db.SaveCourse(r.Id, [new(r.Id, tp.Id, 1, 0), new(r.Id, fin.Id, 2, 0)]);

        Assert.True(db.DeletePoint(tp.Id));
        Assert.DoesNotContain(db.GetCoursePoints(), x => x.PointId == tp.Id);
        Assert.Equal(3, db.GetCoursePoints().Count);

        db.SaveAthletes([new Athlete(0, "1", "058000000001", "A", "B", b.Id, "TUR", "", "E", "", null)]);
        db.DeleteRaceKeepAthletes(b.Id);
        Assert.True(db.DeleteRace(c.Id));
        Assert.Equal([a.Id], db.GetCoursePoints().Select(x => x.RaceId).Distinct());
        Assert.Single(db.GetAthletes()); // sporcu silinmez
    }
}