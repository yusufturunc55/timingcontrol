using Timing.App;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;
using K = App.Tests.Revizyon81StartHazirlikTests;

namespace App.Tests;

/// <summary>
/// Revizyon 103 — KÖK NEDEN (gerçek günlük 15.12.2026 22:35): ortak Start / Finish reader kartından 5K START'ı verilirken bütün mesafelerin
/// sporcularını içeren "Genel" yarış grubuna da start yazıldı; motorda grup startı mesafe startından önce geldiği için 22:41'de başlayan 10K
/// sporcuları 5K saatinden hesaplandı. Artık birden çok mesafeye yayılan grup hiçbir START yolunda hedef değil; her mesafe kendi startıyla.
/// </summary>
public class Revizyon103BagimsizMesafeStartTests
{
    private static StartPrepTarget T(Race r) => new(r.Id, 0, r.Name);

    [Fact]
    public async Task Uc_mesafe_farkli_saatlerde_ortak_reader_ve_ortak_grup_startlari_birbirine_baglamaz()
    {
        using var dir = new TempDir();
        string path;
        DateTime g5, g10;
        int a5, a10, a21, genel;
        {
            await using var rt = K.NewRace(dir);
            path = rt.Db.Path;
            var races = K.SharedRaces(rt);                                    // 5K, 10K, 21K — aynı ortak Start / Finish halısı
            genel = rt.SaveGroup(new RaceGroup(0, "Genel", 1)).Id;           // bütün mesafelerde sporcusu olan grup (gerçek yarıştaki gibi)
            a5 = rt.SaveAthlete(new Athlete(0, "501", "058000000501", "A", "Bes", races[0].Id, "", "", "M", "", null) with { GroupId = genel }).Id;
            a10 = rt.SaveAthlete(new Athlete(0, "1001", "058000001001", "A", "On", races[1].Id, "", "", "M", "", null) with { GroupId = genel }).Id;
            a21 = rt.SaveAthlete(new Athlete(0, "2101", "058000002101", "A", "Yirmibir", races[2].Id, "", "", "M", "", null) with { GroupId = genel }).Id;
            await using var fake = new K.FakeReader();
            var reader = await K.ConnectedReader(rt, fake, rt.MainFinish!.Id);
            rt.ReferenceClock = await K.Reference(TimeSpan.Zero);
            try
            {
                Assert.True(rt.SpansDistances(genel));
                // Reader kartı adayları: üç mesafe; birden çok mesafeye yayılan grup ADAY DEĞİL.
                Assert.Equal(["5K", "10K", "21K"], rt.StartPrepCandidates(reader).Select(t => t.Name));

                // 1) Yalnızca 5K — elle bir grup hedefi eklense bile ortak yazma yolu onu başlatmaz.
                rt.PrepareStart(reader.Config.Id, [T(races[0])], "test");
                var s5 = rt.GiveStart(reader.Config.Id, "test");
                g5 = s5.GunTime;
                Assert.Equal(["5K"], s5.Targets.Select(t => t.Name));
                Assert.Null(rt.Groups.Single(g => g.Id == genel).GunTime);
                Assert.Equal(g5, rt.Engine.GetOfficialStart(a5));
                Assert.Null(rt.Engine.GetOfficialStart(a10));                // başlamamış mesafede derece yok
                Assert.Null(rt.Engine.GetOfficialStart(a21));

                // 2) Daha sonra 10K (panelden YARIŞ START) — 5K değişmez.
                await Task.Delay(60);
                rt.SelectStartTarget(T(races[1]), "test");
                g10 = rt.GiveRaceStart("test").GunTime;
                Assert.True(g10 > g5);
                Assert.Equal(g10, rt.Engine.GetOfficialStart(a10));
                Assert.Equal(g5, rt.Engine.GetOfficialStart(a5));
                Assert.Null(rt.Engine.GetOfficialStart(a21));

                // 3) 21K hâlâ bekliyor; "hepsi" ile hazırlık (hedef listesi yok) yalnızca 21K'yı seçer, grup yine yok.
                await Task.Delay(60);
                var prep = rt.PrepareStart(reader.Config.Id, null, "test");
                Assert.Equal(["21K"], prep.Targets.Select(t => t.Name));
                var g21 = rt.GiveStart(reader.Config.Id, "test").GunTime;
                Assert.True(g21 > g10);
                Assert.Equal(g21, rt.Engine.GetOfficialStart(a21));
                Assert.Equal(g10, rt.Engine.GetOfficialStart(a10));
                Assert.Equal(g5, rt.Engine.GetOfficialStart(a5));
                Assert.Null(rt.Groups.Single(g => g.Id == genel).GunTime);
            }
            finally
            {
                await rt.DisconnectAllAsync();
            }
        }
        // Kapanıp açılınca her mesafenin startı ayrı ayrı korunur.
        await using var reopened = EventRuntime.Open(path, new AppLog(dir.File("log2")), new RuntimeOptions { FolderServices = false, AutoReconnect = false });
        Assert.Equal(g5, reopened.Engine.GetOfficialStart(a5));
        Assert.Equal(g10, reopened.Engine.GetOfficialStart(a10));
        Assert.NotEqual(g10, reopened.Engine.GetOfficialStart(a21));
        Assert.Null(reopened.Groups.Single(g => g.Id == genel).GunTime);
    }

    [Fact]
    public void Kaynak_tarama_START_yollari_birden_cok_mesafeli_grubu_baslatmaz()
    {
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Timing.App", "EventRuntime.Revision81.cs"));
        Assert.Contains("!SpansDistances(g.Id)", src, StringComparison.Ordinal);                // reader kartı adayları
        Assert.Contains("SpansDistances(t.GroupId)", src, StringComparison.Ordinal);            // ortak yazma yolunda savunma
    }

    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
}
