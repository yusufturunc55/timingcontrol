using System.Text;
using Timing.Reader;

namespace Reader.Tests;

public class LineSplitterTests
{
    private static byte[] B(string s) => Encoding.ASCII.GetBytes(s);

    [Fact]
    public void CRLF_ve_LF_ile_biten_satirlar_ayrilir()
    {
        var s = new LineSplitter();
        Assert.Equal(["bir", "iki", "uc"], s.Push(B("bir\r\niki\nuc\r\n")));
    }

    [Fact]
    public void Parcali_gelen_satir_birlestirilir()
    {
        var s = new LineSplitter();
        Assert.Empty(s.Push(B("aa0005")));
        Assert.Empty(s.Push(B("8001\r")));
        Assert.Equal(["aa00058001", "x"], s.Push(B("\nx\n")));
    }

    [Fact]
    public void Bos_satirlar_atlanir()
    {
        var s = new LineSplitter();
        Assert.Equal(["a", "b"], s.Push(B("\r\n\r\na\r\n\r\nb\r\n")));
    }

    [Fact]
    public void Sinirini_asan_satir_parcalanir_ama_veri_kaybolmaz()
    {
        var s = new LineSplitter(maxLineLength: 10);
        var lines = s.Push(B(new string('x', 25) + "\n"));
        Assert.Equal(25, lines.Sum(l => l.Length));
        Assert.All(lines, l => Assert.True(l.Length <= 10));
    }

    [Fact]
    public void Satir_sonu_gelmemis_son_parca_alinabilir()
    {
        var s = new LineSplitter();
        s.Push(B("tam\r\nyarim"));
        Assert.Equal("yarim", s.TakeRemainder());
        Assert.Null(s.TakeRemainder());
    }
}
