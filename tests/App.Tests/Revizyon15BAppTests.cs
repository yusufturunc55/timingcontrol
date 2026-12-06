using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 15-B: çevrimdışı Start / TP / Finish geçiş dosyalarının sonradan içe aktarılması (özgün zamanlar korunur, mükerrer
/// kayıt ve sonuç oluşmaz, sıra fark etmez), Start / Finish yerleşiminin kalıcılığı ve reader saat senkronizasyonu durumu.
/// </summary>
public class Revizyon15BAppTests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);
    private const string Chip = "058000000777";

    private static string Line(DateTime t) => IpicoLineBuilder.BuildTagLine(0, Chip, 0, 1, t);

    private sealed record Setup(EventRuntime Rt, int RaceId, int StartReader, int TpReader, int FinishReader, int AthleteId);

    private static Setup Create(TempDir dir, string name)
    {
        var rt = TestEvents.CreateNew(dir.File(name + ".tcc"), name, DataClass.Real, new AppLog(dir.File(name + ".log")), new RuntimeOptions());
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        var finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish);
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        rt.SaveCourse(race.Id, [new(start.Id, "Start", PointKind.Start, 0), new(0, "5K", PointKind.Checkpoint, 5000), new(finish.Id, "Finish", PointKind.Finish, 10000)]);
        var k5 = rt.Engine.Points.Single(p => p.Name == "5K");
        // Start reader'ı internetsiz saha bilgisayarında: bağlanmaz (devre dışı), verisi sonradan dosyayla gelir.
        int s = rt.SaveReader(new ReaderConfig(0, "Start-Saha", "10.0.0.50", 10000, start.Id, false, ComputerName: "Saha PC 1")).Config.Id;
        int t = rt.SaveReader(new ReaderConfig(0, "5K-1", "10.0.0.51", 10000, k5.Id, false, ComputerName: "Saha PC 2")).Config.Id;
        int f = rt.SaveReader(new ReaderConfig(0, "Finish-1", "127.0.0.1", 10002, finish.Id, false)).Config.Id;
        rt.SaveAthlete(new Athlete(0, "7", Chip, "Ada", "Koş", race.Id, "TUR", "", "K", "30-34", null));
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { GunTime = Gun });
        return new Setup(rt, race.Id, s, t, f, rt.Engine.Athletes.Single(a => a.Bib == "7").Id);
    }

    private static string Write(TempDir dir, string name, params string[] lines)
    {
        string path = dir.File(name);
        File.WriteAllLines(path, lines);
        return path;
    }

    [Fact]
    public async Task Finish_once_start_sonra_iceri_aktarilinca_mat_ve_flap_hesaplanir_mukerrer_olusmaz()
    {
        using var dir = new TempDir();
        var x = Create(dir, "r15b");
        await using var rt = x.Rt;

        var fin = rt.ImportPassFile(Write(dir, "finish.txt", Line(Gun.AddMinutes(48)), Line(Gun.AddMinutes(48).AddSeconds(1))), x.FinishReader);
        rt.ImportPassFile(Write(dir, "tp.txt", Line(Gun.AddMinutes(25))), x.TpReader);
        var r1 = rt.Engine.GetResult(x.AthleteId)!;
        Assert.Equal((2, 2, 0), (fin.Lines, fin.Added, fin.Duplicates));
        Assert.Equal(new TimeSpan(0, 48, 0), r1.GunTime);   // resmi start var → Gun Time
        Assert.Null(r1.MatTime);                             // start verisi yok → boş
        Assert.Null(r1.FirstLap);                            // F.Lap start verisini bekler

        string startFile = Write(dir, "start.txt", Line(Gun.AddSeconds(20)));
        var st = rt.ImportPassFile(startFile, x.StartReader);
        var r2 = rt.Engine.GetResult(x.AthleteId)!;
        Assert.Equal(1, st.Added);
        Assert.Equal(new TimeSpan(0, 48, 0), r2.GunTime);
        Assert.Equal(new TimeSpan(0, 47, 40), r2.MatTime);
        Assert.Equal(new TimeSpan(0, 24, 40), r2.FirstLap);

        long raw = rt.Db.RawCount;
        var again = rt.ImportPassFile(startFile, x.StartReader);
        Assert.Equal((0, 1), (again.Added, again.Duplicates));
        Assert.Equal(raw, rt.Db.RawCount);
        Assert.Equal(r2.MatTime, rt.Engine.GetResult(x.AthleteId)!.MatTime);
        Assert.Equal(1, rt.Engine.GetSummary(x.RaceId).Finished);
        Assert.Equal(4, rt.Db.GetPassImports().Count);

        // Özgün satır ve reader zamanı olduğu gibi saklanır.
        var stored = rt.Db.ReadsForTag(Chip).Single(r => r.ReaderId == x.StartReader);
        Assert.Equal(Line(Gun.AddSeconds(20)), stored.RawLine);
        Assert.Equal(Gun.AddSeconds(20), stored.ReaderTime);
    }

    [Fact]
    public async Task Yeniden_acilista_ice_aktarilan_veriler_ayni_sonucu_verir()
    {
        using var dir = new TempDir();
        string path;
        int athlete;
        var x = Create(dir, "r15c");
        await using (var rt = x.Rt)
        {
            path = rt.Db.Path;
            athlete = x.AthleteId;
            rt.ImportPassFile(Write(dir, "s.txt", Line(Gun.AddSeconds(20))), x.StartReader);
            rt.ImportPassFile(Write(dir, "f.txt", Line(Gun.AddMinutes(48))), x.FinishReader);
        }
        await using var reopened = EventRuntime.Open(path, new AppLog(dir.File("log2")), new RuntimeOptions());
        Assert.Equal(new TimeSpan(0, 47, 40), reopened.Engine.GetResult(athlete)!.MatTime);
    }

    [Fact]
    public async Task Ham_okuma_csv_dosyasi_ve_tanimsiz_satirlar()
    {
        using var dir = new TempDir();
        var x = Create(dir, "r15d");
        await using var rt = x.Rt;
        // "Ham okumaları dışa aktar" biçimi: başlık + ham satır son sütunda.
        string csv = Write(dir, "ham.csv",
            "sira_no;veri_sinifi;reader;kayit_turu;chip_id;reader_tarih_saat;isaret;lrc_dogru;pc_alis_utc;ham_satir",
            $"1;GERCEK;Start-Saha;chip;{Chip};;;evet;;{Line(Gun.AddSeconds(15))}",
            "bozuk satır",
            "");
        var r = rt.ImportPassFile(csv, x.StartReader);
        Assert.Equal((3, 1, 2), (r.Lines, r.Added, r.Skipped));
        Assert.Contains(r.Warnings, w => w.Contains("chip okuması değil"));
        Assert.Equal(Gun.AddSeconds(15), rt.Engine.GetChipStart(x.AthleteId));
    }

    [Fact]
    public async Task Noktasi_olmayan_reader_ile_ice_aktarma_reddedilir()
    {
        using var dir = new TempDir();
        var x = Create(dir, "r15e");
        await using var rt = x.Rt;
        int free = rt.SaveReader(new ReaderConfig(0, "Atanmamış", "10.0.0.9", 10000, 0, false)).Config.Id;
        long raw = rt.Db.RawCount;
        Assert.Throws<ArgumentException>(() => rt.ImportPassFile(Write(dir, "x.txt", Line(Gun)), free));
        Assert.Equal(raw, rt.Db.RawCount);
    }

    [Fact]
    public async Task Ortak_hali_min_lap_ister_ve_kalici_kaydedilir()
    {
        using var dir = new TempDir();
        var x = Create(dir, "r15f");
        string path = x.Rt.Db.Path;
        await using (var rt = x.Rt)
        {
            var race = rt.Engine.Races.Single(r => r.Id == x.RaceId);
            Assert.Throws<ArgumentException>(() => rt.SaveRace(race with { Layout = StartFinishLayout.Shared }));
            rt.SaveRace(race with { Layout = StartFinishLayout.Shared, MinLapSeconds = 300 });
        }
        await using var reopened = EventRuntime.Open(path, new AppLog(dir.File("log2")), new RuntimeOptions());
        var saved = reopened.Engine.Races.Single(r => r.Id == x.RaceId);
        Assert.Equal((StartFinishLayout.Shared, 300), (saved.Layout, saved.MinLapSeconds));
    }

    [Fact]
    public void Saat_takibi_olcum_tolerans_ve_dogrulanmamis()
    {
        var tracker = new ClockSyncTracker();
        var t0 = new DateTime(2026, 12, 6, 9, 0, 0);
        // Reader 1: saat uyumlu, ağ gecikmesi 20–400 ms, araya geç gelen (birikmiş) okumalar karışmış.
        for (int i = 0; i < 20; i++) tracker.Observe(1, t0.AddSeconds(i), t0.AddSeconds(i).AddMilliseconds(20 + i * 20 + (i % 5 == 0 ? 30_000 : 0)));
        // Reader 2: reader saati 3 sn ileride.
        for (int i = 0; i < 20; i++) tracker.Observe(2, t0.AddSeconds(i + 3), t0.AddSeconds(i).AddMilliseconds(30));
        tracker.Observe(3, t0, t0); // tek örnek: yetersiz

        var s1 = ClockSyncTracker.Evaluate(1, "R1", tracker.Estimate(1), null, simulation: false);
        var s2 = ClockSyncTracker.Evaluate(2, "R2", tracker.Estimate(2), null, simulation: false);
        var s3 = ClockSyncTracker.Evaluate(3, "R3", tracker.Estimate(3), null, simulation: false);
        var s4 = ClockSyncTracker.Evaluate(4, "R4", tracker.Estimate(4), null, simulation: false);
        Assert.Equal(ClockState.Verified, s1.State);
        Assert.True(s1.Offset!.Value.Duration() < TimeSpan.FromMilliseconds(100));
        Assert.Equal(ClockState.Drift, s2.State);
        Assert.Equal(3.0, s2.Offset!.Value.TotalSeconds, 1);
        Assert.Equal(ClockState.Unverified, s3.State);
        Assert.Equal(ClockState.Unverified, s4.State);
        Assert.True(s3.NeedsWarning && s4.NeedsWarning && s2.NeedsWarning && !s1.NeedsWarning);

        var manualOk = new ClockCheck(1, 4, DateTime.UtcNow, 120, "Referans saat", "");
        var manualBad = new ClockCheck(2, 4, DateTime.UtcNow, -2500, "Referans saat", "");
        Assert.Equal(ClockState.Verified, ClockSyncTracker.Evaluate(4, "R4", tracker.Estimate(4), manualOk, false).State);
        Assert.Equal(ClockState.Drift, ClockSyncTracker.Evaluate(4, "R4", tracker.Estimate(4), manualBad, false).State);
        Assert.Equal(ClockState.Simulation, ClockSyncTracker.Evaluate(4, "R4", tracker.Estimate(4), null, true).State);
    }

    [Fact]
    public async Task Elle_saat_dogrulamasi_kaydedilir_ve_uyari_kalkar()
    {
        using var dir = new TempDir();
        var x = Create(dir, "r15g");
        string path = x.Rt.Db.Path;
        await using (var rt = x.Rt)
        {
            Assert.Equal(ClockState.Unverified, rt.GetClockStatus(x.StartReader).State);
            var import = rt.ImportPassFile(Write(dir, "s.txt", Line(Gun.AddSeconds(20))), x.StartReader);
            Assert.Contains(import.Warnings, w => w.Contains("saati doğrulanmadı"));
            rt.AddClockCheck(x.StartReader, TimeSpan.FromMilliseconds(150), "Referans saatle karşılaştırma", "Start çadırı");
            Assert.Throws<ArgumentException>(() => rt.AddClockCheck(x.StartReader, TimeSpan.FromDays(3), "x", ""));
        }
        await using var reopened = EventRuntime.Open(path, new AppLog(dir.File("log2")), new RuntimeOptions());
        var status = reopened.GetClockStatus(x.StartReader);
        Assert.Equal(ClockState.Verified, status.State);
        Assert.Equal(150, status.LastCheck!.OffsetMs);
        Assert.Equal(new TimeSpan(0, 0, 20), reopened.Engine.GetChipStart(x.AthleteId)!.Value - Gun); // zaman düzeltilmedi
    }
}
