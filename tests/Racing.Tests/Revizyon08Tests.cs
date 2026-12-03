using System.Text;
using Timing.Racing;

namespace Racing.Tests;

/// <summary>Revizyon 08: TagMap.txt (Num / Tag) biçiminin otomatik tanınması ve onayı engelleyen kontroller.</summary>
public class Revizyon08Tests
{
    private static byte[] Bytes(string text) => new UTF8Encoding(false).GetBytes(text);

    private static (TabularData Data, TagListDetection Detection, TagListAnalysis? Analysis) Check(string text)
    {
        var (data, det) = TagListFormatDetector.Read(Bytes(text));
        return (data, det, det.Mapping is { } m ? TagListAnalyzer.Analyze(data, m) : null);
    }

    [Theory]
    [InlineData("Num\tTag\n1\t058000000001\n2\t058000000002\n", '\t')]
    [InlineData("Num;Tag\n1;058000000001\n2;058000000002\n", ';')]
    [InlineData("Num,Tag\n1,058000000001\n2,058000000002\n", ',')]
    [InlineData("Num   Tag\n1   058000000001\n2  058000000002\n", ' ')]
    [InlineData("num ; TAG \n1;058000000001\n2;058000000002\n", ';')]
    public void Num_ve_Tag_basliklari_ayiricidan_bagimsiz_otomatik_taninir(string text, char delimiter)
    {
        var (data, det, a) = Check(text);
        Assert.Equal(new TagListMapping(true, 1, 0, delimiter), det.Mapping);
        Assert.Equal(delimiter, data.Delimiter);
        Assert.True(det.CanBuildRunList);
        // Başlık satırı chip sayısına dahil değil.
        Assert.Equal((2, 2, 0), (a!.TotalRecords, a.UniqueChips, a.MultiReadChips));
        Assert.True(a.CanApprove);
        Assert.Equal(["1", "2"], a.BibRows.Select(r => r.Bib));
    }

    [Fact]
    public void Sutun_sirasi_Tag_Num_olsa_da_taninir_ve_bastaki_sifirlar_korunur()
    {
        var (_, det, a) = Check("Tag;Num\n058000000007;0007\n058000000008;0008\n");
        Assert.Equal((0, 1), (det.Mapping!.ChipColumn, det.Mapping.BibColumn));
        Assert.Equal(["0007", "0008"], a!.BibRows.Select(r => r.Bib));
    }

    [Theory]
    [InlineData("Chip;Bib\n058000000001;1\n")]
    [InlineData("058000000001;1\n058000000002;2\n")]
    [InlineData("Num;Chip\n1;058000000001\n")]
    public void Num_ve_Tag_yoksa_tahmin_edilmez_desteklenmeyen_bicim_denir(string text)
    {
        var (_, det, a) = Check(text);
        Assert.Null(det.Mapping);
        Assert.Null(a);
        Assert.False(det.CanBuildRunList);
        Assert.Contains("desteklenen Tag List biçiminde değil", det.Problem);
    }

    [Fact]
    public void Dosya_sonundaki_bos_satirlar_sayilmaz_ve_onayi_engellemez()
    {
        var (_, _, a) = Check("Num;Tag\n1;058000000001\n2;058000000002\n\n\n   \n");
        Assert.Equal((2, 2), (a!.TotalRecords, a.UniqueChips));
        Assert.True(a.CanApprove);
    }

    [Fact]
    public void Yalniz_baslik_olan_dosya_onaylanamaz()
    {
        var (_, det, a) = Check("Num;Tag\n\n");
        Assert.NotNull(det.Mapping);
        Assert.Equal(0, a!.TotalRecords);
        Assert.False(a.CanApprove);
        Assert.Contains(a.BlockingReasons, r => r.Contains("boş dosya", StringComparison.Ordinal));
    }

    [Fact]
    public void Tek_bir_tekrar_okunan_chip_bile_onayi_engeller_ve_kayit_silinmez()
    {
        var (_, _, a) = Check("Num;Tag\n1;058000000001\n2;058000000002\n1;058000000001\n");
        Assert.Equal((3, 2, 1), (a!.TotalRecords, a.UniqueChips, a.MultiReadChips));
        Assert.False(a.CanApprove);
        var dup = Assert.Single(a.Duplicates);
        Assert.Equal(("058000000001", "1", 2), (dup.ChipId, dup.Bibs, dup.Count));
    }

    [Theory]
    [InlineData("Num;Tag\n1;058000000001\n2;XYZ\n", "geçersiz chip")]
    [InlineData("Num;Tag\n1;058000000001\n2;\n", "chip boş")]
    [InlineData("Num;Tag\n1;058000000001\n;058000000002\n", "hatalı ya da boş göğüs numarası")]
    [InlineData("Num;Tag\n1;058000000001\n2#;058000000002\n", "hatalı ya da boş göğüs numarası")]
    [InlineData("Num;Tag\n1;058000000001\n1;058000000002\n", "çakışan göğüs numarası")]
    [InlineData("Num;Tag\n1;058000000001\n2;05800000\u00010002\n", "okunamayan kayıt")]
    public void Arka_plan_kontrollerinde_hata_varsa_onay_engellenir(string text, string reason)
    {
        var (_, _, a) = Check(text);
        Assert.False(a!.CanApprove);
        Assert.Contains(a.BlockingReasons, r => r.Contains(reason, StringComparison.Ordinal));
        Assert.Equal(0, a.MultiReadChips);
    }
}
