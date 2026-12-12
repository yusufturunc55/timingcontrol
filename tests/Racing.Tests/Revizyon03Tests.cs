using System.IO.Compression;
using System.Text;
using Timing.Racing;

namespace Racing.Tests;

/// <summary>Revizyon 03: Tag List veri kontrolü, tablo okuma (CSV/XLSX), sporcu listesi ve eşleştirme kuralları.</summary>
public class TagListAnalysisTests
{
    private static TabularData Csv(string text, char? delimiter = null) => TabularReader.Read(new UTF8Encoding(false).GetBytes(text), delimiter);

    private static TagListAnalysis Analyze(string text, int bibColumn = 1, bool header = true) =>
        TagListAnalyzer.Analyze(Csv(text), new TagListMapping(header, 0, bibColumn, null));

    [Fact]
    public void Tekrar_okunan_chip_listeye_bir_kez_girer_ve_sayilari_raporlanir()
    {
        var a = Analyze("Chip;Bib\n058000000001;1\n058000000001;1\n058000000002;2\n058000000001;1\n");
        Assert.Equal(4, a.TotalRecords);
        Assert.Equal(2, a.UniqueChips);
        Assert.Equal(1, a.MultiReadChips);
        Assert.Equal(2, a.ExtraReads);
        Assert.Equal(["058000000001", "058000000002"], a.Entries.Select(e => e.ChipId));
        var dup = Assert.Single(a.Duplicates);
        Assert.Equal(("058000000001", "1", 3, "2, 3, 5"), (dup.ChipId, dup.Bibs, dup.Count, dup.Lines));
        Assert.Equal(3, a.Entries[0].ReadCount);
    }

    [Fact]
    public void Buyuk_kucuk_harf_farki_ayni_chip_sayilir_ama_ilk_metin_korunur()
    {
        var a = Analyze("chip\n058abcdef001\n058ABCDEF001\n", bibColumn: -1);
        var e = Assert.Single(a.Entries);
        Assert.Equal("058abcdef001", e.ChipId);
        Assert.Equal(2, e.ReadCount);
    }

    [Fact]
    public void Ayni_chip_iki_farkli_gogus_numarasina_atanmissa_otomatik_duzeltilmez()
    {
        var a = Analyze("Chip;Bib\n058000000001;10\n058000000001;11\n058000000002;12\n");
        var c = Assert.Single(a.ChipToManyBibs);
        Assert.Equal(("058000000001", "10, 11"), (c.Key, c.Values));
        var e = a.Entries.Single(x => x.ChipId == "058000000001");
        Assert.Equal("", e.Bib); // tahmin edilmez: boş bırakılır
        Assert.Contains("10, 11", e.Conflict);
        Assert.Equal("12", a.Entries.Single(x => x.ChipId == "058000000002").Bib);
    }

    [Fact]
    public void Ayni_gogus_numarasi_farkli_chiplere_atanmissa_ikisi_de_numarasiz_kalir()
    {
        var a = Analyze("Chip;Bib\n058000000001;7\n058000000002;7\n058000000003;8\n");
        var c = Assert.Single(a.BibToManyChips);
        Assert.Equal("7", c.Key);
        Assert.All(a.Entries.Where(e => e.ChipId != "058000000003"), e => Assert.Equal("", e.Bib));
        Assert.Equal(3, a.Entries.Count); // chip kaybolmaz
    }

    [Fact]
    public void Gecersiz_ve_bos_kayitlar_satir_numarasiyla_raporlanir_ve_listeye_girmez()
    {
        var a = Analyze("Chip;Bib\n058000000001;1\nXYZ;2\n\n;3\n05800000000G;4\n0580000000011;5\n");
        Assert.Equal(4, a.TotalRecords);
        Assert.Equal(3, a.InvalidChips);
        Assert.Equal(2, a.EmptyRecords);
        Assert.Single(a.Entries);
        Assert.Equal([3, 5, 6, 7], a.Problems.Select(p => p.LineNo).Order());
    }

    [Fact]
    public void Basliksiz_tek_sutunlu_liste_okunur()
    {
        var data = Csv("058000000001\r\n058000000002\r\n");
        Assert.Equal('\0', data.Delimiter);
        var a = TagListAnalyzer.Analyze(data, new TagListMapping(false, 0, -1, null));
        Assert.Equal(2, a.UniqueChips);
        Assert.False(a.HasBibColumn);
    }

