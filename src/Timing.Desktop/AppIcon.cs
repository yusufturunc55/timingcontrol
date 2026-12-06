using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Timing.Desktop;

/// <summary>
/// Resmi YBT program simgesi (Revizyon 39). Tek kaynak: <c>Assets\YBT.ico</c> — EXE'ye <c>ApplicationIcon</c> olarak gömülür
/// (masaüstü kısayolu, görev çubuğu, Başlat menüsü) ve WPF kaynağı olarak bütün pencerelerin sol üst köşesinde, Hakkında ekranında kullanılır.
/// Simge değiştirilmez; boyutlar ICO içindeki karelerden seçilir.
/// </summary>
public static class AppIcon
{
    public const string ResourceUri = "pack://application:,,,/Assets/YBT.ico";

    private static BitmapFrame? _icon;

    /// <summary>Çok çözünürlüklü simge (Window.Icon: Windows uygun boyutu kendisi seçer).</summary>
    public static BitmapFrame Icon => _icon ??= Load();

    private static BitmapFrame Load()
    {
        var decoder = new IconBitmapDecoder(new Uri(ResourceUri), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        return decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
    }

    /// <summary>ICO içindeki kareler (boyut sırasıyla) — tanılama ve Hakkında ekranı için.</summary>
    public static IReadOnlyList<BitmapFrame> Frames()
    {
        var decoder = new IconBitmapDecoder(new Uri(ResourceUri), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        return [.. decoder.Frames.OrderBy(f => f.PixelWidth)];
    }

    /// <summary>İstenen boyuta en yakın (eşit ya da büyük) kare; ölçekleme bulanıklığı olmasın.</summary>
    public static ImageSource Frame(int size)
    {
        var frames = Frames();
        return frames.FirstOrDefault(f => f.PixelWidth >= size) ?? frames[^1];
    }

    /// <summary>
    /// Simgesi atanmamış her pencereye (ana pencere, iletişim kutuları, bağımsız pencereler) program simgesini verir.
    /// Pencerelerin görünümü başka hiçbir şekilde değişmez. Uygulama açılışında bir kez çağrılır.
    /// </summary>
    public static void ApplyToAllWindows()
    {
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Window w && w.Icon is null) w.Icon = Icon;
        }));
    }
}
