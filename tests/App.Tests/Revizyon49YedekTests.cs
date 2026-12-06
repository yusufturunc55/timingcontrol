using Timing.App;
using Timing.Protocol;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 49 regresyonu (denetim bulgusu, Yüksek): işlem öncesi alınan güvenlik yedekleri ("önce yedek") düzenli yedeklerle aynı ad önekini
/// taşıdığı için düzenli yedek seyreltmesi (varsayılan 5) onları da siliyordu; yaklaşık 50 dakika sonra geri dönüş noktası kalmıyordu.
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon49YedekTests
{
    [Fact]
    public async Task Islem_oncesi_yedek_duzenli_yedek_seyreltmesiyle_silinmez()
    {
        using var dir = new TempDir();
        await using var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R49 Yedek", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false });
        string backups = dir.File("Backup");
        string safety = rt.SafetyBackup(backups);
        Assert.Contains(BackupManager.SafetyMarker, Path.GetFileName(safety));

        for (int i = 0; i < 8; i++) rt.Backup(backups, keep: 3);

        Assert.True(File.Exists(safety), "İşlem öncesi güvenlik yedeği seyreltmeyle silindi.");
        var all = Directory.GetFiles(backups, "*" + EventDatabase.Extension);
        Assert.Equal(3, all.Count(f => !f.Contains(BackupManager.SafetyMarker, StringComparison.Ordinal)));   // düzenli yedek seyreltmesi sürüyor
        // Güvenlik yedeği geçerli bir yarış dosyasıdır (geri yüklenebilir).
        Assert.Equal("R49 Yedek", EventDatabase.Peek(safety)?.Name);
    }
}
