using System.IO.Compression;
using System.Xml.Linq;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 37: Dışa Aktar ekranında mesafe ve kategori süzgeçleri kapsam türünden bağımsız; kategori listesi seçilen mesafenin GERÇEK
/// yaş kategorileri (cinsiyet karışmaz); kapsam metni ve aktarılacak sporcu sayısı dosya içeriğiyle birebir. SENTETİK yarış (gerçek veri yok).
/// Kurgu: 10K (6 sporcu: E/K, 30-34 / 35-39) ve 5K (4 sporcu: K, 35-39 / 40-44); Finish okuması 10K'da 1–4, 5K'da 501–503.
/// </summary>
public class Revizyon37DisaAktarTests(ITestOutputHelper output)
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);
    private long _seq;

    private sealed class Setup : IAsyncDisposable
    {
        public required TempDir Dir;
        public required EventRuntime Rt;
        public required Race K10, K5;

        public async ValueTask DisposeAsync()
        {
            await Rt.DisposeAsync();
            Dir.Dispose();
        }
    }

    private static string Chip(int n) => "0581" + n.ToString("D8");

    private Setup Create()
    {
        var dir = new TempDir();
        var rt = TestEvents.CreateNew(dir.File(RaceFolder.DbFileName), "Revizyon 37 Test Koşusu", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false });
        rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        rt.SaveRace(new Race(0, "5K", 2, 5000, 1, null, 0));
        rt.ImportAthletes([
            new ImportedAthlete("1", Chip(1), "Ad1", "Soyad", "10K", "TUR", "", "E", "30-34"),
            new ImportedAthlete("2", Chip(2), "Ad2", "Soyad", "10K", "TUR", "", "K", "30-34"),
            new ImportedAthlete("3", Chip(3), "Ad3", "Soyad", "10K", "TUR", "", "E", "35-39"),
            new ImportedAthlete("4", Chip(4), "Ad4", "Soyad", "10K", "TUR", "", "K", "35-39"),
            new ImportedAthlete("5", Chip(5), "Ad5", "Soyad", "10K", "TUR", "", "K", "35-39"),
            new ImportedAthlete("6", Chip(6), "Ad6", "Soyad", "10K", "TUR", "", "E", ""),
            new ImportedAthlete("501", Chip(501), "Ad501", "Soyad", "5K", "TUR", "", "K", "35-39"),
            new ImportedAthlete("502", Chip(502), "Ad502", "Soyad", "5K", "TUR", "", "K", "40-44"),
            new ImportedAthlete("503", Chip(503), "Ad503", "Soyad", "5K", "TUR", "", "K", "40-44"),
            new ImportedAthlete("504", Chip(504), "Ad504", "Soyad", "5K", "TUR", "", "K", "40-44"),
        ]);
        var k10 = rt.Engine.Races.Single(r => r.Name == "10K");
        var k5 = rt.Engine.Races.Single(r => r.Name == "5K");
        rt.SetGun(k10.Id, Gun, "test");
        rt.SetGun(k5.Id, Gun, "test");
        int finish = rt.SaveReader(new ReaderConfig(0, "Finish", "127.0.0.1", 14000, rt.MainFinish!.Id, true)).Config.Id;
        var reads = new[] { 1, 2, 3, 4, 501, 502, 503 }.Select(n =>
        {
            var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, Chip(n), 0, 1, Gun.AddMinutes(n > 500 ? 25 : 45).AddSeconds(n % 100)));
            return new RawRead(finish, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, Interlocked.Increment(ref _seq));
        }).ToList();
        rt.Db.AppendReads(reads);
        rt.Rebuild();
        return new Setup { Dir = dir, Rt = rt, K10 = k10, K5 = k5 };
    }

    private static List<string> Bibs(EventRuntime rt, IEnumerable<int> ids) => [.. ids.Select(id => rt.Engine.GetAthlete(id)!.Bib)];

    /// <summary>Excel dosyasındaki sonuç sayfalarının (Veri türleri hariç) göğüs no sütunu (C) — başlık satırı hariç.</summary>
    private static List<string> XlsxBibs(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var wb = XDocument.Load(zip.GetEntry("xl/workbook.xml")!.Open());
        var names = wb.Descendants(ns + "sheet").Select(s => s.Attribute("name")!.Value).ToList();
        var bibs = new List<string>();
        for (int i = 0; i < names.Count; i++)
        {
            if (names[i].Contains("Veri türleri", StringComparison.Ordinal)) continue;
            var sheet = XDocument.Load(zip.GetEntry($"xl/worksheets/sheet{i + 1}.xml")!.Open());
            foreach (var row in sheet.Descendants(ns + "row").Skip(1))
            {
                var cell = row.Elements(ns + "c").FirstOrDefault(c => c.Attribute("r")!.Value == "C" + row.Attribute("r")!.Value);
                if (cell is not null) bibs.Add(string.Concat(cell.Descendants(ns + "t").Select(t => t.Value)));
            }
        }
        return bibs;
    }

    /// <summary>Seçim → Excel dosyası → dosyadaki göğüs numaraları seçimle birebir (sıra dahil) ve sayı aynı.</summary>
    private void AssertExcelMatches(Setup s, ExportRequest req, string[] expectedBibs, string expectedLabel)
    {
        var rt = s.Rt;
        var ids = ResultExporter.SelectAthletes(rt, req);
        string label = ResultExporter.ScopeLabel(rt, req);
        output.WriteLine($"{label}: {ids.Count} sporcu ({string.Join(", ", Bibs(rt, ids))})");
        Assert.Equal(expectedLabel, label);
        Assert.Equal(expectedBibs.Order(StringComparer.Ordinal), Bibs(rt, ids).Order(StringComparer.Ordinal));
        string xlsx = s.Dir.File($"x{Guid.NewGuid():N}.xlsx");
        Assert.Equal(ids.Count, ResultExporter.WriteXlsx(rt, xlsx, ids));
        Assert.Equal(Bibs(rt, ids), XlsxBibs(xlsx));
    }

    // ------------------------------------------------------------------ 1–4) tüm / mesafe / kategori / birlikte

    [Fact]
    public async Task Tum_sonuclar_mesafe_kategori_ve_birlikte_Excel_icerigiyle_birebir()
    {
        await using var s = Create();
        AssertExcelMatches(s, new ExportRequest(ExportScope.All), ["1", "2", "3", "4", "5", "6", "501", "502", "503", "504"], "Tüm yarış sonuçları");
        AssertExcelMatches(s, new ExportRequest(ExportScope.All, s.K10.Id), ["1", "2", "3", "4", "5", "6"], "10K / Tüm kategoriler");
        AssertExcelMatches(s, new ExportRequest(ExportScope.All, 0, "35-39"), ["3", "4", "5", "501"], "Tüm mesafeler / 35-39");
        AssertExcelMatches(s, new ExportRequest(ExportScope.All, s.K5.Id, "35-39"), ["501"], "5K / 35-39");
        AssertExcelMatches(s, new ExportRequest(ExportScope.All, s.K10.Id, "35-39"), ["3", "4", "5"], "10K / 35-39");
        // Mesafede olmayan kategori: boş (dosya yazılmaz; ekran "aktarılacak sporcu yok" der).
        Assert.Empty(ResultExporter.SelectAthletes(s.Rt, new ExportRequest(ExportScope.All, s.K10.Id, "40-44")));
        // Kategori büyük / küçük harf ve boşluk duyarsız.
        Assert.Equal(3, ResultExporter.SelectAthletes(s.Rt, new ExportRequest(ExportScope.All, s.K10.Id, " 35-39 ")).Count);
    }

    // ------------------------------------------------------------------ 5) kategori listesi mesafeye göre; cinsiyet karışmaz

    [Fact]
    public async Task Kategori_listesi_secilen_mesafenin_gercek_kategorileri_cinsiyet_karismaz()
    {
        await using var s = Create();
        var rt = s.Rt;
        Assert.Equal(["30-34", "35-39", "40-44"], ResultExporter.CategoriesOf(rt, 0));
        Assert.Equal(["30-34", "35-39"], ResultExporter.CategoriesOf(rt, s.K10.Id));
        Assert.Equal(["35-39", "40-44"], ResultExporter.CategoriesOf(rt, s.K5.Id));
        foreach (int raceId in new[] { 0, s.K10.Id, s.K5.Id })
        {
            var list = ResultExporter.CategoriesOf(rt, raceId);
            Assert.DoesNotContain("E", list);                 // cinsiyet kategori listesine girmez
            Assert.DoesNotContain("K", list);
            Assert.DoesNotContain("", list);                  // boş kategori seçenek olmaz ("Tüm kategoriler" ayrı)
        }
        // Kategori süzgeci yalnızca yaş kategorisi alanına bakar: cinsiyet değeri kategori olarak hiçbir sporcu seçmez.
        Assert.Empty(ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.All, 0, "K")));
    }

    // ------------------------------------------------------------------ 6) finish yapanlar ve filtrelenmiş liste süzgeçlerle

    [Fact]
    public async Task Finish_yapanlar_ve_filtrelenmis_liste_de_mesafe_ve_kategoriyle_suzulur()
    {
        await using var s = Create();
        var rt = s.Rt;
        AssertExcelMatches(s, new ExportRequest(ExportScope.Finishers), ["1", "2", "3", "4", "501", "502", "503"], "Sadece finish yapan sporcular");
        AssertExcelMatches(s, new ExportRequest(ExportScope.Finishers, s.K10.Id, "35-39"), ["3", "4"], "Sadece finish yapan sporcular — 10K / 35-39");
        AssertExcelMatches(s, new ExportRequest(ExportScope.Finishers, s.K5.Id), ["501", "502", "503"], "Sadece finish yapan sporcular — 5K / Tüm kategoriler");

        // Filtrelenmiş liste: ekrandaki sıra korunur, süzgeçler kesişim olarak uygulanır.
        var screen = new[] { "504", "5", "1", "503", "3" }.Select(b => rt.Engine.FindByBib(b)!.Id).ToList();
        var req = new ExportRequest(ExportScope.Filtered, s.K10.Id, "", screen);
        Assert.Equal(["5", "1", "3"], Bibs(rt, ResultExporter.SelectAthletes(rt, req)));
        Assert.Equal("Mevcut filtrelenmiş sonuç listesi — 10K / Tüm kategoriler", ResultExporter.ScopeLabel(rt, req));
        Assert.Equal(["5", "3"], Bibs(rt, ResultExporter.SelectAthletes(rt, req with { Category = "35-39" })));
        Assert.Equal(["504", "5", "1", "503", "3"], Bibs(rt, ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.Filtered, FilteredIds: screen))));
    }

    // ------------------------------------------------------------------ 7) eski kapsam türleri (asistan / önceki çağrılar) değişmedi

    [Fact]
    public async Task Eski_mesafe_ve_kategori_kapsamlari_ayni_sonucu_verir()
    {
        await using var s = Create();
        var rt = s.Rt;
        Assert.Equal(6, ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.Distance, s.K10.Id)).Count);
        Assert.Equal(4, ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.Category, Category: "35-39")).Count);
        Assert.Empty(ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.Distance)));             // mesafe seçilmeden: hiçbiri (önceki davranış)
        Assert.Empty(ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.Category)));
        Assert.Equal("10K / Tüm kategoriler", ResultExporter.ScopeLabel(rt, new ExportRequest(ExportScope.Distance, s.K10.Id)));
    }

    // ------------------------------------------------------------------ 8) PDF

    [Fact]
    public async Task PDF_secilen_mesafe_ve_kategoriyle_ayni_sporculari_yazar()
    {
        await using var s = Create();
        var rt = s.Rt;
        foreach (var req in new[]
                 {
                     new ExportRequest(ExportScope.All), new ExportRequest(ExportScope.All, s.K10.Id), new ExportRequest(ExportScope.All, 0, "40-44"),
                     new ExportRequest(ExportScope.All, s.K10.Id, "35-39"),
                 })
        {
            var ids = ResultExporter.SelectAthletes(rt, req);
            // PDF ve Excel aynı tabloyu kullanır: tablodaki göğüs numaraları seçimle birebir.
            var table = ResultExporter.BuildTable(rt, ids);
            Assert.Equal(Bibs(rt, ids), table.Sections.SelectMany(x => x.Rows).Select(r => r[ResultExporter.ColBib]).ToList());
            foreach (bool landscape in new[] { false, true })
            {
                string pdf = s.Dir.File($"p{Guid.NewGuid():N}.pdf");
                Assert.Equal(ids.Count, ResultExporter.WritePdf(rt, pdf, ids, new PdfExportOptions(landscape, ResultExporter.ScopeLabel(rt, req), null, "")));
                Assert.True(new FileInfo(pdf).Length > 1000);
                Assert.StartsWith("%PDF", File.ReadAllText(pdf)[..8]);
            }
            output.WriteLine($"PDF {ResultExporter.ScopeLabel(rt, req)}: {ids.Count} sporcu (dikey + yatay).");
        }
    }
}
