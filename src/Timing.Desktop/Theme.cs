using System.Windows;
using System.Windows.Media;

namespace Timing.Desktop;

/// <summary>
/// Koyu / açık tema. Renk fırçaları seçilen temaya göre üretilir, ardından stiller (Styles.xaml) yüklenir.
/// Tema uygulama açılırken belirlenir; değişiklik yeniden başlatınca geçerli olur.
/// </summary>
public static class Theme
{
    private static readonly (string Key, string Dark, string Light)[] Colors =
    [
        // Onaylı tasarım paleti (DESIGN_SYSTEM.md). Sıra: anahtar, koyu tema, açık tema.
        ("BgBrush", "#12161C", "#ECEEF2"),            // ana arka plan
        ("PanelBrush", "#1C2128", "#FFFFFF"),         // panel arka planı
        ("Panel2Brush", "#252B33", "#E4E7EC"),        // ikincil panel
        ("RowAltBrush", "#20262D", "#F5F6F8"),        // tablo almaşık satır
        ("BorderBrush", "#363D46", "#C5CAD3"),        // kenarlıklar
        ("TextBrush", "#F1F3F5", "#1B1D21"),          // ana metin
        ("MutedBrush", "#9CA3AF", "#5B6370"),         // ikincil metin
        ("AccentBrush", "#FF9800", "#D9730D"),        // ana vurgu
        ("SelectedBrush", "#E88A00", "#C76A00"),      // seçili alan
        ("AccentDimBrush", "#3D2C0E", "#FBE0C2"),     // vurgu zemini (basılı / üzerinde)
        ("GreenBrush", "#22C55E", "#1A7F37"),         // aktif / online
        ("RedBrush", "#EF4444", "#CF222E"),           // hata / offline
        ("InfoBrush", "#3B82F6", "#1D5FD1"),          // bilgilendirme
        ("AmberBrush", "#F59E0B", "#B7791F"),         // uyarı
        ("SelectionBrush", "#3D2C0E", "#FBE0C2"),     // tablo seçili satır
        ("InputBrush", "#0E1116", "#FFFFFF"),         // giriş alanı / liste zemini
        ("GridLineBrush", "#2EFFFFFF", "#D3D7DE"),    // Excel benzeri tablo çizgileri (koyu temada ince, yarı saydam beyaz)
        ("GridSelectBrush", "#8F5600", "#FFD199"),    // Excel benzeri tabloda seçili satır (turuncu)
        ("PassHeadBrush", "#1C3550", "#D6EAFF"),      // Revizyon 57: nokta başlığı kutucuğu (açık mavi)
        ("PassHeadTextBrush", "#A9D3FF", "#123A66"),  // Revizyon 57: nokta başlığı yazısı
        ("PassBoxBrush", "#00000000", "#FFFFFF"),     // Revizyon 57: derece kutucuğu (koyu temada beyaz yazı, açık temada beyaz zemin)
        // Revizyon 71: READER RENK STANDARDI (siyah / kırmızı / yeşil) — iki temada ve renk körlüğü seçeneğinde AYNI; ortak kaynak ReaderStatusStandard.
        ("ReaderBlackBrush", ReaderStatusStandard.BlackHex, ReaderStatusStandard.BlackHex),
        ("ReaderRedBrush", ReaderStatusStandard.RedHex, ReaderStatusStandard.RedHex),
        ("ReaderGreenBrush", ReaderStatusStandard.GreenHex, ReaderStatusStandard.GreenHex),
        ("ReaderOutlineBrush", ReaderStatusStandard.OutlineHex, "#5B6370"),  // siyah ışık koyu zeminde kaybolmasın diye ince açık çerçeve
    ];

    public static bool IsLight { get; private set; }

    public static void Apply(Application app, string theme)
    {
        IsLight = theme == "light";
        var colors = new ResourceDictionary();
        foreach (var (key, dark, light) in Colors)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(IsLight ? light : dark));
            brush.Freeze();
            colors[key] = brush;
        }
        app.Resources.MergedDictionaries.Clear();
        app.Resources.MergedDictionaries.Add(colors);
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            // Revizyon 62: bileşen adı derlemeden alınır — aynı dosya YBT Client'a da bağlantı olarak derlenir (YBT.Client;component).
            Source = new Uri($"/{typeof(Theme).Assembly.GetName().Name};component/Styles.xaml", UriKind.Relative),
        });
    }

    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    /// <summary>
    /// Revizyon 33: onaylı paletin KOYU (antrasit + turuncu) değeri, seçili temadan bağımsız. Spiker Ekranı uzaktan okunacağı için
    /// açık temada da koyu zemin, beyaz ad, turuncu göğüs no ve yeşil süre kullanır.
    /// </summary>
    public static Brush DarkBrush(string key)
    {
        var dark = Colors.First(c => c.Key == key).Dark;
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark));
        brush.Freeze();
        return brush;
    }
}
