using Timing.Storage;

namespace App.Tests;

/// <summary>Revizyon 49 regresyonu: bozuk ayar dosyası sessizce yutulup sonraki kayıtta eziliyordu (LastEventPath vb. kayboluyordu).</summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon49AyarDosyasiTests
{
    [Fact]
    public void Bozuk_ayar_dosyasi_kopyalanir_ve_bildirilir()
    {
        using var dir = new TempDir();
        string path = dir.File("ayarlar.json");
        File.WriteAllText(path, "{ \"LastEventPath\": \"C:\\\\YBT\\\\yaris\", bozuk");

        var s = AppSettings.Load(path);
        Assert.NotNull(s.LoadProblem);
        Assert.NotNull(s.CorruptCopyPath);
        Assert.Equal(File.ReadAllText(path), File.ReadAllText(s.CorruptCopyPath!));

        // Program varsayılanlarla kaydedince özgün içerik kopyada korunur.
        s.Save(path);
        Assert.Contains("bozuk", File.ReadAllText(s.CorruptCopyPath!));

        // İkinci okuma (açılışta ayarlar iki kez okunur) yeni kopya üretmez.
        File.WriteAllText(path, File.ReadAllText(s.CorruptCopyPath!));
        var again = AppSettings.Load(path);
        Assert.Equal(s.CorruptCopyPath, again.CorruptCopyPath);
        Assert.Single(Directory.GetFiles(dir.Path, "ayarlar.json.bozuk-*"));
    }

    [Fact]
    public void Saglam_ya_da_olmayan_dosyada_sorun_bildirilmez()
    {
        using var dir = new TempDir();
        string path = dir.File("ayarlar.json");
        Assert.Null(AppSettings.Load(path).LoadProblem);
        new AppSettings { LastEventPath = "x" }.Save(path);
        var s = AppSettings.Load(path);
        Assert.Null(s.LoadProblem);
        Assert.Equal("x", s.LastEventPath);
        Assert.DoesNotContain("LoadProblem", File.ReadAllText(path));
    }
}
