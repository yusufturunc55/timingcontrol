using System.Text;
using System.Text.RegularExpressions;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>Revizyon 03: Tag List onayı, sporcu eşleştirmesi, ham okumaların yeniden değerlendirilmesi ve dışa aktarma.</summary>
public class Revizyon03RuntimeTests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);
    private long _seq;

    private sealed class Setup : IAsyncDisposable
    {
        public required TempDir Dir;
        public required EventRuntime Rt;
        public required Race Race;
        public required int StartReader;
        public required int FinishReader;

        public async ValueTask DisposeAsync()
        {
            await Rt.DisposeAsync();
            Dir.Dispose();
        }
    }

    private static async Task<Setup> CreateAsync(DataClass cls = DataClass.Real)
    {
        var dir = new TempDir();
        var rt = TestEvents.CreateNew(dir.File("r03.tcc"), "Revizyon 03 Koşusu", cls, new AppLog(dir.File("log")), new RuntimeOptions());
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        TestEvents.AddStartToCourses(rt);
        var points = rt.Engine.Points;
        var s = rt.SaveReader(new ReaderConfig(0, "Start", "127.0.0.1", 10000, points.Single(p => p.Kind == PointKind.Start).Id, true));
        var f = rt.SaveReader(new ReaderConfig(0, "Finish", "127.0.0.1", 10001, points.Single(p => p.Kind == PointKind.Finish).Id, true));
        rt.SetGun(race.Id, Gun, "test");
        await Task.CompletedTask;
        return new Setup { Dir = dir, Rt = rt, Race = race, StartReader = s.Config.Id, FinishReader = f.Config.Id };
    }

    /// <summary>Ham okumayı diske yazar (reader'dan gelmiş gibi; okuma metni ve reader zamanı korunur).</summary>
    private void Read(Setup s, int readerId, string chip, double secondsAfterGun)
    {
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, Gun.AddSeconds(secondsAfterGun)));
        s.Rt.Db.AppendReads([new RawRead(readerId, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, ++_seq)]);
    }

    private static string WriteFile(Setup s, string name, string text)
    {
        string path = s.Dir.File(name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    private static TagListApprovalResult Approve(Setup s, string text, string name = "taglist.csv", int bibColumn = 1)
    {
        var (file, _) = s.Rt.AttachTagList(WriteFile(s, name, text));
        return s.Rt.ApproveTagList(file.Id, new TagListMapping(true, 0, bibColumn, null));
    }

    [Fact]
    public async Task Tag_List_onayi_tekil_chip_listesi_olusturur_ozgun_dosyaya_dokunmaz_ve_gecis_saymaz()
    {
        await using var s = await CreateAsync();
        // Revizyon 08: tekrar okuma, numarasız chip ve geçersiz chip içeren liste onaylanmaz; hiçbir şey silinmez/eklenmez.
        string dirty = "Chip;Bib\n058000000001;0001\n058000000001;0001\n058000000002;2\n058000000003;\nBAD;4\n";
        string dirtyPath = WriteFile(s, "tl-hatali.csv", dirty);
        byte[] dirtyBefore = File.ReadAllBytes(dirtyPath);
        var (dirtyFile, _) = s.Rt.AttachTagList(dirtyPath);
        var ex = Assert.Throws<InvalidOperationException>(() => s.Rt.ApproveTagList(dirtyFile.Id, new TagListMapping(true, 0, 1, null)));
        Assert.Contains("birden fazla okutulmuş", ex.Message);
        Assert.Empty(s.Rt.Engine.Athletes);
        Assert.False(s.Rt.IsTagListApproved(dirtyFile.Id));
        Assert.Equal(dirtyBefore, File.ReadAllBytes(dirtyPath));
        Assert.Equal(dirtyBefore, s.Rt.Db.GetTagListContent(dirtyFile.Id)); // saklanan kopya da değişmedi

        string text = "Chip;Bib\n058000000001;0001\n058000000002;2\n\n";
        string path = WriteFile(s, "tl.csv", text);
        byte[] before = File.ReadAllBytes(path);
        var (file, _) = s.Rt.AttachTagList(path);
        var r = s.Rt.ApproveTagList(file.Id, new TagListMapping(true, 0, 1, null));

        // Revizyon 05: koşu listesi göğüs numaralarından.
        Assert.Equal(2, r.Created);
        var athletes = s.Rt.Engine.Athletes;
        Assert.Equal(2, athletes.Count);
        Assert.Equal(["0001", "2"], athletes.OrderBy(a => a.ChipId).Select(a => a.Bib));
        Assert.All(athletes, a => Assert.True(a.IsChipOnly)); // sporcu bilgisi uydurulmaz
        Assert.All(athletes, a => Assert.Equal("Kayıtsız", a.DisplayName));
        Assert.All(athletes, a =>
        {
            var res = s.Rt.Engine.GetResult(a.Id)!;
            Assert.Equal(AthleteStatus.Registered, res.Status); // Tag List yüklemesi start/finish geçişi değildir
            Assert.Equal(0, res.ReadCount);
        });
        Assert.Equal(0, s.Rt.Db.RawCount);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(before, s.Rt.Db.GetTagListContent(file.Id));
        Assert.True(s.Rt.IsTagListApproved(file.Id));
        Assert.Equal(2, s.Rt.Db.GetTagListEntries().Count);
    }

    [Fact]
    public async Task Ayni_chipler_ikinci_kez_onaylaninca_listeye_tekrar_eklenmez()
    {
        await using var s = await CreateAsync();
        Approve(s, "Chip;Bib\n058000000001;1\n058000000002;2\n", "a.csv");
        var second = Approve(s, "Chip;Bib\n058000000002;2\n058000000003;3\n058000000004;1\n", "b.csv");
        // Revizyon 05: göğüs numarası başına bir satır; var olan numara yeniden eklenmez, farklı chip otomatik değiştirilmez.
        Assert.Equal(1, second.Created);
        Assert.Equal(2, second.AlreadyRegistered);
        Assert.Single(second.Notes); // bib 1 kayıtta chip ...001 ile: Tag List'teki ...004 bağlanmaz
        Assert.Equal(3, s.Rt.Engine.Athletes.Count);
        Assert.Equal("058000000001", s.Rt.Engine.FindByBib("1")!.ChipId);
        Assert.Null(s.Rt.Engine.FindByChip("058000000004"));
    }

    [Fact]
    public async Task Onaydan_once_bilinmeyen_chip_onaydan_sonra_yeniden_degerlendirilir()
    {
        await using var s = await CreateAsync();
        Read(s, s.FinishReader, "058000000001", 2400);
        s.Rt.Rebuild();
        Assert.Contains(s.Rt.Engine.GetUnknownTags(), u => ChipIds.Key(u.TagId) == "058000000001");

        Approve(s, "Chip;Bib\n058000000001;1\n");
        Assert.DoesNotContain(s.Rt.Engine.GetUnknownTags(), u => ChipIds.Key(u.TagId) == "058000000001");
        var a = s.Rt.Engine.FindByBib("1")!;
        // Revizyon 06: Tag List satırına mesafe kendiliğinden atanmaz; mesafe atanınca geçiş sonuca işlenir.
        Assert.Equal(Race.Unassigned, a.RaceId);
        Assert.Equal(AthleteStatus.Registered, s.Rt.Engine.GetResult(a.Id)!.Status);
        s.Rt.AssignRace([a.Id], s.Rt.Engine.Races.Single().Id);
        var res = s.Rt.Engine.GetResult(a.Id)!;
        Assert.Equal(AthleteStatus.Finished, res.Status);
        Assert.Equal(TimeSpan.FromSeconds(2400), res.GunTime);
        Assert.True(res.ChipStartMissing); // Revizyon 09: start matı okuması yok → Mat Time boş
        Assert.Null(res.MatTime);
        Assert.Equal(1, s.Rt.Db.RawCount); // ham okuma silinmedi/değişmedi
    }

    [Fact]
    public async Task Sporcu_listesi_eslestirilir_ve_gecisler_sporcuya_baglanir()
    {
        await using var s = await CreateAsync();
        Approve(s, "Chip;Bib\n058000000001;0101\n058000000002;0102\n"); // 058000000003 Tag List'te yok
        Read(s, s.StartReader, "058000000001", 10);
        Read(s, s.FinishReader, "058000000001", 3010);
        Read(s, s.FinishReader, "058000000003", 3100);
        s.Rt.Rebuild();

        var data = TabularReader.Read(Encoding.UTF8.GetBytes(
            "Bib;Ad;Soyad;Cinsiyet;Doğum Yılı;Kategori;Mesafe;Ülke;Kulüp;Chip\n" +
            "0101;Ayşe;Yılmaz;K;1990;K30-34;10K;TUR;Kulüp A;\n" +
            "0102;Ali;Kaya;E;1985;E40-44;10K;TUR;;\n" +
            "0103;Can;Öz;E;2000;E20-24;5K;TUR;;058000000003\n" +
            "0104;Ece;Su;K;1999;K20-24;5K;TUR;;\n"));
        var cols = AthleteSheet.SuggestColumns(data.Rows[0].Cells);
        var sheet = AthleteSheet.Parse(data, true, cols);
        var plan = s.Rt.PlanAthleteMatch(sheet.Rows);
        // Revizyon 05: Tag List onaylı → yalnızca koşu listesindeki numaralar güncellenir; 0103 ve 0104 eklenmez, raporlanır.
        Assert.True(plan.RestrictedToTagList);
        Assert.Equal(4, plan.TotalAthletes);
        Assert.Equal(2, plan.MatchedToRunList);
        Assert.Equal(2, plan.MatchedCount);
        Assert.Equal(["0103", "0104"], plan.NotInTagList.Select(i => i.Row.Bib));
        Assert.Empty(plan.UnregisteredRemaining);

        var (added, updated, merged) = s.Rt.ApplyAthleteMatch(plan);
        Assert.Equal((0, 2, 0), (added, updated, merged));
        var athletes = s.Rt.Engine.Athletes;
        Assert.Equal(2, athletes.Count); // Kayıtsız satır güncellenir; yeni satır açılmaz
        var ayse = s.Rt.Engine.FindByChip("058000000001")!;
        Assert.Equal(("0101", "Ayşe Yılmaz", "1990"), (ayse.Bib, ayse.FullName, ayse.BirthDate));
        var ayseResult = s.Rt.Engine.GetResult(ayse.Id)!;
        Assert.Equal(AthleteStatus.Finished, ayseResult.Status);
        Assert.Equal(TimeSpan.FromSeconds(3000), ayseResult.MatTime);
        Assert.Null(s.Rt.Engine.FindByBib("0103")); // Tag List'te olmayan sporcu otomatik eklenmedi
        Assert.Contains(s.Rt.Engine.GetUnknownTags(), u => ChipIds.Key(u.TagId) == "058000000003"); // Tag List'te olmayan chip: bilinmeyen kalır
        Assert.Equal(3, s.Rt.Db.RawCount);

        // Onaylanan eşleşmeler yerel veritabanına kaydedildi.
        Assert.Equal(2, s.Rt.Db.GetAthletes().Count);
        Assert.Equal("1990", s.Rt.Db.GetAthletes().Single(a => a.Bib == "0101").BirthDate);
    }

    [Fact]
    public async Task Gogus_numarasiz_tag_list_kaydi_acik_chip_ile_mevcut_sporcuya_birlestirilir()
    {
        await using var s = await CreateAsync();
        s.Rt.SaveAthlete(new Athlete(0, "55", "", "Deniz", "Ak", s.Race.Id, "", "", "", "", null));
        // Revizyon 08: göğüs numarasız Tag List kaydı onayı engeller; chip 055 Tag List'e yazılmadan okunmuş (bilinmeyen).
        Approve(s, "Chip;Bib\n058000000056;56\n");
        Read(s, s.FinishReader, "058000000055", 2000);
        s.Rt.Rebuild();
        Assert.Equal(2, s.Rt.Engine.Athletes.Count); // 55 + Tag List'teki 56

        var plan = s.Rt.PlanAthleteMatch([new SheetAthlete(2, "55", "Deniz", "Ak", "E", "", "", "10K", "", "", "058000000055")]);
        var (_, updated, merged) = s.Rt.ApplyAthleteMatch(plan);
        Assert.Equal((1, 0), (updated, merged)); // listede açıkça yazan chip mevcut sporcuya bağlandı
        var a = s.Rt.Engine.FindByBib("55")!;
        Assert.Equal(("55", "058000000055"), (a.Bib, a.ChipId));
        Assert.Equal(AthleteStatus.Finished, s.Rt.Engine.GetResult(a.Id)!.Status); // geçiş yeniden değerlendirildi
    }

    [Fact]
    public async Task Cakisan_satirlar_kaydedilmez()
    {
        await using var s = await CreateAsync();
        Approve(s, "Chip;Bib\n058000000001;1\n058000000002;2\n");
        var plan = s.Rt.PlanAthleteMatch(
        [
            new SheetAthlete(2, "1", "A", "B", "E", "", "", "10K", "", "", "058000000002"), // bib 1 kayıtta başka chip ile
            new SheetAthlete(3, "2", "C", "D", "E", "", "", "10K", "", "", ""),
        ]);
        Assert.Single(plan.ChipConflicts);
        s.Rt.ApplyAthleteMatch(plan);
        Assert.Equal("", s.Rt.Engine.FindByBib("1")!.FirstName); // sorunlu satır uygulanmadı
        Assert.Equal("C", s.Rt.Engine.FindByBib("2")!.FirstName);
    }

    // ------------------------------------------------------------ dışa aktarma

    private async Task<Setup> CreateWithResultsAsync(DataClass cls = DataClass.Real)
    {
        var s = await CreateAsync(cls);
        s.Rt.SaveAthlete(new Athlete(0, "0007", "058000000007", "Şükrü", "Çağlayan", s.Race.Id, "TUR", "İzmir Koşu", "E", "E30-34", null));
        s.Rt.SaveAthlete(new Athlete(0, "8", "058000000008", "Ayşe", "Işık", s.Race.Id, "TUR", "", "K", "K30-34", null));
        s.Rt.SaveAthlete(new Athlete(0, "9", "058000000009", "Gül", "Öztürk", s.Race.Id, "TUR", "", "K", "K30-34", null));
        Read(s, s.StartReader, "058000000007", 5);
        Read(s, s.FinishReader, "058000000007", 2405);
        Read(s, s.FinishReader, "058000000008", 2500); // start yok: chip = gun, "*"
        s.Rt.Rebuild();
        return s;
    }

    [Fact]
    public async Task Kapsam_secimi_dogru_sporculari_doner()
    {
        await using var s = await CreateWithResultsAsync();
        var rt = s.Rt;
        Assert.Equal(3, ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.All)).Count);
        Assert.Equal(2, ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.Finishers)).Count);
        Assert.Equal(2, ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.Category, Category: "k30-34")).Count);
        Assert.Equal(3, ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.Distance, s.Race.Id)).Count);
        int gul = rt.Engine.FindByBib("9")!.Id;
        Assert.Equal([gul], ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.Filtered, FilteredIds: [gul, 9999])));
        // Sıralama: genel sıraya göre (0007 birinci).
        Assert.Equal(["0007", "8", "9"], ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.All)).Select(id => rt.Engine.GetAthlete(id)!.Bib));
    }

    [Fact]
    public async Task Excel_ciktisi_gercek_xlsx_ve_istenen_sutunlarla_olusur()
    {
        await using var s = await CreateWithResultsAsync();
        // Revizyon 32: ara nokta sütunu yalnızca mesafenin KENDİ parkurundaki TP için açılır; nokta parkura Mesafe Düzenle ile eklenir.
        // (Önceden organizasyonun tüm noktaları sütun oluyordu: parkurda olmayan nokta da çıktıya giriyordu.)
        var course = s.Rt.GetCourse(s.Race.Id).Points;
        s.Rt.SaveCourse(s.Race.Id, [.. course.Take(course.Count - 1).Select(e => new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM)),
            new CourseEditItem(0, "5 km", PointKind.Checkpoint, 5000), new CourseEditItem(course[^1].Point.Id, course[^1].Point.Name, PointKind.Finish, 10000)]);
        var cp = s.Rt.Engine.Points.Single(p => p.Name == "5 km");
        s.Rt.Rebuild();
        string path = s.Dir.File("sonuc.xlsx");
        var ids = ResultExporter.SelectAthletes(s.Rt, new ExportRequest(ExportScope.All));
        Assert.Equal(3, ResultExporter.WriteXlsx(s.Rt, path, ids));

        byte[] bytes = File.ReadAllBytes(path);
        Assert.True(TabularReader.IsXlsx(bytes));
        var data = TabularReader.Read(bytes);
        Assert.Equal(["Genel Sıra", "Kategori Sırası", "Göğüs No", "Chip ID", "Ad Soyad", "Cinsiyet", "Kategori", "Mesafe", "Ülke", "Kulüp", "Gun Time", "Mat Time", cp.Name, "Yarış Durumu"],
            data.Rows[0].Cells);
        var first = data.Rows[1];
        Assert.Equal(("1", "1", "0007", "058000000007", "Şükrü Çağlayan", "Bitirdi"), (first.Cell(0), first.Cell(1), first.Cell(2), first.Cell(3), first.Cell(4), first.Cell(13)));
        Assert.Equal("İzmir Koşu", first.Cell(9));
        Assert.Equal("0:40:05.00", first.Cell(10)); // gun time: silahtan finish'e
        Assert.Equal("0:40:00.00", first.Cell(11)); // Mat Time: start matından finish'e
        Assert.Equal("", data.Rows[2].Cell(11)); // Revizyon 09: start matı yok → Mat Time boş (tahmin edilmez)
        Assert.NotEqual("", data.Rows[2].Cell(10)); // Gun Time yine de hesaplanır
        Assert.Equal(("9", "Kayıtlı"), (data.Rows[3].Cell(2), data.Rows[3].Cell(13)));
    }

    [Fact]
    public async Task Simulasyon_ciktisi_acikca_isaretlenir()
    {
        await using var s = await CreateWithResultsAsync(DataClass.Sim);
        string xlsx = s.Dir.File("sim.xlsx");
        ResultExporter.WriteXlsx(s.Rt, xlsx, ResultExporter.SelectAthletes(s.Rt, new ExportRequest(ExportScope.All)));
        Assert.Contains("SİMÜLASYON", TabularReader.Read(File.ReadAllBytes(xlsx)).Format);
        string pdf = s.Dir.File("sim.pdf");
        ResultExporter.WritePdf(s.Rt, pdf, ResultExporter.SelectAthletes(s.Rt, new ExportRequest(ExportScope.All)), new PdfExportOptions(false, "Tüm yarış sonuçları", null, ""));
        Assert.Contains("SİMÜLASYON", PdfInspector.Load(pdf).AllText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PDF_ciktisi_gecerli_A4_Turkce_metinli_ve_sayfa_numarali(bool landscape)
    {
        await using var s = await CreateWithResultsAsync();
        // Çok sayfa için kalabalık liste
        for (int i = 100; i < 260; i++) s.Rt.SaveAthlete(new Athlete(0, i.ToString(), "", "Sporcu" + i, "Ğİşçöü", s.Race.Id, "", "", "E", "E20-24", null));
        string path = s.Dir.File(landscape ? "yatay.pdf" : "dikey.pdf");
        var ids = ResultExporter.SelectAthletes(s.Rt, new ExportRequest(ExportScope.All));
        var logo = new PdfImage(2, 2, [255, 102, 0, 255, 102, 0, 0, 0, 0, 0, 0, 0], [255, 255, 0, 255]);
        Assert.Equal(163, ResultExporter.WritePdf(s.Rt, path, ids, new PdfExportOptions(landscape, "Tüm yarış sonuçları", logo, "Şirket")));

        var pdf = PdfInspector.Load(path);
        pdf.AssertStructure();
        Assert.True(pdf.PageCount >= 2, $"sayfa {pdf.PageCount}");
        var (w, h) = pdf.MediaBox;
        Assert.Equal(landscape ? (841.89, 595.28) : (595.28, 841.89), (w, h));
        for (int p = 0; p < pdf.PageCount; p++)
        {
            string text = pdf.PageText(p);
            Assert.Contains($"Sayfa {p + 1} / {pdf.PageCount}", text);
            Assert.Contains("Revizyon 03 Koşusu", text);
            Assert.Contains("Tüm yarış sonuçları", text);
            Assert.Contains("/Im1 Do", pdf.PageContent(p)); // logo her sayfada
        }
        string first = pdf.PageText(0);
        foreach (string expected in new[] { "Sıra", "Göğüs No", "Ad Soyad", "Kategori", "Gun Time", "Mat Time", "Durum", "Şükrü Çağlayan", "Ayşe Işık", "0007", "Bitirdi" })
        {
            Assert.Contains(expected, first);
        }
        if (landscape) Assert.Contains("İzmir Koşu", first);
        Assert.Contains("Ğİşçöü", pdf.AllText);
        Assert.DoesNotContain("�", pdf.AllText); // her glifin Unicode karşılığı var (metin kopyalanabilir/aranabilir)
    }
}

/// <summary>Testler için yalın PDF denetleyici: xref ofsetleri, sayfa ağacı ve ToUnicode ile metin çıkarma.</summary>
internal sealed class PdfInspector
{
    private readonly string _s;
    private readonly Dictionary<int, string> _objects = [];
    private readonly List<int> _pages = [];
    private readonly Dictionary<string, Dictionary<string, string>> _maps = []; // /F1 → gid → metin

    private PdfInspector(byte[] bytes)
    {
        _s = Encoding.Latin1.GetString(bytes);
        foreach (Match m in Regex.Matches(_s, @"(?m)^(\d+) 0 obj\n"))
        {
            int id = int.Parse(m.Groups[1].Value);
            int end = _s.IndexOf("\nendobj\n", m.Index, StringComparison.Ordinal);
            _objects[id] = _s.Substring(m.Index + m.Length, end - m.Index - m.Length);
        }
        var kids = Regex.Match(_objects[2], @"/Kids \[([^\]]*)\]").Groups[1].Value;
        _pages.AddRange(Regex.Matches(kids, @"(\d+) 0 R").Select(x => int.Parse(x.Groups[1].Value)));
        var res = Regex.Match(_objects[_pages[0]], @"/Font << /F1 (\d+) 0 R /F2 (\d+) 0 R >>");
        _maps["F1"] = ReadMap(int.Parse(res.Groups[1].Value));
        _maps["F2"] = ReadMap(int.Parse(res.Groups[2].Value));
    }

    public static PdfInspector Load(string path) => new(File.ReadAllBytes(path));

    public int PageCount => _pages.Count;

    public (double W, double H) MediaBox
    {
        get
        {
            var m = Regex.Match(_objects[_pages[0]], @"/MediaBox \[0 0 ([\d.]+) ([\d.]+)\]");
            return (double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    private string StreamData(int id)
    {
        string body = _objects[id];
        int start = body.IndexOf("stream\n", StringComparison.Ordinal) + 7;
        int end = body.LastIndexOf("\nendstream", StringComparison.Ordinal);
        return body[start..end];
    }

    private Dictionary<string, string> ReadMap(int type0)
    {
        int toUni = int.Parse(Regex.Match(_objects[type0], @"/ToUnicode (\d+) 0 R").Groups[1].Value);
        var map = new Dictionary<string, string>();
        foreach (Match m in Regex.Matches(StreamData(toUni), @"<([0-9A-F]{4})> <([0-9A-F]+)>"))
        {
            string hex = m.Groups[2].Value;
            var chars = Enumerable.Range(0, hex.Length / 4).Select(i => (char)Convert.ToInt32(hex.Substring(i * 4, 4), 16));
            map[m.Groups[1].Value] = new string([.. chars]);
        }
        return map;
    }

    public string PageContent(int page)
    {
        int content = int.Parse(Regex.Match(_objects[_pages[page]], @"/Contents (\d+) 0 R").Groups[1].Value);
        return StreamData(content);
    }

    public string PageText(int page)
    {
        var sb = new StringBuilder();
        foreach (Match m in Regex.Matches(PageContent(page), @"/(F[12]) [\d.]+ Tf [-\d.]+ [-\d.]+ Td <([0-9A-F]*)> Tj"))
        {
            var map = _maps[m.Groups[1].Value];
            string hex = m.Groups[2].Value;
            for (int i = 0; i < hex.Length; i += 4) sb.Append(map.TryGetValue(hex.Substring(i, 4), out string? t) ? t : "�");
            sb.Append('\n');
        }
        return sb.ToString();
    }

    public string AllText => string.Concat(Enumerable.Range(0, PageCount).Select(PageText));

    /// <summary>Başlık, xref tablosundaki her ofsetin doğru nesneyi göstermesi, startxref ve trailer.</summary>
    public void AssertStructure()
    {
        Assert.StartsWith("%PDF-1.4", _s);
        Assert.EndsWith("%%EOF\n", _s);
        long startxref = long.Parse(Regex.Match(_s, @"startxref\n(\d+)\n%%EOF\n$").Groups[1].Value);
        Assert.Equal("xref", _s.Substring((int)startxref, 4));
        var header = Regex.Match(_s[(int)startxref..], @"^xref\n0 (\d+)\n");
        int size = int.Parse(header.Groups[1].Value);
        var entries = Regex.Matches(_s[((int)startxref + header.Length)..], @"(\d{10}) (\d{5}) ([nf]) \n").Take(size).ToList();
        Assert.Equal(size, entries.Count);
        for (int id = 1; id < size; id++)
        {
            Assert.Equal("n", entries[id].Groups[3].Value);
            int off = int.Parse(entries[id].Groups[1].Value);
            Assert.StartsWith($"{id} 0 obj\n", _s.Substring(off, 20));
        }
        Assert.Contains($"/Size {size} /Root 1 0 R", _s);
        Assert.Contains("/Type /Catalog /Pages 2 0 R", _objects[1]);
        Assert.Contains($"/Count {PageCount}", _objects[2]);
        // Yazı tipleri gömülü ve alt küme
        Assert.Equal(2, Regex.Matches(_s, @"/FontFile2 \d+ 0 R").Count);
        Assert.Matches(@"/BaseFont /[A-Z]{6}\+", _s);
        // Akış uzunlukları doğru
        foreach (var (id, body) in _objects)
        {
            var len = Regex.Match(body, @"^<< /Length (\d+)");
            if (!len.Success) continue;
            Assert.Equal(int.Parse(len.Groups[1].Value), StreamData(id).Length);
        }
    }
}
