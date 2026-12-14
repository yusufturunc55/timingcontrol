namespace Timing.App.Tracking;

/// <summary>Revizyon 89: tam ekran yayın görünümünün satır yükseklikleri (piksel / DIP) ve üst / alt bölümlerin ölçeği.</summary>
public readonly record struct BroadcastRows(double Top, double Course, double Cards, double Scale);

/// <summary>
/// Revizyon 89: Parkur Takibi tam ekran (yayın) yerleşimi. Üst şerit (WR · kronometre · CR) ve alt şerit (ilk üç sporcu kartı) 1920 geniş
/// tasarım ölçüsünde çizilir ve ekran genişliğine göre aynı oranda ölçeklenir; ikisi birlikte yüksekliğin en çok <see cref="MaxBandsFraction"/>
/// kadarını alır, kalan bütün yükseklik parkura verilir. Böylece 1366×768'den 4K'ya kadar hiçbir bölüm ekran dışına taşmaz, kaydırma çubuğu
/// gerekmez. Yalnızca hesap — WPF yok, veri yok.
/// </summary>
public static class BroadcastLayout
{
    public const double DesignWidth = 1920, TopDesignHeight = 150, CardsDesignHeight = 250;
    /// <summary>Üst + alt şeridin yüksekliğe oranı en çok bu kadar (parkur en az %58).</summary>
    public const double MaxBandsFraction = 0.42;
    public const double MinScale = 0.3;
    /// <summary>Fare bu kadar hareketsiz kalınca imleç ve oynatma denetimleri gizlenir.</summary>
    public static readonly TimeSpan IdleHide = TimeSpan.FromSeconds(3);

    public static BroadcastRows Decide(double width, double height)
    {
        if (width <= 0 || height <= 0) return new BroadcastRows(0, 0, 0, MinScale);
        double byWidth = width / DesignWidth;
        double byHeight = height * MaxBandsFraction / (TopDesignHeight + CardsDesignHeight);
        double scale = Math.Max(MinScale, Math.Min(byWidth, byHeight));
        double top = TopDesignHeight * scale, cards = CardsDesignHeight * scale;
        return new BroadcastRows(top, Math.Max(0, height - top - cards), cards, scale);
    }

    /// <summary>Etiket / işaretçi büyütmesi: 1080 yükseklikte 1,25; küçük ekranda 1'in altına inmez, 4K'da en çok 2,6.</summary>
    public static double LabelScale(double height) => Math.Clamp(height / 1080 * 1.25, 1, 2.6);
}
