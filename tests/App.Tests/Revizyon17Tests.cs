using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 17: ana ekran Geçiş Süreleri. Sporcunun kendi mesafesinin parkur sırasıyla (Start tanımlıysa, ara TP'ler, Finish)
/// tek dizide süreler; eksik geçiş sonrakileri kaydırmaz; Cumulative / Lap Time ayarına göre; sonradan içe aktarılan Start / TP
/// boşlukları doldurur ve mevcut değerleri değiştirmez; yeniden açılışta aynı değerler. Gun / Mat / F.Lap değişmez.
/// </summary>
public class Revizyon17Tests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);

    private static string Line(string chip, DateTime t) => IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, t);

    private static string Write(TempDir dir, string name, params string[] lines)
    {
        string path = dir.File(name);
        File.WriteAllLines(path, lines);
        return path;
    }

    private static TimeSpan T(int h, int m, int s) => new(h, m, s);

    private sealed record Setup(EventRuntime Rt, int K21, int K5, int Athlete21, int Athlete5, Dictionary<string, int> Readers);

    /// <summary>21K: Start, 5K, 10K, 15K, 20K, Finish. 5K: yalnızca Finish (Start eklenmedi). Her noktaya reader.</summary>
    private static Setup Create(EventRuntime rt)
    {
        var k21 = rt.SaveRace(new Race(0, "21K", 0, 21097, 1, null, 0));
        var k5 = rt.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 0));
        int fin = rt.MainFinish!.Id;
        rt.SaveCourse(k21.Id, [new(0, "Start", PointKind.Start, 0), new(0, "5K", PointKind.Checkpoint, 5000), new(0, "10K", PointKind.Checkpoint, 10000),
            new(0, "15K", PointKind.Checkpoint, 15000), new(0, "20K", PointKind.Checkpoint, 20000), new(fin, "Finish", PointKind.Finish, 21097)]);
        var readers = new Dictionary<string, int>();
        foreach (var e in rt.GetCourse(k21.Id).Points)
        {
            readers[e.Point.Name] = rt.SaveReader(new ReaderConfig(0, e.Point.Name + "-1", "10.0.0." + (readers.Count + 1), 10000, e.Point.Id, false)).Config.Id;
        }
        rt.SaveAthlete(new Athlete(0, "21", "058000000021", "Yirmi", "Bir", k21.Id, "TUR", "", "K", "", null));
        rt.SaveAthlete(new Athlete(0, "5", "058000000005", "Beş", "K", k5.Id, "TUR", "", "K", "", null));
        rt.SetGun(k21.Id, Gun, "test");
        rt.SetGun(k5.Id, Gun, "test");
        return new Setup(rt, k21.Id, k5.Id, rt.Engine.FindByBib("21")!.Id, rt.Engine.FindByBib("5")!.Id, readers);
    }

    private static void Pass(TempDir dir, Setup s, string point, string chip, TimeSpan after) =>
        s.Rt.ImportPassFile(Write(dir, $"{point}-{chip}-{after.Ticks}.txt", Line(chip, Gun + after)), s.Readers[point]);

    [Fact]
    public async Task Ornek_21K_parkur_sirasiyla_tum_noktalar_tek_dizide()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File("r17a.tcc"), "r17a", DataClass.Real, new AppLog(dir.File("a.log")), new RuntimeOptions());
        var s = Create(rt);
        Assert.Equal(["Start", "5K", "10K", "15K", "20K", "Finish"], rt.Engine.GetCourseLayout(s.K21).Select(p => p.Name));
        Assert.Equal(["Finish"], rt.Engine.GetCourseLayout(s.K5).Select(p => p.Name)); // Start yalnızca tanımlandıysa

        // Henüz geçiş yok: tüm noktalar boş (ekranda --:--:--), dizi uzunluğu parkur kadar.
        rt.Engine.Recalculate(); // uygulamada yeniden hesap döngüsü yapar
        var r0 = rt.Engine.GetResult(s.Athlete21)!;
        Assert.Equal(6, r0.CoursePasses!.Length);
        Assert.All(r0.CoursePasses, v => Assert.Null(v));

        string chip = "058000000021";
        Pass(dir, s, "Start", chip, T(0, 2, 10));
        Pass(dir, s, "5K", chip, T(0, 25, 22));
        Pass(dir, s, "10K", chip, T(0, 48, 30));
        Pass(dir, s, "15K", chip, T(1, 12, 40));
        Pass(dir, s, "20K", chip, T(1, 36, 15));
        Pass(dir, s, "Finish", chip, T(1, 45, 30));
        var r = rt.Engine.GetResult(s.Athlete21)!;
        // Cumulative (varsayılan, resmi starttan): talepteki örnek.
        Assert.Equal([T(0, 2, 10), T(0, 25, 22), T(0, 48, 30), T(1, 12, 40), T(1, 36, 15), T(1, 45, 30)], r.CoursePasses!.Select(v => v!.Value));
        // Gun / Mat / F.Lap korunur.
        Assert.Equal(T(1, 45, 30), r.GunTime);
        Assert.Equal(T(1, 45, 30) - T(0, 2, 10), r.MatTime);
        Assert.Equal(T(0, 25, 22) - T(0, 2, 10), r.FirstLap);
    }

    [Fact]
    public async Task Eksik_TP_sonrakileri_kaydirmaz_canli_ve_cevrimdisi_doldurma_mevcutlari_degistirmez()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File("r17b.tcc"), "r17b", DataClass.Real, new AppLog(dir.File("a.log")), new RuntimeOptions());
        var s = Create(rt);
        string chip = "058000000021";
        // Canlı: önce Finish ve 10K geliyor (Start ve 5K reader'ı çevrimdışı).
        Pass(dir, s, "10K", chip, T(0, 48, 30));
        Pass(dir, s, "Finish", chip, T(1, 45, 30));
        var r1 = rt.Engine.GetResult(s.Athlete21)!.CoursePasses!;
        Assert.Equal<TimeSpan?>([null, null, T(0, 48, 30), null, null, T(1, 45, 30)], r1); // her değer kendi yerinde
        Assert.Null(rt.Engine.GetResult(s.Athlete21)!.MatTime);

        // Sonradan dosyadan Start ve 5K: boşluklar dolar, mevcut 10K ve Finish değişmez.
        Pass(dir, s, "Start", chip, T(0, 2, 10));
        Pass(dir, s, "5K", chip, T(0, 25, 22));
        var r2 = rt.Engine.GetResult(s.Athlete21)!;
        Assert.Equal<TimeSpan?>([T(0, 2, 10), T(0, 25, 22), T(0, 48, 30), null, null, T(1, 45, 30)], r2.CoursePasses!);
        Assert.Equal(T(1, 45, 30) - T(0, 2, 10), r2.MatTime);

        // Aynı Start dosyası ikinci kez: mükerrer eklenmez, değerler aynı.
        long raw = rt.Db.RawCount;
        rt.ImportPassFile(Write(dir, "tekrar.txt", Line(chip, Gun + T(0, 2, 10))), s.Readers["Start"]);
        Assert.Equal(raw, rt.Db.RawCount);
        Assert.Equal(r2.CoursePasses, rt.Engine.GetResult(s.Athlete21)!.CoursePasses);
    }

    [Fact]
    public async Task Lap_Time_ve_Mat_baslangici_mesafenin_ayarina_gore()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File("r17c.tcc"), "r17c", DataClass.Real, new AppLog(dir.File("a.log")), new RuntimeOptions());
        var s = Create(rt);
        string chip = "058000000021";
        Pass(dir, s, "Start", chip, T(0, 2, 10));
        Pass(dir, s, "5K", chip, T(0, 25, 22));
        Pass(dir, s, "15K", chip, T(1, 12, 40)); // 10K eksik
        Pass(dir, s, "20K", chip, T(1, 36, 15));
        Pass(dir, s, "Finish", chip, T(1, 45, 30));
        var before = rt.Engine.GetResult(s.Athlete21)!;

        var race = rt.Engine.Races.Single(r => r.Id == s.K21);
        rt.SaveRace(race with { LapType = LapType.LapTime });
        rt.Engine.Recalculate();
        var lap = rt.Engine.GetResult(s.Athlete21)!;
        // Lap Time (Gun başlangıcı): Start = resmi starttan start halısına; her TP önceki noktadan; 10K yok → 10K ve 15K etabı boş.
        Assert.Equal<TimeSpan?>([T(0, 2, 10), T(0, 25, 22), null, null, T(1, 36, 15) - T(1, 12, 40), T(1, 45, 30) - T(1, 36, 15)], lap.CoursePasses!);

        rt.SaveRace(race with { LapType = LapType.Cumulative, SplitBase = SplitBase.Mat });
        rt.Engine.Recalculate();
        var mat = rt.Engine.GetResult(s.Athlete21)!;
        // Revizyon 85: eski Mat ayarı yok sayılır — Start = resmi starttan halıya, Finish = Gun Time (Mat Time ayrı, değişmez).
        Assert.Equal(before.CoursePasses!, mat.CoursePasses!);
        Assert.Equal(T(0, 2, 10), mat.CoursePasses![0]);
        Assert.Equal(mat.GunTime, mat.CoursePasses![^1]);

        // Resmi değerler hiçbir ayarda değişmez.
        Assert.Equal((before.GunTime, before.MatTime, before.FirstLap), (lap.GunTime, lap.MatTime, lap.FirstLap));
        Assert.Equal((before.GunTime, before.MatTime, before.FirstLap), (mat.GunTime, mat.MatTime, mat.FirstLap));
    }

    [Fact]
    public async Task Mesafe_bazli_dizi_ve_yeniden_acilista_ayni_degerler()
    {
        using var dir = new TempDir();
        string path = dir.File("r17d.tcc");
        TimeSpan?[] expected21;
        int a21, a5, k5;
        await using (var rt = EventRuntime.CreateNew(path, "r17d", DataClass.Real, new AppLog(dir.File("a.log")), new RuntimeOptions()))
        {
            var s = Create(rt);
            (a21, a5, k5) = (s.Athlete21, s.Athlete5, s.K5);
            Pass(dir, s, "Start", "058000000021", T(0, 2, 10));
            Pass(dir, s, "10K", "058000000021", T(0, 48, 30));
            Pass(dir, s, "Finish", "058000000021", T(1, 45, 30));
            Pass(dir, s, "10K", "058000000005", T(0, 20, 0));    // 5K sporcusu 21K'nın 10K halısından geçti: 5K'da yok
            Pass(dir, s, "Finish", "058000000005", T(0, 24, 0));
            expected21 = rt.Engine.GetResult(a21)!.CoursePasses!;
            Assert.Equal<TimeSpan?>([T(0, 24, 0)], rt.Engine.GetResult(a5)!.CoursePasses!); // 5K: yalnızca Finish

            // 5K'ya Start ve TP eklemek 21K'nın dizisini değiştirmez.
            rt.SaveCourse(k5, [new(0, "Start", PointKind.Start, 0), new(0, "2,5K", PointKind.Checkpoint, 2500), new(rt.MainFinish!.Id, "Finish", PointKind.Finish, 5000)]);
            rt.Engine.Recalculate();
            Assert.Equal(["Start", "2,5K", "Finish"], rt.Engine.GetCourseLayout(k5).Select(p => p.Name));
            Assert.Equal<TimeSpan?>([null, null, T(0, 24, 0)], rt.Engine.GetResult(a5)!.CoursePasses!);
            Assert.Equal(expected21, rt.Engine.GetResult(a21)!.CoursePasses);
        }
        await using (var rt = EventRuntime.Open(path, new AppLog(dir.File("b.log")), new RuntimeOptions()))
        {
            Assert.Equal(expected21, rt.Engine.GetResult(a21)!.CoursePasses);
            Assert.Equal<TimeSpan?>([null, null, T(0, 24, 0)], rt.Engine.GetResult(a5)!.CoursePasses!);
        }
    }
}
