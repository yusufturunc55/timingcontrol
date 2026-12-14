using Timing.App;
using Timing.Reader;
using Timing.Racing;
using K = App.Tests.Revizyon81StartHazirlikTests;

namespace App.Tests;

/// <summary>
/// Revizyon 82: mesafe seçimli YARIŞ START. Seçim kutusu yalnızca hazırlık (resmi start yok); YARIŞ START yalnızca seçili ve koşulu sağlanmış
/// hedefleri tek Master Clock zamanıyla başlatır; bir hedef bile koşulu sağlamıyorsa kısmi start yok; verilmiş start değişmez; ikinci tıklama
/// etkisiz; ortak S/F reader'ındaki mesafeler ve aynı mesafedeki yarış grupları bağımsız. Reader yerel TCP dinleyicisi, referans saat sahte kaynak.
/// </summary>
public class Revizyon82MesafeStartTests
{
    private static StartPrepTarget T(Race r) => new(r.Id, 0, r.Name);

    private static DateTime? Gun(EventRuntime rt, Race r) => rt.Engine.Races.Single(x => x.Id == r.Id).GunTime;

    /// <summary>Ortak S/F'de bağlı, saati doğrulanmış (yeşil) tek reader.</summary>
    private static async Task<ReaderRuntime> GreenReader(EventRuntime rt, K.FakeReader fake)
    {
        var reader = await K.ConnectedReader(rt, fake, rt.MainFinish!.Id);
        rt.ReferenceClock = await K.Reference(TimeSpan.Zero);
        Assert.Equal(ReaderLightColor.Green, rt.GetReaderLight(reader).Color);
        return reader;
    }

    [Fact]
    public async Task Tek_mesafe_secimi_hazirlik_start_yalniz_secileni_baslatir_ikinci_tiklama_etkisiz()
    {
        using var dir = new TempDir();
        await using var rt = K.NewRace(dir);
        var races = K.SharedRaces(rt);
        await using var fake = new K.FakeReader();
        await GreenReader(rt, fake);
        try
        {
            Assert.Equal(0, rt.RaceStartState().Count);
            Assert.Throws<InvalidOperationException>(() => rt.GiveRaceStart("test"));   // seçim yok → hiçbir şey

            rt.SelectStartTarget(T(races[1]), "test");                       // yalnızca 10K
            Assert.True(rt.IsStartPrepared(T(races[1])));
            Assert.Equal(new StartReadiness(true, "START VERMEYE HAZIR"), rt.GetStartReadiness(T(races[1])));
            var (count, ready, problems) = rt.RaceStartState();
            Assert.Equal((1, true), (count, ready));
            Assert.Empty(problems);
            Assert.All(rt.Engine.Races, r => Assert.Null(r.GunTime));     // seçim yarışı başlatmaz
            Assert.False(rt.OfficialStartRunning);

            // Seçim kaldırma hazırlığı iptal eder; yeniden seçilebilir.
            Assert.True(rt.DeselectStartTarget(T(races[1]), "test"));
            Assert.Equal(0, rt.RaceStartState().Count);
            rt.SelectStartTarget(T(races[1]), "test");

            var before = DateTime.Now;
            var given = rt.GiveRaceStart("test");
            Assert.InRange(given.GunTime, before.AddMilliseconds(-200), DateTime.Now.AddMilliseconds(200));
            Assert.Equal(["10K"], given.Targets.Select(t => t.Name));
            Assert.Equal(given.GunTime, Gun(rt, races[1]));
            Assert.Null(Gun(rt, races[0]));                                   // seçilmeyenlere dokunulmadı
            Assert.Null(Gun(rt, races[2]));
            Assert.True(rt.OfficialStartRunning);

            // Başlamış mesafe yeniden seçilemez; ikinci tıklama resmi startı değiştirmez.
            Assert.False(rt.CanSelectStart(T(races[1])));
            Assert.Throws<InvalidOperationException>(() => rt.SelectStartTarget(T(races[1]), "test"));
            Assert.Throws<InvalidOperationException>(() => rt.GiveRaceStart("test"));
            Assert.Equal(given.GunTime, Gun(rt, races[1]));
            Assert.Equal("START verilmiş.", rt.GetStartReadiness(T(races[1])).Text);
        }
        finally
        {
            await rt.DisconnectAllAsync();
        }
    }