    [Fact]
    public void Gogus_numarasindaki_bastaki_sifirlar_korunur()
    {
        // Chip sütunu 1, göğüs no sütunu 0
        var a = TagListAnalyzer.Analyze(Csv("Bib;Chip\n0007;058000000007\n007;058000000008\n"), new TagListMapping(true, 1, 0, null));
        Assert.Equal(["0007", "007"], a.Entries.Select(e => e.Bib));
        Assert.Empty(a.BibToManyChips); // "0007" ile "007" farklı numaralardır
    }

    [Fact]
    public void Bos_dosya_hata_verir()
    {
        Assert.Throws<InvalidDataException>(() => TabularReader.Read([]));
        var a = TagListAnalyzer.Analyze(Csv("\n\n\n", '\0'), new TagListMapping(false, 0, -1, null));
        Assert.Empty(a.Entries);
        Assert.Equal(3, a.EmptyRecords);
    }

    [Fact]
    public void Chip_sutunu_secilmeden_analiz_yapilmaz() =>
        Assert.Throws<ArgumentException>(() => TagListAnalyzer.Analyze(Csv("a;b\n1;2"), new TagListMapping(true, -1, 1, null)));

    [Fact]
    public void Buyuk_liste_hizli_ve_dogru_analiz_edilir()
    {
        var sb = new StringBuilder("Chip;Bib\n");
        for (int i = 1; i <= 24000; i++) sb.Append("058").Append(i.ToString("X9")).Append(';').Append(i).Append('\n');
        for (int i = 1; i <= 1000; i++) sb.Append("058").Append(i.ToString("X9")).Append(';').Append(i).Append('\n'); // tekrar okuma
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var a = Analyze(sb.ToString());
        sw.Stop();
        Assert.Equal(25000, a.TotalRecords);
        Assert.Equal(24000, a.UniqueChips);
        Assert.Equal(1000, a.MultiReadChips);
        Assert.Equal(1000, a.ExtraReads);
        Assert.Empty(a.ChipToManyBibs);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"süre {sw.Elapsed}");
    }

    [Theory]
    [InlineData("a;b;c\n1;2;3\n4;5;6", ';')]
    [InlineData("a,b,c\n1,2,3\n4,5,6", ',')]
    [InlineData("a\tb\n1\t2\n3\t4", '\t')]
    [InlineData("a|b\n1|2", '|')]
    [InlineData("058000000001\n058000000002", '\0')]
    public void Ayirici_otomatik_algilanir(string text, char expected) => Assert.Equal(expected, Csv(text).Delimiter);

    [Fact]
    public void Eski_xls_bicimi_acik_mesajla_reddedilir()
    {
        byte[] xls = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0];
        var ex = Assert.Throws<InvalidDataException>(() => TabularReader.Read(xls));
        Assert.Contains(".xlsx", ex.Message);
    }
}

