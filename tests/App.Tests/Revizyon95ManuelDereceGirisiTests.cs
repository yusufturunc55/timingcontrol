using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 95: Manuel Derece Girişi'nde bütün dereceler (START, ara noktalar, FINISH; gerçek ölçümler dahil) doğrudan düzenlenir ve ortak START / FINISH
/// halısı destekli. Kök neden (ortak halı): yetkili düzeltme noktadaki BÜTÜN geçişlerin yerine geçiyordu; ortak halıda START ve FINISH aynı nokta olduğundan
/// FINISH düzeltmesi START'ı silerdi — satırlar bu yüzden kilitliydi. Artık yuvaya özel düzeltme (<see cref="RaceEngine.SetSlotOverride"/>): yalnızca
/// düzeltilen geçiş değişir. Satır adları mantıksal (START / FINISH), fiziksel nokta adı ayrı. SENTETİK yarışlar; gerçek yarış verisi yok.
/// </summary>
public sealed class Revizyon95ManuelDereceGirisiTests
{
    private static readonly DateTime Gun = new(2026, 12, 15, 9, 0, 0);
    private long _seq;

    private static string Chip(int n) => "0582" + n.ToString("D8");

    private RawRead Raw(int readerId, string chip, DateTime at)
    {
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, at));
        return new RawRead(readerId, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, Interlocked.Increment(ref _seq));
    }

    private sealed record Setup(EventRuntime Rt, string Path, Race Race, DateTime Start, DateTime Finish, List<DateTime> Tps);

    /// <summary>Ortak halılı mesafe: 1 numara halıdan start + TP'ler + halıdan finish.</summary>
    private Setup Create(TempDir dir, string name, double length, double[] tps)
    {
        string path = dir.File(RaceFolder.DbFileName);
        var rt = EventRuntime.CreateNew(path, "Revizyon 95 " + name, DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions { FolderServices = false });
        rt.SetCooldown(1);
        var race = rt.SaveRace(new Race(0, name, 0, length, 1, null, 600));
        var main = rt.MainFinish!;
        rt.SaveCourse(race.Id, [.. tps.Select(m => new CourseEditItem(0, $"{m / 1000:0.#}K", PointKind.Checkpoint, m)), new CourseEditItem(main.Id, main.Name, PointKind.Finish, length)]);
        rt.SetSharedStartFinish(race.Id, true);
        race = rt.Engine.Races.Single(r => r.Id == race.Id);
        int port = 14500;
        int mat = rt.SaveReader(new ReaderConfig(0, "Ortak halı", "127.0.0.1", port++, main.Id, true)).Config.Id;
        var tpReaders = tps.Select(m => rt.SaveReader(new ReaderConfig(0, $"R{m}", "127.0.0.1", port++, rt.Engine.Points.Single(p => p.Name == $"{m / 1000:0.#}K").Id, true)).Config.Id).ToList();
        rt.ImportAthletes([new ImportedAthlete("1", Chip(1), "Ad", "Soyad", name, "TUR", "", "E", "30-34")]);
        rt.SetGun(race.Id, Gun, "test");
        const double pace = 0.3;
        var start = Gun.AddSeconds(12).AddMilliseconds(250);
        var finish = start.AddSeconds(length * pace).AddMilliseconds(370);
        var tpTimes = tps.Select(m => start.AddSeconds(m * pace).AddMilliseconds(410)).ToList();
        var reads = new List<RawRead> { Raw(mat, Chip(1), start) };
        reads.AddRange(tpTimes.Select((t, k) => Raw(tpReaders[k], Chip(1), t)));
        reads.Add(Raw(mat, Chip(1), finish));
        rt.Db.AppendReads(reads);
        rt.Rebuild();
        var r0 = rt.Engine.GetResult(rt.Engine.Athletes.Single().Id)!;
        Assert.NotNull(r0.FinishTime);
        Assert.NotNull(r0.MatTime);
        return new Setup(rt, path, race, start, finish, tpTimes);
    }

    private static long RawCount(EventRuntime rt) => rt.Db.StreamTagReads((_, _, _) => { });

    [Theory]
    [InlineData("5K", 5000, new double[] { 2500 })]
    [InlineData("10K", 10000, new double[] { 4000 })]
    [InlineData("21K", 21097.5, new double[] { 5000, 15000 })]
    [InlineData("42K", 42195, new double[] { 10000, 30000 })]
    public async Task Ortak_halida_FINISH_dogrudan_degisir_START_korunur_ara_dereceler_yeniden_hesaplanir_geri_alinir_kalici(string name, double length, double[] tps)
    {
        using var dir = new TempDir();
        var s = Create(dir, name, length, tps);
        var rt = s.Rt;
        int id = rt.Engine.Athletes.Single().Id;
        var before = rt.Engine.GetResult(id)!;
        long raw = RawCount(rt);

        // Satır adları mantıksal: START (0 m) ve FINISH (mesafe); fiziksel nokta adı ayrı bilgi. Hiçbir satır kilitli değil.
        var sheet = rt.GetManualSheet("1", out string err)!;
        Assert.True(sheet is not null, err);
        Assert.Equal(("START", 0d, rt.MainFinish!.Name), (sheet.Rows[0].Name, sheet.Rows[0].Metres, sheet.Rows[0].PhysicalName));
        Assert.Equal(("FINISH", length), (sheet.Rows[^1].Name, sheet.Rows[^1].Metres));
        Assert.All(sheet.Rows, r => Assert.Null(ManualDegreePlanner.LockReason(sheet, r)));

        // FINISH +60 sn (Gun derecesi, tam saniye). START referans, TP'ler etap oranıyla.
        var newFinish = Gun + RaceDegree.WholeSeconds(s.Finish - Gun) + TimeSpan.FromSeconds(60);
        var plan = rt.PlanManualDegree(sheet, null, newFinish, null);
        Assert.False(plan.HasErrors, string.Join(" | ", plan.Issues.Select(i => i.Message)));
        var res = rt.SaveManualDegree(new ManualDegreeRequest("1", null, newFinish, new Dictionary<int, DateTime>(), "Fotofiniş", "Revizyon 95 testi", true, "Hakem", "Manuel Derece Girişi"));
        Assert.True(res.Saved, res.Message);
        var after = rt.Engine.GetResult(id)!;
        Assert.Equal(newFinish, after.FinishTime);
        Assert.Equal(newFinish - Gun, after.GunTime);
        Assert.Equal(before.MatTime + (newFinish - before.FinishTime!.Value), after.MatTime);   // START (chip) korundu — önceden FINISH düzeltmesi START'ı silerdi
        for (int k = 0; k < tps.Length; k++)
        {
            var row = plan.Rows[k + 1];
            Assert.Equal(DegreeSource.Estimated, row.Source);               // otomatik yeniden hesaplandı (turuncu)
            Assert.Equal(row.Time, after.CourseTimes![k + 1]);
            Assert.True(row.Time > s.Tps[k]);
        }
        Assert.Equal(raw, RawCount(rt));                                     // ham chip kayıtları değişmedi

        // Geri Al: tek işlemde bütün dereceler önceki haline döner.
        rt.UndoPassOperation(res.OperationId);
        var undone = rt.Engine.GetResult(id)!;
        Assert.Equal((before.GunTime, before.MatTime, before.FinishTime), (undone.GunTime, undone.MatTime, undone.FinishTime));

        // Yeniden kaydet → program kapatılıp açılınca değişiklik korunur.
        res = rt.SaveManualDegree(new ManualDegreeRequest("1", null, newFinish, new Dictionary<int, DateTime>(), "Fotofiniş", "Revizyon 95 testi", true, "Hakem", "Manuel Derece Girişi"));
        Assert.True(res.Saved, res.Message);
        await rt.DisposeAsync();
        await using var again = EventRuntime.Open(s.Path, new AppLog(dir.File("log2")), new RuntimeOptions { FolderServices = false });
        var reopened = again.Engine.GetResult(again.Engine.Athletes.Single().Id)!;
        Assert.Equal((newFinish - Gun, after.MatTime, newFinish), (reopened.GunTime, reopened.MatTime, reopened.FinishTime));
        Assert.Equal(raw, RawCount(again));
    }

    [Fact]
    public async Task Ortak_halida_START_dogrudan_degisir_FINISH_korunur()
    {
        using var dir = new TempDir();
        var s = Create(dir, "10K", 10000, [4000]);
        await using var rt = s.Rt;
        int id = rt.Engine.Athletes.Single().Id;
        var before = rt.Engine.GetResult(id)!;
        var sheet = rt.GetManualSheet("1", out _)!;
        var newStart = Gun.AddSeconds(20);
        var res = rt.SaveManualDegree(new ManualDegreeRequest("1", newStart, null, new Dictionary<int, DateTime>(), "Kamera", "Revizyon 95 START", true, "Hakem", "Manuel Derece Girişi"));
        Assert.True(res.Saved, res.Message);
        var after = rt.Engine.GetResult(id)!;
        Assert.Equal(before.FinishTime, after.FinishTime);                   // FINISH (chip, milisaniyesiyle) korundu
        Assert.Equal(before.GunTime, after.GunTime);
        Assert.Equal(before.FinishTime!.Value - newStart, after.MatTime);    // Mat Time yeni START'tan
        Assert.Equal(newStart, rt.GetManualSheet("1", out _)!.Rows[0].Time);
        Assert.Equal(sheet.Rows.Count, rt.GetManualSheet("1", out _)!.Rows.Count);
    }

    [Fact]
    public async Task Degistirilmeyen_gercek_olcumun_milisaniyesi_korunur_ve_ayni_saniye_degisiklik_sayilmaz()
    {
        using var dir = new TempDir();
        var s = Create(dir, "10K", 10000, [4000]);
        await using var rt = s.Rt;
        var sheet = rt.GetManualSheet("1", out _)!;
        // Kutulara mevcut derecenin tam saniyesi yeniden yazıldı: değişiklik yok, chip milisaniyesi korunur.
        var same = Gun + RaceDegree.WholeSeconds(s.Finish - Gun);
        var plan = rt.PlanManualDegree(sheet, Gun + RaceDegree.WholeSeconds(sheet.Rows[0].Time!.Value - Gun), same,
            new Dictionary<int, DateTime> { [1] = Gun + RaceDegree.WholeSeconds(s.Tps[0] - Gun) });
        Assert.Empty(plan.Changes);
        Assert.Equal(sheet.Rows[1].Time, plan.Rows[1].Time);
        Assert.NotEqual(0, sheet.Rows[1].Time!.Value.Millisecond);
    }
}
