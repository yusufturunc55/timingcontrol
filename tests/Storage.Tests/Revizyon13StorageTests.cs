using Timing.Storage;

namespace Storage.Tests;

/// <summary>Revizyon 13: açılışta otomatik açılacak son yarışın yolu ayar dosyasında kalıcıdır (Türkçe karakter ve boşluk dahil).</summary>
public class Revizyon13StorageTests
{
    [Fact]
    public void Son_acik_yaris_yolu_kaydedilir_ve_yeniden_okunur()
    {
        using var dir = new TempDir();
        string path = dir.File("ayarlar.json");
        var s = AppSettings.Load(path);
        Assert.Null(s.LastEventPath);
        s.LastEventPath = @"C:\Users\hazır2\AppData\Local\TimingControlCenter\yarislar\gercek\Kalıcılık Testi (2).tcc";
        s.Save(path);
        Assert.Equal(s.LastEventPath, AppSettings.Load(path).LastEventPath);

        // Yalnızca son yarış yolunu içeren (eski / elle yazılmış) ayar dosyası da okunur; diğer ayarlar varsayılan kalır.
        File.WriteAllText(path, "{ \"LastEventPath\": \"D:\\\\Yarışlar\\\\Maraton.tcc\" }");
        var partial = AppSettings.Load(path);
        Assert.Equal(@"D:\Yarışlar\Maraton.tcc", partial.LastEventPath);
        Assert.Equal(5, partial.BackupKeep);
    }
}
