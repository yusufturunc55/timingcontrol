using Timing.Racing;

namespace Racing.Tests;

public class RaceEngineTests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);
    private const int Start = 1, Cp = 2, Finish = 3;

    private static readonly TimingPoint[] Points =
    [
        new(Start, "Start", PointKind.Start, 1, 0),
        new(Cp, "5K", PointKind.Checkpoint, 2, 5000),
        new(Finish, "Finish", PointKind.Finish, 3, 0),
    ];

    private static Athlete A(int id, string gender = "E", string age = "30-34", int race = 1, AthleteStatus? st = null) =>
        new(id, (100 + id).ToString(), $"05800000000{id:x1}", "Ad" + id, "Soyad", race, "TUR", "", gender, age, st);

    private static RaceEngine Engine(params Athlete[] athletes) => Engine(new Race(1, "10K", 1, 10000, 1, Gun, 0), athletes);

    private static RaceEngine Engine(Race race, params Athlete[] athletes)
    {
        var e = new RaceEngine(TimeSpan.FromSeconds(30));
        e.Load([race], Points, athletes);
        return e;
    }

    private static DateTime T(double secondsAfterGun) => Gun.AddSeconds(secondsAfterGun);

    [Fact]
    public void Gun_ve_mat_time_dogru_hesaplanir()
    {
        var e = Engine(A(1));
        // Start halısında 3 okuma: chip start = SON görülme (12.4 sn).
        e.ApplyRead(A(1).ChipId, Start, T(11.9));
        e.ApplyRead(A(1).ChipId, Start, T(12.1));
        e.ApplyRead(A(1).ChipId, Start, T(12.4));
        e.ApplyRead(A(1).ChipId, Cp, T(1500));
        // Finish halısında 3 okuma: finish = İLK görülme (3000.0 sn).
        e.ApplyRead(A(1).ChipId, Finish, T(3000.0));
        e.ApplyRead(A(1).ChipId, Finish, T(3000.3));
        e.ApplyRead(A(1).ChipId, Finish, T(3000.9));
        e.Recalculate();

        var r = e.GetResult(1)!;
        Assert.Equal(AthleteStatus.Finished, r.Status);
        Assert.Equal(TimeSpan.FromSeconds(3000.0), r.GunTime);
        Assert.Equal(TimeSpan.FromSeconds(3000.0 - 12.4), r.MatTime);
        Assert.Equal(TimeSpan.FromSeconds(1500), r.Splits[0]);
        Assert.Equal(T(11.9), r.FirstPass);
        Assert.Equal(T(3000.9), r.LastPass);
        Assert.Equal(1, r.OverallRank);
        Assert.Equal(1, r.CategoryRank);
        Assert.False(r.ChipStartMissing);
        Assert.Equal(7, r.ReadCount);
        Assert.Single(r.Laps);
    }

    [Fact]
    public void Ayni_gecisteki_tekrar_okumalar_tek_gecis_ayri_gecisler_ayri_sayilir()
    {
        var e = Engine(new Race(1, "Pist", 1, 10000, 3, Gun, 0), A(1));
        string chip = A(1).ChipId;
        e.ApplyRead(chip, Start, T(1));
        foreach (double lap in new[] { 600.0, 1210.0, 1830.0 })
        {
            e.ApplyRead(chip, Finish, T(lap));
            e.ApplyRead(chip, Finish, T(lap + 0.4)); // aynı geçişin tekrarı
            e.ApplyRead(chip, Finish, T(lap + 5));   // yedek halı
        }
        e.Recalculate();

        var crossings = e.GetCrossings(1).Where(c => c.PointId == Finish).ToList();
        Assert.Equal(3, crossings.Count);
        Assert.All(crossings, c => Assert.Equal(3, c.Reads));
        var r = e.GetResult(1)!;
        Assert.Equal(AthleteStatus.Finished, r.Status);
        Assert.Equal(TimeSpan.FromSeconds(1830), r.GunTime);
        Assert.Equal([TimeSpan.FromSeconds(599), TimeSpan.FromSeconds(610), TimeSpan.FromSeconds(620)], r.Laps);
    }

    [Fact]
    public void Tur_sayisi_tamamlanmadan_finish_sayilmaz()
    {
        var e = Engine(new Race(1, "Pist", 1, 10000, 3, Gun, 0), A(1));
        e.ApplyRead(A(1).ChipId, Finish, T(600));
        e.ApplyRead(A(1).ChipId, Finish, T(1200));
        e.Recalculate();

        var r = e.GetResult(1)!;
        Assert.Equal(AthleteStatus.Started, r.Status);
        Assert.Null(r.GunTime);
        Assert.Equal(2, r.Laps.Length);
    }

    [Fact]
    public void Okuma_sirasi_sonucu_degistirmez()
    {
        var reads = new List<(int Point, double Sec)>
        {
            (Start, 10), (Start, 10.5), (Cp, 1400), (Cp, 1400.6), (Finish, 2900), (Finish, 2900.2), (Finish, 2904), (Start, 9.8),
        };
        AthleteResult Run(IEnumerable<(int Point, double Sec)> order)
        {
            var e = Engine(A(1));
            foreach (var (p, s) in order) e.ApplyRead(A(1).ChipId, p, T(s));
            e.Recalculate();
            return e.GetResult(1)!;
        }

        var expected = Run(reads);
        var random = new Random(5);
        for (int i = 0; i < 50; i++)
        {
            var actual = Run(reads.OrderBy(_ => random.Next()));
            Assert.Equal(expected.GunTime, actual.GunTime);
            Assert.Equal(expected.MatTime, actual.MatTime);
            Assert.Equal(expected.Splits, actual.Splits);
            Assert.Equal(expected.FirstPass, actual.FirstPass);
            Assert.Equal(expected.LastPass, actual.LastPass);
        }
    }

    [Fact]
    public void Start_mati_okumasi_yoksa_mat_time_bos_gun_time_hesaplanir()
    {
        var e = Engine(A(1));
        e.ApplyRead(A(1).ChipId, Finish, T(2500));
        e.Recalculate();

        var r = e.GetResult(1)!;
        Assert.Equal(AthleteStatus.Finished, r.Status);
        Assert.Equal(TimeSpan.FromSeconds(2500), r.GunTime);
        Assert.Null(r.MatTime); // Revizyon 09: Gun Time'a eşitlenmez, tahmin edilmez
        Assert.True(r.ChipStartMissing);
    }

    [Fact]
    public void Start_verilmeden_sonuc_hesaplanmaz_ama_okumalar_tutulur()
    {
        var e = Engine(new Race(1, "10K", 1, 10000, 1, null, 0), A(1));
        e.ApplyRead(A(1).ChipId, Finish, T(2500));
        e.Recalculate();
        Assert.Equal(AthleteStatus.Registered, e.GetResult(1)!.Status);
        Assert.Null(e.GetResult(1)!.GunTime);

        // Start sonradan verilince aynı okumalarla sonuç oluşur.
        e.UpsertRace(new Race(1, "10K", 1, 10000, 1, Gun, 0));
        e.Recalculate();
        Assert.Equal(AthleteStatus.Finished, e.GetResult(1)!.Status);
        Assert.Equal(TimeSpan.FromSeconds(2500), e.GetResult(1)!.GunTime);
    }

    [Fact]
    public void Starttan_onceki_finish_okumasi_sayilmaz()
    {
        var e = Engine(A(1));
        e.ApplyRead(A(1).ChipId, Finish, T(-300)); // ısınırken halıdan geçti
        e.Recalculate();
        Assert.Equal(AthleteStatus.Registered, e.GetResult(1)!.Status);
    }

    [Fact]
    public void Siralama_gun_time_a_gore_kategori_siralamasi_cinsiyet_ve_yasa_gore()
    {
        var a1 = A(1, "E", "30-34");
        var a2 = A(2, "K", "30-34");
        var a3 = A(3, "E", "30-34");
        var a4 = A(4, "E", "40-44");
        var a5 = A(5, "E", "30-34", st: AthleteStatus.Dsq);
        var e = Engine(a1, a2, a3, a4, a5);
        e.ApplyRead(a1.ChipId, Finish, T(2000));
        e.ApplyRead(a2.ChipId, Finish, T(1900));
        e.ApplyRead(a3.ChipId, Finish, T(1950));
        e.ApplyRead(a4.ChipId, Finish, T(2100));
        e.ApplyRead(a5.ChipId, Finish, T(1800)); // en hızlı ama diskalifiye
        e.Recalculate();

        Assert.Equal((1, 1), (e.GetResult(2)!.OverallRank, e.GetResult(2)!.CategoryRank));
        Assert.Equal((2, 1), (e.GetResult(3)!.OverallRank, e.GetResult(3)!.CategoryRank));
        Assert.Equal((3, 2), (e.GetResult(1)!.OverallRank, e.GetResult(1)!.CategoryRank));
        Assert.Equal((4, 1), (e.GetResult(4)!.OverallRank, e.GetResult(4)!.CategoryRank));
        Assert.Equal(AthleteStatus.Dsq, e.GetResult(5)!.Status);
        Assert.Null(e.GetResult(5)!.OverallRank);
        Assert.Equal(new RaceSummary(1, 5, 5, 4), e.GetSummary(1));
        Assert.Equal(4, e.FinishedCount);
    }

    [Fact]
    public void Yeni_finisher_gelince_yalnizca_etkilenen_siralamalar_degisir()
    {
        var e = Engine(A(1), A(2), A(3));
        e.ApplyRead(A(1).ChipId, Finish, T(2000));
        e.ApplyRead(A(2).ChipId, Finish, T(2100));
        e.Recalculate();

        e.ApplyRead(A(3).ChipId, Finish, T(2050)); // araya girdi
        var changed = e.Recalculate();

        Assert.Equal([2, 3], changed.Select(c => c.AthleteId).Order());
        Assert.Equal(3, e.GetResult(2)!.OverallRank);
        Assert.Equal(2, e.GetResult(3)!.OverallRank);
        Assert.Empty(e.Recalculate());
    }

    [Fact]
    public void Bilinmeyen_chip_sayilir_ve_sporcuya_atandiginda_listeden_cikar()
    {
        var e = Engine(A(1));
        Assert.False(e.ApplyRead("058ffffffff1", Finish, T(100)));
        Assert.False(e.ApplyRead("058ffffffff1", Finish, T(105)));
        Assert.False(e.ApplyRead("058ffffffff2", Start, T(5)));

        var unknown = e.GetUnknownTags();
        Assert.Equal(2, unknown.Count);
        var u = unknown.Single(x => x.TagId == "058ffffffff1");
        Assert.Equal((2, T(100), T(105), Finish), (u.Count, u.First, u.Last, u.LastPointId));
        Assert.Equal(0, e.ProcessedReads);

        e.UpsertAthlete(new Athlete(9, "999", "058ffffffff1", "Yeni", "Sporcu", 1, "", "", "E", "", null));
        Assert.Single(e.GetUnknownTags());
    }

    [Fact]
    public void Manuel_zaman_gecis_olarak_uygulanir_ve_isaretlenir()
    {
        var e = Engine(A(1));
        Assert.True(e.ApplyManual("101", Finish, T(2400)));
        Assert.False(e.ApplyManual("yok", Finish, T(2400)));
        e.Recalculate();

        Assert.Equal(TimeSpan.FromSeconds(2400), e.GetResult(1)!.GunTime);
        Assert.True(Assert.Single(e.GetCrossings(1)).Manual);
    }

    [Fact]
    public void Durum_gecersiz_kilma_hesaplanan_durumun_onune_gecer()
    {
        var e = Engine(A(1, st: AthleteStatus.Dnf), A(2, st: AthleteStatus.Dns), A(3));
        e.ApplyRead(A(1).ChipId, Start, T(5));
        e.ApplyRead(A(3).ChipId, Start, T(5));
        e.Recalculate();

        Assert.Equal(AthleteStatus.Dnf, e.GetResult(1)!.Status);
        Assert.Equal(AthleteStatus.Dns, e.GetResult(2)!.Status);
        Assert.Equal(AthleteStatus.Started, e.GetResult(3)!.Status);
        Assert.Equal(new RaceSummary(1, 3, 2, 0), e.GetSummary(1));
    }

    [Fact]
    public void En_kisa_gecerli_sure_erken_finish_okumasini_eler()
    {
        var e = Engine(new Race(1, "10K", 1, 10000, 1, Gun, 600), A(1));
        e.ApplyRead(A(1).ChipId, Finish, T(120));  // start koridorundan çıkarken finish halısı
        e.ApplyRead(A(1).ChipId, Finish, T(2700));
        e.Recalculate();
        Assert.Equal(TimeSpan.FromSeconds(2700), e.GetResult(1)!.GunTime);
    }

    [Fact]
    public void Sporcu_guncellenince_eski_gecisleri_temizlenir()
    {
        var e = Engine(A(1));
        e.ApplyRead(A(1).ChipId, Finish, T(2000));
        e.Recalculate();
        Assert.Equal(1, e.FinishedCount);

        e.UpsertAthlete(A(1) with { ChipId = "058000000abc" });
        e.Recalculate();

        Assert.Equal(AthleteStatus.Registered, e.GetResult(1)!.Status);
        Assert.Equal(0, e.FinishedCount);
        Assert.Null(e.FindByChip(A(1).ChipId));
        Assert.NotNull(e.FindByChip("058000000ABC")); // büyük/küçük harf duyarsız
    }
}

