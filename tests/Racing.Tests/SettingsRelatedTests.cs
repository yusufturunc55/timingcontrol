using Timing.Racing;

namespace Racing.Tests;

public class CooldownTests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);
    private static readonly Athlete A1 = new(1, "101", "058000000001", "Ad", "Soyad", 1, "TUR", "", "E", "30-34", null);

    private static RaceEngine Engine(int defaultGap, int raceCooldown = 0, int finishCooldown = 0, int laps = 5)
    {
        var e = new RaceEngine(TimeSpan.FromSeconds(defaultGap));
        e.Load(
            [new Race(1, "Pist", 1, 5000, laps, Gun, 0, raceCooldown)],
            [new TimingPoint(1, "Start", PointKind.Start, 1, 0), new TimingPoint(3, "Finish", PointKind.Finish, 3, 0, finishCooldown)],
            [A1]);
        return e;
    }

    private static int FinishCrossings(RaceEngine e, params double[] secondsAfterGun)
    {
        foreach (double s in secondsAfterGun) e.ApplyRead(A1.ChipId, 3, Gun.AddSeconds(s));
        e.Recalculate();
        return e.GetCrossings(1).Count(c => c.PointId == 3);
    }

    // Aynı okumalar: 100, 140, 180, 260 sn (aralıklar 40, 40, 80 sn).
    [Theory]
    [InlineData(30, 4)]  // 30 sn: hepsi ayrı geçiş
    [InlineData(60, 2)]  // 60 sn: ilk üçü tek geçiş, sonuncusu ayrı
    [InlineData(120, 1)] // 120 sn: tek geçiş
    public void Varsayilan_cooldown_gecis_sayisini_belirler(int cooldown, int expectedCrossings)
    {
        Assert.Equal(expectedCrossings, FinishCrossings(Engine(cooldown), 100, 140, 180, 260));
    }

    [Fact]
    public void Mesafeye_ozel_cooldown_varsayilanin_onune_gecer()
    {
        Assert.Equal(4, FinishCrossings(Engine(defaultGap: 120, raceCooldown: 30), 100, 140, 180, 260));
    }

    [Fact]
    public void Kontrol_noktasina_ozel_cooldown_mesafeninkinin_onune_gecer()
    {
        Assert.Equal(1, FinishCrossings(Engine(defaultGap: 30, raceCooldown: 30, finishCooldown: 120), 100, 140, 180, 260));
    }

    [Fact]
    public void Cooldown_hicbir_okumayi_yok_saymaz_yalnizca_gruplar()
    {
        var e = Engine(120);
        FinishCrossings(e, 100, 140, 180, 260);
        var crossing = Assert.Single(e.GetCrossings(1));
        Assert.Equal(4, crossing.Reads);
        Assert.Equal(Gun.AddSeconds(100), crossing.First);
        Assert.Equal(Gun.AddSeconds(260), crossing.Last);
        Assert.Equal(4, e.GetResult(1)!.ReadCount);
        Assert.Equal(4, e.ProcessedReads);
    }

    [Fact]
    public void Varsayilan_cooldown_degisince_ayni_okumalar_yeniden_uygulanarak_yeni_sonuc_verir()
    {
        var e = Engine(30, laps: 4);
        Assert.Equal(4, FinishCrossings(e, 100, 140, 180, 260));
        Assert.Equal(AthleteStatus.Finished, e.GetResult(1)!.Status);

        // Ayar değişti: motor baştan kurulur ve aynı ham okumalar yeniden uygulanır.
        e.CrossingGap = TimeSpan.FromSeconds(60);
        e.Load(e.Races, e.Points, e.Athletes);
        Assert.Equal(2, FinishCrossings(e, 100, 140, 180, 260));
        Assert.Equal(AthleteStatus.Started, e.GetResult(1)!.Status); // 4 tur gerekiyordu, artık 2 geçiş var
    }
}

[Collection("TimeFormat")] // Gösterim seçenekleri uygulama genelinde tek olduğu için bu testler sırayla çalışır.
public class TimeDisplayTests : IDisposable
{
    private static readonly TimeSpan Sample = new(0, 2, 5, 9, 378);
    private static readonly DateTime Clock = new(2026, 12, 6, 14, 5, 9, 378);

    public void Dispose() => TimeFormat.Display = new TimeDisplayOptions();

