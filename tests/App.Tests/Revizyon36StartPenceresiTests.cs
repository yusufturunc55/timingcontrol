using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 36: Start Geçiş Penceresi (Start Window Time). SENTETİK yarışlar (gerçek veri yok); süreler yalnızca test kurgusudur,
/// programda sabit kodlanmaz. Kurgu: resmi start 09:00; 5K (mesafeye özel 30:00), 10K (25:00), Maraton (yarışın genel değeri).
/// </summary>
public class Revizyon36StartPenceresiTests(ITestOutputHelper output)
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);
    private long _seq;

    private sealed class Setup : IAsyncDisposable
    {
        public required TempDir Dir;
        public required EventRuntime Rt;
        public required Race K5, K10, Mar;
        public required int StartReader, FinishReader;

        public async ValueTask DisposeAsync()
        {
            await Rt.DisposeAsync();
            Dir.Dispose();
        }
    }

    private static string Chip(int n) => "0581" + n.ToString("D8");

    private static RuntimeOptions Options(int windowMinutes = 15) => new() { FolderServices = false, StartWindow = TimeSpan.FromMinutes(windowMinutes) };

    /// <summary>Sporcu chip'ini reader'a, verilen reader zamanıyla ham okuma olarak ekler (canlı / içe aktarma ayrımı yok).</summary>
    private void Read(EventRuntime rt, int reader, int bib, DateTime time)
    {
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, Chip(bib), 0, 1, time));
        rt.Db.AppendReads([new RawRead(reader, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, Interlocked.Increment(ref _seq))]);
    }

    private static void StartAndFinish(EventRuntime rt, Race race)
    {
        var start = rt.Engine.Points.First(p => p.Kind == PointKind.Start);
        rt.SaveCourse(race.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(rt.MainFinish!.Id, rt.MainFinish.Name, PointKind.Finish, race.DistanceM)]);
    }

    private Setup Create()
    {
        var dir = new TempDir();
        var rt = TestEvents.CreateNew(dir.File(RaceFolder.DbFileName), "Revizyon 36 Test Koşusu", DataClass.Real, new AppLog(dir.File("log")), Options(15));
        rt.SaveRace(new Race(0, "5K", 1, 5000, 1, null, 0, StartWindowSeconds: 30 * 60));
        rt.SaveRace(new Race(0, "10K", 2, 10000, 1, null, 0, StartWindowSeconds: 25 * 60));
        rt.SaveRace(new Race(0, "Maraton", 3, 42195, 1, null, 0));
        var athletes = new List<ImportedAthlete>();
        for (int i = 1; i <= 20; i++) athletes.Add(new ImportedAthlete(i.ToString(), Chip(i), "A" + i, "S", "5K", "TUR", "", "K", "30-34"));
        for (int i = 101; i <= 120; i++) athletes.Add(new ImportedAthlete(i.ToString(), Chip(i), "A" + i, "S", "10K", "TUR", "", "E", "30-34"));
        for (int i = 201; i <= 205; i++) athletes.Add(new ImportedAthlete(i.ToString(), Chip(i), "A" + i, "S", "Maraton", "TUR", "", "E", "40-44"));
        rt.ImportAthletes(athletes);
        var k5 = rt.Engine.Races.Single(r => r.Name == "5K");
        var k10 = rt.Engine.Races.Single(r => r.Name == "10K");
        var mar = rt.Engine.Races.Single(r => r.Name == "Maraton");
        foreach (var r in new[] { k5, k10, mar })
        {
            StartAndFinish(rt, r);
            rt.SetGun(r.Id, Gun, "test");
        }
        int start = rt.SaveReader(new ReaderConfig(0, "Start", "127.0.0.1", 14001, rt.Engine.Points.First(p => p.Kind == PointKind.Start).Id, true)).Config.Id;
        int finish = rt.SaveReader(new ReaderConfig(0, "Finish", "127.0.0.1", 14002, rt.MainFinish!.Id, true)).Config.Id;
        return new Setup { Dir = dir, Rt = rt, K5 = k5, K10 = k10, Mar = mar, StartReader = start, FinishReader = finish };
    }

    private static AthleteResult Result(EventRuntime rt, int bib) => rt.Engine.GetResult(rt.Engine.FindByBib(bib.ToString())!.Id)!;

    private static DateTime? ChipStart(EventRuntime rt, int bib) => rt.Engine.GetChipStart(rt.Engine.FindByBib(bib.ToString())!.Id);

    [Fact]
    public void Sure_metni_dakika_saniye_olarak_okunur_ve_sinirlar_denetlenir()
    {
        Assert.True(EventRuntime.TryParseStartWindow("15:00", out int s) && s == 900);
        Assert.True(EventRuntime.TryParseStartWindow("15", out s) && s == 900);
        Assert.True(EventRuntime.TryParseStartWindow("0:30", out s) && s == 30);
        Assert.True(EventRuntime.TryParseStartWindow("360:00", out s) && s == 6 * 3600);
        foreach (string bad in new[] { "", "0:00", "15:60", "15:5", "361:00", "abc", "-5:00", "1:2:3" }) Assert.False(EventRuntime.TryParseStartWindow(bad, out _), bad);
        Assert.Equal("15:00", EventRuntime.StartWindowText(900));
        Assert.Equal("90:00", EventRuntime.StartWindowText(5400));
        Assert.Equal(900, new AppSettings().StartWindowSeconds);   // genel varsayılan 15:00
    }

    [Fact]
    public async Task Yeni_yaris_genel_ayari_alir_mesafeye_ozel_deger_ve_genel_deger_YBT_db_de_kalicidir()
    {
        await using var s = Create();
        var rt = s.Rt;
        Assert.Equal(15 * 60, rt.StartWindowSeconds);
        Assert.Equal("900", rt.Db.GetSetting(EventRuntime.StartWindowKey));
        Assert.Equal(TimeSpan.FromMinutes(30), rt.Engine.StartWindowOf(s.K5.Id));
        Assert.Equal(TimeSpan.FromMinutes(25), rt.Engine.StartWindowOf(s.K10.Id));
        Assert.Equal(TimeSpan.FromMinutes(15), rt.Engine.StartWindowOf(s.Mar.Id));   // genel değer
        rt.SetStartWindow(10 * 60);
        string path = rt.Db.Path;
        await rt.DisposeAsync();
        var again = EventRuntime.Open(path, new AppLog(s.Dir.File("o.log")), Options(45));   // genel ayar değişse de yarış kendi değerini korur
        s.Rt = again;   // Setup kapatırken bu örneği kapatır
        Assert.Equal(10 * 60, again.StartWindowSeconds);
        Assert.Equal(30 * 60, again.Engine.Races.Single(r => r.Name == "5K").StartWindowSeconds);
        Assert.Equal(25 * 60, again.Engine.Races.Single(r => r.Name == "10K").StartWindowSeconds);
        Assert.Equal(0, again.Engine.Races.Single(r => r.Name == "Maraton").StartWindowSeconds);
        Assert.Equal(TimeSpan.FromMinutes(10), again.Engine.StartWindowOf(again.Engine.Races.Single(r => r.Name == "Maraton").Id));

    }

    [Fact]
    public async Task Ayar_olmayan_onceki_surum_yarisi_onceki_kuralla_60_dakika_acilir_sonuc_degismez()
    {
        using var dir = new TempDir();
        string path = dir.File(RaceFolder.DbFileName);
        await using (var rt = TestEvents.CreateNew(path, "Eski", DataClass.Real, new AppLog(dir.File("l")), Options(15)))
        {
            rt.Db.SetSetting(EventRuntime.StartWindowKey, "");   // Revizyon 36 öncesi dosya: değer yok
        }
        await using var opened = EventRuntime.Open(path, new AppLog(dir.File("o")), Options(15));
        Assert.Equal(3600, opened.StartWindowSeconds);
        Assert.Equal("3600", opened.Db.GetSetting(EventRuntime.StartWindowKey));
    }

    [Fact]
    public async Task Yogun_5K_10K_ve_maraton_kendi_penceresiyle_degerlendirilir_yaris_oncesi_okuma_start_sayilmaz()
    {
        await using var s = Create();
        var rt = s.Rt;
        s.Rt.SetStartWindow(10 * 60);   // maraton: genel 10:00
        // 5K (30:00): yoğun start — 20 sporcu 0–28. dakika arasında; hepsi geçerli.
        for (int i = 1; i <= 20; i++)
        {
            Read(rt, s.StartReader, i, Gun.AddSeconds(i * 84));
            Read(rt, s.FinishReader, i, Gun.AddMinutes(40 + i));
        }
        // 10K (25:00): 101–118 pencere içinde, 119 (27. dk) ve 120 (29. dk) pencere dışında.
        for (int i = 101; i <= 118; i++) Read(rt, s.StartReader, i, Gun.AddSeconds((i - 100) * 80));
        Read(rt, s.StartReader, 119, Gun.AddMinutes(27));
        Read(rt, s.StartReader, 120, Gun.AddMinutes(29));
        foreach (int i in Enumerable.Range(101, 20)) Read(rt, s.FinishReader, i, Gun.AddMinutes(70 + i - 100));
        // Maraton (genel 10:00): 201 8. dk (geçerli), 202 12. dk (dışında), 203 yalnızca yarış öncesi (08:55), 204 önce 08:55 sonra 09:03.
        Read(rt, s.StartReader, 201, Gun.AddMinutes(8));
        Read(rt, s.StartReader, 202, Gun.AddMinutes(12));
        Read(rt, s.StartReader, 203, Gun.AddMinutes(-5));
        Read(rt, s.StartReader, 204, Gun.AddMinutes(-5));
        Read(rt, s.StartReader, 204, Gun.AddMinutes(3));
        foreach (int i in new[] { 201, 202, 203, 204 }) Read(rt, s.FinishReader, i, Gun.AddHours(3).AddMinutes(i - 200));
        rt.Rebuild();
        rt.RecalculateNow();

        for (int i = 1; i <= 20; i++)
        {
            Assert.Equal(Gun.AddSeconds(i * 84), ChipStart(rt, i));
            Assert.Equal(Gun.AddMinutes(40 + i) - Gun.AddSeconds(i * 84), Result(rt, i).MatTime);   // Mat Time = finish − kendi start geçişi
        }
        Assert.Equal(20, rt.Engine.GetStartWindowStats(s.K5.Id).ValidStarts);
        Assert.NotNull(ChipStart(rt, 118));
        Assert.Null(ChipStart(rt, 119));
        Assert.Null(Result(rt, 119).MatTime);                       // sahte Mat Time yok
        Assert.Equal(Gun.AddMinutes(89) - Gun, Result(rt, 119).GunTime);   // Gun Time resmi starttan, etkilenmez
        var k10 = rt.Engine.GetStartWindowStats(s.K10.Id);
        Assert.Equal((18, 2), (k10.ValidStarts, k10.OutsideWindow));
        Assert.Equal(Gun.AddMinutes(8), ChipStart(rt, 201));
        Assert.Null(ChipStart(rt, 202));
        Assert.Null(ChipStart(rt, 203));                            // yarış öncesi okuma start değildir
        Assert.Equal(Gun.AddMinutes(3), ChipStart(rt, 204));        // yarış öncesi okuma atlanır, pencere içindeki geçiş start
        Assert.Equal(1, rt.Engine.GetStartWindowStats(s.Mar.Id).OutsideWindow);
        output.WriteLine($"10K: {k10}; Maraton: {rt.Engine.GetStartWindowStats(s.Mar.Id)}");
    }

    [Fact]
    public async Task Farkli_resmi_startli_gruplar_pencereyi_kendi_startindan_baslatir()
    {
        await using var s = Create();
        var rt = s.Rt;
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == s.K10.Id) with { StartWindowSeconds = 10 * 60 });   // güncel kayıt (resmi start korunur)
        var elite = rt.SaveGroup(new RaceGroup(0, "Elite", 1));
        rt.AssignGroup([rt.Engine.FindByBib("101")!.Id, rt.Engine.FindByBib("102")!.Id], elite.Id);
        rt.SetGroupGun(elite.Id, Gun.AddMinutes(-15), "test");   // Elite 08:45
        Read(rt, s.StartReader, 101, Gun.AddMinutes(-10));       // Elite: 08:50 → kendi startından 5 dk sonra, geçerli
        Read(rt, s.StartReader, 102, Gun.AddMinutes(-2));        // Elite: 08:58 → 13 dk sonra, pencere (10:00) dışında
        Read(rt, s.StartReader, 103, Gun.AddMinutes(-10));       // genel grup: 08:50 → kendi resmi startından (09:00) önce
        Read(rt, s.StartReader, 104, Gun.AddMinutes(8));         // genel grup: 09:08 → geçerli
        rt.Rebuild();
        rt.RecalculateNow();
        Assert.Equal(Gun.AddMinutes(-10), ChipStart(rt, 101));
        Assert.Null(ChipStart(rt, 102));
        Assert.Null(ChipStart(rt, 103));
        Assert.Equal(Gun.AddMinutes(8), ChipStart(rt, 104));
    }

    [Fact]
    public async Task Ortak_halida_pencere_acikken_finish_yapan_start_sayilmaz_ara_nokta_kaniti_gec_starti_kabul_eder()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R36 Ortak", DataClass.Real, new AppLog(dir.File("l")), Options(15));
        var k5 = rt.SaveRace(new Race(0, "5K", 1, 5000, 1, null, 12 * 60, Layout: StartFinishLayout.Shared, StartWindowSeconds: 30 * 60));
        var k10 = rt.SaveRace(new Race(0, "10K", 2, 10000, 1, null, 12 * 60, Layout: StartFinishLayout.Shared, StartWindowSeconds: 30 * 60));
        var tp = rt.SavePoint(new TimingPoint(0, "5K TP", PointKind.Checkpoint, 2, 5000));
        rt.SaveCourse(k10.Id, [new CourseEditItem(tp.Id, tp.Name, PointKind.Checkpoint, 5000), new CourseEditItem(rt.MainFinish!.Id, rt.MainFinish.Name, PointKind.Finish, 10000)]);
        rt.ImportAthletes([.. new[] { 1, 2, 3 }.Select(i => new ImportedAthlete(i.ToString(), Chip(i), "A", "S", "5K", "TUR", "", "K", "")),
                           .. new[] { 11, 12 }.Select(i => new ImportedAthlete(i.ToString(), Chip(i), "A", "S", "10K", "TUR", "", "E", ""))]);
        rt.SetGun(k5.Id, Gun, "test");
        rt.SetGun(k10.Id, Gun, "test");
        int mat = rt.SaveReader(new ReaderConfig(0, "Halı", "127.0.0.1", 14010, rt.MainFinish.Id, true)).Config.Id;
        int tpr = rt.SaveReader(new ReaderConfig(0, "TP", "127.0.0.1", 14011, tp.Id, true)).Config.Id;
        Read(rt, mat, 1, Gun.AddMinutes(1));    // 5K: start
        Read(rt, mat, 1, Gun.AddMinutes(17));   //      finish (pencere 30:00 hâlâ açık) — start sayılmamalı
        Read(rt, mat, 2, Gun.AddMinutes(17));   // 5K: start okuması kaçmış; tek geçiş Min Lap Time'dan sonra → finish, start DEĞİL
        Read(rt, mat, 3, Gun.AddMinutes(5));    // 5K: yalnızca start
        Read(rt, mat, 11, Gun.AddMinutes(15));  // 10K: Min Lap'tan sonra geç start, sonra ara nokta ve finish
        Read(rt, tpr, 11, Gun.AddMinutes(38));
        Read(rt, mat, 11, Gun.AddMinutes(62));
        Read(rt, mat, 12, Gun.AddMinutes(45));  // 10K: ara noktadan önce ama pencere (30:00) dışında
        Read(rt, tpr, 12, Gun.AddMinutes(70));
        rt.Rebuild();
        rt.RecalculateNow();

        Assert.Equal(Gun.AddMinutes(1), ChipStart(rt, 1));
        Assert.Equal(TimeSpan.FromMinutes(16), Result(rt, 1).MatTime);
        Assert.Equal(TimeSpan.FromMinutes(17), Result(rt, 1).GunTime);
        Assert.Null(ChipStart(rt, 2));
        Assert.Equal(TimeSpan.FromMinutes(17), Result(rt, 2).GunTime);   // finish olarak işlendi
        Assert.Null(Result(rt, 2).MatTime);
        Assert.Equal(Gun.AddMinutes(5), ChipStart(rt, 3));
        Assert.NotEqual(AthleteStatus.Finished, Result(rt, 3).Status);
        Assert.Equal(Gun.AddMinutes(15), ChipStart(rt, 11));           // ara nokta kanıtı: geç start
        Assert.Equal(TimeSpan.FromMinutes(47), Result(rt, 11).MatTime);
        Assert.Null(ChipStart(rt, 12));
        Assert.Equal(1, rt.Engine.GetStartWindowStats(k10.Id).OutsideWindow);
    }

    [Fact]
    public async Task Yaris_surerken_pencere_uzatilinca_okumalar_yeniden_degerlendirilir_ham_kayit_ve_elle_duzeltme_korunur()
    {
        await using var s = Create();
        var rt = s.Rt;
        Read(rt, s.StartReader, 101, Gun.AddMinutes(5));
        Read(rt, s.StartReader, 119, Gun.AddMinutes(27));
        Read(rt, s.StartReader, 120, Gun.AddMinutes(33));
        foreach (int i in new[] { 101, 119, 120, 105 }) Read(rt, s.FinishReader, i, Gun.AddMinutes(80 + i - 100));
        rt.Rebuild();
        rt.AddManualTime("105", rt.Engine.Points.First(p => p.Kind == PointKind.Start).Id, Gun.AddMinutes(40), "start halısı arızası — elle");
        rt.RecalculateNow();
        long raw = rt.Db.RawCount;
        int manual = rt.Db.GetManualTimes().Count;
        Assert.Null(ChipStart(rt, 119));
        Assert.Equal(Gun.AddMinutes(40), ChipStart(rt, 105));          // ayrı Start noktasında elle girilen start pencereden bağımsız

        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == s.K10.Id) with { StartWindowSeconds = 30 * 60 });   // uzat
        var up = rt.LastStartWindowChange!;
        Assert.Equal((1, 0, 0), (up.Gained, up.Lost, up.Moved));
        Assert.Equal(Gun.AddMinutes(27), ChipStart(rt, 119));
        Assert.Equal(TimeSpan.FromMinutes(72), Result(rt, 119).MatTime);   // finish 99. dk − start 27. dk
        Assert.Null(ChipStart(rt, 120));
        Assert.Equal(raw, rt.Db.RawCount);                              // ham kayıt eklenmedi / silinmedi
        Assert.Equal(manual, rt.Db.GetManualTimes().Count);
        Assert.Equal(Gun.AddMinutes(40), ChipStart(rt, 105));

        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == s.K10.Id) with { StartWindowSeconds = 10 * 60 });   // kısalt: okuma silinmez, yalnızca start sayılmaz
        Assert.Equal(1, rt.LastStartWindowChange!.Lost);
        Assert.Null(ChipStart(rt, 119));
        Assert.Equal(raw, rt.Db.RawCount);
        Assert.Equal(Gun.AddMinutes(5), ChipStart(rt, 101));

        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == s.K10.Id) with { StartWindowSeconds = 0 });   // genel değere dön (15:00)
        rt.SetStartWindow(40 * 60);                                      // genel değer uzatılır → 10K etkilenir, 5K (özel) etkilenmez
        Assert.Equal(Gun.AddMinutes(33), ChipStart(rt, 120));
        Assert.Equal(TimeSpan.FromMinutes(30), rt.Engine.StartWindowOf(s.K5.Id));
        Assert.Equal(raw, rt.Db.RawCount);
    }

    [Fact]
    public async Task Kesinlesmis_sonucta_pencere_onaysiz_degismez_onayla_degisir()
    {
        await using var s = Create();
        var rt = s.Rt;
        Read(rt, s.StartReader, 119, Gun.AddMinutes(27));
        Read(rt, s.FinishReader, 119, Gun.AddMinutes(80));
        rt.Rebuild();
        rt.RecalculateNow();
        rt.SetResultsFinal(true);
        var k10 = rt.Engine.Races.Single(r => r.Id == s.K10.Id);
        Assert.Throws<InvalidOperationException>(() => rt.SaveRace(k10 with { StartWindowSeconds = 30 * 60 }));
        Assert.Throws<InvalidOperationException>(() => rt.SetStartWindow(30 * 60));
        Assert.Equal(25 * 60, rt.Engine.Races.Single(r => r.Id == s.K10.Id).StartWindowSeconds);
        Assert.Equal(15 * 60, rt.StartWindowSeconds);
        Assert.Null(ChipStart(rt, 119));
        rt.SaveRace(k10 with { Name = "10K" });                         // pencere değişmeyen kayıt engellenmez
        rt.SaveRace(k10 with { StartWindowSeconds = 30 * 60 }, approveFinal: true);
        Assert.Equal(Gun.AddMinutes(27), ChipStart(rt, 119));
        Assert.True(rt.ResultsFinal);
    }

    [Fact]
    public void Manuel_start_dogrulamasi_mesafenin_penceresini_kullanir()
    {
        ValidationSlot[] slots = [new ValidationSlot(0, "Start", PointKind.Start, 0, null, PassSource.Missing), new ValidationSlot(1, "Finish", PointKind.Finish, 10000, null, PassSource.Missing)];
        var entry = new[] { new ManualPassEntry(0, Gun.AddMinutes(20)) };
        Assert.Contains(ManualPassValidator.Validate(slots, entry, Gun, 0, TimeSpan.FromMinutes(15)), i => i.Code == "start-window");
        Assert.DoesNotContain(ManualPassValidator.Validate(slots, entry, Gun, 0, TimeSpan.FromMinutes(30)), i => i.Code == "start-window");
    }
}
