using Timing.App;

namespace App.Tests;

/// <summary>Revizyon 47: pencerenin açılışta çalışma alanına sığdırılması ve ekranı kaplarken taşma payı (yalnızca hesap).</summary>
public class Revizyon47PencereTests
{
    private static readonly ScreenRect Primary = new(0, 0, 1920, 1040);          // görev çubuğu altta (40)
    private static readonly ScreenRect Second = new(1920, 0, 1280, 984);

    [Fact]
    public void Icerideki_pencere_degismez()
    {
        var w = new ScreenRect(100, 80, 1200, 700);
        Assert.Equal(w, ScreenFit.Fit(w, [Primary]));
    }

    [Fact]
    public void Gorev_cubuguna_tasan_pencere_yukari_kaydirilir()
    {
        var fit = ScreenFit.Fit(new ScreenRect(300, 600, 1000, 700), [Primary]);
        Assert.Equal(new ScreenRect(300, 340, 1000, 700), fit);
        Assert.True(fit.Bottom <= Primary.Bottom);
    }

    [Fact]
    public void Ekrandan_buyuk_pencere_kuculur_ve_alanin_basina_alinir()
    {
        var fit = ScreenFit.Fit(new ScreenRect(-50, -20, 2400, 1300), [Primary]);
        Assert.Equal(Primary, fit);
    }

    [Fact]
    public void En_kucuk_boyut_korunur()
    {
        var small = new ScreenRect(0, 0, 1000, 600);
        var fit = ScreenFit.Fit(new ScreenRect(0, 0, 1600, 900), [small], minWidth: 1100, minHeight: 640);
        Assert.Equal(1100, fit.Width);
        Assert.Equal(640, fit.Height);
        Assert.Equal(0, fit.Left);
        Assert.Equal(0, fit.Top);
    }

    [Fact]
    public void Coklu_monitorde_en_cok_ortusen_alana_sigdirilir()
    {
        // Pencerenin büyük bölümü ikinci monitörde, sağdan taşıyor → ikinci monitörün içine alınır.
        var fit = ScreenFit.Fit(new ScreenRect(2600, 100, 800, 600), [Primary, Second]);
        Assert.Equal(new ScreenRect(2400, 100, 800, 600), fit);
        Assert.True(fit.Left >= Second.Left && fit.Right <= Second.Right);
    }

    [Fact]
    public void Hicbir_monitorde_olmayan_pencere_birincil_alana_alinir()
    {
        // Kayıtlı konum artık bağlı olmayan bir ekranda.
        var fit = ScreenFit.Fit(new ScreenRect(-3000, 200, 800, 600), [Primary, Second]);
        Assert.Equal(new ScreenRect(0, 200, 800, 600), fit);
    }

    [Fact]
    public void Ekrani_kaplayan_pencerenin_tasma_payi()
    {
        // Windows kenarlıklı pencereyi ekranı kaplarken çerçeve kadar (ör. 8) dışarı taşırır.
        var max = new ScreenRect(-8, -8, 1936, 1056);
        var (l, t, r, b) = ScreenFit.MaximizedOverflow(max, Primary);
        Assert.Equal((8.0, 8.0, 8.0, 8.0), (l, t, r, b));
        Assert.Equal((0.0, 0.0, 0.0, 0.0), ScreenFit.MaximizedOverflow(Primary, Primary));
        // ikinci monitör (negatif olmayan pay)
        Assert.Equal((7.0, 7.0, 7.0, 7.0), ScreenFit.MaximizedOverflow(new ScreenRect(1913, -7, 1294, 998), Second));
    }

    [Fact]
    public void Gecersiz_girdi_pencereyi_degistirmez()
    {
        var w = new ScreenRect(10, 10, 0, 0);
        Assert.Equal(w, ScreenFit.Fit(w, [Primary]));
        var v = new ScreenRect(10, 10, 300, 200);
        Assert.Equal(v, ScreenFit.Fit(v, []));
    }
}