    [Theory]
    [InlineData(0, "2:05:09")]
    [InlineData(1, "2:05:09.3")]
    [InlineData(2, "2:05:09.37")]
    public void Sure_ondalik_basamagi_kesilerek_gosterilir(int decimals, string expected)
    {
        Assert.Equal(expected, TimeFormat.Duration(Sample, decimals));
    }

    [Fact]
    public void Gun_chip_ve_tur_bicimleri_ayri_ayri_ayarlanir()
    {
        TimeFormat.Display = new TimeDisplayOptions { GunDecimals = 0, ChipDecimals = 2, LapDecimals = 1 };
        Assert.Equal("2:05:09", TimeFormat.Gun(Sample));
        Assert.Equal("2:05:09.37", TimeFormat.Mat(Sample));
        Assert.Equal("2:05:09.3", TimeFormat.Lap(Sample));
    }

    [Fact]
    public void Saat_12_ve_24_saat_bicimi_ve_tarih_bicimi()
    {
        TimeFormat.Display = new TimeDisplayOptions { Use24Hour = true, ClockDecimals = 2, DateFormat = "yyyy-MM-dd" };
        Assert.Equal("14:05:09.37", TimeFormat.ShowClock(Clock));
        Assert.Equal("14:05:09", TimeFormat.ShowClock(Clock, withFraction: false));
        Assert.Equal("2026-12-06 14:05:09.37", TimeFormat.ShowDateClock(Clock));

        TimeFormat.Display = new TimeDisplayOptions { Use24Hour = false, ClockDecimals = 0, DateFormat = "dd/MM/yyyy" };
        Assert.Equal("2:05:09 PM", TimeFormat.ShowClock(Clock));
        Assert.Equal("06/12/2026 2:05:09 PM", TimeFormat.ShowDateClock(Clock));
    }

    [Fact]
    public void Gosterim_ayarlari_tam_cozunurluklu_disa_aktarma_bicimini_degistirmez()
    {
        TimeFormat.Display = new TimeDisplayOptions { Use24Hour = false, ClockDecimals = 0, GunDecimals = 0, ChipDecimals = 0, LapDecimals = 0, DateFormat = "MM/dd/yyyy" };
        Assert.Equal("2:05:09.37", TimeFormat.Duration(Sample));
        Assert.Equal("14:05:09.37", TimeFormat.Clock(Clock));
        Assert.Equal("06.12.2026 14:05:09.37", TimeFormat.DateClock(Clock));
    }
}

public class StrictImportTests
{
    private const string Good = "gogus;chip;ad;soyad;mesafe\n1;058000000001;A;B;10K\n2;058000000002;C;D;10K\n";

    [Fact]
    public void Kati_modda_sorunsuz_dosya_aynen_alinir()
    {
        var result = Csv.ImportAthletes(new StringReader(Good), strict: true);
        Assert.False(result.Rejected);
        Assert.Equal(2, result.Athletes.Count);
        Assert.Empty(result.Warnings);
    }

    [Theory]
    [InlineData("gogus;chip;ad;soyad;mesafe\n1;058000000001;A;B;10K\n1;058000000002;C;D;10K\n")] // yinelenen göğüs
    [InlineData("gogus;chip;ad;soyad;mesafe\n1;058000000001;A;B;10K\n2;058000000001;C;D;10K\n")] // yinelenen chip
    [InlineData("gogus;chip;ad;soyad;mesafe\n1;0580000001;A;B;10K\n")]                           // chip 12 karakter değil
    [InlineData("gogus;chip;ad;soyad;mesafe\n1;05800000000z;A;B;10K\n")]                         // chip hex değil
    [InlineData("gogus;chip;ad;soyad;mesafe\n1;058000000001;A;B;\n")]                            // mesafe boş
    public void Kati_modda_tek_sorun_varsa_hicbir_kayit_alinmaz(string csv)
    {
        var strict = Csv.ImportAthletes(new StringReader(csv), strict: true);
        Assert.True(strict.Rejected);
        Assert.Empty(strict.Athletes);
        Assert.True(strict.Warnings.Count >= 2);

        // Aynı dosya normal modda uyarıyla (kısmen) alınır.
        var normal = Csv.ImportAthletes(new StringReader(csv));
        Assert.False(normal.Rejected);
        Assert.NotEmpty(normal.Athletes);
    }
}