public class XlsxReadWriteTests
{
    [Fact]
    public void Yazilan_xlsx_geri_okunur_metinler_ve_bastaki_sifirlar_korunur()
    {
        string path = Path.Combine(Path.GetTempPath(), "tcc-tests", Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            Xlsx.Write(path, "Sonuçlar", ["Bib", "Chip", "Ad Soyad", "Süre"],
                [["0007", "058000000007", "Şükrü Çağlayan <&>", "01:02:03.45"], ["", "058000000008", "İğde Öz", ""]], [8, 14, 30, 12]);
            var data = TabularReader.Read(File.ReadAllBytes(path));
            Assert.Contains("Sonuçlar", data.Format);
            Assert.Equal(["Bib", "Chip", "Ad Soyad", "Süre"], data.Rows[0].Cells);
            Assert.Equal("0007", data.Rows[1].Cell(0));
            Assert.Equal("Şükrü Çağlayan <&>", data.Rows[1].Cell(2));
            Assert.Equal("01:02:03.45", data.Rows[1].Cell(3));
            Assert.Equal("", data.Rows[2].Cell(0)); // boş hücre sütunu kaydırmaz
            Assert.Equal("058000000008", data.Rows[2].Cell(1));
            Assert.False(data.Rows[1].IsNumeric(0));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Excel'in kendisinin yazdığı biçime benzer: paylaşılan metinler, sayı ve tarih biçimli hücreler, boş satır.</summary>
    internal static byte[] BuildExcelStyleWorkbook()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string xml)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
            const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            Add("[Content_Types].xml", """<?xml version="1.0"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"/>""");
            Add("xl/workbook.xml", $"""<?xml version="1.0"?><workbook xmlns="{main}" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Kayıtlar" sheetId="1" r:id="rId7"/></sheets></workbook>""");
            Add("xl/_rels/workbook.xml.rels", """<?xml version="1.0"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId7" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/kayit.xml"/></Relationships>""");
            Add("xl/sharedStrings.xml", $"""<?xml version="1.0"?><sst xmlns="{main}"><si><t>Bib</t></si><si><t>Ad</t></si><si><t>Soyad</t></si><si><t>Doğum Tarihi</t></si><si><t>Chip</t></si><si><r><t>Ay</t></r><r><t>şe</t></r><rPh><t>x</t></rPh></si><si><t>Yılmaz</t></si><si><t>0012</t></si><si><t>058000000012</t></si></sst>""");
            Add("xl/styles.xml", $"""<?xml version="1.0"?><styleSheet xmlns="{main}"><numFmts count="1"><numFmt numFmtId="165" formatCode="dd/mm/yyyy"/></numFmts><cellXfs count="3"><xf numFmtId="0"/><xf numFmtId="14"/><xf numFmtId="165"/></cellXfs></styleSheet>""");
            Add("xl/worksheets/kayit.xml", $"""
                <?xml version="1.0"?><worksheet xmlns="{main}"><sheetData>
                <row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="s"><v>1</v></c><c r="C1" t="s"><v>2</v></c><c r="D1" t="s"><v>3</v></c><c r="E1" t="s"><v>4</v></c></row>
                <row r="2"><c r="A2"><v>7</v></c><c r="B2" t="s"><v>5</v></c><c r="C2" t="s"><v>6</v></c><c r="D2" s="1"><v>32874</v></c><c r="E2"><v>58000000007</v></c></row>
                <row r="4"><c r="A4" t="s"><v>7</v></c><c r="B4" t="inlineStr"><is><t>Ali</t></is></c><c r="C4" t="str"><v>Kaya</v></c><c r="D4" s="2"><v>36526</v></c><c r="E4" t="s"><v>8</v></c></row>
                </sheetData></worksheet>
                """.Trim());
        }
        return ms.ToArray();
    }

    [Fact]
    public void Excel_bicimindeki_dosya_paylasilan_metin_sayi_ve_tarihlerle_okunur()
    {
        var data = TabularReader.Read(BuildExcelStyleWorkbook());
        Assert.Contains("Kayıtlar", data.Format);
        Assert.Equal(4, data.Rows.Count); // 3. satır Excel'de yok: boş satır olarak eklenir
        Assert.True(data.Rows[2].IsBlank);
        Assert.Equal(3, data.Rows[2].LineNo);
        var r2 = data.Rows[1];
        Assert.Equal(("7", "Ayşe", "Yılmaz", "01.01.1990"), (r2.Cell(0), r2.Cell(1), r2.Cell(2), r2.Cell(3)));
        Assert.True(r2.IsNumeric(0));
        Assert.Equal("58000000007", r2.Cell(4)); // sayı olarak saklanan chip: baştaki 0 Excel'de kaybolmuş, uydurulmaz
        var r4 = data.Rows[3];
        Assert.Equal(("0012", "Ali", "Kaya", "01.01.2000", "058000000012"), (r4.Cell(0), r4.Cell(1), r4.Cell(2), r4.Cell(3), r4.Cell(4)));
        Assert.False(r4.IsNumeric(0));
    }

    [Fact]
    public void Sayi_olarak_saklanan_gogus_no_ve_chip_uyariyla_bildirilir()
    {
        var data = TabularReader.Read(BuildExcelStyleWorkbook());
        var cols = AthleteSheet.SuggestColumns(data.Rows[0].Cells);
        Assert.Equal(0, cols[AthleteField.Bib]);
        Assert.Equal(3, cols[AthleteField.Birth]);
        Assert.Equal(4, cols[AthleteField.ChipId]);
        var r = AthleteSheet.Parse(data, true, cols);
        Assert.Equal(2, r.Rows.Count);
        Assert.Equal(1, r.BlankRows);
        Assert.Contains(r.Issues, i => i.LineNo == 2 && i.Message.Contains("SAYI"));
        Assert.Contains(r.Issues, i => i.LineNo == 2 && i.IsError && i.Message.Contains("geçersiz chip")); // 11 hane
        Assert.DoesNotContain(r.Issues, i => i.LineNo == 4 && i.IsError);
    }
}

