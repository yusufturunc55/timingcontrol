using Timing.App;
using Timing.App.Assistant;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 75: EVRENSEL MANUEL DERECE GİRİŞ STANDARDI — operatör manuel yarış derecesini günün saati olarak değil, resmi yarış / grup
/// startından geçen süre (SS:dd:ss[.fff]) olarak girer; mutlak zaman arka planda hesaplanır, resmi start bilinmiyorsa hesap yapılmaz.
/// SENTETİK yarış. Kurgu: 10K (Start 0 · CP1 3000 m · CP2 6000 m · Finish 10000 m), resmi start 23:30 (gece yarısını aşan yarış).
/// </summary>
public class Revizyon75DereceGirisTests
{
    private static readonly DateTime Gun = new(2026, 12, 12, 23, 30, 0);
    private long _seq;
    private static RuntimeOptions Quiet => new() { FolderServices = false };
    private static string Chip(int n) => "0580" + n.ToString("D8");

    private sealed class Setup : IAsyncDisposable
    {
        public required TempDir Dir;
        public required EventRuntime Rt;
        public required string Path;
        public required Race K10;
        public required Dictionary<string, int> Reader;
        public required Dictionary<string, TimingPoint> Point;

        public async ValueTask DisposeAsync()
        {
            await Rt.DisposeAsync();
            Dir.Dispose();
        }

        public async Task ReopenAsync()
        {
            await Rt.DisposeAsync();
            Rt = EventRuntime.Open(Path, new AppLog(Dir.File("log2")), Quiet);
        }
    }