    [Fact]
    public async Task Coklu_mesafe_ayni_anda_tek_zaman_farkli_zamanda_baslayan_oncekini_degistirmez()
    {
        using var dir = new TempDir();
        await using var rt = K.NewRace(dir);
        var races = K.SharedRaces(rt);
        await using var fake = new K.FakeReader();
        await GreenReader(rt, fake);
        try
        {
            // Eş zamanlı: 5K + 21K aynı resmi start.
            rt.SelectStartTarget(T(races[0]), "test");
            rt.SelectStartTarget(T(races[2]), "test");
            Assert.Equal(2, rt.RaceStartState().Count);
            var first = rt.GiveRaceStart("test");
            Assert.Equal(2, first.Targets.Count);
            Assert.Equal(first.GunTime, Gun(rt, races[0]));
            Assert.Equal(first.GunTime, Gun(rt, races[2]));
            Assert.Null(Gun(rt, races[1]));

            // Farklı zaman: 5K / 21K sürerken 10K başlar; önceki startlar değişmez.
            await Task.Delay(40);
            rt.SelectStartTarget(T(races[1]), "test");
            var second = rt.GiveRaceStart("test");
            Assert.True(second.GunTime > first.GunTime);
            Assert.Equal(second.GunTime, Gun(rt, races[1]));
            Assert.Equal(first.GunTime, Gun(rt, races[0]));
            Assert.Equal(first.GunTime, Gun(rt, races[2]));

            // Merkezi bildirim listesi: her mesafe kendi resmi startıyla (merkezi kimlik varsa).
            Assert.Empty(rt.CentralOfficialStarts());                         // merkezi kimlik yok → bildirim yok
        }
        finally
        {
            await rt.DisconnectAllAsync();
        }
    }

    [Fact]
    public async Task Ortak_reader_bagimsiz_mesafeler_kosul_yoksa_kismi_start_yok_kart_hazirligi_ayni_yol()
    {
        using var dir = new TempDir();
        await using var rt = K.NewRace(dir);
        var races = K.SharedRaces(rt);
        await using var fake = new K.FakeReader();
        var reader = await GreenReader(rt, fake);
        try
        {
            // Reader kartı hazırlığı (Revizyon 81) yalnızca 5K; panel seçimi 21K — aynı liste, reader kartı yalnızca kendi hazırlığını gösterir.
            rt.PrepareStart(reader.Config.Id, [T(races[0])], "test");
            rt.SelectStartTarget(T(races[2]), "test");
            Assert.Equal(["5K"], rt.GetStartPrep(reader.Config.Id)!.Targets.Select(t => t.Name));
            Assert.Equal(2, rt.RaceStartState().Count);
            rt.SelectStartTarget(T(races[0]), "test");                       // zaten hazırlıkta → aynı hedef iki kez eklenmez
            Assert.Equal(2, rt.PreparedStartTargets().Count);

            // Saat doğruluğu bozuldu → bütün seçili hedefler koşulu kaybeder; YARIŞ START hiçbirini başlatmaz, sorunlu mesafeler bildirilir.
            rt.ReferenceClock = await K.Reference(TimeSpan.FromSeconds(2));
            var (_, ready, problems) = rt.RaceStartState();
            Assert.False(ready);
            Assert.Contains(problems, p => p.StartsWith("21K", StringComparison.Ordinal) && p.Contains("saati doğrulanmadı", StringComparison.Ordinal));
            var ex = Assert.Throws<InvalidOperationException>(() => rt.GiveRaceStart("test"));
            Assert.Contains("5K", ex.Message, StringComparison.Ordinal);
            Assert.All(rt.Engine.Races, r => Assert.Null(r.GunTime));
            Assert.Equal(2, rt.PreparedStartTargets().Count);                // seçim sürer

            // Bağlantı kesildi → siyah: "Reader bağlı değil".
            await rt.DisconnectAsync(reader.Config.Id);
            Assert.Contains("bağlı değil", rt.GetStartReadiness(T(races[2])).Text, StringComparison.Ordinal);
            Assert.Throws<InvalidOperationException>(() => rt.GiveRaceStart("test"));
            Assert.All(rt.Engine.Races, r => Assert.Null(r.GunTime));

            // Yeniden bağlı + doğrulanmış → ikisi aynı zamanla başlar, 10K dokunulmaz; reader kartı hazırlığı kapanır.
            rt.Connect(reader.Config.Id);
            await fake.AcceptAsync();
            await K.WaitUntil(() => reader.State == ConnectionState.Connected, "yeniden bağlandı");
            await fake.SendAsync("058000000301", 6, () => DateTime.Now);
            rt.ReferenceClock = await K.Reference(TimeSpan.Zero);
            await K.WaitUntil(() => rt.GetReaderLight(reader).Color == ReaderLightColor.Green, "yeşil");
            var given = rt.GiveRaceStart("test");
            Assert.Equal(given.GunTime, Gun(rt, races[0]));
            Assert.Equal(given.GunTime, Gun(rt, races[2]));
            Assert.Null(Gun(rt, races[1]));
            Assert.Null(rt.GetStartPrep(reader.Config.Id));
        }
        finally
        {
            await rt.DisconnectAllAsync();
        }
    }

