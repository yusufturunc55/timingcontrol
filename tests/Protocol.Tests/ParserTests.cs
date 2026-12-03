using Timing.Protocol;

namespace Protocol.Tests;

public class LrcTests
{
    // Resmi IPICO dokümanlarındaki örnekler (başlıksız gövde → beklenen LRC).
    [Theory]
    [InlineData("400000000123450a2a01123018455927", 0xa7)] // Serial Protocol §1.1.1
    [InlineData("000580017164f0000108092711290240", 0x84)] // Developer's Guide, Elite tag kaydı
    [InlineData("010a2c0811180212153062f102", 0xa9)]       // Developer's Guide, saat kaydı
    [InlineData("00070102011004221523", 0xdf)]             // Serial Protocol §7.1
    [InlineData("000002", 0x22)]                           // Serial Protocol §7.2
    [InlineData("00000a", 0x51)]                           // Serial Protocol §7.10
    public void Dokuman_ornekleriyle_tutarli(string body, byte expected)
    {
        Assert.Equal(expected, Lrc.Compute(body));
    }
}

public class ParserTests
{
    private const string EliteExample = "aa000580017164f000010809271129024084";
    private const string SerialExample = "aa400000000123450a2a01123018455927a7";

    [Fact]
    public void Elite_ornegi_dogru_cozulur()
    {
        var p = IpicoLineParser.Parse(EliteExample);

        Assert.Equal(RecordKind.TagRead, p.Kind);
        Assert.True(p.LrcOk);
        Assert.NotNull(p.Tag);
        Assert.Equal(0, p.Tag.ReaderId);
        Assert.Equal("0580017164f0", p.Tag.TagId);
        Assert.Equal(0x00, p.Tag.CounterI);
        Assert.Equal(0x01, p.Tag.CounterQ);
        // "40" hex = 64 → .64 saniye
        Assert.Equal(new DateTime(2008, 9, 27, 11, 29, 2, 640), p.Tag.ReaderTime);
        Assert.Equal(DateTimeKind.Unspecified, p.Tag.ReaderTime.Kind);
        Assert.Null(p.Tag.SeenFlag);
        Assert.Equal(EliteExample, p.Raw);
    }

    [Fact]
    public void Serial_protocol_ornegi_dogru_cozulur()
    {
        var p = IpicoLineParser.Parse(SerialExample);

        Assert.Equal(RecordKind.TagRead, p.Kind);
        Assert.True(p.LrcOk);
        Assert.Equal(0x40, p.Tag!.ReaderId);
        Assert.Equal("000000012345", p.Tag.TagId);
        Assert.Equal(0x0a, p.Tag.CounterI);
        Assert.Equal(0x2a, p.Tag.CounterQ);
        // "27" hex = 39 → .39 saniye (ondalık 27 değil)
        Assert.Equal(new DateTime(2001, 12, 30, 18, 45, 59, 390), p.Tag.ReaderTime);
    }

    [Theory]
    [InlineData("FS")]
    [InlineData("LS")]
    public void FS_LS_eki_ayristirilir(string flag)
    {
        var p = IpicoLineParser.Parse(EliteExample + flag);

        Assert.Equal(RecordKind.TagRead, p.Kind);
        Assert.True(p.LrcOk);
        Assert.Equal(flag, p.Tag!.SeenFlag);
        Assert.Equal("0580017164f0", p.Tag.TagId);
        Assert.Equal(EliteExample + flag, p.Raw);
    }

    [Fact]
    public void Satir_sonu_karakterleri_ham_satira_dahil_edilmez()
    {
        var p = IpicoLineParser.Parse(EliteExample + "\r\n");
        Assert.Equal(EliteExample, p.Raw);
        Assert.True(p.LrcOk);
    }

    [Fact]
    public void Bozuk_LRC_isaretlenir_ama_kayit_atilmaz()
    {
        string bad = EliteExample[..^2] + "85";
        var p = IpicoLineParser.Parse(bad);

        Assert.Equal(RecordKind.TagRead, p.Kind);
        Assert.False(p.LrcOk);
        Assert.NotNull(p.Tag);
        Assert.Equal(bad, p.Raw);
    }

    [Fact]
    public void Tek_karakter_degisirse_LRC_hatasi_yakalanir()
    {
        // Chip numarasında tek basamak değişti.
        string tampered = "aa000580017164f100010809271129024084";
        Assert.False(IpicoLineParser.Parse(tampered).LrcOk);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("aa0005800171")]                             // kısa
    [InlineData("aa000580017164f00001080927112902408400")]   // 38 karakter ama FS/LS değil
    [InlineData("aa000580017164f0000108092711290240840000")] // uzun
    [InlineData("aa0005800171zzf000010809271129024084")]     // hex değil
    [InlineData("ae000580017164f000010809271129024084")]     // başka başlık
    [InlineData("Controller 6.1")]
    public void Tanınmayan_satir_Unknown_olur_ve_ham_hali_korunur(string line)
    {
        var p = IpicoLineParser.Parse(line);

        Assert.Equal(RecordKind.Unknown, p.Kind);
        Assert.False(p.LrcOk);
        Assert.Null(p.Tag);
        Assert.Equal(line, p.Raw);
        Assert.False(string.IsNullOrEmpty(p.Note));
    }

