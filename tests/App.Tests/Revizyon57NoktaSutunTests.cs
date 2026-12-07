using System.Runtime.CompilerServices;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 57: sonuç tablosunda "NOKTALAR VE GEÇİŞ SÜRELERİ" — başlıktaki nokta kutucukları her mesafenin kendi parkurundan
/// (sabit nokta / mesafe yok), tanımsız nokta için boş sütun yok, farklı parkurlar karışık görünürse mesafe grupları, ortak Start /
/// Finish iki ayrı kutucuk. Yalnızca görünüm kararı (<see cref="PassColumnLayout"/>); hesap ve resmi süreler değişmez. Nokta ve mesafe
/// adları yalnızca örnektir. Arayüz ölçümleri (hiza, satır yüksekliği, sabit başlık, sanallaştırma) tanılama --r57'dedir.
/// </summary>
public class Revizyon57NoktaSutunTests
{
    private static readonly DateTime Gun = new(2027, 4, 25, 9, 0, 0);
    private static RuntimeOptions Quiet => new() { FolderServices = false, AutoReconnect = false };

    private static EventRuntime NewRace(TempDir dir) =>
        EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R57 Test", DataClass.Real, new AppLog(dir.File("log")), Quiet);

    private static Dictionary<int, IReadOnlyList<string>> Names(params (int Id, string[] Points)[] races) =>
        races.ToDictionary(r => r.Id, r => (IReadOnlyList<string>)r.Points);

    [Fact]
    public void Secili_mesafe_her_zaman_kendi_parkurunu_gosterir_gruplama_yok()
    {
        var names = Names((1, ["Start", "2K", "Finish"]), (2, ["Start", "5K", "7K", "Finish"]));
        var plan = PassColumnLayout.Decide([1, 2], selectedRace: 2, names, [1, 2]);
        Assert.False(plan.Grouped);
        Assert.Equal(2, plan.HeaderRace);
        Assert.Equal(4, plan.MaxPoints);
        Assert.Equal([2], plan.Races);

        // Seçili mesafede henüz görünür sporcu olmasa da başlık onun parkurudur.
        var empty = PassColumnLayout.Decide([], selectedRace: 1, names, [1, 2]);
        Assert.Equal((false, 1, 3), (empty.Grouped, empty.HeaderRace, empty.MaxPoints));
    }

    [Fact]
    public void Tum_sporcularda_farkli_parkurlar_mesafe_sirasiyla_gruplanir()
    {
        var names = Names((7, ["Start", "2K", "Finish"]), (3, ["Start", "5K", "7K", "Finish"]), (9, ["Start", "5K", "10K", "15K", "20K", "HM", "Finish"]));
        var plan = PassColumnLayout.Decide([9, 7, 3, 7], selectedRace: 0, names, raceOrder: [3, 7, 9]);
        Assert.True(plan.Grouped);
        Assert.Equal([3, 7, 9], plan.Races);                 // mesafe sırası; görünme sırası değil
        Assert.Equal(3, plan.HeaderRace);
        Assert.Equal(7, plan.MaxPoints);                     // sütun en çok noktalı mesafeye göre genişler
    }

    [Fact]
    public void Ayni_nokta_dizili_mesafeler_tek_baslik_paylasir_parkursuz_mesafe_karara_katilmaz()
    {
        var names = Names((1, ["Start", "5K", "Finish"]), (2, ["Start", "5K", "Finish"]), (3, []));
        var plan = PassColumnLayout.Decide([1, 2, 3, 99], selectedRace: 0, names, [1, 2, 3]);
        Assert.False(plan.Grouped);
        Assert.Equal(1, plan.HeaderRace);
        Assert.Equal(3, plan.MaxPoints);
        Assert.Equal([1, 2], plan.Races);

        var none = PassColumnLayout.Decide([3, 99], selectedRace: 0, names, [1, 2, 3]);
        Assert.Equal((false, 0, 0), (none.Grouped, none.HeaderRace, none.MaxPoints));
    }