public class CsvAndSampleTests
{
    [Fact]
    public void Sporcu_CSV_si_baslik_adlarindan_taninir()
    {
        string csv = "Göğüs No;Chip;Ad;Soyad;Mesafe;Ülke;Kulüp;Cinsiyet;Kategori\n" +
                     "101;058AAAAAAAA1;Ayşe;Yılmaz;10K;TUR;\"Koşu; Kulübü\";K;30-34\n" +
                     "102;058aaaaaaaa2;Ali;Kaya;Marathon;TUR;;E;40-44\n" +
                     "101;058aaaaaaaa3;Yinelenen;Bib;10K;;;;\n" +
                     ";058aaaaaaaa4;Bib;Yok;10K;;;;\n" +
                     "103;058aaaaaaaa2;Chip;Yinelenen;10K;;;;\n";

        var result = Csv.ImportAthletes(new StringReader(csv));

        Assert.Equal(3, result.Athletes.Count);
        Assert.Equal(new ImportedAthlete("101", "058aaaaaaaa1", "Ayşe", "Yılmaz", "10K", "TUR", "Koşu; Kulübü", "K", "30-34"), result.Athletes[0]);
        Assert.Equal("", result.Athletes[2].ChipId);
        Assert.Equal(3, result.Warnings.Count);
    }

