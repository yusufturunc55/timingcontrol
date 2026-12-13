using Timing.Racing;

namespace Racing.Tests;

/// <summary>
/// Revizyon 34: manuel geçiş doğrulaması (sporcunun kendi parkuru üzerinde) ve giriş metninin ayrıştırılması. Doğrulayıcı hiçbir şey
/// yazmaz; hata kaydı engeller, uyarı yalnızca ayrıca onayla geçer.
/// </summary>
public class Revizyon34ValidatorTests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);

    private static List<ValidationSlot> Slots(DateTime? start, DateTime? cp1, DateTime? cp2, DateTime? finish) =>
    [
        new(1, "Start", PointKind.Start, 0, start, start is null ? PassSource.Missing : PassSource.Real),
        new(2, "CP1", PointKind.Checkpoint, 3000, cp1, cp1 is null ? PassSource.Missing : PassSource.Real),
        new(3, "CP2", PointKind.Checkpoint, 6000, cp2, cp2 is null ? PassSource.Missing : PassSource.Real),
        new(4, "Finish", PointKind.Finish, 10000, finish, finish is null ? PassSource.Missing : PassSource.Real),
    ];

    private static List<string> Codes(List<ValidationSlot> slots, int minLap = 0, params (int Slot, DateTime Time)[] e) =>
        [.. ManualPassValidator.Validate(slots, [.. e.Select(x => new ManualPassEntry(x.Slot, x.Time))], Gun, minLap).Select(i => i.Code)];

    [Fact]
    public void Gecerli_giris_hata_uretmez_birden_cok_satir_birlikte_denetlenir()
    {
        var s = Slots(Gun.AddSeconds(10), null, null, Gun.AddMinutes(50));
        Assert.Empty(Codes(s, 0, (1, Gun.AddMinutes(15)), (2, Gun.AddMinutes(30))));
        // Yeni girişler birbirine göre de sıralı olmalı.
        Assert.Contains("before-prev", Codes(s, 0, (1, Gun.AddMinutes(31)), (2, Gun.AddMinutes(30))));
    }

    [Fact]
    public void Sira_negatif_start_penceresi_min_lap_ve_ikili_giris_hata()
    {
        var s = Slots(Gun.AddSeconds(10), Gun.AddMinutes(15), null, Gun.AddMinutes(50));
        Assert.Contains("before-prev", Codes(s, 0, (2, Gun.AddMinutes(14))));
        Assert.Contains("after-next", Codes(s, 0, (2, Gun.AddMinutes(51))));
        Assert.Contains("negative", Codes(s, 0, (2, Gun.AddMinutes(-1))));
        Assert.Contains("twice", Codes(s, 0, (2, Gun.AddMinutes(30)), (2, Gun.AddMinutes(31))));

        var noStart = Slots(null, Gun.AddMinutes(15), null, null);
        Assert.Contains("start-window", Codes(noStart, 0, (0, Gun.AddHours(2))));                  // resmi startla uyumsuz
        Assert.Contains("start-window", Codes(noStart, 0, (0, Gun.AddSeconds(-5))));
        Assert.Empty(Codes(noStart, 0, (0, Gun.AddSeconds(5))));

        var noFinish = Slots(Gun.AddSeconds(10), Gun.AddMinutes(15), Gun.AddMinutes(30), null);
        Assert.Contains("min-lap", Codes(noFinish, 3600, (3, Gun.AddMinutes(45))));
        Assert.DoesNotContain("min-lap", Codes(noFinish, 1800, (3, Gun.AddMinutes(45))));

        var issues = ManualPassValidator.Validate(s, [new ManualPassEntry(2, Gun.AddMinutes(30))], null);
        Assert.Equal("no-start", Assert.Single(issues).Code);                                        // resmi start yoksa derece hesaplanamaz
    }

    [Fact]
    public void Olagan_disi_etap_uyari_metre_yoksa_denetlenmez()
    {
        var s = Slots(Gun.AddSeconds(10), Gun.AddMinutes(15), null, Gun.AddMinutes(50));
        var warn = ManualPassValidator.Validate(s, [new ManualPassEntry(2, Gun.AddMinutes(16))], Gun);
        var w = Assert.Single(warn);
        Assert.Equal(IssueLevel.Warning, w.Level);
        Assert.Equal("unusual-leg", w.Code);
        Assert.Empty(ManualPassValidator.Validate(s, [new ManualPassEntry(2, Gun.AddMinutes(30))], Gun));
        var noMetres = s.Select(x => x.Role == PointKind.Checkpoint ? x with { Metres = 0 } : x).ToList();
        Assert.Empty(ManualPassValidator.Validate(noMetres, [new ManualPassEntry(2, Gun.AddMinutes(16))], Gun));
    }

    [Fact]
    public void Giris_metni_saat_Gun_ve_Mat_derecesi_karistirilmaz()
    {
        var day = Gun.Date;
        Assert.True(ManualTimeInput.TryParse("09:39:18.25", ManualInputMode.Clock, day, null, out var t, out _));
        Assert.Equal(day.Add(new TimeSpan(0, 9, 39, 18, 250)), t);
        Assert.True(ManualTimeInput.TryParse("0:39:18", ManualInputMode.GunDegree, day, Gun, out t, out _));
        Assert.Equal(Gun.AddMinutes(39).AddSeconds(18), t);
        Assert.True(ManualTimeInput.TryParse("0:39:18", ManualInputMode.MatDegree, day, Gun.AddSeconds(12), out t, out _));
        Assert.Equal(Gun.AddMinutes(39).AddSeconds(30), t);
        Assert.False(ManualTimeInput.TryParse("0:39:18", ManualInputMode.MatDegree, day, null, out _, out string err));   // start matı yok
        Assert.Contains("Mat", err);
        Assert.False(ManualTimeInput.TryParse("25:61:00", ManualInputMode.Clock, day, null, out _, out _));
        Assert.False(ManualTimeInput.TryParse("-0:10:00", ManualInputMode.GunDegree, day, Gun, out _, out _));
        Assert.False(ManualTimeInput.TryParse("0:75:00", ManualInputMode.GunDegree, day, Gun, out _, out _));
        Assert.False(ManualTimeInput.TryParse("", ManualInputMode.Clock, day, null, out _, out _));
    }
}
