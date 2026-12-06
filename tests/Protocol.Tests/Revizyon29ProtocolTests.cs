using Timing.Protocol;

namespace Protocol.Tests;

/// <summary>
/// Revizyon 29: ham reader satırının içerikle ayrıştırılması (dosya adına bakılmaz). Gerçek dosyalarda görülen biçimler: "ham;Nokta",
/// "ham;Nokta;Mesafe", "ham:Nokta;Mesafe1:Mesafe2:Mesafe3" (iki nokta ayırıcı + mesafe listesi), yalnızca ham satır.
/// </summary>
public class Revizyon29ProtocolTests
{
    private static readonly string Raw = IpicoLineBuilder.BuildTagLine(1, "058000000a01", 0, 1, new DateTime(2025, 11, 2, 9, 7, 10));

    [Theory]
    [InlineData(";")]
    [InlineData(":")]
    [InlineData(",")]
    [InlineData("\t")]
    public void Ham_paketten_sonraki_ayirici_icerikle_taninir(string sep)
    {
        var l = ReaderDataLine.Parse(Raw + sep + "Finish;Elites:Marathon:WHEELCHAIR");
        Assert.NotNull(l);
        Assert.Equal(RecordKind.TagRead, l!.Line.Kind);
        Assert.Equal("Finish", l.PointName);
        Assert.Equal("Elites:Marathon:WHEELCHAIR", l.RaceName);
        var f = FslsParser.ParseLine(Raw + sep + "Finish;15.5K");
        Assert.NotNull(f);
        Assert.Equal(("Finish", "15.5K"), (f!.PointName, f.RaceName));
    }

    [Fact]
    public void Yalniz_ham_satir_ve_bosluk_ayirici()
    {
        var l = ReaderDataLine.Parse(Raw);
        Assert.Equal(("", (string?)null), (l!.PointName, l.RaceName));
        Assert.Equal(RecordKind.TagRead, l.Line.Kind);
        // Boşluk ayırıcı sayılmaz: cihaz günlüğündeki serbest metin nokta adı olmaz (eski kural: ilk ";" öncesi ham paket → hatalı paket).
        var spaced = ReaderDataLine.Parse(Raw + " 2025-11-02 serbest metin");
        Assert.NotNull(spaced);
        Assert.Equal("", spaced!.PointName);
        Assert.NotEqual(RecordKind.TagRead, spaced.Line.Kind);
        Assert.Null(FslsParser.ParseLine(Raw));                    // FSLS satırında nokta adı zorunlu
        Assert.Null(ReaderDataLine.Parse("Num;Tag"));              // başlık satırı
    }

    [Fact]
    public void Mesafe_alani_liste_olarak_ayrilir_virgul_ondalik_kalir()
    {
        Assert.Equal(["Elites", "Marathon", "WHEELCHAIR"], ReaderLineSplit.RaceNames("Elites:Marathon:WHEELCHAIR"));
        Assert.Equal(["5K", "10K"], ReaderLineSplit.RaceNames("5K|10K"));
        Assert.Equal(["15,5K"], ReaderLineSplit.RaceNames("15,5K"));
        Assert.Equal(["15.5K"], ReaderLineSplit.RaceNames("15.5K"));
        Assert.Empty(ReaderLineSplit.RaceNames(" "));
    }

    [Fact]
    public void Elle_kayit_bicimi_nokta_adiyla_ham_paket_olarak_cozulmez()
    {
        const string manual = "aa9905800370fe72qqqq25110210045452qq;25KM";
        Assert.True(ReaderLineSplit.TrySplit(manual, out string raw, out char? sep, out string[] fields));
        Assert.Equal((';', "25KM"), (sep!.Value, fields[0]));
        Assert.True(LegacyManualTag.TryParse(raw, out string tag, out var time));
        Assert.Equal("05800370fe72", tag);
        Assert.NotNull(time);
        Assert.NotEqual(RecordKind.TagRead, ReaderDataLine.Parse(manual)!.Line.Kind); // geçiş olarak çözülmez
    }
}
