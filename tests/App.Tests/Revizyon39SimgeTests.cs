using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Xml.Linq;

namespace App.Tests;

/// <summary>
/// Revizyon 39: resmi YBT program simgesi. Kullanıcının verdiği görsel değişmeden kalır (özet değeri sabit), ICO 16 – 256 px arası
/// çok çözünürlüklüdür (32 bit RGBA kareler); EXE'ye gömülür ve WPF kaynağı olarak pencerelerde kullanılır.
/// </summary>
public sealed class Revizyon39SimgeTests
{
    /// <summary>Kullanıcının verdiği özgün 256 px görselin SHA-256 özeti. Sonraki sürümlerde aynı simge kullanılmalı.</summary>
    private const string MasterSha256 = "A35D22010773B07BD8A69B2201823F0FDE917FAF20E2CE165AFF877142AA8EEB";

    private static readonly int[] Expected = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];

    [Fact]
    public void Ozgun_gorsel_degismedi()
    {
        byte[] master = File.ReadAllBytes(Asset("ybt-simge-256.png"));
        Assert.Equal(MasterSha256, Convert.ToHexString(SHA256.HashData(master)));
        Assert.Equal((256, 256), PngSize(master));
    }

    [Fact]
    public void Ico_16_ile_256_arasi_cok_cozunurluklu_ve_256_karesi_ozgun_gorsel()
    {
        byte[] ico = File.ReadAllBytes(Asset("YBT.ico"));
        Assert.Equal(0, BitConverter.ToUInt16(ico, 0));
        Assert.Equal(1, BitConverter.ToUInt16(ico, 2)); // simge
        int count = BitConverter.ToUInt16(ico, 4);
        var sizes = new List<int>();
        for (int i = 0; i < count; i++)
        {
            int o = 6 + 16 * i;
            int w = ico[o] == 0 ? 256 : ico[o], h = ico[o + 1] == 0 ? 256 : ico[o + 1];
            Assert.Equal(w, h);
            Assert.Equal(32, BitConverter.ToUInt16(ico, o + 6));
            int size = (int)BitConverter.ToUInt32(ico, o + 8), offset = (int)BitConverter.ToUInt32(ico, o + 12);
            Assert.True(offset + size <= ico.Length);
            byte[] data = ico[offset..(offset + size)];
            Assert.Equal((w, h), PngSize(data)); // kare içeriği bildirilen boyutta
            // ICO içindeki PNG kare 8 bit RGBA olmalı; 24 bit RGB kareyi Windows / WIC atlıyordu (ilk denemede 256 px kare okunmadı).
            Assert.Equal(8, data[24]);
            Assert.Equal(6, data[25]);
            sizes.Add(w);
        }
        Assert.Equal(Expected, sizes);
        // 256 px karenin piksellerinin özgün görselle birebir aynılığını tools\simge-olustur.ps1 ve --r39 tanılaması denetler.
    }

    [Fact]
    public void Simge_exeye_gomulur_ve_pencere_kaynagi_olarak_derlenir()
    {
        var csproj = XDocument.Load(Path.Combine(RepoRoot(), "src", "Timing.Desktop", "Timing.Desktop.csproj"));
        Assert.Equal(@"Assets\YBT.ico", csproj.Descendants("ApplicationIcon").Single().Value.Trim());
        Assert.Contains(csproj.Descendants("Resource"), e => (string?)e.Attribute("Include") == @"Assets\YBT.ico");
        string code = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Timing.Desktop", "App.xaml.cs"));
        Assert.Contains("AppIcon.ApplyToAllWindows()", code, StringComparison.Ordinal);
    }

    private static (int W, int H) PngSize(byte[] png)
    {
        Assert.True(png.Length > 24 && png[0] == 0x89 && png[1] == (byte)'P' && png[2] == (byte)'N' && png[3] == (byte)'G', "PNG değil");
        static int Be(byte[] b, int i) => (b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3];
        return (Be(png, 16), Be(png, 20));
    }

    private static string Asset(string name) => Path.Combine(RepoRoot(), "src", "Timing.Desktop", "Assets", name);

    private static string RepoRoot([CallerFilePath] string source = "")
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(source)!); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "TimingControlCenter.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("Depo kökü bulunamadı: " + source);
    }
}
