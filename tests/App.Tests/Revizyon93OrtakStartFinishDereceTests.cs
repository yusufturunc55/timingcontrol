using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 93: ortak START / FINISH (aynı fiziksel nokta ve reader) kullanan mesafelerde ara derece tahmini. Kök neden: parkur metreleri
/// FİZİKSEL nokta kimliğiyle okunuyordu; ortak halıda START yuvası Finish noktası olduğundan START 0 m yerine FINISH metresini alıyordu
/// ("Metre sırası hatalı (Finish 10000 m, 4K 4000 m, Finish 10000 m)"). Artık yuva ROLÜ esas: START = 0 m, FINISH = mesafe.
/// SENTETİK yarışlar (5K, 10K, yarı maraton, maraton); gerçek yarış verisi yok.
/// </summary>
public sealed class Revizyon93OrtakStartFinishDereceTests(ITestOutputHelper output)
{
    private static readonly DateTime Gun = new(2026, 12, 15, 9, 0, 0);
    private long _seq;

    private static string Chip(int n) => "0581" + n.ToString("D8");

    private RawRead Raw(int readerId, string chip, DateTime at)
    {
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, at));
        return new RawRead(readerId, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, Interlocked.Increment(ref _seq));
    }

    /// <summary>Beklenen tahmin = önceki + (sonraki − önceki) × (M − önceki M) / (sonraki M − önceki M) — motorla aynı ondalık aritmetik.</summary>
    private static DateTime Expected(DateTime a, double am, DateTime b, double bm, double m) =>
        new(a.Ticks + (long)Math.Round((decimal)(b.Ticks - a.Ticks) * (decimal)(m - am) / (decimal)(bm - am), MidpointRounding.AwayFromZero), a.Kind);

    [Theory]
    [InlineData("5K", 5000, new double[] { 2000 })]
    [InlineData("10K", 10000, new double[] { 4000 })]
    [InlineData("21K", 21097.5, new double[] { 5000, 15000 })]
    [InlineData("42K", 42195, new double[] { 10000, 30000 })]
    public async Task Ortak_start_finishte_ara_derece_START_0_m_ve_FINISH_mesafesiyle_hesaplanir(string name, double length, double[] tps)
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "Revizyon 93 " + name, DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions { FolderServices = false });
        rt.SetCooldown(1);   // ortak halıda start ve finish ayrı geçiş
        var race = rt.SaveRace(new Race(0, name, 0, length, 1, null, 600));
        var main = rt.MainFinish!;
        rt.SaveCourse(race.Id, [.. tps.Select(m => new CourseEditItem(0, $"{m / 1000:0.#}K", PointKind.Checkpoint, m)), new CourseEditItem(main.Id, main.Name, PointKind.Finish, length)]);
        rt.SetSharedStartFinish(race.Id, true);
        race = rt.Engine.Races.Single(r => r.Id == race.Id);
        var tpPoints = tps.Select(m => rt.Engine.Points.Single(p => p.Name == $"{m / 1000:0.#}K")).ToList();
        int port = 14000;
        int mat = rt.SaveReader(new ReaderConfig(0, "Ortak halı", "127.0.0.1", port++, main.Id, true)).Config.Id;
        var tpReaders = tpPoints.Select(p => rt.SaveReader(new ReaderConfig(0, p.Name, "127.0.0.1", port++, p.Id, true)).Config.Id).ToList();
        rt.ImportAthletes([.. Enumerable.Range(1, 5).Select(i => new ImportedAthlete(i.ToString(), Chip(i), "Ad" + i, "Soyad", name, "TUR", "", "E", "30-34"))]);
        rt.SetGun(race.Id, Gun, "test");

        // Herkes ortak halıdan start ve finish; son TP'yi yalnızca 1 ve 2 numara geçti, öncekileri herkes (en yakın geçerli nokta testi).
        var reads = new List<RawRead>();
        var start = new Dictionary<int, DateTime>();
        var finish = new Dictionary<int, DateTime>();
        var tpTime = new Dictionary<(int, int), DateTime>();
        for (int i = 1; i <= 5; i++)
        {
            double pace = 0.3 + i * 0.01;   // sn / m
            start[i] = Gun.AddSeconds(10 + i).AddMilliseconds(250);
            finish[i] = start[i].AddSeconds(length * pace).AddMilliseconds(130 * i);
            reads.Add(Raw(mat, Chip(i), start[i]));
            for (int k = 0; k < tps.Length; k++)
            {
                if (k == tps.Length - 1 && i > 2) continue;
                tpTime[(i, k)] = start[i].AddSeconds(tps[k] * pace);
                reads.Add(Raw(tpReaders[k], Chip(i), tpTime[(i, k)]));
            }
            reads.Add(Raw(mat, Chip(i), finish[i]));
        }
        rt.Db.AppendReads(reads);
        rt.Rebuild();
        long raw = rt.Db.StreamTagReads((_, _, _) => { });
        var before = rt.Engine.Athletes.ToDictionary(a => a.Id, a => (rt.Engine.GetResult(a.Id)!.GunTime, rt.Engine.GetResult(a.Id)!.MatTime, rt.Engine.GetResult(a.Id)!.FinishTime));
        Assert.All(before.Values, v => Assert.NotNull(v.FinishTime));

        // Sporcunun parkur satırları: START 0 m, FINISH mesafenin uzunluğu (Bireysel Manuel Derece ve hız denetimi bunları kullanır).
        var sheet = rt.GetManualSheet("3", out string err)!;
        Assert.True(sheet is not null, err);
        Assert.Equal((PointKind.Start, 0d), (sheet.Rows[0].Role, sheet.Rows[0].Metres));
        Assert.Equal((PointKind.Finish, length), (sheet.Rows[^1].Role, sheet.Rows[^1].Metres));
        var a3 = rt.Engine.Athletes.Single(a => a.Bib == "3");
        var slots = rt.RealSlotsOf(a3);
        Assert.Equal([0d, .. tps, length], slots.Select(s => s.Metres));
        Assert.Equal([0d, .. tps, length], rt.Assistant.SlotsOf(a3).Select(s => s.Metres));

        // Toplu Derece: son TP için 3, 4, 5 numara hesaplanabilir; hata metni yok.
        int last = tps.Length - 1;
        var req = new BatchRequest(race.Id, tpPoints[last].Id, "", "", null, null, "Revizyon 93 testi");
        rt.SaveAwardRules(new AwardRules(race.Id, 0, 0, 0, 0, 0, 0));
        var preview = rt.Batch.Analyze(req);
        Assert.Null(preview.AnalysisError);
        Assert.Equal(3, preview.Computable);
        Assert.DoesNotContain(preview.Rows, r => r.Note.Contains("Metre sırası", StringComparison.Ordinal));
        foreach (var row in preview.Rows)
        {
            int i = int.Parse(row.Athlete.Bib, System.Globalization.CultureInfo.InvariantCulture);
            // Tek TP: START → FINISH (4K = START + (FINISH − START) × 4000 / 10000); daha yakın gerçek TP varsa ondan FINISH'e.
            // (IPICO satırı saati 1/100 sn ile taşır: dayanak zamanları motorun kaydettiği reader zamanlarıdır.)
            var (a, am) = last == 0 ? (start[i], 0d) : (tpTime[(i, last - 1)], tps[last - 1]);
            var prev = row.Prev!.Value;
            var next = row.Next!.Value;
            Assert.Equal((last == 0 ? PointKind.Start : PointKind.Checkpoint, am), (prev.Kind, prev.Metres));
            Assert.Equal((PointKind.Finish, length), (next.Kind, next.Metres));
            Assert.True(Math.Abs((prev.Real!.Value - a).TotalMilliseconds) < 10 && Math.Abs((next.Real!.Value - finish[i]).TotalMilliseconds) < 10);
            Assert.Equal(Expected(prev.Real.Value, am, next.Real.Value, length, tps[last]), row.Estimate);
        }

        // Uygulama: tahmin kaydedilir (turuncu "~"), gerçek START / FINISH / Gun / Mat ve ham okumalar değişmez.
        var applied = rt.Batch.Apply(req, preview);
        Assert.True(applied.Applied, applied.Message);
        Assert.Equal(3, applied.Added);
        Assert.Equal(3, rt.Db.GetEstimates(activeOnly: true).Count(e => e.PointId == tpPoints[last].Id));
        Assert.Equal(raw, rt.Db.StreamTagReads((_, _, _) => { }));
        foreach (var (id, v) in before)
        {
            var r = rt.Engine.GetResult(id)!;
            Assert.Equal(v, (r.GunTime, r.MatTime, r.FinishTime));
        }
    }

    [Fact]
    public async Task Ortak_halida_START_okumasi_yoksa_tahmin_uydurulmaz_ve_odul_korumasi_surer()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "Revizyon 93 koruma", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions { FolderServices = false });
        rt.SetCooldown(1);
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 600));
        var main = rt.MainFinish!;
        rt.SaveCourse(race.Id, [new CourseEditItem(0, "4K", PointKind.Checkpoint, 4000), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 10000)]);
        rt.SetSharedStartFinish(race.Id, true);
        var p4 = rt.Engine.Points.Single(p => p.Name == "4K");
        int mat = rt.SaveReader(new ReaderConfig(0, "Ortak halı", "127.0.0.1", 14100, main.Id, true)).Config.Id;
        rt.ImportAthletes([.. Enumerable.Range(1, 3).Select(i => new ImportedAthlete(i.ToString(), Chip(i), "Ad" + i, "Soyad", "10K", "TUR", "", "E", "30-34"))]);
        rt.SetGun(race.Id, Gun, "test");
        // 1 numara start halısında okunmadı (yalnızca finish); 2 ve 3 start + finish.
        rt.Db.AppendReads([
            Raw(mat, Chip(1), Gun.AddMinutes(40)),
            Raw(mat, Chip(2), Gun.AddSeconds(12)), Raw(mat, Chip(2), Gun.AddMinutes(41)),
            Raw(mat, Chip(3), Gun.AddSeconds(14)), Raw(mat, Chip(3), Gun.AddMinutes(42)),
        ]);
        rt.Rebuild();
        rt.SaveAwardRules(new AwardRules(race.Id, 3, 3, 3, 0, 0, 0));   // ilk 3 ödül: korunur
        var preview = rt.Batch.Analyze(new BatchRequest(race.Id, p4.Id, "", "", null, null, "test"));
        Assert.Null(preview.AnalysisError);
        Assert.Equal(0, preview.Computable);   // ödül sırasındaki sporcular korunur (koruma kaldırılmadı)
        Assert.True(preview.Protected > 0);
        var unprotected = rt.Batch.Analyze(new BatchRequest(race.Id, p4.Id, "", "", null, null, "test", AwardProtection: false, ProtectionOffApprovedBy: "Test Yetkili"));
        var r1 = unprotected.Rows.Single(r => r.Athlete.Bib == "1");
        Assert.Equal(BatchRowState.Insufficient, r1.State);   // resmi start sporcunun ölçümü sayılmaz → START okuması yoksa hesap yok
        Assert.DoesNotContain("Metre sırası", r1.Note, StringComparison.Ordinal);
        Assert.Equal(2, unprotected.Computable);
    }

    /// <summary>
    /// Gerçek yarış KOPYASI (<c>YBT_R35_REAL</c>; <c>derle.ps1</c> C:\YBT yarışlarını verir): ortak Start / Finish'li her mesafenin her ara
    /// noktasında Start yuvası 0 m, Finish mesafe uzunluğu ve analizde "Metre sırası hatalı" yok. Yarış yeniden oluşturulmaz; kopya yalnızca
    /// okunur (analiz hiçbir şey yazmaz), ham kayıt sayısı değişmez. Değişken yoksa denetimsiz geçer.
    /// </summary>
    [Theory]
    [Trait("Kategori", "VeriGuvenligi")]
    [MemberData(nameof(Revizyon35GercekYarisTests.Folders), MemberType = typeof(Revizyon35GercekYarisTests))]
    public async Task Gercek_yaris_kopyasinda_ortak_start_finish_ara_noktalari_metre_hatasi_vermez(string real)
    {
        if (real.Length == 0)
        {
            output.WriteLine("YBT_R35_REAL tanımlı değil: gerçek yarış kopyası DENETLENMEDİ.");
            return;
        }
        using var dir = new TempDir();
        string copy = dir.File("Kopya");
        Directory.CreateDirectory(copy);
        foreach (string f in Directory.EnumerateFiles(real, "YBT.db*").Where(f => !f.EndsWith(RaceLock.Extension, StringComparison.OrdinalIgnoreCase))) File.Copy(f, Path.Combine(copy, Path.GetFileName(f)));
        await using var rt = EventRuntime.Open(Path.Combine(copy, RaceFolder.DbFileName), new AppLog(dir.File("kopya.log")), new RuntimeOptions { FolderServices = false });
        long raw = rt.Db.RawCount;
        int checkedPoints = 0;
        foreach (var race in rt.Engine.Races.Where(r => r.Layout == StartFinishLayout.Shared && rt.SharedStartOf(r.Id) is not null))
        {
            var layout = rt.Engine.GetCourseSlots(race.Id);
            var metres = rt.GetCourse(race.Id).Points.GroupBy(e => e.Point.Id).ToDictionary(g => g.Key, g => g.First().DistanceM);
            Assert.Equal(0d, EventRuntime.SlotMetres(layout[0], metres));
            foreach (var (slot, idx) in layout.Select((s, i) => (s, i)).Where(x => x.s.Role == PointKind.Checkpoint))
            {
                var a = rt.Batch.Analyze(new BatchRequest(race.Id, slot.Point.Id, "", "", null, null, ""));
                Assert.Null(a.AnalysisError);
                Assert.DoesNotContain(a.Rows, r => r.Note.Contains("Metre sırası", StringComparison.Ordinal));
                checkedPoints++;
                output.WriteLine($"{race.Name} / {slot.Point.Name} ({EventRuntime.SlotMetres(slot, metres)} m): toplam {a.Total}, geçen {a.Passed}, hesaplanabilir {a.Computable}, korunan {a.Protected}, yetersiz {a.Insufficient}");
            }
        }
        output.WriteLine($"=== {Path.GetFileName(real)}: ortak Start / Finish ara nokta {checkedPoints} ===");
        Assert.Equal(raw, rt.Db.RawCount);
    }
}
