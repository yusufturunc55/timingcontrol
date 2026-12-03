using System.Diagnostics;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace App.Tests;

public class ScenarioTests
{
    private static async Task WaitUntil(Func<bool> condition, string what, int seconds = 20)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.Elapsed > TimeSpan.FromSeconds(seconds)) throw new TimeoutException($"Zaman aşımı: {what}");
            await Task.Delay(15);
        }
    }

    private static async Task<EventRuntime> StartSim(TempDir dir, int athletes = 300)
    {
        var rt = EventRuntime.CreateNew(dir.File("s.tcc"), "Senaryo", DataClass.Sim, new AppLog(dir.File("log")),
            new RuntimeOptions { SimSpeed = 600, Backoff = [TimeSpan.FromMilliseconds(50)] }, SampleData.Generate(athletes, seed: 5));
        rt.ConnectAll();
        await WaitUntil(() => rt.ConnectedCount == rt.Readers.Count, "sanal reader'lar bağlansın");
        foreach (var race in rt.Engine.Races.Where(r => r.DistanceM > 0)) rt.SetGun(race.Id, rt.Now, "test");
        return rt;
    }

    [Fact]
    public void Ornek_veri_20_sanal_reader_ve_dinamik_kontrol_noktalari_icerir()
    {
        var set = SampleData.Generate(100);
        Assert.Equal(20, set.Readers.Count);
        Assert.All(set.Readers, r => Assert.Equal("simülatör", r.Host)); // gerçek adres uydurulmaz
        Assert.Equal(["Start", "5K", "10K", "15K", "20K", "25K", "30K", "35K", "40K", "Finish"], set.Points.Select(p => p.Name));
        Assert.All(set.Points, p => Assert.Contains(set.Readers, r => r.PointId == p.Id)); // her noktada en az bir reader
    }

    [Fact]
    public async Task Kesinti_sonrasi_yeniden_baglanir_ve_tumunu_kes_hepsini_durdurur()
    {
        using var dir = new TempDir();
        await using var rt = await StartSim(dir);
        var finish = rt.Readers.First(r => r.Config.Name == "Finish-1");
        int errors = finish.ErrorCount;

        rt.SimulateDisconnect(finish.Config.Id);
        await WaitUntil(() => finish.ErrorCount > errors && finish.State == ConnectionState.Connected, "yeniden bağlanma");
        Assert.NotNull(finish.LastConnectedUtc);

        await rt.DisconnectAllAsync();
        await Task.Delay(500);
        Assert.Equal(0, rt.ConnectedCount);
        Assert.False(rt.HasActiveReaders);
        long raw = rt.Db.RawCount;
        await Task.Delay(700);
        Assert.Equal(raw, rt.Db.RawCount); // bağlantı kesikken yeni satır gelmez
        Assert.All(rt.Readers, r => Assert.Equal(ConnectionState.Disconnected, r.State));
    }

    [Fact]
    public async Task Bilinmeyen_chip_senaryosu_sayilir_ve_ham_kaydi_saklanir()
    {
        using var dir = new TempDir();
        await using var rt = await StartSim(dir);
        var reader = rt.Readers.First();

        rt.InjectUnknownChips(reader.Config.Id, 4);
        // Her chip iki kez okunur; ikinci okuma ve veritabanı kaydı ilk sayımdan biraz sonra gelebilir (yük altında).
        await WaitUntil(() => rt.Engine.UnknownTagCount == 4
            && rt.Engine.GetUnknownTags().All(u => u.Count == 2 && rt.Db.ReadsForTag(u.TagId).Count == 2), "4 bilinmeyen chip, ikişer okuma");

        var unknown = rt.Engine.GetUnknownTags();
        Assert.All(unknown, u =>
        {
            Assert.StartsWith("058ffff", u.TagId);
            Assert.Equal(2, u.Count);
            Assert.Equal(2, rt.Db.ReadsForTag(u.TagId).Count);
        });
    }

    [Fact]
    public async Task Senaryolar_gercek_yarista_kullanilamaz()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File("g.tcc"), "Gerçek", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions());
        var reader = rt.SaveReader(new ReaderConfig(0, "R", "127.0.0.1", 1, rt.Engine.Points[0].Id, true));
        Assert.Throws<InvalidOperationException>(() => rt.SimulateDisconnect(reader.Config.Id));
        Assert.Throws<InvalidOperationException>(() => rt.InjectUnknownChips(reader.Config.Id, 1));
    }

    [Fact]
    public async Task Gun_ve_mat_time_tum_finisherlarda_gecislerle_tutarlidir()
    {
        using var dir = new TempDir();
        await using var rt = await StartSim(dir, 400);
        var tenK = rt.Engine.Races.Single(r => r.Name == "10K");
        await WaitUntil(() => rt.Engine.GetSummary(tenK.Id).Finished >= 30, "en az 30 finisher", 60);
        await rt.DisconnectAllAsync();
        await rt.FlushAsync(TimeSpan.FromSeconds(10));

        var points = rt.Engine.Points.ToDictionary(p => p.Id);
        var races = rt.Engine.Races.ToDictionary(r => r.Id);
        int checkedCount = 0;
        foreach (var a in rt.Engine.Athletes)
        {
            var r = rt.Engine.GetResult(a.Id)!;
            if (r.Status != AthleteStatus.Finished) continue;
            var gun = races[a.RaceId].GunTime!.Value;
            var crossings = rt.Engine.GetCrossings(a.Id);
            var chipStart = crossings.Where(c => points[c.PointId].Kind == PointKind.Start).Select(c => (DateTime?)(c.Last < gun ? gun : c.Last)).Min();
            Assert.Equal(r.FinishTime!.Value - gun, r.GunTime);
            // Revizyon 09: start matı okuması yoksa Mat Time boş.
            Assert.Equal(chipStart is DateTime s ? r.FinishTime!.Value - s : null, r.MatTime);
            Assert.True(r.MatTime is null || r.MatTime <= r.GunTime);
            Assert.Contains(crossings, c => points[c.PointId].Kind == PointKind.Finish && c.First == r.FinishTime);
            checkedCount++;
        }
        Assert.True(checkedCount >= 30);
        Assert.Equal(0, rt.PendingLines);
    }
}

