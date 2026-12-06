using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 14: Mesafe Düzenle penceresinin parkur kuralları (<see cref="EventRuntime.ValidateDistanceCourse"/>).
/// Parkur Start ile başlar, Finish ile biter; Start 0 km; Finish km'si mesafe uzunluğu; ara noktaların km'si 0'dan büyük,
/// Finish'ten büyük değil ve sıra ile uyumlu; aynı ad iki kez kullanılamaz.
/// </summary>
public class Revizyon14AppTests
{
    private sealed class Setup : IAsyncDisposable
    {
        public required TempDir Dir;
        public required EventRuntime Rt;
        public required TimingPoint Start;
        public required TimingPoint Finish;
        public required Race Race;

        public async ValueTask DisposeAsync()
        {
            await Rt.DisposeAsync();
            Dir.Dispose();
        }
    }

    private static Setup Create()
    {
        var dir = new TempDir();
        var rt = TestEvents.CreateNew(dir.File("r14.tcc"), "Revizyon 14", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions());
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        return new Setup
        {
            Dir = dir, Rt = rt, Race = race,
            Start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start),
            Finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish),
        };
    }

    private static CourseEditItem Tp(string name, int m) => new(0, name, PointKind.Checkpoint, m);

    private static List<CourseEditItem> Course(Setup s, params CourseEditItem[] tps) =>
        [new(s.Start.Id, "Start", PointKind.Start, 0), .. tps, new(s.Finish.Id, "Finish", PointKind.Finish, 10000)];

    [Fact]
    public async Task Gecerli_parkur_kabul_edilir_ve_kaydedilir()
    {
        await using var s = Create();
        var items = Course(s, new(0, "Köprü", PointKind.Checkpoint, 3500), new(0, "Dönüş", PointKind.Checkpoint, 7000));
        Assert.Null(s.Rt.ValidateDistanceCourse(s.Race.Id, items, 10000));
        var saved = s.Rt.SaveCourse(s.Race.Id, items);
        Assert.Equal(["Start", "Köprü", "Dönüş", "Finish"], saved.Points.Select(e => e.Point.Name));
        Assert.Equal([0, 3500, 7000, 10000], saved.Points.Select(e => e.DistanceM));
    }

    [Fact]
    public async Task Start_istege_bagli_Finish_zorunlu_ve_yerleri_sabit()
    {
        await using var s = Create();
        // Revizyon 15-B düzeltmesi: Start isteğe bağlıdır (kullanıcı ekler); Start yoksa parkur TP ve Finish ile geçerlidir.
        Assert.Null(s.Rt.ValidateDistanceCourse(s.Race.Id, [Tp("TP", 5000), new(s.Finish.Id, "Finish", PointKind.Finish, 10000)], 10000));
        Assert.Null(s.Rt.ValidateDistanceCourse(s.Race.Id, [new(s.Finish.Id, "Finish", PointKind.Finish, 10000)], 10000));
        // Start eklendiyse en üstte olmalı
        Assert.NotNull(s.Rt.ValidateDistanceCourse(s.Race.Id, [Tp("TP", 5000), new(s.Start.Id, "Start", PointKind.Start, 0), new(s.Finish.Id, "Finish", PointKind.Finish, 10000)], 10000));
        Assert.NotNull(s.Rt.ValidateDistanceCourse(s.Race.Id, [new(s.Start.Id, "Start", PointKind.Start, 0), Tp("TP", 5000)], 10000));
        // Finish en sonda değil (TP Finish'ten sonra) → sıra hatası
        Assert.NotNull(s.Rt.ValidateDistanceCourse(s.Race.Id,
            [new(s.Start.Id, "Start", PointKind.Start, 0), new(s.Finish.Id, "Finish", PointKind.Finish, 10000), Tp("TP", 5000)], 10000));
        // İki Finish
        Assert.NotNull(s.Rt.ValidateDistanceCourse(s.Race.Id,
            [new(s.Start.Id, "Start", PointKind.Start, 0), new(0, "Finish 2", PointKind.Finish, 10000), new(s.Finish.Id, "Finish", PointKind.Finish, 10000)], 10000));
    }

    [Fact]
    public async Task Km_kurallari()
    {
        await using var s = Create();
        int id = s.Race.Id;
        Assert.Contains("negatif", s.Rt.ValidateDistanceCourse(id, Course(s, Tp("TP", -500)), 10000));
        Assert.Contains("Finish", s.Rt.ValidateDistanceCourse(id, Course(s, Tp("TP", 12000)), 10000)!);
        Assert.NotNull(s.Rt.ValidateDistanceCourse(id, Course(s, Tp("TP", 0)), 10000)); // km girilmemiş
        Assert.NotNull(s.Rt.ValidateDistanceCourse(id, Course(s, new(0, "B", PointKind.Checkpoint, 7000), new(0, "A", PointKind.Checkpoint, 3000)), 10000)); // sıra
        // Start 0 km olmalı; Finish mesafe uzunluğuyla aynı olmalı
        Assert.NotNull(s.Rt.ValidateDistanceCourse(id, [new(s.Start.Id, "Start", PointKind.Start, 100), new(s.Finish.Id, "Finish", PointKind.Finish, 10000)], 10000));
        Assert.Contains("eşit olmalı", s.Rt.ValidateDistanceCourse(id, [new(s.Start.Id, "Start", PointKind.Start, 0), new(s.Finish.Id, "Finish", PointKind.Finish, 9000)], 10000));
        // Uzunluk girilmemişse Finish km'si serbest (0 olabilir)
        Assert.Null(s.Rt.ValidateDistanceCourse(id, [new(s.Start.Id, "Start", PointKind.Start, 0), Tp("TP", 2000), new(s.Finish.Id, "Finish", PointKind.Finish, 0)], 0));
        // TP km'si Finish'e eşit olabilir (aşmıyor)
        Assert.Null(s.Rt.ValidateDistanceCourse(id, Course(s, Tp("TP", 10000)), 10000));
    }

    [Fact]
    public async Task Ayni_ad_iki_kez_kullanilamaz_ve_hatali_parkur_kaydedilmez()
    {
        await using var s = Create();
        string? error = s.Rt.ValidateDistanceCourse(s.Race.Id, Course(s, new(0, "Köprü", PointKind.Checkpoint, 3000), new(0, "KÖPRÜ", PointKind.Checkpoint, 6000)), 10000);
        Assert.Contains("birden fazla", error);
        Assert.NotNull(s.Rt.ValidateDistanceCourse(s.Race.Id, Course(s, Tp("start", 3000)), 10000));
        // Yeni mesafenin parkuru yalnızca Finish'tir ve değişmedi.
        Assert.Equal([s.Finish.Id], s.Rt.GetCourse(s.Race.Id).Points.Select(e => e.Point.Id));
    }
}
