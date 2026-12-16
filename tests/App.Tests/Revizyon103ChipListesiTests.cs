using System.Text.Json;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 103: "Yarışı Sunucuya Gönder" paketindeki chip listesi (saha bilgisayarının yerel GEÇEN SPORCU sayımı için) ve mesafe başına Min Lap.
/// Listede YALNIZCA iç anahtar (sporcu Id), mesafe kimliği, grup adı ve chip; ad / göğüs no / telefon / e-posta / doğum tarihi YOK. SENTETİK yarış.
/// </summary>
public sealed class Revizyon103ChipListesiTests
{
    private static EventRuntime Ready(TempDir dir)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "Sentetik 103", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions { FolderServices = false });
        rt.SaveRaceInfo("Sentetik 103", new DateTime(2026, 12, 20), "Test");
        rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 1200));
        rt.SaveRace(new Race(0, "21K", 1, 21097.5, 1, null, 0));
        return rt;
    }

    [Fact]
    public async Task Chip_listesi_kisisel_veri_icermez_grup_ve_mesafe_kimligi_tasir_gecersiz_chip_gonderilmez()
    {
        using var dir = new TempDir();
        await using var rt = Ready(dir);
        var r10 = rt.Engine.Races.Single(r => r.Name == "10K");
        var r21 = rt.Engine.Races.Single(r => r.Name == "21K");
        var dalga = rt.SaveGroup(new RaceGroup(0, "Dalga A", 1));
        var a = rt.SaveAthlete(new Athlete(0, "101", " 058000000101 ", "Ayşe", "Yılmaz", r10.Id, "TUR", "", "F", "", null, "1990-05-01")
            with { GroupId = dalga.Id, Email = "ayse@example.invalid", Phone = "05550000000" });
        var b = rt.SaveAthlete(new Athlete(0, "102", "05800000010b", "Mehmet", "Demir", r21.Id, "", "", "M", "TUR", null));
        rt.SaveAthlete(new Athlete(0, "103", "", "Chip", "Yok", r21.Id, "", "", "M", "", null));                    // chip'siz → listede yok
        rt.SaveAthlete(new Athlete(0, "104", "0580 0000 0104", "Boşluk", "Chip", r21.Id, "", "", "M", "", null));   // geçersiz chip → listede yok
        rt.SaveAthlete(new Athlete(0, "105", "058000000105", "Mesafe", "Yok", Race.Unassigned, "", "", "M", "", null));

        const string uid = "3f2504e0-4f89-41d3-9a0c-0305e82c0103";
        var map = rt.CentralChipMap(uid);
        Assert.Equal(2, map.Count);
        var first = map[0];
        Assert.Equal(a.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), first.Key);
        Assert.Equal($"{uid}/d{r10.Id}", first.DistanceUid);
        Assert.Equal("Dalga A", first.Group);
        Assert.Equal(["058000000101"], first.Chips);
        Assert.Equal((b.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), $"{uid}/d{r21.Id}", (string?)null, "05800000010B"),
            (map[1].Key, map[1].DistanceUid, map[1].Group, map[1].Chips.Single()));

        string json = JsonSerializer.Serialize(map);
        foreach (string forbidden in new[] { "Ayşe", "Yılmaz", "Mehmet", "\"101\"", "ayse@", "0555", "1990", "TUR" })
            Assert.DoesNotContain(forbidden, json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Paket_min_lap_ve_chip_listesi_icerir_chip_degisince_guncelleme_gerekir()
    {
        using var dir = new TempDir();
        await using var rt = Ready(dir);
        var r10 = rt.Engine.Races.Single(r => r.Name == "10K");
        var a = rt.SaveAthlete(new Athlete(0, "101", "058000000101", "Ad", "Bir", r10.Id, "", "", "M", "", null));
        var (uid, upload, _) = rt.BuildCentralUpload();
        Assert.NotNull(uid);
        Assert.Equal([1200, 0], upload!.Distances.Select(d => d.MinLapSeconds));
        Assert.Equal(["058000000101"], Assert.Single(rt.CentralChipMap(uid)).Chips);
        string before = rt.CentralConfigHash()!;
        Assert.Equal(before, rt.CentralConfigHash());
        rt.SaveAthlete(a with { ChipId = "058000000999" });   // chip değişti → saha listesi eski
        Assert.NotEqual(before, rt.CentralConfigHash());   // "Yarışı Sunucuya Gönder" güncelleme gerekir der
    }
}