public class XlsxTests
{
    [Fact]
    public void Excel_dosyasi_gecerli_zip_ve_metin_hucreleri_icerir()
    {
        using var dir = new TempDir();
        string path = dir.File("a.xlsx");
        Xlsx.Write(path, "Sonuçlar: 2026/12", ["gogus_no", "ad", "gun_time"],
            [["0042", "Ayşe <Yılmaz> & \"Koşu\"", "0:41:00.00"], ["7", "", "1:02:03.04"]]);

        using var zip = System.IO.Compression.ZipFile.OpenRead(path);
        string[] names = [.. zip.Entries.Select(e => e.FullName)];
        Assert.Contains("xl/worksheets/sheet1.xml", names);
        Assert.Contains("[Content_Types].xml", names);
        using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        string sheet = reader.ReadToEnd();
        var doc = System.Xml.Linq.XDocument.Parse(sheet); // geçerli XML
        Assert.Contains(">0042<", sheet);              // baştaki sıfır korunur (metin hücresi)
        Assert.Contains("Ayşe &lt;Yılmaz&gt; &amp; &quot;Koşu&quot;", sheet);
        Assert.Contains("r=\"C3\"", sheet);
        using var wb = new StreamReader(zip.GetEntry("xl/workbook.xml")!.Open());
        Assert.Contains("name=\"Sonuçlar_ 2026_12\"", wb.ReadToEnd()); // sayfa adındaki geçersiz karakterler
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(701, "ZZ")]
    [InlineData(702, "AAA")]
    public void Sutun_adlari(int index, string expected) => Assert.Equal(expected, Xlsx.ColumnName(index));

    [Fact]
    public async Task Sporcu_disa_aktarma_verilen_sirayla_excel_ve_csv_yazar()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File("x.tcc"), "X", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions());
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var a1 = rt.SaveAthlete(new Athlete(0, "0007", "058000000007", "Ali", "Kaya", race.Id, "TUR", "", "E", "30-34", null));
        var a2 = rt.SaveAthlete(new Athlete(0, "3", "058000000003", "Ayşe", "Demir", race.Id, "TUR", "", "K", "30-34", null));

        Assert.Equal(2, rt.ExportAthletes(dir.File("s.xlsx"), [a2.Id, a1.Id]));
        Assert.Equal(1, rt.ExportAthletes(dir.File("s.csv"), [a1.Id, 999]));

        string[] csv = File.ReadAllLines(dir.File("s.csv"));
        Assert.Equal(2, csv.Length);
        Assert.StartsWith("GERCEK;10K;;;0007;058000000007;Ali;Kaya", csv[1]);
        using var zip = System.IO.Compression.ZipFile.OpenRead(dir.File("s.xlsx"));
        using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        string sheet = reader.ReadToEnd();
        Assert.True(sheet.IndexOf("Ayşe", StringComparison.Ordinal) < sheet.IndexOf("Ali", StringComparison.Ordinal)); // sıra korunur
    }
}
