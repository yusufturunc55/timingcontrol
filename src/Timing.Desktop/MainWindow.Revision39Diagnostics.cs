using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Timing.App;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r39): resmi program simgesi (Revizyon 39). EXE'ye gömülü simge (Windows'un okuduğu kaynak), ICO içindeki boyutlar,
    /// ana pencere ve diğer pencerelerin sol üst köşesi, Hakkında ekranı denetlenir. Yalnızca okur.
    /// </summary>
    public async Task<string> RunRevision39DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => IsVisible, 10000);
        Pump();

        // 1) ICO kaynağı: 16 – 256 arası boyutlar
        var frames = AppIcon.Frames();
        var sizes = frames.Select(f => f.PixelWidth).ToList();
        Ok(sizes.Contains(16) && sizes.Contains(32) && sizes.Contains(48) && sizes.Contains(256) && sizes.Min() == 16 && sizes.Max() == 256,
            "ICO boyutları: " + string.Join(", ", sizes));
        Ok(frames.All(f => f.PixelWidth == f.PixelHeight), "Tüm kareler kare biçimli.");
        // 256 px kare = kullanıcının özgün görseli (piksel piksel; programın içindeki ICO ile depodaki özgün PNG)
        string? masterPath = FindUp(AppContext.BaseDirectory, Path.Combine("src", "Timing.Desktop", "Assets", "ybt-simge-256.png"))
            ?? FindUp(Environment.CurrentDirectory, Path.Combine("src", "Timing.Desktop", "Assets", "ybt-simge-256.png"));
        if (masterPath is null) report.AppendLine("[BİLGİ] Özgün PNG bulunamadı (depo dışında çalışıyor); piksel karşılaştırması tools\\simge-olustur.ps1 ile yapıldı.");
        else
        {
            var master = BitmapFrame.Create(new Uri(masterPath), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Ok(SamePixels(master, frames[^1]), "256 px kare özgün görselle piksel piksel aynı (" + masterPath + ").");
        }

        // 2) EXE'ye gömülü simge (Windows kısayol / görev çubuğu / Başlat menüsü bunu kullanır)
        string exe = Environment.ProcessPath ?? "";
        uint groups = CountIconGroups(exe, out int smallest, out int largest);
        Ok(groups >= 1, $"EXE içinde simge grubu: {groups} ({Path.GetFileName(exe)}).");
        Ok(largest == 256 && smallest == 16, $"EXE simgesindeki boyutlar: {smallest} – {largest} px.");

        // 3) Pencerelerin sol üst köşesi
        Ok(ReferenceEquals(Icon, AppIcon.Icon), "Ana pencere simgesi = program simgesi.");
        var about = BuildAboutDialog();
        about.Show();
        await WaitFor(() => about.IsLoaded, 5000);
        Pump();
        Ok(ReferenceEquals(about.Icon, AppIcon.Icon), "Hakkında penceresinin simgesi = program simgesi.");
        var image = FindChild<Image>(about, i => i.Name == "AboutIcon");
        Ok(image?.Source is BitmapSource bs && bs.PixelWidth >= 64 && image.ActualWidth == 64,
            $"Hakkında ekranında simge görünür ({image?.ActualWidth:0} px, kaynak {(image?.Source as BitmapSource)?.PixelWidth} px).");
        Ok(FindChild<TextBlock>(about, t => t.Text.Contains(MainViewModel.Program.Short, StringComparison.Ordinal)) is not null,
            "Hakkında metni korunuyor (sürüm " + MainViewModel.Program.Short + ").");
        SaveWindowImage(about, Path.Combine(outDir, "r39-01-hakkinda.png"));
        about.Close();

        var speaker = OpsWindows.ShowSpeaker(this);
        if (speaker is not null)
        {
            await WaitFor(() => speaker.IsLoaded, 5000);
            Pump();
            Ok(ReferenceEquals(speaker.Icon, AppIcon.Icon), "Bağımsız pencere (Spiker Ekranı) simgesi = program simgesi.");
            speaker.Close();
        }
        if (Rt is { } rt && rt.Engine.Races.FirstOrDefault() is { } race)
        {
            var w = ShowDistanceEditor(race.Id, modal: false);
            await WaitFor(() => w.IsLoaded, 5000);
            Pump();
            Ok(ReferenceEquals(w.Icon, AppIcon.Icon), "Mesafe Düzenle penceresi simgesi = program simgesi.");
            w.Close();
        }
        return report.ToString();
    }

    private static string? FindUp(string start, string relative)
    {
        for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, relative))) return Path.Combine(dir.FullName, relative);
        return null;
    }

    private static bool SamePixels(BitmapSource a, BitmapSource b)
    {
        static byte[] Bgra(BitmapSource s)
        {
            var c = new FormatConvertedBitmap(s, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            var buf = new byte[c.PixelWidth * c.PixelHeight * 4];
            c.CopyPixels(buf, c.PixelWidth * 4, 0);
            return buf;
        }
        return a.PixelWidth == b.PixelWidth && a.PixelHeight == b.PixelHeight && Bgra(a).AsSpan().SequenceEqual(Bgra(b));
    }

    private static T? FindChild<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
    {
        int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t && match(t)) return t;
            if (FindChild(child, match) is { } found) return found;
        }
        return null;
    }

    // ---- Windows kaynak API'si: EXE'deki RT_GROUP_ICON (14) kaynaklarını sayar, en büyük boyutu bulur
    private const uint LoadLibraryAsDatafile = 0x2;

    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool FreeLibrary(IntPtr module);

    private delegate bool EnumResNameProc(IntPtr module, IntPtr type, IntPtr name, IntPtr param);

    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool EnumResourceNames(IntPtr module, IntPtr type, EnumResNameProc proc, IntPtr param);

    [DllImport("kernel32", SetLastError = true)]
    private static extern IntPtr FindResource(IntPtr module, IntPtr name, IntPtr type);

    [DllImport("kernel32", SetLastError = true)]
    private static extern IntPtr LoadResource(IntPtr module, IntPtr res);

    [DllImport("kernel32", SetLastError = true)]
    private static extern IntPtr LockResource(IntPtr data);

    [DllImport("kernel32", SetLastError = true)]
    private static extern uint SizeofResource(IntPtr module, IntPtr res);

    private static uint CountIconGroups(string exe, out int smallest, out int largest)
    {
        int big = 0, small = int.MaxValue;
        uint count = 0;
        var module = LoadLibraryEx(exe, IntPtr.Zero, LoadLibraryAsDatafile);
        if (module == IntPtr.Zero) { smallest = largest = 0; return 0; }
        try
        {
            EnumResourceNames(module, 14, (m, type, name, _) =>
            {
                count++;
                var res = FindResource(m, name, type);
                if (res == IntPtr.Zero) return true;
                uint size = SizeofResource(m, res);
                var ptr = LockResource(LoadResource(m, res));
                if (ptr == IntPtr.Zero || size < 6) return true;
                var data = new byte[size];
                Marshal.Copy(ptr, data, 0, (int)size);
                int n = BitConverter.ToUInt16(data, 4);
                for (int i = 0; i < n && 6 + 14 * i + 14 <= data.Length; i++)
                {
                    int w = data[6 + 14 * i];
                    big = Math.Max(big, w == 0 ? 256 : w);
                    small = Math.Min(small, w == 0 ? 256 : w);
                }
                return true;
            }, IntPtr.Zero);
        }
        finally
        {
            FreeLibrary(module);
        }
        largest = big;
        smallest = small == int.MaxValue ? 0 : small;
        return count;
    }
}
