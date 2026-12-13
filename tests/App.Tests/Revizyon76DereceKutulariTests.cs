using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 76: STANDART MANUEL DERECE GİRİŞ BİLEŞENİ — Saat / Dakika / Saniye (salise yok). Bileşenin arayüz davranışı `--r76`
/// tanılamasında; burada bileşenin kullandığı çevirme kuralı ve "manuel derecenin kesirli saniyesi 0, gerçek chip ve hesaplanan ara geçiş
/// hassasiyeti korunur" kuralı sınanır. SENTETİK yarış: 10K (Start 0 · CP1 3000 m · CP2 6000 m · Finish 10000 m), resmi start 09:00:00.250.
/// </summary>
public class Revizyon76DereceKutulariTests
{
    private static readonly DateTime Gun = new(2026, 12, 13, 9, 0, 0, 250);
    private long _seq;
    private static RuntimeOptions Quiet => new() { FolderServices = false };
    private static string Chip(int n) => "0580" + n.ToString("D8");

    [Theory]
    [InlineData("0", "0", "0", 0)]
    [InlineData("", "", "", 0)]
    [InlineData("2", "50", "3", 2 * 3600 + 50 * 60 + 3)]
    [InlineData("30", "05", "07", 30 * 3600 + 5 * 60 + 7)]       // saat 24 ile sınırlı değil
    [InlineData("150", "0", "0", 150 * 3600)]
    [InlineData("999", "59", "59", 999 * 3600 + 59 * 60 + 59)]
    public void Saat_dakika_saniye_kutulari_dereceye_cevrilir(string h, string m, string s, int expected)
    {
        Assert.True(DurationInput.TryCombine(h, m, s, DurationInput.MaxDegreeHours, out int total, out string? err), err);
        Assert.Equal(expected, total);
    }

    [Theory]
    [InlineData("1000", "0", "0")]
    [InlineData("0", "60", "0")]
    [InlineData("0", "0", "60")]
    [InlineData("-1", "0", "0")]
    [InlineData("0", "a", "0")]
    [InlineData("0", "0", "1.5")]
    public void Aralik_disi_negatif_harf_ve_kesirli_deger_kabul_edilmez(string h, string m, string s)
    {
        Assert.False(DurationInput.TryCombine(h, m, s, DurationInput.MaxDegreeHours, out _, out string? err));
        Assert.False(string.IsNullOrEmpty(err));
    }

    [Fact]
    public void En_kisa_gecerli_derece_kutulari_onceki_99_saat_sinirini_korur()
    {
        Assert.True(DurationInput.TryCombine("99", "0", "0", out _, out _));
        Assert.False(DurationInput.TryCombine("100", "0", "0", out _, out _));
    }

    [Fact]
    public void Derece_metni_SS_dd_ss_ve_kesirli_saniye_sifir()
    {
        Assert.Equal("02:50:03", RaceDegree.Text(new TimeSpan(2, 50, 3)));
        Assert.Equal("150:00:00", RaceDegree.Text(TimeSpan.FromHours(150)));
        Assert.True(RaceDegree.TryParse("150:00:00", out var d) && d == TimeSpan.FromHours(150));
        Assert.Equal(new TimeSpan(2, 50, 3), RaceDegree.WholeSeconds(new TimeSpan(0, 2, 50, 3, 999)));
        Assert.True(ManualTimeInput.TryParse("02:50:03.999", ManualInputMode.GunDegree, Gun.Date, Gun, out var t, out _));
        Assert.Equal(Gun + new TimeSpan(2, 50, 3), t);   // derece tam saniye; resmi startın kendi milisaniyesi korunur
    }

    [Fact]
    public async Task Manuel_derece_tam_saniye_gercek_chip_ve_hesaplanan_ara_gecis_hassasiyeti_korunur()
    {
        using var dir = new TempDir();
        string path = dir.File(RaceFolder.DbFileName);
        await using var rt = TestEvents.CreateNew(path, "Revizyon 76 Test Koşusu", DataClass.Real, new AppLog(dir.File("log")), Quiet);
        var k10 = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        var finish = rt.MainFinish!;
        rt.SaveCourse(k10.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "CP1", PointKind.Checkpoint, 3000),
            new CourseEditItem(0, "CP2", PointKind.Checkpoint, 6000), new CourseEditItem(finish.Id, finish.Name, PointKind.Finish, 10000)]);
        var point = rt.Engine.GetCourseLayout(k10.Id).ToDictionary(p => p.Name);
        int cp1Reader = rt.SaveReader(new ReaderConfig(0, "CP1", "127.0.0.1", 12700, point["CP1"].Id, true)).Config.Id;
        rt.ImportAthletes([new ImportedAthlete("7", Chip(7), "Ad", "Soyad", "10K", "TUR", "", "E", "30-34")]);
        rt.SetGun(k10.Id, Gun, "test");
        var chipTime = Gun.AddMinutes(14).AddMilliseconds(537);
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, Chip(7), 0, 1, chipTime));
        rt.Db.AppendReads([new RawRead(cp1Reader, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, Interlocked.Increment(ref _seq))]);
        rt.Rebuild();
        var chipBefore = rt.GetManualSheet("7", out _)!.Rows[1].Time;
        long raw = rt.Db.StreamTagReads((_, _, _) => { });

        // Pencere dışı çağrıda milisaniyeli değer gelse bile manuel derece tam saniyeye indirilir (resmi starta göre).
        var res = rt.SaveManualDegree(new ManualDegreeRequest("7", Gun.AddMilliseconds(400), Gun + new TimeSpan(0, 0, 50, 0, 800),
            new Dictionary<int, DateTime>(), "Kamera kaydı", "Reader arızası", true));
        Assert.True(res.Saved, res.Message);
        var manual = rt.Db.GetManualEntries().Where(m => !m.Cancelled).OrderBy(m => m.Time).ToList();
        Assert.Equal([Gun, Gun + TimeSpan.FromMinutes(50)], manual.Select(m => m.Time));
        Assert.Equal(["00:00:00", "00:50:00"], manual.Select(m => m.InputText));
        var sheet = rt.GetManualSheet("7", out _)!;
        Assert.Equal(chipBefore, sheet.Rows[1].Time);                                  // gerçek chip milisaniyesi değişmedi
        Assert.NotEqual(0, sheet.Rows[1].Time!.Value.Millisecond);                     // kesirli saniye korunur (IPICO çözünürlüğünde)
        // CP2 metre oranıyla CP1 (chip, milisaniyeli) ile FINISH arasında: hesap hassasiyeti korunur (tam saniyeye yuvarlanmaz).
        var est = Assert.Single(rt.Db.GetEstimates(activeOnly: true));
        var expected = new DateTime(chipBefore!.Value.Ticks + (long)Math.Round(((Gun + TimeSpan.FromMinutes(50)).Ticks - chipBefore.Value.Ticks) * (3000.0 / 7000.0)));
        Assert.Equal(expected, est.Time);
        Assert.Equal(raw, rt.Db.StreamTagReads((_, _, _) => { }));
    }
}
