using Timing.Protocol;
using Timing.Storage;

namespace Storage.Tests;

/// <summary>
/// Revizyon 29: aynı saniyede alınan ikinci yedek "Yedek dosyası zaten var" hatasıyla otomatik yeniden işlemeyi durduruyordu (eski yarış
/// aktarıldıktan hemen sonra açılınca). Yedek adı sıra ekiyle benzersiz olur; var olan yedeğin üzerine asla yazılmaz.
/// </summary>
public class Revizyon29StorageTests
{
    [Fact]
    public void Ayni_saniyede_ikinci_yedek_uzerine_yazmaz_sira_eki_alir()
    {
        using var dir = new TempDir();
        using var db = EventDatabase.Create(dir.File("y.tcc"), "Etap", DataClass.Real);
        string backupDir = dir.File("Backup");
        var t = new DateTime(2026, 12, 6, 10, 0, 0);
        string a = BackupManager.Create(db, backupDir, t);
        long first = new FileInfo(a).Length;
        string b = BackupManager.Create(db, backupDir, t);
        string c = BackupManager.Create(db, backupDir, t);
        Assert.Equal(["Etap_REAL_20261206_100000.tcc", "Etap_REAL_20261206_100000_2.tcc", "Etap_REAL_20261206_100000_3.tcc"],
            new[] { a, b, c }.Select(Path.GetFileName));
        Assert.Equal(first, new FileInfo(a).Length);
        // Seyreltme en yenileri tutar: ekli adlar aynı saniyenin sonraki yedekleridir.
        Assert.Equal(2, BackupManager.Prune(db, backupDir, keep: 1));
        Assert.Equal([Path.GetFileName(c)], Directory.GetFiles(backupDir).Select(Path.GetFileName));
    }
}
