using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 42: "En Kısa Geçerli Derece" Saat / Dakika / Saniye girişi. Saklama biçimi (saniye, <c>Race.MinLapSeconds</c>) ve
/// sonuç motorunun mevcut Min Lap davranışı DEĞİŞMEDİ: starttan sonra bu süre dolmadan gelen finish okuması finiş sayılmaz ama
/// silinmez; daha kısa etap ⚠ (şüpheli) işaretlenir; 00:00:00 = kontrol kapalı; her mesafe bağımsız.
/// </summary>
public class Revizyon42DereceTests
{
    private static readonly DateTime Gun = new(2027, 4, 25, 9, 0, 0);
    private const string Chip = "058000004201";

    private static string Line(DateTime t) => IpicoLineBuilder.BuildTagLine(0, Chip, 0, 1, t);

    [Theory]
    [InlineData("0", "25", "0", 1500)]       // 5K / 10K: saat 0
    [InlineData("", "12", "30", 750)]        // saat boş = 0
    [InlineData("2", "05", "07", 7507)]      // uzun mesafe
    [InlineData("", "", "", 0)]              // boş = 00:00:00 = kontrol kapalı
    [InlineData("00", "00", "00", 0)]
    [InlineData(" 1 ", " 0 ", " 0 ", 3600)]
    [InlineData("99", "59", "59", 359999)]
    public void Kutucuklar_saniyeye_cevrilir(string h, string m, string s, int expected)
    {
        Assert.True(DurationInput.TryCombine(h, m, s, out int total, out string? error));
        Assert.Null(error);
        Assert.Equal(expected, total);
    }

    [Theory]
    [InlineData("0", "60", "0", "Dakika")]
    [InlineData("0", "0", "60", "Saniye")]
    [InlineData("100", "0", "0", "Saat")]
    [InlineData("-1", "0", "0", "Saat")]
    [InlineData("1,5", "0", "0", "Saat")]
    [InlineData("0", "a", "0", "Dakika")]
    [InlineData("0", "0", "+5", "Saniye")]
    public void Hatali_kutucuk_reddedilir_ve_hangi_kutucuk_oldugu_soylenir(string h, string m, string s, string box)
    {
        Assert.False(DurationInput.TryCombine(h, m, s, out int total, out string? error));
        Assert.Equal(0, total);
        Assert.StartsWith(box, error);
    }

    [Theory]
    [InlineData(0, 0, 0, 0, "00:00:00")]
    [InlineData(300, 0, 5, 0, "00:05:00")]
    [InlineData(1234, 0, 20, 34, "00:20:34")]
    [InlineData(5400, 1, 30, 0, "01:30:00")]
    [InlineData(-5, 0, 0, 0, "00:00:00")]
    public void Mevcut_saniye_degeri_kutucuklara_kayipsiz_bolunur(int seconds, int h, int m, int s, string text)
    {
        Assert.Equal((h, m, s), DurationInput.Split(seconds));
        Assert.Equal(text, DurationInput.Text(seconds));
        if (seconds >= 0)
        {
            Assert.True(DurationInput.TryCombine(h.ToString(), m.ToString(), s.ToString(), out int back, out _));
            Assert.Equal(seconds, back);
        }
    }

    private sealed record Setup(EventRuntime Rt, int RaceId, int TpReader, int FinishReader, int AthleteId);

