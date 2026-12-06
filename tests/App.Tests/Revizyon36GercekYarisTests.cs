using Timing.App;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 36: Start Geçiş Penceresinin GERÇEK yarış veritabanlarının KOPYASI üzerinde denetlenmesi (Revizyon 35 ile aynı kaynak:
/// <c>YBT_R35_REAL</c>, <c>derle.ps1</c> C:\YBT altındaki YBT.db içeren klasörleri yazar). Değişken yoksa test HİÇBİR ŞEY DENETLEMEDEN geçer
/// ve bunu çıktıya yazar. Özgün klasöre yazılmaz. Yarışa özel ad / mesafe / süre sabit kodlanmaz.
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon36GercekYarisTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Folders() => Revizyon35GercekYarisTests.Folders();

    [Theory]
    [MemberData(nameof(Folders))]
    public async Task Gercek_yaris_kopyasinda_pencere_uzatma_kisaltma_ham_kaydi_degistirmez(string real)
    {
        if (real.Length == 0)
        {
            output.WriteLine("YBT_R35_REAL tanımlı değil ya da YBT.db yok: gerçek yarış kopyası DENETLENMEDİ.");
            return;
        }
        using var dir = new TempDir();
        string copy = dir.File("Kopya");
        Directory.CreateDirectory(copy);
        foreach (string f in Directory.EnumerateFiles(real, "YBT.db*").Where(f => !f.EndsWith(RaceLock.Extension, StringComparison.OrdinalIgnoreCase))) File.Copy(f, Path.Combine(copy, Path.GetFileName(f)));
        await using var rt = EventRuntime.Open(Path.Combine(copy, RaceFolder.DbFileName), new AppLog(dir.File("kopya.log")), new RuntimeOptions { FolderServices = false });
        rt.RecalculateNow();
        long raw = rt.Db.RawCount;
        int manual = rt.Db.GetManualTimes().Count;
        int original = rt.StartWindowSeconds;
        output.WriteLine($"=== {Path.GetFileName(real)}: {rt.Engine.Athletes.Count} sporcu, {raw} ham kayıt, genel pencere {EventRuntime.StartWindowText(original)} ===");
        var before = rt.Engine.Athletes.ToDictionary(a => a.Id, a => rt.Engine.GetChipStart(a.Id));
        int lateShared = 0;
        foreach (var race in rt.Engine.Races)
        {
            var st = rt.Engine.GetStartWindowStats(race.Id);
            output.WriteLine($"{race.Name}: {rt.StartWindowLabel(race)} · geçerli start {st.ValidStarts}/{st.Athletes} · pencere dışında {st.OutsideWindow} · düzen {race.Layout}");
            if (race.Layout != StartFinishLayout.Shared || race.MinLapSeconds <= 0) continue;
            foreach (var a in rt.Engine.Athletes.Where(x => x.RaceId == race.Id))
            {
                // Revizyon 36 ile yeni kabul edilen ortak halı startı (Min Lap Time'dan sonra, ara nokta kanıtıyla). Yalnızca raporlanır.
                if (before[a.Id] is DateTime cs && rt.Engine.GetOfficialStart(a.Id) is DateTime gun && cs >= gun.AddSeconds(race.MinLapSeconds)) lateShared++;
            }
        }
        output.WriteLine($"Ortak halıda Min Lap Time'dan sonra ara nokta kanıtıyla kabul edilen start: {lateShared}");

        // Uzat: hiçbir sporcu startını kaybetmez, start zamanı değişmez (yalnızca yeni start bulunabilir).
        rt.SetStartWindow((int)RaceEngine.MaxStartWindow.TotalSeconds);
        foreach (var race in rt.Engine.Races.Where(r => r.StartWindowSeconds > 0).ToList())
        {
            rt.SaveRace(race with { StartWindowSeconds = (int)RaceEngine.MaxStartWindow.TotalSeconds }, approveFinal: true);
        }
        var wide = rt.Engine.Athletes.ToDictionary(a => a.Id, a => rt.Engine.GetChipStart(a.Id));
        Assert.All(before, kv => { if (kv.Value is not null) Assert.Equal(kv.Value, wide[kv.Key]); });
        output.WriteLine($"6 saate uzatınca yeni start bulunan: {wide.Count(kv => kv.Value is not null && before[kv.Key] is null)}");
        // Kısalt: okumalar silinmez; yeni start oluşmaz.
        rt.SetStartWindow(60);
        Assert.All(rt.Engine.Athletes, a => { if (rt.Engine.GetChipStart(a.Id) is not null) Assert.NotNull(wide[a.Id]); });
        Assert.Equal(raw, rt.Db.RawCount);
        Assert.Equal(manual, rt.Db.GetManualTimes().Count);
        // Geri dön: genel değer eski haline gelince (mesafeye özel değeri olmayan mesafelerde) sonuç aynı.
        rt.SetStartWindow(original);
        foreach (var a in rt.Engine.Athletes.Where(a => rt.Engine.Races.FirstOrDefault(r => r.Id == a.RaceId) is { StartWindowSeconds: 0 }))
        {
            Assert.Equal(before[a.Id], rt.Engine.GetChipStart(a.Id));
        }
        Assert.Equal(raw, rt.Db.RawCount);
    }
}