public class AthleteSheetTests
{
    private static TabularData Csv(string text) => TabularReader.Read(new UTF8Encoding(false).GetBytes(text));

    private static readonly Dictionary<AthleteField, int> Cols = new()
    {
        [AthleteField.Bib] = 0, [AthleteField.FirstName] = 1, [AthleteField.LastName] = 2, [AthleteField.Gender] = 3,
        [AthleteField.Birth] = 4, [AthleteField.AgeCategory] = 5, [AthleteField.Distance] = 6, [AthleteField.Country] = 7,
        [AthleteField.Club] = 8, [AthleteField.ChipId] = 9,
    };

    private const string Header = "Göğüs No;Ad;Soyad;Cinsiyet;Doğum Yılı;Yaş Kategorisi;Mesafe;Ülke;Kulüp;Chip ID\n";

    [Fact]
    public void Baslik_onerileri_yalnizca_bilinen_adlardan_uretilir()
    {
        var s = AthleteSheet.SuggestColumns(Header.TrimEnd().Split(';'));
        Assert.Equal(Cols, s);
        Assert.Empty(AthleteSheet.SuggestColumns(["Sütun1", "X", "Bilgi"]));
    }

    [Fact]
    public void Satirlar_metin_olarak_alinir_ve_bastaki_sifirlar_korunur()
    {
        var r = AthleteSheet.Parse(Csv(Header + "0042;Ayşe;Yılmaz;K;1990;K30-34;10K;TUR;Koşu Kulübü;058000000042\n"), true, Cols);
        var a = Assert.Single(r.Rows);
        Assert.Equal(new SheetAthlete(2, "0042", "Ayşe", "Yılmaz", "K", "1990", "K30-34", "10K", "TUR", "Koşu Kulübü", "058000000042", Extra: ""), a);   // Revizyon 74: başlık var, eşleştirilmemiş sütun yok → ek bilgi boş
        Assert.Empty(r.Issues);
    }

    [Fact]
    public void Eksik_ve_hatali_kayitlar_raporlanir()
    {
        var r = AthleteSheet.Parse(Csv(Header +
            ";Ali;Kaya;E;1990;;10K;;;\n" +            // 2: bib boş → hata
            "5;;;X;3000;;;;;12345\n" +                // 3: ad/soyad boş, cinsiyet, doğum, mesafe uyarı; chip geçersiz → hata
            "6;Can;;E;31.02.1990;;5K;;;\n" +          // 4: soyad boş, tarih geçersiz → uyarı
            "\n" +                                    // 5: boş satır
            "7;Ece;Su;K;15.06.1995;;5K;;;\n"), true, Cols); // 6: sorunsuz
        Assert.Equal(4, r.Rows.Count);
        Assert.Equal(1, r.BlankRows);
        Assert.Equal(2, r.ErrorRows);
        Assert.Contains(r.Issues, i => i.LineNo == 2 && i.IsError && i.Message.Contains("göğüs numarası boş"));
        Assert.Contains(r.Issues, i => i.LineNo == 3 && i.IsError && i.Message.Contains("geçersiz chip"));
        Assert.Contains(r.Issues, i => i.LineNo == 3 && !i.IsError && i.Message.Contains("cinsiyet"));
        Assert.Contains(r.Issues, i => i.LineNo == 3 && !i.IsError && i.Message.Contains("doğum"));
        Assert.Contains(r.Issues, i => i.LineNo == 4 && !i.IsError && i.Message.Contains("soyad boş"));
        Assert.Contains(r.Issues, i => i.LineNo == 4 && !i.IsError && i.Message.Contains("doğum"));
        Assert.DoesNotContain(r.Issues, i => i.LineNo == 6);
    }

    [Fact]
    public void Dosyada_tekrarlanan_gogus_numarasi_iki_satirda_da_hata_olur()
    {
        var r = AthleteSheet.Parse(Csv(Header + "9;A;B;E;;;5K;;;\n9;C;D;K;;;5K;;;\n"), true, Cols);
        Assert.Equal(2, r.Issues.Count(i => i.IsError && i.Message.Contains("birden fazla")));
    }

