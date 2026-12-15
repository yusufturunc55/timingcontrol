using Timing.App;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 85: GERÇEK yarış veritabanlarının KOPYASINDA (kaynak <c>YBT_R35_REAL</c>) sonuç ekranındaki Geçiş Süreleri (START, ara noktalar,
/// FINISH) resmi starttan (Gun) hesaplanır — mesafede eski "Mat" ayarı olsa da: Cumulative mesafede <c>CoursePasses</c> = resmi
/// <c>CourseSplits</c> (gerçek geçiş − resmi start), START = start halısı geçişi − resmi start (herkese 00:00:00 değil), FINISH = Gun Time.
/// Ham okuma sayısı değişmez. Değişken yoksa test HİÇBİR ŞEY DENETLEMEDEN geçer ve bunu yazar. Özgün klasöre yazılmaz.
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon85GercekYarisTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Folders() => Revizyon35GercekYarisTests.Folders();

    [Theory]
    [MemberData(nameof(Folders))]
    public async Task Gercek_yaris_kopyasinda_gecis_sureleri_resmi_starttan(string real)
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
        string db = Path.Combine(copy, RaceFolder.DbFileName);
        long raw;
        using (var before = EventDatabase.Open(db)) raw = before.RawCount;

        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("kopya.log")), new RuntimeOptions { FolderServices = false });
        rt.RecalculateNow();
        foreach (var race in rt.Engine.Races.Where(r => r.GunTime is not null && r.LapType == LapType.Cumulative))
        {
            var slots = rt.Engine.GetCourseSlots(race.Id);
            bool hasStart = slots.Count > 0 && slots[0].Role == PointKind.Start;
            int compared = 0, startPasses = 0, startNonZero = 0;
            foreach (var a in rt.Engine.Athletes.Where(x => x.RaceId == race.Id))
            {
                if (rt.Engine.GetResult(a.Id) is not { CoursePasses: { } passes, CourseSplits: { } splits } r) continue;
                Assert.Equal(splits, passes);                       // ekran = resmi (resmi starttan)
                // Revizyon 100: resmi start motorun kuralıyla (grup startı varsa o; yoksa mesafenin) — gerçek yarışta (15ARALIK) iki mesafeyi
                // kapsayan grubun kendi startı vardı; mesafenin startını varsaymak testin hatasıydı (ürün davranışı değişmedi).
                var official = rt.Engine.GetOfficialStart(a.Id);
                if (hasStart && official is DateTime gun && r.CourseTimes?[0] is DateTime start && start >= gun)
                {
                    startPasses++;
                    Assert.Equal(start - gun, passes[0]);
                    if (passes[0] > TimeSpan.Zero) startNonZero++;
                }
                if (r.Status == AthleteStatus.Finished && race.Laps <= 1) Assert.Equal(r.GunTime, passes[^1]);
                compared++;
            }
            output.WriteLine($"{Path.GetFileName(real)} / {race.Name} (kayıtlı referans {race.SplitBase}): {compared} sporcu karşılaştırıldı, " +
                $"START geçişi {startPasses}, START > 00:00:00 olan {startNonZero}.");
        }
        Assert.Equal(raw, rt.Db.RawCount);
    }
}
