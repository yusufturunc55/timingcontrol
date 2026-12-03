using Timing.Racing;

namespace Racing.Tests;

/// <summary>
/// Revizyon 09: Gun Time = geçerli finish − resmi start; Mat Time = geçerli finish matı − sporcunun kendi start matı geçişi.
/// Eksik zaman tahmin edilmez; tekrar okumalar tek sonuç üretir; cihaz çözünürlüğü korunur. (Simülasyon verisiyle.)
/// </summary>
public class Revizyon09Tests
{
    private static readonly DateTime Day = new(2026, 12, 6);
    private static DateTime At(int h, int m, double s) => Day.AddHours(h).AddMinutes(m).AddSeconds(s);
    private const int Start = 1, Cp = 2, Finish = 3;

    private static readonly TimingPoint[] Points =
    [
        new(Start, "Start", PointKind.Start, 1, 0),
        new(Cp, "21K", PointKind.Checkpoint, 2, 21000),
        new(Finish, "Finish", PointKind.Finish, 3, 0),
    ];

    private static Athlete A(int id, int race = 1) =>
        new(id, (100 + id).ToString(), $"0580000001{id:00}", "Ad" + id, "Soyad", race, "TUR", "", "E", "30-34", null);

    private static RaceEngine Engine(DateTime? officialStart, params Athlete[] athletes) =>
        Engine([new Race(1, "Marathon", 1, 42195, 1, officialStart, 0)], athletes);

    private static RaceEngine Engine(Race[] races, params Athlete[] athletes)
    {
        var e = new RaceEngine(TimeSpan.FromSeconds(30));
        e.Load(races, Points, athletes);
        return e;
    }

    [Fact]
    public void Ornek_resmi_start_0900_start_mati_090215_finish_1230_gun_033000_mat_032745()
    {
        var e = Engine(At(9, 0, 0), A(1));
        e.ApplyRead(A(1).ChipId, Start, At(9, 2, 15));
        e.ApplyRead(A(1).ChipId, Finish, At(12, 30, 0));
        e.Recalculate();

        var r = e.GetResult(1)!;
        Assert.Equal(AthleteStatus.Finished, r.Status);
        Assert.Equal(new TimeSpan(3, 30, 0), r.GunTime);
        Assert.Equal(new TimeSpan(3, 27, 45), r.MatTime);
        Assert.Equal("3:30:00.00", TimeFormat.Duration(r.GunTime));
        Assert.Equal("3:27:45.00", TimeFormat.Duration(r.MatTime));
        Assert.False(r.ChipStartMissing);
    }

    [Fact]
    public void Start_mati_okumasi_yoksa_mat_time_bos_gun_time_hesaplanir()
    {
        var e = Engine(At(9, 0, 0), A(1));
        e.ApplyRead(A(1).ChipId, Finish, At(12, 30, 0));
        e.Recalculate();

        var r = e.GetResult(1)!;
        Assert.Equal(AthleteStatus.Finished, r.Status);
        Assert.Equal(new TimeSpan(3, 30, 0), r.GunTime);
        Assert.Null(r.MatTime); // Gun Time'a eşitlenmez, tahmin edilmez
        Assert.True(r.ChipStartMissing);
    }

    [Fact]
    public void Finish_yoksa_gun_time_ve_mat_time_bos()
    {
        var e = Engine(At(9, 0, 0), A(1));
        e.ApplyRead(A(1).ChipId, Start, At(9, 2, 15));
        e.ApplyRead(A(1).ChipId, Cp, At(10, 45, 0));
        e.Recalculate();

        var r = e.GetResult(1)!;
        Assert.Equal(AthleteStatus.Started, r.Status);
        Assert.Null(r.GunTime);
        Assert.Null(r.MatTime);
        Assert.Null(r.FinishTime);
    }

    [Fact]
    public void Resmi_start_yoksa_gun_time_ve_mat_time_bos_okumalar_korunur()
    {
        var e = Engine((DateTime?)null, A(1));
        e.ApplyRead(A(1).ChipId, Start, At(9, 2, 15));
        e.ApplyRead(A(1).ChipId, Finish, At(12, 30, 0));
        e.Recalculate();

        var r = e.GetResult(1)!;
        Assert.Null(r.GunTime);
        Assert.Null(r.MatTime);
        Assert.NotEqual(AthleteStatus.Finished, r.Status);
        Assert.Equal(2, r.ReadCount); // ham okumalar sayılmaya devam eder
        Assert.Null(e.GetOfficialStart(1));
    }

