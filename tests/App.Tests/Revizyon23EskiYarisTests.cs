using System.Security.Cryptography;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 22 / 23: eski program yarış klasörünün farklı ReaderData biçimleriyle açılması. Gerçek yarışın YAPISINA benzeyen SENTETİK veri
/// (gerçek ad / göğüs no / chip yok): nokta adı yazılmamış ortak START-FINISH dosyası (iki reader), ;CP1 / ;CP2 / ;CP3 etiketli
/// RemoteStations, RemoteStations okumalarının ham seri port kopyası (ttyS0), ManualTags biçimi, "Unused" grubu, metresiz parkur.
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon23EskiYarisTests(ITestOutputHelper output)
{
    internal static readonly DateTime Day = new(2026, 5, 3);
    private static readonly DateTime G5 = Day.Add(new TimeSpan(8, 0, 57));
    private static readonly DateTime G10 = Day.Add(new TimeSpan(9, 15, 32));
    private const string A = "058000000a01";  // 10K
    private const string B = "058000000b02";  // 5K
    private const string C = "058000000c03";  // Unused grubu
    private const string D = "058000000d04";  // 10K, yalnızca start

    private static DateTime T(int h, int m, int s) => Day.Add(new TimeSpan(h, m, s));

    private static string R(byte reader, string chip, DateTime t, byte counter = 1) => IpicoLineBuilder.BuildTagLine(reader, chip, 0, counter, t);

    private static RuntimeOptions Quiet => new() { FolderServices = false };

    private static readonly string[] Roots = ["EventData.txt", "Contestants.txt", "TagMap.txt", "EventSettings.txt"];

    private static string RootHash(string folder) => string.Join("|", Roots.Select(n => Path.Combine(folder, n)).Where(File.Exists)
        .Select(f => Path.GetFileName(f) + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))));

    /// <summary>Eski program klasörü. <paramref name="withStartFinish"/> false: ortak halı ve kopya dosyaları yok (yükseltme testi için).</summary>
    internal static void WriteLegacy(string legacy, bool withStartFinish = true)
    {
        string rd = Path.Combine(legacy, "ReaderData");
        Directory.CreateDirectory(rd);
        File.WriteAllLines(Path.Combine(legacy, "EventData.txt"),
        [
            "'Distance;Status;Mintime,Maxtime,Lapdistance;StartMats;NoLaps;LapTimeType;StartTimeInTicks;CheckPoints",
            "Unused;1;0,0,0;False;1;Cumulative;0;Finish",
            $"10K;1;0,0,0;True;1;Cumulative;{G10.Ticks};Start#CP1#CP2#Finish",
            $"5K;1;0,0,0;True;1;Cumulative;{G5.Ticks};Start#CP1#CP3#Finish",
        ]);
        File.WriteAllLines(Path.Combine(legacy, "Contestants.txt"),
        [
            "'Firstname;Middlename;Lastname;Bibnumber;Lapcorrection;Affiliation;Category;Distance;Email;Phone;ExtraInfo;State",
            "Ada;;Bir;1;0;TUR;M;10K;;;Gender#Male;Normal",
            "Ece;;İki;2;0;TUR;F;5K;;;Gender#Female;Normal",
            "Can;;Üç;3;0;TUR;M;Unused;;;Gender#Male;Normal",
            "Deniz;;Dört;4;0;TUR;F;10K;;;Gender#Female;Normal",
        ]);
        File.WriteAllLines(Path.Combine(legacy, "TagMap.txt"), ["Num,Tag", $"1,{A}", $"2,{B}", $"3,{C}", $"4,{D}"]);
        File.WriteAllLines(Path.Combine(legacy, "EventSettings.txt"), ["EventWebID,0", "TagLocation,0"]);
        File.WriteAllLines(Path.Combine(rd, "RemoteStations.txt"),
        [
            R(1, A, T(9, 31, 7)) + ";CP1",
            R(2, A, T(10, 5, 30)) + ";CP2",
            R(1, B, T(8, 19, 32)) + ";CP3",
            R(2, A, T(9, 50, 0)) + ";CP3",          // 10K sporcusunun CP3 okuması: parkurunda yok → atanamaz
        ]);
        if (withStartFinish)
        {
            File.WriteAllLines(Path.Combine(rd, "START-FINISH.txt"),
            [
                R(1, A, T(8, 2, 0)),                 // 10K resmi startından önce (5K startı sırasında) — sayılmaz
                R(1, A, T(9, 16, 59)), R(2, A, T(9, 16, 59)),
                R(1, A, T(10, 26, 8)),
                R(1, B, T(8, 0, 59)),
                R(1, B, T(8, 22, 0)), R(2, B, T(8, 22, 0)),
                R(1, D, T(9, 16, 10)),
                R(1, C, T(8, 10, 0)),
            ]);
            File.WriteAllLines(Path.Combine(rd, "ttyS0.log.txt"),
            [
                R(1, A, T(9, 31, 7), counter: 9),    // RemoteStations CP1 okumasının ham kopyası (farklı sayaç baytı)
                R(1, B, T(8, 19, 32), counter: 9),   // CP3 kopyası
                R(1, A, T(9, 40, 0), counter: 9),    // hiçbir noktada karşılığı yok → atanamaz
            ]);
            File.WriteAllLines(Path.Combine(rd, "ManualTags.txt"), [$"aa99{A}qqqq2605031022573fqq"]);
        }
        foreach (string f in Directory.GetFiles(legacy, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(-5));
    }

    [Fact]
    public void ManualTags_bicimi_taninir()
    {
        Assert.True(LegacyManualTag.TryParse("aa9905800371b0efqqqq2605031022573fqq", out string tag, out var time));
        Assert.Equal("05800371b0ef", tag);
        Assert.Equal(new DateTime(2026, 5, 3, 10, 22, 57, 630), time);
        Assert.False(LegacyManualTag.TryParse(R(1, A, T(9, 0, 0)), out _, out _));
    }

    [Fact]
    public async Task Eski_klasor_farkli_ReaderData_bicimleriyle_dogru_islenir()
    {
        using var dir = new TempDir();
        string legacy = dir.File("YBT\\Eski Etap");
        WriteLegacy(legacy);
        string rootsBefore = RootHash(legacy);
        string db = Path.Combine(legacy, RaceFolder.DbFileName);
        var report = EventRuntime.CreateFromLegacyFolder(legacy, db, new AppLog(dir.File("l.log")), Quiet);
        foreach (string n in report.Notes) output.WriteLine(n);
        var s = report.Scan!;
        output.WriteLine($"satır {s.Lines}, eklenen {s.Added}, mükerrer {s.Duplicates}, atanamayan {s.Unassigned}, okunmayan {s.Skipped}, ManualTags {s.Manual}, kopya {s.Copies}");

        // Satır sayıları: 1 ManualTags + 4 RemoteStations + 9 START-FINISH + 3 ttyS0 = 17 = 12 eklenen + 2 ham kopya + 3 atanamayan.
        Assert.Equal(17, s.Lines);
        Assert.Equal(12, s.Added);
        Assert.Equal(2, s.Duplicates);
        Assert.Equal(2, s.Copies);
        Assert.Equal(3, s.Unassigned);
        Assert.Equal(1, s.Manual);
        Assert.True(s.Consistent);
        Assert.Empty(s.Unsupported);                                               // ManualTags artık "IPICO verisi yok" sayılmıyor
        Assert.Empty(report.Other);                                                // YBT.db / -wal / -shm tanınmayan değil
        Assert.Equal(rootsBefore, RootHash(legacy));                               // özgün kök dosyalar değişmedi

        await using (var rt = EventRuntime.Open(db, new AppLog(dir.File("o.log")), new RuntimeOptions()))
        {
            await Task.Delay(1500);
            await rt.WaitReaderDataIdleAsync(TimeSpan.FromSeconds(10));
            Assert.DoesNotContain(rt.Engine.Races, r => r.Name == "Unused");       // Unused gerçek mesafe değil
            Assert.Equal(2, rt.Engine.Races.Count);
            Assert.All(rt.Engine.Races, r => Assert.Equal(StartFinishLayout.Shared, r.Layout));   // içerikle doğrulandı
            var by = rt.Engine.Athletes.ToDictionary(a => a.Bib);
            Assert.Equal(4, by.Count);                                             // Unused sporcusu kaybolmadı
            Assert.Equal(Race.Unassigned, by["3"].RaceId);

            var ra = rt.Engine.GetResult(by["1"].Id)!;
            Assert.Equal(T(10, 26, 8) - G10, ra.GunTime);                          // finish = CP1'den sonraki geçiş
            Assert.Equal(T(10, 26, 8) - T(9, 16, 59), ra.MatTime);                 // start = resmi starttan sonraki ilk geçiş (08:02 sayılmadı)
            var rb = rt.Engine.GetResult(by["2"].Id)!;
            Assert.Equal(T(8, 22, 0) - G5, rb.GunTime);
            Assert.Equal(T(8, 22, 0) - T(8, 0, 59), rb.MatTime);
            Assert.Null(rt.Engine.GetResult(by["4"].Id)!.GunTime);                 // yalnızca start: derece üretilmez

            // Reader kayıtları: kaynak dosya + IPICO reader başına bir (bağlantısız, kapalı, doğrulanmamış adres); mükerrer yok.
            var src = rt.Readers.Select(r => r.Config).Where(c => c.DeviceId?.StartsWith(EventRuntime.SourceReaderPrefix) == true).ToList();
            foreach (var c in src) output.WriteLine($"{c.Name} | {c.DeviceId} | {c.Host}");
            Assert.Equal(src.Count, src.Select(c => (c.PointId, c.DeviceId)).Distinct().Count());
            Assert.Contains(src, c => c.DeviceId!.EndsWith("START-FINISH.txt#R01"));
            Assert.Contains(src, c => c.DeviceId!.EndsWith("START-FINISH.txt#R02"));
            Assert.All(rt.Readers, r => Assert.False(r.Config.Enabled));
            Assert.All(rt.Readers, r => Assert.True(EventRuntime.IsFileReader(r.Config)));
            Assert.All(rt.Readers, r => Assert.Equal(ConnectionState.Disconnected, r.State));
            rt.Connect(src[0].Id);                                                  // geçmiş bilgilerle bağlantı kurulmaz
            Assert.Equal(ConnectionState.Disconnected, rt.Readers.First(r => r.Config.Id == src[0].Id).State);
            Assert.True(rt.Readers.Single(r => r.Config.DeviceId!.EndsWith("START-FINISH.txt#R01")).TagReads >= 6);

            var open = rt.GetUnassignedReads();
            Assert.Equal(3, open.Count);
            Assert.Contains(open, u => u.Reason.Contains("ManualTags"));
            Assert.Contains(open, u => u.PointName == "CP3");
            Assert.Contains(open, u => u.Source.EndsWith("ttyS0.log.txt") && u.ReaderTime == T(9, 40, 0));
            Assert.Equal(12, rt.Db.RawCount);                                      // açılış taraması mükerrer eklemedi
        }
        Assert.Equal(rootsBefore, RootHash(legacy));                               // klasör servisleri de özgünlerin üzerine yazmadı
    }

    [Fact]
    public void Ortak_hali_icerikle_dogrulanmazsa_mesafe_degismez_okumalar_atanamaz()
    {
        using var dir = new TempDir();
        string legacy = dir.File("YBT\\Ayri");
        WriteLegacy(legacy);
        // Ad ortak halıyı gösteriyor ama içerik göstermiyor: her sporcu tek kez (aynı reader start ve finish anında okumuyor).
        File.WriteAllLines(Path.Combine(legacy, "ReaderData", "START-FINISH.txt"), [R(1, A, T(9, 16, 59)), R(2, B, T(8, 22, 0))]);
        File.SetLastWriteTimeUtc(Path.Combine(legacy, "ReaderData", "START-FINISH.txt"), DateTime.UtcNow.AddMinutes(-5));
        string db = Path.Combine(legacy, RaceFolder.DbFileName);
        var report = EventRuntime.CreateFromLegacyFolder(legacy, db, new AppLog(dir.File("l.log")), Quiet);
        Assert.Contains(report.Notes, n => n.Contains("doğrulamadı"));
        using var check = EventDatabase.Open(db);
        Assert.All(check.GetRaces(), r => Assert.Equal(StartFinishLayout.Separate, r.Layout));
        Assert.Contains(check.GetUnassigned(), u => u.Reason.Contains("ayrı lokasyon"));
    }

    [Fact]
    public async Task Daha_once_donusturulmus_eski_yaris_acilinca_yedeklenip_yeni_kurallarla_yeniden_islenir()
    {
        using var dir = new TempDir();
        string legacy = dir.File("YBT\\Eski Etap");
        WriteLegacy(legacy, withStartFinish: false);
        string db = Path.Combine(legacy, RaceFolder.DbFileName);
        EventRuntime.CreateFromLegacyFolder(legacy, db, new AppLog(dir.File("l.log")), Quiet);
        string originalEventData = File.ReadAllText(Path.Combine(legacy, "EventData.txt"));

        // 0.8.2 durumunu oluştur: Unused mesafesi, nokta adı yok diye atanamayan START-FINISH okumaları, okunmamış ManualTags,
        // veritabanından yeniden yazılmış kök dosya, kaynak reader kuralı ve Revizyon 23 işareti yok. Bir de elle düzeltme.
        string rd = Path.Combine(legacy, "ReaderData");
        string[] sf = [R(1, A, T(9, 16, 59)), R(1, A, T(10, 26, 8)), R(1, B, T(8, 0, 59)), R(1, B, T(8, 22, 0))];
        File.WriteAllLines(Path.Combine(rd, "START-FINISH.txt"), sf);
        File.WriteAllLines(Path.Combine(rd, "ManualTags.txt"), [$"aa99{A}qqqq2605031022573fqq"]);
        foreach (string f in Directory.GetFiles(rd)) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(-5));
        await using (var old = EventRuntime.Open(db, new AppLog(dir.File("x.log")), Quiet))
        {
            old.Db.SetSetting(EventRuntime.LegacyR23Key, "0");
            old.Db.SetSetting(EventRuntime.LegacySourceReadersKey, "");
            old.Db.SetSetting(EventRuntime.LegacyOriginalFilesKey, "");
            var unused = old.SaveRace(new Race(0, "Unused", 9, 0, 1, null, 0));
            old.AssignRace([old.Engine.FindByBib("3")!.Id], unused.Id);
            old.AddManualTime("4", old.MainFinish!.Id, T(10, 40, 0), "elle girilen finish");
            var nowUtc = DateTime.UtcNow;
            old.Db.AddUnassignedBatch([.. sf.Select(l => new UnassignedRead(0, l, "", "", IpicoLineParser.Parse(l).Tag!.TagId, IpicoLineParser.Parse(l).Tag!.ReaderTime,
                "ReaderData\\START-FINISH.txt", "satırda ölçüm noktası adı yok", nowUtc, false))]);
            foreach (string f in Directory.GetFiles(rd))
            {
                var info = new FileInfo(f);
                bool manual = info.Name == "ManualTags.txt";
                old.Db.AddReaderFile(new ReaderFileRecord(0, RaceFolder.Relative(legacy, f), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))), info.Length,
                    info.LastWriteTimeUtc.Ticks, nowUtc, File.ReadAllLines(f).Length, 0, 0, 0, manual ? 0 : sf.Length, ""));
            }
        }
        File.WriteAllText(Path.Combine(legacy, "EventData.txt"), "YBT tarafından yazılmış hali");
        using (var before = EventDatabase.Open(db)) Assert.Equal(5, before.CountUnassigned());   // 4 START-FINISH + 1 CP3 (10K sporcusu)

        await using (var rt = EventRuntime.Open(db, new AppLog(dir.File("o.log")), Quiet))
        {
            var up = rt.LastLegacyUpgrade;
            Assert.NotNull(up);
            foreach (string n in up!.Notes) output.WriteLine(n);
            Assert.True(File.Exists(up.BackupPath));
            Assert.Equal(5, up.UnassignedBefore);
            Assert.Equal(2, up.UnassignedAfter);                                   // ManualTags (noktası doğrulanmadı) + 10K sporcusunun CP3 okuması
            Assert.Equal(4, up.Resolved);
            Assert.Equal(originalEventData, File.ReadAllText(Path.Combine(legacy, "EventData.txt")));   // özgün geri kondu
            Assert.DoesNotContain(rt.Engine.Races, r => r.Name == "Unused");
            Assert.Equal(Race.Unassigned, rt.Engine.FindByBib("3")!.RaceId);       // sporcu silinmedi
            Assert.Equal(4, rt.Engine.AthleteCount);
            Assert.All(rt.Engine.Races, r => Assert.Equal(StartFinishLayout.Shared, r.Layout));
            var a = rt.Engine.FindByBib("1")!;
            Assert.Equal(T(10, 26, 8) - G10, rt.Engine.GetResult(a.Id)!.GunTime);
            Assert.Equal(T(10, 40, 0) - G10, rt.Engine.GetResult(rt.Engine.FindByBib("4")!.Id)!.GunTime);   // elle düzeltme korundu
            Assert.Single(rt.Db.GetManualTimes());
        }
        int backups = Directory.GetFiles(Path.Combine(legacy, RaceFolder.BackupDir), "*", SearchOption.AllDirectories).Length;
        await using (var again = EventRuntime.Open(db, new AppLog(dir.File("o2.log")), Quiet))
        {
            Assert.Null(again.LastLegacyUpgrade);                                  // bir kez yapılır
            Assert.Equal(2, again.Db.CountUnassigned());
        }
        Assert.Equal(backups, Directory.GetFiles(Path.Combine(legacy, RaceFolder.BackupDir), "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void Nokta_adi_satirda_olan_FSLS_dosyalari_eskisi_gibi_islenir()
    {
        using var dir = new TempDir();
        string legacy = dir.File("YBT\\FSLS");
        Directory.CreateDirectory(Path.Combine(legacy, "ReaderData"));
        File.WriteAllLines(Path.Combine(legacy, "EventData.txt"), [$"10K;1;0,0,0;True;1;Cumulative;{G10.Ticks};Start#CP1#Finish"]);
        File.WriteAllLines(Path.Combine(legacy, "Contestants.txt"), ["'Firstname;Middlename;Lastname;Bibnumber;Lapcorrection;Affiliation;Category;Distance;Email;Phone;ExtraInfo;State",
            "Ada;;Bir;1;0;TUR;M;10K;;;;Normal"]);
        File.WriteAllLines(Path.Combine(legacy, "TagMap.txt"), ["Num,Tag", $"1,{A}"]);
        File.WriteAllLines(Path.Combine(legacy, "ReaderData", "Start-FSLS-1.txt"), [R(1, A, T(9, 16, 0)) + ";Start;10K"]);
        File.WriteAllLines(Path.Combine(legacy, "ReaderData", "Finish-FSLS-10K-1.txt"), [R(2, A, T(10, 20, 0)) + ";Finish;10K"]);
        foreach (string f in Directory.GetFiles(legacy, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(-5));
        string db = Path.Combine(legacy, RaceFolder.DbFileName);
        var report = EventRuntime.CreateFromLegacyFolder(legacy, db, new AppLog(dir.File("l.log")), Quiet);
        Assert.Equal(2, report.Scan!.Added);
        Assert.Equal(0, report.Scan.Unassigned);
        using var check = EventDatabase.Open(db);
        Assert.All(check.GetRaces(), r => Assert.Equal(StartFinishLayout.Separate, r.Layout));   // ayrı lokasyon değişmedi
    }
}
