using Timing.Protocol;

namespace Protocol.Tests;

/// <summary>
/// Revizyon 84: IPICO Elite zaman damgası ("ab..0a2c") kaydı — fiziksel START düğmesinin (Time Stamp girişi) reader'da ürettiği kayıt. Örnekler:
/// Elite Reader User Manual 2.4 Ek A.2 örneği ve sahadaki Elite'ten (veri portu) gelen bir basışın iki kaydı. Biçime uymayan "ab" satırı START değildir.
/// </summary>
public class Revizyon84ZamanDamgasiTests
{
    [Theory]
    [InlineData("ab010a2c261214011337380b3182b1", 2026, 12, 14, 13, 37, 38, 110, "3182")]   // saha: basış, 1. kayıt (.11)
    [InlineData("ab010a2c261214011337382831838a", 2026, 12, 14, 13, 37, 38, 400, "3183")]   // saha: aynı basışın 2. kaydı (.40)
    [InlineData("ab010a2c0811180212153062f102a9", 2008, 11, 18, 12, 15, 30, 980, "f102")]   // belge örneği: 18.11.2008 12:15:30.98
    public void Gecerli_kayit_reader_zamanini_saniyenin_yuzde_biriyle_verir(string raw, int y, int mo, int d, int h, int mi, int s, int ms, string extra)
    {
        Assert.True(IpicoTimestamp.TryParse(raw, out var t));
        Assert.Equal(new DateTime(y, mo, d, h, mi, s, ms, DateTimeKind.Unspecified), t!.ReaderTime);
        Assert.Equal(DateTimeKind.Unspecified, t.ReaderTime.Kind);   // reader'ın yerel saati — dönüştürülmez
        Assert.Equal(1, t.ReaderId);
        Assert.Equal(extra, t.Extra);
        Assert.Equal(raw, t.Raw);
        // Ham satır ayrıştırıcısı da geçerli rapor kaydı der (chip okuması DEĞİL).
        var p = IpicoLineParser.Parse(raw);
        Assert.Equal(RecordKind.ReaderReport, p.Kind);
        Assert.True(p.LrcOk);
        Assert.Null(p.Tag);
    }

    [Theory]
    [InlineData("ab010a2c261214011337380b3182b2")]    // LRC yanlış
    [InlineData("ab010a2d261214011337380b3182b2")]    // komut 2c değil
    [InlineData("ab010b2c261214011337380b3182b1")]    // uzunluk alanı 0a değil
    [InlineData("ab010a2c261214011337380b3182")]      // kısa
    [InlineData("ab010a2c261214011337380b3182b1ff")]  // uzun
    [InlineData("ab010a2c261314011337380b318200")]    // ay 13
    [InlineData("ab010a2c261214012537380b318200")]    // saat 25
    [InlineData("ab010a2c26121401133738643182b1")]    // yüzde bir 0x64 = 100
    [InlineData("aa010a2c261214011337380b3182b1")]    // chip kaydı öneki
    [InlineData("ab010a2c2612x4011337380b3182b1")]    // onaltılık değil
    [InlineData("")]
    public void Bicime_uymayan_ab_satiri_zaman_damgasi_sayilmaz(string raw)
    {
        // LRC'si doğru ama alanı geçersiz örnekler için LRC yeniden hesaplanır (yalnızca alan denetimi sınansın).
        string line = raw.Length == 30 && raw.StartsWith("ab", StringComparison.Ordinal) && !raw.Contains('x') ? WithLrc(raw) : raw;
        if (raw.EndsWith("b2", StringComparison.Ordinal)) line = raw;   // LRC / komut örnekleri olduğu gibi
        Assert.False(IpicoTimestamp.TryParse(line, out var t));
        Assert.Null(t);
    }

    internal static string WithLrc(string frame) => frame[..^2] + Lrc.Compute(frame.AsSpan(2, frame.Length - 4)).ToString("x2");
}