    [Fact]
    public void Virgullu_ingilizce_basliklar_da_okunur()
    {
        var result = Csv.ImportAthletes(new StringReader("bib,chip_id,first_name,last_name,race,gender\n7,058000000007,John,Smith,Half Marathon,M\n"));
        var a = Assert.Single(result.Athletes);
        Assert.Equal(("7", "058000000007", "John", "Smith", "Half Marathon", "M"), (a.Bib, a.ChipId, a.FirstName, a.LastName, a.RaceName, a.Gender));
    }

    [Fact]
    public void Gogus_sutunu_yoksa_hicbir_sey_alinmaz()
    {
        var result = Csv.ImportAthletes(new StringReader("ad;soyad\nA;B\n"));
        Assert.Empty(result.Athletes);
        Assert.Single(result.Warnings);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(24000)]
    public void Ornek_veri_benzersiz_gogus_ve_gecerli_chip_uretir(int count)
    {
        var set = SampleData.Generate(count);
        Assert.Equal(count, set.Athletes.Count);
        Assert.Equal(count, set.Athletes.Select(a => a.Bib).Distinct().Count());
        Assert.Equal(count, set.Athletes.Select(a => a.ChipId).Distinct().Count());
        Assert.All(set.Athletes, a =>
        {
            Assert.Equal(12, a.ChipId.Length);
            Assert.StartsWith("058", a.ChipId);
            Assert.True(a.ChipId.All(char.IsAsciiHexDigit));
        });
        Assert.Equal(["Marathon", "Half Marathon", "15.5K", "10K", "Unused"], set.Races.Select(r => r.Name));
        Assert.Equal(["Genel", "Elite", "Wheelchair"], set.Groups.Select(g => g.Name));
        Assert.All(set.Athletes, a => Assert.Contains(set.Groups, g => g.Id == a.GroupId));
    }

    [Theory]
    [InlineData("9:05:07", 9, 5, 7, 0)]
    [InlineData("09:05:07.25", 9, 5, 7, 250)]
    [InlineData("23:59:59,9", 23, 59, 59, 900)]
    [InlineData("7:30", 7, 30, 0, 0)]
    public void Saat_metni_cozulur(string text, int h, int m, int s, int ms)
    {
        Assert.True(TimeFormat.TryParseClock(text, new DateTime(2026, 12, 6), out var result));
        Assert.Equal(new DateTime(2026, 12, 6, h, m, s, ms), result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("24:00:00")]
    [InlineData("10:60:00")]
    [InlineData("abc")]
    public void Gecersiz_saat_metni_reddedilir(string text)
    {
        Assert.False(TimeFormat.TryParseClock(text, DateTime.Today, out _));
    }

    [Fact]
    public void Sure_bicimi()
    {
        Assert.Equal("2:05:09.37", TimeFormat.Duration(new TimeSpan(0, 2, 5, 9, 370)));
        Assert.Equal("0:42:10.00", TimeFormat.Duration(TimeSpan.FromSeconds(2530)));
        Assert.Equal("", TimeFormat.Duration(null));
    }
}