    [Fact]
    public void Tekrar_eden_mat_okumalari_tek_sonuc_uretir()
    {
        var e = Engine(At(9, 0, 0), A(1));
        // Start matında birkaç okuma: start matı geçişi = son görülme (09:02:15).
        foreach (double s in new[] { 14.2, 14.6, 15.0 }) e.ApplyRead(A(1).ChipId, Start, At(9, 2, s));
        // Finish matında birkaç okuma: finish = ilk görülme (12:30:00).
        foreach (double s in new[] { 0.0, 0.4, 1.1, 2.0 }) e.ApplyRead(A(1).ChipId, Finish, At(12, 30, s));
        var changed = e.Recalculate();

        Assert.Single(changed); // tek sporcu, tek sonuç
        var crossings = e.GetCrossings(1);
        Assert.Single(crossings, c => c.PointId == Start);
        Assert.Single(crossings, c => c.PointId == Finish);
        var r = e.GetResult(1)!;
        Assert.Equal((new TimeSpan(3, 30, 0), new TimeSpan(3, 27, 45)), (r.GunTime!.Value, r.MatTime!.Value));
        Assert.Equal(7, r.ReadCount);

        // Aynı geçişin geç gelen tekrarları sonucu değiştirmez.
        e.ApplyRead(A(1).ChipId, Finish, At(12, 30, 3));
        e.Recalculate();
        var again = e.GetResult(1)!;
        Assert.Equal((r.GunTime, r.MatTime, r.FinishTime, r.OverallRank), (again.GunTime, again.MatTime, again.FinishTime, again.OverallRank));
        Assert.Single(e.GetCrossings(1), c => c.PointId == Finish);
    }

    [Fact]
    public void Cihaz_cozunurlugu_korunur()
    {
        var e = Engine(At(9, 0, 0), A(1));
        e.ApplyRead(A(1).ChipId, Start, At(9, 2, 15.12));
        e.ApplyRead(A(1).ChipId, Finish, At(12, 30, 0.37));
        e.Recalculate();

        var r = e.GetResult(1)!;
        Assert.Equal(At(12, 30, 0.37) - At(9, 0, 0), r.GunTime);
        Assert.Equal(At(12, 30, 0.37) - At(9, 2, 15.12), r.MatTime);
        Assert.Equal("3:30:00.37", TimeFormat.Duration(r.GunTime));
        Assert.Equal("3:27:45.25", TimeFormat.Duration(r.MatTime));
    }

    [Fact]
    public void Farkli_mesafeler_farkli_resmi_start_ile_hesaplanir()
    {
        var e = Engine(
            [new Race(1, "Marathon", 1, 42195, 1, At(9, 0, 0), 0), new Race(2, "10K", 2, 10000, 1, At(9, 30, 0), 0)],
            A(1, race: 1), A(2, race: 2));
        e.ApplyRead(A(1).ChipId, Finish, At(12, 30, 0));
        e.ApplyRead(A(2).ChipId, Start, At(9, 31, 0));
        e.ApplyRead(A(2).ChipId, Finish, At(10, 20, 0));
        e.Recalculate();

        Assert.Equal(At(9, 0, 0), e.GetOfficialStart(1));
        Assert.Equal(At(9, 30, 0), e.GetOfficialStart(2));
        Assert.Equal(new TimeSpan(3, 30, 0), e.GetResult(1)!.GunTime);
        Assert.Equal(new TimeSpan(0, 50, 0), e.GetResult(2)!.GunTime);
        Assert.Equal(new TimeSpan(0, 49, 0), e.GetResult(2)!.MatTime);
    }

    [Fact]
    public void Gun_Time_esitliginde_mat_time_bos_olan_sona_siralanir()
    {
        var e = Engine(At(9, 0, 0), A(1), A(2), A(3));
        e.ApplyRead(A(1).ChipId, Finish, At(12, 30, 0)); // start matı yok → Mat boş
        e.ApplyRead(A(2).ChipId, Start, At(9, 3, 0));
        e.ApplyRead(A(2).ChipId, Finish, At(12, 30, 0));
        e.ApplyRead(A(3).ChipId, Start, At(9, 1, 0));
        e.ApplyRead(A(3).ChipId, Finish, At(12, 30, 0));
        e.Recalculate();

        Assert.Equal(1, e.GetResult(2)!.OverallRank); // en kısa Mat Time
        Assert.Equal(2, e.GetResult(3)!.OverallRank);
        Assert.Equal(3, e.GetResult(1)!.OverallRank); // Mat Time boş
    }
}
