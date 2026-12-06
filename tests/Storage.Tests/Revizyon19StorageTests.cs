using Timing.Protocol;
using Timing.Storage;

namespace Storage.Tests;

/// <summary>
/// Revizyon 19-C / 21: yarış arşivi C:\YBT yalnızca yarış klasörlerini içerir; ayarlar / kayıtlar uygulama verisi klasöründe. Önceki sürümlerin
/// klasörlerindeki veriler taşınmaz / silinmez, yalnızca ayar dosyası kopyalanır.
/// </summary>
public class Revizyon19StorageTests
{
    [Fact]
    public void Varsayilan_yaris_klasoru_C_YBT_uygulama_verisi_ayri()
    {
        Assert.Equal(@"C:\YBT", DataPaths.DefaultRoot);
        Assert.NotEqual(DataPaths.DefaultRoot, DataPaths.DefaultAppRoot, StringComparer.OrdinalIgnoreCase);
        var paths = new DataPaths(DataPaths.DefaultAppRoot, null, DataPaths.DefaultRoot);
        Assert.Equal(DataPaths.DefaultRoot, paths.RacesRoot);
        Assert.StartsWith(DataPaths.DefaultAppRoot, paths.OfflineDir, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(DataPaths.DefaultAppRoot, paths.SimRacesRoot, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(DataPaths.DefaultAppRoot, paths.TempRoot, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(DataPaths.DefaultAppRoot, paths.LogsDir, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Ayarlar_onceki_klasorden_kopyalanir_ustune_yazilmaz_eski_dosya_kalir()
    {
        using var dir = new TempDir();
        string root = dir.File("uygulama"), ybt08 = dir.File("YBT"), legacy = dir.File("eski");
        Directory.CreateDirectory(legacy);
        Directory.CreateDirectory(ybt08);
        File.WriteAllText(Path.Combine(legacy, "ayarlar.json"), "{\"eski\":1}");
        File.WriteAllText(Path.Combine(ybt08, "ayarlar.json"), "{\"s08\":1}");

        var (used, note) = DataPaths.PrepareDefaultRoot(root, ybt08, legacy);
        Assert.Equal(root, used);
        Assert.NotNull(note);
        Assert.Equal("{\"s08\":1}", File.ReadAllText(Path.Combine(root, "ayarlar.json")));    // en yeni sürümünki önce
        Assert.True(File.Exists(Path.Combine(ybt08, "ayarlar.json")));                        // eski dosya yerinde
        Assert.False(Directory.Exists(Path.Combine(ybt08, "Offline")));                       // yarış arşivine klasör yazılmadı

        File.WriteAllText(Path.Combine(root, "ayarlar.json"), "{\"yeni\":1}");
        var (_, again) = DataPaths.PrepareDefaultRoot(root, ybt08, legacy);
        Assert.Null(again);
        Assert.Equal("{\"yeni\":1}", File.ReadAllText(Path.Combine(root, "ayarlar.json")));   // üstüne yazılmadı
    }

    [Fact]
    public void Yazilamayan_klasorde_eski_klasore_doner_yaris_klasoru_bos_kalir()
    {
        using var dir = new TempDir();
        string blocker = dir.File("dosya");
        File.WriteAllText(blocker, "x");                                           // klasör yerine dosya: kullanılamaz
        var (used, note) = DataPaths.PrepareDefaultRoot(Path.Combine(blocker, "YBT"), dir.File("eski"));
        Assert.Equal(dir.File("eski"), used);
        Assert.Contains("kullanılamıyor", note);

        string races = dir.File("Arsiv");
        var (r, n) = DataPaths.PrepareRacesRoot(races, dir.File("uyg"));
        Assert.Equal(races, r);
        Assert.Null(n);
        Assert.Empty(Directory.GetFileSystemEntries(races));                      // hiçbir sistem dosyası / klasörü yok
        var (r2, n2) = DataPaths.PrepareRacesRoot(Path.Combine(blocker, "YBT"), dir.File("uyg"));
        Assert.Equal(Path.Combine(dir.File("uyg"), "Yarislar"), r2);
        Assert.NotNull(n2);
    }

    [Fact]
    public void Eski_klasordeki_yarislar_listede_kalir()
    {
        using var dir = new TempDir();
        var legacy = new DataPaths(dir.File("eski"));
        string old = legacy.NewEventPath("2025", DataClass.Real);
        using (EventDatabase.Create(old, "Eski Yarış", DataClass.Real))
        {
        }
        var paths = new DataPaths(dir.File("YBT")) { LegacyDataRoots = [dir.File("eski")] };
        Assert.Contains(paths.ListEvents(), e => e.Name == "Eski Yarış" && e.IsOldVersionFile);
        Assert.True(File.Exists(old));
    }
}
