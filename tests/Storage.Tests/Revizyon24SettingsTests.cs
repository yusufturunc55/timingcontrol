using Timing.Storage;

namespace Storage.Tests;

/// <summary>Revizyon 24: sonuç ekranı "Sırala" seçimi yarış başına ayarlarda saklanır; program kapanıp açılınca geri gelir.</summary>
public class Revizyon24SettingsTests
{
    [Fact]
    public void Yaris_basina_siralama_secimi_kaydedilir_ve_yeniden_okunur()
    {
        using var dir = new TempDir();
        string path = dir.File("ayarlar.json");
        string race1 = dir.File(Path.Combine("Yaris A", "YBT.db"));
        string race2 = dir.File(Path.Combine("Yaris B", "YBT.db"));

        var first = AppSettings.Load(path);
        Assert.Null(first.GetResultSort(race1)); // kayıt yok → sütun sıralaması
        first.SetResultSort(race1, "OnGunResult");
        first.SetResultSort(race2, "OnWarnings");
        first.Save(path);

        var second = AppSettings.Load(path); // program yeniden açıldı
        Assert.Equal("OnGunResult", second.GetResultSort(race1));
        Assert.Equal("OnWarnings", second.GetResultSort(race2));
        Assert.Equal("OnGunResult", second.GetResultSort(race1.ToUpperInvariant())); // Windows yolu: büyük/küçük harf duyarsız

        second.SetResultSort(race1, null); // sütun başlığına tıklandı → kayıt kalkar
        second.Save(path);
        var third = AppSettings.Load(path);
        Assert.Null(third.GetResultSort(race1));
        Assert.Equal("OnWarnings", third.GetResultSort(race2));
        Assert.Null(third.GetResultSort(null));
        third.SetResultSort(null, "OnBib"); // yarış açık değil → yok sayılır
        Assert.Single(third.ResultSortByEvent);
    }

    [Fact]
    public void Eski_ayar_dosyasi_siralama_alani_olmadan_acilir()
    {
        using var dir = new TempDir();
        string path = dir.File("ayarlar.json");
        File.WriteAllText(path, "{\"Language\":\"tr\",\"SortKey\":\"Gun\"}");
        var s = AppSettings.Load(path);
        Assert.Empty(s.ResultSortByEvent);
        Assert.Equal("Gun", s.SortKey);
        var copy = s.Clone();
        copy.SetResultSort("x.db", "OnBib");
        Assert.Equal("OnBib", copy.GetResultSort("x.db"));
    }
}
