namespace Timing.App;

/// <summary>Ekran dikdörtgeni (cihazdan bağımsız birim; WPF DIP).</summary>
public readonly record struct ScreenRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;

    /// <summary>İki dikdörtgenin kesişim alanı (kesişmiyorsa 0).</summary>
    public double OverlapArea(ScreenRect other)
    {
        double w = Math.Min(Right, other.Right) - Math.Max(Left, other.Left);
        double h = Math.Min(Bottom, other.Bottom) - Math.Max(Top, other.Top);
        return w > 0 && h > 0 ? w * h : 0;
    }
}

/// <summary>
/// Revizyon 47: pencerenin açılışta ekran dışına taşmaması ve görev çubuğunu örtmemesi için yerleşim hesabı (yalnızca hesap; pencereye
/// dokunmaz). Çalışma alanı = monitörün görev çubuğu hariç bölümü. Birden çok monitörde pencere en çok örtüştüğü çalışma alanına sığdırılır;
/// hiçbiriyle örtüşmüyorsa (ör. kayıtlı ekran artık bağlı değil) ilk (birincil) çalışma alanına alınır.
/// </summary>
public static class ScreenFit
{
    /// <summary>
    /// Pencereyi çalışma alanına sığdırır: boyut çalışma alanından büyükse küçültülür (en küçük boyut korunur), sonra tamamen içeri kaydırılır.
    /// Zaten içerideyse değişmez.
    /// </summary>
    public static ScreenRect Fit(ScreenRect window, IReadOnlyList<ScreenRect> workAreas, double minWidth = 0, double minHeight = 0)
    {
        if (workAreas.Count == 0 || window.Width <= 0 || window.Height <= 0) return window;
        var area = workAreas.OrderByDescending(a => a.OverlapArea(window)).First();
        if (area.OverlapArea(window) <= 0) area = workAreas[0];
        double w = Math.Max(Math.Min(window.Width, area.Width), Math.Min(minWidth, window.Width));
        double h = Math.Max(Math.Min(window.Height, area.Height), Math.Min(minHeight, window.Height));
        double left = w >= area.Width ? area.Left : Math.Clamp(window.Left, area.Left, area.Right - w);
        double top = h >= area.Height ? area.Top : Math.Clamp(window.Top, area.Top, area.Bottom - h);
        return new ScreenRect(left, top, w, h);
    }

    /// <summary>
    /// Ekranı kaplamış (maximize) pencerenin görünen çalışma alanının dışında kalan kenar payları. Windows, kenarlıklı pencereyi ekranı kaplarken
    /// çerçeve kalınlığı kadar dışarı taşırır; özel başlık çubuğunda bu pay iç kenar boşluğu olarak verilir ki içerik ekranda kalsın.
    /// </summary>
    public static (double Left, double Top, double Right, double Bottom) MaximizedOverflow(ScreenRect window, ScreenRect workArea) =>
        (Math.Max(0, workArea.Left - window.Left), Math.Max(0, workArea.Top - window.Top),
         Math.Max(0, window.Right - workArea.Right), Math.Max(0, window.Bottom - workArea.Bottom));
}
