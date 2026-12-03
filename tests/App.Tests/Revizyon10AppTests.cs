using System.Text;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 10: mesafe bazlı parkur (Start / TP / Finish). Parkur fiziksel noktalara başvurur; sıra ve km mesafeye özeldir.
/// Parkurdan çıkarılan nokta yarıştan silinmez; reader atamaları ve ham okumalar değişmez; parkur tanımı sonuç hesabını değiştirmez.
/// </summary>
public class Revizyon10AppTests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);
    private long _seq;

    private sealed class Setup : IAsyncDisposable
    {
        public required TempDir Dir;
        public required EventRuntime Rt;
        public required int StartReader;
        public required int FinishReader;
        public required TimingPoint Start;
        public required TimingPoint Finish;

        public async ValueTask DisposeAsync()
        {
            await Rt.DisposeAsync();
            Dir.Dispose();
        }
    }

    private static Setup Create()
    {
        var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        var rt = EventRuntime.CreateNew(dir.File("r10.tcc"), "Revizyon 10", DataClass.Real, log, new RuntimeOptions());
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        var finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish);
        var s = rt.SaveReader(new ReaderConfig(0, "Start", "127.0.0.1", 10000, start.Id, true));
        var f = rt.SaveReader(new ReaderConfig(0, "Finish", "127.0.0.1", 10001, finish.Id, true));
        return new Setup { Dir = dir, Rt = rt, StartReader = s.Config.Id, FinishReader = f.Config.Id, Start = start, Finish = finish };
    }

    private static string Chip(int n) => "0580" + n.ToString("D8");

    private static void Prepare(Setup s)
    {
        string path = s.Dir.File("tl.csv");
        File.WriteAllText(path, "Chip;Bib\n" + string.Concat(Enumerable.Range(1, 4).Select(b => $"{Chip(b)};{b}\n")), new UTF8Encoding(false));
        var (file, _) = s.Rt.AttachTagList(path);
        s.Rt.ApproveTagList(file.Id, new TagListMapping(true, 0, 1, null));
        var data = TabularReader.Read(Encoding.UTF8.GetBytes("Bib;Ad;Soyad;Mesafe\n1;A;A;10K\n2;B;B;10K\n3;C;C;21K\n"));
        var rows = AthleteSheet.Parse(data, true, AthleteSheet.SuggestColumns(data.Rows[0].Cells)).Rows.ToList();
        s.Rt.ApplyAthleteMatch(s.Rt.PlanAthleteMatch(rows));
    }

    private void Read(Setup s, int readerId, string chip, double secondsAfterGun)
    {
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, Gun.AddSeconds(secondsAfterGun)));
        s.Rt.Db.AppendReads([new RawRead(readerId, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, ++_seq)]);
    }

    private static Race RaceNamed(Setup s, string name) => s.Rt.Engine.Races.Single(r => r.Name == name);

    [Fact]
    public async Task Duzenlenmemis_mesafe_varsayilan_parkuru_tum_noktalarla_gosterir()
    {
        await using var s = Create();
        Prepare(s);
        var course = s.Rt.GetCourse(RaceNamed(s, "10K").Id);
        Assert.True(course.IsDefault);
        Assert.Equal(s.Rt.Engine.Points.Select(p => p.Id), course.Points.Select(e => e.Point.Id));
        var tenK = RaceNamed(s, "10K");
        s.Rt.SaveRace(tenK with { DistanceM = 10000 });
        Assert.Equal(10000, s.Rt.GetCourse(tenK.Id).Points.Single(e => e.Point.Kind == PointKind.Finish).DistanceM); // Finish = mesafe uzunluğu
    }

    [Fact]
    public async Task Yeni_TP_olusturulur_ayni_adli_nokta_diger_mesafede_ortak_kullanilir()
    {
        await using var s = Create();
        Prepare(s);
        var tenK = RaceNamed(s, "10K");
        var half = RaceNamed(s, "21K");
        var course = s.Rt.SaveCourse(tenK.Id, [
            new(s.Start.Id, "Start", PointKind.Start, 0),
            new(0, "5K", PointKind.Checkpoint, 5000),
            new(s.Finish.Id, "Finish", PointKind.Finish, 10000),
        ]);
        Assert.False(course.IsDefault);
        Assert.Equal(["Start", "5K", "Finish"], course.Points.Select(e => e.Point.Name));
        Assert.Equal([0, 5000, 10000], course.Points.Select(e => e.DistanceM));
        var tp = s.Rt.Engine.Points.Single(p => p.Name == "5K");
        Assert.Equal(PointKind.Checkpoint, tp.Kind);
        // Genel nokta sırası: TP Finish'in önünde (ara süre sütunları sıralı).
        Assert.Equal(["Start", "5K", "Finish"], s.Rt.Engine.Points.OrderBy(p => p.SortOrder).Select(p => p.Name));

        var halfCourse = s.Rt.SaveCourse(half.Id, [
            new(s.Start.Id, "Start", PointKind.Start, 0),
            new(0, "5k", PointKind.Checkpoint, 5000), // aynı ad (büyük/küçük harf farklı) → ortak nokta
            new(0, "15K", PointKind.Checkpoint, 15000),
            new(s.Finish.Id, "Finish", PointKind.Finish, 21097),
        ]);
        Assert.Equal(tp.Id, halfCourse.Points[1].Point.Id);
        Assert.Equal(4, s.Rt.Engine.Points.Count);
        Assert.Equal(["21K"], s.Rt.RacesUsingPoint(tp.Id, tenK.Id));
        Assert.Empty(s.Rt.RacesUsingPoint(s.Rt.Engine.Points.Single(p => p.Name == "15K").Id, half.Id));
    }

    [Fact]
    public async Task Nokta_adi_ve_turu_degistirilir_parkurdan_cikan_nokta_reader_ve_ham_okumalar_korunur()
    {
        await using var s = Create();
        Prepare(s);
        var tenK = RaceNamed(s, "10K");
        Read(s, s.StartReader, Chip(1), 5);
        long raw = s.Rt.Db.RawCount;
        int readers = s.Rt.Readers.Count;

        s.Rt.SaveCourse(tenK.Id, [new(s.Start.Id, "Start", PointKind.Start, 0), new(0, "TP1", PointKind.Checkpoint, 3000), new(s.Finish.Id, "Finish", PointKind.Finish, 10000)]);
        int tpId = s.Rt.Engine.Points.Single(p => p.Name == "TP1").Id;
        var course = s.Rt.SaveCourse(tenK.Id, [new(tpId, "Köprü", PointKind.Checkpoint, 3000), new(s.Finish.Id, "Bitiş", PointKind.Finish, 10000)]);

        Assert.Equal(["Köprü", "Bitiş"], course.Points.Select(e => e.Point.Name));
        Assert.Equal("Bitiş", s.Rt.Engine.Points.Single(p => p.Id == s.Finish.Id).Name); // ad fiziksel noktaya yazıldı
        Assert.Contains(s.Rt.Engine.Points, p => p.Id == s.Start.Id); // parkurdan çıkan Start yarıştan silinmedi
        Assert.Equal(readers, s.Rt.Readers.Count);
        Assert.Equal(s.Start.Id, s.Rt.Readers.Single(r => r.Config.Id == s.StartReader).Config.PointId);
        Assert.Equal(raw, s.Rt.Db.RawCount);

        // Tür değişikliği de fiziksel noktaya yazılır.
        s.Rt.SaveCourse(tenK.Id, [new(tpId, "Köprü", PointKind.Start, 0), new(s.Finish.Id, "Bitiş", PointKind.Finish, 10000)]);
        Assert.Equal(PointKind.Start, s.Rt.Engine.Points.Single(p => p.Id == tpId).Kind);
    }

    [Fact]
    public async Task Hatali_parkur_kaydedilmez_ve_aciklama_doner()
    {
        await using var s = Create();
        Prepare(s);
        int id = RaceNamed(s, "10K").Id;
        Assert.NotNull(s.Rt.ValidateCourse(id, []));
        Assert.NotNull(s.Rt.ValidateCourse(id, [new(0, " ", PointKind.Checkpoint, 0)]));
        Assert.NotNull(s.Rt.ValidateCourse(id, [new(0, "A", PointKind.Checkpoint, 0), new(0, "a", PointKind.Checkpoint, 0)]));
        Assert.NotNull(s.Rt.ValidateCourse(id, [new(s.Finish.Id, "Finish", PointKind.Finish, 0), new(s.Start.Id, "Start", PointKind.Start, 0)]));
        Assert.NotNull(s.Rt.ValidateCourse(id, [new(0, "5K", PointKind.Checkpoint, 5000), new(0, "3K", PointKind.Checkpoint, 3000)]));
        Assert.NotNull(s.Rt.ValidateCourse(id, [new(0, "X", PointKind.Checkpoint, -1)]));
        Assert.NotNull(s.Rt.ValidateCourse(id, [new(s.Start.Id, "Finish", PointKind.Start, 0)])); // başka noktanın adı
        Assert.NotNull(s.Rt.ValidateCourse(id, [new(0, new string('x', 41), PointKind.Checkpoint, 0)]));
        Assert.Throws<ArgumentException>(() => s.Rt.SaveCourse(id, []));
        Assert.True(s.Rt.GetCourse(id).IsDefault);
        Assert.Null(s.Rt.ValidateCourse(id, [new(s.Start.Id, "Start", PointKind.Start, 0), new(0, "TP", PointKind.Checkpoint, 0), new(s.Finish.Id, "Finish", PointKind.Finish, 10000)]));
    }

    [Fact]
    public async Task Yalnizca_km_ve_sira_degisince_sonuclar_degismez()
    {
        await using var s = Create();
        Prepare(s);
        var tenK = RaceNamed(s, "10K");
        s.Rt.SetGun(tenK.Id, Gun, "test");
        Read(s, s.StartReader, Chip(1), 5);
        Read(s, s.FinishReader, Chip(1), 2400);
        s.Rt.Rebuild();
        var id = s.Rt.Engine.FindByBib("1")!.Id;
        var before = s.Rt.Engine.GetResult(id)!;
        Assert.Equal(AthleteStatus.Finished, before.Status);
        Assert.Equal(1, s.Rt.Engine.CountAthletesAtPoints(tenK.Id).GetValueOrDefault(s.Finish.Id));

        s.Rt.SaveCourse(tenK.Id, [new(s.Start.Id, "Start", PointKind.Start, 0), new(s.Finish.Id, "Finish", PointKind.Finish, 10000)]);
        var after = s.Rt.Engine.GetResult(id)!;
        Assert.Equal((before.Status, before.GunTime, before.MatTime), (after.Status, after.GunTime, after.MatTime));
        Assert.Equal(10000, s.Rt.GetCourse(tenK.Id).Points[1].DistanceM);
    }

    [Fact]
    public async Task Mesafe_silinince_parkuru_da_silinir_noktalar_kalir()
    {
        await using var s = Create();
        Prepare(s);
        var half = RaceNamed(s, "21K");
        s.Rt.SaveCourse(half.Id, [new(s.Start.Id, "Start", PointKind.Start, 0), new(0, "10K", PointKind.Checkpoint, 10000), new(s.Finish.Id, "Finish", PointKind.Finish, 21097)]);
        int points = s.Rt.Engine.Points.Count;
        s.Rt.DeleteRace(half.Id);
        Assert.DoesNotContain(s.Rt.Db.GetCoursePoints(), c => c.RaceId == half.Id);
        Assert.Equal(points, s.Rt.Engine.Points.Count);
        Assert.NotNull(s.Rt.Engine.FindByBib("3")); // sporcu silinmez
    }
}