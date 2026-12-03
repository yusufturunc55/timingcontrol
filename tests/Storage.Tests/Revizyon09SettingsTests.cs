using Timing.Storage;

namespace Storage.Tests;

/// <summary>Revizyon 09: kayıtlı tablo ayarlarında Chip Time → Mat Time taşıması ve Gun, Mat, ara geçiş sırası.</summary>
public class Revizyon09SettingsTests
{
    [Fact]
    public void Eski_ChipTime_anahtari_MatTime_olur_ve_zaman_sutunlari_yan_yana_gelir()
    {
        using var dir = new TempDir();
        string path = dir.File("settings.json");
        File.WriteAllText(path, """
            {
              "ColumnOrder": ["Bib", "Name", "Gun", "ChipTime", "First", "Last", "Split7", "Split9", "Finish", "Status"],
              "HiddenColumns": ["ChipTime", "Club"],
              "ColumnWidths": { "ChipTime": 121, "Gun": 95 },
              "SortKey": "ChipTime"
            }
            """);

        var s = AppSettings.Load(path);
        Assert.Equal(["Bib", "Name", "Gun", "MatTime", "Split7", "Split9", "First", "Last", "Finish", "Status"], s.ColumnOrder);
        Assert.Equal(["MatTime", "Club"], s.HiddenColumns);
        Assert.Equal(121, s.ColumnWidths["MatTime"]);
        Assert.Equal(95, s.ColumnWidths["Gun"]);
        Assert.False(s.ColumnWidths.ContainsKey("ChipTime"));
        Assert.Equal("MatTime", s.SortKey);
        Assert.Equal(2, s.ColumnLayoutVersion);
    }

    [Fact]
    public void Tasima_bir_kez_yapilir_kullanicinin_sonraki_sirasi_korunur()
    {
        using var dir = new TempDir();
        string path = dir.File("settings.json");
        var s = AppSettings.Load(path);
        s.ColumnOrder = ["Bib", "Finish", "MatTime", "Gun"]; // kullanıcı sütunları sürükleyip değiştirdi
        s.Save(path);

        var again = AppSettings.Load(path);
        Assert.Equal(["Bib", "Finish", "MatTime", "Gun"], again.ColumnOrder);
    }
}