    private static Setup Create(TempDir dir, string name, int minLapSeconds)
    {
        var rt = TestEvents.CreateNew(dir.File(name + ".tcc"), name, DataClass.Real, new AppLog(dir.File(name + ".log")), new RuntimeOptions());
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        var finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish);
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, minLapSeconds));
        rt.SaveCourse(race.Id, [new(start.Id, "Start", PointKind.Start, 0), new(0, "5K", PointKind.Checkpoint, 5000), new(finish.Id, "Finish", PointKind.Finish, 10000)]);
        var k5 = rt.Engine.Points.Single(p => p.Name == "5K");
        int t = rt.SaveReader(new ReaderConfig(0, "5K-1", "10.0.0.51", 10000, k5.Id, false)).Config.Id;
        int f = rt.SaveReader(new ReaderConfig(0, "Finish-1", "127.0.0.1", 10002, finish.Id, false)).Config.Id;
        rt.SaveAthlete(new Athlete(0, "42", Chip, "Ada", "Koş", race.Id, "TUR", "", "K", "30-34", null));
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { GunTime = Gun });
        return new Setup(rt, race.Id, t, f, rt.Engine.Athletes.Single(a => a.Bib == "42").Id);
    }

    private static string Write(TempDir dir, string name, params string[] lines)
    {
        string path = dir.File(name);
        File.WriteAllLines(path, lines);
        return path;
    }

    [Fact]
    public async Task Sureden_once_gelen_finish_okumasi_finis_sayilmaz_ama_silinmez_sonraki_gecerli_okuma_sayilir()
    {
        using var dir = new TempDir();
        Assert.True(DurationInput.TryCombine("0", "15", "00", out int min, out _));     // 10K: saat 0, 15 dakika
        var x = Create(dir, "r42a", min);
        await using var rt = x.Rt;
        Assert.Equal(900, rt.Engine.Races.Single(r => r.Id == x.RaceId).MinLapSeconds);

        rt.ImportPassFile(Write(dir, "erken.txt", Line(Gun.AddMinutes(10))), x.FinishReader);
        var early = rt.Engine.GetResult(x.AthleteId)!;
        Assert.Null(early.GunTime);                                                       // 10 dk < 15 dk: finiş sayılmaz
        Assert.Single(rt.Db.ReadsForTag(Chip));                                           // ham okuma saklandı

        rt.ImportPassFile(Write(dir, "gecerli.txt", Line(Gun.AddMinutes(48))), x.FinishReader);
        var ok = rt.Engine.GetResult(x.AthleteId)!;
        Assert.Equal(TimeSpan.FromMinutes(48), ok.GunTime);
        var reads = rt.Db.ReadsForTag(Chip);
        Assert.Equal(2, reads.Count);                                                     // erken okuma silinmedi, değişmedi
        Assert.Contains(reads, r => r.ReaderTime == Gun.AddMinutes(10) && r.RawLine == Line(Gun.AddMinutes(10)));
    }

    [Fact]
    public async Task Erken_finish_okumasi_uyari_olarak_isaretlenir_sure_sira_ve_ham_okuma_degismez()
    {
        using var dir = new TempDir();
        var x = Create(dir, "r42e", 15 * 60);
        await using var rt = x.Rt;
        // Resmi starttan önceki finish okuması (ör. donanım denemesi) En Kısa Geçerli Derece uyarısı değildir.
        rt.ImportPassFile(Write(dir, "once.txt", Line(Gun.AddMinutes(-10))), x.FinishReader);
        Assert.Equal(0, rt.Engine.GetResult(x.AthleteId)!.EarlyFinishReads);

        rt.ImportPassFile(Write(dir, "erken.txt", Line(Gun.AddMinutes(10))), x.FinishReader);
        var early = rt.Engine.GetResult(x.AthleteId)!;
        Assert.Equal(1, early.EarlyFinishReads);
        Assert.Null(early.GunTime);
        Assert.Equal(1, ResultOrdering.WarningsOf(early, null).Critical);

        rt.ImportPassFile(Write(dir, "gecerli.txt", Line(Gun.AddMinutes(48))), x.FinishReader);
        var ok = rt.Engine.GetResult(x.AthleteId)!;
        Assert.Equal(1, ok.EarlyFinishReads);                       // geçerli finiş gelince uyarı kalır (okuma silinmedi)
        Assert.Equal(TimeSpan.FromMinutes(48), ok.GunTime);         // süre aynı
        Assert.Equal(1, ok.OverallRank);                            // sıralamaya girer
        Assert.Equal(3, rt.Db.ReadsForTag(Chip).Count);

        // Asistan denetimi ayrı bulgu verir.
        var audit = Timing.App.Assistant.RaceAudit.Run(rt);
        var finding = Assert.Single(audit.Findings, f => f.Topic == "En Kısa Geçerli Derece altında finish okuması");
        Assert.Equal(1, finding.Count);

        // Değer 00:00:00 yapılınca (kontrol kapalı) uyarı kalkar; erken okuma bu kez finiş olur (önceki davranış).
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == x.RaceId) with { MinLapSeconds = 0 });
        rt.Engine.Recalculate();
        var off = rt.Engine.GetResult(x.AthleteId)!;
        Assert.Equal(0, off.EarlyFinishReads);
        Assert.Equal(TimeSpan.FromMinutes(10), off.GunTime);
    }

    [Fact]
    public async Task Ortak_halida_start_tarafindaki_okumalar_uyari_degil_ara_noktadan_sonraki_erken_okuma_uyari()
    {
        using var dir = new TempDir();
        var x = Create(dir, "r42f", 15 * 60);
        await using var rt = x.Rt;
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == x.RaceId) with { Layout = StartFinishLayout.Shared });
        // Ortak halı: start geçişi ve 2. dakikadaki tekrar (ara nokta kanıtı yok) start tarafıdır.
        rt.ImportPassFile(Write(dir, "hali1.txt", Line(Gun.AddSeconds(20)), Line(Gun.AddMinutes(2))), x.FinishReader);
        Assert.Equal(0, rt.Engine.GetResult(x.AthleteId)!.EarlyFinishReads);
        // 5K'dan geçtikten sonra 12. dakikada halıda okuma: süre dolmadı → uyarı; 48. dakika geçerli finiş.
        rt.ImportPassFile(Write(dir, "tp.txt", Line(Gun.AddMinutes(9))), x.TpReader);
        rt.ImportPassFile(Write(dir, "hali2.txt", Line(Gun.AddMinutes(12)), Line(Gun.AddMinutes(48))), x.FinishReader);
        var r = rt.Engine.GetResult(x.AthleteId)!;
        Assert.Equal(1, r.EarlyFinishReads);
        Assert.Equal(TimeSpan.FromMinutes(48), r.GunTime);
        Assert.Equal(5, rt.Db.ReadsForTag(Chip).Count);
    }

    [Fact]
    public async Task Sifir_deger_kontrolu_kapatir_erken_okuma_finis_sayilir()
    {
        using var dir = new TempDir();
        Assert.True(DurationInput.TryCombine("00", "00", "00", out int min, out _));
        var x = Create(dir, "r42b", min);
        await using var rt = x.Rt;
        rt.ImportPassFile(Write(dir, "f.txt", Line(Gun.AddMinutes(10))), x.FinishReader);
        Assert.Equal(TimeSpan.FromMinutes(10), rt.Engine.GetResult(x.AthleteId)!.GunTime);
        Assert.False(rt.Engine.GetResult(x.AthleteId)!.LapSuspicious);
    }

    [Fact]
    public async Task Daha_kisa_etap_uyari_olarak_isaretlenir_resmi_sure_degismez()
    {
        using var dir = new TempDir();
        var x = Create(dir, "r42c", 15 * 60);
        await using var rt = x.Rt;
        rt.ImportPassFile(Write(dir, "tp.txt", Line(Gun.AddMinutes(10))), x.TpReader);   // Start → 5K etabı 10 dk < 15 dk
        rt.ImportPassFile(Write(dir, "f.txt", Line(Gun.AddMinutes(48))), x.FinishReader);
        var r = rt.Engine.GetResult(x.AthleteId)!;
        Assert.Equal(TimeSpan.FromMinutes(48), r.GunTime);                                // resmi süre aynı
        Assert.True(r.LapSuspicious);                                                     // ⚠
        Assert.True(r.SplitSuspicious![0]);
        Assert.Equal(2, rt.Db.ReadsForTag(Chip).Count);
    }

    [Fact]
    public async Task Her_mesafenin_degeri_bagimsiz_ve_yeniden_acilinca_korunur()
    {
        using var dir = new TempDir();
        string path = dir.File("r42d.tcc");
        int k5Id, k21Id;
        await using (var rt = TestEvents.CreateNew(path, "r42d", DataClass.Real, new AppLog(dir.File("r42d.log")), new RuntimeOptions()))
        {
            Assert.True(DurationInput.TryCombine("", "12", "30", out int k5Min, out _));
            Assert.True(DurationInput.TryCombine("1", "05", "00", out int k21Min, out _));
            k5Id = rt.SaveRace(new Race(0, "5K", 0, 5000, 1, null, k5Min)).Id;
            k21Id = rt.SaveRace(new Race(0, "21K", 0, 21000, 1, null, k21Min)).Id;
            var k5 = rt.Engine.Races.Single(r => r.Id == k5Id);
            rt.SaveRace(k5 with { MinLapSeconds = 0 });                                      // 5K kapatıldı
            Assert.Equal(3900, rt.Engine.Races.Single(r => r.Id == k21Id).MinLapSeconds);     // 21K değişmedi
        }
        using var db = EventDatabase.Open(path);
        var races = db.GetRaces();
        Assert.Equal(0, races.Single(r => r.Id == k5Id).MinLapSeconds);
        Assert.Equal(3900, races.Single(r => r.Id == k21Id).MinLapSeconds);
        Assert.Equal((1, 5, 0), DurationInput.Split(races.Single(r => r.Id == k21Id).MinLapSeconds));
    }
}