    private Setup Create(bool withGun = true)
    {
        var dir = new TempDir();
        string path = dir.File(RaceFolder.DbFileName);
        var rt = TestEvents.CreateNew(path, "Revizyon 75 Test Koşusu", DataClass.Real, new AppLog(dir.File("log")), Quiet);
        var k10 = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        var finish = rt.MainFinish!;
        rt.SaveCourse(k10.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "CP1", PointKind.Checkpoint, 3000),
            new CourseEditItem(0, "CP2", PointKind.Checkpoint, 6000), new CourseEditItem(finish.Id, finish.Name, PointKind.Finish, 10000)]);
        var point = rt.Engine.GetCourseLayout(k10.Id).ToDictionary(p => p.Name);
        var reader = new Dictionary<string, int>();
        int port = 12600;
        foreach (var (name, p) in point) reader[name] = rt.SaveReader(new ReaderConfig(0, name, "127.0.0.1", port++, p.Id, true)).Config.Id;
        rt.ImportAthletes([.. Enumerable.Range(1, 6).Select(i => new ImportedAthlete(i.ToString(), Chip(i), "Ad" + i, "Soyad", "10K", "TUR", "", "E", "30-34"))]);
        if (withGun) rt.SetGun(k10.Id, Gun, "test");
        return new Setup { Dir = dir, Rt = rt, Path = path, K10 = rt.Engine.Races.Single(), Reader = reader, Point = point };
    }

    private RawRead Raw(int readerId, string chip, DateTime at)
    {
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, at));
        return new RawRead(readerId, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, Interlocked.Increment(ref _seq));
    }

    private static long RawCount(EventRuntime rt) => rt.Db.StreamTagReads((_, _, _) => { });
    private static Athlete Bib(Setup s, string bib) => s.Rt.Engine.Athletes.Single(a => a.Bib == bib);

    // ------------------------------------------------------------------ 1) Ortak biçim: SS:dd:ss[.fff]

    [Theory]
    [InlineData("02:50:03", 2, 50, 3, 0)]
    [InlineData("02:50:03.250", 2, 50, 3, 250)]
    [InlineData("2:50:03.5", 2, 50, 3, 500)]
    [InlineData("02:50:03,25", 2, 50, 3, 250)]
    [InlineData("00:00:00", 0, 0, 0, 0)]
    [InlineData(" 99:59:59.999 ", 99, 59, 59, 999)]
    public void Derece_saat_dakika_saniye_ile_girilir_milisaniye_istege_bagli(string text, int h, int m, int s, int ms)
    {
        Assert.True(RaceDegree.TryParse(text, out var d, out string err), err);
        Assert.Equal(new TimeSpan(0, h, m, s, ms), d);
    }

    [Theory]
    [InlineData("")]
    [InlineData("50:03")]          // dakika:saniye mi saat:dakika mı belirsiz → red
    [InlineData("11:50")]
    [InlineData("-0:10:00")]
    [InlineData("02:60:00")]
    [InlineData("02:50:60")]
    [InlineData("1000:00:00")]
    [InlineData("02:50:03.2500")]
    [InlineData("02:50:03.")]
    [InlineData("a:b:c")]
    [InlineData("1:2:3:4")]
    public void Gecersiz_ya_da_belirsiz_derece_reddedilir(string text)
    {
        Assert.False(RaceDegree.TryParse(text, out _, out string err));
        Assert.NotEmpty(err);
    }

    [Fact]
    public void Derece_metni_ve_mutlak_zaman_cevirisi()
    {
        Assert.Equal("02:50:03", RaceDegree.Text(new TimeSpan(2, 50, 3)));
        Assert.Equal("02:50:03.250", RaceDegree.Text(new TimeSpan(0, 2, 50, 3, 250)));
        Assert.Equal("00:00:00", RaceDegree.Text(TimeSpan.Zero));
        Assert.Equal("26:00:00", RaceDegree.Text(TimeSpan.FromHours(26)));
        Assert.Equal("-00:00:30", RaceDegree.Text(TimeSpan.FromSeconds(-30)));
        // Mutlak zaman = resmi start + derece (gece yarısı aşılır); referans yoksa sahte saat üretilmez.
        Assert.Equal(new DateTime(2026, 12, 13, 2, 20, 3), RaceDegree.ToAbsolute(Gun, new TimeSpan(2, 50, 3)));
        Assert.Null(RaceDegree.ToAbsolute(null, new TimeSpan(2, 50, 3)));
        Assert.Null(RaceDegree.FromAbsolute(null, Gun));
        // Ortak ayrıştırıcı derece modunda da aynı kural (iki parçalı belirsiz giriş reddedilir).
        Assert.False(ManualTimeInput.TryParse("50:03", ManualInputMode.GunDegree, Gun.Date, Gun, out _, out string e));
        Assert.Contains("SS:dd:ss", e);
        Assert.True(ManualTimeInput.TryParse("02:50:03.25", ManualInputMode.GunDegree, Gun.Date, Gun, out var t, out _));
        Assert.Equal(Gun + new TimeSpan(2, 50, 3), t);                                   // Revizyon 76: kesirli saniye 0
    }

    // ------------------------------------------------------------------ 2) Manuel Derece Girişi: Gun / Mat referansı, gece yarısı, geri alma

    [Fact]
    public async Task Gun_derecesi_gece_yarisini_asar_saklanir_geri_alinir_ham_okuma_degismez()
    {
        await using var s = Create();
        var rt = s.Rt;
        rt.Db.AppendReads([Raw(s.Reader["Start"], Chip(3), Gun.AddSeconds(14)), Raw(s.Reader["CP1"], Chip(3), Gun.AddMinutes(15))]);
        rt.Rebuild();
        long raw = RawCount(rt);
        var ok = rt.SaveManualPasses(new ManualSaveRequest("3", [new ManualInput(s.Point["CP2"].Id, ManualInputMode.GunDegree, "00:31:10.500")],
            "Kamera kaydı", "Reader arızası", true));
        Assert.True(ok.Saved, ok.Message);
        var entry = Assert.Single(rt.Db.GetManualEntries());
        Assert.Equal(Gun + new TimeSpan(0, 31, 10), entry.Time);                       // 00:01:10 ertesi gün (Revizyon 76: kesirli saniye 0)
        Assert.Equal((int)ManualInputMode.GunDegree, entry.InputMode);
        Assert.Equal("00:31:10.500", entry.InputText);                                  // operatörün yazdığı derece
        // Mat referansı ayrı: sporcunun start matı geçişinden (Gun ile karışmaz).
        var mat = rt.CheckManualInputs(rt.GetManualSheet("3", out _)!, [new ManualInput(rt.MainFinish!.Id, ManualInputMode.MatDegree, "00:50:00")]);
        Assert.Equal(Gun.AddSeconds(14) + TimeSpan.FromMinutes(50), Assert.Single(mat.Entries).Time);
        var gunCheck = rt.CheckManualInputs(rt.GetManualSheet("3", out _)!, [new ManualInput(rt.MainFinish!.Id, ManualInputMode.GunDegree, "00:50:00")]);
        Assert.Equal(Gun + TimeSpan.FromMinutes(50), Assert.Single(gunCheck.Entries).Time);
        Assert.Equal(raw, RawCount(rt));

        await s.ReopenAsync();
        Assert.True(s.Rt.UndoLast().Done);
        Assert.DoesNotContain(s.Rt.Db.GetManualEntries(), m => !m.Cancelled);
        Assert.Equal(raw, RawCount(s.Rt));
    }

    [Fact]
    public async Task Grup_startinda_derece_grubun_resmi_startindan_hesaplanir()
    {
        await using var s = Create();
        var rt = s.Rt;
        var group = rt.SaveGroup(new RaceGroup(0, "Dalga 2", 1));
        rt.SetGroupGun(group.Id, Gun.AddMinutes(10), "test");
        rt.AssignGroup([Bib(s, "4").Id], group.Id);
        var sheet = rt.GetManualSheet("4", out _)!;
        Assert.Equal(Gun.AddMinutes(10), sheet.OfficialStart);
        var check = rt.CheckManualInputs(sheet, [new ManualInput(s.Point["CP1"].Id, ManualInputMode.GunDegree, "00:15:00")]);
        Assert.Equal(Gun.AddMinutes(25), Assert.Single(check.Entries).Time);
    }

    [Fact]
    public async Task Resmi_start_yoksa_derece_mutlak_zamana_cevrilmez_hicbir_sey_yazilmaz()
    {
        await using var s = Create(withGun: false);
        var rt = s.Rt;
        var sheet = rt.GetManualSheet("2", out _)!;
        Assert.Null(sheet.OfficialStart);
        var check = rt.CheckManualInputs(sheet, [new ManualInput(s.Point["CP1"].Id, ManualInputMode.GunDegree, "00:15:00")]);
        Assert.Empty(check.Entries);
        Assert.Contains(check.Issues, i => i.Level == IssueLevel.Error && i.Message.Contains("resmi start", StringComparison.OrdinalIgnoreCase));
        var deg = rt.SaveManualDegree(new ManualDegreeRequest("2", null, null, new Dictionary<int, DateTime>(), "Kamera", "Reader arızası", true));
        Assert.False(deg.Saved);
        Assert.Contains("Resmi start", deg.Message);
        Assert.Empty(rt.Db.GetManualEntries());
        Assert.Empty(rt.Db.GetUndoHistory());
    }

    // ------------------------------------------------------------------ 3) Manuel Derece Ekle: dereceler Gun derecesi olarak saklanır

    [Fact]
    public async Task Manuel_derece_ekle_dereceleri_gun_derecesi_olarak_saklar_gec_start_ve_ara_derece_hesaplanir()
    {
        await using var s = Create();
        var rt = s.Rt;
        var sheet = rt.GetManualSheet("5", out _)!;
        // START 00:00:12 (geç start), FINISH 00:55:00.500 → Revizyon 76: manuel derecenin kesirli saniyesi 0 (00:55:00).
        DateTime start = Gun + TimeSpan.FromSeconds(12), finish = Gun + new TimeSpan(0, 0, 55, 0, 500);
        var plan = rt.PlanManualDegree(sheet, start, finish, null);
        Assert.Equal(2, plan.Rows.Count(r => r.Source == DegreeSource.Estimated));      // CP1 ve CP2 metre oranıyla
        var res = rt.SaveManualDegree(new ManualDegreeRequest("5", start, finish, new Dictionary<int, DateTime>(), "Kamera kaydı", "Reader arızası", true));
        Assert.True(res.Saved, res.Message);
        var entries = rt.Db.GetManualEntries().Where(m => !m.Cancelled).OrderBy(m => m.Time).ToList();
        Assert.All(entries, m => Assert.Equal((int)ManualInputMode.GunDegree, m.InputMode));
        Assert.Equal(["00:00:12", "00:55:00"], entries.Select(m => m.InputText));
        finish = Gun + TimeSpan.FromMinutes(55);
        var r = rt.Engine.GetResult(Bib(s, "5").Id)!;
        Assert.Equal(finish - Gun, r.GunTime);
        Assert.Equal(finish - start, r.MatTime);
        Assert.Equal(Gun, rt.Engine.GetOfficialStart(Bib(s, "5").Id));                // resmi Gun Start değişmedi
        Assert.True(rt.UndoLast().Done);                                                // tek işlem, tek geri alma
        Assert.Empty(rt.Db.GetEstimates(activeOnly: true));
        Assert.Null(rt.Engine.GetResult(Bib(s, "5").Id)!.GunTime);
    }

    // ------------------------------------------------------------------ 4) Toplu derece / asistan kesinti aralığı = yarış derecesi

    [Fact]
    public void Asistan_kesinti_araligi_yaris_derecesidir_saat_bicimi_aralik_sayilmaz()
    {
        var points = new List<TimingPoint> { new(1, "CP2", PointKind.Checkpoint, 1, 6000) };
        var races = new List<Race> { new(1, "10K", 1, 10000, 1, null, 0) };
        var p = AssistantParser.Parse("CP2 eksik geçişlerini tahmin et 01:20:00-01:40:30", points, races);
        Assert.Equal((new TimeSpan(1, 20, 0), new TimeSpan(1, 40, 30)), p.Window);
        Assert.Equal((TimeSpan.FromHours(30), TimeSpan.FromHours(101)), AssistantParser.Parse("CP2 eksik geçişlerini tahmin et 30:00:00-101:00:00", points, races).Window);
        Assert.Null(AssistantParser.Parse("CP2 eksik geçişlerini tahmin et 01:20:00.5-01:40:30", points, races).Window);   // salise yok
        Assert.Null(AssistantParser.Parse("CP2 eksik geçişlerini tahmin et 09:20-09:40", points, races).Window);
    }
}