    [Fact]
    public async Task Basliklar_her_mesafenin_gercek_parkurundan_bos_sutun_yok_gecilmeyen_nokta_bos()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var main = rt.MainFinish!;
        var k5 = rt.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 0));
        var k10 = rt.SaveRace(new Race(0, "10K", 0, 10000, 2, null, 0));
        var mar = rt.SaveRace(new Race(0, "Maraton", 0, 42195, 3, null, 0));
        rt.SaveCourse(k5.Id, [new CourseEditItem(0, "Start", PointKind.Start, 0), new CourseEditItem(0, "2K", PointKind.Checkpoint, 2000),
            new CourseEditItem(main.Id, main.Name, PointKind.Finish, 5000)]);
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        rt.SaveCourse(k10.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "5K", PointKind.Checkpoint, 5000),
            new CourseEditItem(0, "7K", PointKind.Checkpoint, 7000), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 10000)]);
        rt.SaveCourse(mar.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0),
            .. new[] { "M5", "M10", "M15", "M20", "HM", "M25", "M30", "M35", "M40" }.Select((n, i) => new CourseEditItem(0, n, PointKind.Checkpoint, (i + 1) * 4500)),
            new CourseEditItem(main.Id, main.Name, PointKind.Finish, 42195)]);
        foreach (var r in rt.Engine.Races) rt.SetGun(r.Id, Gun, "test");
        rt.SaveAthlete(new Athlete(0, "101", "058000570101", "Test", "A", k10.Id, "TUR", "", "K", "30-34", null));

        var names = PassColumnLayout.PointNames(rt.Engine);
        Assert.Equal(["Start", "2K", main.Name], names[k5.Id]);
        Assert.Equal(["Start", "5K", "7K", main.Name], names[k10.Id]);
        Assert.Equal(11, names[mar.Id].Count);
        Assert.Equal("HM", names[mar.Id][5]);
        // Başka mesafenin noktası başlığa sızmaz (5K'da 7K yok; 10K'da 2K yok).
        Assert.DoesNotContain("7K", names[k5.Id]);
        Assert.DoesNotContain("2K", names[k10.Id]);

        var plan = PassColumnLayout.Decide([k5.Id, k10.Id, mar.Id], 0, names, [.. rt.Engine.Races.Select(r => r.Id)]);
        Assert.True(plan.Grouped);
        Assert.Equal(11, plan.MaxPoints);

        // Satırın değer sayısı = başlık kutucuk sayısı; geçilmemiş nokta boş (--:--:--).
        var athlete = rt.Engine.Athletes.Single();
        var result = rt.Engine.GetResult(athlete.Id)!;
        Assert.NotNull(result.CoursePasses);
        Assert.Equal(names[k10.Id].Count, result.CoursePasses!.Length);
        Assert.All(result.CoursePasses, v => Assert.Null(v));
    }

    [Fact]
    public async Task Ortak_start_finish_iki_ayri_kutucuk_ayni_fiziksel_nokta()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var main = rt.MainFinish!;
        var k5 = rt.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 600));
        rt.SetSharedStartFinish(k5.Id, true);
        var course = rt.GetCourse(k5.Id);
        rt.SaveCourse(k5.Id, [new CourseEditItem(0, "2.5K", PointKind.Checkpoint, 2500), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 5000)]);

        var slots = rt.Engine.GetCourseSlots(k5.Id);
        var names = PassColumnLayout.PointNames(rt.Engine)[k5.Id];
        Assert.Equal(["Start", "2.5K", main.Name], names);
        Assert.Equal(slots[0].Point.Id, slots[^1].Point.Id);                 // aynı reader / nokta
        Assert.Equal(PointKind.Start, slots[0].Role);
        Assert.Equal(PointKind.Finish, slots[^1].Role);
        Assert.NotNull(course);
    }

    [Fact]
    [Trait("Kategori", "StatikAnaliz")]
    public void Arayuz_kaynaginda_tek_sutun_sanallastirma_ve_tema_renkleri()
    {
        string desktop = Path.Combine(RepoRoot(), "src", "Timing.Desktop");
        string r57 = File.ReadAllText(Path.Combine(desktop, "MainWindow.Revision57.cs"));
        string theme = File.ReadAllText(Path.Combine(desktop, "Theme.cs"));
        string loc = File.ReadAllText(Path.Combine(desktop, "Loc.cs"));
        string rows = File.ReadAllText(Path.Combine(desktop, "Rows.cs"));

        Assert.Contains("[\"Col.Passes\"] = (\"NOKTALAR VE GEÇİŞ SÜRELERİ\"", loc);
        // Gruplu görünümde de sanallaştırma (büyük yarışlarda performans), girintisiz grup kabı (hiza).
        Assert.Contains("SetIsVirtualizingWhenGrouping(AthleteGrid, true)", r57);
        Assert.Contains("FlatGroupItemStyle", r57);
        // Köşeli kutucuk: yuvarlatma yok; karar arayüzden bağımsız modülde.
        Assert.DoesNotContain("CornerRadius", r57);
        Assert.Contains("PassColumnLayout.Decide(", r57);
        foreach (string key in new[] { "PassHeadBrush", "PassHeadTextBrush", "PassBoxBrush" }) Assert.Contains($"(\"{key}\",", theme);
        // Nokta başına ayrı DataGrid sütunu yok: tek "Passes" sütun tanımı.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(rows, @"list\.Add\(new\(PassesKey,"));
    }

    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