    [Theory]
    [InlineData(2026, 13, 1, 10, 0, 0, "00")]  // ay 13
    [InlineData(2026, 2, 30, 10, 0, 0, "00")]  // 30 Şubat
    [InlineData(2026, 5, 10, 24, 0, 0, "00")]  // saat 24
    [InlineData(2026, 5, 10, 10, 60, 0, "00")] // dakika 60
    [InlineData(2026, 5, 10, 10, 0, 0, "64")]  // yüzde bir = 100
    [InlineData(2026, 5, 10, 10, 0, 0, "ff")]  // yüzde bir = 255
    public void Gecersiz_tarih_saat_Unknown_olur(int y, int mo, int d, int h, int mi, int s, string hundredthsHex)
    {
        string body = $"000580017164f00001{y % 100:00}{mo:00}{d:00}{h:00}{mi:00}{s:00}{hundredthsHex}";
        string line = $"aa{body}{Lrc.Compute(body):x2}";

        var p = IpicoLineParser.Parse(line);

        Assert.Equal(RecordKind.Unknown, p.Kind);
        Assert.Equal(line, p.Raw);
    }

    [Fact]
    public void Tarih_alaninda_hex_harf_varsa_Unknown_olur()
    {
        string body = "000580017164f000010a092711290240";
        var p = IpicoLineParser.Parse($"aa{body}{Lrc.Compute(body):x2}");
        Assert.Equal(RecordKind.Unknown, p.Kind);
    }

    [Fact]
    public void Artik_yil_29_Subat_kabul_edilir()
    {
        string line = IpicoLineBuilder.BuildTagLine(0, "0580017164f0", 0, 1, new DateTime(2028, 2, 29, 23, 59, 59, 990));
        var p = IpicoLineParser.Parse(line);
        Assert.Equal(new DateTime(2028, 2, 29, 23, 59, 59, 990), p.Tag!.ReaderTime);
    }

    [Fact]
    public void Saat_kaydi_reader_raporu_olarak_taninir()
    {
        var p = IpicoLineParser.Parse("ab010a2c0811180212153062f102a9");

        Assert.Equal(RecordKind.ReaderReport, p.Kind);
        Assert.True(p.LrcOk);
        Assert.Null(p.Tag);
        Assert.Contains("0x2c", p.Note);
    }

    [Fact]
    public void Bozuk_LRC_li_reader_raporu_isaretlenir()
    {
        var p = IpicoLineParser.Parse("ab010a2c0811180212153062f102aa");
        Assert.Equal(RecordKind.ReaderReport, p.Kind);
        Assert.False(p.LrcOk);
    }
}

public class BuilderTests
{
    [Fact]
    public void Uretilen_satir_dokuman_ornegiyle_birebir_ayni()
    {
        string line = IpicoLineBuilder.BuildTagLine(0, "0580017164f0", 0x00, 0x01, new DateTime(2008, 9, 27, 11, 29, 2, 640));
        Assert.Equal("aa000580017164f000010809271129024084", line);
    }

    [Fact]
    public void Uret_coz_gidis_donus_tutarli()
    {
        var random = new Random(42);
        for (int i = 0; i < 2000; i++)
        {
            string tag = $"058{random.Next(0, 0x1000000):x6}{random.Next(0, 0x1000):x3}";
            var time = new DateTime(2000 + random.Next(0, 100), random.Next(1, 13), random.Next(1, 29),
                random.Next(0, 24), random.Next(0, 60), random.Next(0, 60), random.Next(0, 100) * 10);
            byte reader = (byte)random.Next(0, 256);
            byte ci = (byte)random.Next(0, 256);
            byte cq = (byte)random.Next(0, 256);
            string? flag = (i % 3) switch { 0 => null, 1 => "FS", _ => "LS" };

            var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(reader, tag, ci, cq, time, flag));

            Assert.Equal(RecordKind.TagRead, p.Kind);
            Assert.True(p.LrcOk);
            Assert.Equal(new TagRead(reader, tag, ci, cq, time, flag), p.Tag);
        }
    }

    [Theory]
    [InlineData("123")]
    [InlineData("0580017164fz")]
    public void Gecersiz_tag_id_reddedilir(string tag)
    {
        Assert.Throws<ArgumentException>(() => IpicoLineBuilder.BuildTagLine(0, tag, 0, 0, DateTime.Now));
    }
}