    [Fact]
    public void Bib_sutunu_secilmeden_ice_aktarma_yapilmaz() =>
        Assert.Throws<ArgumentException>(() => AthleteSheet.Parse(Csv(Header), true, new Dictionary<AthleteField, int> { [AthleteField.FirstName] = 1 }));

    [Fact]
    public void Yalnizca_baslik_olan_dosya_bos_sonuc_verir()
    {
        var r = AthleteSheet.Parse(Csv(Header), true, Cols);
        Assert.Empty(r.Rows);
        Assert.Empty(r.Issues);
    }
}

public class AthleteMatcherTests
{
    private static Athlete ChipOnly(int id, string bib, string chip) => new(id, bib, chip, "", "", 1, "", "", "", "", null);

    private static SheetAthlete Row(int line, string bib, string first = "Ad", string chip = "", string distance = "10K") =>
        new(line, bib, first, "Soyad", "E", "", "", distance, "", "", chip);

    [Fact]
    public void Gogus_numarasi_ile_eslesir_satir_sirasi_kullanilmaz()
    {
        Athlete[] existing = [ChipOnly(1, "2", "058000000002"), ChipOnly(2, "1", "058000000001")];
        var plan = AthleteMatcher.Plan(existing, [Row(2, "1", "Bir"), Row(3, "2", "İki")]);
        Assert.Equal(2, plan.MatchedCount);
        Assert.Equal((2, "058000000001"), (plan.Planned.Single(p => p.Source.Bib == "1").ExistingId, plan.Planned.Single(p => p.Source.Bib == "1").ChipId));
        Assert.Equal((1, "058000000002"), (plan.Planned.Single(p => p.Source.Bib == "2").ExistingId, plan.Planned.Single(p => p.Source.Bib == "2").ChipId));
        Assert.Empty(plan.ChipsWithoutAthlete);
    }

    [Fact]
    public void Eslesmeyen_sporcu_ve_eslesmeyen_chip_ayri_raporlanir()
    {
        Athlete[] existing = [ChipOnly(1, "1", "058000000001"), ChipOnly(2, "", "058000000099")];
        var plan = AthleteMatcher.Plan(existing, [Row(2, "1"), Row(3, "50")]);
        Assert.Equal(2, plan.TotalAthletes);
        Assert.Equal(1, plan.MatchedCount);
        var noChip = Assert.Single(plan.WithoutChip);
        Assert.Equal(("50", 0), (noChip.Source.Bib, noChip.ExistingId)); // yeni kayıt, chip uydurulmaz
        Assert.Equal(2, Assert.Single(plan.ChipsWithoutAthlete).Id);
        Assert.Equal(2, plan.UniqueChips);
    }

    [Fact]
    public void Gogus_numarasiz_tag_list_kaydina_satir_sirasiyla_chip_atanmaz()
    {
        // Tag List'te göğüs no yok: sporcu listesi aynı sırada olsa da eşleştirme yapılmaz.
        Athlete[] existing = [ChipOnly(1, "", "058000000001"), ChipOnly(2, "", "058000000002")];
        var plan = AthleteMatcher.Plan(existing, [Row(2, "1"), Row(3, "2")]);
        Assert.Equal(0, plan.MatchedCount);
        Assert.Equal(2, plan.ChipsWithoutAthlete.Count);
    }

    [Fact]
    public void Listede_acikca_yazan_chip_gogus_numarasiz_kayitla_birlestirilir()
    {
        Athlete[] existing = [ChipOnly(1, "", "058000000001")];
        var plan = AthleteMatcher.Plan(existing, [Row(2, "77", chip: "058000000001")]);
        var p = Assert.Single(plan.Planned);
        Assert.Equal((1, "058000000001", 0), (p.ExistingId, p.ChipId, p.MergedChipOnlyId));
        Assert.Empty(plan.ChipsWithoutAthlete);
    }

    [Fact]
    public void Ayni_chip_iki_sporcuya_atanamaz()
    {
        Athlete[] existing = [ChipOnly(1, "1", "058000000001")];
        // Listede: iki sporcu aynı chip'i yazıyor + bir sporcu başka sporcunun chip'ini yazıyor
        var plan = AthleteMatcher.Plan(existing,
            [Row(2, "10", chip: "058000000010"), Row(3, "11", chip: "058000000010"), Row(4, "12", chip: "058000000001")]);
        Assert.Equal(3, plan.ChipConflicts.Count);
        Assert.Empty(plan.Planned);
        Assert.Contains(plan.ChipConflicts, c => c.Row.Bib == "12" && c.Message.Contains("göğüs no 1"));
    }