    [Fact]
    public async Task Grup_bazli_bagimsiz_start_mesafe_startina_dokunmaz_reader_yoksa_uyari()
    {
        using var dir = new TempDir();
        await using var rt = K.NewRace(dir);
        var races = K.SharedRaces(rt);
        var a = rt.SaveGroup(new RaceGroup(0, "Dalga A", 1));
        var b = rt.SaveGroup(new RaceGroup(0, "Dalga B", 2));
        rt.SaveAthlete(new Athlete(0, "101", "058000000401", "Ad", "Bir", races[1].Id, "", "", "M", "", null) with { GroupId = a.Id });
        rt.SaveAthlete(new Athlete(0, "102", "058000000402", "Ad", "İki", races[1].Id, "", "", "M", "", null) with { GroupId = b.Id });
        var ga = new StartPrepTarget(0, a.Id, "Grup: Dalga A");
        var gb = new StartPrepTarget(0, b.Id, "Grup: Dalga B");

        // Kartta yalnızca bu mesafeye özgü gruplar ve yalnızca birden çok grup varsa (başka mesafede sporcusu olan grup listelenmez).
        Assert.Equal([a.Id, b.Id], rt.GroupTargetsOf(races[1].Id).Select(g => g.GroupId));
        Assert.Empty(rt.GroupTargetsOf(races[0].Id));
        var ortak = rt.SaveGroup(new RaceGroup(0, "Ortak", 3));
        rt.SaveAthlete(new Athlete(0, "103", "058000000403", "Ad", "Üç", races[1].Id, "", "", "M", "", null) with { GroupId = ortak.Id });
        rt.SaveAthlete(new Athlete(0, "104", "058000000404", "Ad", "Dört", races[0].Id, "", "", "M", "", null) with { GroupId = ortak.Id });
        Assert.Equal([a.Id, b.Id], rt.GroupTargetsOf(races[1].Id).Select(g => g.GroupId));
        Assert.Empty(rt.GroupTargetsOf(races[0].Id));   // tek grup (Ortak) — mesafe kutusu yeterli

        // Reader yok → seçilebilir ama uyarı; YARIŞ START verilmez.
        rt.SelectStartTarget(ga, "test");
        Assert.Equal("Start noktasında reader yok.", rt.GetStartReadiness(ga).Text);
        Assert.Throws<InvalidOperationException>(() => rt.GiveRaceStart("test"));
        Assert.Null(rt.Groups.Single(g => g.Id == a.Id).GunTime);

        await using var fake = new K.FakeReader();
        await GreenReader(rt, fake);
        try
        {
            var first = rt.GiveRaceStart("test");                             // yalnızca Dalga A
            Assert.Equal(first.GunTime, rt.Groups.Single(g => g.Id == a.Id).GunTime);
            Assert.Null(rt.Groups.Single(g => g.Id == b.Id).GunTime);
            Assert.Null(Gun(rt, races[1]));                                   // mesafe startı yazılmadı
            Assert.False(rt.CanSelectStart(ga));

            await Task.Delay(40);
            rt.SelectStartTarget(gb, "test");
            var second = rt.GiveRaceStart("test");
            Assert.True(second.GunTime > first.GunTime);
            Assert.Equal(first.GunTime, rt.Groups.Single(g => g.Id == a.Id).GunTime);   // önceki grup değişmedi
            Assert.Equal(second.GunTime, rt.Groups.Single(g => g.Id == b.Id).GunTime);
        }
        finally
        {
            await rt.DisconnectAllAsync();
        }
    }
}
