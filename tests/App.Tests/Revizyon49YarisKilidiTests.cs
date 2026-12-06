using Timing.App;
using Timing.Protocol;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 49 regresyonu (denetim bulgusu, Yüksek): aynı yarış iki YBT örneğinde aynı anda açılabiliyordu; iki örnek aynı ReaderData
/// dosyalarını tarayıp / aynı reader'a bağlanıp aynı ham satırları iki kez kaydedebiliyordu. Artık yarış kilidi ikinci açılışı açık bir
/// mesajla durdurur; kapanışta kilit kalkar.
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon49YarisKilidiTests
{
    [Fact]
    public async Task Ayni_yaris_ikinci_kez_acilamaz_kapaninca_yeniden_acilir()
    {
        using var dir = new TempDir();
        string db = dir.File(RaceFolder.DbFileName);
        var options = new RuntimeOptions { FolderServices = false };
        var first = EventRuntime.CreateNew(db, "R49 Kilit", DataClass.Real, new AppLog(dir.File("log1")), options);
        Assert.True(File.Exists(RaceLock.PathFor(db)));

        var ex = Assert.Throws<RaceLockedException>(() => EventRuntime.Open(db, new AppLog(dir.File("log2")), options));
        Assert.Contains("başka bir YBT", ex.Message);
        Assert.Equal("R49 Kilit", first.Name);   // ilk örnek etkilenmedi

        await first.DisposeAsync();
        Assert.False(File.Exists(RaceLock.PathFor(db)), "Kapanışta kilit dosyası kalmamalı.");

        await using var again = EventRuntime.Open(db, new AppLog(dir.File("log3")), options);
        Assert.Equal("R49 Kilit", again.Name);
    }

    [Fact]
    public async Task Acik_yarista_kurtarma_hicbir_dosya_tasimadan_durur()
    {
        using var dir = new TempDir();
        string folder = Directory.CreateDirectory(dir.File("yaris")).FullName;
        string db = Path.Combine(folder, RaceFolder.DbFileName);
        var options = new RuntimeOptions { FolderServices = false };
        await using var open = EventRuntime.CreateNew(db, "R49 Kurtarma", DataClass.Real, new AppLog(dir.File("log1")), options);

        Assert.Throws<RaceLockedException>(() => EventRuntime.RecoverFolder(folder, new AppLog(dir.File("log2")), options));
        Assert.True(File.Exists(db));
        Assert.False(Directory.Exists(Path.Combine(folder, RaceFolder.BackupDir)), "Açık (sağlam) yarış kurtarmaya alınmamalı.");
    }

    [Fact]
    public void Kilitli_yaris_klasoru_kopyalanirken_kilit_dosyasi_atlanir()
    {
        using var dir = new TempDir();
        string src = Directory.CreateDirectory(dir.File("kaynak")).FullName;
        string db = Path.Combine(src, RaceFolder.DbFileName);
        File.WriteAllText(db, "x");
        using var lk = RaceLock.Acquire(db);
        string dst = dir.File("hedef");
        RaceFolder.CopyTree(src, dst);
        Assert.True(File.Exists(Path.Combine(dst, RaceFolder.DbFileName)));
        Assert.False(File.Exists(Path.Combine(dst, RaceFolder.DbFileName + RaceLock.Extension)));
    }
}
