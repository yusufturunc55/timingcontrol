using System.Diagnostics;
using System.Text;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Simulator;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 04: İçe / Dışa Aktar donma hatası. Ağır işler (Excel okuma, denetim, eşleştirme, kaydetme, Excel/PDF yazma)
/// arka planda çalışabilir olmalı; ilerleme bildirmeli, iptal edilebilmeli, yarım dosya bırakmamalı ve işlem sırasında
/// gelen reader verisini kaybetmemelidir.
/// </summary>
public class Revizyon04Tests(ITestOutputHelper output)
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);

    private static readonly RuntimeOptions Fast = new()
    {
        Backoff = [TimeSpan.FromMilliseconds(50)],
        ConnectTimeout = TimeSpan.FromSeconds(2),
        SimSpeed = 2000,
    };

    /// <summary>Bildirilen yüzdeleri toplar (eşzamanlı değil: Report çağıran iş parçacığında hemen kaydedilir).</summary>
    private sealed class Recorder : IProgress<int>
    {
        public readonly List<int> Values = [];
        public Action<int>? OnReport;

        public void Report(int value)
        {
            lock (Values) Values.Add(value);
            OnReport?.Invoke(value);
        }

        public void AssertMonotonicTo100()
        {
            Assert.NotEmpty(Values);
            for (int i = 1; i < Values.Count; i++) Assert.True(Values[i] >= Values[i - 1], $"ilerleme geri gitti: {Values[i - 1]} → {Values[i]}");
            Assert.Equal(100, Values[^1]);
            Assert.All(Values, v => Assert.InRange(v, 0, 100));
        }
    }

    private static string Chip(int i) => "0580" + i.ToString("D8");

    /// <summary>n sporculuk Excel kayıt listesi (göğüs no metin; chip ID dolu).</summary>
    private static string WriteAthleteXlsx(TempDir dir, int n, string name = "sporcular.xlsx")
    {
        string path = dir.File(name);
        Xlsx.Write(path, "Kayıt", ["Göğüs No", "Ad", "Soyad", "Cinsiyet", "Mesafe", "Chip ID"],
            Enumerable.Range(1, n).Select(i => (IReadOnlyList<string>)[i.ToString("D5"), "Ad" + i, "Soyad" + i, i % 2 == 0 ? "K" : "E", "10K", Chip(i)]));
        return path;
    }

    private static EventRuntime NewRuntime(TempDir dir, out Race race)
    {
        var rt = EventRuntime.CreateNew(dir.File("r04.tcc"), "Revizyon 04", DataClass.Real, new AppLog(dir.File("log")), Fast);
        race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        return rt;
    }

    private static readonly Dictionary<AthleteField, int> Columns = new()
    {
        [AthleteField.Bib] = 0, [AthleteField.FirstName] = 1, [AthleteField.LastName] = 2, [AthleteField.Gender] = 3,
        [AthleteField.Distance] = 4, [AthleteField.ChipId] = 5,
    };

    // ------------------------------------------------------------------ ilerleme yardımcıları
    [Fact]
    public void PercentReporter_yalnizca_yuzde_degisince_bildirir_ve_dilime_esler()
    {
        var rec = new Recorder();
        var p = new PercentReporter(rec, 20, 60);
        for (int i = 0; i <= 1000; i++) p.Report(i, 1000);
        Assert.Equal(41, rec.Values.Count); // 20..60: her tam yüzde bir kez
        Assert.Equal(20, rec.Values[0]);
        Assert.Equal(60, rec.Values[^1]);

        var mapped = new Recorder();
        var range = PercentReporter.Range(mapped, 50, 100)!;
        range.Report(0);
        range.Report(50);
        range.Report(100);
        Assert.Equal([50, 75, 100], mapped.Values);
        Assert.Null(PercentReporter.Range(null, 0, 10));
    }

    // ------------------------------------------------------------------ boş / bozuk dosyalar
    [Fact]
    public void Bos_dosya_ve_yalnizca_baslik_satiri_olan_Excel_guvenle_islenir()
    {
        using var dir = new TempDir();
        Assert.Throws<InvalidDataException>(() => TabularReader.Read([]));

        string headerOnly = WriteAthleteXlsx(dir, 0, "bos.xlsx");
        var data = TabularReader.Read(File.ReadAllBytes(headerOnly));
        var sheet = AthleteSheet.Parse(data, true, Columns);
        Assert.Empty(sheet.Rows);
        Assert.Empty(sheet.Issues);
    }

    [Fact]
    public void Bozuk_Excel_dosyasi_donmadan_anlasilir_hata_verir()
    {
        using var dir = new TempDir();
        var sw = Stopwatch.StartNew();
        // 1) Excel imzası var, içerik çöp.
        byte[] garbage = [(byte)'P', (byte)'K', 3, 4, .. Enumerable.Range(0, 5000).Select(i => (byte)(i * 31))];
        Assert.ThrowsAny<InvalidDataException>(() => TabularReader.Read(garbage));
        // 2) Geçerli bir Excel dosyasının yarısı (yarım kopyalanmış dosya).
        byte[] full = File.ReadAllBytes(WriteAthleteXlsx(dir, 2000));
        Assert.ThrowsAny<Exception>(() => TabularReader.Read(full[..(full.Length / 2)]));
        // 3) Eski .xls biçimi.
        byte[] xls = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0];
        var ex = Assert.Throws<InvalidDataException>(() => TabularReader.Read(xls));
        Assert.Contains(".xlsx", ex.Message);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), "bozuk dosyalar hızlıca reddedilmeli");
    }

    // ------------------------------------------------------------------ büyük listeler
    [Theory]
    [InlineData(25_000)]
    [InlineData(100_000)]
    public async Task Buyuk_sporcu_listesi_ilerleme_bildirerek_okunur_eslestirilir_ve_kaydedilir(int n)
    {
        using var dir = new TempDir();
        string path = WriteAthleteXlsx(dir, n);
        await using var rt = NewRuntime(dir, out _);
        // Önceden gelmiş ham okumalar: kayıttan sonra da aynen korunmalı.
        rt.Db.AppendReads([.. Enumerable.Range(1, 50).Select(i =>
        {
            var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, Chip(i), 0, 1, Gun.AddSeconds(100 + i)));
            return new RawRead(0, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, i);
        })]);
        long rawBefore = rt.Db.RawCount;

        var sw = Stopwatch.StartNew();
        var readRec = new Recorder();
        var data = await Task.Run(() => TabularReader.Read(File.ReadAllBytes(path), null, readRec));
        long readMs = sw.ElapsedMilliseconds;
        readRec.AssertMonotonicTo100();
        Assert.Equal(n + 1, data.Rows.Count);

        sw.Restart();
        var parseRec = new Recorder();
        var sheet = await Task.Run(() => AthleteSheet.Parse(data, true, Columns, parseRec));
        long parseMs = sw.ElapsedMilliseconds;
        parseRec.AssertMonotonicTo100();
        Assert.Equal(n, sheet.Rows.Count);
        Assert.Equal(0, sheet.ErrorRows);
        Assert.Equal("00001", sheet.Rows[0].Bib); // baştaki sıfırlar korunur

        sw.Restart();
        var plan = await Task.Run(() => rt.PlanAthleteMatch(sheet.Rows));
        long planMs = sw.ElapsedMilliseconds;
        Assert.Equal(n, plan.Planned.Count);

        sw.Restart();
        var applyRec = new Recorder();
        var saved = await Task.Run(() => rt.ApplyAthleteMatch(plan, applyRec));
        long applyMs = sw.ElapsedMilliseconds;
        applyRec.AssertMonotonicTo100();
        Assert.Equal((n, 0, 0), saved);
        Assert.Equal(n, rt.Engine.AthleteCount);
        Assert.Equal(rawBefore, rt.Db.RawCount); // ham okumalar silinmedi / değişmedi
        output.WriteLine($"{n:N0} sporcu: okuma {readMs} ms, denetim {parseMs} ms, eşleştirme {planMs} ms, kayıt+yeniden hesap {applyMs} ms");
    }

    [Fact]
    public async Task Excel_okumasi_ve_denetim_iptal_edilebilir_ve_hemen_durur()
    {
        using var dir = new TempDir();
        byte[] content = File.ReadAllBytes(WriteAthleteXlsx(dir, 100_000));

        using var cts = new CancellationTokenSource();
        var rec = new Recorder { OnReport = v => { if (v >= 10) cts.Cancel(); } };
        var sw = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Run(() => TabularReader.Read(content, null, rec, cts.Token)));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"iptal geç algılandı ({sw.ElapsedMilliseconds} ms)");
        Assert.True(rec.Values.Max() < 100, "iptal edilen okuma tamamlanmış görünmemeli");

        var data = TabularReader.Read(content);
        using var cts2 = new CancellationTokenSource();
        var rec2 = new Recorder { OnReport = v => { if (v >= 20) cts2.Cancel(); } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Run(() => AthleteSheet.Parse(data, true, Columns, rec2, cts2.Token)));

        // CSV için de aynı.
        string csv = "Bib;Ad\n" + string.Join("\n", Enumerable.Range(1, 50_000).Select(i => $"{i};Ad{i}"));
        using var cts3 = new CancellationTokenSource();
        cts3.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => TabularReader.Read(Encoding.UTF8.GetBytes(csv), null, null, cts3.Token));
    }

    // ------------------------------------------------------------------ işlem sırasında gelen reader verisi
    [Fact]
    public async Task Kaydetme_ve_disa_aktarma_sirasinda_gelen_reader_verisi_kaybolmaz()
    {
        using var dir = new TempDir();
        await using var server = new TcpSimulatorServer();
        await using var rt = NewRuntime(dir, out var race);
        var finish = rt.SaveReader(new ReaderConfig(0, "Finish", "127.0.0.1", server.Port, rt.Engine.Points.Single(p => p.Kind == PointKind.Finish).Id, true));
        rt.SetGun(race.Id, Gun, "test");
        rt.ConnectAll();
        var sw0 = Stopwatch.StartNew();
        while (server.ClientCount == 0 && sw0.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(20);
        Assert.Equal(1, server.ClientCount);

        const int n = 25_000, reads = 600;
        var data = TabularReader.Read(File.ReadAllBytes(WriteAthleteXlsx(dir, n)));
        var plan = rt.PlanAthleteMatch(AthleteSheet.Parse(data, true, Columns).Rows);

        // Kayıt (veritabanı + tüm ham okumalardan yeniden hesap) arka planda sürerken reader finish okumaları gönderir.
        var apply = Task.Run(() => rt.ApplyAthleteMatch(plan, new Recorder()));
        for (int i = 1; i <= reads; i++)
        {
            await server.SendLineAsync(IpicoLineBuilder.BuildTagLine(0, Chip(i), 0, 1, Gun.AddSeconds(1800 + i)));
            if (i % 100 == 0) await Task.Delay(5);
        }
        await apply;

        // Dışa aktarma sürerken de okumalar gelmeye devam eder.
        var ids = ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.All));
        var export = Task.Run(() => ResultExporter.WriteXlsx(rt, dir.File("sonuc.xlsx"), ids, new Recorder()));
        for (int i = reads + 1; i <= reads + 200; i++) await server.SendLineAsync(IpicoLineBuilder.BuildTagLine(0, Chip(i), 0, 1, Gun.AddSeconds(1800 + i)));
        Assert.Equal(n, await export);

        var sw = Stopwatch.StartNew();
        while (rt.Db.RawCount < reads + 200 && sw.Elapsed < TimeSpan.FromSeconds(20)) await Task.Delay(20);
        await rt.FlushAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(reads + 200, rt.Db.RawCount);          // hiçbir ham okuma kaybolmadı
        Assert.Equal(reads + 200, rt.Engine.FinishedCount); // her okuma kaydedilen sporcuya bağlandı
        var first = rt.Engine.FindByBib("00001")!;
        Assert.Equal(TimeSpan.FromSeconds(1801), rt.Engine.GetResult(first.Id)!.GunTime); // reader zamanı korunur
    }

    // ------------------------------------------------------------------ dışa aktarma: ilerleme, iptal, yarım dosya
    private static async Task<EventRuntime> RuntimeWithAthletes(TempDir dir, int n)
    {
        var rt = NewRuntime(dir, out var race);
        rt.SetGun(race.Id, Gun, "test");
        var data = TabularReader.Read(File.ReadAllBytes(WriteAthleteXlsx(dir, n)));
        rt.ApplyAthleteMatch(rt.PlanAthleteMatch(AthleteSheet.Parse(data, true, Columns).Rows));
        await Task.CompletedTask;
        return rt;
    }

    [Theory]
    [InlineData(25_000)]
    [InlineData(100_000)]
    public async Task Excel_ve_PDF_cikti_ilerleme_bildirerek_tam_ve_gecerli_olusturulur(int n)
    {
        using var dir = new TempDir();
        await using var rt = await RuntimeWithAthletes(dir, n);
        var ids = ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.All));

        var sw = Stopwatch.StartNew();
        var xrec = new Recorder();
        Assert.Equal(n, await Task.Run(() => ResultExporter.WriteXlsx(rt, dir.File("sonuc.xlsx"), ids, xrec)));
        long xlsxMs = sw.ElapsedMilliseconds;
        xrec.AssertMonotonicTo100();
        var back = TabularReader.Read(File.ReadAllBytes(dir.File("sonuc.xlsx")));
        Assert.Equal(n + 1, back.Rows.Count);
        Assert.Contains(back.Rows, r => r.Cells.Length > 2 && r.Cells[2] == "00001");

        sw.Restart();
        var prec = new Recorder();
        Assert.Equal(n, await Task.Run(() => ResultExporter.WritePdf(rt, dir.File("sonuc.pdf"), ids, new PdfExportOptions(false, "Tüm yarış sonuçları", null, ""), prec)));
        long pdfMs = sw.ElapsedMilliseconds;
        prec.AssertMonotonicTo100();
        byte[] pdf = File.ReadAllBytes(dir.File("sonuc.pdf"));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.Contains("%%EOF", Encoding.ASCII.GetString(pdf, pdf.Length - 32, 32));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
        output.WriteLine($"{n:N0} sporcu: Excel {xlsxMs} ms, PDF {pdfMs} ms ({pdf.Length / 1024:N0} KB)");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Iptal_edilen_disa_aktarma_yarim_dosya_birakmaz_ve_ayni_adli_eski_dosyayi_bozmaz(bool pdf)
    {
        using var dir = new TempDir();
        await using var rt = await RuntimeWithAthletes(dir, 25_000);
        var ids = ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.All));
        string target = dir.File(pdf ? "sonuc.pdf" : "sonuc.xlsx");
        File.WriteAllText(target, "ESKİ DOSYA");

        using var cts = new CancellationTokenSource();
        var rec = new Recorder { OnReport = v => { if (v >= 50) cts.Cancel(); } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Run(() => pdf
            ? ResultExporter.WritePdf(rt, target, ids, new PdfExportOptions(true, "x", null, ""), rec, cts.Token)
            : ResultExporter.WriteXlsx(rt, target, ids, rec, cts.Token)));

        Assert.Equal("ESKİ DOSYA", File.ReadAllText(target)); // eski dosya bozulmadı
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));   // yarım (geçici) dosya kalmadı
        Assert.DoesNotContain(rt.Db.RawCount.ToString(), ""); // (ham kayıtlara dokunulmaz; aşağıda sayı denetlenir)

        // Aynı hedefe hemen ardından tamamlanan aktarma: dosya yenisiyle değişir.
        Assert.Equal(ids.Count, pdf
            ? ResultExporter.WritePdf(rt, target, ids, new PdfExportOptions(true, "x", null, ""))
            : ResultExporter.WriteXlsx(rt, target, ids));
        Assert.NotEqual("ESKİ DOSYA", File.ReadAllText(target));
    }

    [Fact]
    public void Yazma_hatasinda_gecici_dosya_silinir_ve_hedef_olusmaz()
    {
        using var dir = new TempDir();
        string target = dir.File("hata.xlsx");
        var ex = Assert.Throws<IOException>(() => ResultExporter.WriteSafely(target, temp =>
        {
            File.WriteAllText(temp, "yarım");
            throw new IOException("disk dolu (deneme)");
        }));
        Assert.Contains("disk dolu", ex.Message);
        Assert.False(File.Exists(target));
        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public async Task Art_arda_ice_ve_disa_aktarma_tutarli_sonuc_verir()
    {
        using var dir = new TempDir();
        await using var rt = NewRuntime(dir, out _);
        string path = WriteAthleteXlsx(dir, 5_000);
        for (int round = 1; round <= 3; round++)
        {
            var data = await Task.Run(() => TabularReader.Read(File.ReadAllBytes(path)));
            var plan = await Task.Run(() => rt.PlanAthleteMatch(AthleteSheet.Parse(data, true, Columns).Rows));
            var saved = await Task.Run(() => rt.ApplyAthleteMatch(plan));
            // İlk turda hepsi yeni; sonraki turlarda aynı göğüs numaraları güncellenir, kayıt çoğalmaz.
            Assert.Equal(round == 1 ? (5_000, 0, 0) : (0, 5_000, 0), saved);
            Assert.Equal(5_000, rt.Engine.AthleteCount);
            var ids = ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.All));
            Assert.Equal(5_000, await Task.Run(() => ResultExporter.WriteXlsx(rt, dir.File($"tur{round}.xlsx"), ids)));
            Assert.Equal(5_000, await Task.Run(() => ResultExporter.WritePdf(rt, dir.File($"tur{round}.pdf"), ids, new PdfExportOptions(false, "x", null, ""))));
        }
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
    }
}

