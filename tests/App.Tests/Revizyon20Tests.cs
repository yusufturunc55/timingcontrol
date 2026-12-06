using System.Security.Cryptography;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 20-B: eski program yarış klasörünün tek işlemle açılması. EventData → mesafeler / resmi start / parkurlar, TagMap → Tag List,
/// Contestants → sporcular ve durumlar, ReaderData (alt klasörler dahil) → ham geçişler; Export / Import / TMP işlenmez; QuickExport
/// yalnızca karşılaştırma. Eski dosyalar değişmez; sonradan eklenen dosya algılanır, mükerrer oluşmaz.
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon20Tests(ITestOutputHelper output)
{
    private static readonly DateTime Gun10 = new(2026, 11, 1, 9, 0, 0), Gun5 = new(2026, 11, 1, 9, 30, 0);
    private const string C1 = "058000000101", C2 = "058000000102", C3 = "058000000103", C4 = "058000000104";

    private static string L(string chip, DateTime t, string point) => IpicoLineBuilder.BuildTagLine(1, chip, 0, 1, t) + ";" + point;

    private static string Hash(string folder) => string.Join("|", Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order()
        .Select(f => Path.GetRelativePath(folder, f) + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))));

    /// <summary>Örnek eski yarış klasörü (dosya adları farklı büyük / küçük harfle).</summary>
    private static string WriteLegacy(TempDir dir)
    {
        string f = dir.File("Eski Yaris 2026");
        Directory.CreateDirectory(Path.Combine(f, "readerdata", "Arsiv"));
        Directory.CreateDirectory(Path.Combine(f, "Export"));
        File.WriteAllLines(Path.Combine(f, "EVENTDATA.TXT"),
        [
            "'açıklama satırı",
            $"10K;1;0,0,0;True;2;Cumulative;{Gun10.Ticks};Start#5K^5000#Finish^10000",
            $"5K;1;0,0,0;True;1;Cumulative;{Gun5.Ticks};Start#Finish^5000",
            $"Bilinmez;1;0,0,0;True;1;Cumulative;0;Start#Finish",
        ]);
        File.WriteAllLines(Path.Combine(f, "EventSettings.txt"), ["'ayar", "LiveViewFilter,Finish"]);
        File.WriteAllLines(Path.Combine(f, "contestants.txt"),
        [
            "﻿'Firstname;Middlename;Lastname;Bibnumber;Lapcorrection;Affiliation;Category;Distance;Email;Phone;ExtraInfo;State",
            "Ada;Nur;Koş;1;0;TUR;FEMALE18-34;10K;;;Gender#Female^City#;Normal",
            "Can;;Yürü;2;0;Kulüp A;MALE40-44;10K;;;Gender#Male;DNF",
            "Ece;;Hız;3;0;-;-;5K;;;Gender#Female;Normal",
            "Bora;;Yok;4;0;GER;MALE;5K;;;Gender#Male;DNS",
        ]);
        File.WriteAllLines(Path.Combine(f, "TagMap.txt"), ["Num,Tag", $"1,{C1}", $"2,{C2}", $"3,{C3}", $"4,{C4}"]);
        File.WriteAllLines(Path.Combine(f, "readerdata", "Start-FSLS.txt"),
            [L(C1, Gun10.AddSeconds(30), "Start"), L(C2, Gun10.AddSeconds(40), "Start"), L(C3, Gun5.AddSeconds(10), "Start")]);
        File.WriteAllLines(Path.Combine(f, "readerdata", "5K-FSLS.txt"), [L(C1, Gun10.AddMinutes(25), "5K"), L(C2, Gun10.AddMinutes(27), "5K")]);
        File.WriteAllLines(Path.Combine(f, "readerdata", "Arsiv", "Finish-FSLS.txt"), [L(C1, Gun10.AddMinutes(50), "Finish"), L(C3, Gun5.AddMinutes(22), "Finish")]);
        File.WriteAllLines(Path.Combine(f, "readerdata", "notlar.tmp"), ["geçici"]);
        File.WriteAllLines(Path.Combine(f, "Export", "Finish-FSLS.txt"), [L(C2, Gun10.AddMinutes(49), "Finish")]); // işlenmemeli
        File.WriteAllLines(Path.Combine(f, "QuickExport.csv"), ["Pl;Bib;Name;Distance;GunTime;Result", "1;1;Ada;10K;0:50:00;0:49:30", "2;2;Can;10K;0:49:00;0:48:20"]);
        File.WriteAllText(Path.Combine(f, "bilinmeyen.dat"), "x");
        return f;
    }

    [Fact]
    public void Eski_bicim_okuyuculari_alanlari_dogru_cozer()
    {
        var problems = new List<string>();
        var d = LegacyFormats.ParseEventData(["'x", "Marathon;1;0,0,0;True;10;Cumulative;639291203972800000;Start#5K^5000#HM^21098#Finish^42195", "bozuk"], problems);
        Assert.Single(d);
        Assert.Equal(("Marathon", 42195, 4), (d[0].Name, d[0].DistanceM, d[0].Checkpoints.Count));
        Assert.Equal(new DateTime(639291203972800000), d[0].GunTime);
        Assert.Equal(new LegacyCheckpoint("HM", 21098), d[0].Checkpoints[2]);
        Assert.Single(problems);
        var c = LegacyFormats.ParseContestants(["DEJENE;;GONFA;1;0;ETH;MALE18-34;Marathon;Ethiopia;555;Gender#Male^City#^Town#;DNF"], problems)[0];
        Assert.Equal(("1", "Male", AthleteStatus.Dnf, "MALE18-34"), (c.Bib, c.Extra("Gender"), c.Status!.Value, c.Category));
        Assert.Equal(TimeSpan.Parse("2:08:45"), LegacyFormats.ParseDuration("2:08:45"));
        var q = LegacyFormats.ParseQuickExport(["﻿Pl;Bib;Name;Distance;GunTime;Result", "1;5;X;Marathon;2:08:45;2:08:43"]);
        // Revizyon 29: kayıt Pl ve ara geçiş sütunlarını da taşır (Splits sözlüğü başvuru eşitliği kullanmasın diye alanlar ayrı karşılaştırılır).
        Assert.Equal(("5", "Marathon", TimeSpan.Parse("2:08:45"), TimeSpan.Parse("2:08:43"), "1"), (q[0].Bib, q[0].Distance, q[0].GunTime, q[0].Result, q[0].Place));
        Assert.Empty(q[0].Splits);
    }

    [Fact]
    public async Task Eski_yaris_klasoru_tek_islemle_aktarilir_dosyalar_degismez()
    {
        using var dir = new TempDir();
        string legacy = WriteLegacy(dir);
        string before = Hash(legacy);
        var paths = new DataPaths(dir.File("YBT"));
        Assert.Equal([legacy], LegacyRaceFolder.FindRaceFolders(dir.Path));

        string target = paths.NewEventPath("Eski Yaris 2026", DataClass.Real);
        var report = EventRuntime.CreateFromLegacyFolder(legacy, target, new AppLog(dir.File("log.txt")), new RuntimeOptions());
        foreach (string n in report.Notes) output.WriteLine("not: " + n);
        Assert.Equal(before, Hash(legacy));                                        // eski dosyalar değişmedi
        Assert.Empty(report.Missing);
        Assert.Contains(report.Skipped, s => s.StartsWith("Export", StringComparison.Ordinal));
        Assert.Contains(report.Skipped, s => s.EndsWith("notlar.tmp", StringComparison.Ordinal));
        Assert.Contains("bilinmeyen.dat", report.Other);
        Assert.Equal(3, report.Races);
        Assert.Contains(report.Notes, n => n.StartsWith("Bilinmez", StringComparison.Ordinal) && n.Contains("StartTimeInTicks", StringComparison.Ordinal));
        Assert.Equal((7, 7, 0), (report.Passes!.Reads, report.Passes.Added, report.Passes.Duplicates)); // Export'taki dosya alınmadı
        Assert.Equal(legacy, Assert.Single(paths.ListEvents()).SourceFolder);

        await using var rt = EventRuntime.Open(target, new AppLog(dir.File("log2.txt")), new RuntimeOptions());
        Assert.Equal(legacy, rt.LegacySource);
        var k10 = rt.Engine.Races.Single(r => r.Name == "10K");
        var k5 = rt.Engine.Races.Single(r => r.Name == "5K");
        Assert.Equal((Gun10, 10000), (k10.GunTime, k10.DistanceM));
        Assert.Equal((Gun5, 5000), (k5.GunTime, k5.DistanceM));
        Assert.Null(rt.Engine.Races.Single(r => r.Name == "Bilinmez").GunTime);
        // Start ortak fiziksel nokta; Finish ana makine; 5K yalnızca 10K parkurunda.
        var c10 = rt.GetCourse(k10.Id).Points;
        var c5 = rt.GetCourse(k5.Id).Points;
        Assert.Equal(["Start", "5K", "Finish"], c10.Select(e => e.Point.Name));
        Assert.Equal(c10[0].Point.Id, c5[0].Point.Id);
        Assert.Equal(rt.MainFinish!.Id, c5[^1].Point.Id);
        Assert.Equal(5000, c10[1].DistanceM);
        Assert.All(rt.Readers, r => Assert.False(r.Config.Enabled));              // dosya reader'ları bağlantısız

        Athlete A(string bib) => rt.Engine.Athletes.Single(a => a.Bib == bib);
        Assert.Equal(("Ada Nur", "Koş", C1, "TUR", "", "Female", "FEMALE18-34", k10.Id), (A("1").FirstName, A("1").LastName, A("1").ChipId, A("1").Country, A("1").Club, A("1").Gender, A("1").AgeCategory, A("1").RaceId));
        Assert.Equal(("", "Kulüp A"), (A("2").Country, A("2").Club));
        Assert.Equal(AthleteStatus.Dnf, A("2").StatusOverride);
        Assert.Equal(AthleteStatus.Dns, A("4").StatusOverride);
        Assert.Null(A("1").StatusOverride);

        var r1 = rt.Engine.GetResult(A("1").Id)!;
        Assert.Equal(TimeSpan.FromMinutes(50), r1.GunTime);
        Assert.Equal(TimeSpan.FromMinutes(50) - TimeSpan.FromSeconds(30), r1.MatTime);
        Assert.Equal(TimeSpan.FromMinutes(25) - TimeSpan.FromSeconds(30), r1.FirstLap);
        Assert.Equal(1, r1.OverallRank);
        Assert.Equal(TimeSpan.FromMinutes(22), rt.Engine.GetResult(A("3").Id)!.GunTime);
        var r2 = rt.Engine.GetResult(A("2").Id)!;
        Assert.Null(r2.GunTime);                                                    // Finish yok: sahte sonuç yok
        Assert.Equal(AthleteStatus.Dnf, r2.Status);
        // QuickExport karşılaştırması: #1 aynı, #2 YBT'de yok (Finish okuması yok).
        Assert.Equal((2, 1, 1, 0, 1), (report.Comparison!.OldRows, report.Comparison.Compared, report.Comparison.GunSame, report.Comparison.GunDifferent, report.Comparison.MissingHere));

        // Sonradan eklenen dosya algılanır, onayla işlenir, mükerrer oluşmaz.
        Assert.Empty(rt.FindNewLegacyReaderFiles());
        string added = Path.Combine(legacy, "readerdata", "Finish-2.txt");
        File.WriteAllLines(added, [L(C2, Gun10.AddMinutes(52), "Finish"), L(C1, Gun10.AddMinutes(50), "Finish")]);
        Assert.Equal([added], rt.FindNewLegacyReaderFiles());
        long raw = rt.Db.RawCount;
        var more = rt.ImportNewLegacyReaderFiles(rt.FindNewLegacyReaderFiles());
        Assert.Equal((1, 1), (more.Added, more.Duplicates));
        Assert.Equal(raw + 1, rt.Db.RawCount);
        Assert.Empty(rt.FindNewLegacyReaderFiles());
        Assert.Equal(AthleteStatus.Dnf, rt.Engine.GetResult(A("2").Id)!.Status);   // eski durum korunur
    }

    [Fact]
    public async Task Elle_duzeltme_sonraki_acilista_korunur()
    {
        using var dir = new TempDir();
        string legacy = WriteLegacy(dir);
        string target = dir.File("y.tcc");
        EventRuntime.CreateFromLegacyFolder(legacy, target, new AppLog(dir.File("log.txt")), new RuntimeOptions());
        await using (var rt = EventRuntime.Open(target, new AppLog(dir.File("log.txt")), new RuntimeOptions()))
        {
            var a = rt.Engine.Athletes.Single(x => x.Bib == "3");
            rt.SaveAthlete(a with { FirstName = "Düzeltilmiş" });
        }
        await using (var rt = EventRuntime.Open(target, new AppLog(dir.File("log.txt")), new RuntimeOptions()))
        {
            Assert.Equal("Düzeltilmiş", rt.Engine.Athletes.Single(x => x.Bib == "3").FirstName);
            Assert.Empty(rt.FindNewLegacyReaderFiles());
        }
    }

    // ---------------- gerçek yarış klasörü (İstanbul Maratonu 2026; depoda değil) ----------------

    private static string? RealRace()
    {
        string? dir = Environment.GetEnvironmentVariable("YBT_LEGACY_DIR");
        dir ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "istanbul marathon 2026");
        return LegacyRaceFolder.IsRaceFolder(dir) ? dir : null;
    }

    [Fact]
    public async Task Gercek_eski_yaris_klasoru_acilir_eski_sonuclarla_karsilastirilir()
    {
        if (RealRace() is not { } real) return;
        using var dir = new TempDir();
        string before = Hash(real);
        string target = dir.File("gercek.tcc");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var report = EventRuntime.CreateFromLegacyFolder(real, target, new AppLog(dir.File("log.txt")), new RuntimeOptions());
        output.WriteLine($"Aktarım {watch.Elapsed.TotalSeconds:0.0} sn. Mesafe {report.Races}, nokta {report.Points}, sporcu {report.Athletes}, chip {report.Chips}, durum {report.StatusSet}.");
        output.WriteLine("Bulunan: " + string.Join(", ", report.Found) + " | Eksik: " + string.Join(", ", report.Missing));
        output.WriteLine("İşlenmeyen: " + string.Join(", ", report.Skipped) + " | Diğer: " + string.Join(", ", report.Other));
        foreach (string n in report.Notes) output.WriteLine("not: " + n);
        var p = report.Passes!;
        output.WriteLine($"Geçiş: dosya {p.Files.Select(f => f.FileName).Distinct().Count()}, okuma {p.Reads:N0}, eklenen {p.Added:N0}, mükerrer {p.Duplicates:N0}, bilinmeyen {p.Unknown:N0}");
        foreach (var f in p.Files) output.WriteLine($"  {f.FileName} [{f.PointName}] {f.Reads:N0} / +{f.Added:N0} / mük {f.Duplicates:N0} {f.Problem}");
        foreach (string u in p.UnmatchedPoints) output.WriteLine("  eşleşmeyen: " + u);
        var cmp = report.Comparison!;
        output.WriteLine($"QuickExport: {cmp.OldRows} satır, karşılaştırılan {cmp.Compared}, Gun aynı {cmp.GunSame}, farklı {cmp.GunDifferent}, Mat aynı {cmp.MatSame}, farklı {cmp.MatDifferent}, YBT'de yok {cmp.MissingHere}, fazla {cmp.ExtraHere}");
        foreach (string e in cmp.Examples) output.WriteLine("  " + e);
        Assert.Equal(before, Hash(real));                                           // eski dosyalar değişmedi
        Assert.Empty(report.Missing);
        Assert.Contains(report.Skipped, s => s.StartsWith("Export", StringComparison.Ordinal));
        Assert.Contains(report.Skipped, s => s.StartsWith("Import", StringComparison.Ordinal));
        Assert.True(report.Athletes > 20000);
        Assert.True(cmp.Compared > 2000 && cmp.GunSame >= cmp.Compared * 0.95, $"Gun Time uyumu {cmp.GunSame}/{cmp.Compared}");

        await using var rt = EventRuntime.Open(target, new AppLog(dir.File("log2.txt")), new RuntimeOptions());
        var marathon = rt.Engine.Races.Single(r => r.Name == "Marathon");
        Assert.Equal((new DateTime(639291203972800000), 42195), (marathon.GunTime, marathon.DistanceM));
        Assert.Equal(["Start", "5K", "10K", "15K", "20K", "HM", "25K", "TP", "30K", "35K", "40K", "Finish"], rt.GetCourse(marathon.Id).Points.Select(e => e.Point.Name));
        Assert.Empty(rt.FindNewLegacyReaderFiles());
        int dnf = rt.Engine.Athletes.Count(a => a.StatusOverride == AthleteStatus.Dnf);
        Assert.Equal(613, dnf);
    }
}
