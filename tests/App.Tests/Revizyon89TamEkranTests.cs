using Timing.App.Tracking;

namespace App.Tests;

/// <summary>
/// Revizyon 89: Parkur Takibi tam ekran yayın görünümünün yerleşim hesabı (<see cref="BroadcastLayout"/>) — üst şerit + parkur + kartlar her
/// çözünürlükte ekran yüksekliğine tam sığar, parkur yüksekliğin büyük bölümünü alır, ölçek genişlikle orantılı büyür. Ayrıca yayın görünümü
/// kodu tahmin motoruna / yarış verisine yazmaz (kaynak taraması).
/// </summary>
public class Revizyon89TamEkranTests
{
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    [InlineData(3840, 2160)]
    [InlineData(1280, 1024)]   // 5:4
    [InlineData(3440, 1440)]   // ultra geniş
    [InlineData(1080, 1920)]   // dikey monitör
    public void Her_cozunurlukte_bolumler_ekrana_sigar(double w, double h)
    {
        var r = BroadcastLayout.Decide(w, h);
        Assert.Equal(h, r.Top + r.Course + r.Cards, 3);
        Assert.True(r.Top > 0 && r.Cards > 0 && r.Course > 0);
        Assert.True(r.Course >= h * (1 - BroadcastLayout.MaxBandsFraction) - 0.01, $"parkur {r.Course} / {h}");
        // üst ve alt şerit ölçeklenmiş tasarım genişliği ekran genişliğini aşmaz (Viewbox kırpmaz, kaydırma yok)
        Assert.True(BroadcastLayout.DesignWidth * r.Scale <= w + 0.01, $"ölçek {r.Scale}");
        Assert.Equal(BroadcastLayout.TopDesignHeight * r.Scale, r.Top, 3);
        Assert.Equal(BroadcastLayout.CardsDesignHeight * r.Scale, r.Cards, 3);
    }

    [Fact]
    public void Olcek_cozunurlukle_buyur_1920de_tasarim_olcusu()
    {
        Assert.Equal(1, BroadcastLayout.Decide(1920, 1080).Scale, 6);
        Assert.Equal(2, BroadcastLayout.Decide(3840, 2160).Scale, 6);
        Assert.True(BroadcastLayout.Decide(1366, 768).Scale < 1);
        Assert.True(BroadcastLayout.LabelScale(2160) > BroadcastLayout.LabelScale(1080));
        Assert.Equal(1, BroadcastLayout.LabelScale(600), 6);
        Assert.Equal(2.6, BroadcastLayout.LabelScale(10000), 6);
    }

    [Fact]
    public void Gecersiz_boyut_bos_yerlesim()
    {
        var r = BroadcastLayout.Decide(0, 0);
        Assert.Equal(0, r.Top + r.Course + r.Cards);
    }

    [Fact]
    public void Imlec_birkac_saniye_hareketsizlikte_gizlenir() =>
        Assert.InRange(BroadcastLayout.IdleHide.TotalSeconds, 2, 5);

    [Fact]
    public void Yayin_gorunumu_veri_yazmaz_tahmin_motoruna_dokunmaz()
    {
        string root = RepoRoot();
        string src = File.ReadAllText(Path.Combine(root, "src", "Timing.Desktop", "CourseTrackingWindow.Broadcast.cs"))
            + File.ReadAllText(Path.Combine(root, "src", "Timing.App", "Tracking", "BroadcastLayout.cs"));
        foreach (string forbidden in new[] { "GiveRaceStart", "GiveStart(", "SetGun(", "SetGroupGun(", "ResetRaces(", "CentralRaceClient", "OfficialStartsAsync",
                     "SaveManual", "ApplyManual", "SetOverride", "Db.", "ImportPass", "_tracker.", "Compute(", "_player.Play", "_player.Stop", "_player.Pause" })
            Assert.DoesNotContain(forbidden, src, StringComparison.Ordinal);
    }

    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
