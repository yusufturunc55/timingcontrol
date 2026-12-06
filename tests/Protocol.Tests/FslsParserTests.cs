using Timing.Protocol;

namespace Protocol.Tests;

/// <summary>Revizyon 19-C: ortak FSLS okuyucu (nokta adı dosyadan, sabit kodlama yok).</summary>
public class FslsParserTests
{
    private static readonly DateTime T = new(2026, 11, 1, 9, 4, 55, 500);

    /// <summary>
    /// Gerçek FSLS dosyalarının klasörü: YBT_FSLS_DIR ortam değişkeni, yoksa Masaüstü\istanbul marathon 2026\ReaderData. Bulunamazsa
    /// gerçek dosya testleri hiçbir şey denetlemeden döner (dosyalar depoda değildir; gerçek yarış verisi).
    /// </summary>
    internal static string? RealDir()
    {
        string? dir = Environment.GetEnvironmentVariable("YBT_FSLS_DIR");
        dir ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "istanbul marathon 2026", "ReaderData");
        return Directory.Exists(dir) ? dir : null;
    }

    [Theory]
    [InlineData("25K")]
    [InlineData("Start")]
    [InlineData("FINISH")]
    [InlineData("HM")]
    [InlineData("Köprü TP 7,5")]
    public void Nokta_adi_noktali_virgulden_sonra_okunur_sabit_kod_yok(string name)
    {
        string raw = IpicoLineBuilder.BuildTagLine(1, "058003a7ae7e", 1, 0, T);
        var r = FslsParser.ParseLine(raw + ";" + name);
        Assert.NotNull(r);
        Assert.Equal(name, r.PointName);
        Assert.Equal(raw, r.Line.Raw);          // özgün IPICO satırı değişmeden
        Assert.Equal("058003a7ae7e", r.Line.Tag!.TagId);
        Assert.Equal(T, r.Line.Tag.ReaderTime);
        Assert.True(r.Line.LrcOk);
    }

    [Fact]
    public void Ucuncu_alan_mesafe_adi_olarak_okunur()
    {
        string raw = IpicoLineBuilder.BuildTagLine(1, "058003a7e5bc", 0, 1, T);
        var r = FslsParser.ParseLine(raw + ";Finish;15.5K");
        Assert.NotNull(r);
        Assert.Equal(("Finish", "15.5K"), (r.PointName, r.RaceName));
        Assert.Equal(raw, r.Line.Raw);
        Assert.Null(FslsParser.ParseLine(raw + ";Finish")!.RaceName);
        Assert.Null(FslsParser.ParseLine(raw + ";Finish;15.5K;fazla"));
        var f = FslsParser.Parse("x.txt", [raw + ";Finish;15.5K", raw + ";FINISH;15.5k", raw + ";Finish"]);
        Assert.Equal(2, f.Groups.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Num,Tag")]
    [InlineData("aa01058003a7ae7e0100261101110458;")]          // nokta adı yok
    [InlineData("aa01058003a7ae7e01002611011104583c3b")]         // noktalı virgül yok (FSLS değil)
    [InlineData("xx01058003a7ae7e01002611011104583c3b;5K")]     // chip satırı değil
    public void Chip_okumasi_ve_nokta_adi_olmayan_satir_okunmaz(string line)
    {
        Assert.Null(FslsParser.ParseLine(line));
    }

    [Fact]
    public void Dosya_birden_fazla_nokta_adi_ve_tekrarlari_korur()
    {
        string a = IpicoLineBuilder.BuildTagLine(1, "058003a7ae7e", 1, 0, T), b = IpicoLineBuilder.BuildTagLine(2, "058003a7ae7f", 0, 1, T.AddSeconds(3));
        var f = FslsParser.Parse("x.txt", [a + ";5K", a + ";5K", "", "baslik", b + ";5k", b + ";10K"]);
        Assert.Equal(5, f.Lines);
        Assert.Equal(4, f.Reads.Count);   // birebir tekrar dosyada olduğu gibi okunur (eleme içe aktarmada)
        Assert.Equal(1, f.Skipped);
        Assert.Equal(new[] { "5K", "10K" }, f.PointNames);
        Assert.True(f.IsSupported);
        Assert.False(FslsParser.Parse("y.txt", ["Num,Tag", "1,058003a8456b"]).IsSupported);
    }

    [Theory]
    [InlineData("25K-FSLS.txt", "25K", 12614, 6306, 3)]
    [InlineData("30K-FSLS.txt", "30K", 12578, 6288, 10)]
    [InlineData("35K-FSLS.txt", "35K", 12632, 6315, 9)]
    public void Gercek_FSLS_dosyalari_kullanici_analiziyle_tutarli(string file, string point, int reads, int chips, int exactDuplicates)
    {
        if (RealDir() is not { } dir) return;
        string path = Path.Combine(dir, file);
        var info = new FileInfo(path);
        var (length, written) = (info.Length, info.LastWriteTimeUtc);
        var f = FslsParser.ReadFile(path);
        Assert.Equal(reads, f.Reads.Count);
        Assert.Equal(0, f.Skipped);
        Assert.Equal(new[] { point }, f.PointNames);
        Assert.Equal(chips, f.Reads.Select(r => r.Line.Tag!.TagId.ToLowerInvariant()).Distinct().Count());
        Assert.Equal(exactDuplicates, f.Reads.Count - f.Reads.Select(r => r.Line.Raw).Distinct(StringComparer.Ordinal).Count());
        Assert.All(f.Reads, r => Assert.True(r.Line.LrcOk));
        info.Refresh();
        Assert.Equal((length, written), (info.Length, info.LastWriteTimeUtc));   // dosya değişmedi
    }

    [Fact]
    public void Gercek_klasordeki_tum_FSLS_dosyalari_ortak_okuyucuyla_okunur()
    {
        if (RealDir() is not { } dir) return;
        var files = Directory.GetFiles(dir, "*.txt").Select(FslsParser.ReadFile).ToList();
        Assert.NotEmpty(files);
        Assert.All(files, f => Assert.True(f.IsSupported, f.Path));
        var names = files.SelectMany(f => f.PointNames).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Assert.Contains("Start", names, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("Finish", names, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("5K", names, StringComparer.OrdinalIgnoreCase);
    }
}