    [Fact]
    public void Kayitli_chip_ile_listedeki_farkli_chip_cakisma_olur()
    {
        Athlete[] existing = [ChipOnly(1, "1", "058000000001")];
        var plan = AthleteMatcher.Plan(existing, [Row(2, "1", chip: "058000000002")]);
        Assert.Single(plan.ChipConflicts);
        Assert.Empty(plan.Planned);
    }

    [Fact]
    public void Tekrarlanan_gogus_numarasi_ve_gecersiz_satir_uygulanmaz()
    {
        var plan = AthleteMatcher.Plan([], [Row(2, "5"), Row(3, "5"), Row(4, ""), Row(5, "6", chip: "BAD")]);
        Assert.Equal(2, plan.DuplicateBibs.Count);
        Assert.Equal(2, plan.Invalid.Count);
        Assert.Empty(plan.Planned);
        Assert.Equal(4, plan.NotAppliedCount);
    }

    [Fact]
    public void Bastaki_sifir_farkli_gogus_numarasi_sayilir()
    {
        Athlete[] existing = [ChipOnly(1, "007", "058000000007")];
        var plan = AthleteMatcher.Plan(existing, [Row(2, "7")]);
        Assert.Equal(0, plan.MatchedCount); // "7" ≠ "007": tahminle birleştirilmez
        Assert.Single(plan.ChipsWithoutAthlete);
    }

    [Fact]
    public void Ek_eslestirme_listesi_yalnizca_bos_chipleri_doldurur()
    {
        TagListEntry[] map = [new("058000000001", "1", 1, 1, ""), new("058000000002", "2", 1, 2, ""), new("058000000003", "3", 1, 3, ""), new("058000000004", "3", 1, 4, "")];
        var (rows, assigned, skipped) = AthleteMatcher.ApplyChipMap([Row(2, "1"), Row(3, "2", chip: "058000000009"), Row(4, "3"), Row(5, "9")], map);
        Assert.Equal(1, assigned);
        Assert.Equal(1, skipped);
        Assert.Equal(["058000000001", "058000000009", "", ""], rows.Select(r => r.ChipId)); // bib 3 belirsiz: atanmaz
    }

    [Fact]
    public void Buyuk_liste_eslestirmesi()
    {
        var existing = Enumerable.Range(1, 20000).Select(i => ChipOnly(i, i.ToString(), "058" + i.ToString("X9"))).ToList();
        var rows = Enumerable.Range(1, 20000).Select(i => Row(i + 1, i.ToString(), "S" + i)).Reverse().ToList();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var plan = AthleteMatcher.Plan(existing, rows);
        Assert.Equal(20000, plan.MatchedCount);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"süre {sw.Elapsed}");
        Assert.All(plan.Planned.Take(100), p => Assert.Equal("058" + int.Parse(p.Source.Bib).ToString("X9"), p.ChipId));
    }
}

public class PdfWriterTests
{
    [Fact]
    public void Turkce_karakterler_icin_yazi_tipi_glifleri_bulunur()
    {
        var (regular, bold) = PdfWriter.LoadSystemFonts();
        foreach (char c in "ÇçĞğİıÖöŞşÜü")
        {
            Assert.True(regular.HasGlyph(c), $"normal yazı tipinde '{c}' yok");
            Assert.True(bold.HasGlyph(c), $"kalın yazı tipinde '{c}' yok");
        }
    }

    [Fact]
    public void Alt_kume_yazi_tipi_gecerli_TrueType_olarak_yeniden_okunur()
    {
        var (regular, _) = PdfWriter.LoadSystemFonts();
        var gids = "Ağış".Select(c => regular.GlyphId(c)).Append((ushort)0).ToList();
        var subset = regular.Subset(gids);
        var again = TrueTypeFont.Load(subset);
        Assert.Equal(regular.UnitsPerEm, again.UnitsPerEm);
        foreach (ushort g in gids) Assert.Equal(regular.Advance(g), again.Advance(g));
    }
}
